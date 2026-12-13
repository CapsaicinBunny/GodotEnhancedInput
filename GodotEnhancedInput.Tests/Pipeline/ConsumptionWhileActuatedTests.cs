using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// CTX-3: a binding of a consuming action claims its input channels only while that binding is actuated (its whole
/// input is in use: a chord with every part held, a key pressed, the parts of an axis that give input). Channels no
/// binding is using reach the contexts below. Checked frame by frame: no tick where a lower context sees a press
/// before the chord above claims it, and no tick where a released claim leaves the lower context without its input.
/// </summary>
[Collection("Godot")]
public class ConsumptionWhileActuatedTests(EngineFixture fixture)
{
    private const ActionEvents Phases = ActionEvents.Started | ActionEvents.Triggered | ActionEvents.Completed | ActionEvents.Canceled;

    private sealed record Seen(string Action, ActionEvents Event, InputEndReason? Reason, ulong Tick);

    private static List<Seen> Record(Rig rig, params EnhancedInputAction[] actions)
    {
        var log = new List<Seen>();
        foreach (var action in actions)
        {
            var name = action.Name;
            rig.Player.Bind(action, Phases, e => log.Add(new Seen(name, e.Event, e.EndReason, rig.Player.TickCount)));
        }
        return log;
    }

    private static IEnumerable<Seen> Of(List<Seen> log, EnhancedInputAction action) => log.Where(s => s.Action == action.Name);

    // Vehicle (priority 10) binds Ctrl + S; OnFoot (priority 0) binds S, and optionally Ctrl.
    private static Rig CtrlSOverS(out EnhancedInputAction save, out EnhancedInputAction back, bool pressedTrigger = false, EnhancedInputAction crouch = null)
    {
        save = Make.Action("save");
        back = Make.Action("back");
        var onFoot = Make.Context("OnFoot", pressedTrigger ? Make.Bind(back, Key.S, new PressedTrigger()) : Make.Bind(back, Key.S));
        if (crouch != null) onFoot.Add(crouch, InputSource.ForKey(Key.Ctrl));
        var vehicle = Make.Context("Vehicle", Make.Bind(save, InputSource.WithModifiers(Key.S, Key.Ctrl)));
        return new Rig().Add(onFoot, 0).Add(vehicle, 10);
    }

    [Fact]
    public void APlainKey_ReachesTheLowerContext_WhileTheChordAboveIsNotHeld()
    {
        using var rig = CtrlSOverS(out var save, out var back);
        rig.Press(Key.S).Tick();
        rig.Player.IsTriggered(back).Should().BeTrue("nobody above is using S: Ctrl + S is not held");
        rig.Player.IsTriggered(save).Should().BeFalse();
        rig.Release(Key.S).Tick();
        rig.Player.WasCompleted(back).Should().BeTrue("let go, so released");
        rig.Player.GetState(back).EndReason.Should().Be(InputEndReason.Released);
    }

    [Fact]
    public void TheChordAbove_TakesBothKeys_AndTheLowerKeyNeverStarts()
    {
        using var rig = CtrlSOverS(out var save, out var back);
        var log = Record(rig, save, back);

        rig.Press(Key.Ctrl).Tick();
        log.Should().BeEmpty();
        rig.Press(Key.S).Tick();
        rig.Player.IsTriggered(save).Should().BeTrue();
        rig.Tick(3);
        rig.Player.IsTriggered(back).Should().BeFalse();
        rig.Release(Key.S).Tick().Release(Key.Ctrl).Tick();

        Of(log, back).Should().BeEmpty("S was part of the chord the context above was using at every tick");
        Of(log, save).Count(s => s.Event == ActionEvents.Started).Should().Be(1);
        Of(log, save).Last().Event.Should().Be(ActionEvents.Completed);
    }

    [Fact]
    public void TheChordPressedWithinOneTick_LeaksNothingBelow()
    {
        using var rig = CtrlSOverS(out var save, out var back);
        var log = Record(rig, save, back);

        rig.Press(Key.Ctrl).Press(Key.S).Tick();
        rig.Player.IsTriggered(save).Should().BeTrue();
        rig.Release(Key.S).Release(Key.Ctrl).Tick();
        Of(log, back).Should().BeEmpty("the chord is complete from the event that presses S: there is no step where S is unclaimed and held");
    }

    [Fact]
    public void AKeyHeldBelow_IsCutAsBlocked_WhenTheChordAboveCompletes_AndResumesAsHeldAllAlong()
    {
        using var rig = CtrlSOverS(out var save, out var back);
        var log = Record(rig, save, back);

        rig.Press(Key.S).Tick();
        rig.Player.IsTriggered(back).Should().BeTrue();
        rig.Tick();

        rig.Press(Key.Ctrl).Tick();   // Ctrl + S is complete: the context above uses S now
        rig.Player.WasTriggered(save).Should().BeTrue("a chord's parts can be pressed in any order");
        rig.Player.WasCanceled(back).Should().BeTrue();
        rig.Player.GetState(back).EndReason.Should().Be(InputEndReason.Blocked, "S was taken away, not let go");
        rig.Player.WasCompleted(back).Should().BeFalse();
        rig.Player.GetState(back).InputEdges.Should().Be(InputEdges.None, "taken away is no release edge");

        rig.Tick(3);
        rig.Player.IsTriggered(back).Should().BeFalse();
        rig.Release(Key.Ctrl).Tick();   // S is nobody's above again, still held: the action below has it again
        rig.Player.IsTriggered(back).Should().BeTrue();
        rig.Player.WasCompleted(save).Should().BeTrue();
        rig.Release(Key.S).Tick();
        rig.Player.WasCompleted(back).Should().BeTrue();

        Of(log, back).Where(s => s.Event != ActionEvents.Triggered).Select(s => (s.Event, s.Reason)).Should().Equal(
            (ActionEvents.Started, (InputEndReason?)null), (ActionEvents.Canceled, InputEndReason.Blocked),
            (ActionEvents.Started, null), (ActionEvents.Completed, InputEndReason.Released));
        Of(log, save).Count(s => s.Event == ActionEvents.Started).Should().Be(1);
    }

    [Fact]
    public void AOneShotHeldBelow_DoesNotFireAgain_WhenTheChordAboveGivesItsKeyBack()
    {
        using var rig = CtrlSOverS(out var save, out var back, pressedTrigger: true);
        var log = Record(rig, save, back);

        rig.Press(Key.S).Tick();
        rig.Player.WasTriggered(back).Should().BeTrue();
        rig.Tick();
        rig.Press(Key.Ctrl).Tick();
        rig.Player.WasTriggered(save).Should().BeTrue();
        rig.Player.GetState(back).InputCut.Should().Be(InputEndReason.Blocked, "S is in use above");
        rig.Release(Key.Ctrl).Tick();   // S is free again, still held: held all along, so the one-shot does not fire
        rig.Player.WasTriggered(back).Should().BeFalse();
        rig.Player.GetState(back).IsInputDown.Should().BeTrue("the lower context sees S again in the same tick");
        rig.Release(Key.S).Tick();
        rig.Press(Key.S).Tick();
        rig.Player.WasTriggered(back).Should().BeTrue("a new press fires again");

        Of(log, back).Count(s => s.Event == ActionEvents.Triggered).Should().Be(2, "two presses of S, two fires");
        Of(log, back).Should().NotContain(s => s.Event == ActionEvents.Canceled && s.Reason != InputEndReason.Blocked);
        Of(log, save).Count(s => s.Event == ActionEvents.Started).Should().Be(1);
    }

    [Fact]
    public void AKeyHeldBelow_PressedFirstWithinOneTick_StartsThenEndsBlocked()
    {
        using var rig = CtrlSOverS(out var save, out var back);
        var log = Record(rig, save, back);

        rig.Press(Key.S).Press(Key.Ctrl).Tick();   // S arrives first: nobody uses it until Ctrl completes the chord
        Of(log, back).Select(s => (s.Event, s.Reason)).Should().Equal(
            (ActionEvents.Started, (InputEndReason?)null), (ActionEvents.Triggered, null), (ActionEvents.Canceled, InputEndReason.Blocked));
        rig.Player.IsTriggered(save).Should().BeTrue();
        rig.Player.IsTriggered(back).Should().BeFalse();
    }

    [Fact]
    public void ACtrlBindingBelow_GetsCtrlAlone_AndIsCutAsBlocked_WhenTheChordAboveClaimsIt()
    {
        var crouch = Make.Action("crouch");
        using var rig = CtrlSOverS(out var save, out var back, crouch: crouch);
        var log = Record(rig, save, back, crouch);

        rig.Press(Key.Ctrl).Tick();
        rig.Player.IsTriggered(crouch).Should().BeTrue("Ctrl alone is not Ctrl + S: nobody above uses it");

        rig.Press(Key.S).Tick();
        rig.Player.IsTriggered(save).Should().BeTrue();
        rig.Player.WasCanceled(crouch).Should().BeTrue("the chord above uses Ctrl now");
        rig.Player.GetState(crouch).EndReason.Should().Be(InputEndReason.Blocked);
        rig.Player.IsTriggered(back).Should().BeFalse();

        rig.Release(Key.S).Tick();
        rig.Player.IsTriggered(crouch).Should().BeTrue("Ctrl is free again and still held");
        rig.Player.WasCompleted(save).Should().BeTrue();
        Of(log, crouch).Should().NotContain(s => s.Event == ActionEvents.Completed);
        Of(log, back).Should().BeEmpty();
    }

    [Fact]
    public void AHoldInProgressAbove_ClaimsItsKey_BeforeItTriggers()
    {
        var charge = Make.Action("charge");
        var use = Make.Action("use");
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(use, Key.E)), 0)
            .Add(Make.Context("Upper", Make.Bind(charge, Key.E, new HoldTrigger { HoldSeconds = 0.5f })), 10);
        var log = Record(rig, use);

        rig.Press(Key.E).Tick(5);
        rig.Player.GetPhase(charge).Should().Be(TriggerPhase.Ongoing);
        rig.TickFor(0.5);
        rig.Player.IsTriggered(charge).Should().BeTrue();
        rig.Release(Key.E).Tick();
        log.Should().BeEmpty("the key was in use above from its press: consumption follows the input, not the trigger");
    }

    [Fact]
    public void ADisabledActionsBinding_ClaimsNothing()
    {
        using var rig = CtrlSOverS(out var save, out var back);
        rig.Player.SetActionEnabled(save, false);
        rig.Press(Key.Ctrl).Press(Key.S).Tick();
        rig.Player.IsTriggered(back).Should().BeTrue("a disabled action uses no input");

        rig.Player.SetActionEnabled(save, true);
        rig.Tick();
        rig.Player.IsTriggered(save).Should().BeTrue();
        rig.Player.WasCanceled(back).Should().BeTrue();
        rig.Player.GetState(back).EndReason.Should().Be(InputEndReason.Blocked);
    }

    [Fact]
    public void ABindingTheControlSchemeLeavesOut_ClaimsNothing()
    {
        var save = Make.Action("save");
        var back = Make.Action("back");
        var config = new EnhancedInputConfig();
        var onFoot = Make.Context("OnFoot", Make.Bind(back, Key.S));
        var vehicle = Make.Context("Vehicle", Make.Bind(save, InputSource.WithModifiers(Key.S, Key.Ctrl)).InGroups("pad"));
        config.Actions.Add(save);
        config.Actions.Add(back);
        config.Contexts.Add(onFoot);
        config.Contexts.Add(vehicle);
        using var rig = new Rig();
        rig.Player.LoadConfiguration(config);
        rig.Add(onFoot, 0).Add(vehicle, 10);
        var keyboard = InputControlScheme.Create("Keyboard", DeviceKinds.KeyboardMouse, new[] { "kbm" }, DeviceKinds.KeyboardMouse);
        rig.Player.ControlSchemes.Add(keyboard);
        rig.Player.LockMode(keyboard);

        rig.Press(Key.Ctrl).Press(Key.S).Tick();
        rig.Player.IsTriggered(save).Should().BeFalse();
        rig.Player.IsTriggered(back).Should().BeTrue("the scheme leaves the chord out, so it uses nothing");
    }

    [Fact]
    public void ABindingTheLayoutDisables_ClaimsNothing()
    {
        var save = Make.Action("save");
        var back = Make.Action("back");
        var onFoot = Make.Context("OnFoot", Make.Bind(back, Key.S));
        var chord = Make.Bind(save, InputSource.WithModifiers(Key.S, Key.Ctrl));
        var vehicle = Make.Context("Vehicle", chord);
        var config = new EnhancedInputConfig();
        config.Actions.Add(save);
        config.Actions.Add(back);
        config.Contexts.Add(onFoot);
        config.Contexts.Add(vehicle);
        var off = new InputBindingLayout { Id = "off" };
        off.SetEnabled(vehicle, chord, false);
        config.Layouts.Add(off);
        using var rig = new Rig();
        rig.Player.LoadConfiguration(config);
        rig.Add(onFoot, 0).Add(vehicle, 10);
        rig.Player.SetLayout("off").Should().BeTrue();

        rig.Press(Key.Ctrl).Press(Key.S).Tick();
        rig.Player.IsTriggered(save).Should().BeFalse();
        rig.Player.IsTriggered(back).Should().BeTrue();
    }

    [Fact]
    public void AtEqualPriority_TheLatestContextClaims_OnlyWhileItsBindingIsActuated()
    {
        var save = Make.Action("save");
        var back = Make.Action("back");
        using var rig = new Rig()
            .Add(Make.Context("OnFoot", Make.Bind(back, Key.S)), 5)
            .Add(Make.Context("Vehicle", Make.Bind(save, InputSource.WithModifiers(Key.S, Key.Ctrl))), 5);

        rig.Press(Key.S).Tick();
        rig.Player.IsTriggered(back).Should().BeTrue();
        rig.Press(Key.Ctrl).Tick();
        rig.Player.IsTriggered(save).Should().BeTrue("the most recently added of equal priorities comes first");
        rig.Player.GetState(back).EndReason.Should().Be(InputEndReason.Blocked);
    }

    [Fact]
    public void ACompositeBelow_LosingItsOnlyHeldPartToAChordAbove_IsCutAsBlocked_AndResumes()
    {
        var save = Make.Action("save");
        var move = Make.Action("move", ActionValueKind.Axis2D);
        using var rig = new Rig()
            .Add(Make.Context("OnFoot", Make.Bind(move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D))), 0)
            .Add(Make.Context("Vehicle", Make.Bind(save, InputSource.WithModifiers(Key.S, Key.Ctrl))), 10);
        var log = Record(rig, move);

        rig.Press(Key.S).Press(Key.D).Tick();
        rig.Player.GetValue(move).AsVector2().Should().Be(new Vector2(1f, 1f));
        rig.Press(Key.Ctrl).Tick();
        rig.Player.GetValue(move).AsVector2().Should().Be(new Vector2(1f, 0f), "S is in use above; D is not");
        rig.Release(Key.D).Tick();
        rig.Player.WasCanceled(move).Should().BeTrue("its only held part left is taken: cut off, not let go");
        rig.Player.GetState(move).EndReason.Should().Be(InputEndReason.Blocked);
        rig.Release(Key.Ctrl).Tick();
        rig.Player.GetValue(move).AsVector2().Should().Be(new Vector2(0f, 1f), "S is free again");
        Of(log, move).Should().NotContain(s => s.Event == ActionEvents.Completed);
    }

    [Fact]
    public void AnAxisAbove_ClaimsBothOpposingKeys_EvenWhenTheyCancelOut()
    {
        var drive = Make.Action("drive", ActionValueKind.Axis1D);
        var forward = Make.Action("forward");
        using var rig = new Rig()
            .Add(Make.Context("OnFoot", Make.Bind(forward, Key.W)), 0)
            .Add(Make.Context("Vehicle", Make.Bind(drive, InputSource.ForKeyAxis1D(Key.S, Key.W))), 10);
        var log = Record(rig, forward);

        rig.Press(Key.W).Tick();
        rig.Press(Key.S).Tick();
        rig.Release(Key.W).Release(Key.S).Tick();
        rig.Press(Key.A).Tick();
        log.Should().BeEmpty("each key the axis reads is in use while it is pressed, whatever the sum");
    }

    [Fact]
    public void AKeyHeldWhenAContextOpens_ThatItIgnoresUntilReleased_StaysWithTheContextBelow()
    {
        var back = Make.Action("back");
        var brake = Make.Action("brake");
        var onFoot = Make.Context("OnFoot", Make.Bind(back, Key.S));
        var vehicle = Make.Context("Vehicle", Make.Bind(brake, Key.S));
        using var rig = new Rig().Add(onFoot, 0);
        var log = Record(rig, back, brake);

        rig.Press(Key.S).Tick();
        rig.Add(vehicle, 10, new ContextOptions { IgnoreHeldSourcesUntilReleased = true }).Tick(2);
        rig.Player.IsTriggered(back).Should().BeTrue("the context above ignores S until it is released, so it does not use it");
        rig.Player.IsTriggered(brake).Should().BeFalse();
        rig.Release(Key.S).Tick();
        rig.Player.WasCompleted(back).Should().BeTrue();

        rig.Press(Key.S).Tick();
        rig.Player.IsTriggered(brake).Should().BeTrue();
        rig.Player.IsTriggered(back).Should().BeFalse();
        Of(log, back).Should().NotContain(s => s.Event == ActionEvents.Canceled);
    }

    [Fact]
    public void AButtonOnOnePad_ClaimsOnlyThatPad()
    {
        var upper = Make.Action("upper");
        var lower = Make.Action("lower");
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(lower, InputSource.ForJoyButton(JoyButton.A))), 0)
            .Add(Make.Context("Upper", Make.Bind(upper, InputSource.ForJoyButton(JoyButton.A))), 10);

        rig.Player.FeedEvent(new InputEventJoypadButton { Device = 1, ButtonIndex = JoyButton.A, Pressed = true });
        rig.Tick();
        rig.Player.IsTriggered(upper).Should().BeTrue();
        rig.Player.IsTriggered(lower).Should().BeFalse("an any-pad binding uses every pad that presses its button");

        var pad0 = Make.Action("pad0");
        var anyPad = Make.Action("anyPad");
        using var exact = new Rig()
            .Add(Make.Context("Lower", Make.Bind(anyPad, InputSource.ForJoyButton(JoyButton.B))), 0)
            .Add(Make.Context("Upper", Make.Bind(pad0, InputSource.ForJoyButton(JoyButton.B, device: 0))), 10);
        exact.Player.FeedEvent(new InputEventJoypadButton { Device = 1, ButtonIndex = JoyButton.B, Pressed = true });
        exact.Tick();
        exact.Player.IsTriggered(anyPad).Should().BeTrue("pad 1's button is nobody's above");
        exact.Player.FeedEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.B, Pressed = true });
        exact.Tick();
        exact.Player.IsTriggered(pad0).Should().BeTrue();
        exact.Player.IsTriggered(anyPad).Should().BeTrue("pad 1 still holds it");
        exact.Player.FeedEvent(new InputEventJoypadButton { Device = 1, ButtonIndex = JoyButton.B, Pressed = false });
        exact.Tick();
        exact.Player.IsTriggered(anyPad).Should().BeFalse("pad 0's press is in use above");
        exact.Player.GetState(anyPad).EndReason.Should().Be(InputEndReason.Released,
            "pad 1's B, the input it had, was let go; pad 0's press went to the context above from its press, so it never was this binding's");
    }

    [Fact]
    public void MouseMotionAbove_ClaimsTheMotionOnlyWhileTheMouseMoves()
    {
        var steer = Make.Action("steer", ActionValueKind.Axis2D);
        var look = Make.Action("look", ActionValueKind.Axis2D);
        var fire = Make.Action("fire");
        using var rig = new Rig()
            .Add(Make.Context("OnFoot", Make.Bind(look, InputSource.ForMouseMotion()), Make.Bind(fire, InputSource.ForMouseButton(MouseButton.Left))), 0)
            .Add(Make.Context("Vehicle", Make.Bind(steer, InputSource.ForMouseMotion())), 10);

        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(3f, 0f) });
        rig.Tick();
        rig.Player.GetValue(steer).AsVector2().Should().Be(new Vector2(3f, 0f));
        rig.Player.GetValue(look).AsVector2().Should().Be(Vector2.Zero);
        rig.Player.FeedEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true });
        rig.Tick();
        rig.Player.IsTriggered(fire).Should().BeTrue("nobody above reads the button");
    }

    [Fact]
    public void AFingerAbove_IsClaimedWhileItIsDown()
    {
        var tap = Make.Action("tap");
        var aim = Make.Action("aim");
        using var rig = new Rig()
            .Add(Make.Context("Game", Make.Bind(aim, InputSource.ForTouch(TouchChannel.Pressed))), 0)
            .Add(Make.Context("Hud", Make.Bind(tap, InputSource.ForTouch(TouchChannel.Pressed, finger: 0))), 10);
        var log = Record(rig, aim);

        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(10, 10) });
        rig.Tick();
        rig.Player.IsTriggered(tap).Should().BeTrue();
        rig.Player.IsTriggered(aim).Should().BeFalse("finger 0 is in use above");
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 1, Pressed = true, Position = new Vector2(50, 50) });
        rig.Tick();
        rig.Player.IsTriggered(aim).Should().BeTrue("finger 1 is nobody's above");
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 1, Pressed = false, Position = new Vector2(50, 50) });
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = false, Position = new Vector2(10, 10) });
        rig.Tick();
        Of(log, aim).Last().Event.Should().Be(ActionEvents.Completed, "finger 1 was lifted");
    }

    [Fact]
    public void ATouchContactAbove_ClaimsItsFingerOnlyWhileItIsDown()
    {
        var drag = EnhancedInputAction.Contact("drag");
        var tap = Make.Action("tap");
        using var rig = new Rig()
            .Add(Make.Context("Game", Make.Bind(tap, InputSource.ForTouch(TouchChannel.Pressed, finger: 0))), 0)
            .Add(Make.Context("Hud", Make.Bind(drag, InputSource.ForTouch(TouchChannel.Contact, finger: 0))), 10);
        var log = Record(rig, tap);

        rig.Tick(2);
        rig.Player.GetState(tap).InputCut.Should().BeNull("nothing is touched, so nothing is claimed");
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(10, 10) });
        rig.Tick();
        rig.Player.IsTriggered(drag).Should().BeTrue();
        rig.Player.IsTriggered(tap).Should().BeFalse();
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = false, Position = new Vector2(10, 10) });
        rig.Tick();
        log.Should().BeEmpty();
    }

    [Fact]
    public void WhilePaused_AnActionThatDoesNotRunClaimsNothing()
    {
        var save = Make.Action("save");
        var back = Make.Action("back");
        back.TriggerWhenPaused = true;
        using var rig = new Rig()
            .Add(Make.Context("OnFoot", Make.Bind(back, Key.S)), 0)
            .Add(Make.Context("Vehicle", Make.Bind(save, InputSource.WithModifiers(Key.S, Key.Ctrl))), 10);
        fixture.Tree.Root.AddChild(rig.Player);
        try
        {
            fixture.Tree.Paused = true;
            rig.Press(Key.Ctrl).Press(Key.S).Tick();
            rig.Player.IsTriggered(save).Should().BeFalse();
            rig.Player.IsTriggered(back).Should().BeTrue("the chord's action does not run while paused, so it uses nothing");
        }
        finally
        {
            fixture.Tree.Paused = false;
        }
    }

    [Fact]
    public void TheProcessAndPhysicsViews_SeeTheSameClaims()
    {
        var save = Make.Action("save");
        var back = Make.Action("back");
        using var rig = new UserRig();
        rig.User.PushContext(Make.Context("OnFoot", Make.Bind(back, Key.S)), 0);
        rig.User.PushContext(Make.Context("Vehicle", Make.Bind(save, InputSource.WithModifiers(Key.S, Key.Ctrl))), 10);

        rig.User.Feed(Rig.KeyEvent(Key.S, true));
        rig.Tick();
        rig.Host.PublishFrames(InputLoop.Physics);
        rig.Host.PublishFrames(InputLoop.Process);
        rig.User.Process.IsTriggered(back).Should().BeTrue();
        rig.User.Physics.IsTriggered(back).Should().BeTrue();

        rig.User.Feed(Rig.KeyEvent(Key.Ctrl, true));
        rig.Tick();
        rig.Host.PublishFrames(InputLoop.Physics);
        rig.Host.PublishFrames(InputLoop.Process);
        foreach (var view in new[] { rig.User.Process, rig.User.Physics })
        {
            view.IsTriggered(save).Should().BeTrue();
            view.IsTriggered(back).Should().BeFalse();
            view.WasCanceled(back).Should().BeTrue();
            view.WasCompleted(back).Should().BeFalse();
        }
    }

    [Fact]
    public void ANonConsumingChordAbove_TakesNothing()
    {
        using var rig = CtrlSOverS(out var save, out var back);
        save.ConsumeInput = false;
        rig.Press(Key.Ctrl).Press(Key.S).Tick();
        rig.Player.IsTriggered(save).Should().BeTrue();
        rig.Player.IsTriggered(back).Should().BeTrue();
    }

    [Fact]
    public void TheChordCompletedAndLetGoWithinOneTick_CutsTheKeyBelowAtItsEvent_AndGivesItBack()
    {
        using var rig = CtrlSOverS(out var save, out var back);
        var log = Record(rig, save, back);

        // One tick, three events: S, then Ctrl (the chord is complete: S is taken), then Ctrl let go (S is free again).
        rig.Press(Key.S).Press(Key.Ctrl).Release(Key.Ctrl).Tick();
        log.Where(s => s.Event != ActionEvents.Triggered).Select(s => (s.Action, s.Event, s.Reason)).Should().Equal(
            ("back", ActionEvents.Started, (InputEndReason?)null),
            ("save", ActionEvents.Started, null),
            ("back", ActionEvents.Canceled, InputEndReason.Blocked),
            ("save", ActionEvents.Completed, InputEndReason.Released),
            ("back", ActionEvents.Started, null));
        rig.Player.IsTriggered(back).Should().BeTrue("S is still held and nobody above uses it");
    }

    [Fact]
    public void AChordBelow_LosingItsKeyToAKeyAbove_IsCutAsBlocked()
    {
        var quit = Make.Action("quit");
        var swing = Make.Action("swing");
        var quick = Make.Context("Quick", Make.Bind(quit, InputSource.WithModifiers(Key.Q, Key.Ctrl)));
        using var rig = new Rig().Add(quick, 0);
        var log = Record(rig, quit);

        rig.Press(Key.Ctrl).Press(Key.Q).Tick();
        rig.Player.IsTriggered(quit).Should().BeTrue();
        rig.Add(Make.Context("Melee", Make.Bind(swing, Key.Q)), 10).Tick();
        rig.Player.IsTriggered(quit).Should().BeFalse("Q is in use above now (it was held when that context came)");
        rig.Player.GetState(quit).EndReason.Should().Be(InputEndReason.Blocked, "Ctrl is still seen, but the chord reads nothing without Q: taken, not let go");
        Of(log, quit).Should().NotContain(s => s.Event == ActionEvents.Completed);
    }

    [Fact]
    public void ReleasingWhatABindingHad_IsARelease_WhileItsOtherKeyGoesToAContextAboveFromItsPress()
    {
        var any = Make.Action("any");
        var top = Make.Action("top");
        var released = new ReleasedTrigger();
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(any, InputSource.Composite(CompositeMode.AnyOf, InputSource.ForKey(Key.E), InputSource.ForKey(Key.F)), released)), 0)
            .Add(Make.Context("Upper", Make.Bind(top, Key.F)), 10);
        var log = Record(rig, any);

        rig.Press(Key.E).Tick();
        rig.Press(Key.F).Tick();   // F goes to the context above from its press
        rig.Player.IsTriggered(top).Should().BeTrue();
        rig.Release(Key.E).Tick();
        rig.Player.WasTriggered(any).Should().BeTrue("E was let go: the release fires, F never was this binding's");
        Of(log, any).Should().NotContain(s => s.Event == ActionEvents.Canceled);
    }

    [Fact]
    public void AnUnboundKey_DoesNothing_IsClaimedByNobody_AndIsNotMarkedHandled()
    {
        var tree = (SceneTree)Godot.Engine.GetMainLoop();
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        tree.Root.AddChild(host);
        try
        {
            var user = host.CreateUser(InputRoute.ForWindow(tree.Root));
            var save = Make.Action("save");
            var back = Make.Action("back");
            var jump = Make.Action("jump");
            var bound = Make.Bind(jump, Key.Space);
            bound.RebindId = "jump";
            user.PushContext(Make.Context("OnFoot", Make.Bind(back, Key.S), bound), 0);
            user.PushContext(Make.Context("Vehicle", Make.Bind(save, InputSource.WithModifiers(Key.S, Key.Ctrl))), 10);
            var events = new List<string>();
            foreach (var action in new[] { save, back, jump }) { var name = action.Name; user.On(action, Phases, _ => events.Add(name)); }
            host.Tick(Rig.Dt);

            tree.Root.PushInput(new InputEventKey { Keycode = Key.Q, PhysicalKeycode = Key.Q, Pressed = true });
            tree.Root.IsInputHandled().Should().BeFalse("a key bound to no action is not the plug-in's: Godot goes on delivering it");
            host.Tick(Rig.Dt);
            events.Should().BeEmpty("no action reads Q");
            tree.Root.PushInput(new InputEventKey { Keycode = Key.S, PhysicalKeycode = Key.S, Pressed = true });
            tree.Root.IsInputHandled().Should().BeFalse("bound input is not marked handled either");
            host.Tick(Rig.Dt);
            events.Should().NotBeEmpty().And.OnlyContain(n => n == "back", "Q, held, is in nobody's way: S reaches the context below");
            tree.Root.PushInput(new InputEventKey { Keycode = Key.S, PhysicalKeycode = Key.S, Pressed = false });
            tree.Root.PushInput(new InputEventKey { Keycode = Key.Q, PhysicalKeycode = Key.Q, Pressed = false });
            host.Tick(Rig.Dt);

            // The probe can tell: a press a running rebind capture takes is the one event the plug-in marks handled.
            user.Rebinding.StartCapture("jump").Should().BeTrue();
            tree.Root.PushInput(new InputEventKey { Keycode = Key.J, PhysicalKeycode = Key.J, Pressed = true });
            tree.Root.IsInputHandled().Should().BeTrue();
            tree.Root.PushInput(new InputEventKey { Keycode = Key.J, PhysicalKeycode = Key.J, Pressed = false });
            host.Tick(Rig.Dt);
        }
        finally
        {
            tree.Root.RemoveChild(host);
            host.Free();
        }
    }
}
