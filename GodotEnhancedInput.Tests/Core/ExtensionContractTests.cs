using System.Reflection;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>Thrown by every hostile extension below.</summary>
public sealed class HostileExtensionException : System.Exception
{
    public HostileExtensionException(string member) : base($"hostile extension: {member}") { }
}

public partial class HostileModifier : InputModifier
{
    public override Vector4 Apply(Vector4 value, in ModifierContext context) => throw new HostileExtensionException(nameof(Apply));
}

public partial class HostileTrigger : InputTrigger
{
    public TriggerRole RoleOf { get; set; } = TriggerRole.Explicit;
    public override TriggerRole Role => RoleOf;
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated) => throw new HostileExtensionException(nameof(Update));
}

public partial class HostileCondition : InputCondition
{
    public override bool Evaluate(in ConditionContext context) => throw new HostileExtensionException(nameof(Evaluate));
    public override string Describe() => "hostile";
}

public partial class HostileNode : SequenceNode
{
    public bool ThrowOnEnter { get; set; }
    public override void Enter(in SequenceContext context, NodeRun run)
    {
        if (ThrowOnEnter) throw new HostileExtensionException(nameof(Enter));
    }
    public override NodeResult Update(in SequenceContext context, NodeRun run) => throw new HostileExtensionException(nameof(Update));
    public override string Describe() => "hostile";
}

/// <summary>
/// The third-party extension contract (docs/extensions.md, "Faults"), checked for every extension point the plugin has:
/// a hostile implementation (every member throws) is put in its slot on one user, and the test proves that ticking never
/// throws, that input everywhere else carries on, that the hostile action never fires or stays held, and that the fault
/// was reported to <see cref="ExtensionFaults"/>. A new public abstract class or interface fails
/// <see cref="EveryExtensionPoint_HasAHostileScenario"/> until it gets a scenario here (or a reason it needs none).
/// </summary>
[Collection("Godot")]
public sealed class ExtensionContractTests
{
    // Every implementable public extension point, with the scenario that puts a hostile one in its slot.
    private static readonly Dictionary<System.Type, System.Action> Scenarios = new()
    {
        [typeof(InputModifier)] = () => StageScenario(ExtensionSlot.Modifier, a => Make.Bind(a, Key.Space, new HostileModifier())),
        [typeof(InputTrigger)] = () =>
        {
            foreach (var role in new[] { TriggerRole.Explicit, TriggerRole.Implicit, TriggerRole.Blocker })
                StageScenario(ExtensionSlot.Trigger, a => Make.Bind(a, Key.Space, new HostileTrigger { RoleOf = role }));
        },
        [typeof(InputCondition)] = () =>
        {
            foreach (var mode in System.Enum.GetValues<ConditionTriggerMode>())
                StageScenario(ExtensionSlot.Condition, a => Make.Bind(a, Key.Space, new ConditionTrigger { Condition = new HostileCondition(), Mode = mode }));
            StageScenario(ExtensionSlot.Condition, a => Make.Bind(a, Key.Space,
                new ConditionTrigger { Condition = new NotCondition { Condition = new HostileCondition() }, Mode = ConditionTriggerMode.Fire }));
        },
        [typeof(SequenceNode)] = () =>
        {
            foreach (bool onEnter in new[] { false, true })
                StageScenario(ExtensionSlot.SequenceNode, a => Make.Bind(a, Key.Space,
                    new SequenceTrigger { Sequence = InputSequence.Chain(new HostileNode { ThrowOnEnter = onEnter }, Make.Step(Make.Action("ext_step"))) }));
        },
        [typeof(InputBackend)] = BackendScenario,
        [typeof(IEyeTracker)] = EyeTrackerScenario,
        [typeof(IHapticsOutput)] = OutputScenario,
        [typeof(IAdaptiveTriggerOutput)] = OutputScenario,
        [typeof(IForceFeedbackOutput)] = OutputScenario,
        [typeof(ICustomInputPayload)] = PayloadScenario,
        [typeof(IRawInputObserver)] = ObserverScenario,
    };

    // Public abstract types and interfaces no third party plugs in, and why.
    private static readonly Dictionary<System.Type, string> NotExtensionPoints = new()
    {
        [typeof(IEventEffect)] = "a read-only description the plugin's own EventNode and ActionEventEffect implement; nothing consumes a third-party one",
        [typeof(TouchControl)] = "a Godot Control: its methods run in Godot's own input callbacks, never inside a tick",
        [typeof(EnhancedInputResource)] = "the base of the plugin's own saved resources (actions, contexts, configurations)",
    };

    [Fact]
    public void EveryExtensionPoint_HasAHostileScenario()
    {
        var points = typeof(InputModifier).Assembly.GetExportedTypes()
            .Where(t => (t.IsInterface || (t.IsAbstract && !t.IsSealed)) && !t.IsGenericTypeDefinition)
            .Where(t => ApiTiers.Of(t) != ApiTier.Unsupported)
            .Where(Implementable)
            .ToHashSet();
        var covered = Scenarios.Keys.Concat(NotExtensionPoints.Keys).ToHashSet();
        Assert.True(points.SetEquals(covered),
            "Every public abstract class or interface a third party can implement needs a hostile scenario in ExtensionContractTests (or a reason in NotExtensionPoints).\n" +
            $"Missing: {string.Join(", ", points.Except(covered).Select(t => t.Name))}\nStale: {string.Join(", ", covered.Except(points).Select(t => t.Name))}");
    }

    // A type outside code can derive from or implement: no internal abstract member, and a constructor it can reach.
    private static bool Implementable(System.Type t)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        if (!t.IsInterface && !t.GetConstructors(all).Any(c => c.IsPublic || c.IsFamily || c.IsFamilyOrAssembly)) return false;
        var members = t.IsInterface ? t.GetMethods(all) : t.GetMethods(all).Where(m => m.IsAbstract);
        return members.All(m => m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly);
    }

    public static IEnumerable<object[]> ExtensionPoints => Scenarios.Keys.Select(t => new object[] { t.Name });

    [Theory]
    [MemberData(nameof(ExtensionPoints))]
    public void AHostileExtension_NeverStopsInput_AndIsReported(string point)
    {
        ExtensionFaults.Clear();
        try { Scenarios.Single(p => p.Key.Name == point).Value(); }
        finally { ExtensionFaults.Clear(); }
    }

    // ------------------------------------------------------------------
    //  Scenarios
    // ------------------------------------------------------------------

    // One user's binding holds the hostile stage; the same user's other action and a second user must work all along,
    // and the hostile action must never fire nor be left held.
    private static void StageScenario(ExtensionSlot slot, System.Func<EnhancedInputAction, ActionBinding> hostile, bool pressStep = false)
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var bad = Make.Action("ext_bad");
            var fine = Make.Action("ext_fine");
            var other = Make.Action("ext_other");
            var first = host.CreateUser(InputRoute.Manual());
            var second = host.CreateUser(InputRoute.Manual());
            var binding = hostile(bad);
            if (pressStep && binding.Triggers[0] is SequenceTrigger macro && macro.Sequence.Nodes[0] is PressNode step)
                first.PushContext(Make.Context("ext_steps", Make.Bind(step.Action, Key.S)));
            first.PushContext(Make.Context("ext_a", binding, Make.Bind(fine, Key.Enter)));
            second.PushContext(Make.Context("ext_b", Make.Bind(other, Key.Space)));
            long before = ExtensionFaults.Count;

            if (pressStep) Hold(host, first, Key.S, ticks: 1, release: true);
            first.Feed(Rig.KeyEvent(Key.Space, true));
            first.Feed(Rig.KeyEvent(Key.Enter, true));
            second.Feed(Rig.KeyEvent(Key.Space, true));
            for (int i = 0; i < 4; i++)
            {
                host.Tick(Rig.Dt);   // never throws
                Assert.True(first.IsTriggered(fine), $"{slot}: the same user's other action works");
                Assert.True(second.IsTriggered(other), $"{slot}: another user is not affected");
                Assert.False(first.IsTriggered(bad), $"{slot}: the hostile action fails closed");
            }
            first.Feed(Rig.KeyEvent(Key.Space, false));
            first.Feed(Rig.KeyEvent(Key.Enter, false));
            second.Feed(Rig.KeyEvent(Key.Space, false));
            for (int i = 0; i < 2; i++) host.Tick(Rig.Dt);
            Assert.False(first.IsTriggered(fine) || first.IsTriggered(bad) || second.IsTriggered(other), $"{slot}: nothing stays held");
            AssertReported(slot, before);
        }
        finally { host.Free(); }
    }

    private static void Hold(EnhancedInput host, InputUser user, Key key, int ticks, bool release)
    {
        user.Feed(Rig.KeyEvent(key, true));
        for (int i = 0; i < ticks; i++) host.Tick(Rig.Dt);
        if (!release) return;
        user.Feed(Rig.KeyEvent(key, false));
        host.Tick(Rig.Dt);
    }

    private static void AssertReported(ExtensionSlot slot, long before)
    {
        Assert.True(ExtensionFaults.Count > before, $"{slot}: the fault was reported");
        Assert.Contains(ExtensionFaults.Recent, f => f.Slot == slot && f.Exception is HostileExtensionException);
    }

    private sealed class HostileBackend : InputBackend
    {
        public bool Attaching { get; set; }
        public override string Name => "hostile";
        public override void Attached()
        {
            AddDevice("hostile", 0, Name);
            Post(() => throw new HostileExtensionException("posted"));
        }
        public override void Poll(double delta) => throw new HostileExtensionException(nameof(Poll));
        public override bool HandleEvent(InputEvent @event) => throw new HostileExtensionException(nameof(HandleEvent));
        public override InputDeviceLayout DescribeDevice(InputDeviceInfo device) => throw new HostileExtensionException(nameof(DescribeDevice));
        public override void Rumble(InputDeviceInfo device, float weak, float strong, float seconds) => throw new HostileExtensionException(nameof(Rumble));
        public override void SetForceFeedback(InputDeviceInfo device, ForceFeedback force) => throw new HostileExtensionException(nameof(SetForceFeedback));
    }

    // A backend that throws from every member: the host keeps ticking, keys still reach users, its device reads as unknown.
    private static void BackendScenario()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("ext_backend_jump");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("ext_backend", Make.Bind(jump, Key.Space)));
            var backend = new HostileBackend();
            host.AddBackend(backend);
            long before = ExtensionFaults.Count;
            host.FeedEvent(Rig.KeyEvent(Key.Space, true), IntakeStage.Direct, null, viaRelay: false);
            user.Feed(Rig.KeyEvent(Key.Space, true));
            for (int i = 0; i < 3; i++) host.Tick(Rig.Dt);
            Assert.True(user.IsTriggered(jump), "a backend that throws does not stop other input");
            var device = host.Devices.FirstOrDefault(d => d.Backend == backend);
            Assert.NotNull(device);
            Assert.Null(device.Layout);   // DescribeDevice threw: unknown
            user.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(Rig.Dt);
            Assert.False(user.IsTriggered(jump));
            AssertReported(ExtensionSlot.Backend, before);
            foreach (var member in new[] { nameof(InputBackend.Poll), nameof(InputBackend.HandleEvent), nameof(InputBackend.DescribeDevice), "posted action" })
                Assert.Contains(ExtensionFaults.Recent, f => f.Slot == ExtensionSlot.Backend && f.Member == member);
            host.RemoveBackend(backend);
        }
        finally { host.Free(); }
    }

    private sealed class HostileTracker : IEyeTracker
    {
        public string Name => "hostile eyes";
        public bool IsAvailable => true;
        public bool IsUserPresent => throw new HostileExtensionException(nameof(IsUserPresent));
        public bool TryGetGaze(out Vector2 screen) => throw new HostileExtensionException(nameof(TryGetGaze));
        public bool TryGetHead(out Vector3 position, out Quaternion rotation) => throw new HostileExtensionException(nameof(TryGetHead));
    }

    private static void EyeTrackerScenario()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("ext_eye_jump");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("ext_eye", Make.Bind(jump, Key.Space)));
            host.AddBackend(new EyeTrackerBackend(new HostileTracker()));
            long before = ExtensionFaults.Count;
            user.Feed(Rig.KeyEvent(Key.Space, true));
            for (int i = 0; i < 3; i++) host.Tick(Rig.Dt);
            Assert.True(user.IsTriggered(jump));
            AssertReported(ExtensionSlot.Backend, before);
        }
        finally { host.Free(); }
    }

    private sealed class HostileOutput : IHapticsOutput, IAdaptiveTriggerOutput, IForceFeedbackOutput
    {
        public int Stops;
        public void StartJoypad(int device, float weak, float strong, float seconds) => throw new HostileExtensionException(nameof(StartJoypad));
        public void StopJoypad(int device)
        {
            Stops++;
            throw new HostileExtensionException(nameof(StopJoypad));
        }
        public void SetJoypadLight(int device, Color color) => throw new HostileExtensionException(nameof(SetJoypadLight));
        public void VibrateHandheld(int milliseconds, float amplitude) => throw new HostileExtensionException(nameof(VibrateHandheld));
        public void StartTriggers(int device, float left, float right, float seconds) => throw new HostileExtensionException(nameof(StartTriggers));
        public void SetTriggerResistance(int device, TriggerSide side, TriggerResistance resistance) => throw new HostileExtensionException(nameof(SetTriggerResistance));
        public void SetForceFeedback(int device, ForceFeedback force) => throw new HostileExtensionException(nameof(SetForceFeedback));
    }

    // Outputs that throw from every call: no game call or tick throws, input carries on, and stops are still attempted.
    private static void OutputScenario()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "ext-guid", "ext-serial", "DualSense Wireless Controller");
            var user = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(0)));
            var runtime = user.State.Runtime;
            var output = new HostileOutput();
            runtime.HapticsOutput = output;
            var fire = Make.Action("ext_out_fire");
            user.PushContext(Make.Context("ext_out", Make.Bind(fire, InputSource.ForJoyButton(JoyButton.A))));
            long before = ExtensionFaults.Count;

            runtime.Rumble(1f, 1f, 0.05f);
            runtime.SetForceFeedback(new ForceFeedback { Spring = 0.5f });
            runtime.SetTriggerResistance(TriggerSide.Left, TriggerResistance.Feedback(0.2f, 1f));
            runtime.SetJoypadLight(Colors.Red);
            user.Feed(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = true });
            for (int i = 0; i < 12; i++) host.Tick(Rig.Dt);   // the rumble runs out: its stop is sent
            Assert.True(user.IsTriggered(fire), "input goes on while every output throws");
            Assert.True(output.Stops > 0, "the stop was attempted");
            AssertReported(ExtensionSlot.Output, before);
        }
        finally { host.Free(); }
    }

    private sealed class HostilePayload : ICustomInputPayload
    {
        public string TypeId => "ext.hostile/v1";
        public JsonNode ToJson() => throw new HostileExtensionException(nameof(ToJson));
        public Variant ToVariant() => throw new HostileExtensionException(nameof(ToVariant));
    }

    // A payload that cannot write itself is left out of what is written; a reader that throws skips the entry.
    private static void PayloadScenario()
    {
        long before = ExtensionFaults.Count;
        Assert.Null(CustomPayloads.Write(new HostilePayload()));
        var value = ActionValue.FromCustom(new HostilePayload(), ActionValueFlags.None);
        var data = ScriptValues.CustomData(value);
        Assert.Equal(Variant.Type.Nil, data["payload"].VariantType);
        CustomPayloads.Register("ext.hostile/v1", _ => throw new HostileExtensionException("reader"));
        try { Assert.Null(CustomPayloads.Read("ext.hostile/v1", new JsonObject())); }
        finally { CustomPayloads.Unregister("ext.hostile/v1"); }
        AssertReported(ExtensionSlot.Payload, before);
        Assert.Equal(3, ExtensionFaults.Count - before);
    }

    private sealed class HostileObserver : IRawInputObserver
    {
        public void OnChannelSet(in SourceKey key, Vector4 value, ulong usec) => throw new HostileExtensionException(nameof(OnChannelSet));
    }

    private static void ObserverScenario()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("ext_obs_jump");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("ext_obs", Make.Bind(jump, Key.Space)));
            user.State.Runtime.Raw.Observer = new HostileObserver();
            long before = ExtensionFaults.Count;
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            Assert.True(user.IsTriggered(jump), "an observer that throws does not change input");
            user.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(Rig.Dt);
            Assert.False(user.IsTriggered(jump));
            AssertReported(ExtensionSlot.Observer, before);
        }
        finally { host.Free(); }
    }

    // ------------------------------------------------------------------
    //  The fault record itself
    // ------------------------------------------------------------------

    [Fact]
    public void EachDistinctFault_IsCountedEveryTime_KeptBounded_AndAHandlerThatThrowsIsIgnored()
    {
        ExtensionFaults.Clear();
        int raised = 0;
        System.Action<ExtensionFault> counting = _ => raised++;
        System.Action<ExtensionFault> throwing = _ => throw new HostileExtensionException("handler");
        ExtensionFaults.Raised += counting;
        ExtensionFaults.Raised += throwing;
        try
        {
            for (int i = 0; i < ExtensionFaults.RecentCapacity + 5; i++)
                ExtensionFaults.Report(ExtensionSlot.Modifier, new HostileModifier(), "Apply", new HostileExtensionException("Apply"));
            Assert.Equal(ExtensionFaults.RecentCapacity + 5, ExtensionFaults.Count);
            Assert.Equal(ExtensionFaults.RecentCapacity, ExtensionFaults.Recent.Count);
            Assert.Equal(ExtensionFaults.RecentCapacity + 5, raised);
            Assert.Equal(typeof(HostileModifier), ExtensionFaults.Recent[0].ExtensionType);
        }
        finally
        {
            ExtensionFaults.Raised -= counting;
            ExtensionFaults.Raised -= throwing;
            ExtensionFaults.Clear();
        }
    }
}
