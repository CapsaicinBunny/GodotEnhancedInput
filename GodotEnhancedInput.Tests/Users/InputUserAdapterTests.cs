using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Phase 3, slice 4d (api-proposal.md §2.1, §6): the main host, and the adapters built on the public user API.
/// <see cref="InputUserNode"/> creates a user on entering the tree and closes it on leaving, on the main host or on a
/// host of its own that it ticks and feeds; <see cref="InputJoinAdapter"/> turns a press on an unclaimed joypad into a
/// user, up to a limit, and feeds it the press only when asked. The scene adapters (<see cref="EnhancedInputContextNode"/>,
/// <see cref="TouchControl"/>) act on a user set in code or on an <see cref="InputUserNode"/>'s, never on a default.
/// </summary>
[Collection("Godot")]
public sealed class InputUserAdapterTests(EngineFixture fixture)
{
    private static readonly MethodInfo SetInstance = typeof(EnhancedInput).GetProperty(nameof(EnhancedInput.Instance))!.GetSetMethod(nonPublic: true)!;

    private static void Restore(EnhancedInput instance) => SetInstance.Invoke(null, new object[] { instance });

    private static InputEventJoypadButton PadA(int device, bool pressed) => new() { Device = device, ButtonIndex = JoyButton.A, Pressed = pressed };

    // As Godot does: input first, then unhandled input (the host's GUI policy picks the stage it reads).
    private static void Listen(InputUserNode node, InputEvent @event)
    {
        node._Input(@event);
        node._UnhandledInput(@event);
    }

    private void Remove(Node node)
    {
        if (node.GetParent() != null) node.GetParent().RemoveChild(node);
    }

    [Fact]
    public void OnlyAMainHost_BecomesInstance_AndPollsTheInputMap()
    {
        var instance = EnhancedInput.Instance;
        var side = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var main = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            fixture.Tree.Root.AddChild(side);
            Assert.Same(instance, EnhancedInput.Instance);
            Restore(side);   // even named Instance, a host that is not the main host polls no InputMap
            Assert.Throws<ArgumentException>(() => side.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyXR).WithInputMap()));
            Restore(instance);

            fixture.Tree.Root.AddChild(main);
            Assert.Same(main, EnhancedInput.Instance);
            main.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyXR).WithInputMap()).Close();
            main.IsMainHost = false;
            Assert.Null(EnhancedInput.Instance);
            Assert.Throws<ArgumentException>(() => main.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyXR).WithInputMap()));
        }
        finally
        {
            Remove(side);
            Remove(main);
            side.Free();
            main.Free();
            Restore(instance);
        }
    }

    [Fact]
    public void AUserNodeWithItsOwnHost_TicksAndListens_AndClosesItsUserOnLeaving()
    {
        var instance = EnhancedInput.Instance;
        var snap = Make.Action("snap");
        var tools = Make.Context("tools", Make.Bind(snap, Key.Ctrl));
        var node = new InputUserNode { OwnHost = true, Name = "tool_input" };
        node.Contexts.Add(tools);
        var triggered = new List<EnhancedInputAction>();
        var created = new List<InputUser>();
        node.ActionTriggered += triggered.Add;
        node.UserCreated += created.Add;
        try
        {
            fixture.Tree.Root.AddChild(node);
            node.Host.ReleaseStuckInput = false;   // the keys are listened to here, not pressed in Godot's Input
            var user = node.User;
            Assert.NotNull(user);
            Assert.Equal(new[] { user }, created);
            Assert.Equal("tool_input", user.Name);
            Assert.NotSame(instance, node.Host);
            Assert.Same(node.Host, user.Host);
            Assert.False(node.Host.IsMainHost);
            Assert.Same(instance, EnhancedInput.Instance);
            Assert.Contains(tools, user.Contexts);
            Assert.Same(node.GetWindow(), user.Route.Window);

            Listen(node, Rig.KeyEvent(Key.Ctrl, true));
            node._Process(Rig.Dt);
            Assert.True(user.IsTriggered(snap));
            Assert.Equal(new[] { snap }, triggered);
            Assert.Same(user, node.Call("get_user").AsGodotObject());

            Listen(node, Rig.KeyEvent(Key.Ctrl, false));
            node.TickInProcess = false;
            node._Process(Rig.Dt);
            Assert.True(user.IsTriggered(snap), "not ticked: the release is not read yet");
            node.Host.Tick(Rig.Dt);
            Assert.False(user.IsTriggered(snap));

            node.ListenToInput = false;
            Listen(node, Rig.KeyEvent(Key.Ctrl, true));
            node.Host.Tick(Rig.Dt);
            Assert.False(user.IsTriggered(snap), "not listening");

            var host = node.Host;
            Remove(node);
            Assert.False(user.IsOpen);
            // The node's forwarding ended with it: the handle's C# event has no handler left (its engine connection is
            // the handle's own bridge to its C# handlers).
            Assert.Null(typeof(InputUser).GetField("backing_ActionTriggered", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(user));
            Assert.Null(node.User);
            Assert.Empty(host.Users);

            fixture.Tree.Root.AddChild(node);   // back in the tree: a new user, on the same host
            Assert.NotNull(node.User);
            Assert.NotSame(user, node.User);
            Assert.Same(host, node.Host);
        }
        finally
        {
            Remove(node);
            node.Free();
        }
    }

    [Fact]
    public void AUserNode_IsSinglePlayer_ByDefault_WindowAndAnyPad()
    {
        var instance = EnhancedInput.Instance;
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var node = new InputUserNode();
        var windowOnly = new InputUserNode { Route = InputUserNodeRoute.MainWindow, Shared = true };
        try
        {
            Assert.Equal(InputUserNodeRoute.SinglePlayer, node.Route);
            Assert.Equal(4, (int)InputUserNodeRoute.SinglePlayer);   // stored in scenes by number: the old values keep theirs
            Assert.Equal(0, (int)InputUserNodeRoute.MainWindow);
            Restore(host);
            host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "Pad 0");
            fixture.Tree.Root.AddChild(node);
            var user = node.User;
            Assert.Same(node.GetWindow(), user.Route.Window);
            Assert.Equal(DeviceFilter.AnyJoypad, user.Route.Filter);
            Assert.Equal(new[] { user }, host.GetDeviceUsers(host.GetJoypadDevice(0)));

            fixture.Tree.Root.AddChild(windowOnly);   // a window route has no pads, and here shares nothing: a conflict
            Assert.Null(windowOnly.User);
        }
        finally
        {
            foreach (var n in new[] { node, windowOnly }) { Remove(n); n.Free(); }
            host.Free();
            Restore(instance);
        }
    }

    [Fact]
    public void ASinglePlayerNode_YieldsItsPads_ToUnclaimedJoypadsAndAnyJoypadNodes()
    {
        var instance = EnhancedInput.Instance;
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var single = new InputUserNode();
        var player = new InputUserNode { Route = InputUserNodeRoute.Devices, Devices = DeviceFilter.UnclaimedJoypads };
        var anyPad = new InputUserNode { Route = InputUserNodeRoute.Devices, Devices = DeviceFilter.AnyJoypad };
        try
        {
            Restore(host);
            host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "Pad 0");
            var pad = host.GetJoypadDevice(0);
            fixture.Tree.Root.AddChild(single);
            fixture.Tree.Root.AddChild(player);   // the documented local multiplayer node next to a default one
            Assert.NotNull(player.User);
            Assert.Equal(new[] { player.User }, host.GetDeviceUsers(pad));
            Assert.Contains("yields", single.User.Route.ToString());

            fixture.Tree.Root.AddChild(anyPad);   // no conflict with the Single Player pads either
            Assert.NotNull(anyPad.User);
            Assert.Equal(new[] { anyPad.User }, host.GetDeviceUsers(pad));

            Remove(anyPad);
            Remove(player);
            Assert.Equal(new[] { single.User }, host.GetDeviceUsers(pad));   // with no other route for it, the pad is the single player's
        }
        finally
        {
            foreach (var n in new[] { single, player, anyPad }) { Remove(n); n.Free(); }
            host.Free();
            Restore(instance);
        }
    }

    [Fact]
    public void ANewFilterOnASinglePlayerRoute_DoesNotYield()
    {
        var single = InputRoute.ForWindow(fixture.Tree.Root).WithDevices(DeviceFilter.AnyJoypad).WithYieldingFilter();
        Assert.Contains("yields", single.ToString());
        var xr = single.WithDevices(DeviceFilter.AnyXR);   // "in place of any filter it had": the preset's yield was the old filter's
        Assert.Equal(DeviceFilter.AnyXR, xr.Filter);
        Assert.False(xr.FilterYields);
        Assert.DoesNotContain("yields", xr.ToString());
        Assert.True(single.WithDevices(DeviceFilter.AnyJoypad).FilterYields, "the same filter again changes nothing");
        Assert.True(single.Shared().FilterYields);
    }

    [Fact]
    public void AUserNode_UsesTheMainHost_WithItsRoute()
    {
        var instance = EnhancedInput.Instance;
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var pads = new InputUserNode { Route = InputUserNodeRoute.Devices, Devices = DeviceFilter.AnyJoypad, ProfileId = "adapter_test" };
        var rival = new InputUserNode { Route = InputUserNodeRoute.Devices, Devices = DeviceFilter.AnyJoypad };
        var shared = new InputUserNode { Route = InputUserNodeRoute.ParentWindow, Shared = true };
        try
        {
            Restore(host);
            fixture.Tree.Root.AddChild(pads);
            var user = pads.User;
            Assert.Same(host, user.Host);
            Assert.Equal(DeviceFilter.AnyJoypad, user.Route.Filter);
            Assert.False(user.Route.IsShared);
            Assert.Equal("adapter_test", user.Profiles.Id);

            fixture.Tree.Root.AddChild(rival);   // an exclusive claim on the same filter: a conflict, so no user
            Assert.Null(rival.User);
            Assert.Equal(new[] { user }, host.Users);

            fixture.Tree.Root.AddChild(shared);
            Assert.True(shared.User.Route.IsShared);
            Assert.Same(shared.GetWindow(), shared.User.Route.Window);

            Remove(pads);
            Assert.False(user.IsOpen);
            Assert.Equal(new[] { shared.User }, host.Users);

            Restore(null);
            var orphan = new InputUserNode();
            fixture.Tree.Root.AddChild(orphan);   // no main host: no user (an error says so)
            Assert.Null(orphan.User);
            Remove(orphan);
            orphan.Free();
        }
        finally
        {
            foreach (var node in new[] { pads, rival, shared }) { Remove(node); node.Free(); }
            host.Free();
            Restore(instance);
        }
    }

    [Fact]
    public void AJoinAdapter_MakesAUserPerPress_UpToItsLimit()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var adapter = new InputJoinAdapter { Host = host, MaxUsers = 1 };
        var jump = Make.Action("join_jump");
        var started = new List<InputUser>();
        var joined = new List<(InputUser User, InputDeviceInfo Device)>();
        adapter.UserJoined += (user, device) =>
        {
            joined.Add((user, device));
            user.PushContext(Make.Context("game", Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A))));
            user.On(jump, ActionEvents.Started, _ => started.Add(user));
        };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-j0", "serial-j0", "Pad");
            host.NotifyJoypadConnection(1, true, "guid-j1", "serial-j1", "Pad 2");
            fixture.Tree.Root.AddChild(adapter);
            Assert.Same(host, adapter.get_host());

            host.FeedEvent(new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.LeftX, AxisValue = 0.9f });
            Assert.Empty(joined);   // a stick joins nobody: a press does

            var press = PadA(0, true);
            host.FeedEvent(press, IntakeStage.Early);
            host.FeedEvent(press, IntakeStage.Unhandled);
            host.Tick(Rig.Dt);
            var first = Assert.Single(joined);
            Assert.Same(host.GetJoypadDevice(0), first.Device);
            Assert.True(first.User.Route.ClaimsDevice(first.Device));
            Assert.Empty(started);   // the joining press was consumed
            Assert.Equal(new[] { first.User }, adapter.Users);

            host.FeedEvent(PadA(1, true));   // past the limit
            Assert.Single(joined);

            first.User.Close();
            Assert.Empty(adapter.Users);
            adapter.ConsumeJoinPress = false;
            press = PadA(1, true);
            host.FeedEvent(PadA(1, false));
            host.FeedEvent(press, IntakeStage.Early);
            host.FeedEvent(press, IntakeStage.Unhandled);
            host.Tick(Rig.Dt);
            Assert.Equal(2, joined.Count);
            Assert.Equal(new[] { joined[1].User }, started);   // fed the press, once

            joined[1].User.Close();
            adapter.JoinMode = JoinMode.Manual;
            host.FeedEvent(PadA(0, false));
            host.FeedEvent(PadA(0, true));
            Assert.Equal(2, joined.Count);

            adapter.JoinMode = JoinMode.OnButtonPress;
            Remove(adapter);   // out of the tree: it listens no more
            host.FeedEvent(PadA(0, false));
            host.FeedEvent(PadA(0, true));
            Assert.Equal(2, joined.Count);
        }
        finally
        {
            Remove(adapter);
            adapter.Free();
            host.Free();
        }
    }

    // ------------------------------------------------------------------
    //  Scene adapters
    // ------------------------------------------------------------------

    [Fact]
    public void AContextNode_HoldsItsContext_WhileInTheTree_AndWhileItsParentShows()
    {
        var menu = Make.Context("menu");
        using var rig = new UserRig();
        var parent = new Control();
        var node = new EnhancedInputContextNode { Context = menu, User = rig.User, OnlyWhileParentVisible = true };
        parent.AddChild(node);
        fixture.Tree.Root.AddChild(parent);
        try
        {
            Assert.Contains(menu, rig.User.Contexts);
            Assert.True(node.IsHolding);
            parent.Visible = false;
            Assert.DoesNotContain(menu, rig.User.Contexts);
            parent.Visible = true;
            Assert.Contains(menu, rig.User.Contexts);
            node.Active = false;
            Assert.DoesNotContain(menu, rig.User.Contexts);
            node.Active = true;
            fixture.Tree.Root.RemoveChild(parent);
            Assert.DoesNotContain(menu, rig.User.Contexts);
        }
        finally { parent.Free(); }
    }

    [Fact]
    public void AContextNode_MovesItsContext_WhenItsUserChanges_AndHoldsNothingWithoutOne()
    {
        var menu = Make.Context("menu");
        using var rig = new UserRig();
        var second = rig.Host.CreateUser(InputRoute.Manual());
        var node = new EnhancedInputContextNode { Context = menu };
        fixture.Tree.Root.AddChild(node);
        try
        {
            Assert.False(node.IsHolding);   // no default user
            Assert.Null(node.TargetUser);
            node.User = rig.User;
            Assert.Contains(menu, rig.User.Contexts);
            node.User = second;
            Assert.DoesNotContain(menu, rig.User.Contexts);
            Assert.Contains(menu, second.Contexts);
            Assert.Same(second, node.Call("get_user").AsGodotObject());
            second.Close();
            Assert.False(node.IsHolding);
            Assert.Null(node.TargetUser);
        }
        finally { Remove(node); node.Free(); }
    }

    private static ContextHandle HeldBy(EnhancedInputContextNode node)
        => (ContextHandle)typeof(EnhancedInputContextNode).GetField("_handle", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(node);

    [Fact]
    public void AContextNode_LeftAtItsDefaults_AsksForNothing_AndJoinsAnActivationWithoutAConflict()
    {
        var menu = Make.Context("menu");
        menu.DefaultPriority = 2;
        using var rig = new UserRig();
        rig.User.PushContext(menu, 9, new ContextOptions { IgnoreHeldSourcesUntilReleased = true });
        var plain = new EnhancedInputContextNode { Context = menu, User = rig.User };
        var asking = new EnhancedInputContextNode { Context = menu, User = rig.User, UseContextPriority = false, Priority = 4, IgnoreHeldSourcesUntilReleased = true };
        fixture.Tree.Root.AddChild(plain);
        fixture.Tree.Root.AddChild(asking);
        try
        {
            Assert.True(plain.IsHolding);
            Assert.Equal(ContextConflict.None, HeldBy(plain).Conflict);   // neither the context's priority nor options were asked for
            Assert.Equal(ContextConflict.Priority, HeldBy(asking).Conflict);   // an explicit priority, not the activation's 9
            Assert.Equal(9, rig.User.GetContextPriority(menu));
        }
        finally { Remove(plain); Remove(asking); plain.Free(); asking.Free(); }
    }

    // A scene: a context node before the InputUserNode it points to. It finds the node's user once the scene is ready,
    // and follows the new user the node makes each time it enters the tree again.
    [Fact]
    public void AContextNode_FollowsTheUserOfAnInputUserNode()
    {
        var menu = Make.Context("menu");
        var scene = new Node { Name = "Scene" };
        var node = new EnhancedInputContextNode { Name = "Menu", Context = menu, UserNode = new NodePath("../Player") };
        var player = new InputUserNode { Name = "Player", OwnHost = true, Route = InputUserNodeRoute.Manual };
        scene.AddChild(node);
        scene.AddChild(player);
        try
        {
            fixture.Tree.Root.AddChild(scene);
            var first = player.User;
            Assert.Contains(menu, first.Contexts);
            Assert.Same(first, node.TargetUser);
            Assert.Null(node.get_user());                  // GDScript get_user() is User (set in code): unset
            Assert.Same(first, node.get_target_user());    // get_target_user() is TargetUser: the user node's

            fixture.Tree.Root.RemoveChild(scene);
            Assert.False(first.IsOpen);
            fixture.Tree.Root.AddChild(scene);   // no _Ready this time: the node's UserCreated brings the context
            Assert.NotSame(first, player.User);
            Assert.Contains(menu, player.User.Contexts);

            node.UserNode = new NodePath();
            Assert.DoesNotContain(menu, player.User.Contexts);
            node.UserNode = new NodePath("../Player");
            Assert.Contains(menu, player.User.Contexts);
        }
        finally
        {
            Remove(scene);
            scene.Free();
        }
    }

    [Fact]
    public void ATouchControl_WritesToTheUserOfAnInputUserNode_OrToNone()
    {
        var jump = Make.Action("touch_jump");
        var player = new InputUserNode { Name = "Player", OwnHost = true, Route = InputUserNodeRoute.Manual };
        player.Contexts.Add(Make.Context("touch", Make.Bind(jump, InputSource.ForVirtual("touch_jump"))));
        var button = new VirtualButton { ControlName = "touch_jump", Size = new Vector2(100, 100), KeepInSafeArea = false };
        try
        {
            fixture.Tree.Root.AddChild(player);
            fixture.Tree.Root.AddChild(button);
            Assert.Null(button.TargetUser);   // no default user: the press goes nowhere
            Assert.True(button.HandlePointerEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(50, 50) }));
            button.ReleaseAll();

            button.UserNode = button.GetPathTo(player);
            Assert.Same(player.User, button.TargetUser);
            Assert.Null(button.get_user());                     // GDScript get_user() is User (set in code): unset
            Assert.Same(player.User, button.get_target_user()); // get_target_user() is TargetUser
            button.HandlePointerEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(50, 50) });
            player.Host.Tick(Rig.Dt);
            Assert.True(player.User.IsTriggered(jump));
        }
        finally
        {
            Remove(button);
            Remove(player);
            button.Free();
            player.Free();
        }
    }

    // A press writes to the user it started on until its last pointer is up; a target changed mid-press cuts off what
    // the old user held there (never a release), and the new user gets nothing of that press.
    [Fact]
    public void ATouchControlRetargetedMidPress_CutsTheOldUserOff()
    {
        var jump = Make.Action("touch_jump");
        using var rig = new UserRig();
        var other = rig.Host.CreateUser(InputRoute.Manual());
        var seen = new List<string>();
        foreach (var user in new[] { rig.User, other })
        {
            user.PushContext(Make.Context("touch", Make.Bind(jump, InputSource.ForVirtual("touch_jump"))));
            var who = user == rig.User ? "first" : "second";
            user.On(jump, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled,
                e => seen.Add($"{who} {e.Event}{(e.Event == ActionEvents.Started ? "" : $" {e.EndReason}")}"));
        }
        var button = new VirtualButton { ControlName = "touch_jump", Size = new Vector2(100, 100), KeepInSafeArea = false, User = rig.User };
        fixture.Tree.Root.AddChild(button);
        try
        {
            button.HandlePointerEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(50, 50) });
            rig.Tick();
            button.User = other;   // mid-press
            Assert.False(button.IsPressed);
            rig.Tick();
            button.HandlePointerEvent(new InputEventScreenTouch { Index = 0, Pressed = false, Position = new Vector2(50, 50) });
            rig.Tick();
            Assert.Equal(new[] { "first Started", $"first Canceled {InputEndReason.DeviceReassigned}" }, seen);

            // A press keeps its user while held, whatever the target becomes after a release that is not its last.
            seen.Clear();
            button.HandlePointerEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(20, 20) });
            button.HandlePointerEvent(new InputEventScreenTouch { Index = 1, Pressed = true, Position = new Vector2(60, 60) });
            rig.Tick();
            button.HandlePointerEvent(new InputEventScreenTouch { Index = 0, Pressed = false, Position = new Vector2(20, 20) });
            button.HandlePointerEvent(new InputEventScreenTouch { Index = 1, Pressed = false, Position = new Vector2(60, 60) });
            rig.Tick();
            Assert.Equal(new[] { "second Started", $"second Completed {InputEndReason.Released}" }, seen);
        }
        finally { Remove(button); button.Free(); }
    }

    // A disposed handle is not a closed user: the node keeps its user by id, forwards its events, and closes it.
    [Fact]
    public void AUserNode_KeepsItsUser_WhenAHandleIsDisposed()
    {
        var jump = Make.Action("jump");
        var node = new InputUserNode { OwnHost = true, Route = InputUserNodeRoute.Manual };
        node.Contexts.Add(Make.Context("game", Make.Bind(jump, Key.Space)));
        var triggered = new List<EnhancedInputAction>();
        node.ActionTriggered += triggered.Add;
        try
        {
            fixture.Tree.Root.AddChild(node);
            var handle = node.User;
            var id = handle.Id;
            var host = node.Host;
            handle.Dispose();
            var fresh = node.User;
            Assert.NotNull(fresh);
            Assert.Equal(id, fresh.Id);
            fresh.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { jump }, triggered);   // forwarding outlives the handle

            Remove(node);
            Assert.Null(host.GetUser(id));              // closed, though the handle it was given was disposed
        }
        finally { Remove(node); node.Free(); }
    }

    [Fact]
    public void AJoinAdapter_CountsItsUsersById_NotByHandle()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var adapter = new InputJoinAdapter { Host = host, MaxUsers = 1 };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-k0", "serial-k0", "Pad");
            host.NotifyJoypadConnection(1, true, "guid-k1", "serial-k1", "Pad 2");
            fixture.Tree.Root.AddChild(adapter);
            host.FeedEvent(PadA(0, true));
            var first = Assert.Single(adapter.Users);
            var id = first.Id;
            first.Dispose();
            host.FeedEvent(PadA(1, true));
            Assert.Single(host.Users);                  // the place is still taken: the user is open
            Assert.Equal(id, Assert.Single(adapter.Users).Id);
        }
        finally { Remove(adapter); adapter.Free(); host.Free(); }
    }

    // The lifecycle paths an editor plugin's node goes through, as far as a test can: in and out of the tree, moved to
    // another parent, and its own host never the main host, never touching the InputMap.
    [Fact]
    public void AUserNodeWithItsOwnHost_SurvivesReparenting_AndLeavesTheMainHostAndInputMapAlone()
    {
        var instance = EnhancedInput.Instance;
        var jump = Make.Action("own_host_jump");
        jump.MirrorToInputMap = "own_host_jump";   // asked to mirror: an own host's user still never does
        var a = new Node { Name = "A" };
        var b = new Node { Name = "B" };
        var node = new InputUserNode { OwnHost = true, Route = InputUserNodeRoute.Manual };
        node.Contexts.Add(Make.Context("game", Make.Bind(jump, Key.Space)));
        a.AddChild(node);
        try
        {
            fixture.Tree.Root.AddChild(a);
            fixture.Tree.Root.AddChild(b);
            var host = node.Host;
            var users = new List<InputUserId>();
            for (int i = 0; i < 3; i++)
            {
                users.Add(node.User.Id);
                node.Reparent(b);                          // out of the tree and back: a new user each time
                Assert.Null(host.GetUser(users[^1]));
                node.Reparent(a);
            }
            Assert.Equal(3, users.Distinct().Count());
            Assert.Same(host, node.Host);                   // the same own host throughout
            Assert.Same(instance, EnhancedInput.Instance);
            Assert.Single(host.Users);

            node.User.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            Assert.True(node.User.IsTriggered(jump));
            Assert.Equal(0f, InputMapBridge.GetMirroredStrength("own_host_jump"));   // an own host mirrors nothing
            Assert.False(InputMap.HasAction("own_host_jump"));
        }
        finally { Remove(a); Remove(b); a.Free(); b.Free(); }
    }
}
