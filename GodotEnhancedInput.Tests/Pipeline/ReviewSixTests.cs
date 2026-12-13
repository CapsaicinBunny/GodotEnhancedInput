using System;
using System.Collections.Generic;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>AUD-1 … AUD-8: the code audit's runtime findings (consumption, injections, action reads, memories).</summary>
[Collection("Godot")]
public class ReviewSixTests
{
    // ------------------------------------------------------------------
    //  AUD-1: macro steps read through their mapping's context
    // ------------------------------------------------------------------

    public static TheoryData<string> StepKinds => new() { "press", "chord", "trigger", "motion" };

    // A one-step macro on A (or the left stick pushed right, for a motion).
    private static SequenceNode StepOn(string kind) => kind switch
    {
        "chord" => new ChordNode { Inputs = new Godot.Collections.Array<InputSource> { InputSource.ForKey(Key.A) } },
        "trigger" => TriggerNode.Of(InputSource.ForKey(Key.A), new PressedTrigger()),
        "motion" => MotionNode.Of(InputSource.ForJoyStick(JoyStickSide.Left), MotionKind.Direction, Vector2.Right),
        _ => PressNode.Of(InputSource.ForKey(Key.A)),
    };

    private static InputSource ConsumedBy(string kind) => kind == "motion" ? InputSource.ForJoyStick(JoyStickSide.Left) : InputSource.ForKey(Key.A);

    private static void Perform(Rig rig, string kind, bool down)
    {
        if (kind == "motion")
        {
            rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = down ? 1f : 0f, Device = 0 });
            rig.Tick();
        }
        else if (down) rig.Press(Key.A).Tick();
        else rig.Release(Key.A).Tick();
    }

    [Theory]
    [MemberData(nameof(StepKinds))]
    public void AMacroStep_DoesNotSeeAnInputAHigherContextConsumes(string kind)
    {
        var confirm = Make.Action("confirm", kind == "motion" ? ActionValueKind.Axis2D : ActionValueKind.Digital);
        var special = Make.Action("special");
        var other = Make.Action("other");
        var menu = Make.Context("menu", Make.Bind(confirm, ConsumedBy(kind)));
        var gameplay = Make.Context("gameplay",
            Make.Bind(special, InputSource.Nothing(), new SequenceTrigger { Sequence = InputSequence.Chain(StepOn(kind)) }),
            Make.Bind(other, InputSource.Nothing(), new SequenceTrigger { Sequence = InputSequence.Chain(PressNode.Of(InputSource.ForKey(Key.B))) }));
        int fired = 0, otherFired = 0;
        using var rig = new Rig().Add(menu, priority: 100).Add(gameplay);
        rig.Player.Bind(special, ActionEvents.Triggered, _ => fired++);
        rig.Player.Bind(other, ActionEvents.Triggered, _ => otherFired++);
        rig.Tick();

        Perform(rig, kind, down: true);
        Perform(rig, kind, down: false);
        fired.Should().Be(0, "the menu above consumes the input the step reads");

        rig.Press(Key.B).Tick().Release(Key.B).Tick();
        otherFired.Should().Be(1, "an input nobody consumes still reaches the macro");

        rig.Player.ForceRemoveContext(menu);
        rig.Tick();
        Perform(rig, kind, down: true);
        fired.Should().Be(1, "with the menu gone the step reads its input again");
    }

    [Fact]
    public void AMacroStep_IgnoresAKeyHeldWhenItsContextOpened_UntilItIsReleased()
    {
        var special = Make.Action("special");
        int fired = 0;
        using var rig = new Rig();
        rig.Press(Key.A).Tick();
        rig.Add(Make.Context("gameplay", Make.Bind(special, InputSource.Nothing(),
                new SequenceTrigger { Sequence = InputSequence.Chain(new PressNode { Input = InputSource.ForKey(Key.A), Moment = PressMoment.Release }) })),
            options: new ContextOptions { IgnoreHeldSourcesUntilReleased = true });
        rig.Player.Bind(special, ActionEvents.Triggered, _ => fired++);
        rig.Tick();
        rig.Release(Key.A).Tick();
        fired.Should().Be(0, "the key that opened the context is not seen in it, so letting it go is not a release");
        rig.Press(Key.A).Tick().Release(Key.A).Tick();
        fired.Should().Be(1);
    }

    // ------------------------------------------------------------------
    //  AUD-2: a mapping limited to some controllers consumes only on those
    // ------------------------------------------------------------------

    private static InputEventJoypadButton Pad(int device, JoyButton button, bool pressed) => new() { Device = device, ButtonIndex = button, Pressed = pressed };

    [Fact]
    public void AMappingForOneMake_ConsumesTheButtonOnlyOnItsControllers()
    {
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            system.NotifyJoypadConnection(0, true, "ds", "", "DualSense Wireless Controller");
            system.NotifyJoypadConnection(1, true, "xs", "", "Xbox Series X Controller");
            var user = system.CreateUser(InputRoute.ForDevices(system.GetJoypadDevice(0), system.GetJoypadDevice(1)));
            var player = user.State.Runtime;

            var cross = Make.Action("cross");
            var a = Make.Action("a");
            var high = Make.Bind(cross, InputSource.ForJoyButton(JoyButton.A));
            high.Controllers = ControllerBrands.PlayStation;
            var low = Make.Bind(a, InputSource.ForJoyButton(JoyButton.A));
            low.Controllers = ControllerBrands.Xbox;
            player.AddContext(Make.Context("high", high), 10);
            player.AddContext(Make.Context("low", low), 0);

            system.FeedEvent(Pad(1, JoyButton.A, true));
            system.Tick(Rig.Dt);
            player.ReadBool(a).Should().BeTrue("the PlayStation mapping above does not read, so does not consume, the Xbox pad");
            player.ReadBool(cross).Should().BeFalse();
            system.FeedEvent(Pad(1, JoyButton.A, false));
            system.Tick(Rig.Dt);

            system.FeedEvent(Pad(0, JoyButton.A, true));
            system.Tick(Rig.Dt);
            player.ReadBool(cross).Should().BeTrue();
            player.ReadBool(a).Should().BeFalse("the Xbox mapping never reads a DualSense anyway");
            system.FeedEvent(Pad(0, JoyButton.A, false));
            system.Tick(Rig.Dt);

            // An unlimited mapping below: the DualSense's press is consumed above, the Xbox pad's is not.
            var any = Make.Action("any");
            player.AddContext(Make.Context("lowest", Make.Bind(any, InputSource.ForJoyButton(JoyButton.A))), -10);
            system.FeedEvent(Pad(0, JoyButton.A, true));
            system.Tick(Rig.Dt);
            player.ReadBool(any).Should().BeFalse("consumed on the DualSense by the PlayStation mapping");
            system.FeedEvent(Pad(0, JoyButton.A, false));
            system.FeedEvent(Pad(1, JoyButton.A, true));
            system.Tick(Rig.Dt);
            player.ReadBool(any).Should().BeFalse("consumed on the Xbox pad by the Xbox mapping");
            system.FeedEvent(Pad(1, JoyButton.A, false));
            system.Tick(Rig.Dt);

            // After a reconnect the Xbox pad is a DualSense: the consumption follows the controller now there.
            system.NotifyJoypadConnection(1, false, "xs", "", "Xbox Series X Controller");
            system.NotifyJoypadConnection(1, true, "ds2", "", "DualSense Wireless Controller");
            system.TransferDevice(system.GetJoypadDevice(1), user);
            system.Tick(Rig.Dt);
            system.FeedEvent(Pad(1, JoyButton.A, true));
            system.Tick(Rig.Dt);
            player.ReadBool(cross).Should().BeTrue("a DualSense now");
            player.ReadBool(a).Should().BeFalse();
        }
        finally { system.Free(); }
    }

    // ------------------------------------------------------------------
    //  AUD-3: event loops a layout makes
    // ------------------------------------------------------------------

    private static ActionEventEffect Fires(EnhancedInputAction action, ActionEventMoment when = ActionEventMoment.Triggered)
        => new() { Name = "fire", When = when, Kind = SequenceEventKind.FireAction, Action = action };

    [Fact]
    public void ALayoutWhoseEventsFireTheirOwnAction_IsAnError_AndDoesNotLoopInPlay()
    {
        var jump = EnhancedInputAction.Button("jump");
        var dash = EnhancedInputAction.Button("dash");
        var gameplay = EnhancedInputMappingContext.Create("gameplay");
        gameplay.Add(jump, InputSource.ForKey(Key.Space));
        gameplay.Add(dash, InputSource.ForKey(Key.Shift));
        var config = new EnhancedInputConfig { Name = "game" };
        config.Actions.Add(jump);
        config.Actions.Add(dash);
        config.Contexts.Add(gameplay);
        config.StartupContexts.Add(gameplay);
        var self = new InputBindingLayout { Id = "self", DisplayName = "Self" };
        self.SetActionEvents(jump, new[] { Fires(jump) });
        var pair = new InputBindingLayout { Id = "pair", DisplayName = "Pair" };
        pair.SetActionEvents(jump, new[] { Fires(dash) });
        var child = new InputBindingLayout { Id = "child", DisplayName = "Child", Parent = pair };
        child.SetActionEvents(dash, new[] { Fires(jump, ActionEventMoment.Started) });
        config.Layouts.Add(self);
        config.Layouts.Add(pair);
        config.Layouts.Add(child);

        BindingValidator.Validate(new[] { gameplay }).Should().NotContain(i => i.Rule == IssueRules.ActionEventLoop, "the actions' own events make no loop");
        var issues = InputBindingLayout.Validate(config);
        issues.Should().Contain(i => i.Layout == self && i.IsError && i.Message.Contains("jump → jump"));
        issues.Should().Contain(i => i.Layout == child && i.IsError && i.Message.Contains("jump → dash → jump"), "the parent's event and the child's close the loop together");
        issues.Should().NotContain(i => i.Layout == pair && i.Message.Contains("fire it again"), "jump firing dash alone ends there");

        foreach (var id in new[] { "self", "child" })
        {
            using var rig = new Rig();
            rig.Player.LoadConfiguration(config);
            rig.Player.SetLayout(id).Should().BeTrue();
            rig.Press(Key.Space).Tick().Release(Key.Space).Tick(20);
            rig.Player.IsTriggered(jump).Should().BeFalse($"in '{id}' the event that closes the loop is skipped");
            rig.Player.IsTriggered(dash).Should().BeFalse();
        }

        using (var rig = new Rig())
        {
            rig.Player.LoadConfiguration(config);
            rig.Player.SetLayout("pair");
            int dashes = 0;
            rig.Player.Bind(dash, ActionEvents.Started, _ => dashes++);
            rig.Press(Key.Space).Tick().Release(Key.Space).Tick(20);
            dashes.Should().Be(1, "no loop: jump fires dash, which ends");
            rig.Player.IsTriggered(jump).Should().BeFalse();
        }
    }

    // ------------------------------------------------------------------
    //  AUD-4: injections made while a tick runs, and how injected input ends
    // ------------------------------------------------------------------

    [Fact]
    public void AnInjectionFromAnEventCallback_FiresOnTheNextTick_FromTheEventOrTheFrameStep()
    {
        var press = Make.Action("press");
        var hold = Make.Action("hold");
        var fromPress = Make.Action("from_press");
        var fromHold = Make.Action("from_hold");
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(press, Key.A, new PressedTrigger()),
            Make.Bind(hold, Key.B, new HoldTrigger { HoldSeconds = 0.05f, OneShot = true })));
        rig.Player.Bind(press, ActionEvents.Triggered, _ => rig.Player.InjectInput(fromPress, true));   // raised at the press event
        rig.Player.Bind(hold, ActionEvents.Triggered, _ => rig.Player.InjectInput(fromHold, true));    // raised at the frame's end
        int pressFired = 0, holdFired = 0;
        rig.Player.Bind(fromPress, ActionEvents.Triggered, _ => pressFired++);
        rig.Player.Bind(fromHold, ActionEvents.Triggered, _ => holdFired++);

        rig.Press(Key.A).Tick();
        pressFired.Should().Be(0, "injected during the tick: for the next one");
        rig.Tick();
        pressFired.Should().Be(1);
        rig.Tick();
        pressFired.Should().Be(1, "once");

        rig.Press(Key.B).Tick();
        int ticks = 0;
        while (!rig.Player.WasTriggered(hold) && ticks++ < 10) rig.Tick();
        holdFired.Should().Be(0);
        rig.Tick();
        holdFired.Should().Be(1, "an injection from the frame step is not cleared with that tick's");
    }

    [Fact]
    public void AFireActionEvent_FiresItsActionOnTheNextTick()
    {
        var jump = Make.Action("jump");
        var land = Make.Action("land");
        jump.Events.Add(Fires(land));
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space, new PressedTrigger())));
        int landed = 0;
        rig.Player.Bind(land, ActionEvents.Triggered, _ => landed++);
        rig.Press(Key.Space).Tick();
        landed.Should().Be(0);
        rig.Tick();
        landed.Should().Be(1);
        rig.Tick(3);
        landed.Should().Be(1);
    }

    [Fact]
    public void InjectedInput_ThatEnds_IsARelease_ForReleaseTapAndChargeTriggers()
    {
        var released = Make.Action("released");
        released.Triggers.Add(new ReleasedTrigger());
        var tap = Make.Action("tap");
        tap.Triggers.Add(new TapTrigger { TapSeconds = 0.2f });
        var charge = Make.Action("charge");
        charge.Triggers.Add(new HoldTrigger { HoldSeconds = 0.05f, FireOnRelease = true });
        var events = new Dictionary<EnhancedInputAction, ActionEvents>();
        using var rig = new Rig();
        foreach (var action in new[] { released, tap, charge })
            rig.Player.Bind(action, ActionEvents.Triggered, e => events[e.Action] = events.GetValueOrDefault(e.Action) | e.Event);

        rig.Player.InjectInput(released, true);
        rig.Player.InjectInput(tap, true);
        rig.Tick();
        rig.Player.GetPhase(released).Should().Be(TriggerPhase.Ongoing);
        rig.Tick();
        events.Should().ContainKey(released, "the injection ended: a release");
        events.Should().ContainKey(tap, "a one-tick injection is a tap");

        rig.Player.StartInjecting(charge, Vector3.Right);
        rig.Tick(6);
        rig.Player.StopInjecting(charge);
        rig.Tick();
        events.Should().ContainKey(charge, "held long enough, then let go");
    }

    [Fact]
    public void InjectedInput_ThatIsCutOff_IsNoRelease()
    {
        var released = Make.Action("released");
        released.Triggers.Add(new ReleasedTrigger());
        int fired = 0;
        using var rig = new Rig();
        rig.Player.Bind(released, ActionEvents.Triggered, _ => fired++);
        rig.Player.StartInjecting(released, Vector3.Right);
        rig.Tick(2);
        rig.Player.ClearRawInput(InputEndReason.FocusLost);
        rig.Tick();
        fired.Should().Be(0, "cut off, not let go");
        rig.Player.GetState(released).EndReason.Should().Be(InputEndReason.FocusLost);
    }

    // ------------------------------------------------------------------
    //  AUD-5: modifiers read other actions as of the step, whatever the order
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AModifierReadingAnotherAction_SeesItAsOfThisStep_WhicheverIsListedFirst(bool consumerFirst)
    {
        var driver = Make.Action("driver", ActionValueKind.Axis1D);
        var added = Make.Action("added", ActionValueKind.Axis1D);
        var gated = Make.Action("gated", ActionValueKind.Axis1D);
        var branched = Make.Action("branched", ActionValueKind.Axis1D);
        var branch = new BranchModifier { Condition = BranchCondition.ActionTriggered, Action = driver };
        branch.Then.Add(new ScaleModifier { Scale = new Vector3(3f, 3f, 3f) });
        var consumers = new[]
        {
            Make.Bind(added, InputSource.ForVirtual("zero"), new CombineModifier { Action = driver, Operation = CombineOperation.Add }),
            Make.Bind(gated, InputSource.ForVirtual("one"), new CombineModifier { Action = driver, Operation = CombineOperation.Gate }),
            Make.Bind(branched, InputSource.ForVirtual("one"), branch),
        };
        var driverBinding = Make.Bind(driver, InputSource.ForVirtual("unused"));
        var bindings = new List<ActionBinding>();
        if (!consumerFirst) bindings.Add(driverBinding);
        bindings.AddRange(consumers);
        if (consumerFirst) bindings.Add(driverBinding);
        using var rig = new Rig().Add(Make.Context("C", bindings.ToArray()));
        rig.Player.SetVirtualControl("one", 1f);
        rig.Tick();

        rig.Player.InjectInput(driver, 1f);
        rig.Tick();
        rig.Player.GetValue(added).AsFloat().Should().BeApproximately(1f, 1e-6f, "the driver's value this frame is added");
        rig.Player.GetValue(gated).AsFloat().Should().BeApproximately(1f, 1e-6f, "the driver is triggered this frame");
        rig.Player.GetValue(branched).AsFloat().Should().BeApproximately(3f, 1e-6f, "the branch sees the driver triggered this frame");
    }

    // ------------------------------------------------------------------
    //  AUD-6: a rotation offset leaves "no rotation yet" alone
    // ------------------------------------------------------------------

    [Fact]
    public void ARotationOffset_DoesNotTurnAnUnreportedRotationIntoOne_ButTurnsTheIdentity()
    {
        var aim = Make.Action("aim", ActionValueKind.Quaternion);
        var offset = new RotationOffsetModifier { OffsetDegrees = new Vector3(0f, 30f, 0f) };
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(aim, InputSource.ForVirtual("grip"), offset)));
        rig.Tick();
        rig.Player.IsTriggered(aim).Should().BeFalse("nothing was reported");
        rig.Player.GetValue(aim).Raw.Should().Be(Vector4.Zero);

        rig.Player.SetVirtualControl("grip", Quaternion.Identity);
        rig.Tick();
        rig.Player.IsTriggered(aim).Should().BeTrue();
        var turned = ActionValue.ToQuaternion(rig.Player.GetValue(aim).Raw);
        Mathf.RadToDeg(turned.GetEuler().Y).Should().BeApproximately(30f, 1e-3f, "a reported identity is turned by the offset");
    }

    // ------------------------------------------------------------------
    //  AUD-7: an action's modifier memories follow their resources
    // ------------------------------------------------------------------

    [Fact]
    public void ReplacingAnActionsModifier_StartsItAfresh_AndOneThatOnlyMoved_KeepsItsMemory()
    {
        var level = Make.Action("level", ActionValueKind.Axis1D);
        var integrate = new IntegrateModifier { PerSecond = false };
        level.Modifiers.Add(integrate);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(level, InputSource.ForVirtual("v"))));
        rig.Player.SetVirtualControl("v", 0.25f);
        rig.Tick();
        rig.Player.SetVirtualControl("v", 0f);
        rig.Tick();
        float total = rig.Player.GetValue(level).AsFloat();
        total.Should().BeGreaterThan(0f, "integrated");

        level.Modifiers.Insert(0, new ScaleModifier());
        rig.Player.RefreshBindings();
        rig.Tick();
        rig.Player.GetValue(level).AsFloat().Should().BeApproximately(total, 1e-6f, "the same integrator, moved one place down, keeps its total");

        level.Modifiers[1] = new IntegrateModifier { PerSecond = false };
        rig.Player.RefreshBindings();
        rig.Tick();
        rig.Player.GetValue(level).AsFloat().Should().Be(0f, "a new integrator in the old one's place starts from nothing");
    }
}
