using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// A loss (a device disconnected, a window's input cleared, the touchscreen taken away) is one input event: every channel
/// it cuts goes in the same step. Cut one channel at a time, a claim above let go of the device or keys part way through,
/// and the channels not cut yet started an action below for an instant (a false activation, ended at once with the
/// loss's reason). Found by the Step 6 closure's follow-memory tests (owner decision 5); new with the B3 consumption
/// (on bb8cf022 nothing below was given these channels back).
/// </summary>
[Collection("Godot")]
public class LossIsOneEventTests
{
    private static List<string> Record(InputPlayer player, params EnhancedInputAction[] actions)
    {
        var log = new List<string>();
        foreach (var action in actions)
            player.Bind(action, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled,
                e => log.Add($"{e.Action.Name}:{e.Event}{(e.Event == ActionEvents.Started ? "" : "/" + e.EndReason)}"));
        return log;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClearingHeldKeys_UnderAChordAbove_StartsNothingBelow(bool ctrlFirst)
    {
        var ctrl = Make.Action("ctrl");
        var s = Make.Action("s");
        var save = Make.Action("save");
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(ctrl, InputSource.ForKey(Key.Ctrl)), Make.Bind(s, InputSource.ForKey(Key.S))), 0)
            .Add(Make.Context("Upper", Make.Bind(save, InputSource.WithModifiers(Key.S, Key.Ctrl))), 10);
        var first = ctrlFirst ? ctrl : s;
        rig.Press(ctrlFirst ? Key.Ctrl : Key.S).Tick();
        rig.Press(ctrlFirst ? Key.S : Key.Ctrl).Tick(2);
        rig.Player.IsTriggered(save).Should().BeTrue();
        rig.Player.IsTriggered(ctrl).Should().BeFalse("the chord above holds both keys");
        rig.Player.IsTriggered(s).Should().BeFalse();
        var log = Record(rig.Player, ctrl, s, save);

        rig.Player.ClearRawInput();
        rig.Tick();
        log.Should().Equal("save:Canceled/Cleared");
        rig.Tick();
        log.Should().Equal("save:Canceled/Cleared");
        rig.Player.GetState(first).EndReason.Should().Be(InputEndReason.Blocked, "it ended when the chord took it, and nothing restarted it");
    }

    private sealed class PoseRig : InputBackend
    {
        public override string Name => "poses";
        public override void Attached()
        {
            AddDevice("ctl", 0, "Left", "left-guid");
            AddDevice("ctl", 1, "Right", "right-guid");
        }
        public void Pose(int device, float x) => SetPose("ctl", device, "aim", new InputPose
        {
            Position = new Vector3(x, 0f, 0f),
            Rotation = Quaternion.Identity,
            Tracking = TrackingFlags.Position | TrackingFlags.Rotation,
        });
        public void Drop(int device) => RemoveDevice("ctl", device);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FollowedControllerDisconnecting_StartsNothingBelowOnIt(bool ray)
    {
        var upper = ray ? EnhancedInputAction.Ray("point") : EnhancedInputAction.Pose("hand");
        var left = EnhancedInputAction.Pose("left");
        var right = EnhancedInputAction.Pose("right");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new PoseRig();
        try
        {
            var player = Hosted.Backends(system);
            player.AddContext(Make.Context("Below", Make.Bind(left, InputSource.Pose("ctl", "aim", 0)), Make.Bind(right, InputSource.Pose("ctl", "aim", 1))), 0);
            player.AddContext(Make.Context("Above", Make.Bind(upper, ray ? InputSource.Ray("ctl", "aim") : InputSource.Pose("ctl", "aim"))), 10);
            system.AddBackend(backend);
            backend.Pose(1, 2f);
            system.Tick(Rig.Dt);
            backend.Pose(0, 1f);
            backend.Pose(1, 2f);
            system.Tick(Rig.Dt);
            player.GetValue(upper).Sample.SourceId.Should().Be(1);
            player.IsTriggered(left).Should().BeTrue();
            player.IsTriggered(right).Should().BeFalse("the reading above follows the right controller");
            var log = Record(player, upper, left, right);

            // The right controller goes: its pose is cut whole, so the reading above moves to the left one at once and
            // nothing below ever sees the right one free with part of its pose left.
            backend.Drop(1);
            system.Tick(Rig.Dt);
            log.Should().Equal("left:Canceled/Blocked");
            player.GetValue(upper).Sample.SourceId.Should().Be(0);
            player.IsTriggered(right).Should().BeFalse();
        }
        finally { system.Free(); }
    }

    private static InputEventScreenTouch Finger(int index, bool pressed) => new() { Index = index, Pressed = pressed, Position = new Vector2(10f + 40f * index, 10f) };

    [Fact]
    public void TouchscreenTakenAway_CutsEveryFingerForThatReason()
    {
        var drag = EnhancedInputAction.Contact("drag");
        var tap1 = Make.Action("tap 1");
        using var rig = new Rig()
            .Add(Make.Context("Game", Make.Bind(tap1, InputSource.ForTouch(TouchChannel.Pressed, finger: 1))), 0)
            .Add(Make.Context("Hud", Make.Bind(drag, InputSource.ForTouch(TouchChannel.Contact))), 10);
        rig.Player.FeedEvent(Finger(0, true));
        rig.Tick();
        rig.Player.FeedEvent(Finger(1, true));
        rig.Tick(2);
        rig.Player.GetValue(drag).Sample.SourceId.Should().Be(0);
        rig.Player.IsTriggered(tap1).Should().BeTrue();
        var log = Record(rig.Player, drag, tap1);

        // Both fingers go in one step: finger 1 is not first taken by the contact (Blocked) on its way out.
        rig.Player.Raw.ClearTouch();
        rig.Tick();
        log.Should().BeEquivalentTo(new[] { "drag:Canceled/DeviceReassigned", "tap 1:Canceled/DeviceReassigned" });
    }

    [Fact]
    public void AWindowLost_WithAKeyAndAGameActionHeldInAChordAbove_StartsNothingBelow()
    {
        const string jump = "loss_one_event_jump";
        if (!InputMap.HasAction(jump)) InputMap.AddAction(jump);
        var key = Make.Action("key");
        var game = Make.Action("game");
        var both = Make.Action("both");
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(key, InputSource.ForKey(Key.K)), Make.Bind(game, InputSource.ForInputMapAction(jump))), 0)
            .Add(Make.Context("Upper", Make.Bind(both, InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.K), InputSource.ForInputMapAction(jump)))), 10);
        rig.Press(Key.K).Tick();
        rig.Player.FeedEvent(new InputEventAction { Action = jump, Pressed = true, Strength = 1f });
        rig.Tick(2);
        rig.Player.IsTriggered(both).Should().BeTrue();
        rig.Player.IsTriggered(key).Should().BeFalse("the chord above holds the key");
        rig.Player.IsTriggered(game).Should().BeFalse("the chord above holds the game action");
        var log = Record(rig.Player, key, game, both);

        // The window goes to another user: its keys and its game actions are cut in one step, so the game action is
        // never seen free below while the key is already gone.
        rig.Player.ClearWindowInput(InputEndReason.DeviceReassigned);
        rig.Tick(2);
        log.Should().Equal("both:Canceled/DeviceReassigned");
    }

    [Fact]
    public void PollingTheInputMapStopped_UnderAChordOfPolledActions_CancelsTheChord_AndStartsNothingBelow()
    {
        const string first = "loss_one_event_first", second = "loss_one_event_second";
        foreach (var name in new[] { first, second })
            if (!InputMap.HasAction(name)) InputMap.AddAction(name);
        var one = Make.Action("one");
        var two = Make.Action("two");
        var both = Make.Action("both");
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(one, InputSource.ForInputMapAction(first)), Make.Bind(two, InputSource.ForInputMapAction(second))), 0)
            .Add(Make.Context("Upper", Make.Bind(both, InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForInputMapAction(first), InputSource.ForInputMapAction(second)))), 10);
        rig.Player.PollInputMap = true;
        try
        {
            Input.ActionPress(first);
            rig.Tick();
            Input.ActionPress(second);
            rig.Tick(2);
            rig.Player.IsTriggered(both).Should().BeTrue();
            rig.Player.IsTriggered(one).Should().BeFalse("the chord above holds it");
            rig.Player.IsTriggered(two).Should().BeFalse("the chord above holds it");
            var log = Record(rig.Player, one, two, both);

            // The InputMap goes to another user: what was polled is cut off, never let go (on bb8cf022 the chord ended
            // Released, since polling stopped before the tick saw the actions held), and in one step.
            rig.Player.StopPollingInputMap(InputEndReason.DeviceReassigned);
            rig.Tick(2);
            log.Should().Equal("both:Canceled/DeviceReassigned");
        }
        finally
        {
            Input.ActionRelease(first);
            Input.ActionRelease(second);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AKeyboardLossReplayed_IsOneEventToo(bool throughJson)
    {
        // Ctrl+S held for the chord above, then the keyboard and mouse go to another user. Live, the chord ends canceled
        // and nothing below starts; the recording numbers the two cut-offs as one loss, so the replay (also after saving
        // and loading) cuts them in one step too. Before, it cut key by key and started s below for an instant.
        var ctrl = Make.Action("ctrl");
        var s = Make.Action("s");
        var save = Make.Action("save");
        Rig Build() => new Rig()
            .Add(Make.Context("Lower", Make.Bind(ctrl, InputSource.ForKey(Key.Ctrl)), Make.Bind(s, InputSource.ForKey(Key.S))), 0)
            .Add(Make.Context("Upper", Make.Bind(save, InputSource.WithModifiers(Key.S, Key.Ctrl))), 10);
        InputRecording recording;
        List<string> live;
        using (var rig = Build())
        {
            live = Record(rig.Player, ctrl, s, save);
            rig.Player.StartRecording("loss");
            rig.Press(Key.Ctrl).Tick();
            rig.Press(Key.S).Tick(2);
            rig.Player.Raw.ClearKeyboardMouse();
            rig.Tick(2);
            recording = rig.Player.StopRecording();
        }
        var cuts = recording.Ticks.SelectMany(t => t.Inputs).Where(i => i.Kind == RecordedInputKind.Cancel).ToList();
        cuts.Should().HaveCount(2);
        cuts.Select(c => c.Sequence).Distinct().Should().ContainSingle().Which.Should().NotBe(0u);
        if (throughJson) recording = InputRecording.FromJson(recording.ToJson());

        using var replay = Build();
        var replayed = Record(replay.Player, ctrl, s, save);
        replay.Player.StartReplay(recording);
        while (replay.Player.IsReplaying) replay.Player.Tick(Rig.Dt);

        live.Should().Equal("ctrl:Started", "save:Started", "ctrl:Canceled/Blocked", "save:Canceled/DeviceReassigned");
        replayed.Should().Equal(live);
    }
}
