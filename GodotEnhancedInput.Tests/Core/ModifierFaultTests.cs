using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>A modifier that passes values through until it is told to throw.</summary>
public partial class FlakyModifier : InputModifier
{
    public bool Fail { get; set; }
    public override Vector4 Apply(Vector4 value, in ModifierContext context)
        => Fail ? throw new HostileExtensionException(nameof(Apply)) : value;
    public override ValueField SupportedFieldsFor(ActionValueKind kind)
        => ValueFields.IsStructured(kind) ? ValueField.Position : base.SupportedFieldsFor(kind);
}

/// <summary>A modifier that adds one to X: after a failed modifier in a chain it would turn "no input" into input.</summary>
public partial class PlusOneModifier : InputModifier
{
    public override Vector4 Apply(Vector4 value, in ModifierContext context) => value + new Vector4(1f, 0f, 0f, 0f);
}

/// <summary>
/// A modifier that throws fails closed (docs/extensions.md, "Faults"): its binding gives no input and the action is cut
/// off with <see cref="InputEndReason.ExtensionFault"/>, never released. A release, a charge released or a later modifier
/// in the chain must not turn the fault into input.
/// </summary>
[Collection("Godot")]
public sealed class ModifierFaultTests
{
    private sealed class Rig2 : System.IDisposable
    {
        public readonly EnhancedInput Host = new() { TickMode = TickMode.Manual };
        public readonly InputUser User;
        public Rig2(params ActionBinding[] bindings)
        {
            User = Host.CreateUser(InputRoute.Manual());
            User.PushContext(Make.Context("faults", bindings));
            ExtensionFaults.Clear();
        }
        public void Press(Key key, bool down) => User.Feed(Rig.KeyEvent(key, down));
        public void Tick(int n = 1) { for (int i = 0; i < n; i++) Host.Tick(Rig.Dt); }
        public void Dispose() { Host.Free(); ExtensionFaults.Clear(); }
    }

    // Collects every event the action raised across ticks.
    private static ActionEvents Ticks(Rig2 rig, EnhancedInputAction action, int n)
    {
        var seen = ActionEvents.None;
        for (int i = 0; i < n; i++)
        {
            rig.Tick();
            seen |= rig.User.GetState(action).Events;
        }
        return seen;
    }

    [Fact]
    public void AReleaseTrigger_DoesNotFire_WhenItsModifierThrowsWhileHeld()
    {
        var fire = Make.Action("fault_release");
        var flaky = new FlakyModifier();
        using var rig = new Rig2(Make.Bind(fire, Key.Space, flaky, new ReleasedTrigger()));
        rig.Press(Key.Space, true);
        Ticks(rig, fire, 2);
        Assert.Equal(TriggerPhase.Ongoing, rig.User.GetState(fire).Phase);
        flaky.Fail = true;
        var seen = Ticks(rig, fire, 3);
        Assert.Equal(ActionEvents.None, seen & ActionEvents.Triggered);
        Assert.Equal(TriggerPhase.Idle, rig.User.GetState(fire).Phase);
        Assert.Equal(InputEndReason.ExtensionFault, rig.User.GetState(fire).EndReason);
        Assert.NotEqual(0, (int)(seen & ActionEvents.Canceled));

        // Recovering while still held is a fresh press, not a release of the old one.
        flaky.Fail = false;
        seen = Ticks(rig, fire, 2);
        Assert.Equal(ActionEvents.None, seen & ActionEvents.Triggered);
        rig.Press(Key.Space, false);
        Assert.NotEqual(0, (int)(Ticks(rig, fire, 1) & ActionEvents.Triggered));   // a real release still fires
    }

    // Every built-in trigger, found by reflection so a new one is covered without touching this test: while its
    // binding's modifier throws, the action never fires, whatever the trigger does on a release (tap, released, changed).
    public static IEnumerable<object[]> BuiltInTriggers => typeof(InputTrigger).Assembly.GetTypes()
        .Where(t => typeof(InputTrigger).IsAssignableFrom(t) && !t.IsAbstract && t.IsPublic && t.GetConstructor(System.Type.EmptyTypes) != null)
        .OrderBy(t => t.Name, System.StringComparer.Ordinal)
        .Select(t => new object[] { t.Name });

    [Theory]
    [MemberData(nameof(BuiltInTriggers))]
    public void NoBuiltInTrigger_FiresOnAModifierFault(string trigger)
    {
        var type = typeof(InputTrigger).Assembly.GetTypes().Single(t => t.Name == trigger && typeof(InputTrigger).IsAssignableFrom(t));
        foreach (int heldTicks in new[] { 1, 3, 40 })   // a tap, a short press, past every default hold time
        {
            var action = Make.Action($"fault_{trigger.ToLowerInvariant()}_{heldTicks}");
            var flaky = new FlakyModifier();
            using var rig = new Rig2(Make.Bind(action, Key.Space, flaky, (InputTrigger)System.Activator.CreateInstance(type)));
            rig.Press(Key.Space, true);
            Ticks(rig, action, heldTicks);
            flaky.Fail = true;
            for (int i = 0; i < 3; i++)
            {
                rig.Tick();
                var state = rig.User.GetState(action);
                Assert.True((state.Events & ActionEvents.Triggered) == 0, $"{trigger} after {heldTicks} ticks held: fired on the fault (tick {i})");
                Assert.NotEqual(TriggerPhase.Triggered, state.Phase);
            }
            rig.Press(Key.Space, false);   // released while still faulted: nothing either
            Assert.Equal(ActionEvents.None, Ticks(rig, action, 2) & ActionEvents.Triggered);
        }
    }

    [Fact]
    public void AChargeReleased_DoesNotFire_WhenItsModifierThrowsAfterCharging()
    {
        var charge = Make.Action("fault_charge");
        var flaky = new FlakyModifier();
        using var rig = new Rig2(Make.Bind(charge, Key.Space, flaky, new HoldTrigger { HoldSeconds = 0.05f, FireOnRelease = true }));
        rig.Press(Key.Space, true);
        Ticks(rig, charge, 10);   // charged past its hold time
        flaky.Fail = true;
        var seen = Ticks(rig, charge, 3);
        Assert.Equal(ActionEvents.None, seen & ActionEvents.Triggered);
        Assert.Equal(InputEndReason.ExtensionFault, rig.User.GetState(charge).EndReason);
    }

    [Fact]
    public void AnActionModifierThatThrows_DoesNotFireTheActionsReleaseTrigger()
    {
        var fire = Make.Action("fault_action_release");
        var flaky = new FlakyModifier();
        fire.Modifiers.Add(flaky);
        fire.Triggers.Add(new ReleasedTrigger());
        using var rig = new Rig2(Make.Bind(fire, Key.Space));
        rig.Press(Key.Space, true);
        Ticks(rig, fire, 2);
        flaky.Fail = true;
        var seen = Ticks(rig, fire, 3);
        Assert.Equal(ActionEvents.None, seen & ActionEvents.Triggered);
        Assert.Equal(InputEndReason.ExtensionFault, rig.User.GetState(fire).EndReason);
    }

    [Fact]
    public void ALaterModifierInTheChain_CannotTurnAFaultIntoInput()
    {
        var fire = Make.Action("fault_chain");
        var flaky = new FlakyModifier { Fail = true };
        using var rig = new Rig2(Make.Bind(fire, Key.Space, flaky, new PlusOneModifier()));
        var seen = Ticks(rig, fire, 3);   // the key is not even pressed: +1 alone would fire it
        Assert.Equal(ActionEvents.None, seen & (ActionEvents.Started | ActionEvents.Triggered));
        rig.Press(Key.Space, true);
        seen = Ticks(rig, fire, 3);
        Assert.Equal(ActionEvents.None, seen & (ActionEvents.Started | ActionEvents.Triggered));
        Assert.False(rig.User.IsTriggered(fire));
        Assert.True(ExtensionFaults.Count > 0);
    }

    [Fact]
    public void AModifierThatThrowsAfterTheActionTriggered_CancelsIt_NotCompletes()
    {
        var hold = Make.Action("fault_after");
        var flaky = new FlakyModifier();
        using var rig = new Rig2(Make.Bind(hold, Key.Space, flaky));
        rig.Press(Key.Space, true);
        Ticks(rig, hold, 2);
        Assert.True(rig.User.IsTriggered(hold));
        flaky.Fail = true;
        var seen = Ticks(rig, hold, 2);
        Assert.False(rig.User.IsTriggered(hold));
        Assert.Equal(ActionEvents.None, seen & ActionEvents.Completed);
        Assert.NotEqual(0, (int)(seen & ActionEvents.Canceled));
        Assert.Equal(InputEndReason.ExtensionFault, rig.User.GetState(hold).EndReason);
    }

    [Fact]
    public void AStructuredActionsModifierThatThrows_LeavesNoReading_AndDoesNotFireItsReleaseTrigger()
    {
        var head = Make.Action("fault_pose", ActionValueKind.Pose3D);
        var flaky = new FlakyModifier { Field = ValueField.Position };
        head.Modifiers.Add(flaky);
        head.Triggers.Add(new ReleasedTrigger());
        using var rig = new Rig2(Make.Bind(head, InputSource.ForVirtual("fault_head")));
        var pose = ActionValue.FromPose(new InputPose
        { Position = new Vector3(0, 1.7f, 0), Rotation = Quaternion.Identity, Tracking = TrackingFlags.Position | TrackingFlags.Rotation });
        ActionEvents Held(int ticks)   // an injection lasts one tick: inject every tick to hold the pose
        {
            var events = ActionEvents.None;
            for (int i = 0; i < ticks; i++)
            {
                rig.User.Inject(head, pose);
                rig.Tick();
                events |= rig.User.GetState(head).Events;
            }
            return events;
        }
        Held(2);
        Assert.Equal(TriggerPhase.Ongoing, rig.User.GetState(head).Phase);
        flaky.Fail = true;
        var seen = Held(2);
        Assert.Equal(ActionEvents.None, seen & ActionEvents.Triggered);
        var value = rig.User.GetState(head).Value;
        Assert.False(value.IsPresent, "a faulted structured value is no reading, not a zeroed reading that still says it is tracked");
        Assert.Equal(InputEndReason.ExtensionFault, rig.User.GetState(head).EndReason);
    }
}
