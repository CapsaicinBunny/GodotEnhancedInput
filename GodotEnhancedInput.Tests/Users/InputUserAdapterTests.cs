using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Phase 3, slice 4d (api-proposal.md §2.1, §6): the main host, and the adapters built on the public user API.
/// <see cref="InputUserNode"/> creates a user on entering the tree and closes it on leaving, on the main host or on a
/// host of its own that it ticks and feeds; <see cref="InputJoinAdapter"/> turns a press on an unclaimed joypad into a
/// user, up to a limit, and feeds it the press only when asked.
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
            var user = node.User;
            Assert.NotNull(user);
            Assert.Equal(new[] { user }, created);
            Assert.Equal("tool_input", user.Name);
            Assert.NotSame(instance, node.Host);
            Assert.Same(node.Host, user.Host);
            Assert.False(node.Host.IsMainHost);
            node.Host.Tick(Rig.Dt);   // the host's own player (until players are retired) leaves the InputMap alone
            var player = node.Host.GetPlayer(0);
            Assert.False(player.PollInputMap);
            Assert.False(player.MirrorsToInputMap);
            Assert.False(player.ReceivesUnownedJoypads);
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
}
