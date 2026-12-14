using Godot;

namespace GodotEnhancedInput.Tests.Prompts;

/// <summary>
/// #41: one notification for prompts. <see cref="InputUserPrompts.Changed"/> is raised once at the end of a tick in
/// which anything a prompt is read from changed (contexts, rebinds, layouts, modes, the device in use, the joypad style,
/// the icons, the configuration, the route's devices, a device connecting), and not in a tick where nothing did.
/// </summary>
[Collection("Godot")]
public sealed class PromptChangeTests
{
    private sealed class Setup : IDisposable
    {
        public readonly EnhancedInput Host = new() { TickMode = TickMode.Manual };
        public readonly EnhancedInputAction Jump = Make.Action("prompt_change_jump");
        public readonly EnhancedInputMappingContext Game;
        public readonly EnhancedInputMappingContext Menu;
        public readonly InputUser User;
        public readonly ActionBinding KeyJump;
        public int Raised;

        public Setup()
        {
            KeyJump = Make.Bind(Jump, Key.Space).Rebindable("jump");
            Game = Make.Context("game", KeyJump, Make.Bind(Jump, InputSource.ForJoyButton(JoyButton.A)));
            Menu = Make.Context("menu", Make.Bind(Jump, Key.Enter));
            User = Host.CreateUser(InputRoute.Manual());
            User.PushContext(Game);
            User.Prompts.Changed += () => Raised++;
            User.Feed(Rig.KeyEvent(Key.Q, true));   // the keyboard is the device in use: prompts list its sources
            User.Feed(Rig.KeyEvent(Key.Q, false));
            Host.Tick(Rig.Dt);   // the first plan: prompts exist now
            Raised = 0;
        }

        /// <summary>Makes a change between ticks, ticks twice, and returns how often Changed was raised in each tick.</summary>
        public (int First, int Second) Count(Action change)
        {
            Raised = 0;
            change();
            Host.Tick(Rig.Dt);
            int first = Raised;
            Raised = 0;
            Host.Tick(Rig.Dt);
            return (first, Raised);
        }

        public void Dispose() => Host.Free();
    }

    [Fact]
    public void NothingChanged_RaisesNothing()
    {
        using var s = new Setup();
        ulong version = s.User.Prompts.Version;
        s.Host.Tick(Rig.Dt);
        s.User.Feed(Rig.KeyEvent(Key.Space, true));   // input on the device already in use is not a prompt change
        s.Host.Tick(Rig.Dt);
        s.User.Feed(Rig.KeyEvent(Key.Space, false));
        s.Host.Tick(Rig.Dt);
        Assert.Equal(0, s.Raised);
        Assert.Equal(version, s.User.Prompts.Version);
    }

    [Fact]
    public void SeveralChangesInOneTick_RaiseOnce_AndTheReadsAnswerAtOnce()
    {
        using var s = new Setup();
        ulong version = s.User.Prompts.Version;
        Assert.Equal("Space", s.User.Prompts.Text(s.Jump));

        var menu = s.User.PushContext(s.Menu, priority: 100);
        s.User.Prompts.JoypadStyleOverride = JoypadStyle.PlayStation;
        s.User.Rebinding.Rebind("jump", InputSource.ForKey(Key.J));
        Assert.Equal("Enter / J", s.User.Prompts.Text(s.Jump));   // the reads follow at once; the signal waits for the tick
        Assert.Equal(0, s.Raised);

        s.Host.Tick(Rig.Dt);
        Assert.Equal(1, s.Raised);
        Assert.Equal(version + 1, s.User.Prompts.Version);

        menu.Release();
        s.Host.Tick(Rig.Dt);
        Assert.Equal(2, s.Raised);
        Assert.Equal("J", s.User.Prompts.Text(s.Jump));
        Assert.Equal(version + 2, s.User.Prompts.Version);
    }

    [Fact]
    public void EverythingAPromptIsReadFrom_RaisesItOnce()
    {
        using var s = new Setup();
        var layout = new InputBindingLayout { Id = "lefty" };
        layout.SetSource(s.Game, s.KeyJump, InputSource.ForKey(Key.L));
        var kbm = InputControlScheme.Create("kbm", DeviceKinds.KeyboardMouse, new[] { "kbm" }, DeviceKinds.KeyboardMouse);
        var pad = InputControlScheme.Create("pad", DeviceKinds.Joypad, new[] { "pad" }, DeviceKinds.Joypad);
        var config = new EnhancedInputConfig { DefaultControlScheme = kbm, PromptIcons = new PromptIconSet() };
        config.ControlSchemes.Add(kbm);
        config.ControlSchemes.Add(pad);
        config.Layouts.Add(layout);
        ContextHandle menu = null;

        var cases = new (string What, Action Change)[]
        {
            ("pushing a context", () => menu = s.User.PushContext(s.Menu, priority: 100)),
            ("releasing it", () => menu.Release()),
            ("a rebind", () => s.User.Rebinding.Rebind("jump", InputSource.ForKey(Key.K))),
            ("resetting it", () => s.User.Rebinding.Reset("jump")),
            ("applying a profile", () =>
            {
                var profile = new InputProfile();
                profile.SetOverride("jump", InputSource.ForKey(Key.P));
                s.User.Profiles.Current = profile;
            }),
            ("a change to the current profile", () => s.User.Profiles.Current.RemoveOverride("jump")),
            ("loading a configuration", () => s.User.LoadConfiguration(config, activateStartupContexts: false)),
            ("a layout", () => s.User.Layouts.Set(layout)),
            ("the base layout", () => s.User.Layouts.UseBase()),
            ("a mode", () => s.User.ControlSchemes.Lock(pad)),
            ("a joypad style override", () => s.User.Prompts.JoypadStyleOverride = JoypadStyle.Nintendo),
            ("clearing it", () => s.User.Prompts.JoypadStyleOverride = null),
            ("an icon set", () => s.User.Prompts.IconSet = new PromptIconSet()),
            ("using a joypad", () => s.User.Feed(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = true })),
            ("using the keyboard again", () => s.User.Feed(Rig.KeyEvent(Key.Q, true))),
            ("an edit to an active context", () => s.Game.Add(s.Jump, InputSource.ForKey(Key.H))),
            ("RefreshBindings", () => s.User.RefreshBindings()),
            // Live edits (docs/ownership.md): seen without RefreshBindings.
            ("a source's key moved in place", () => s.KeyJump.Source.Key = Key.G),
            ("a binding's source replaced", () => s.KeyJump.Source = InputSource.ForKey(Key.T)),
        };
        foreach (var (what, change) in cases)
        {
            var (first, second) = s.Count(change);
            Assert.True(first == 1, $"{what}: raised {first} times in its tick, expected once");
            Assert.True(second == 0, $"{what}: raised again in the tick after ({second})");
        }

        // Setting what is already set is no change.
        foreach (var (what, change) in new (string, Action)[]
        {
            ("the same style override", () => s.User.Prompts.JoypadStyleOverride = null),
            ("the same icon set", () => s.User.Prompts.IconSet = s.User.Prompts.IconSet),
            ("the same layout", () => s.User.Layouts.UseBase()),
        })
            Assert.True(s.Count(change).First == 0, $"{what}: raised");
    }

    [Fact]
    public void AContextPushedFromAnActionCallback_IsSignaledInThatTick_WithTheNewText()
    {
        using var s = new Setup();
        var openMenu = Make.Action("prompt_change_open_menu");
        s.Game.Add(openMenu, InputSource.ForKey(Key.M));
        s.Host.Tick(Rig.Dt);   // the edit's own change
        s.Raised = 0;
        string seen = null;
        s.User.Prompts.Changed += () => seen = s.User.Prompts.Text(s.Jump);
        s.User.ActionTriggered += action => { if (action == openMenu) s.User.PushContext(s.Menu, priority: 100); };

        s.User.Feed(Rig.KeyEvent(Key.M, true));
        s.Host.Tick(Rig.Dt);   // the callback pushes mid-tick; the plan is rebuilt in the same tick

        Assert.Equal(1, s.Raised);
        Assert.Equal("Enter / Space", seen);
        s.Host.Tick(Rig.Dt);
        Assert.Equal(1, s.Raised);
    }

    [Fact]
    public void AHandler_ClosingTheUser_FinishesWhenTheTickEnds()
    {
        using var s = new Setup();
        bool openInHandler = false;
        s.User.Prompts.Changed += () => { s.User.Close(); openInHandler = s.User.State.Runtime != null; };
        s.User.PushContext(s.Menu);
        s.Host.Tick(Rig.Dt);
        Assert.True(openInHandler, "the runtime is kept until its tick returns to the host");
        Assert.False(s.User.IsOpen);
        Assert.Null(s.User.State.Runtime);
        s.Host.Tick(Rig.Dt);   // and the host goes on
    }

    [Fact]
    public void AHandler_TickingTheHost_IsIgnored()
    {
        using var s = new Setup();
        var runtime = s.User.State.Runtime;
        ulong ticks = runtime.TickCount;
        int ignored = runtime.ReentrantTicksIgnored;
        s.User.Prompts.Changed += () => s.Host.Tick(Rig.Dt);
        s.User.PushContext(s.Menu);
        s.Host.Tick(Rig.Dt);
        Assert.Equal(ticks + 1, runtime.TickCount);
        Assert.Equal(ignored + 1, runtime.ReentrantTicksIgnored);
    }

    [Fact]
    public void AChordEdited_InPlace_IsSignaled_WithTheNewText()
    {
        using var s = new Setup();
        var sprint = Make.Action("prompt_change_sprint");
        var crouch = Make.Action("prompt_change_crouch");
        var dash = Make.Action("prompt_change_dash");
        var roll = Make.Action("prompt_change_roll");
        var held = ActionTriggeredCondition.Of(sprint);
        var chord = new ConditionTrigger { Condition = held };
        var inner = new ConditionTrigger { Condition = ActionTriggeredCondition.Of(sprint) };
        var group = TriggerGroup.Of(TriggerGroupMode.All, new PressedTrigger(), inner);
        s.User.PushContext(Make.Context("chords",
            Make.Bind(sprint, Key.Shift), Make.Bind(crouch, Key.C),
            Make.Bind(dash, Key.Space, chord), Make.Bind(roll, Key.R, group)));
        s.Host.Tick(Rig.Dt);
        Assert.Equal("Shift + Space", s.User.Prompts.Text(dash));
        Assert.Equal("Shift + R", s.User.Prompts.Text(roll));

        var cases = new (string What, Action Change, EnhancedInputAction Action, string Text)[]
        {
            ("the chord turned off", () => chord.Enabled = false, dash, "Space"),
            ("and on again", () => chord.Enabled = true, dash, "Shift + Space"),
            ("its required action", () => held.Action = crouch, dash, "C + Space"),
            ("its condition", () => chord.Condition = ActionHeldCondition.Of(sprint), dash, "Shift + Space"),
            ("its mode", () => chord.Mode = ConditionTriggerMode.Block, dash, "Space"),
            ("a group made a blocker", () => group.GroupRole = TriggerRole.Blocker, roll, "R"),
            ("an explicit group again", () => group.GroupRole = TriggerRole.Explicit, roll, "Shift + R"),
            ("the group turned off", () => group.Enabled = false, roll, "R"),
            ("the group turned on", () => group.Enabled = true, roll, "Shift + R"),
            ("a chord inside the group turned off", () => inner.Enabled = false, roll, "R"),
            ("the group's trigger list replaced", () => group.Triggers = new Godot.Collections.Array<InputTrigger> { new ConditionTrigger { Condition = ActionTriggeredCondition.Of(crouch) } }, roll, "C + R"),
        };
        foreach (var (what, change, action, text) in cases)
        {
            var (first, second) = s.Count(change);
            Assert.True(first == 1 && second == 0, $"{what}: raised {first} then {second} times");
            Assert.True(text == s.User.Prompts.Text(action), $"{what}: reads {s.User.Prompts.Text(action)}");
        }
        Assert.True(s.Count(() => chord.Enabled = chord.Enabled).First == 0, "setting the same value is no change");
    }

    [Fact]
    public void AContextPushedByAHold_CompletingInTheFrameStep_IsSignaledInThatTick()
    {
        using var s = new Setup();
        var openMenu = Make.Action("prompt_change_hold_menu");
        s.Game.Add(openMenu, InputSource.ForKey(Key.M)).Triggers.Add(new HoldTrigger { HoldSeconds = 0.1f });
        s.Host.Tick(Rig.Dt);
        s.Raised = 0;
        bool pushed = false;
        string seen = null;
        s.User.Prompts.Changed += () => seen = s.User.Prompts.Text(s.Jump);
        s.User.ActionTriggered += action =>
        {
            if (action != openMenu || pushed) return;
            pushed = true;
            s.User.PushContext(s.Menu, priority: 100);
        };

        s.User.Feed(Rig.KeyEvent(Key.M, true));
        s.Host.Tick(Rig.Dt);   // the press: the hold starts
        s.Raised = 0;
        int ticks = 0;
        while (!pushed && ticks++ < 30) s.Host.Tick(Rig.Dt);   // no event: the hold completes in a frame step
        Assert.True(pushed, "the hold completed");
        Assert.Equal(1, s.Raised);
        Assert.Equal("Enter / Space", seen);
    }

    [Fact]
    public void AChangeMadeByAHandler_IsSignaledInTheNextTick_NotAgainInThisOne()
    {
        using var s = new Setup();
        ulong version = s.User.Prompts.Version;
        var versions = new List<ulong>();
        int calls = 0;
        s.User.Prompts.Changed += () =>
        {
            versions.Add(s.User.Prompts.Version);
            if (calls++ == 0) s.User.Prompts.IconSet = new PromptIconSet();   // a change of its own
        };
        s.User.PushContext(s.Menu);
        s.Host.Tick(Rig.Dt);
        Assert.Equal(1, s.Raised);
        s.Host.Tick(Rig.Dt);
        Assert.Equal(2, s.Raised);
        s.Host.Tick(Rig.Dt);
        Assert.Equal(2, s.Raised);
        Assert.Equal(new[] { version + 1, version + 2 }, versions);
    }

    [Fact]
    public void Refresh_RaisesItOnce_WithoutRebuildingBindings()
    {
        using var s = new Setup();
        int compiles = s.User.State.Runtime.PlanCompileCount;
        var (first, second) = s.Count(() => s.User.Prompts.Refresh());
        Assert.Equal((1, 0), (first, second));
        Assert.Equal(compiles, s.User.State.Runtime.PlanCompileCount);
        var prompts = s.User.Prompts;
        s.User.Close();
        Assert.Throws<ObjectDisposedException>(() => prompts.Refresh());
    }

    [Fact]
    public void Version_CountsWithoutAnyHandler_AndOutlivesTheWrapper()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("prompt_change_version_jump");
            var user = host.CreateUser(InputRoute.Manual());   // its prompts object is never asked for until below
            user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            host.Tick(Rig.Dt);
            user.PushContext(Make.Context("menu", Make.Bind(jump, Key.Enter)));
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            Assert.Equal(2u, user.Prompts.Version);   // the first plan, then the push

            var old = user.Prompts;
            int oldCalls = 0, newCalls = 0;
            old.Changed += () => oldCalls++;
            old.Dispose();
            var fresh = user.Prompts;
            Assert.NotSame(old, fresh);
            Assert.Equal(2u, fresh.Version);
            fresh.Changed += () => newCalls++;
            fresh.Refresh();
            host.Tick(Rig.Dt);
            Assert.Equal((0, 1), (oldCalls, newCalls));   // the disposed object's handlers went with it
            Assert.Equal(3u, fresh.Version);
        }
        finally
        {
            host.Free();
        }
    }

    [Fact]
    public void AJoypadConnecting_OrTheRoutesPads_RaiseIt()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        try
        {
            var jump = Make.Action("prompt_change_pad_jump");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A))));
            int raised = 0;
            user.Prompts.Changed += () => raised++;
            host.Tick(Rig.Dt);

            raised = 0;
            host.NotifyJoypadConnection(7, true, "guid-7", "serial-7", "PS5 Controller");
            host.Tick(Rig.Dt);
            Assert.Equal(1, raised);

            raised = 0;
            user.SetRoute(InputRoute.ForDevices(host.GetJoypadDevice(7)));
            host.Tick(Rig.Dt);
            Assert.Equal(1, raised);
            Assert.Equal(JoypadStyle.PlayStation, user.Prompts.JoypadStyle);
            Assert.Equal("Cross", user.Prompts.Text(jump, InputDeviceKind.Joypad));

            raised = 0;
            host.NotifyJoypadConnection(7, false);
            host.Tick(Rig.Dt);
            Assert.Equal(1, raised);
        }
        finally
        {
            host.Free();
        }
    }

    [Fact]
    public void AFailingHandler_IsReported_AndTheTickCompletes()
    {
        using var s = new Setup();
        ulong version = s.User.Prompts.Version;
        s.User.Prompts.Changed += () => throw new InvalidOperationException("a failing prompt handler");
        s.User.PushContext(s.Menu);
        s.User.Feed(Rig.KeyEvent(Key.Enter, true));
        s.Host.Tick(Rig.Dt);
        Assert.True(s.User.IsTriggered(s.Jump), "the tick evaluated its input");
        Assert.Equal(version + 1, s.User.Prompts.Version);
        s.User.Prompts.JoypadStyleOverride = JoypadStyle.Xbox;
        s.Host.Tick(Rig.Dt);
        Assert.Equal(version + 2, s.User.Prompts.Version);   // and it keeps being raised
    }

    [Fact]
    public void AClosedUser_RaisesNothing_AndReadsVersionZero()
    {
        using var s = new Setup();
        var prompts = s.User.Prompts;
        s.User.PushContext(s.Menu);
        s.User.Close();
        s.Host.Tick(Rig.Dt);
        Assert.Equal(0, s.Raised);
        Assert.Equal(0u, prompts.Version);
    }

    private const string ScriptSource = """
        extends RefCounted
        var seen := []
        func watch(user) -> void:
            user.prompts.Changed.connect(func(): seen.append(user.prompts.text("prompt_change_jump")))
        func version(user) -> int:
            return user.prompts.get_version()
        """;

    [Fact]
    public void GDScript_ConnectsToChanged_AndReadsTheVersion()
    {
        using var s = new Setup();
        var script = new GDScript { SourceCode = ScriptSource };
        Assert.Equal(Error.Ok, script.Reload());
        var runner = new RefCounted();
        runner.SetScript(script);
        runner.Call("watch", s.User);
        long before = runner.Call("version", s.User).AsInt64();

        s.User.PushContext(s.Menu, priority: 100);
        s.Host.Tick(Rig.Dt);
        s.Host.Tick(Rig.Dt);

        var seen = runner.Get("seen").AsGodotArray();
        Assert.Single(seen);
        Assert.Equal("Enter / Space", seen[0].AsString());
        Assert.Equal(before + 1, runner.Call("version", s.User).AsInt64());
        Assert.Equal((long)s.User.Prompts.Version, runner.Call("version", s.User).AsInt64());
        s.User.Close();   // lets the script's lambda go before the runner does
    }
}
