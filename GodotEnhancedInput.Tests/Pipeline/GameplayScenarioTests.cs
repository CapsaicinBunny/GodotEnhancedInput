using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// Gameplay scenarios that combine features the per-feature tests check one at a time (Step 8, item E). Each follows the
/// documented model (docs/concepts.md): actions are independent and fire from whatever is bound, on any device, with no
/// global first-input-wins rule and no limit on how many are active; a binding consumes input only while it uses it, from
/// lower contexts; a loss ends only the input it carried.
/// </summary>
[Collection("Godot")]
public sealed class GameplayScenarioTests(EngineFixture fixture)
{
    private sealed class Game : IDisposable
    {
        public readonly EnhancedInput Host = new() { IsMainHost = false, TickMode = TickMode.Manual };
        public readonly Window Window = new() { Visible = false };
        private readonly EngineFixture _fixture;

        public Game(EngineFixture fixture)
        {
            _fixture = fixture;
            fixture.Tree.Root.AddChild(Window);
        }

        public void Key(Key key, bool pressed) => Host.FeedEvent(new InputEventKey { PhysicalKeycode = key, Pressed = pressed }, IntakeStage.Direct, Window, viaRelay: true);
        public void Mouse(MouseButton button, bool pressed) => Host.FeedEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = pressed }, IntakeStage.Direct, Window, viaRelay: true);
        public void Motion(float x, float y) => Host.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(x, y), ScreenRelative = new Vector2(x, y) }, IntakeStage.Direct, Window, viaRelay: true);
        public void Button(JoyButton button, bool pressed, int pad) => Host.FeedEvent(new InputEventJoypadButton { ButtonIndex = button, Pressed = pressed, Device = pad });
        public void Axis(JoyAxis axis, float value, int pad) => Host.FeedEvent(new InputEventJoypadMotion { Axis = axis, AxisValue = value, Device = pad });
        public void Tick(double dt = Rig.Dt, int count = 1)
        {
            for (int i = 0; i < count; i++) Host.Tick(dt);
        }

        public void Dispose()
        {
            Host.Free();
            _fixture.Tree.Root.RemoveChild(Window);
            Window.Free();
        }
    }

    // ---- independent mixed-device input --------------------------------------------------------------------------------

    // WASD moves, the pad's right stick looks, the pad's A jumps, the mouse fires and turns, all at once and all from
    // input that arrived in the same tick; unplugging the pad ends only what the pad carried, and plugging it back starts
    // nothing until a fresh press.
    [Fact]
    public void KeysPadAndMouse_InOneTick_DriveTheirActionsTogether_AndThePadsLossEndsOnlyItsOwn()
    {
        using var game = new Game(fixture);
        var move = Make.Action("move", ActionValueKind.Axis2D);
        var look = Make.Action("look", ActionValueKind.Axis2D);
        var turn = Make.Action("turn", ActionValueKind.Axis2D);
        var jump = Make.Action("jump");
        var fire = Make.Action("fire");
        var context = Make.Context("play",
            Make.Bind(move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D)),
            Make.Bind(look, InputSource.ForJoyStick(JoyStickSide.Right)),
            Make.Bind(turn, InputSource.ForMouseMotion()),
            Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A)),
            Make.Bind(fire, InputSource.ForMouseButton(MouseButton.Left)));
        game.Host.NotifyJoypadConnection(0, true, "pad-guid", "pad-serial", "pad");
        var user = game.Host.CreateUser(InputRoute.ForWindow(game.Window).WithDevices(DeviceFilter.AnyJoypad));
        user.PushContext(context);
        var started = new List<string>();
        foreach (var action in new[] { move, look, turn, jump, fire })
            user.On(action, ActionEvents.Started, e => started.Add(e.Action.Name));

        // Everything in one tick: keyboard, pad and mouse together.
        game.Key(Key.W, true);
        game.Key(Key.D, true);
        game.Axis(JoyAxis.RightX, 0.8f, 0);
        game.Button(JoyButton.A, true, 0);
        game.Mouse(MouseButton.Left, true);
        game.Motion(12, -4);
        game.Tick();

        started.Should().BeEquivalentTo(new[] { "move", "look", "turn", "jump", "fire" }, "no device locks another out, and nothing limits how many act at once");
        user.Read<Vector2>(move).Should().Be(new Vector2(1, -1));
        user.Read<Vector2>(look).X.Should().BeApproximately(0.8f, 1e-4f);
        user.Read<Vector2>(turn).Should().Be(new Vector2(12, -4));

        // The mouse moves on while the pad stays in use.
        game.Motion(3, 0);
        game.Tick();
        user.Read<Vector2>(turn).Should().Be(new Vector2(3, 0), "motion is per frame");
        user.IsTriggered(jump).Should().BeTrue();
        user.Read<Vector2>(look).X.Should().BeApproximately(0.8f, 1e-4f, "the stick is still held");

        game.Host.NotifyJoypadConnection(0, false);
        game.Tick();
        user.IsTriggered(jump).Should().BeFalse();
        user.GetState(jump).EndReason.Should().Be(InputEndReason.DeviceDisconnected);
        user.Read<Vector2>(look).Should().Be(Vector2.Zero);
        user.GetState(look).EndReason.Should().Be(InputEndReason.DeviceDisconnected);
        user.Read<Vector2>(move).Should().Be(new Vector2(1, -1), "the keys are still held");
        user.IsTriggered(fire).Should().BeTrue("the mouse button is still held");

        started.Clear();
        game.Host.NotifyJoypadConnection(0, true, "pad-guid", "pad-serial", "pad");
        game.Tick();
        started.Should().BeEmpty("a pad coming back presses nothing");
        game.Button(JoyButton.A, false, 0);
        game.Button(JoyButton.A, true, 0);
        game.Tick();
        started.Should().Equal("jump");
    }

    // There is no maximum of simultaneous actions: 256 actions held at once (a stress case, not a supported limit) all
    // trigger, and letting half of them go ends exactly those.
    [Fact]
    public void ManyActionsActiveAtOnce_AllTrigger_AndReleasingSomeEndsOnlyThose()
    {
        const int Count = 256;
        using var rig = new Rig();
        var actions = new EnhancedInputAction[Count];
        var bindings = new ActionBinding[Count];
        for (int i = 0; i < Count; i++)
        {
            actions[i] = Make.Action($"many_{i}");
            bindings[i] = Make.Bind(actions[i], InputSource.ForVirtual($"many_{i}"));
        }
        rig.Add(Make.Context("many", bindings));
        // Over four frames (64 changes each, within the 128 input steps a tick takes; docs/limits.md), then all at once.
        for (int frame = 0; frame < 4; frame++)
        {
            for (int i = frame * 64; i < (frame + 1) * 64; i++) rig.Player.SetVirtualControl($"many_{i}", 1f);
            rig.Tick();
        }
        actions.Count(a => rig.Player.IsTriggered(a)).Should().Be(Count);

        for (int i = 0; i < Count; i += 2) rig.Player.SetVirtualControl($"many_{i}", 0f);   // 128 changes: one tick
        rig.Tick();
        for (int i = 0; i < Count; i++)
            rig.Player.IsTriggered(actions[i]).Should().Be(i % 2 == 1, $"many_{i}");
    }

    // ---- contexts and ownership together ----------------------------------------------------------------------------------

    // Gameplay (0) moves with WASD, jumps with Space or pad A and crouches with C; crouching opens a vehicle (5) from its
    // Started callback, which drives with W and boosts with Shift + W; a menu (10) confirms with Space. Held W is handed
    // over and back as docs/concepts.md "Handing input over" says (Blocked, never released; back as held all along, no
    // press); Shift and W pressed at the same moment work the chord; Space under the menu is confirm's; and the held pad,
    // moved to another user, leaves this user's jump Canceled (DeviceReassigned) and presses nothing for the other.
    [Fact]
    public void ContextsChordsHandBackCallbacksAndAReassignedPad_Together()
    {
        using var game = new Game(fixture);
        var move = Make.Action("move", ActionValueKind.Axis2D);
        var jump = Make.Action("jump");
        var crouch = Make.Action("crouch");
        var drive = Make.Action("drive");
        var boost = Make.Action("boost");
        var confirm = Make.Action("confirm");
        var gameplay = Make.Context("gameplay",
            Make.Bind(move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D)),
            Make.Bind(jump, Key.Space), Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A)),
            Make.Bind(crouch, Key.C));
        var vehicle = Make.Context("vehicle", Make.Bind(drive, Key.W), Make.Bind(boost, InputSourcePath.Parse("key:shift + key:w")));
        var menu = Make.Context("menu", Make.Bind(confirm, Key.Space));
        game.Host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "pad 0");
        game.Host.NotifyJoypadConnection(1, true, "guid-1", "serial-1", "pad 1");
        var user = game.Host.CreateUser(InputRoute.ForWindow(game.Window).WithDevices(game.Host.GetJoypadDevice(0)));
        var other = game.Host.CreateUser(InputRoute.ForDevices(game.Host.GetJoypadDevice(1)));
        user.PushContext(gameplay);
        other.PushContext(gameplay);
        var events = new List<string>();
        foreach (var action in new[] { move, jump, drive, boost, confirm })
            user.On(action, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled,
                e => events.Add(e.Event == ActionEvents.Started ? $"{e.Action.Name} Started" : $"{e.Action.Name} {e.Event} {e.EndReason}"));
        var otherStarts = new List<string>();
        other.On(jump, ActionEvents.Started, e => otherStarts.Add(e.Action.Name));
        ContextHandle driving = null;
        user.On(crouch, ActionEvents.Started, _ => driving = user.PushContext(vehicle, 5));
        user.On(crouch, ActionEvents.Completed, _ => driving?.Dispose());

        // W held for move; crouching opens the vehicle from the callback: drive takes W without a press, move is Blocked.
        game.Key(Key.W, true);
        game.Tick();
        events.Clear();
        game.Key(Key.C, true);
        game.Tick(count: 2);
        events.Should().Contain("move Canceled Blocked").And.Contain("drive Started");
        events.Should().NotContain(e => e.StartsWith("move Completed"), "taken away is never a release");
        user.IsTriggered(drive).Should().BeTrue();
        user.GetState(drive).InputEdges.HasFlag(InputEdges.Pressed).Should().BeFalse("nothing was pressed: W was handed over held");

        // Shift and W again at the same moment work the chord; drive, in the same context, keeps W.
        game.Key(Key.W, false);
        game.Tick();
        events.Clear();
        game.Key(Key.Shift, true);
        game.Key(Key.W, true);
        game.Tick();
        events.Should().Contain("boost Started").And.Contain("drive Started");
        events.Should().NotContain("move Started", "W is the vehicle's while it uses it");
        game.Key(Key.Shift, false);
        game.Tick();

        // Standing up closes the vehicle while W is still held: move gets W back as held all along, with no press.
        events.Clear();
        game.Key(Key.C, false);
        game.Tick(count: 2);
        events.Should().Contain("drive Canceled ContextRemoved").And.Contain("move Started");
        user.GetState(move).InputEdges.HasFlag(InputEdges.Pressed).Should().BeFalse("handed back held all along");
        user.Read<Vector2>(move).Should().Be(new Vector2(0, -1));

        // Under the menu a fresh Space is confirm's; the pad's A still jumps (the menu does not bind it).
        user.PushContext(menu, 10);
        game.Tick();
        events.Clear();
        game.Key(Key.Space, true);
        game.Button(JoyButton.A, true, 0);
        game.Tick();
        events.Should().Contain("confirm Started").And.Contain("jump Started");
        game.Key(Key.Space, false);
        game.Tick();

        // The held pad moves to the other user: this user's jump ends DeviceReassigned; the other gets no press from it.
        events.Clear();
        game.Host.TransferDevice(game.Host.GetJoypadDevice(0), other);
        game.Tick();
        events.Should().Contain("jump Canceled DeviceReassigned");
        otherStarts.Should().BeEmpty("the transfer moves the claim, not a held press");
        game.Button(JoyButton.A, false, 0);
        game.Tick();
        game.Button(JoyButton.A, true, 0);
        game.Tick();
        otherStarts.Should().Equal("jump");
        user.IsTriggered(jump).Should().BeFalse();
    }

    // ---- multi-user lifecycle ------------------------------------------------------------------------------------------

    // A user closed from its own Started or Triggered callback in the middle of the host's tick: the other user, ticked in
    // the same host tick, still gets its own events and keeps its held input; the closed user's pad goes to nobody, and
    // later input on it reaches no one and breaks nothing.
    [Theory]
    [InlineData(ActionEvents.Started)]
    [InlineData(ActionEvents.Triggered)]
    public void AUserClosedDuringDispatch_LeavesTheOtherUsersEventsAndHeldInputIntact(ActionEvents closeOn)
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "pad 0");
            host.NotifyJoypadConnection(1, true, "guid-1", "serial-1", "pad 1");
            var jump = Make.Action("jump");
            var fire = Make.Action("fire");
            var context = Make.Context("play", Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A)), Make.Bind(fire, InputSource.ForJoyButton(JoyButton.B)));
            var first = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(0)));
            var second = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(1)));
            first.PushContext(context);
            second.PushContext(context);
            var seen = new List<string>();
            first.On(jump, closeOn, _ => first.Close());
            second.On(jump, ActionEvents.Started | ActionEvents.Triggered, e => seen.Add($"{e.Action.Name} {e.Event}"));
            second.On(fire, ActionEvents.Started | ActionEvents.Triggered, e => seen.Add($"{e.Action.Name} {e.Event}"));

            // Both users' presses arrive in the same tick; the second user also holds fire from before.
            host.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.B, Pressed = true, Device = 1 });
            host.Tick(Rig.Dt);
            seen.Clear();
            host.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 });
            host.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 1 });
            host.Tick(Rig.Dt);

            first.IsOpen.Should().BeFalse("it closed itself from its callback");
            seen.Should().Contain(new[] { "jump Started", "jump Triggered" }, "the second user's events of that tick were dispatched");
            second.IsTriggered(fire).Should().BeTrue("its held input is untouched");

            seen.Clear();
            host.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = false, Device = 0 });
            host.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 });
            FluentActions.Invoking(() => host.Tick(Rig.Dt)).Should().NotThrow();
            seen.Should().NotContain("jump Started", "the closed user's pad is no one else's (the held jump still raises its steady Triggered)");
            second.IsTriggered(jump).Should().BeTrue();
            second.IsTriggered(fire).Should().BeTrue();
        }
        finally { host.Free(); }
    }

    // ---- low frame rate with high-frequency input ------------------------------------------------------------------------

    // Frames of 100 to 250 ms, each with many events (below the input limits). Time is real within a frame: a hold, a tap
    // and a buffer measure the time between the events, not the frame; every press is seen; a cut ends as a cut; and
    // nothing is left held once everything is let go.
    [Fact]
    public void LongFramesFullOfInput_KeepTimeExactly_LoseNoPress_AndLeaveNothingStuck()
    {
        var hold = Make.Action("hold");
        var tap = Make.Action("tap");
        var dodge = Make.Action("dodge");
        var plain = Make.Action("plain");
        var turn = Make.Action("turn", ActionValueKind.Axis2D);
        var stick = Make.Action("stick", ActionValueKind.Axis2D);
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(hold, Key.H, new HoldTrigger { HoldSeconds = 0.3f }),
            Make.Bind(tap, Key.T, new TapTrigger { TapSeconds = 0.2f }),
            Make.Bind(dodge, Key.B, new BufferTrigger { BufferSeconds = 0.15f }),
            Make.Bind(plain, Key.P),
            Make.Bind(turn, InputSource.ForMouseMotion()),
            Make.Bind(stick, InputSource.ForJoyStick(JoyStickSide.Left))));
        var player = rig.Player;
        int plainStarts = 0, plainEnds = 0;
        player.Bind(plain, ActionEvents.Started, _ => plainStarts++);
        player.Bind(plain, ActionEvents.Completed, _ => plainEnds++);
        // The player's clock places each event within its frame (event times on), as Godot's timestamps do.
        ulong frameStart = 1_000_000, now = frameStart;
        player.Clock = () => now;
        player.UseEventTimes = true;
        rig.Tick(1, 0.0);
        void At(double ms) => now = frameStart + (ulong)Math.Round(ms * 1000.0);
        void Frame(double seconds)
        {
            now = frameStart + (ulong)Math.Round(seconds * 1_000_000.0);
            rig.Tick(1, seconds);
            frameStart = now;
        }

        // Frame 1 (250 ms): H pressed at 10 ms and let go at 200 ms is no hold (0.19 s); T tapped in 100 ms is a tap; 20
        // presses of P all count; 60 mouse moves add up; the stick ends where its last sample is.
        At(10); player.FeedEvent(Rig.KeyEvent(Key.H, true));
        At(20); player.FeedEvent(Rig.KeyEvent(Key.T, true));
        At(120); player.FeedEvent(Rig.KeyEvent(Key.T, false));
        At(200); player.FeedEvent(Rig.KeyEvent(Key.H, false));
        for (int i = 0; i < 20; i++)
        {
            At(30 + i * 8); player.FeedEvent(Rig.KeyEvent(Key.P, true));
            At(34 + i * 8); player.FeedEvent(Rig.KeyEvent(Key.P, false));
        }
        for (int i = 0; i < 60; i++)
        {
            At(5 + i * 4); player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(1, 0), ScreenRelative = new Vector2(1, 0) });
        }
        for (int i = 0; i < 10; i++)
        {
            At(50 + i * 15); player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = 0.1f * (i + 1), Device = 0 });
        }
        Frame(0.25);
        player.WasTriggered(hold).Should().BeFalse("held 0.19 s of a 0.3 s hold");
        player.WasTriggered(tap).Should().BeTrue("released after 0.1 s of a 0.2 s tap");
        plainStarts.Should().Be(20, "every press within the frame counts");
        plainEnds.Should().Be(20);
        player.GetValue(turn).AsVector2().X.Should().BeApproximately(60f, 1e-3f, "motion adds up over the frame");
        player.GetValue(stick).AsVector2().X.Should().BeApproximately(1f, 1e-4f, "a stick reads its latest sample");

        // Frames 2 and 3: H pressed 10 ms into a 250 ms frame and let go 100 ms into the next is held 0.34 s: the hold
        // completes in the second frame, at the moment its time is up.
        At(10); player.FeedEvent(Rig.KeyEvent(Key.H, true));
        Frame(0.25);
        player.IsTriggered(hold).Should().BeFalse("0.24 s so far");
        At(100); player.FeedEvent(Rig.KeyEvent(Key.H, false));
        Frame(0.25);
        player.WasTriggered(hold).Should().BeTrue("held 0.34 s");

        // Frame 4: B pressed 200 ms into a 250 ms frame is still within its 0.15 s buffer at the frame's end, and is used
        // once. (A press early in a long frame outlives its window by the frame's end but is still triggered there: known
        // defect, KnownDefects/TimingKnownDefects.)
        At(200); player.FeedEvent(Rig.KeyEvent(Key.B, true));
        At(201); player.FeedEvent(Rig.KeyEvent(Key.B, false));
        Frame(0.25);
        player.TryConsumeBufferedTrigger(dodge).Should().BeTrue("pressed 0.05 s before the frame ended");
        player.TryConsumeBufferedTrigger(dodge).Should().BeFalse("one press is used once");

        // Frame 6: a hold in progress cut by focus loss in a 100 ms frame ends Canceled, never Completed.
        At(10); player.FeedEvent(Rig.KeyEvent(Key.H, true));
        Frame(0.1);
        var ends = new List<string>();
        player.Bind(hold, ActionEvents.Completed | ActionEvents.Canceled, e => ends.Add($"{e.Event} {e.EndReason}"));
        At(50); player.ClearRawInput(InputEndReason.FocusLost);
        Frame(0.1);
        ends.Should().Equal("Canceled FocusLost");

        // Everything let go, then quiet frames: nothing is left held or active.
        player.FeedEvent(Rig.KeyEvent(Key.H, false));
        player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = 0f, Device = 0 });
        for (int i = 0; i < 5; i++) Frame(0.25);
        foreach (var action in new[] { hold, tap, dodge, plain, turn, stick })
        {
            player.GetState(action).Phase.Should().Be(TriggerPhase.Idle, action.Name);
            player.GetState(action).IsInputDown.Should().BeFalse(action.Name);
        }
    }
}
