using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.UI;

/// <summary>
/// #45: the user-aware UI adapter. One user's actions move focus within one root, press the focused control, cancel and
/// scroll; a held UI context keeps gameplay quiet; two users' menus in one viewport keep focuses of their own.
/// </summary>
[Collection("Godot")]
public sealed class InputUIAdapterTests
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
    }

    [Fact]
    public void AHeldUIContext_KeepsGameplayQuiet_WhileTheMenuIsOpen()
    {
        using var rig = new UserRig();
        var jump = Make.Action("ui_gameplay_jump");
        rig.Add(Make.Context("ui_gameplay", Make.Bind(jump, Key.Up)));
        var navigate = Make.Action("ui_ctx_navigate", ActionValueKind.Axis2D);
        var submit = Make.Action("ui_ctx_submit");
        var cancel = Make.Action("ui_ctx_cancel");
        var context = InputUIAdapter.CreateContext(navigate, submit, cancel);
        context.BlockLowerPriority.Should().BeTrue();

        var root = new VBoxContainer();
        root.AddChild(new Button { Text = "Resume" });
        var adapter = new InputUIAdapter { Navigate = navigate, Submit = submit, Cancel = cancel, Context = context, User = rig.User };
        root.AddChild(adapter);
        var tree = (SceneTree)Engine.GetMainLoop();
        tree.Root.AddChild(root);
        try
        {
            rig.Tick();
            rig.User.Feed(Rig.KeyEvent(Key.Up, true));
            rig.Tick();
            rig.User.IsTriggered(jump).Should().BeFalse("the UI context blocks gameplay");
            rig.User.IsTriggered(navigate).Should().BeTrue();
            rig.User.Feed(Rig.KeyEvent(Key.Up, false));
            rig.Tick();

            root.Visible = false;   // the menu closes
            adapter.IsListening.Should().BeFalse();
            rig.User.Feed(Rig.KeyEvent(Key.Up, true));
            rig.Tick();
            rig.User.IsTriggered(jump).Should().BeTrue("gameplay is back");
            rig.User.Feed(Rig.KeyEvent(Key.Up, false));
            rig.Tick();

            root.Visible = true;
            adapter.IsListening.Should().BeTrue();
            rig.User.Contexts.Should().Contain(context);
            adapter.Active = false;
            rig.User.Contexts.Should().NotContain(context);
        }
        finally
        {
            tree.Root.RemoveChild(root);
            root.Free();
        }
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
            rig.Tick(6);
            container.ScrollVertical.Should().BeInRange(55, 65, "600 px/s for six 1/60 s ticks");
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
}
