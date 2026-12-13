using System.Globalization;
using System.Text;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// REC-1, REC-2: the replay guarantee of docs/recording-and-tools.md, checked tick by tick through the user API. A
/// recording "plays back so the same action values, phases and events happen on the same ticks"; the recorded time
/// step replaces the one the user is ticked with; live input (events, injections, virtual controls, backend devices,
/// live cut-offs) is ignored meanwhile; context and control-scheme changes are the game's to make again. Each scenario
/// runs live while recording, then replays into a fresh user on a fresh host (and after saving and loading the file),
/// and compares a full fingerprint of every action after every tick: phase, previous phase, raw value, events, counts,
/// held times, end reason and event log, plus the tick's delta and input time.
/// </summary>
[Collection("Godot")]
public sealed class ReplayGuaranteeTests
{
    private const string DeviceType = "replaywheel";

    private sealed class Game
    {
        public readonly EnhancedInputAction Jump = Make.Action("replay_g_jump");
        public readonly EnhancedInputAction Charge = Make.Action("replay_g_charge");
        public readonly EnhancedInputAction Tap = Make.Action("replay_g_tap");
        public readonly EnhancedInputAction Move = Make.Action("replay_g_move", ActionValueKind.Axis2D);
        public readonly EnhancedInputAction Steer = Make.Action("replay_g_steer", ActionValueKind.Axis1D);
        public readonly EnhancedInputAction Fire = Make.Action("replay_g_fire");
        public readonly EnhancedInputAction Throttle = Make.Action("replay_g_throttle", ActionValueKind.Axis1D);
        public readonly EnhancedInputAction Pedal = Make.Action("replay_g_pedal", ActionValueKind.Axis1D);
        public readonly EnhancedInputAction Confirm = Make.Action("replay_g_confirm");
        public readonly EnhancedInputAction Grouped = Make.Action("replay_g_grouped");
        public readonly EnhancedInputAction KeyboardOnly = Make.Action("replay_g_keyboard_only");
        public readonly EnhancedInputAction Stick = Make.Action("replay_g_stick", ActionValueKind.Axis2D);
        public readonly EnhancedInputMappingContext Ground;
        public readonly EnhancedInputMappingContext Menu;
        public readonly InputControlScheme Keyboard = InputControlScheme.Create("replay keyboard", DeviceKinds.KeyboardMouse, new[] { "kbm" }, DeviceKinds.KeyboardMouse);
        public readonly InputControlScheme Pad = InputControlScheme.Create("replay pad", DeviceKinds.Joypad, new[] { "pad" }, DeviceKinds.Joypad);

        public Game()
        {
            Ground = Make.Context("replay_ground",
                Make.Bind(Jump, Key.Space, new PressedTrigger()),
                Make.Bind(Charge, Key.E, new HoldTrigger { HoldSeconds = 0.3f }),
                Make.Bind(Tap, Key.Q, new TapTrigger { TapSeconds = 0.2f }),
                Make.Bind(Move, InputSourcePath.Parse("keys:w/s/a/d")),
                Make.Bind(Steer, InputSource.ForJoyAxis(JoyAxis.LeftX)),
                Make.Bind(Fire, InputSource.ForJoyButton(JoyButton.A)),
                Make.Bind(Pedal, InputSource.ForDeviceControl(DeviceType, "pedal")),
                Make.Bind(Stick, InputSource.ForVirtual("replay_touch_move")),
                // In a context, so the replaying user knows it by id (see SurfacesSuspectedBugTests for one in none).
                Make.Bind(Throttle, InputSource.ForVirtual("replay_unused")));
            Ground.Add(Grouped, InputSource.ForKey(Key.G)).InGroups("kbm");
            Ground.Add(Grouped, InputSource.ForJoyButton(JoyButton.X)).InGroups("pad");
            Ground.Add(KeyboardOnly, InputSource.ForKey(Key.H)).InGroups("kbm");
            Menu = Make.Context("replay_menu", Make.Bind(Confirm, Key.Space, new PressedTrigger()));
            Menu.BlockLowerPriority = true;
        }

        public EnhancedInputAction[] All => new[] { Jump, Charge, Tap, Move, Steer, Fire, Throttle, Pedal, Confirm, Grouped, KeyboardOnly, Stick };

        public void Prepare(InputUser user)
        {
            user.PushContext(Ground);
            var runtime = user.State.Runtime;
            runtime.ControlSchemes.Add(Keyboard);
            runtime.ControlSchemes.Add(Pad);
        }
    }

    /// <summary>One tick of a scenario: game code (made again in the replay), input (recorded), and the delta.</summary>
    private sealed record Step(double Dt, Action<InputUser> Input = null, Action<InputUser> GameCode = null);

    private static string Fingerprint(InputUser user, Game game)
    {
        var frame = user.CaptureTick();
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"tick {frame.Tick} dt {frame.Delta:R} t {frame.InputTime:R}");
        foreach (var action in game.All)
        {
            var s = frame.GetState(action);
            if (s == null)
            {
                text.Append(CultureInfo.InvariantCulture, $"\n  {action.Name}: none");
                continue;
            }
            text.Append(CultureInfo.InvariantCulture,
                $"\n  {action.Name}: {s.PreviousPhase}->{s.Phase} raw {s.Value.Raw} [{s.Events}] down {s.IsInputDown} end {s.EndReason}"
                + $" n {s.StartedCount}/{s.TriggeredCount}/{s.CompletedCount}/{s.CanceledCount} p/r {s.PressCount}/{s.ReleaseCount}"
                + $" held {s.TriggeredSeconds:F9} el {s.ElapsedSeconds:F9} log {string.Join(",", s.EventLog.Select(e => e.EndReason is { } r ? $"{e.Event}({r})" : e.Event.ToString()))}");
        }
        return text.ToString();
    }

    /// <summary>The line of one action in a fingerprint.</summary>
    private static string LineOf(string print, EnhancedInputAction action)
        => print.Split('\n').Single(l => l.StartsWith($"  {action.Name}: ", StringComparison.Ordinal));

    private static EnhancedInput NewHost() => new() { IsMainHost = false, TickMode = TickMode.Manual };

    /// <summary>Runs the scenario live on <paramref name="user"/> while recording it.</summary>
    private static List<string> Live(InputUser user, Game game, IReadOnlyList<Step> steps, out InputRecording recording)
    {
        var prints = new List<string>();
        user.Recording.Start("replay guarantee");
        foreach (var step in steps)
        {
            step.GameCode?.Invoke(user);
            step.Input?.Invoke(user);
            user.Host.Tick(step.Dt);
            prints.Add(Fingerprint(user, game));
        }
        recording = user.Recording.Stop();
        return prints;
    }

    /// <summary>
    /// Replays into <paramref name="user"/>: the game code again at the same ticks, live junk on every tick (it must be
    /// ignored), and the host ticked with <paramref name="tickDt"/> (the recorded step must win).
    /// </summary>
    private static List<string> Replay(InputUser user, Game game, IReadOnlyList<Step> steps, InputRecording recording, double tickDt, Action<InputUser, int> live = null)
    {
        var prints = new List<string>();
        user.Recording.StartReplay(recording);
        for (int i = 0; i < steps.Count; i++)
        {
            user.Recording.IsReplaying.Should().BeTrue($"tick {i} of {steps.Count} is still to replay");
            steps[i].GameCode?.Invoke(user);
            user.Feed(Rig.KeyEvent(Key.D, true));   // live input: ignored
            user.Feed(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 });
            user.Inject(game.Throttle, 0.25f);
            user.SetVirtualControl("replay_touch_move", Vector2.One);
            live?.Invoke(user, i);
            user.Host.Tick(tickDt);
            prints.Add(Fingerprint(user, game));
        }
        user.Recording.IsReplaying.Should().BeFalse("every recorded tick was played");
        return prints;
    }

    private static void ShouldMatch(List<string> replayed, List<string> live, string because)
    {
        replayed.Should().HaveCount(live.Count);
        for (int i = 0; i < live.Count; i++)
            replayed[i].Should().Be(live[i], $"tick {i} replays as it ran ({because})");
    }

    private static (EnhancedInput Host, InputUser User) Fresh(Game game, InputRoute route = null)
    {
        var host = NewHost();
        var user = host.CreateUser(route ?? InputRoute.Manual());
        game.Prepare(user);
        return (host, user);
    }

    private static void KeyTo(InputUser user, Key key, bool down) => user.Feed(Rig.KeyEvent(key, down));

    private static Action<InputUser> Pad(JoyButton button, bool down) => u => u.Feed(new InputEventJoypadButton { ButtonIndex = button, Pressed = down, Device = 0 });

    private static Action<InputUser> Axis(float value) => u => u.Feed(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = value, Device = 0 });

    // Keys, a pad, injections, holds and taps under uneven deltas.
    private static List<Step> Basic(Game game)
    {
        var steps = new List<Step>
        {
            new(1 / 60.0, u => KeyTo(u, Godot.Key.Space, true)),
            new(1 / 30.0, u => KeyTo(u, Godot.Key.Space, false)),
            new(1 / 144.0, u => { KeyTo(u, Godot.Key.W, true); KeyTo(u, Godot.Key.D, true); }),
            new(1 / 60.0, u => KeyTo(u, Godot.Key.E, true)),
        };
        for (int i = 0; i < 20; i++) steps.Add(new(i % 3 == 0 ? 1 / 45.0 : 1 / 60.0));
        steps.Add(new(1 / 60.0, u => { KeyTo(u, Godot.Key.E, false); KeyTo(u, Godot.Key.Q, true); }));
        steps.Add(new(0.05, u => KeyTo(u, Godot.Key.Q, false)));
        steps.Add(new(1 / 60.0, u => { Axis(0.8f)(u); Pad(JoyButton.A, true)(u); u.Inject(game.Throttle, 0.6f); }));
        steps.Add(new(1 / 60.0, u => { Axis(-0.3f)(u); u.Inject(game.Throttle, 0.6f); }));
        steps.Add(new(1 / 60.0, u => { Axis(0f)(u); Pad(JoyButton.A, false)(u); KeyTo(u, Godot.Key.W, false); u.SetVirtualControl("replay_touch_move", new Vector2(0.5f, -0.25f)); }));
        steps.Add(new(0.0, u => { KeyTo(u, Godot.Key.D, false); u.SetVirtualControl("replay_touch_move", Vector2.Zero); }));   // a zero-length tick
        steps.Add(new(1 / 60.0));
        return steps;
    }

    // ------------------------------------------------------------------
    //  The core guarantee
    // ------------------------------------------------------------------

    [Fact]
    public void AReplay_ReproducesEveryTick_WhateverDeltaTheHostIsTickedWith_AndAfterSavingAndLoading()
    {
        var game = new Game();
        var steps = Basic(game);
        List<string> live;
        InputRecording recording;
        var (host, user) = Fresh(game);
        try { live = Live(user, game, steps, out recording); }
        finally { host.Free(); }
        recording.Ticks.Should().HaveCount(steps.Count);
        live.Should().OnlyHaveUniqueItems("the fingerprint changes every tick (the tick number at least)");

        foreach (double tickDt in new[] { Rig.Dt, 0.5, 0.0 })
        {
            (host, user) = Fresh(game);
            try
            {
                int finished = 0;
                user.Recording.ReplayFinished += () => finished++;
                ShouldMatch(Replay(user, game, steps, recording, tickDt), live, $"host ticked with {tickDt}");
                finished.Should().Be(1, "ReplayFinished is raised once, when the last recorded tick has played");
                KeyTo(user, Key.Space, true);
                host.Tick(Rig.Dt);
                user.IsTriggered(game.Jump).Should().BeTrue("live input counts again after the replay");
            }
            finally { host.Free(); }
        }

        string path = $"user://replay_guarantee_{Guid.NewGuid():N}.json";
        try
        {
            recording.Save(path).Should().Be(Error.Ok);
            var loaded = InputRecording.Load(path);
            loaded.Should().NotBeNull();
            loaded.Notes.Should().Be("replay guarantee");
            (host, user) = Fresh(game);
            try { ShouldMatch(Replay(user, game, steps, loaded, Rig.Dt), live, "loaded from a file"); }
            finally { host.Free(); }
        }
        finally { DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path)); }
    }

    [Fact]
    public void ReplayingTwiceIntoOneUser_GivesTheSameTicks_AndReplayIntoEndsInTheSameState()
    {
        var game = new Game();
        var steps = Basic(game);
        var (host, user) = Fresh(game);
        List<string> live;
        InputRecording recording;
        try { live = Live(user, game, steps, out recording); }
        finally { host.Free(); }

        (host, user) = Fresh(game);
        try
        {
            ShouldMatch(Replay(user, game, steps, recording, Rig.Dt), live, "first replay");
            host.Tick(Rig.Dt);   // one live tick between them: nothing is held after a replay
            ShouldMatch(Replay(user, game, steps, recording, Rig.Dt).Select(Untick).ToList(), live.Select(Untick).ToList(), "second replay");

            var (otherHost, other) = Fresh(game);
            try
            {
                recording.ReplayInto(other);
                Untick(Fingerprint(other, game)).Should().Be(Untick(live[^1]), "ReplayInto ends where the replay ends");
            }
            finally { otherHost.Free(); }
        }
        finally { host.Free(); }

        // The tick number and the input time differ between replays into one user; everything else must not.
        static string Untick(string print) => print[(print.IndexOf('\n', StringComparison.Ordinal))..];
    }

    // ------------------------------------------------------------------
    //  Game code made again: contexts and control schemes
    // ------------------------------------------------------------------

    private static List<Step> WithContextChanges(Game game)
    {
        ContextHandle menu = null;
        return new List<Step>
        {
            new(Rig.Dt, u => KeyTo(u, Godot.Key.Space, true)),
            new(Rig.Dt),
            // The menu opens while Space is held: it ignores the held key until it is released, and blocks gameplay.
            new(Rig.Dt, GameCode: u => menu = u.PushContext(game.Menu, 10, new ContextOptions { IgnoreHeldSourcesUntilReleased = true })),
            new(Rig.Dt, u => KeyTo(u, Godot.Key.Space, false)),
            new(Rig.Dt, u => { KeyTo(u, Godot.Key.Space, true); KeyTo(u, Godot.Key.E, true); }),
            new(Rig.Dt),
            // Closed while Space and E are held.
            new(Rig.Dt, GameCode: _ => menu.Dispose()),
            new(0.2),
            new(0.2, u => { KeyTo(u, Godot.Key.Space, false); KeyTo(u, Godot.Key.E, false); }),
            // Gameplay removed and pushed back under a held key.
            new(Rig.Dt, u => KeyTo(u, Godot.Key.W, true)),
            new(Rig.Dt, GameCode: u => u.ForceRemoveContext(game.Ground)),
            new(Rig.Dt, GameCode: u => u.PushContext(game.Ground)),
            new(Rig.Dt, u => KeyTo(u, Godot.Key.W, false)),
            new(Rig.Dt),
        };
    }

    [Fact]
    public void ContextChanges_MadeAgainAtTheSameTicks_ReplayIdentically()
    {
        var game = new Game();
        var (host, user) = Fresh(game);
        List<string> live;
        InputRecording recording;
        try { live = Live(user, game, WithContextChanges(game), out recording); }
        finally { host.Free(); }
        live.Should().Contain(p => LineOf(p, game.Confirm).Contains("[Started, Triggered]", StringComparison.Ordinal), "the scenario reaches the menu");
        live.Should().Contain(p => LineOf(p, game.Move).Contains("Canceled(", StringComparison.Ordinal), "and removes gameplay under a held key");

        (host, user) = Fresh(game);
        try { ShouldMatch(Replay(user, game, WithContextChanges(game), recording, Rig.Dt), live, "contexts changed again"); }
        finally { host.Free(); }
    }

    // The documented limit, pinned: context changes are not in the recording, so a replay without them differs.
    [Fact]
    public void ContextChanges_AreNotRecorded_SoAReplayWithoutThemDiffers()
    {
        var game = new Game();
        var (host, user) = Fresh(game);
        List<string> live;
        InputRecording recording;
        try { live = Live(user, game, WithContextChanges(game), out recording); }
        finally { host.Free(); }
        var json = recording.ToJson();
        json.Should().NotContain(game.Menu.Name).And.NotContain(game.Ground.Name);

        var inputsOnly = WithContextChanges(game).Select(s => s with { GameCode = null }).ToList();
        (host, user) = Fresh(game);
        try { Replay(user, game, inputsOnly, recording, Rig.Dt).Should().NotEqual(live); }
        finally { host.Free(); }
    }

    private static List<Step> WithSchemeChanges(Game game) => new()
    {
        new(Rig.Dt, GameCode: u => u.ControlSchemes.Lock(game.Keyboard)),
        new(Rig.Dt, u => { KeyTo(u, Godot.Key.G, true); KeyTo(u, Godot.Key.H, true); }),
        new(Rig.Dt),
        // The scheme changes under the held keys: their bindings leave the plan.
        new(Rig.Dt, GameCode: u => u.ControlSchemes.Lock(game.Pad)),
        new(Rig.Dt, Pad(JoyButton.X, true)),
        new(Rig.Dt, u => { KeyTo(u, Godot.Key.G, false); KeyTo(u, Godot.Key.H, false); }),
        new(Rig.Dt, GameCode: u => u.ControlSchemes.Lock(game.Keyboard)),
        new(Rig.Dt, Pad(JoyButton.X, false)),
        new(Rig.Dt, GameCode: u => u.ControlSchemes.Unlock()),
        new(Rig.Dt),
    };

    [Fact]
    public void ControlSchemeChanges_MadeAgainAtTheSameTicks_ReplayIdentically_WithTheirEndReason()
    {
        var game = new Game();
        var (host, user) = Fresh(game);
        List<string> live;
        InputRecording recording;
        try { live = Live(user, game, WithSchemeChanges(game), out recording); }
        finally { host.Free(); }
        live.Should().Contain(p => LineOf(p, game.KeyboardOnly).Contains("Canceled(ControlSchemeChanged)", StringComparison.Ordinal),
            "the scenario ends a held action by a scheme change");

        (host, user) = Fresh(game);
        try { ShouldMatch(Replay(user, game, WithSchemeChanges(game), recording, Rig.Dt), live, "schemes changed again"); }
        finally { host.Free(); }
    }

    // Auto-switching follows the device used, and a scheme switches in only when the user can use the devices it
    // requires: the keyboard comes with a window route, the pad with a pad filter. Recorded with both, replayed into a
    // user whose host has both too: the same switches at the same ticks. (Without the pad on the replay host it differs:
    // SurfacesSuspectedBugTests.AutoSwitchedSchemes_ReplayTheSame_WithoutThePadOnTheReplayHost.)
    [Fact]
    public void AutoSwitchedSchemes_ReplayIdentically_WhenTheReplayHostHasThePadsTheSchemesNeed()
    {
        var game = new Game();
        var steps = AutoSwitching();
        List<string> live;
        InputRecording recording;
        var window = new Window { Visible = false };
        ((SceneTree)Engine.GetMainLoop()).Root.AddChild(window);
        try
        {
            var host = NewHost();
            try
            {
                host.NotifyJoypadConnection(0, true, "030000005e040000120b000000000000", null, "Replay Pad");
                var user = host.CreateUser(InputRoute.ForWindow(window).WithDevices(DeviceFilter.AnyJoypad));
                game.Prepare(user);
                live = Live(user, game, steps, out recording);
                user.ControlSchemes.Active.Should().BeSameAs(game.Keyboard, "the keyboard was used last");
            }
            finally { host.Free(); }
            live.Should().Contain(p => LineOf(p, game.KeyboardOnly).Contains("Canceled(ControlSchemeChanged)", StringComparison.Ordinal), "the pad switched the scheme");

            host = NewHost();
            try
            {
                host.NotifyJoypadConnection(0, true, "030000005e040000120b000000000000", null, "Live Pad");
                var user = host.CreateUser(InputRoute.ForWindow(window).WithDevices(DeviceFilter.AnyJoypad));
                game.Prepare(user);
                ShouldMatch(Replay(user, game, steps.Select(s => s with { Input = null }).ToList(), recording, Rig.Dt), live, "auto-switched again");
            }
            finally { host.Free(); }
        }
        finally { window.Free(); }
    }

    private static List<Step> AutoSwitching() => new()
    {
        new(Rig.Dt, u => KeyTo(u, Godot.Key.H, true)),
        new(Rig.Dt),
        new(Rig.Dt, Pad(JoyButton.X, true)),   // the pad is used: the pad scheme, and H's binding leaves the plan
        new(Rig.Dt),
        new(Rig.Dt, u => { Pad(JoyButton.X, false)(u); KeyTo(u, Godot.Key.H, false); }),
        new(Rig.Dt, u => KeyTo(u, Godot.Key.G, true)),   // the keyboard again
        new(Rig.Dt, u => KeyTo(u, Godot.Key.G, false)),
        new(Rig.Dt),
    };

    // A cut-off whose reason is the control scheme (ClearInput by game code is recorded with its reason), and a file
    // written before 1.0.0-alpha.6 that names it "ModeChanged", replay to the same ticks.
    [Fact]
    public void ARecordedSchemeCut_UnderItsOldName_ReplaysAsControlSchemeChanged()
    {
        var game = new Game();
        var steps = new List<Step>
        {
            new(Rig.Dt, u => { KeyTo(u, Godot.Key.E, true); u.BeginInjection(game.Throttle, 0.5f); }),
            new(Rig.Dt),
            new(Rig.Dt, u => u.ClearInput(InputEndReason.ControlSchemeChanged)),
            new(Rig.Dt, u => KeyTo(u, Godot.Key.E, false)),
            new(Rig.Dt),
        };
        var (host, user) = Fresh(game);
        List<string> live;
        InputRecording recording;
        try { live = Live(user, game, steps, out recording); }
        finally { host.Free(); }
        string json = recording.ToJson();
        json.Should().Contain("\"why\":\"ControlSchemeChanged\"");
        live[2].Should().Contain("Canceled(ControlSchemeChanged)");

        var old = InputRecording.FromJson(json.Replace("\"why\":\"ControlSchemeChanged\"", "\"why\":\"ModeChanged\"", StringComparison.Ordinal));
        old.Should().NotBeNull();
        old.Ticks.SelectMany(t => t.Inputs).Where(i => i.Kind is RecordedInputKind.Cancel or RecordedInputKind.ClearAll or RecordedInputKind.InjectCut)
            .Should().NotBeEmpty().And.OnlyContain(i => i.Reason == InputEndReason.ControlSchemeChanged);
        (host, user) = Fresh(game);
        try { ShouldMatch(Replay(user, game, steps.Select(s => s with { Input = null }).ToList(), old, Rig.Dt), live, "the old reason name"); }
        finally { host.Free(); }
    }

    [Theory]
    [InlineData("cancel", "{\"t\":\"cancel\",\"kind\":\"PhysicalKey\",\"code\":69,\"dev\":-1,\"name\":null,\"why\":\"ModeChanged\"}")]
    [InlineData("inject_cut", "{\"t\":\"inject_cut\",\"name\":\"a\",\"why\":\"ModeChanged\"}")]
    [InlineData("clear", "{\"t\":\"clear\",\"why\":\"ModeChanged\"}")]
    public void EveryEntryWithAReason_ReadsTheOldName(string type, string entry)
    {
        string json = $$"""{"format":{{InputRecording.FormatVersion}},"ticks":[{"dt":0.016,"in":[{{entry}}]}]}""";
        var recording = InputRecording.FromJson(json);
        recording.Should().NotBeNull(type);
        recording.Ticks[0].Inputs.Should().ContainSingle().Which.Reason.Should().Be(InputEndReason.ControlSchemeChanged);
    }

    // ------------------------------------------------------------------
    //  Devices and users changing
    // ------------------------------------------------------------------

    private sealed class Wheel : InputBackend
    {
        public override string Name => "replay wheel";
        public void Plug() => AddDevice(DeviceType, 0, "Replay Wheel", "replay-wheel-guid");
        public void Unplug() => RemoveDevice(DeviceType, 0);
        public void Press(float value) => SetControl(DeviceType, 0, "pedal", value);
    }

    [Fact]
    public void DevicesComingAndGoing_ReplayIdentically_IntoAUserWithNoneOfThem_AndLiveDeviceChangesAreIgnored()
    {
        var game = new Game();
        var recordHost = NewHost();
        List<string> live;
        InputRecording recording;
        try
        {
            var wheel = new Wheel();
            recordHost.AddBackend(wheel);
            recordHost.NotifyJoypadConnection(0, true, "030000005e040000120b000000000000", null, "Replay Pad");
            var user = recordHost.CreateUser(InputRoute.ForDevices(recordHost.GetJoypadDevice(0)).WithDevices(DeviceFilter.AnyBackendDevice));
            game.Prepare(user);
            var steps = new List<Step>
            {
                new(Rig.Dt, GameCode: _ => wheel.Plug()),
                new(Rig.Dt, _ => wheel.Press(0.75f)),
                new(Rig.Dt, u => { recordHost.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 }); }),
                new(Rig.Dt, _ => wheel.Press(1f)),
                // Both unplugged while held: their actions end with the disconnection.
                new(Rig.Dt, _ => { wheel.Unplug(); recordHost.NotifyJoypadConnection(0, false); }),
                new(Rig.Dt),
                new(Rig.Dt, _ => { wheel.Plug(); wheel.Press(0.5f); }),
                new(Rig.Dt, _ => wheel.Press(0f)),
                new(Rig.Dt),
            };
            live = Live(user, game, steps, out recording);
            recordHost.RemoveBackend(wheel);
        }
        finally { recordHost.Free(); }
        live.Should().Contain(p => LineOf(p, game.Fire).Contains("(DeviceDisconnected)", StringComparison.Ordinal));
        live.Should().Contain(p => LineOf(p, game.Pedal).Contains("(DeviceDisconnected)", StringComparison.Ordinal));

        // The replay host has no wheel and no pad, then gets both while the replay runs: none of it counts.
        var (host, replayUser) = Fresh(game, InputRoute.ForDevices(DeviceFilter.AnyBackendDevice));
        var otherWheel = new Wheel();
        try
        {
            host.AddBackend(otherWheel);
            var replayed = Replay(replayUser, game, Enumerable.Range(0, recording.Ticks.Count).Select(_ => new Step(Rig.Dt)).ToList(), recording, Rig.Dt, (_, i) =>
            {
                if (i == 1) { otherWheel.Plug(); host.NotifyJoypadConnection(0, true, "030000005e040000120b000000000000", null, "Live Pad"); }
                if (i >= 2) otherWheel.Press(1f);
                if (i == 3) host.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 });
                if (i == 5) { otherWheel.Unplug(); host.NotifyJoypadConnection(0, false); }
            });
            ShouldMatch(replayed, live, "devices of the replay host's own are ignored");
            host.RemoveBackend(otherWheel);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void UsersJoiningAndLeaving_WhileRecording_AndWhileReplaying_DoNotChangeTheReplay()
    {
        var game = new Game();
        var recordHost = NewHost();
        List<string> live;
        InputRecording recording;
        try
        {
            recordHost.NotifyJoypadConnection(0, true, "030000005e040000120b000000000000", null, "Replay Pad");
            var pad = recordHost.GetJoypadDevice(0);
            var user = recordHost.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyJoypad));
            game.Prepare(user);
            InputUser thief = null;
            var steps = new List<Step>
            {
                new(Rig.Dt, _ => recordHost.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 })),
                new(Rig.Dt),
                // Another user joins and claims the pad while it is held, then leaves again.
                new(Rig.Dt, GameCode: _ => thief = recordHost.CreateUser(InputRoute.ForDevices(pad))),
                new(Rig.Dt),
                new(Rig.Dt, GameCode: _ => thief.Close()),
                new(Rig.Dt, _ => recordHost.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = false, Device = 0 })),
                new(Rig.Dt, _ => recordHost.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 })),
                new(Rig.Dt, _ => recordHost.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = false, Device = 0 })),
                new(Rig.Dt),
            };
            // The thief's join is game code on the recording host only: steps' GameCode runs before input in Live.
            live = Live(user, game, steps, out recording);
        }
        finally { recordHost.Free(); }
        live.Should().Contain(p => LineOf(p, game.Fire).Contains("Canceled(", StringComparison.Ordinal), "the pad taken away cut the held press");

        // Replayed into a user that owns a pad on its host, while other users join, claim that pad and leave.
        var host = NewHost();
        try
        {
            host.NotifyJoypadConnection(0, true, "030000005e040000120b000000000000", null, "Live Pad");
            var livePad = host.GetJoypadDevice(0);
            var replayUser = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyJoypad));
            game.Prepare(replayUser);
            InputUser joiner = null;
            var replayed = Replay(replayUser, game, Enumerable.Range(0, recording.Ticks.Count).Select(_ => new Step(Rig.Dt)).ToList(), recording, Rig.Dt, (_, i) =>
            {
                if (i == 1) joiner = host.CreateUser(InputRoute.ForDevices(livePad));
                if (i == 4) joiner.Close();
                if (i == 6) host.CreateUser(InputRoute.ForDevices(livePad)).Close();
            });
            ShouldMatch(replayed, live, "users on the replay host change nothing");
        }
        finally { host.Free(); }
    }

    // ------------------------------------------------------------------
    //  Time and frames during a replay
    // ------------------------------------------------------------------

    [Fact]
    public void DuringAReplay_TheCapturedFrame_CarriesTheRecordedDelta_AndInputTimeSumsTheRecording()
    {
        var game = new Game();
        var steps = Basic(game);
        var (host, user) = Fresh(game);
        InputRecording recording;
        try { Live(user, game, steps, out recording); }
        finally { host.Free(); }

        (host, user) = Fresh(game);
        try
        {
            double before = user.CaptureTick().InputTime;
            user.Recording.StartReplay(recording);
            double sum = 0;
            for (int i = 0; i < recording.Ticks.Count; i++)
            {
                host.Tick(1.0);
                var frame = user.CaptureTick();
                frame.Delta.Should().Be(recording.Ticks[i].Delta);
                sum += recording.Ticks[i].Delta;
                frame.InputTime.Should().BeApproximately(before + sum, 1e-9);
                user.Diagnostics.LastDelta.Should().Be(recording.Ticks[i].Delta);
            }
            user.Recording.IsReplaying.Should().BeFalse();
            host.Tick(0.25);
            user.CaptureTick().Delta.Should().Be(0.25, "after the replay the host's delta counts again");
            recording.Duration.Should().BeApproximately(sum, 1e-12);
        }
        finally { host.Free(); }
    }
}
