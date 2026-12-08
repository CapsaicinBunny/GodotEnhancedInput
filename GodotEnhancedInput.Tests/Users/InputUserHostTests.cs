using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Phase 3, slice 4e: what the host does for its users once the players are gone — mirroring to Godot's InputMap
/// only for the main host's users that ask for it, and the stuck-key check only for the routes that take Godot's input.
/// </summary>
[Collection("Godot")]
public sealed class InputUserHostTests(EngineFixture fixture)
{
    private static void SetInstance(EnhancedInput host)
        => typeof(EnhancedInput).GetProperty(nameof(EnhancedInput.Instance))!.GetSetMethod(nonPublic: true)!.Invoke(null, new object[] { host });

    [Fact]
    public void OnlyTheMainHostsUsersThatAsk_MirrorToTheInputMap_AndDemotionReleases()
    {
        const string target = "gei_user_mirror";
        var initial = EnhancedInput.Instance;
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var other = new EnhancedInput { TickMode = TickMode.Manual };
        var fire = Make.Action("user_mirror_fire");
        fire.MirrorToInputMap = target;
        var context = Make.Context("c", Make.Bind(fire, Key.F));
        if (!InputMap.HasAction(target)) InputMap.AddAction(target);   // so reading it before any mirroring is quiet
        try
        {
            SetInstance(host);
            var mirroring = new InputUserOptions { MirrorsToInputMap = true };
            Assert.Throws<ArgumentException>(() => other.CreateUser(InputRoute.Manual(), mirroring));   // not the main host

            var plain = host.CreateUser(InputRoute.Manual());
            plain.PushContext(context);
            plain.Feed(Rig.KeyEvent(Key.F, true));
            host.Tick(Rig.Dt);
            Assert.True(plain.IsTriggered(fire));
            Assert.False(Input.IsActionPressed(target), "a user mirrors only when its options ask");

            var mirrored = host.CreateUser(InputRoute.Manual(), mirroring);
            mirrored.PushContext(context);
            mirrored.Feed(Rig.KeyEvent(Key.F, true));
            host.Tick(Rig.Dt);
            Assert.True(Input.IsActionPressed(target));

            host.IsMainHost = false;   // demoted: what it pressed is released at once, and it mirrors no more
            Assert.False(Input.IsActionPressed(target));
            host.Tick(Rig.Dt);
            Assert.True(mirrored.IsTriggered(fire));
            Assert.False(Input.IsActionPressed(target));
            Assert.Throws<ArgumentException>(() => host.CreateUser(InputRoute.Manual(), mirroring));
        }
        finally
        {
            host.Free();
            other.Free();
            InputMapBridge.ReleaseAll();
            if (InputMap.HasAction(target)) InputMap.EraseAction(target);
            SetInstance(initial);
        }
    }

    [Fact]
    public void StuckKeys_AreReleasedOnlyForGodotsInput_NeverForWhatTheGameFeeds()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };   // in the tree, not the autoload's rival
        var window = new Window { Visible = false };
        fixture.Tree.Root.AddChild(window);
        fixture.Tree.Root.AddChild(host);
        try
        {
            var hold = Make.Action("stuck_hold");
            var other = Make.Action("stuck_other");
            var context = Make.Context("c", Make.Bind(hold, Key.K), Make.Bind(other, Key.L));
            var manual = host.CreateUser(InputRoute.Manual());
            var windowed = host.CreateUser(InputRoute.ForWindow(window));
            manual.PushContext(context);
            windowed.PushContext(context);
            var relay = window.GetChildren(includeInternal: true).OfType<WindowInputRelay>().Single();
            var press = Rig.KeyEvent(Key.K, true);   // through the window, as Godot delivers it; Godot's Input never saw it
            relay._Input(press);
            relay._UnhandledInput(press);
            manual.Feed(Rig.KeyEvent(Key.K, true));
            windowed.Feed(Rig.KeyEvent(Key.L, true));   // the game's own input, on a window's user
            host.Tick(Rig.Dt);
            Assert.False(windowed.IsInputDown(hold), "a window's key Godot does not report as held is released");
            Assert.True(windowed.IsInputDown(other), "what the game fed is never checked against Godot's input");
            Assert.True(manual.IsInputDown(hold));
            Assert.Equal(1, host.StuckInputReleased);

            host.ReleaseStuckInput = false;
            relay._Input(press);
            relay._UnhandledInput(press);
            host.Tick(Rig.Dt);
            Assert.True(windowed.IsInputDown(hold));
        }
        finally
        {
            host.GetParent()?.RemoveChild(host);
            host.Free();
            window.Free();
        }
    }
}
