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

// The same points with every member a third party can override throwing: what the plugin reads besides the main
// call (a trigger's Role, what a stage says it reads, the fields a modifier supports...) must be isolated too.
// ExtensionContractTests.EveryAllThrowingStage_OverridesEveryOverridableMember keeps them complete.
public partial class AllThrowingModifier : InputModifier
{
    // BindingEditing.ModifierTypesFor (the editor's modifier list) makes a sample of every modifier type in the loaded
    // assemblies and asks it what it supports, outside any evaluation: a throw there goes to that call (reported to the
    // owner, Step 7, not decided). So a sample made that way is not armed; the scenarios arm theirs.
    public bool Armed;

    private T Hostile<T>(string member, T unarmed) => Armed ? throw new HostileExtensionException(member) : unarmed;

    public override ValueField SupportedFieldsFor(ActionValueKind kind) => Hostile(nameof(SupportedFieldsFor), base.SupportedFieldsFor(kind));
    public override bool WorksOnRotations => Hostile(nameof(WorksOnRotations), base.WorksOnRotations);
    public override bool TreatsAsRotation(ValueField field) => Hostile(nameof(TreatsAsRotation), base.TreatsAsRotation(field));
    public override bool ReadsOtherActions => Hostile(nameof(ReadsOtherActions), base.ReadsOtherActions);
    protected override ValueField StructuredFields => Hostile(nameof(StructuredFields), base.StructuredFields);
    public override Vector4 Apply(Vector4 value, in ModifierContext context) => Hostile(nameof(Apply), value);
}

public partial class AllThrowingTrigger : InputTrigger
{
    public override bool SupportsFieldTargeting => throw new HostileExtensionException(nameof(SupportsFieldTargeting));
    public override TriggerRole Role => throw new HostileExtensionException(nameof(Role));
    public override bool ReadsOtherActions => throw new HostileExtensionException(nameof(ReadsOtherActions));
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated) => throw new HostileExtensionException(nameof(Update));
    public override bool TryGetProgress(in TriggerContext context, out TriggerProgress progress) => throw new HostileExtensionException(nameof(TryGetProgress));
}

public partial class AllThrowingCondition : InputCondition
{
    public override bool Evaluate(in ConditionContext context) => throw new HostileExtensionException(nameof(Evaluate));
    public override bool ReadsOtherActions => throw new HostileExtensionException(nameof(ReadsOtherActions));
    public override void CollectActions(List<EnhancedInputAction> into) => throw new HostileExtensionException(nameof(CollectActions));
    public override void CollectConditions(List<InputCondition> into) => throw new HostileExtensionException(nameof(CollectConditions));
    public override string Describe() => throw new HostileExtensionException(nameof(Describe));
}

public partial class AllThrowingNode : SequenceNode
{
    // InputSequence.Chain lays the sequence out by reading these, called directly by the author, so a throw there is
    // the author's own call failing (a direct call keeps its contract). The scenario arms the node after building.
    public bool Armed = true;

    public override bool HasWindow => throw new HostileExtensionException(nameof(HasWindow));
    public override bool TakesValue => Armed ? throw new HostileExtensionException(nameof(TakesValue)) : false;
    public override ActionValueKind? StepValueKind => Armed ? throw new HostileExtensionException(nameof(StepValueKind)) : null;
    public override bool ReadsOtherActions => throw new HostileExtensionException(nameof(ReadsOtherActions));
    public override void CollectActions(List<EnhancedInputAction> into) => throw new HostileExtensionException(nameof(CollectActions));
    public override void Enter(in SequenceContext context, NodeRun run) => throw new HostileExtensionException(nameof(Enter));
    public override NodeResult Update(in SequenceContext context, NodeRun run) => throw new HostileExtensionException(nameof(Update));
    public override string Describe() => throw new HostileExtensionException(nameof(Describe));
}

/// <summary>
/// The third-party extension contract (docs/modifiers.md, "When a stage of your own fails"; docs/backends.md, "When a
/// backend call fails"), checked for every extension point the plugin has:
/// a hostile implementation (every member throws) is put in its slot on one user, and the test proves that ticking never
/// throws, that input everywhere else carries on, that the hostile action never fires or stays held, and that the failure
/// is logged (once per run). A new public abstract class or interface fails
/// <see cref="EveryExtensionPoint_HasAHostileScenario"/> until it gets a scenario here (or a reason it needs none).
/// </summary>
[Collection("Godot")]
public sealed class ExtensionContractTests
{
    // Every implementable public extension point, with the scenario that puts a hostile one in its slot.
    private static readonly Dictionary<System.Type, System.Action> Scenarios = new()
    {
        [typeof(InputModifier)] = () =>
        {
            StageScenario("Modifier", a => Make.Bind(a, Key.Space, new HostileModifier()));
            StageScenario("Modifier", a => Make.Bind(a, Key.Space, new AllThrowingModifier { Armed = true }));
            StageScenario("Modifier", a => { a.Modifiers.Add(new AllThrowingModifier { Armed = true }); return Make.Bind(a, Key.Space); });
        },
        [typeof(InputTrigger)] = () =>
        {
            foreach (var role in new[] { TriggerRole.Explicit, TriggerRole.Implicit, TriggerRole.Blocker })
                StageScenario("Trigger", a => Make.Bind(a, Key.Space, new HostileTrigger { RoleOf = role }));
            StageScenario("Trigger", a => Make.Bind(a, Key.Space, new AllThrowingTrigger()));
            StageScenario("Trigger", a => { a.Triggers.Add(new AllThrowingTrigger()); return Make.Bind(a, Key.Space); });
            StageScenario("Trigger", a => Make.Bind(a, Key.Space, new TriggerGroup { Triggers = { new AllThrowingTrigger() } }));
        },
        [typeof(InputCondition)] = () =>
        {
            foreach (var mode in System.Enum.GetValues<ConditionTriggerMode>())
                StageScenario("Condition", a => Make.Bind(a, Key.Space, new ConditionTrigger { Condition = new HostileCondition(), Mode = mode }));
            StageScenario("Condition", a => Make.Bind(a, Key.Space,
                new ConditionTrigger { Condition = new NotCondition { Condition = new HostileCondition() }, Mode = ConditionTriggerMode.Fire }));
            StageScenario("Condition", a => Make.Bind(a, Key.Space, new ConditionTrigger { Condition = new AllThrowingCondition() }));
            StageScenario("Condition", a => Make.Bind(a, Key.Space,
                new ConditionTrigger { Condition = new AllOfCondition { Conditions = { new AllThrowingCondition() } } }));
        },
        [typeof(SequenceNode)] = () =>
        {
            foreach (bool onEnter in new[] { false, true })
                StageScenario("SequenceNode", a => Make.Bind(a, Key.Space,
                    new SequenceTrigger { Sequence = InputSequence.Chain(new HostileNode { ThrowOnEnter = onEnter }, Make.Step(Make.Action("ext_step"))) }));
            StageScenario("SequenceNode", a =>
            {
                var node = new AllThrowingNode { Armed = false };
                var sequence = InputSequence.Chain(node, Make.Step(Make.Action("ext_step")));
                node.Armed = true;
                return Make.Bind(a, Key.Space, new SequenceTrigger { Sequence = sequence });
            });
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

    // Each extension class and the hostile one that must override everything a third party can override in it.
    private static readonly (System.Type Base, System.Type Hostile)[] AllThrowing =
    {
        (typeof(InputModifier), typeof(AllThrowingModifier)),
        (typeof(InputTrigger), typeof(AllThrowingTrigger)),
        (typeof(InputCondition), typeof(AllThrowingCondition)),
        (typeof(SequenceNode), typeof(AllThrowingNode)),
        (typeof(InputBackend), typeof(HostileBackend)),
    };

    // Overridable members a hostile class leaves alone, and why throwing from them is not isolated.
    private static readonly Dictionary<string, string> NotIsolated = new()
    {
        ["InputBackend.Name"] = "the backend's identity, read when it registers devices and in log text; it must not throw",
        ["InputBackend.Namespace"] = "the backend's identity, read when it registers devices from its own code; it must not throw",
        ["InputBackend.MaxPendingPosts"] = "a constant read under the post lock, from the backend's own threads",
        ["InputBackend.Attached"] = "AddBackend removes the backend again and rethrows to the game, which asked for it (docs/backends.md, lifecycle)",
    };

    [Fact]
    public void EveryAllThrowingStage_OverridesEveryOverridableMember()
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var missing = new List<string>();
        foreach (var (baseType, hostile) in AllThrowing)
        {
            var overridable = baseType.GetMethods(all)
                .Where(m => (m.IsVirtual || m.IsAbstract) && !m.IsFinal && (m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly))
                .Where(m => m.GetBaseDefinition().DeclaringType?.Assembly == baseType.Assembly)
                .Where(m => !m.Name.StartsWith('_'))   // Godot's own callbacks (_ValidateProperty...)
                .Select(m => m.GetBaseDefinition());
            foreach (var member in overridable)
            {
                string name = $"{baseType.Name}.{(member.IsSpecialName ? member.Name[4..] : member.Name)}";
                if (NotIsolated.ContainsKey(name)) continue;
                bool overridden = hostile.GetMethods(all).Any(m => m.DeclaringType == hostile && m.GetBaseDefinition() == member);
                if (!overridden) missing.Add($"{hostile.Name} does not override {name}");
            }
        }
        Assert.True(missing.Count == 0, "Every member a third party can override needs to throw in its all-throwing extension, so the scenarios prove it is isolated (or a reason in NotIsolated):\n" + string.Join("\n", missing.Distinct()));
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
    public void AHostileExtension_NeverStopsInput_AndIsLogged(string point) => Scenarios.Single(p => p.Key.Name == point).Value();

    // ------------------------------------------------------------------
    //  Scenarios
    // ------------------------------------------------------------------

    // One user's binding holds the hostile stage; the same user's other action and a second user must work all along,
    // and the hostile action must never fire nor be left held.
    private static void StageScenario(string slot, System.Func<EnhancedInputAction, ActionBinding> hostile, bool pressStep = false)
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
            Assert.True(first.State.Runtime.StageFaultsLogged > 0, $"{slot}: the failure was logged");
            Assert.True(first.State.Runtime.StageFaultsLogged <= 2, $"{slot}: logged once per run, not every tick ({first.State.Runtime.StageFaultsLogged})");
            Assert.Equal(0, second.State.Runtime.StageFaultsLogged);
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

    internal sealed class HostileBackend : InputBackend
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
        public override void Detached() => throw new HostileExtensionException(nameof(Detached));
        public override void Rumble(InputDeviceInfo device, float weak, float strong, float seconds, float frequency) => throw new HostileExtensionException(nameof(Rumble));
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
            Assert.Equal(3, host.BackendFaults.Logged);   // Poll, HandleEvent and DescribeDevice, once each
            // Detached throws: the backend is removed all the same, and the exception reaches the caller (its direct contract).
            Assert.Throws<HostileExtensionException>(() => host.RemoveBackend(backend));
            Assert.DoesNotContain(backend, host.Backends);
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
            user.Feed(Rig.KeyEvent(Key.Space, true));
            for (int i = 0; i < 3; i++) host.Tick(Rig.Dt);
            Assert.True(user.IsTriggered(jump));
            Assert.True(host.BackendFaults.Logged > 0, "the tracker's failure was logged");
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

            runtime.Rumble(1f, 1f, 0.05f);
            runtime.SetForceFeedback(new ForceFeedback { Spring = 0.5f });
            runtime.SetTriggerResistance(TriggerSide.Left, TriggerResistance.Feedback(0.2f, 1f));
            runtime.SetJoypadLight(Colors.Red);
            user.Feed(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = true });
            for (int i = 0; i < 12; i++) host.Tick(Rig.Dt);   // the rumble runs out: its stop is sent
            Assert.True(user.IsTriggered(fire), "input goes on while every output throws");
            Assert.True(output.Stops > 0, "the stop was attempted");
            Assert.True(runtime.OutputFaultLog.Logged > 0, "the output's failures were logged");
        }
        finally { host.Free(); }
    }

    private sealed class HostilePayload : ICustomInputPayload
    {
        public string TypeId => "ext.hostile/v1";
        public JsonNode ToJson() => throw new HostileExtensionException(nameof(ToJson));
        public Variant ToVariant() => throw new HostileExtensionException(nameof(ToVariant));
    }

    // A payload whose ToJson or ToVariant throws (D3 of the Step 7 closure, #148): writing it directly throws its own
    // exception, a save of a recording or a trace is refused with nothing written (PayloadSaveIntegrityTests), and a
    // script reading the value's custom data is refused through the script-call convention (an InvalidOperationException
    // the generated form reports). A reader that throws while loading skips the entry.
    private static void PayloadScenario()
    {
        Assert.Throws<HostileExtensionException>(() => CustomPayloads.Write(new HostilePayload()));
        var value = ActionValue.FromCustom(new HostilePayload(), ActionValueFlags.None);
        Assert.IsType<HostileExtensionException>(Assert.Throws<System.InvalidOperationException>(() => ScriptValues.CustomData(value)).InnerException);
        CustomPayloads.Register("ext.hostile/v1", _ => throw new HostileExtensionException("reader"));
        try { Assert.Null(CustomPayloads.Read("ext.hostile/v1", new JsonObject())); }
        finally { CustomPayloads.Unregister("ext.hostile/v1"); }
    }

    private sealed class HostileObserver : IRawInputObserver
    {
        public bool Fail = true;
        public int Seen;
        public void OnChannelSet(in SourceKey key, Vector4 value, ulong usec)
        {
            if (Fail) throw new HostileExtensionException(nameof(OnChannelSet));
            Seen++;
        }
    }

    // An observer that throws (D4 of the Step 7 closure, #149) is logged once while it keeps failing, and the channel is
    // written all the same: with keyboard, pad and mouse input, the user it watches evaluates, records and raises events
    // exactly as a user without one fed the same input, and the other user is not touched. Once it works again it gets
    // every write, and that is logged once.
    private static void ObserverScenario()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var logs = new List<string>[2];
            var users = new InputUser[2];
            var recordings = new InputRecording[2];
            for (int u = 0; u < 2; u++)
            {
                var jump = Make.Action($"ext_obs_jump{u}");
                var fire = Make.Action($"ext_obs_fire{u}");
                var shoot = Make.Action($"ext_obs_shoot{u}");
                users[u] = host.CreateUser(InputRoute.Manual());
                users[u].PushContext(Make.Context("ext_obs", Make.Bind(jump, Key.Space), Make.Bind(fire, InputSource.ForJoyButton(JoyButton.A)),
                    Make.Bind(shoot, InputSource.ForMouseButton(MouseButton.Left))));
                var log = logs[u] = new List<string>();
                users[u].ActionEvent += e => log.Add($"{e.Action.Name.TrimEnd('0', '1')}:{e.Event}");
                recordings[u] = users[u].Recording.Start();
            }
            var observer = new HostileObserver();
            var raw = users[0].State.Runtime.Raw;
            raw.Observer = observer;
            InputEvent[] frames =
            {
                Rig.KeyEvent(Key.Space, true),
                new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = true },
                new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true },
                Rig.KeyEvent(Key.Space, false),
                new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = false },
                new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false },
            };
            void Play(int from, int to)
            {
                for (int f = from; f < to; f++)
                {
                    foreach (var user in users) user.Feed(frames[f]);
                    host.Tick(Rig.Dt);
                }
            }
            Play(0, 3);
            Assert.Equal(logs[1], logs[0]);
            Assert.Contains("ext_obs_fire:Started", logs[0]);   // the pad is listed though the observer threw at its press
            Assert.Equal(1, raw.ObserverFaultsLogged);

            observer.Fail = false;
            Play(3, 6);
            Assert.Equal(logs[1], logs[0]);
            Assert.True(observer.Seen >= 3, "it gets the writes again");
            Assert.Equal(1, raw.ObserverRecoveriesLogged);
            for (int u = 0; u < 2; u++) users[u].Recording.Stop();
            Assert.Equal(recordings[1].Ticks.Select(t => t.Inputs.Count), recordings[0].Ticks.Select(t => t.Inputs.Count));
        }
        finally { host.Free(); }
    }
}
