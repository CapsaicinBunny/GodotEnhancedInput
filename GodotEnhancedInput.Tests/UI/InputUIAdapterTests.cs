using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.UI;

/// <summary>
/// #45: the user-aware UI adapter. One user's actions move focus within one root, press the focused control, cancel and
/// scroll; a held UI context keeps gameplay quiet and ignores what was held when it opened; two users' menus in one
/// viewport keep focuses, submits and cancels of their own; Godot's GUI takes the keys it accepts (GUI intake through
/// Godot's own dispatch).
/// </summary>
[Collection("Godot")]
public sealed class InputUIAdapterTests(EngineFixture fixture)
{
    private sealed class Menu : IDisposable
    {
        public readonly Control Root = new() { Size = new Vector2(200, 300) };
        public readonly Button[] Buttons;
        public readonly InputUIAdapter Adapter;
        public readonly EnhancedInputAction Navigate, Submit, Cancel;

        public Menu(InputUser user, string prefix, Key up, Key down, Key submit, Key cancel, bool grab = true)
        {
            Navigate = Make.Action($"{prefix}_navigate", ActionValueKind.Axis2D);
            Submit = Make.Action($"{prefix}_submit");
            Cancel = Make.Action($"{prefix}_cancel");
            user.PushContext(Make.Context($"{prefix}_ui",
                Make.Bind(Navigate, InputSource.ForKeyAxis2D(up, down, Key.None, Key.None), new PressedTrigger()),
                Make.Bind(Submit, submit, new PressedTrigger()),
                Make.Bind(Cancel, cancel, new PressedTrigger())));
            Buttons = new[] { new Button { Text = "Play" }, new Button { Text = "Sound", ToggleMode = true }, new Button { Text = "Quit" } };
            foreach (var b in Buttons) Root.AddChild(b);
            Adapter = new InputUIAdapter { Navigate = Navigate, Submit = Submit, Cancel = Cancel, GrabGuiFocus = grab, User = user };
            Root.AddChild(Adapter);
            ((SceneTree)Engine.GetMainLoop()).Root.AddChild(Root);
            for (int i = 0; i < Buttons.Length; i++)
            {
                if (i > 0) Buttons[i].FocusNeighborTop = Buttons[i].GetPathTo(Buttons[i - 1]);
                if (i < Buttons.Length - 1) Buttons[i].FocusNeighborBottom = Buttons[i].GetPathTo(Buttons[i + 1]);
            }
        }

        public void Dispose()
        {
            if (!GodotObject.IsInstanceValid(Root)) return;
            Root.GetParent()?.RemoveChild(Root);
            Root.Free();
        }
    }

    private static void Press(UserRig rig, Key key)
    {
        rig.User.Feed(Rig.KeyEvent(key, true));
        rig.Tick();
        rig.User.Feed(Rig.KeyEvent(key, false));
        rig.Tick();
    }

    [Fact]
    public void NavigateMovesFocusWithinTheRoot_SubmitPresses_CancelRaises()
    {
        using var rig = new UserRig();
        using var menu = new Menu(rig.User, "ui_a", Key.W, Key.S, Key.E, Key.Q);
        rig.Tick();
        menu.Adapter.IsListening.Should().BeTrue();
        var focus = new List<Control>();
        menu.Adapter.FocusChanged += c => focus.Add(c);
        int played = 0, submitted = 0, canceled = 0;
        menu.Buttons[0].Pressed += () => played++;
        menu.Adapter.Submitted += _ => submitted++;
        menu.Adapter.Canceled += () => canceled++;

        Press(rig, Key.S);
        menu.Adapter.Focused.Should().BeSameAs(menu.Buttons[0], "nothing was focused: the first control");
        Press(rig, Key.E);
        played.Should().Be(1);
        Press(rig, Key.S);
        menu.Adapter.Focused.Should().BeSameAs(menu.Buttons[1]);
        Press(rig, Key.E);
        menu.Buttons[1].ButtonPressed.Should().BeTrue("a toggle button toggles");
        Press(rig, Key.S);
        Press(rig, Key.S);   // the last one: focus stays
        menu.Adapter.Focused.Should().BeSameAs(menu.Buttons[2]);
        Press(rig, Key.W);
        menu.Adapter.Focused.Should().BeSameAs(menu.Buttons[1]);
        Press(rig, Key.Q);
        canceled.Should().Be(1);
        submitted.Should().Be(2);
        focus.Should().Equal(menu.Buttons[0], menu.Buttons[1], menu.Buttons[2], menu.Buttons[1]);
        menu.Root.GetViewport().GuiGetFocusOwner().Should().BeSameAs(menu.Buttons[1], "it holds Godot's GUI focus too");

        menu.Buttons[2].Disabled = true;
        menu.Adapter.FocusControl(menu.Buttons[2]).Should().BeTrue();
        int quits = 0;
        menu.Buttons[2].Pressed += () => quits++;
        Press(rig, Key.E);
        quits.Should().Be(0, "a disabled button is not pressed");
        var stray = new Button();
        menu.Adapter.FocusControl(stray).Should().BeFalse("not one of the root's");
        stray.Free();
    }

    [Fact]
    public void TwoUsersInOneViewport_KeepFocusesOfTheirOwn()
    {
        using var rig = new UserRig();
        var second = rig.Host.CreateUser(InputRoute.Manual());
        using var left = new Menu(rig.User, "ui_left", Key.W, Key.S, Key.E, Key.Q, grab: false);
        using var right = new Menu(second, "ui_right", Key.I, Key.K, Key.O, Key.U, grab: false);
        var highlight = new Panel { Visible = false };
        left.Root.AddChild(highlight);
        left.Adapter.Highlight = highlight;
        rig.Tick();

        var godotFocus = left.Root.GetViewport().GuiGetFocusOwner();
        Press(rig, Key.S);
        Press(rig, Key.S);
        second.Feed(Rig.KeyEvent(Key.K, true));
        rig.Tick();
        left.Adapter.Focused.Should().BeSameAs(left.Buttons[1]);
        right.Adapter.Focused.Should().BeSameAs(right.Buttons[0], "the other user's presses never move this focus");
        left.Root.GetViewport().GuiGetFocusOwner().Should().BeSameAs(godotFocus, "Godot's GUI focus is left alone");
        highlight.Visible.Should().BeTrue();
        highlight.GlobalPosition.Should().Be(left.Buttons[1].GlobalPosition);

        // Submit and cancel are each user's own too, also in the same tick.
        int leftPlays = 0, rightPlays = 0, leftSubmits = 0, rightSubmits = 0, leftCancels = 0, rightCancels = 0;
        left.Buttons[0].Pressed += () => leftPlays++;
        right.Buttons[0].Pressed += () => rightPlays++;
        left.Adapter.Submitted += _ => leftSubmits++;
        right.Adapter.Submitted += _ => rightSubmits++;
        left.Adapter.Canceled += () => leftCancels++;
        right.Adapter.Canceled += () => rightCancels++;
        second.Feed(Rig.KeyEvent(Key.K, false));
        second.Feed(Rig.KeyEvent(Key.O, true));
        rig.Tick();
        rightPlays.Should().Be(1, "the right user's submit presses the right menu's focused button");
        leftSubmits.Should().Be(0);
        left.Buttons[1].ButtonPressed.Should().BeFalse("the left menu's focused toggle was not pressed");
        second.Feed(Rig.KeyEvent(Key.O, false));
        second.Feed(Rig.KeyEvent(Key.U, true));
        rig.User.Feed(Rig.KeyEvent(Key.E, true));
        rig.Tick();
        $"{leftPlays} {rightPlays} {leftSubmits} {rightSubmits} {leftCancels} {rightCancels} {left.Buttons[1].ButtonPressed}"
            .Should().Be("0 1 1 1 0 1 True", "one tick: the left user submitted (toggling its Sound), the right one canceled");
    }

    [Fact]
    public void Scroll_MovesTheNearestScrollContainer()
    {
        using var rig = new UserRig();
        var scroll = Make.Action("ui_scroll", ActionValueKind.Axis2D);
        rig.Add(Make.Context("ui_scrolling", Make.Bind(scroll, InputSource.ForKeyAxis2D(Key.I, Key.K, Key.J, Key.L))));
        var root = new Control { Size = new Vector2(100, 100) };
        var container = new ScrollContainer { Size = new Vector2(100, 100) };
        container.AddChild(new Control { CustomMinimumSize = new Vector2(100, 2000) });
        root.AddChild(container);
        var adapter = new InputUIAdapter { Scroll = scroll, ScrollSpeed = 600f, User = rig.User };
        root.AddChild(adapter);
        var tree = (SceneTree)Engine.GetMainLoop();
        tree.Root.AddChild(root);
        try
        {
            var bar = container.GetVScrollBar();
            bar.MaxValue = 2000;
            bar.Page = 100;
            rig.Tick();
            rig.User.Feed(Rig.KeyEvent(Key.K, true));
            rig.Tick();
            for (int i = 0; i < 6; i++) adapter._Process(1.0 / 60.0);
            container.ScrollVertical.Should().Be(60, "600 px/s for six 1/60 s frames");
            rig.Tick(5);   // more ticks, no frame: no scrolling (it follows frames, not ticks or events)
            container.ScrollVertical.Should().Be(60);

            adapter.ScrollSpeed = 30f;   // half a pixel a frame: the fractions add up
            for (int i = 0; i < 4; i++) adapter._Process(1.0 / 60.0);
            container.ScrollVertical.Should().Be(62);
        }
        finally
        {
            tree.Root.RemoveChild(root);
            root.Free();
        }
    }

    [Fact]
    public void ChangingTheActionsOrTheRoot_WhileListening_TakesEffectAtOnce()
    {
        using var rig = new UserRig();
        using var menu = new Menu(rig.User, "ui_change", Key.W, Key.S, Key.E, Key.Q);
        var other = Make.Action("ui_change_other_navigate", ActionValueKind.Axis2D);
        rig.User.PushContext(Make.Context("ui_change_other", Make.Bind(other, InputSource.ForKeyAxis2D(Key.I, Key.K, Key.None, Key.None), new PressedTrigger())));
        rig.Tick();

        menu.Adapter.Navigate = other;
        Press(rig, Key.S);
        menu.Adapter.Focused.Should().BeNull("the old action no longer navigates");
        Press(rig, Key.K);
        menu.Adapter.Focused.Should().BeSameAs(menu.Buttons[0]);

        // Another root: focus moves within it.
        var second = new VBoxContainer();
        var inside = new Button { Text = "Other" };
        second.AddChild(inside);
        menu.Root.AddChild(second);
        menu.Adapter.FocusRootPath = menu.Adapter.GetPathTo(second);
        menu.Adapter.FocusRoot.Should().BeSameAs(second);
        menu.Adapter.Focused.Should().BeNull("the old focus is not one of the new root's");
        Press(rig, Key.K);
        menu.Adapter.Focused.Should().BeSameAs(inside);
    }

    [Fact]
    public void ContextPriority_ChangesTheHeldContext()
    {
        using var rig = new UserRig();
        var jump = Make.Action("ui_prio_jump");
        rig.Add(Make.Context("ui_prio_gameplay", Make.Bind(jump, Key.Up)));
        var navigate = Make.Action("ui_prio_navigate", ActionValueKind.Axis2D);
        var root = new VBoxContainer();
        root.AddChild(new Button { Text = "Resume" });
        var adapter = new InputUIAdapter { Navigate = navigate, Context = InputUIAdapter.CreateContext(navigate, null, null), User = rig.User };
        root.AddChild(adapter);
        var tree = (SceneTree)Engine.GetMainLoop();
        tree.Root.AddChild(root);
        try
        {
            rig.Tick();
            rig.User.Feed(Rig.KeyEvent(Key.Down, true));   // held through the change
            rig.Tick();
            adapter.ContextPriority = 50;
            rig.User.GetContextPriority(adapter.Context).Should().Be(50);
            rig.Tick();
            rig.User.IsInputDown(navigate).Should().BeTrue("a key held through a priority change still counts");
            rig.User.Feed(Rig.KeyEvent(Key.Down, false));
            rig.Tick();

            adapter.ContextPriority = -10;   // below gameplay: it blocks nothing any more
            rig.User.Feed(Rig.KeyEvent(Key.Up, true));
            rig.Tick();
            rig.User.IsTriggered(jump).Should().BeTrue();
        }
        finally
        {
            tree.Root.RemoveChild(root);
            root.Free();
        }
    }

    [Fact]
    public void AHiddenControl_IsNotPressed_AndFocusComesBack_AndNavigationSkipsDisabledButtons()
    {
        using var rig = new UserRig();
        using var menu = new Menu(rig.User, "ui_hidden", Key.W, Key.S, Key.E, Key.Q);
        rig.Tick();
        int pressed = 0;
        menu.Buttons[1].Pressed += () => pressed++;
        menu.Adapter.FocusControl(menu.Buttons[1]).Should().BeTrue();
        menu.Buttons[1].Visible = false;
        menu.Adapter.Focused.Should().BeNull();
        Press(rig, Key.E);
        pressed.Should().Be(0, "hidden since it was focused");
        menu.Adapter.Focused.Should().BeSameAs(menu.Buttons[0], "focus came back to the menu");
        menu.Adapter.FocusControl(menu.Buttons[1]).Should().BeFalse("a hidden control cannot be focused");

        menu.Buttons[1].Visible = true;
        menu.Buttons[1].Disabled = true;
        Press(rig, Key.S);
        menu.Adapter.Focused.Should().BeSameAs(menu.Buttons[2], "the disabled button is skipped");
        Press(rig, Key.W);
        menu.Adapter.Focused.Should().BeSameAs(menu.Buttons[0]);
    }

    [Fact]
    public void Submit_PressesButtonsAsAClickDoes_GroupsIncluded()
    {
        using var rig = new UserRig();
        using var menu = new Menu(rig.User, "ui_group", Key.W, Key.S, Key.E, Key.Q);
        var group = new ButtonGroup();
        var easy = new CountingCheckBox { ButtonGroup = group, ButtonPressed = true };
        var hard = new CountingCheckBox { ButtonGroup = group };
        menu.Root.AddChild(easy);
        menu.Root.AddChild(hard);
        rig.Tick();
        var log = new List<string>();
        foreach (var (box, name) in new[] { (easy, "easy"), (hard, "hard") })
        {
            box.Toggled += on => log.Add($"{name} toggled {on}");
            box.Pressed += () => log.Add($"{name} pressed");
        }
        group.Pressed += b => log.Add($"group {(b == easy ? "easy" : "hard")}");

        menu.Adapter.FocusControl(easy);
        Press(rig, Key.E);
        easy.ButtonPressed.Should().BeTrue("a group without unpressing keeps its pressed button");
        log.Should().Equal("group easy", "easy toggled True", "easy pressed");
        easy.PressedCalls.Should().Be(1, "the button's own _pressed runs once");

        log.Clear();
        menu.Adapter.FocusControl(hard);
        Press(rig, Key.E);
        hard.ButtonPressed.Should().BeTrue();
        easy.ButtonPressed.Should().BeFalse("the group unpressed it");
        log.Should().Equal("easy toggled False", "group hard", "hard toggled True", "hard pressed");   // a click's order
        hard.PressedCalls.Should().Be(1);
    }

    public partial class CountingCheckBox : CheckBox
    {
        public int PressedCalls;
        public override void _Pressed() => PressedCalls++;
    }

    // A button whose own _pressed frees the menu it is in (and so itself) at once. Not from a handler of one of its signals:
    // Godot does not allow an object freed while it emits a signal ("freed or unreferenced while a signal is being
    // emitted"), which is what a game must queue_free for (the test after this one).
    public partial class ClosingButton : Button
    {
        public System.Action Close;
        public override void _Pressed() => Close();
    }

    [Fact]
    public void AHandlerFreeingTheMenu_DuringSubmit_IsSafe()
    {
        using var rig = new UserRig();
        var menu = new Menu(rig.User, "ui_free", Key.W, Key.S, Key.E, Key.Q);
        var close = new ClosingButton { Text = "Close", Close = menu.Dispose };
        menu.Root.AddChild(close);
        rig.Tick();
        menu.Adapter.FocusControl(close);
        int submitted = 0, pressed = 0;
        menu.Adapter.Submitted += _ => submitted++;
        close.Pressed += () => pressed++;
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try { Press(rig, Key.E); }
        finally { OS.RemoveLogger(log); }
        GodotObject.IsInstanceValid(menu.Root).Should().BeFalse("the button freed the menu");
        pressed.Should().Be(0, "a freed button raises no pressed");
        submitted.Should().Be(0, "nothing more once the button is gone");
        log.Entries.Where(e => e.OnMainThread).Should().BeEmpty();
    }

    [Fact]
    public void AHandlerClosingTheMenu_FromThePressedSignal_QueuesItsFree()
    {
        using var rig = new UserRig();
        var menu = new Menu(rig.User, "ui_queue", Key.W, Key.S, Key.E, Key.Q);
        rig.Tick();
        menu.Adapter.FocusControl(menu.Buttons[0]);
        int submitted = 0;
        menu.Adapter.Submitted += _ => submitted++;
        menu.Buttons[0].Pressed += () => menu.Root.QueueFree();   // as Godot asks of a handler of the emitting object
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            Press(rig, Key.E);
            submitted.Should().Be(1, "the menu is still there until the end of the frame");
            fixture.Frame(Rig.Dt);   // the frame ends: queued frees run
            GodotObject.IsInstanceValid(menu.Root).Should().BeFalse();
            Press(rig, Key.E);
            submitted.Should().Be(1, "a freed menu submits nothing");
        }
        finally { OS.RemoveLogger(log); menu.Dispose(); }
        log.Entries.Where(e => e.OnMainThread).Should().BeEmpty();
    }

    [Fact]
    public void TheHighlight_FollowsAMovingControl_AndFocusIsKeptWhileTheMenuIsClosed()
    {
        using var rig = new UserRig();
        using var menu = new Menu(rig.User, "ui_keep", Key.W, Key.S, Key.E, Key.Q);
        var highlight = new Panel();
        menu.Root.AddChild(highlight);
        menu.Adapter.Highlight = highlight;
        rig.Tick();
        menu.Adapter.FocusControl(menu.Buttons[2]);
        menu.Buttons[2].Position += new Vector2(0, 40);   // the layout moved it (or a container scrolled)
        menu.Adapter._Process(1.0 / 60.0);
        highlight.GlobalPosition.Should().Be(menu.Buttons[2].GlobalPosition);

        menu.Buttons[2].Visible = false;   // the focused control is hidden: no focus to show
        menu.Adapter._Process(1.0 / 60.0);
        highlight.Visible.Should().BeFalse();
        menu.Buttons[2].Visible = true;
        menu.Adapter._Process(1.0 / 60.0);
        highlight.Visible.Should().BeTrue();

        menu.Root.Visible = false;
        highlight.Visible.Should().BeFalse();
        menu.Root.Visible = true;
        menu.Adapter.Focused.Should().BeSameAs(menu.Buttons[2], "remembered while closed");
        menu.Root.GetViewport().GuiGetFocusOwner().Should().BeSameAs(menu.Buttons[2]);
        highlight.Visible.Should().BeTrue();

        // The focused control itself hidden while the menu opens and closes: one wait for it, not one per opening.
        menu.Buttons[2].Visible = false;
        for (int i = 0; i < 5; i++)
        {
            menu.Root.Visible = false;
            menu.Root.Visible = true;
        }
        menu.Buttons[2].GetSignalConnectionList(CanvasItem.SignalName.VisibilityChanged).Count.Should().BeLessThanOrEqualTo(1);
        menu.Buttons[2].Visible = true;
        menu.Adapter.Focused.Should().BeSameAs(menu.Buttons[2]);

        menu.Adapter.RememberFocus = false;
        menu.Root.Visible = false;
        menu.Root.Visible = true;
        menu.Adapter.Focused.Should().BeNull("forgotten when closed");
    }

    [Fact]
    public void A3DNavigateAction_IsAccepted_AndMovesFocusByItsFirstTwoAxes()
    {
        using var rig = new UserRig();
        using var menu = new Menu(rig.User, "ui_3d", Key.W, Key.S, Key.E, Key.Q);
        var navigate3D = Make.Action("ui_3d_navigate3d", ActionValueKind.Axis3D);
        rig.User.PushContext(Make.Context("ui_3d_nav3d",
            Make.Bind(navigate3D, InputSource.ForKeyAxis2D(Key.I, Key.K, Key.None, Key.None), new PressedTrigger())));
        menu.Adapter.Navigate = navigate3D;   // Axis3D is one of the kinds Navigate accepts
        Press(rig, Key.K);
        menu.Adapter.Focused.Should().BeSameAs(menu.Buttons[0]);
        Press(rig, Key.K);
        menu.Adapter.Focused.Should().BeSameAs(menu.Buttons[1]);
    }

    [Fact]
    public void A3DScrollAction_IsAccepted_AndScrollsByItsFirstTwoAxes()
    {
        using var rig = new UserRig();
        var scroll = Make.Action("ui_scroll3d", ActionValueKind.Axis3D);
        rig.Add(Make.Context("ui_scrolling3d", Make.Bind(scroll, InputSource.ForKeyAxis2D(Key.I, Key.K, Key.J, Key.L))));
        var root = new Control { Size = new Vector2(100, 100) };
        var container = new ScrollContainer { Size = new Vector2(100, 100) };
        container.AddChild(new Control { CustomMinimumSize = new Vector2(100, 2000) });
        root.AddChild(container);
        var adapter = new InputUIAdapter { Scroll = scroll, ScrollSpeed = 600f, User = rig.User };
        root.AddChild(adapter);
        var tree = (SceneTree)Engine.GetMainLoop();
        tree.Root.AddChild(root);
        try
        {
            var bar = container.GetVScrollBar();
            bar.MaxValue = 2000;
            bar.Page = 100;
            rig.Tick();
            rig.User.Feed(Rig.KeyEvent(Key.K, true));
            rig.Tick();
            for (int i = 0; i < 6; i++) adapter._Process(1.0 / 60.0);
            container.ScrollVertical.Should().Be(60, "an Axis3D scroll action scrolls by its X and Y");
        }
        finally
        {
            tree.Root.RemoveChild(root);
            root.Free();
        }
    }

    [Fact]
    public void ANavigateActionWithoutAVector_IsRefused()
    {
        using var rig = new UserRig();
        using var menu = new Menu(rig.User, "ui_kind", Key.W, Key.S, Key.E, Key.Q);
        var digital = Make.Action("ui_kind_digital");
        rig.User.PushContext(Make.Context("ui_kind_digital", Make.Bind(digital, Key.D)));
        menu.Adapter.Navigate = digital;   // reports an error
        Press(rig, Key.D);
        menu.Adapter.Focused.Should().BeNull();
    }

    [Theory]
    [InlineData(GuiPolicy.RespectGui, 1)]
    [InlineData(GuiPolicy.ReadEverything, 2)]
    public void ThroughGodotsOwnGuiDispatch_RespectGuiMovesFocusOnce(GuiPolicy policy, int steps)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual, GuiPolicy = policy };
        tree.Root.AddChild(host);
        var user = host.CreateUser(InputRoute.ForWindow(tree.Root));
        var menu = new Menu(user, $"ui_dispatch_{policy}", Key.Up, Key.Down, Key.Enter, Key.Escape);
        try
        {
            host.Tick(Rig.Dt);
            menu.Adapter.FocusControl(menu.Buttons[0]);
            menu.Root.GetViewport().GuiGetFocusOwner().Should().BeSameAs(menu.Buttons[0]);
            tree.Root.PushInput(new InputEventKey { Keycode = Key.Down, PhysicalKeycode = Key.Down, Pressed = true });   // Godot's ui_down, and the adapter's Navigate
            host.Tick(Rig.Dt);
            tree.Root.PushInput(new InputEventKey { Keycode = Key.Down, PhysicalKeycode = Key.Down, Pressed = false });
            host.Tick(Rig.Dt);
            menu.Adapter.Focused.Should().BeSameAs(menu.Buttons[steps],
                policy == GuiPolicy.RespectGui ? "Godot moved it and handled the press" : "both moved it: bind the UI context to other inputs");
        }
        finally
        {
            menu.Dispose();
            tree.Root.RemoveChild(host);
            host.Free();
        }
    }

    // GUI intake through Godot's own dispatch (docs/godot-integration.md, GUI focus): under RespectGui a key a focused
    // LineEdit accepts is the text field's, not gameplay's; a key held in gameplay is still released while the field has
    // focus, so it never sticks. ReadEverything reads the typed key too.
    [Theory]
    [InlineData(GuiPolicy.RespectGui)]
    [InlineData(GuiPolicy.ReadEverything)]
    public void AFocusedLineEdit_TakesTheTypedKey_FromGameplayUnderRespectGui_AndAHeldKeyStillEnds(GuiPolicy policy)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        // The pushed keys are not down in Godot's Input: no stuck-key release.
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual, GuiPolicy = policy, ReleaseStuckInput = false };
        tree.Root.AddChild(host);
        var field = new LineEdit { Size = new Vector2(200, 30) };
        tree.Root.AddChild(field);
        try
        {
            var walk = Make.Action($"ui_intake_walk_{policy}");
            var jump = Make.Action($"ui_intake_jump_{policy}");
            var user = host.CreateUser(InputRoute.ForWindow(tree.Root));
            user.PushContext(Make.Context($"ui_intake_{policy}", Make.Bind(walk, Key.L), Make.Bind(jump, Key.K)));
            static InputEventKey KeyOf(Key key, bool down) => new() { Keycode = key, PhysicalKeycode = key, Unicode = down ? char.ToLowerInvariant((char)key) : 0, Pressed = down };

            tree.Root.PushInput(KeyOf(Key.L, true));   // nothing focused: gameplay's
            host.Tick(Rig.Dt);
            user.IsInputDown(walk).Should().BeTrue();

            field.GrabFocus();
            tree.Root.PushInput(KeyOf(Key.K, true));
            host.Tick(Rig.Dt);
            field.Text.Should().Be("k", "the focused field took the key");
            user.IsInputDown(jump).Should().Be(policy == GuiPolicy.ReadEverything, "RespectGui leaves an accepted press to the GUI");
            user.IsInputDown(walk).Should().BeTrue("still held");

            tree.Root.PushInput(KeyOf(Key.K, false));
            tree.Root.PushInput(KeyOf(Key.L, false));   // released while the field has focus
            host.Tick(Rig.Dt);
            user.IsInputDown(walk).Should().BeFalse("a release is read before the GUI");
            user.WasCompleted(walk).Should().BeTrue();
            user.IsInputDown(jump).Should().BeFalse();
        }
        finally
        {
            field.GetParent()?.RemoveChild(field);
            field.Free();
            tree.Root.RemoveChild(host);
            host.Free();
        }
    }

    // UI against gameplay: the adapter holds CreateContext's context while the menu is open, which ignores a key already
    // held when the menu opens (Submit shares Enter with gameplay's Fire) and blocks gameplay; closing the menu (or
    // deactivating the adapter) releases it and gameplay reads the key again.
    [Fact]
    public void AKeyHeldAsTheMenuOpens_NeitherSubmitsNorKeepsGameplayGoing_AndGameplayIsBackWhenItCloses()
    {
        using var rig = new UserRig();
        var fire = Make.Action("ui_vs_fire");
        rig.Add(Make.Context("ui_vs_gameplay", Make.Bind(fire, Key.Enter)));
        var navigate = Make.Action("ui_vs_navigate", ActionValueKind.Axis2D);
        var submit = Make.Action("ui_vs_submit");
        var cancel = Make.Action("ui_vs_cancel");
        var context = InputUIAdapter.CreateContext(navigate, submit, cancel);
        context.BlockLowerPriority.Should().BeTrue();
        context.Bindings.Where(b => b.Action == navigate).Should().OnlyContain(b => b.Triggers.OfType<PulseTrigger>().Single().MissedPulses == MissedPulses.Skip,
            "a menu moves one step after a long frame");
        var root = new VBoxContainer { Visible = false };
        var resume = new Button { Text = "Resume" };
        root.AddChild(resume);
        var adapter = new InputUIAdapter { Navigate = navigate, Submit = submit, Cancel = cancel, Context = context, User = rig.User };
        root.AddChild(adapter);
        var tree = (SceneTree)Engine.GetMainLoop();
        tree.Root.AddChild(root);
        int submitted = 0, resumed = 0;
        adapter.Submitted += _ => submitted++;
        resume.Pressed += () => resumed++;
        try
        {
            rig.User.Feed(Rig.KeyEvent(Key.Enter, true));
            rig.Tick();
            rig.User.IsTriggered(fire).Should().BeTrue();

            root.Visible = true;   // the menu opens over the held Enter
            adapter.FocusControl(resume).Should().BeTrue();
            rig.Tick(3);
            rig.User.IsTriggered(fire).Should().BeFalse("the menu's context blocks gameplay");
            rig.User.GetState(fire).Phase.Should().Be(TriggerPhase.Idle);
            rig.User.WasCanceled(fire).Should().BeFalse("ended on the first tick of the menu, not again");
            rig.User.IsInputDown(submit).Should().BeFalse("Enter was held before the menu opened");
            submitted.Should().Be(0);

            rig.User.Feed(Rig.KeyEvent(Key.Enter, false));
            rig.Tick();
            rig.User.Feed(Rig.KeyEvent(Key.Enter, true));
            rig.Tick();
            $"{submitted} {resumed} {rig.User.IsTriggered(fire)}".Should().Be("1 1 False", "a new press submits, and only the menu sees it");
            rig.User.Feed(Rig.KeyEvent(Key.Enter, false));
            rig.Tick();

            root.Visible = false;   // closed
            adapter.IsListening.Should().BeFalse();
            rig.User.Contexts.Should().NotContain(context, "hiding the menu releases its context");
            rig.User.Feed(Rig.KeyEvent(Key.Enter, true));
            rig.Tick();
            $"{submitted} {resumed} {rig.User.IsTriggered(fire)}".Should().Be("1 1 True", "gameplay is back and the menu is quiet");

            root.Visible = true;
            adapter.IsListening.Should().BeTrue();
            rig.User.Contexts.Should().Contain(context, "held again when it reopens");
            adapter.Active = false;
            rig.User.Contexts.Should().NotContain(context);
        }
        finally
        {
            tree.Root.RemoveChild(root);
            root.Free();
        }
    }

    // Focus moved by Godot (a click, Godot's own ui_* navigation) inside the root becomes the adapter's focus when it
    // holds Godot's GUI focus (GrabGuiFocus); a control outside the root, or any control when the adapter keeps a focus of
    // its own, leaves the adapter's focus alone.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GodotsGuiFocusMovingInsideTheRoot_MovesTheAdaptersFocus_OnlyWhenItGrabsGuiFocus(bool grab)
    {
        using var rig = new UserRig();
        using var menu = new Menu(rig.User, $"ui_follow_{grab}", Key.W, Key.S, Key.E, Key.Q, grab);
        var outside = new Button { Text = "Outside" };
        ((SceneTree)Engine.GetMainLoop()).Root.AddChild(outside);
        try
        {
            rig.Tick();
            menu.Adapter.FocusControl(menu.Buttons[0]).Should().BeTrue();
            var changes = new List<Control>();
            menu.Adapter.FocusChanged += c => changes.Add(c);
            menu.Buttons[2].GrabFocus();   // as a click on it does
            menu.Adapter.Focused.Should().BeSameAs(grab ? menu.Buttons[2] : menu.Buttons[0]);
            outside.GrabFocus();
            menu.Adapter.Focused.Should().BeSameAs(grab ? menu.Buttons[2] : menu.Buttons[0], "a control outside the root is not the menu's");
            changes.Should().Equal(grab ? new Control[] { menu.Buttons[2] } : Array.Empty<Control>());
            Press(rig, Key.W);
            menu.Adapter.Focused.Should().BeSameAs(grab ? menu.Buttons[1] : menu.Buttons[0], "navigation goes on from the adapter's own focus");
        }
        finally
        {
            outside.GetParent()?.RemoveChild(outside);
            outside.Free();
        }
    }

    [Fact]
    public void Scroll_IsGatedByItsTriggers()
    {
        using var rig = new UserRig();
        var scroll = Make.Action("ui_scroll_gated", ActionValueKind.Axis2D);
        rig.Add(Make.Context("ui_scroll_gated", Make.Bind(scroll, InputSource.ForKeyAxis2D(Key.I, Key.K, Key.J, Key.L), new HoldTrigger { HoldSeconds = 0.1f })));
        var root = new Control { Size = new Vector2(100, 100) };
        var container = new ScrollContainer { Size = new Vector2(100, 100) };
        container.AddChild(new Control { CustomMinimumSize = new Vector2(100, 2000) });
        root.AddChild(container);
        var adapter = new InputUIAdapter { Scroll = scroll, ScrollSpeed = 600f, User = rig.User };
        root.AddChild(adapter);
        var tree = (SceneTree)Engine.GetMainLoop();
        tree.Root.AddChild(root);
        try
        {
            var bar = container.GetVScrollBar();
            bar.MaxValue = 2000;
            bar.Page = 100;
            rig.Tick();
            rig.User.Feed(Rig.KeyEvent(Key.K, true));
            rig.Tick(3);
            adapter._Process(1.0 / 60.0);
            container.ScrollVertical.Should().Be(0, "held 0.05 s of a 0.1 s hold: not triggered yet");
            rig.Tick(6);
            adapter._Process(1.0 / 60.0);
            container.ScrollVertical.Should().Be(10, "the hold is met");
        }
        finally
        {
            tree.Root.RemoveChild(root);
            root.Free();
        }
    }

    [Fact]
    public void AClosedUser_StopsIt()
    {
        using var rig = new UserRig();
        using var menu = new Menu(rig.User, "ui_closed", Key.W, Key.S, Key.E, Key.Q);
        menu.Adapter.IsListening.Should().BeTrue();
        menu.Adapter.get_user().Should().BeSameAs(rig.User, "GDScript get_user() is User, set in code");
        menu.Adapter.get_target_user().Should().BeSameAs(rig.User, "get_target_user() is TargetUser");
        rig.User.Close();
        menu.Adapter.IsListening.Should().BeFalse();
        menu.Adapter.TargetUser.Should().BeNull();
    }

    [Fact]
    public void GDScript_ReadsAndMovesFocus()
    {
        using var rig = new UserRig();
        using var menu = new Menu(rig.User, "ui_gd", Key.W, Key.S, Key.E, Key.Q);
        var adapter = menu.Adapter;
        adapter.Call("is_listening").AsBool().Should().BeTrue();
        adapter.Call("get_user").AsGodotObject().Should().BeSameAs(rig.User);
        adapter.Call("get_focus_root").AsGodotObject().Should().BeSameAs(menu.Root);
        adapter.Call("move_focus", (long)Side.Bottom).AsBool().Should().BeTrue();
        adapter.Call("move_focus", (long)Side.Bottom).AsBool().Should().BeTrue();
        adapter.Call("get_focused").AsGodotObject().Should().BeSameAs(menu.Buttons[1]);
        adapter.Call("focus_control", menu.Buttons[2]).AsBool().Should().BeTrue();
        adapter.Focused.Should().BeSameAs(menu.Buttons[2]);
        var made = adapter.Call("create_context", menu.Navigate, menu.Submit, menu.Cancel, default(Variant)).AsGodotObject() as EnhancedInputMappingContext;
        made.BlockLowerPriority.Should().BeTrue();
        made.Bindings.Should().Contain(b => b.Action == menu.Navigate);
        adapter.Call("set_user", default(Variant));
        adapter.IsListening.Should().BeFalse();
    }

    // The owner's Step 4 decision 3 (G2): MoveFocus refuses a value that is not one of Godot's four sides before Godot's
    // focus search reads its neighbors by it (an engine index error), with an error and false as for focus that did not
    // move; move_focus does the same under its own name, and a number the enum cannot hold is refused before it is cut.
    [Fact]
    public void MoveFocus_MovesBySide_AndRefusesAValueThatIsNoSide_BeforeTheEngine()
    {
        using var rig = new UserRig();
        using var menu = new Menu(rig.User, "ui_side", Key.W, Key.S, Key.E, Key.Q, grab: false);
        var adapter = menu.Adapter;
        string[] errors;

        // nothing focused: an invalid side is refused too (it focuses nothing)
        errors = EngineErrors(() => adapter.MoveFocus((Side)9).Should().BeFalse());
        errors.Should().Equal("[GodotEnhancedInput] MoveFocus: no side 9.");
        adapter.Focused.Should().BeNull();

        adapter.MoveFocus(Side.Bottom).Should().BeTrue();   // the first focusable control
        adapter.Focused.Should().Be(menu.Buttons[0]);
        adapter.MoveFocus(Side.Bottom).Should().BeTrue();
        adapter.Focused.Should().Be(menu.Buttons[1]);
        adapter.MoveFocus(Side.Top).Should().BeTrue();
        adapter.Focused.Should().Be(menu.Buttons[0]);
        adapter.MoveFocus(Side.Top).Should().BeFalse("no neighbor above the first button");

        foreach (var invalid in new[] { (Side)4, (Side)9, (Side)(-1), (Side)int.MaxValue, (Side)int.MinValue })
        {
            errors = EngineErrors(() => adapter.MoveFocus(invalid).Should().BeFalse());
            errors.Should().Equal(new[] { $"[GodotEnhancedInput] MoveFocus: no side {(int)invalid}." },
                $"{(int)invalid} is refused, with its own error, before Godot reads a neighbor by it");
            adapter.Focused.Should().Be(menu.Buttons[0]);
        }

        // scripts: a side moves; a number that is no side is an error and false; one the enum cannot hold too
        errors = EngineErrors(() => adapter.Call("move_focus", (long)Side.Bottom).AsBool().Should().BeTrue());
        errors.Should().BeEmpty();
        adapter.Focused.Should().Be(menu.Buttons[1]);
        errors = EngineErrors(() => adapter.Call("move_focus", 9L).AsBool().Should().BeFalse());
        errors.Should().ContainSingle(e => e.Contains("move_focus: no side 9.", System.StringComparison.Ordinal));
        errors = EngineErrors(() => adapter.Call("move_focus", (1L << 32) + 3).AsBool().Should().BeFalse());
        errors.Should().ContainSingle(e => e.Contains("move_focus", System.StringComparison.Ordinal) && e.Contains("4294967299", System.StringComparison.Ordinal));
        adapter.Focused.Should().Be(menu.Buttons[1], "3 (bottom) once cut to 32 bits would have moved it");
    }

    private static string[] EngineErrors(System.Action call)
    {
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try { call(); }
        finally { OS.RemoveLogger(log); }
        return System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(log.Entries, e => e.OnMainThread), e => e.Message));
    }
}
