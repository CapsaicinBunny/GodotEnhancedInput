using Godot;
using GodotEnhancedInput.Tests.Core;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// V1.0 API stabilization (PR #50): the behaviour the reviews asked to pin down — triggers switched on at run time,
/// disabled triggers and groups on structured values, group cycles and release holds, backend-device haptics, former
/// ids in generated views, every event-argument subscription, and GDScript on_ongoing.
/// </summary>
[Collection("Godot")]
public sealed class ApiStabilizationTests
{
    private static InputEventKey KeyEvent(Key key, bool pressed) => new() { Keycode = key, PhysicalKeycode = key, Pressed = pressed };

    // ---- Scheduling: a disabled reader is still scheduled, so switching it on needs no new plan ----

    [Fact]
    public void ADisabledReader_SwitchedOnAtRunTime_SeesAnUpstreamEventWithinTheTick()
    {
        var upstream = Make.Action("Upstream");
        var downstream = Make.Action("Downstream");
        var chord = new ConditionTrigger { Condition = new ActionTriggeredCondition { Action = upstream }, Mode = ConditionTriggerMode.Fire, Enabled = false };
        using var rig = new Rig().Add(Make.Context("Gameplay", Make.Bind(downstream, Key.D, chord), Make.Bind(upstream, Key.A, new PressedTrigger())));
        rig.Press(Key.A).Release(Key.A).Tick();
        Assert.False(rig.Player.WasTriggered(downstream), "disabled: it reads nothing");

        chord.Enabled = true;
        rig.Tick();
        rig.Press(Key.A).Release(Key.A).Tick();
        Assert.True(rig.Player.WasTriggered(downstream), "switched on, it sees the press within the same tick");
    }

    // A binding's only trigger, disabled, leaves the binding with none: its memory is still cleared, so a hold switched back
    // on while held starts again instead of carrying its time over.
    [Fact]
    public void ASoleTriggerDisabled_ClearsItsMemory_EvenThoughTheBindingThenHasNone()
    {
        var charge = Make.Action("Charge");
        var hold = new HoldTrigger { HoldSeconds = 0.3f };
        using var rig = new Rig().Add(Make.Context("Gameplay", Make.Bind(charge, Key.C, hold)));
        rig.Press(Key.C).TickFor(0.2);
        hold.Enabled = false;
        rig.Tick();
        Assert.True(rig.Player.IsTriggered(charge), "no enabled trigger: the binding fires on its value");
        hold.Enabled = true;
        rig.TickFor(0.2);
        Assert.False(rig.Player.IsTriggered(charge), "the hold started again when switched back on");
        rig.TickFor(0.15);
        Assert.True(rig.Player.IsTriggered(charge));
    }

    // ---- Structured values: a set whose triggers are all disabled, and an empty group, go by the sample's actuation ----

    [Fact]
    public void DisabledTriggersAndEmptyGroups_OnAStructuredValue_GoByWhetherItIsActuated()
    {
        var down = ActionValue.FromTouch(new TouchContact { Position = Vector2.Zero, Phase = ContactPhase.Stationary });   // at the origin, but down
        var up = ActionValue.FromTouch(new TouchContact { Position = new Vector2(5, 5), Phase = ContactPhase.Ended });
        TriggerPhase Evaluate(InputTrigger trigger, in ActionValue sample)
            => TriggerSet.Evaluate(new[] { trigger }, new[] { new TriggerMemory() }, sample, Rig.Dt);

        var disabled = new DownTrigger { Enabled = false };
        Assert.Equal(TriggerPhase.Triggered, Evaluate(disabled, down));
        Assert.Equal(TriggerPhase.Idle, Evaluate(disabled, up));
        var emptyGroup = TriggerGroup.Of(TriggerGroupMode.All, new DownTrigger { Enabled = false });
        Assert.Equal(TriggerPhase.Triggered, Evaluate(emptyGroup, down));
        Assert.Equal(TriggerPhase.Idle, Evaluate(emptyGroup, up));
        Assert.Equal(TriggerPhase.Triggered, TriggerSet.Evaluate(System.Array.Empty<InputTrigger>(), System.Array.Empty<TriggerMemory>(), down, Rig.Dt));   // the same as no triggers
    }

    // ---- Groups: a cycle through two groups, and a release hold inside a group ----

    [Fact]
    public void TwoGroupsHoldingEachOther_StayIdle_AndTheValidatorReportsIt()
    {
        var a = TriggerGroup.Of(TriggerGroupMode.Any);
        var b = TriggerGroup.Of(TriggerGroupMode.Any, a);
        a.Triggers.Add(b);
        Assert.Equal(TriggerPhase.Idle, TriggerSet.Evaluate(new InputTrigger[] { a }, new[] { new TriggerMemory() }, Vector3.Right, ActionValueKind.Digital, Rig.Dt));
        Assert.False(a.ReadsOtherActions);
        var action = Make.Action("Fire");
        var issues = BindingValidator.Validate(new[] { Make.Context("C", Make.Bind(action, Key.F, a)) });
        Assert.Contains(issues, i => i.Rule == IssueRules.TriggerGroupCycle);
    }

    [Fact]
    public void AReleaseHoldInsideAGroup_FiresOnEveryValidRelease_AndNotOnAnEarlyOne()
    {
        var charge = Make.Action("Charge");
        var hold = new HoldTrigger { HoldSeconds = 0.2f, FireOnRelease = true };
        using var rig = new Rig().Add(Make.Context("Gameplay", Make.Bind(charge, Key.C, TriggerGroup.Of(TriggerGroupMode.All, hold))));
        for (int round = 0; round < 3; round++)
        {
            rig.Press(Key.C).TickFor(0.25);   // held past the 0.2 s
            rig.Release(Key.C).Tick();
            Assert.True(rig.Player.WasTriggered(charge), $"round {round}: held long enough, then released");
            rig.Tick(10);   // idle long enough for anything that settles to settle
        }
        rig.Press(Key.C).Tick(2);
        rig.Release(Key.C).Tick();
        Assert.False(rig.Player.WasTriggered(charge), "released too early");
    }

    // ---- Haptics: a backend device the user owns, reached through its InputDeviceInfo ----

    private sealed class HapticBackend : InputBackend
    {
        public readonly List<string> Calls = new();
        public override string Name => "haptic";
        public override void Attached() => AddDevice("glove", 0, "Glove", "glove-guid");
        public override void Rumble(InputDeviceInfo device, float weak, float strong, float seconds) => Calls.Add($"rumble {device.Id}");
    }

    [Fact]
    public void BackendDeviceHaptics_ReachTheOwnersDevice_AndNoOneElses()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new HapticBackend();
        try
        {
            host.AddBackend(backend);
            var glove = Assert.Single(host.Devices, d => d.Backend == backend);
            var owner = host.CreateUser(InputRoute.ForDevices(glove));
            var other = host.CreateUser(InputRoute.Manual());

            Assert.Null(other.Haptics.Play(HapticEffect.Constant(1f, 1f, 1f), glove));
            Assert.Null(other.Haptics.Rumble(1f, 1f, 1f, glove));
            Assert.False(other.Haptics.StopRumble(glove));
            host.Tick(Rig.Dt);
            Assert.Empty(backend.Calls);

            Assert.NotNull(owner.Haptics.Rumble(1f, 1f, 1f, glove));
            host.Tick(Rig.Dt);
            Assert.Contains(backend.Calls, c => c.StartsWith("rumble"));
            Assert.True(owner.Haptics.StopRumble(glove));
            Assert.False(owner.Haptics.SetLight(Colors.Red, glove), "a backend device takes no pad light");
        }
        finally { host.Free(); }
    }

    // ---- Generated views: an action renamed since generation is found by its former id ----

    [Fact]
    public void For_FindsAnActionAndContextByAFormerId()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var classConfig = ResourceLoader.Load<EnhancedInputConfig>("res://addons/godot_enhanced_input_demo/demo_input.tres", null, ResourceLoader.CacheMode.IgnoreDeep);
            var input = new GodotEnhancedInput.Demo.DemoInput(classConfig);
            var userConfig = ResourceLoader.Load<EnhancedInputConfig>("res://addons/godot_enhanced_input_demo/demo_input.tres", null, ResourceLoader.CacheMode.IgnoreDeep);
            var renamed = userConfig.FindAction(input.Jump.Id);
            renamed.FormerIds = new[] { renamed.Id };
            renamed.Id = renamed.Id + "_v2";
            var menu = userConfig.FindContext(input.Menu.Context.Id);
            menu.FormerIds = new[] { menu.Id };
            menu.Id = menu.Id + "_v2";
            var user = host.CreateUser(InputRoute.Manual());
            user.LoadConfiguration(userConfig);
            var view = input.For(user);

            Assert.Same(renamed, view.Jump);
            user.Inject(view.Jump, true);
            host.Tick(Rig.Dt);
            Assert.True(view.ReadJump());
            using var held = view.PushMenu();
            Assert.Contains(menu, user.Contexts);
        }
        finally { host.Free(); }
    }

    // ---- Subscriptions: every event-argument overload, on a user and on a scope, sees only its own event ----

    public static TheoryData<bool, ActionEvents> EveryEvent()
    {
        var data = new TheoryData<bool, ActionEvents>();
        foreach (var onScope in new[] { false, true })
            foreach (var e in new[] { ActionEvents.Started, ActionEvents.Ongoing, ActionEvents.Triggered, ActionEvents.Completed, ActionEvents.Canceled })
                data.Add(onScope, e);
        return data;
    }

    [Theory]
    [MemberData(nameof(EveryEvent))]
    public void EveryEventArgumentOverload_DeliversItsOwnEvent(bool onScope, ActionEvents expected)
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var charge = Make.Action("Charge");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("C", Make.Bind(charge, Key.C, new HoldTrigger { HoldSeconds = 0.1f })));
            var scope = user.CreateScope();
            var seen = new List<ActionEvents>();
            Action<ActionEventArgs> record = e => seen.Add(e.Event);
            using var subscription = (onScope, expected) switch
            {
                (false, ActionEvents.Started) => user.OnStarted(charge, record),
                (false, ActionEvents.Ongoing) => user.OnOngoing(charge, record),
                (false, ActionEvents.Triggered) => user.OnTriggered(charge, record),
                (false, ActionEvents.Completed) => user.OnCompleted(charge, record),
                (false, ActionEvents.Canceled) => user.OnCanceled(charge, record),
                (true, ActionEvents.Started) => scope.OnStarted(charge, record),
                (true, ActionEvents.Ongoing) => scope.OnOngoing(charge, record),
                (true, ActionEvents.Triggered) => scope.OnTriggered(charge, record),
                (true, ActionEvents.Completed) => scope.OnCompleted(charge, record),
                _ => scope.OnCanceled(charge, record),
            };
            // A full hold (started, ongoing, triggered, completed), then a short press (started, ongoing, canceled).
            user.Feed(KeyEvent(Key.C, true));
            for (int i = 0; i < 8; i++) host.Tick(Rig.Dt);
            user.Feed(KeyEvent(Key.C, false));
            host.Tick(Rig.Dt);
            user.Feed(KeyEvent(Key.C, true));
            host.Tick(Rig.Dt);
            user.Feed(KeyEvent(Key.C, false));
            host.Tick(Rig.Dt);

            Assert.NotEmpty(seen);
            Assert.All(seen, e => Assert.Equal(expected, e));
            scope.Dispose();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void BareOnOngoing_FiresWhileOngoing_AndRejectsNull()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var charge = Make.Action("Charge");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("C", Make.Bind(charge, Key.C, new HoldTrigger { HoldSeconds = 1f })));
            var scope = user.CreateScope();
            int onUser = 0, onScope = 0;
            using var a = user.OnOngoing(charge, () => onUser++);
            scope.OnOngoing(charge, () => onScope++);
            user.Feed(KeyEvent(Key.C, true));
            for (int i = 0; i < 3; i++) host.Tick(Rig.Dt);
            Assert.True(onUser > 0);
            Assert.Equal(onUser, onScope);
            Assert.Throws<ArgumentNullException>(() => user.OnOngoing(charge, (Action)null));
            Assert.Throws<ArgumentNullException>(() => scope.OnOngoing(charge, (Action)null));
            scope.Dispose();
            int before = onScope;
            host.Tick(Rig.Dt);
            Assert.Equal(before, onScope);
        }
        finally { host.Free(); }
    }

    // ---- GDScript: on_ongoing on a user and on a scope ----

    private const string OngoingSource = """
        extends RefCounted
        var on_user := 0
        var on_scope := 0
        func subscribe(user, scope, action) -> bool:
            var a = user.on_ongoing(action, func(): on_user += 1)
            var b = scope.on_ongoing(action, func(): on_scope += 1)
            return a != null and b != null and user.on_ongoing(action, 42) == null
        """;

    [Fact]
    public void GdscriptOnOngoing_OnAUserAndAScope()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var charge = Make.Action("charge");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("C", Make.Bind(charge, Key.C, new HoldTrigger { HoldSeconds = 1f })));
            var scope = user.CreateScope();
            var script = new GDScript { SourceCode = OngoingSource };
            Assert.Equal(Error.Ok, script.Reload());
            var runner = new RefCounted();
            runner.SetScript(script);
            Assert.True(runner.Call("subscribe", user, scope, charge).AsBool());
            user.Feed(KeyEvent(Key.C, true));
            for (int i = 0; i < 3; i++) host.Tick(Rig.Dt);
            Assert.True(runner.Get("on_user").AsInt32() > 0);
            Assert.True(runner.Get("on_scope").AsInt32() > 0);
            scope.Dispose();
            int before = runner.Get("on_scope").AsInt32();
            host.Tick(Rig.Dt);
            Assert.Equal(before, runner.Get("on_scope").AsInt32());
        }
        finally { host.Free(); }
    }
}
