using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Prompts;

/// <summary>DBG-1, DBG-2.</summary>
[Collection("Godot")]
public class DebugTests(EngineFixture fixture)
{
    [Fact]
    public void Dump_ListsDevicesContextsActionsAndTimings()
    {
        var jump = Make.Action("jump");
        var close = Make.Action("close");
        var gameplay = Make.Context("gameplay");
        gameplay.Add(jump, InputSource.ForKey(Key.Space)).Rebindable("jump_key");
        var menu = Make.Context("menu", Make.Bind(close, Key.Escape));
        menu.BlockLowerPriority = true;
        using var rig = new Rig().Add(gameplay);

        rig.Press(Key.Space).Press(Key.Escape).Tick();
        rig.Add(menu, 100, new ContextOptions { IgnoreHeldSourcesUntilReleased = true });
        rig.Player.Rebind("jump_key", InputSource.ForKey(Key.J));
        rig.Player.StartCapture("jump_key");

        var text = rig.Player.DescribeState();
        text.Should().Contain("Player 0").And.Contain("keyboard/mouse").And.Contain("last: KeyboardMouse");
        text.IndexOf("menu", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("gameplay", StringComparison.Ordinal), "contexts are listed by priority");
        text.Should().Contain("[blocks lower]").And.Contain("ignoring until released: PhysicalKey:Escape");
        text.Should().Contain("capturing a press for 'jump_key'").And.Contain("1 override(s) — jump_key");
        text.Should().Contain("jump").And.Contain("Triggered").And.Contain("[Started, Triggered]").And.Contain("0.017s");
    }

    [Fact]
    public void Dump_OnlyActive_HidesIdleActions()
    {
        var jump = Make.Action("jump");
        var crouch = Make.Action("crouch");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space), Make.Bind(crouch, Key.C)));
        rig.Press(Key.Space).Tick();

        var text = rig.Player.DescribeState(onlyActive: true);
        text.Should().Contain("jump").And.NotContain("crouch");
        rig.Player.DescribeState().Should().Contain("crouch", "the full dump lists the idle action the filtered one hides");
        using var empty = new Rig();
        empty.Player.DescribeState().Should().Contain("(none evaluated yet)");
    }

    [Fact]
    public void Dump_Host_ListsEveryUser()
    {
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            system.NotifyJoypadConnection(4, true, "guid-dump", "serial-dump", "Pad");
            system.CreateUser(InputRoute.Manual(), new InputUserOptions { Name = "first" });
            system.CreateUser(InputRoute.ForDevices(system.GetJoypadDevice(4)), new InputUserOptions { Name = "second" });
            var text = system.DescribeState();
            text.Should().Contain("users: 2").And.Contain("User first").And.Contain("User second").And.Contain("joypads 4");
        }
        finally { system.Free(); }
    }

    [Fact]
    public void Overlay_ShowsEveryUser_AndRecentEvents()
    {
        var jump = Make.Action("jump");
        using var rig = new UserRig();
        rig.User.Name = "hero";
        var overlay = new InputDebugOverlay { Host = rig.Host, HistoryLength = 3 };
        fixture.Tree.Root.AddChild(overlay);
        try
        {
            overlay.Visible.Should().BeFalse("hidden until toggled");
            overlay.Refresh();   // watches the host's users
            rig.Add(Make.Context("C", Make.Bind(jump, Key.Space)));

            rig.User.Feed(Rig.KeyEvent(Key.Space, true));
            rig.Tick(2);
            rig.User.Feed(Rig.KeyEvent(Key.Space, false));
            rig.Tick();
            var other = rig.Host.CreateUser(InputRoute.Manual(), new InputUserOptions { Name = "sidekick" });
            overlay.Refresh();

            overlay.Text.Should().Contain("hero").And.Contain("sidekick").And.Contain("jump");
            overlay.History.Should().HaveCount(3, "Started, Triggered ×2, Completed — capped at 3");
            overlay.History[^1].Should().Contain("hero").And.Contain("jump Completed");
            overlay.History.Should().NotContain(line => line.Contains("Ongoing"));

            other.Close();
            overlay.Refresh();
            overlay.Text.Should().NotContain("sidekick");
        }
        finally
        {
            overlay.GetParent().RemoveChild(overlay);
            overlay.Free();
        }
    }

    [Fact]
    public void Overlay_ToggleKey_AndOneUser()
    {
        using var rig = new UserRig();
        rig.User.Name = "hero";
        var other = rig.Host.CreateUser(InputRoute.Manual(), new InputUserOptions { Name = "sidekick" });
        var overlay = new InputDebugOverlay { Host = rig.Host, User = other };
        fixture.Tree.Root.AddChild(overlay);
        try
        {
            overlay._Input(Rig.KeyEvent(Key.F3, true));
            overlay.Visible.Should().BeTrue();
            overlay._Input(Rig.KeyEvent(Key.F3, true, echo: true));
            overlay.Visible.Should().BeTrue("echoes do not toggle");
            overlay._Input(Rig.KeyEvent(Key.F3, true));
            overlay.Visible.Should().BeFalse();

            overlay.Refresh();
            overlay.Text.Should().Contain("sidekick").And.NotContain("hero");
            other.Close();
            overlay.Refresh();
            overlay.Text.Should().Contain("No open user").And.NotContain("hero", "a closed user is never replaced by a default");
        }
        finally
        {
            overlay.GetParent().RemoveChild(overlay);
            overlay.Free();
        }
    }
}
