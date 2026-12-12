using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Phase 3, slice 2: routes (api-proposal.md §2.2). A route claims a window, joypads and backend devices, or selects
/// devices by a filter; claims are exclusive unless every route claiming the same thing is shared; route changes are
/// transactional; and a user that loses a window or a device has its held input cut off, never released.
/// </summary>
[Collection("Godot")]
public sealed class InputRouteTests(EngineFixture fixture)
{
    private sealed record Seen(string What, InputEndReason? Reason = null);

    /// <summary>A host with two pads connected (indices 0 and 1) and a Jump action on the A button.</summary>
    private sealed class Rig2 : IDisposable
    {
        public readonly EnhancedInput Host = new() { TickMode = TickMode.Manual };
        public readonly EnhancedInputAction Jump = Make.Action("jump");
        public readonly InputDeviceInfo Pad0, Pad1;

        public Rig2()
        {
            Host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "Pad 0");
            Host.NotifyJoypadConnection(1, true, "guid-1", "serial-1", "Pad 1");
            Pad0 = Host.GetJoypadDevice(0);
            Pad1 = Host.GetJoypadDevice(1);
        }

        public InputUser User(InputRoute route, List<Seen> seen = null)
        {
            var user = Host.CreateUser(route);
            user.PushContext(Make.Context("game", Make.Bind(Jump, InputSource.ForJoyButton(JoyButton.A)), Make.Bind(Jump, Key.Space)));
            if (seen != null)
                user.On(Jump, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled,
                    e => seen.Add(new Seen(e.Event.ToString(), e.Event is ActionEvents.Started ? null : e.EndReason)));
            return user;
        }

        public void Press(int pad, bool pressed) => Host.FeedEvent(new InputEventJoypadButton { Device = pad, ButtonIndex = JoyButton.A, Pressed = pressed });

        public bool Held(InputUser user) => user.IsTriggered(Jump);

        public void Tick() => Host.Tick(Rig.Dt);

        public void Dispose() => Host.Free();
    }

    [Fact]
    public void ADeviceRoute_GetsOnlyItsPads()
    {
        using var rig = new Rig2();
        var first = rig.User(InputRoute.ForDevices(rig.Pad0));
        var second = rig.User(InputRoute.ForDevices(rig.Pad1));
        rig.Press(0, true);
        rig.Tick();
        Assert.True(rig.Held(first));
        Assert.False(rig.Held(second));
        rig.Press(1, true);
        rig.Tick();
        Assert.True(rig.Held(second));
        Assert.Equal(new[] { first }, rig.Host.GetDeviceUsers(rig.Pad0));
    }

    [Fact]
    public void AnExclusiveClaim_ConflictsAndCreatesNothing()
    {
        using var rig = new Rig2();
        var holder = rig.User(InputRoute.ForDevices(rig.Pad0));
        int created = 0;
        rig.Host.UserCreated += _ => created++;
        var e = Assert.Throws<InputRouteConflictException>(() => rig.Host.CreateUser(InputRoute.ForDevices(rig.Pad1, rig.Pad0)));
        var conflict = Assert.Single(e.Conflicts);
        Assert.Equal(InputRouteConflictReason.ClaimedExclusively, conflict.Reason);
        Assert.Same(rig.Pad0, conflict.Device);
        Assert.Same(holder, conflict.Holder);
        Assert.Equal(0, created);
        Assert.Single(rig.Host.Users);
        // A shared claim on an exclusive one is a conflict too: sharing is mutual.
        var shared = Assert.Throws<InputRouteConflictException>(() => rig.Host.CreateUser(InputRoute.ForDevices(rig.Pad0).Shared()));
        Assert.Equal(InputRouteConflictReason.ClaimedExclusively, Assert.Single(shared.Conflicts).Reason);
    }

    [Fact]
    public void SharedClaims_ReachEveryUser_AndAnExclusiveOneConflictsWithThem()
    {
        using var rig = new Rig2();
        var a = rig.User(InputRoute.ForDevices(rig.Pad0).Shared());
        var b = rig.User(InputRoute.ForDevices(rig.Pad0).Shared());
        rig.Press(0, true);
        rig.Tick();
        Assert.True(rig.Held(a));
        Assert.True(rig.Held(b));
        var e = Assert.Throws<InputRouteConflictException>(() => rig.Host.CreateUser(InputRoute.ForDevices(rig.Pad0)));
        Assert.Equal(2, e.Conflicts.Count);
        Assert.All(e.Conflicts, c => Assert.Equal(InputRouteConflictReason.NotShared, c.Reason));
    }

    [Fact]
    public void TrySetRoute_IsTransactional_AndSetRouteThrows()
    {
        using var rig = new Rig2();
        var seen = new List<Seen>();
        var holder = rig.User(InputRoute.ForDevices(rig.Pad0));
        var other = rig.User(InputRoute.ForDevices(rig.Pad1), seen);
        int changes = 0;
        other.RouteChanged += _ => changes++;
        rig.Press(1, true);
        rig.Tick();

        Assert.False(other.TrySetRoute(InputRoute.ForDevices(rig.Pad0), out var conflicts));
        Assert.Same(holder, Assert.Single(conflicts).Holder);
        Assert.Throws<InputRouteConflictException>(() => other.SetRoute(InputRoute.ForDevices(rig.Pad0)));
        Assert.True(other.Route.ClaimsDevice(rig.Pad1));   // unchanged
        Assert.Equal(0, changes);
        rig.Tick();
        Assert.True(rig.Held(other));                       // and nothing was cut
        Assert.Equal(new[] { new Seen("Started") }, seen);
    }

    [Fact]
    public void LosingADevice_ByARouteChange_CutsItOff_NeverReleasesIt()
    {
        using var rig = new Rig2();
        var seen = new List<Seen>();
        var user = rig.User(InputRoute.ForDevices(rig.Pad0, rig.Pad1), seen);
        InputRoute announced = null;
        user.RouteChanged += r => announced = r;
        rig.Press(0, true);
        rig.Tick();

        var next = user.Route.WithoutDevices(rig.Pad0);
        user.SetRoute(next);
        Assert.Same(next, announced);
        rig.Tick();
        Assert.Equal(new[] { new Seen("Started"), new Seen("Canceled", InputEndReason.DeviceReassigned) }, seen);
        rig.Press(0, false);   // the release goes nowhere: pad 0 reaches no user now
        rig.Tick();
        Assert.Equal(2, seen.Count);
        Assert.Empty(rig.Host.GetDeviceUsers(rig.Pad0));
    }

    [Fact]
    public void TransferDevice_MovesTheClaim_CutsTheOldOwner_AndRaisesRouteChangedOnBoth()
    {
        using var rig = new Rig2();
        var oldSeen = new List<Seen>();
        var from = rig.User(InputRoute.ForDevices(rig.Pad0), oldSeen);
        var to = rig.User(InputRoute.ForDevices(rig.Pad1));
        var changed = new List<InputUser>();
        from.RouteChanged += _ => changed.Add(from);
        to.RouteChanged += _ => changed.Add(to);
        rig.Press(0, true);
        rig.Tick();

        rig.Host.TransferDevice(rig.Pad0, to);
        Assert.Equal(new[] { from, to }, changed);
        Assert.False(from.Route.ClaimsDevice(rig.Pad0));
        Assert.True(to.Route.ClaimsDevice(rig.Pad0) && to.Route.ClaimsDevice(rig.Pad1));
        rig.Tick();
        Assert.Contains(new Seen("Canceled", InputEndReason.DeviceReassigned), oldSeen);
        Assert.False(rig.Held(to), "the transfer moves the claim, not a held press");
        rig.Press(0, false);
        rig.Press(0, true);
        rig.Tick();
        Assert.True(rig.Held(to));

        var manual = rig.Host.CreateUser(InputRoute.Manual());
        Assert.Throws<ArgumentException>(() => rig.Host.TransferDevice(rig.Pad1, manual));
        Assert.Throws<ArgumentException>(() => rig.Host.TransferDevice(rig.Host.GetDevice("keyboard_mouse"), to));
    }

    [Fact]
    public void AWindowRoute_WithAFilter_TakesTheWindowAndThePads()
    {
        using var rig = new Rig2();
        var window = fixture.Tree.Root;
        var route = InputRoute.ForWindow(window).WithDevices(DeviceFilter.AnyJoypad);
        Assert.Same(window, route.Window);
        Assert.Equal(DeviceFilter.AnyJoypad, route.Filter);
        Assert.Equal(DeviceFilter.UnclaimedJoypads, route.WithDevices(DeviceFilter.UnclaimedJoypads).Filter);   // in place of the first
        Assert.True(route.Shared().WithDevices(DeviceFilter.AnyXR).IsShared);
        Assert.Throws<ArgumentException>(() => InputRoute.Manual().WithDevices(DeviceFilter.AnyJoypad));

        var player = rig.User(route);
        Assert.Equal(new[] { player }, rig.Host.GetDeviceUsers(rig.Pad1));
        rig.Press(1, true);
        rig.Tick();
        Assert.True(rig.Held(player), "a pad reaches the window's user");
        // The filter conflicts like a device route's would.
        var e = Assert.Throws<InputRouteConflictException>(() => rig.Host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyJoypad)));
        Assert.Equal(InputRouteConflictReason.FiltersOverlap, Assert.Single(e.Conflicts).Reason);

        var scripted = (InputRoute)InputRoute.ForWindow(window).Call("with_filter", "any_joypad").AsGodotObject();
        Assert.Equal("any_joypad", scripted.get_filter());
        Assert.Same(window, scripted.get_window());
        Assert.Null(InputRoute.ForWindow(window).with_filter("every_pad"));
    }

    [Fact]
    public void Filters_SelectWhatNoExplicitClaimTakes_AndLoseItLikeATransfer()
    {
        using var rig = new Rig2();
        var seen = new List<Seen>();
        var any = rig.User(InputRoute.ForDevices(DeviceFilter.AnyJoypad), seen);
        Assert.Equal(new[] { any }, rig.Host.GetDeviceUsers(rig.Pad0));
        rig.Press(0, true);
        rig.Tick();
        Assert.True(rig.Held(any));

        // An explicit claim takes the pad from the filter: cut off as for a transfer, even for a shared claim.
        var claimer = rig.User(InputRoute.ForDevices(rig.Pad0).Shared());
        rig.Tick();
        Assert.Contains(new Seen("Canceled", InputEndReason.DeviceReassigned), seen);
        Assert.Equal(new[] { claimer }, rig.Host.GetDeviceUsers(rig.Pad0));
        Assert.Equal(new[] { any }, rig.Host.GetDeviceUsers(rig.Pad1));

        // Two exclusive filters that select the same pads conflict. UnclaimedJoypads yields to AnyJoypad, so it does not
        // conflict with it and gets only leftovers; two UnclaimedJoypads routes share the leftovers only when both are shared.
        var e = Assert.Throws<InputRouteConflictException>(() => rig.Host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyJoypad)));
        Assert.Equal(InputRouteConflictReason.FiltersOverlap, Assert.Single(e.Conflicts).Reason);
        var leftovers = rig.User(InputRoute.ForDevices(DeviceFilter.UnclaimedJoypads));
        var second = Assert.Throws<InputRouteConflictException>(() => rig.Host.CreateUser(InputRoute.ForDevices(DeviceFilter.UnclaimedJoypads).Shared()));
        Assert.Equal(InputRouteConflictReason.FiltersOverlap, Assert.Single(second.Conflicts).Reason);
        Assert.DoesNotContain(leftovers, rig.Host.GetDeviceUsers(rig.Pad1));
        any.Close();
        Assert.Equal(new[] { leftovers }, rig.Host.GetDeviceUsers(rig.Pad1));
    }

    [Fact]
    public void AWindowRoute_GetsOnlyItsWindowsEvents_AndConflictsUnlessShared()
    {
        using var rig = new Rig2();
        var left = new Window();
        var right = new Window();
        fixture.Tree.Root.AddChild(left);
        fixture.Tree.Root.AddChild(right);
        try
        {
            var a = rig.User(InputRoute.ForWindow(left));
            var b = rig.User(InputRoute.ForWindow(right));
            Assert.Throws<InputRouteConflictException>(() => rig.Host.CreateUser(InputRoute.ForWindow(left).Shared()));

            var relay = UserRelay(left);
            using var space = Rig.KeyEvent(Key.Space, true);
            relay._Input(space);
            relay._UnhandledInput(space);
            rig.Tick();
            Assert.True(rig.Held(a));
            Assert.False(rig.Held(b), "a shortcut pressed in one window never reaches the other");

            // Pads are not window input.
            rig.Press(0, true);
            rig.Tick();
            Assert.Empty(rig.Host.GetDeviceUsers(rig.Pad0));

            // Giving up the window removes its relay; held keys end as cut off.
            var seen = new List<Seen>();
            a.On(rig.Jump, ActionEvents.Canceled, ev => seen.Add(new Seen("Canceled", ev.EndReason)));
            a.SetRoute(InputRoute.Manual());
            rig.Tick();
            Assert.Equal(new[] { new Seen("Canceled", InputEndReason.DeviceReassigned) }, seen);
            Assert.True(relay.IsQueuedForDeletion());
            Assert.NotNull(UserRelay(right));
        }
        finally { left.Free(); right.Free(); }
    }

    [Fact]
    public void ARouteChangeFromItsOwnCallback_CommitsWhenTheStepEnds_AndItsQueuedEventsStartNothingMore()
    {
        using var rig = new Rig2();
        var user = rig.User(InputRoute.ForDevices(rig.Pad0));
        var other = rig.User(InputRoute.ForDevices(rig.Pad1));
        var seen = new List<Seen>();
        var otherSeen = new List<Seen>();
        user.On(rig.Jump, ActionEvents.Started, _ =>
        {
            seen.Add(new Seen("Started"));
            if (seen.Count == 1) rig.Host.TransferDevice(rig.Pad0, other);
        });
        user.On(rig.Jump, ActionEvents.Canceled | ActionEvents.Completed, e => seen.Add(new Seen(e.Event.ToString(), e.EndReason)));
        other.On(rig.Jump, ActionEvents.Started | ActionEvents.Canceled | ActionEvents.Completed, e => otherSeen.Add(new Seen(e.Event.ToString())));

        // Press, release, press, all queued for the user before the tick: the first press's callback hands the pad on.
        rig.Press(0, true);
        rig.Press(0, false);
        rig.Press(0, true);
        rig.Tick();
        // The step in progress is not re-routed; the cut lands when it ends; the queued release and second press are
        // the old owner's no more, and are not given to the new one either.
        Assert.Equal(new[] { new Seen("Started"), new Seen("Canceled", InputEndReason.DeviceReassigned) }, seen);
        Assert.Empty(otherSeen);
        rig.Press(0, false);
        rig.Press(0, true);
        rig.Tick();
        Assert.Equal(new[] { new Seen("Started") }, otherSeen);
        Assert.Equal(2, seen.Count);
    }

    [Fact]
    public void AClaimGivenBackWithinTheSameStep_IsNotCut()
    {
        using var rig = new Rig2();
        var seen = new List<Seen>();
        var user = rig.User(InputRoute.ForDevices(rig.Pad0), seen);
        user.On(rig.Jump, ActionEvents.Started, _ =>
        {
            user.SetRoute(InputRoute.ForDevices());              // gives pad 0 up
            user.SetRoute(InputRoute.ForDevices(rig.Pad0));      // and takes it back
        });
        rig.Press(0, true);
        rig.Tick();
        rig.Tick();
        Assert.Equal(new[] { new Seen("Started") }, seen);
        Assert.True(rig.Held(user));
    }

    [Fact]
    public void APadDisconnectedInACallback_IsCutWhenTheStepEnds_EvenIfItCameBackMeanwhile()
    {
        using var rig = new Rig2();
        var seen = new List<Seen>();
        var user = rig.User(InputRoute.ForDevices(rig.Pad0), seen);
        int callbacks = 0;
        user.On(rig.Jump, ActionEvents.Started, _ =>
        {
            if (callbacks++ > 0) return;
            rig.Host.NotifyJoypadConnection(0, false);                                  // the route still claims the pad
            rig.Host.NotifyJoypadConnection(2, true, "guid-0", "serial-0", "Pad 0");     // and it is back, elsewhere
        });
        rig.Press(0, true);
        rig.Tick();
        Assert.Equal(new[] { new Seen("Started"), new Seen("Canceled", InputEndReason.DeviceDisconnected) }, seen);
        Assert.Same(rig.Pad0, rig.Host.GetJoypadDevice(2));
        rig.Host.FeedEvent(new InputEventJoypadButton { Device = 2, ButtonIndex = JoyButton.A, Pressed = true });
        rig.Tick();
        Assert.Equal(new Seen("Started"), seen[^1]);
        Assert.True(rig.Held(user));
    }

    [Fact]
    public void ADisconnectedPad_CutsItsUsers()
    {
        using var rig = new Rig2();
        var seen = new List<Seen>();
        var user = rig.User(InputRoute.ForDevices(rig.Pad0), seen);
        rig.Press(0, true);
        rig.Tick();
        rig.Host.NotifyJoypadConnection(0, false);
        rig.Tick();
        Assert.Equal(new[] { new Seen("Started"), new Seen("Canceled", InputEndReason.DeviceDisconnected) }, seen);
        Assert.True(user.Route.ClaimsDevice(rig.Pad0), "the claim stays while the pad is away");
    }

    [Fact]
    public void Routes_AreImmutable_AndCheckWhatTheyClaim()
    {
        using var rig = new Rig2();
        var route = InputRoute.ForDevices(rig.Pad0);
        var wider = route.WithDevices(rig.Pad1);
        Assert.IsNotType<InputDeviceInfo[]>(route.Devices);   // no cast back to an array changes a route
        Assert.Throws<NotSupportedException>(() => ((IList<InputDeviceInfo>)route.Devices)[0] = rig.Pad1);
        Assert.Equal(new[] { rig.Pad0 }, route.Devices);
        Assert.Equal(new[] { rig.Pad0, rig.Pad1 }, wider.Devices);
        Assert.Equal(new[] { rig.Pad1, rig.Pad1 }.Distinct(), wider.Replace(rig.Pad0, rig.Pad1).Devices);
        Assert.False(route.IsShared);
        Assert.True(route.Shared().IsShared);
        Assert.Throws<ArgumentException>(() => InputRoute.Manual().WithDevices(rig.Pad0));
        Assert.Throws<ArgumentException>(() => InputRoute.ForDevices(rig.Host.GetDevice("keyboard_mouse")));
        Assert.Throws<ArgumentException>(() => rig.Host.CreateUser(new InputRoute()));
        Assert.Throws<ArgumentNullException>(() => InputRoute.ForWindow(null));
        var stranger = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            stranger.NotifyJoypadConnection(0, true, "guid-x", "serial-x", "Pad X");
            Assert.Throws<ArgumentException>(() => rig.Host.CreateUser(InputRoute.ForDevices(stranger.GetJoypadDevice(0))));
        }
        finally { stranger.Free(); }
    }

    private const string ScriptSource = """
        extends RefCounted
        func run(host) -> Dictionary:
            var pad0: InputDeviceInfo = host.get_devices().filter(func(d): return d.is_joypad() and d.get_index() == 0)[0]
            var pad1 = host.get_device(host.get_devices().filter(func(d): return d.is_joypad() and d.get_index() == 1)[0].get_id())
            var a: InputUser = host.create_user(host.device_route([pad0]), null)
            var b: InputUser = host.create_user(host.device_route("any_joypad"), null)
            var out := {}
            out["filter"] = b.get_route().get_filter()
            out["conflict"] = host.create_user(host.device_route([pad0]), null) == null
            out["try"] = b.try_set_route(host.device_route([pad0])).size()
            out["reason"] = b.try_set_route(host.device_route([pad0]))[0].get_reason()
            out["set"] = a.set_route(a.get_route().with_devices([pad1]))
            out["claims"] = a.get_route().get_devices().size()
            out["moved"] = host.transfer_device(pad1, b)
            out["b_users"] = host.get_device_users(pad1).size()
            out["shared"] = host.device_route([pad0]).shared().is_shared()
            out["kind"] = pad0.get_kind()
            out["connected"] = pad0.is_device_connected()
            return out
        """;

    [Fact]
    public void GDScript_BuildsRoutes_AndSeesConflicts()
    {
        using var rig = new Rig2();
        var script = new GDScript { SourceCode = ScriptSource };
        Assert.Equal(Error.Ok, script.Reload());
        var runner = new RefCounted();
        runner.SetScript(script);
        var r = runner.Call("run", rig.Host).AsGodotDictionary();
        Assert.Equal("any_joypad", r["filter"].AsString());
        Assert.True(r["conflict"].AsBool());
        Assert.Equal(1, r["try"].AsInt32());
        Assert.Equal((int)InputRouteConflictReason.ClaimedExclusively, r["reason"].AsInt32());
        Assert.True(r["set"].AsBool());
        Assert.Equal(2, r["claims"].AsInt32());
        Assert.True(r["moved"].AsBool());
        Assert.Equal(1, r["b_users"].AsInt32());
        Assert.True(r["shared"].AsBool());
        Assert.Equal((int)InputDeviceKind.Joypad, r["kind"].AsInt32());
        Assert.True(r["connected"].AsBool());
        runner.Dispose();
    }

    private static WindowInputRelay UserRelay(Window window)
        => window.GetChildren(includeInternal: true).OfType<WindowInputRelay>().SingleOrDefault(r => !r.IsQueuedForDeletion());
}
