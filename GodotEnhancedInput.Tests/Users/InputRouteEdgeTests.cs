using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Phase 3, slice 2: the edges of routing (api-proposal.md §2.2): windows other than the host's own, backend devices,
/// re-entrant route changes, teardown, and the signal rule that keeps script handlers off the .NET finalizer.
/// </summary>
[Collection("Godot")]
public sealed class InputRouteEdgeTests(EngineFixture fixture)
{
    private sealed record Seen(string What, InputEndReason? Reason = null);

    private static readonly EnhancedInputAction Jump = Make.Action("edge_jump");

    private static InputUser User(EnhancedInput host, InputRoute route, List<Seen> seen = null, params ActionBinding[] bindings)
    {
        var user = host.CreateUser(route);
        user.PushContext(Make.Context("game", bindings.Length > 0 ? bindings
            : new[] { Make.Bind(Jump, Key.Space), Make.Bind(Jump, InputSource.ForJoyButton(JoyButton.A)), Make.Bind(Jump, InputSource.ForInputMapAction("edge_action")) }));
        if (seen != null)
            user.On(Jump, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled,
                e => seen.Add(new Seen(e.Event.ToString(), e.Event is ActionEvents.Started ? null : e.EndReason)));
        return user;
    }

    private static WindowInputRelay UserRelay(Window window)
        => window.GetChildren(includeInternal: true).OfType<WindowInputRelay>().SingleOrDefault(r => r.UsersOnly && !r.IsQueuedForDeletion());

    private static void Through(WindowInputRelay relay, InputEvent @event)
    {
        relay._Input(@event);
        relay._UnhandledInput(@event);
    }

    private static InputEventJoypadButton PadA(int device, bool pressed) => new() { Device = device, ButtonIndex = JoyButton.A, Pressed = pressed };

    [Fact]
    public void ARelayHandsUsersOnlyItsWindowsEvents_NeverAPadTwice()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var window = new Window();
        fixture.Tree.Root.AddChild(window);
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-e0", "serial-e0", "Pad");
            int presses = 0;
            var padUser = User(host, InputRoute.ForDevices(host.GetJoypadDevice(0)));
            padUser.On(Jump, ActionEvents.Started, _ => presses++);
            var windowUser = User(host, InputRoute.ForWindow(window));

            // Godot gives a pad event to every window: through the users-only relay it reaches nobody.
            Through(UserRelay(window), PadA(0, true));
            host.Tick(Rig.Dt);
            Assert.Equal(0, presses);
            host.FeedEvent(PadA(0, true));
            host.Tick(Rig.Dt);
            Assert.Equal(1, presses);

            // A window attached for players too: its relay hands users the window's events, once.
            host.AttachWindow(window);
            int windowPresses = 0;
            windowUser.On(Jump, ActionEvents.Started, _ => windowPresses++);
            using var space = Rig.KeyEvent(Key.Space, true);
            foreach (var relay in window.GetChildren(includeInternal: true).OfType<WindowInputRelay>()) Through(relay, space);
            host.FeedEvent(PadA(0, false));
            foreach (var relay in window.GetChildren(includeInternal: true).OfType<WindowInputRelay>()) Through(relay, PadA(0, true));
            host.Tick(Rig.Dt);
            Assert.Equal(1, windowPresses);
            Assert.Equal(1, presses);   // the pad press through the players' relay did not reach the pad's user
        }
        finally { host.Free(); window.Free(); }
    }

    [Fact]
    public void TheHostsOwnWindow_IsRoutedWithoutARelay()
    {
        // A host entering the tree takes EnhancedInput.Instance from the project's autoload (IsMainHost, api-proposal
        // §2.1, is not built yet), so the test gives it back.
        var instance = EnhancedInput.Instance;
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        fixture.Tree.Root.AddChild(host);
        try
        {
            var root = fixture.Tree.Root;
            var seen = new List<Seen>();
            User(host, InputRoute.ForWindow(root), seen);
            Assert.Null(UserRelay(root));
            using var space = Rig.KeyEvent(Key.Space, true);
            host.FeedEvent(space, IntakeStage.Direct);
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started") }, seen);
        }
        finally
        {
            fixture.Tree.Root.RemoveChild(host);
            host.Free();
            typeof(EnhancedInput).GetProperty(nameof(EnhancedInput.Instance))!.GetSetMethod(nonPublic: true)!.Invoke(null, new object[] { instance });
        }
    }

    [Fact]
    public void LosingAWindow_CutsItsKeysAndItsActionEvents_AndLeavingTheTreeCutsWithFocusLost()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var window = new Window();
        fixture.Tree.Root.AddChild(window);
        try
        {
            var seen = new List<Seen>();
            var user = User(host, InputRoute.ForWindow(window), seen);
            var action = new InputEventAction { Action = "edge_action", Pressed = true, Strength = 1f };
            Through(UserRelay(window), action);
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started") }, seen);
            fixture.Tree.Root.RemoveChild(window);
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started"), new Seen("Canceled", InputEndReason.FocusLost) }, seen);
            Assert.Same(window, user.Route.Window);   // the claim stays

            fixture.Tree.Root.AddChild(window);
            seen.Clear();
            using var space = Rig.KeyEvent(Key.Space, true);
            Through(UserRelay(window), space);
            host.Tick(Rig.Dt);
            user.SetRoute(InputRoute.Manual());
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started"), new Seen("Canceled", InputEndReason.DeviceReassigned) }, seen);
        }
        finally { host.Free(); window.Free(); }
    }

    [Fact]
    public void FreeingTheHost_RemovesItsUserRelays_AndDisconnectsTreeExiting()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var window = new Window();
        fixture.Tree.Root.AddChild(window);
        try
        {
            int baseline = window.GetSignalConnectionList(Node.SignalName.TreeExiting).Count;
            var user = host.CreateUser(InputRoute.ForWindow(window));
            Assert.Equal(baseline + 1, window.GetSignalConnectionList(Node.SignalName.TreeExiting).Count);
            user.SetRoute(InputRoute.Manual());
            Assert.Equal(baseline, window.GetSignalConnectionList(Node.SignalName.TreeExiting).Count);
            host.CreateUser(InputRoute.ForWindow(window).Shared());
            host.Free();
            Assert.Equal(baseline, window.GetSignalConnectionList(Node.SignalName.TreeExiting).Count);
            Assert.Null(UserRelay(window));
        }
        finally { window.Free(); }
    }

    private const string ChildSource = """
        extends Node
        var host
        var user
        func _ready() -> void:
            user = host.create_user(host.window_route(get_parent()), null)
        """;

    [Fact]
    public void AWindowRouteMadeInAChildsReady_GetsItsRelayOnceTheWindowIsDone()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var window = new Window();
        var child = new Node();
        var script = new GDScript { SourceCode = ChildSource };
        Assert.Equal(Error.Ok, script.Reload());
        child.SetScript(script);
        child.Set("host", host);
        window.AddChild(child);
        try
        {
            fixture.Tree.Root.AddChild(window);   // the child's _ready runs while the window sets up its children
            fixture.Frame(Rig.Dt);                 // deferred calls run
            var user = child.Get("user").As<InputUser>();
            Assert.NotNull(user);
            var relay = UserRelay(window);
            Assert.NotNull(relay);
            Assert.Same(window, relay.GetParent());
        }
        finally { host.Free(); window.Free(); }
    }

    private sealed class Rig3 : InputBackend
    {
        public override string Name => "edge_rig";
        public override void Attached()
        {
            AddDevice(XRInputBackend.DeviceType, 0, "Left hand", "edge-xr-left");
            AddDevice("wheel", 0, "Wheel", "edge-wheel");
        }
        public void Trigger(string type, float value) => SetControl(type, 0, "trigger", value);
        public void Remove(string type) => RemoveDevice(type, 0);
    }

    [Fact]
    public void BackendDevices_AreRoutedByClaimAndFilter_AndCutWhenTheyGo()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var rig = new Rig3();
            host.AddBackend(rig);
            var xr = host.GetCustomDevice(XRInputBackend.DeviceType, 0);
            var wheel = host.GetCustomDevice("wheel", 0);
            var xrSeen = new List<Seen>();
            var anyXr = User(host, InputRoute.ForDevices(DeviceFilter.AnyXR), xrSeen, Make.Bind(Jump, InputSource.ForDeviceControl(XRInputBackend.DeviceType, "trigger")));
            var e = Assert.Throws<InputRouteConflictException>(() => host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice)));
            Assert.Equal(InputRouteConflictReason.FiltersOverlap, Assert.Single(e.Conflicts).Reason);
            var wheelSeen = new List<Seen>();
            var wheelUser = User(host, InputRoute.ForDevices(wheel), wheelSeen, Make.Bind(Jump, InputSource.ForDeviceControl("wheel", "trigger")));
            Assert.Equal(new[] { anyXr }, host.GetDeviceUsers(xr));
            Assert.Equal(new[] { wheelUser }, host.GetDeviceUsers(wheel));

            rig.Trigger(XRInputBackend.DeviceType, 1f);
            rig.Trigger("wheel", 1f);
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started") }, xrSeen);
            Assert.Equal(new[] { new Seen("Started") }, wheelSeen);

            rig.Remove(XRInputBackend.DeviceType);
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started"), new Seen("Canceled", InputEndReason.DeviceDisconnected) }, xrSeen);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AnExclusiveRoute_OnASharedClaim_IsNotShared()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-e1", "serial-e1", "Pad");
            var pad = host.GetJoypadDevice(0);
            var holder = host.CreateUser(InputRoute.ForDevices(pad).Shared());
            var e = Assert.Throws<InputRouteConflictException>(() => host.CreateUser(InputRoute.ForDevices(pad)));
            var conflict = Assert.Single(e.Conflicts);
            Assert.Equal(InputRouteConflictReason.NotShared, conflict.Reason);
            Assert.Same(holder, conflict.Holder);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ARouteChangedHandlerThatReRoutes_LeavesTheLastRouteAnnounced_AndACallbackCanCreateUsers()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-e2", "serial-e2", "Pad 0");
            host.NotifyJoypadConnection(1, true, "guid-e3", "serial-e3", "Pad 1");
            var pad0 = host.GetJoypadDevice(0);
            var pad1 = host.GetJoypadDevice(1);
            var a = host.CreateUser(InputRoute.ForDevices(pad0));
            var b = host.CreateUser(InputRoute.ForDevices(pad1));
            var announcedForB = new List<InputRoute>();
            b.RouteChanged += r => announcedForB.Add(r);
            var later = InputRoute.ForDevices(pad1).Shared();
            a.RouteChanged += _ => { if (!b.Route.IsShared) b.SetRoute(later); };
            host.TransferDevice(pad0, b);   // changes a and b in one commit; a's handler re-routes b first
            Assert.Same(later, b.Route);
            Assert.Equal(new[] { later }, announcedForB);   // the stale route of the outer commit is not announced

            // From an action callback: a new user is created at once, and a second claim on the same pad throws.
            var c = User(host, InputRoute.ForDevices(DeviceFilter.UnclaimedJoypads));
            host.NotifyJoypadConnection(2, true, "guid-e4", "serial-e4", "Pad 2");
            var pad2 = host.GetJoypadDevice(2);
            InputUser made = null;
            bool second = false;
            c.On(Jump, ActionEvents.Started, _ =>
            {
                made = host.CreateUser(InputRoute.ForDevices(pad2));
                try { host.CreateUser(InputRoute.ForDevices(pad2)); }
                catch (InputRouteConflictException) { second = true; }
            });
            host.FeedEvent(PadA(2, true));
            host.Tick(Rig.Dt);
            Assert.NotNull(made);
            Assert.True(second);
            Assert.Equal(new[] { made }, host.GetDeviceUsers(pad2));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void EveryUserSignal_HasItsConnectionsEndedOnClose()
    {
        var declared = typeof(InputUser).GetNestedTypes(BindingFlags.Public)
            .Where(t => t.IsSubclassOf(typeof(Delegate)) && t.Name.EndsWith("EventHandler", StringComparison.Ordinal))
            .Select(t => t.Name[..^"EventHandler".Length]).Order().ToArray();
        Assert.Equal(declared, EnhancedInput.UserSignals.Select(s => s.ToString()).Order().ToArray());
    }

    private const string LambdaSource = """
        extends RefCounted
        var changed := 0
        func run(host) -> int:
            var user = host.create_user(host.manual_route(), null)
            user.RouteChanged.connect(func(_route) -> void: changed += 1)   # uses self
            user.set_route(host.device_route("unclaimed_joypads"))
            user.close()
            return changed
        """;

    // As for Closed (see InputUserLifecycleTests): a regression shows as a crashed run (exit 127 after the run).
    [Fact]
    public void GDScript_ALambdaOnRouteChanged_IsReleasedWhenTheUserCloses()
    {
        for (int i = 0; i < 20; i++)
        {
            var host = new EnhancedInput { TickMode = TickMode.Manual };
            try
            {
                var script = new GDScript { SourceCode = LambdaSource };
                Assert.Equal(Error.Ok, script.Reload());
                var runner = new RefCounted();
                runner.SetScript(script);
                Assert.Equal(1, runner.Call("run", host).AsInt32());
                runner.Dispose();
            }
            finally { host.Free(); }
        }
    }

    // Rule 8 (api-proposal.md §2.2) at its finest grain: a Hold completes while time passes before a later event of the
    // same frame (the first part of an evaluation step), and its callback transfers the pad. That event was already
    // taken from the queue for this step: it belongs to the step in progress, so the old owner evaluates it. The cut of
    // what the old owner held comes when the step ends, and the new owner receives the pad from the next step on.
    [Fact]
    public void ATransferFromACallbackWhileTimePasses_CommitsAfterTheEventOfThatStep()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "Pad 0");
            host.NotifyJoypadConnection(1, true, "guid-1", "serial-1", "Pad 1");
            var pad0 = host.GetJoypadDevice(0);
            var pad1 = host.GetJoypadDevice(1);
            var hold = Make.Action("hold");
            var other = Make.Action("other");
            var a = host.CreateUser(InputRoute.ForDevices(pad0), new InputUserOptions { Name = "a" });
            var b = host.CreateUser(InputRoute.ForDevices(pad1), new InputUserOptions { Name = "b" });
            a.PushContext(Make.Context("a", Make.Bind(hold, InputSource.ForJoyButton(JoyButton.A), new HoldTrigger { HoldSeconds = 0.3f }),
                Make.Bind(other, InputSource.ForJoyButton(JoyButton.B))));
            b.PushContext(Make.Context("b", Make.Bind(other, InputSource.ForJoyButton(JoyButton.B))));
            ulong now = 1_000_000;
            foreach (var user in new[] { a, b })
            {
                user.State.Runtime.Clock = () => now;
                user.State.Runtime.UseEventTimes = true;
            }
            host.Tick(Rig.Dt);   // the first frame starts the clocks

            var seen = new List<string>();
            a.On(hold, ActionEvents.Triggered | ActionEvents.Completed | ActionEvents.Canceled, e => seen.Add($"a hold {e.Event} {e.EndReason}"));
            a.On(other, ActionEvents.Started, e => seen.Add($"a other {e.Event}"));
            b.On(other, ActionEvents.Started, e => seen.Add($"b other {e.Event}"));
            bool moved = false;
            a.On(hold, ActionEvents.Triggered, _ =>
            {
                if (moved) return;
                moved = true;
                host.TransferDevice(pad0, b);
                seen.Add("transfer");
                // An event of the pad fed from the same callback is routed by the claims as they are now: b's. Only
                // what a held is cut when the step ends; the step in progress stays a's.
                host.FeedEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.B, Pressed = true });
            });

            // A 2 fps frame: A pressed 50 ms in, released 400 ms later: the 0.3 s hold completes while time passes before
            // the release, in the first part of the release's step.
            now += 50_000; host.FeedEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = true });
            now += 400_000; host.FeedEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = false });
            now += 50_000; host.Tick(0.5);
            Assert.Equal(new[]
            {
                "a hold Triggered ", "transfer",                      // while time passed before the release
                "a hold Completed Released",                          // the release: the step in progress, still a's
                "b other Started",                                    // the press fed from the callback: b's
            }, seen);
            Assert.Contains(pad0, b.Route.Devices);

            seen.Clear();
            now += 10_000; host.FeedEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.B, Pressed = false });
            now += 10_000; host.FeedEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.B, Pressed = true });
            now += 10_000; host.Tick(Rig.Dt);
            Assert.Contains("b other Started", seen);                // the pad stays b's
            Assert.DoesNotContain(seen, x => x.StartsWith("a "));
        }
        finally { host.Free(); }
    }
}
