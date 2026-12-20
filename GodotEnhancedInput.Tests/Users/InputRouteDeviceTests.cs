using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Phase 3, slice 2b (api-proposal.md §2.2 rules 5, 6, 7 and 10): devices coming and going, unclaimed devices and the
/// consumed join event, pointer regions on a shared window, and InputMap polling.
/// </summary>
[Collection("Godot")]
public sealed class InputRouteDeviceTests(EngineFixture fixture)
{
    private sealed record Seen(string What, InputEndReason? Reason = null);

    private static readonly EnhancedInputAction Jump = Make.Action("device_jump");

    // An SDL-style GUID (a common pad model), so identical pads without serials have a model to be matched by.
    private const string SameModel = "030000005e0400008e02000000007200";

    private static InputUser User(EnhancedInput host, InputRoute route, List<Seen> seen = null, params ActionBinding[] bindings)
    {
        var user = host.CreateUser(route);
        user.PushContext(Make.Context("game", bindings.Length > 0 ? bindings : new[] { Make.Bind(Jump, InputSource.ForJoyButton(JoyButton.A)) }));
        if (seen != null)
            user.On(Jump, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled,
                e => seen.Add(new Seen(e.Event.ToString(), e.Event is ActionEvents.Started ? null : e.EndReason)));
        return user;
    }

    private static InputEventJoypadButton PadA(int device, bool pressed) => new() { Device = device, ButtonIndex = JoyButton.A, Pressed = pressed };

    [Fact]
    public void RecipientsChangedDuringIntakeTakeEffectOnTheNextEvent()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-routing", "serial-routing", "Pad");
            var pad = host.GetJoypadDevice(0);
            var shared = InputRoute.ForDevices(pad).Shared();
            var first = User(host, shared);
            var closingEvents = new List<Seen>();
            var closing = User(host, shared, closingEvents);
            InputUser joined = null;
            first.State.Runtime.Raw.Observer = new IntakeObserver(() =>
            {
                if (joined != null) return;
                closing.Close();
                joined = User(host, shared);
            });

            host.FeedEvent(PadA(0, true));
            host.Tick(Rig.Dt);
            Assert.True(first.WasStarted(Jump));
            Assert.False(closing.IsOpen);
            Assert.Empty(closingEvents);
            Assert.NotNull(joined);
            Assert.False(joined.IsInputDown(Jump));

            first.Close();
            joined.SetRoute(InputRoute.ForDevices(pad));
            host.FeedEvent(PadA(0, false));
            host.FeedEvent(PadA(0, true));
            host.Tick(Rig.Dt);
            Assert.True(joined.WasStarted(Jump));
            Assert.Same(joined, Assert.Single(host.GetDeviceUsers(pad)));
        }
        finally { host.Free(); }
    }

    private sealed class IntakeObserver(Action onInput) : IRawInputObserver
    {
        public void OnChannelSet(in SourceKey key, Vector4 value, ulong usec) => onInput();
    }

    [Fact]
    public void APadGoingAndComingBack_RaisesDeviceLostAndRegained_AndAvailability()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-d0", "serial-d0", "Pad");
            var pad = host.GetJoypadDevice(0);
            var seen = new List<Seen>();
            var user = User(host, InputRoute.ForDevices(pad), seen);
            var events = new List<string>();
            user.DeviceLost += d => events.Add($"lost {d.Id}");
            user.DeviceRegained += d => events.Add($"regained {d.Id}");
            user.DevicesAvailableChanged += available => events.Add($"available {available}");
            Assert.True(user.HasDevices);
            host.FeedEvent(PadA(0, true));
            host.Tick(Rig.Dt);

            host.NotifyJoypadConnection(0, false);
            Assert.Equal(new[] { $"lost {pad.Id}", "available False" }, events);
            Assert.False(user.HasDevices);
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started"), new Seen("Canceled", InputEndReason.DeviceDisconnected) }, seen);

            events.Clear();
            host.NotifyJoypadConnection(3, true, "guid-d0", "serial-d0", "Pad");   // back, under another index
            Assert.Same(pad, host.GetJoypadDevice(3));
            Assert.Equal(new[] { $"regained {pad.Id}", "available True" }, events);
            host.FeedEvent(PadA(3, true));
            host.Tick(Rig.Dt);
            Assert.Equal(new Seen("Started"), seen[^1]);

            Assert.False(host.CreateUser(InputRoute.Manual()).HasDevices);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AReturningPadWithoutASerial_GoesBackToTheUserWhoLostOneFirst()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, SameModel, "", "Pad");
            host.NotifyJoypadConnection(1, true, SameModel, "", "Pad");
            var first = host.GetJoypadDevice(0);
            var second = host.GetJoypadDevice(1);
            var a = host.CreateUser(InputRoute.ForDevices(first));
            var b = host.CreateUser(InputRoute.ForDevices(second));
            var regained = new List<InputUser>();
            a.DeviceRegained += _ => regained.Add(a);
            b.DeviceRegained += _ => regained.Add(b);
            host.NotifyJoypadConnection(0, false);   // a's pad is lost first
            host.NotifyJoypadConnection(1, false);
            host.NotifyJoypadConnection(1, true, SameModel, "", "Pad");   // one comes back, at b's old index
            Assert.Equal(new[] { a }, regained);
            Assert.Same(first, host.GetJoypadDevice(1));
            Assert.Equal(new[] { a }, host.GetDeviceUsers(host.GetJoypadDevice(1)));
            Assert.False(b.HasDevices);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AnUnclaimedPad_RaisesUnclaimedDeviceUsed_AndItsJoiningPressReachesNoUser()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-u0", "serial-u0", "Pad");
            var pad = host.GetJoypadDevice(0);
            var joins = new List<(InputDeviceInfo Device, InputEvent Event)>();
            var seen = new List<Seen>();
            InputUser joined = null;
            host.UnclaimedDeviceUsed += (device, ev) =>
            {
                joins.Add((device, ev));
                joined ??= User(host, InputRoute.ForDevices(device), seen);
            };

            var press = PadA(0, true);
            host.FeedEvent(press, IntakeStage.Early);
            host.FeedEvent(press, IntakeStage.Unhandled);   // the same event, later in Godot's propagation
            host.Tick(Rig.Dt);
            Assert.Single(joins);
            Assert.Same(pad, joins[0].Device);
            Assert.Same(press, joins[0].Event);
            Assert.Empty(seen);                              // the joining press reached no user
            host.FeedEvent(PadA(0, false));
            host.FeedEvent(PadA(0, true));
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started") }, seen);
            Assert.Single(joins);                            // a claimed pad raises nothing

            // A stick pushed and held is one use; a pad that the handler does not take raises again on the next use.
            host.NotifyJoypadConnection(1, true, "guid-u1", "serial-u1", "Pad 2");
            joined = host.CreateUser(InputRoute.Manual());   // the handler takes nothing now
            foreach (var v in new[] { 0.7f, 0.9f, 0.8f }) host.FeedEvent(new InputEventJoypadMotion { Device = 1, Axis = JoyAxis.LeftX, AxisValue = v });
            Assert.Equal(2, joins.Count);
            host.FeedEvent(new InputEventJoypadMotion { Device = 1, Axis = JoyAxis.LeftX, AxisValue = 0f });
            host.FeedEvent(new InputEventJoypadMotion { Device = 1, Axis = JoyAxis.LeftX, AxisValue = -0.6f });
            Assert.Equal(3, joins.Count);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AHandlerMayFeedTheJoiningPress_Once()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-u2", "serial-u2", "Pad");
            var seen = new List<Seen>();
            host.UnclaimedDeviceUsed += (device, ev) => User(host, InputRoute.ForDevices(device), seen).Feed(ev);
            var press = PadA(0, true);
            host.FeedEvent(press, IntakeStage.Early);
            host.FeedEvent(press, IntakeStage.Unhandled);
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started") }, seen);
        }
        finally { host.Free(); }
    }

    private sealed class Knob : InputBackend
    {
        public override string Name => "knob_rig";
        public override void Attached() => AddDevice("knob", 0, "Knob", "knob-0");
        public void Turn(float value) => SetControl("knob", 0, "dial", value);
    }

    [Fact]
    public void AnUnclaimedBackendDevice_RaisesUnclaimedDeviceUsed_WithNoEvent()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var knob = new Knob();
            host.AddBackend(knob);
            var device = host.GetCustomDevice("knob", 0);
            var joins = new List<InputDeviceInfo>();
            var seen = new List<Seen>();
            host.UnclaimedDeviceUsed += (d, ev) =>
            {
                Assert.Null(ev);
                joins.Add(d);
                if (joins.Count == 1) User(host, InputRoute.ForDevices(d), seen, Make.Bind(Jump, InputSource.ForDeviceControl("knob", "dial")));
            };
            knob.Turn(1f);
            knob.Turn(0.9f);
            Assert.Equal(new[] { device }, joins);
            knob.Turn(0f);
            knob.Turn(1f);
            host.Tick(Rig.Dt);
            Assert.Single(joins);
            // The joining sample (1) reached no user; the ones after it did.
            Assert.Equal(new[] { new Seen("Started"), new Seen("Completed", InputEndReason.Released), new Seen("Started") }, seen);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void PointerRegions_SplitASharedWindow_AndAPressStaysWithItsUser()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var window = new Window { Size = new Vector2I(400, 200) };
        var left = new Control { Position = Vector2.Zero, Size = new Vector2(200, 200) };
        var right = new Control { Position = new Vector2(200, 0), Size = new Vector2(200, 200) };
        window.AddChild(left);
        window.AddChild(right);
        fixture.Tree.Root.AddChild(window);
        try
        {
            var click = Make.Bind(Jump, InputSource.ForMouseButton(MouseButton.Left));
            var leftSeen = new List<Seen>();
            var rightSeen = new List<Seen>();
            User(host, InputRoute.ForWindow(window).Shared().WithPointerRegion(left), leftSeen, click);
            var r = User(host, InputRoute.ForWindow(window).Shared().WithPointerRegion(right), rightSeen, click);
            Assert.Same(right, r.Route.PointerRegion);
            var relay = window.GetChildren(includeInternal: true).OfType<WindowInputRelay>().Single();
            void Mouse(InputEvent ev)
            {
                relay._Input(ev);
                relay._UnhandledInput(ev);
            }

            Mouse(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left, Position = new Vector2(50, 50) });
            Mouse(new InputEventMouseMotion { ButtonMask = MouseButtonMask.Left, Position = new Vector2(300, 50) });   // dragged over to the right
            Mouse(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = new Vector2(300, 50) });
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started"), new Seen("Completed", InputEndReason.Released) }, leftSeen);
            Assert.Empty(rightSeen);

            Mouse(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left, Position = new Vector2(300, 50) });
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started") }, rightSeen);
            Assert.Equal(2, leftSeen.Count);

            // A region out of the tree takes nothing: never the whole window. A press held in it ends as cut off, not
            // waiting for a release that will not reach its user.
            window.RemoveChild(right);
            Mouse(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = new Vector2(300, 50) });
            host.Tick(Rig.Dt);
            Mouse(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left, Position = new Vector2(50, 50) });
            host.Tick(Rig.Dt);
            Assert.Equal(new Seen("Started"), leftSeen[^1]);
            Assert.Equal(new[] { new Seen("Started"), new Seen("Canceled", InputEndReason.FocusLost) }, rightSeen);
            window.AddChild(right);

            Assert.Throws<ArgumentException>(() => InputRoute.ForDevices(DeviceFilter.AnyJoypad).WithPointerRegion(left));
        }
        finally { host.Free(); window.Free(); }
    }

    // A pressed pointer is captured per window: the same touch index pressed in two windows is two pointers, and
    // neither window's release or drag reaches the other's user.
    [Fact]
    public void PointerCapture_IsPerWindow_SoTheSameTouchIndexInTwoWindowsStaysApart()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var windowA = new Window { Size = new Vector2I(200, 200) };
        var windowB = new Window { Size = new Vector2I(200, 200) };
        var regionA = new Control { Size = new Vector2(100, 200) };   // the left half: a release can be outside it
        var regionB = new Control { Size = new Vector2(200, 200) };
        windowA.AddChild(regionA);
        windowB.AddChild(regionB);
        fixture.Tree.Root.AddChild(windowA);
        fixture.Tree.Root.AddChild(windowB);
        try
        {
            var touch = Make.Bind(Jump, InputSource.ForTouch(TouchChannel.Pressed, 0));
            var seenA = new List<Seen>();
            var seenB = new List<Seen>();
            User(host, InputRoute.ForWindow(windowA).WithPointerRegion(regionA), seenA, touch);   // host.Users[0]
            User(host, InputRoute.ForWindow(windowB).WithPointerRegion(regionB), seenB, touch);
            WindowInputRelay RelayOf(Window w) => w.GetChildren(includeInternal: true).OfType<WindowInputRelay>().Single();
            void Touch(Window w, bool pressed, float x) { var r = RelayOf(w); var e = new InputEventScreenTouch { Index = 0, Pressed = pressed, Position = new Vector2(x, 50) }; r._Input(e); r._UnhandledInput(e); }

            Touch(windowA, true, 50);
            Touch(windowB, true, 50);   // the same index, another window: captured apart
            Touch(windowB, false, 50);
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started") }, seenA);   // still held: B's release was B's
            Assert.Equal(new[] { new Seen("Started"), new Seen("Completed", InputEndReason.Released) }, seenB);
            Touch(windowA, false, 150);   // lifted outside A's region: still A's, as its press was
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started"), new Seen("Completed", InputEndReason.Released) }, seenA);

            // A closed user's captures are forgotten: no entry keeps its state reachable.
            int Captures() => ((System.Collections.ICollection)typeof(EnhancedInput)
                .GetField("_userPointerCapture", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(host)!).Count;
            Touch(windowA, true, 50);
            Assert.Equal(1, Captures());
            host.Users[0].Close();
            Assert.Equal(0, Captures());
        }
        finally { host.Free(); windowA.Free(); windowB.Free(); }
    }

    [Fact]
    public void InputMapPolling_IsTheMainHostsAndOneRoutesAtATime_AndLosingItIsACut()
    {
        var instance = EnhancedInput.Instance;
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var setInstance = typeof(EnhancedInput).GetProperty(nameof(EnhancedInput.Instance))!.GetSetMethod(nonPublic: true)!;
        const string polled = "device_polled";
        InputMap.AddAction(polled);
        try
        {
            var route = InputRoute.ForDevices(DeviceFilter.UnclaimedJoypads).WithInputMap();
            Assert.Throws<ArgumentException>(() => host.CreateUser(route));   // not the main host
            Assert.Throws<ArgumentException>(() => InputRoute.Manual().WithInputMap());
            setInstance.Invoke(null, new object[] { host });

            var seen = new List<Seen>();
            var user = User(host, route, seen, Make.Bind(Jump, InputSource.ForInputMapAction(polled)));
            Assert.True(user.State.Runtime.PollInputMap);
            var e = Assert.Throws<InputRouteConflictException>(() => host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyXR).WithInputMap()));
            Assert.Equal(InputRouteConflictReason.InputMapPolled, Assert.Single(e.Conflicts).Reason);

            Input.ActionPress(polled);
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started") }, seen);
            user.SetRoute(InputRoute.ForDevices(DeviceFilter.UnclaimedJoypads));
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started"), new Seen("Canceled", InputEndReason.DeviceReassigned) }, seen);
            Assert.False(user.State.Runtime.PollInputMap);
        }
        finally
        {
            Input.ActionRelease(polled);
            InputMap.EraseAction(polled);
            host.Free();
            setInstance.Invoke(null, new object[] { instance });
        }
    }

    [Fact]
    public void AFilterSelectedPad_IsLostAndRegainedToo_AndAWindowCountsWhileInTheTree()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var window = new Window();
        fixture.Tree.Root.AddChild(window);
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-f0", "serial-f0", "Pad");
            var pad = host.GetJoypadDevice(0);
            var any = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyJoypad));
            var events = new List<string>();
            any.DeviceLost += _ => events.Add("lost");
            any.DeviceRegained += _ => events.Add("regained");
            any.DevicesAvailableChanged += a => events.Add($"available {a}");
            host.NotifyJoypadConnection(0, false);
            host.NotifyJoypadConnection(0, true, "guid-f0", "serial-f0", "Pad");
            Assert.Equal(new[] { "lost", "available False", "regained", "available True" }, events);
            Assert.Same(pad, host.GetJoypadDevice(0));

            var windowed = host.CreateUser(InputRoute.ForWindow(window));
            var available = new List<bool>();
            windowed.DevicesAvailableChanged += a => available.Add(a);
            Assert.True(windowed.HasDevices);
            fixture.Tree.Root.RemoveChild(window);
            Assert.False(windowed.HasDevices);
            host.CreateUser(InputRoute.Manual());   // any later change re-checks: the window is still out of the tree
            Assert.False(windowed.HasDevices);
            fixture.Tree.Root.AddChild(window);
            Assert.True(windowed.HasDevices);
            Assert.Equal(new[] { false, true }, available);
        }
        finally { host.Free(); window.Free(); }
    }

    [Fact]
    public void AReassignmentOutsideATick_DropsTheInputQueuedForTheOldOwner()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-q0", "serial-q0", "Pad");
            var pad = host.GetJoypadDevice(0);
            var oldSeen = new List<Seen>();
            var newSeen = new List<Seen>();
            var from = User(host, InputRoute.ForDevices(pad), oldSeen);
            var to = User(host, InputRoute.ForDevices(DeviceFilter.UnclaimedJoypads), newSeen);
            host.FeedEvent(PadA(0, true));      // queued for `from`, not evaluated yet
            host.TransferDevice(pad, to);
            host.Tick(Rig.Dt);
            Assert.Empty(oldSeen);              // the stale press starts nothing for the old owner
            Assert.Empty(newSeen);              // and is not handed to the new one
            host.FeedEvent(PadA(0, false));
            host.FeedEvent(PadA(0, true));
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started") }, newSeen);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void APadIsUnclaimedAgain_WhenItsUserCloses()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-r0", "serial-r0", "Pad");
            var joins = 0;
            InputUser user = null;
            host.UnclaimedDeviceUsed += (device, _) => { joins++; user = host.CreateUser(InputRoute.ForDevices(device)); };
            host.FeedEvent(new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.TriggerRight, AxisValue = 1f });   // joins while pushed
            Assert.Equal(1, joins);
            user.Close();
            host.FeedEvent(new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.TriggerRight, AxisValue = 1f });   // still pushed: a new use
            Assert.Equal(2, joins);
        }
        finally { host.Free(); }
    }

    // Two users each claimed a pad of one model without a serial number, and both pads are missing: the first to come
    // back goes to the user who lost theirs first, and the game is asked (it may say the other user).
    [Fact]
    public void APadThatCouldBeEitherUsers_GoesToWhoLostTheirsFirst_AndCanBeGivenToTheOther()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, ReconnectWithoutSerial = ReconnectPolicy.Automatic };
        try
        {
            host.NotifyJoypadConnection(0, true, SameModel, "", "Pad");
            host.NotifyJoypadConnection(1, true, SameModel, "", "Pad");
            var padA = host.GetJoypadDevice(0);
            var padB = host.GetJoypadDevice(1);
            var seenA = new List<Seen>();
            var a = User(host, InputRoute.ForDevices(padA), seenA);
            var b = User(host, InputRoute.ForDevices(padB));
            var questions = new List<(InputDeviceInfo Device, Godot.Collections.Array<InputUser> Candidates, InputUser Chosen)>();
            host.JoypadReconnectAmbiguous += (device, candidates, chosen) => questions.Add((device, candidates, chosen));
            var lost = new List<string>();
            a.DeviceLost += d => lost.Add($"a {d.Id}");
            host.NotifyJoypadConnection(0, false);   // a's pad is lost first
            host.NotifyJoypadConnection(1, false);
            lost.Clear();

            host.NotifyJoypadConnection(3, true, SameModel, "", "Pad");
            var back = host.GetJoypadDevice(3);
            Assert.Same(padA, back);
            Assert.True(a.HasDevices);
            var question = Assert.Single(questions);
            using var retainedCandidates = (Godot.Collections.Array)question.Candidates;
            Assert.Same(padA, question.Device);
            Assert.Equal(new[] { a, b }, question.Candidates);
            Assert.Same(a, question.Chosen);
            Assert.Equal(new[] { a, b }, host.GetReconnectCandidates(back));
            Assert.False(host.IsJoypadReconnectPending(back));

            // It was b's: the pad becomes b's record, and a misses its pad again (a physical loss for a).
            host.FeedEvent(PadA(3, true));
            host.Tick(Rig.Dt);
            Assert.True(host.ResolveJoypadReconnect(back, b));
            Assert.Same(padB, host.GetJoypadDevice(3));
            Assert.True(b.HasDevices);
            Assert.False(a.HasDevices);
            Assert.Equal(new[] { $"a {padA.Id}" }, lost);
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started"), new Seen("Canceled", InputEndReason.DeviceDisconnected) }, seenA);
            Assert.False(host.ResolveJoypadReconnect(padB, host.CreateUser(InputRoute.Manual())), "not a candidate");
        }
        finally { host.Free(); }
    }

    // With ReconnectPolicy.Ask the pad waits for the game: its input reaches nobody until the game says whose it is.
    [Fact]
    public void WithAsk_APadWaits_ThenGoesToTheUserTheGameNames()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, ReconnectWithoutSerial = ReconnectPolicy.Ask };
        try
        {
            host.NotifyJoypadConnection(0, true, SameModel, "", "Pad");
            var pad = host.GetJoypadDevice(0);
            var seen = new List<Seen>();
            var user = User(host, InputRoute.ForDevices(pad), seen);
            InputUser chosen = user;
            host.JoypadReconnectAmbiguous += (_, _, c) => chosen = c;
            host.NotifyJoypadConnection(0, false);

            host.NotifyJoypadConnection(2, true, SameModel, "", "Pad");
            var arriving = host.GetJoypadDevice(2);
            Assert.NotSame(pad, arriving);
            Assert.Null(chosen);
            Assert.True(host.IsJoypadReconnectPending(arriving));
            Assert.False(user.HasDevices);
            host.FeedEvent(PadA(2, true));
            host.Tick(Rig.Dt);
            Assert.Empty(seen);   // nobody's yet

            Assert.True(host.ResolveJoypadReconnect(arriving, user));
            Assert.Same(pad, host.GetJoypadDevice(2));
            Assert.True(user.HasDevices);
            Assert.DoesNotContain(arriving, host.Devices);   // the stand-in record is gone
            host.FeedEvent(PadA(2, false));
            host.FeedEvent(PadA(2, true));
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started") }, seen);
        }
        finally { host.Free(); }
    }

    private const string ScriptSource = """
        extends RefCounted
        var joined := 0
        func run(host, window: Window, region: Control) -> Dictionary:
            host.UnclaimedDeviceUsed.connect(_on_unclaimed)
            var out := {}
            var route = host.window_route(window).shared().with_pointer_region(region)
            out["region"] = route.get_pointer_region() == region
            out["polls"] = route.polls_input_map()
            out["map_route"] = host.window_route(window).with_input_map().polls_input_map()
            var user = host.create_user(route, null)
            out["has"] = user.has_devices()
            out["manual_has"] = host.create_user(host.manual_route(), null).has_devices()
            return out
        func finish(host) -> int:
            host.UnclaimedDeviceUsed.disconnect(_on_unclaimed)
            return joined
        func _on_unclaimed(_device, _event) -> void:
            joined += 1
        """;

    [Fact]
    public void GDScript_SeesRegionsInputMapAvailabilityAndUnclaimedDevices()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var window = new Window();
        var region = new Control();
        window.AddChild(region);
        fixture.Tree.Root.AddChild(window);
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-g0", "serial-g0", "Pad");
            var script = new GDScript { SourceCode = ScriptSource };
            Assert.Equal(Error.Ok, script.Reload());
            var runner = new RefCounted();
            runner.SetScript(script);
            var r = runner.Call("run", host, window, region).AsGodotDictionary();
            host.FeedEvent(PadA(0, true));   // GDScript's feed_event comes with the host facade's user forms
            Assert.Equal(1, runner.Call("finish", host).AsInt32());
            Assert.True(r["region"].AsBool());
            Assert.False(r["polls"].AsBool());
            Assert.True(r["map_route"].AsBool());
            Assert.True(r["has"].AsBool());
            Assert.False(r["manual_has"].AsBool());
            runner.Dispose();
        }
        finally { host.Free(); window.Free(); }
    }

    // A host that stops being the main host stops polling the InputMap: what a polling route held is cut off, and a
    // new Godot action press reaches no one; made the main host again, the route polls again.
    [Fact]
    public void AHostDemotedFromMain_StopsPollingTheInputMap()
    {
        var instance = EnhancedInput.Instance;
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var setInstance = typeof(EnhancedInput).GetProperty(nameof(EnhancedInput.Instance))!.GetSetMethod(nonPublic: true)!;
        const string polled = "demoted_polled";
        InputMap.AddAction(polled);
        try
        {
            setInstance.Invoke(null, new object[] { host });
            var seen = new List<Seen>();
            var user = User(host, InputRoute.ForDevices(DeviceFilter.UnclaimedJoypads).WithInputMap(), seen, Make.Bind(Jump, InputSource.ForInputMapAction(polled)));
            Input.ActionPress(polled);
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started") }, seen);

            host.IsMainHost = false;
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started"), new Seen("Canceled", InputEndReason.DeviceReassigned) }, seen);
            Assert.True(user.Route.PollsInputMap, "the route is kept");
            Input.ActionRelease(polled);
            Input.ActionPress(polled);
            host.Tick(Rig.Dt);
            Assert.Equal(2, seen.Count);   // a new press reaches no one

            host.IsMainHost = true;
            Input.ActionRelease(polled);
            host.Tick(Rig.Dt);
            Input.ActionPress(polled);
            host.Tick(Rig.Dt);
            Assert.Equal(new Seen("Started"), seen[^1]);
        }
        finally
        {
            Input.ActionRelease(polled);
            InputMap.EraseAction(polled);
            host.Free();
            setInstance.Invoke(null, new object[] { instance });
        }
    }

    // A window leaving the tree forgets its held pointers: back in the tree, its first press goes by region again.
    [Fact]
    public void AWindowLeavingTheTree_ForgetsItsPointerCaptures()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var window = new Window { Size = new Vector2I(400, 200) };
        var left = new Control { Position = Vector2.Zero, Size = new Vector2(200, 200) };
        var right = new Control { Position = new Vector2(200, 0), Size = new Vector2(200, 200) };
        window.AddChild(left);
        window.AddChild(right);
        fixture.Tree.Root.AddChild(window);
        try
        {
            var click = Make.Bind(Jump, InputSource.ForMouseButton(MouseButton.Left));
            var leftSeen = new List<Seen>();
            var rightSeen = new List<Seen>();
            User(host, InputRoute.ForWindow(window).Shared().WithPointerRegion(left), leftSeen, click);
            User(host, InputRoute.ForWindow(window).Shared().WithPointerRegion(right), rightSeen, click);
            var relay = window.GetChildren(includeInternal: true).OfType<WindowInputRelay>().Single();
            void Mouse(InputEvent ev) { relay._Input(ev); relay._UnhandledInput(ev); }

            Mouse(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left, Position = new Vector2(50, 50) });
            host.Tick(Rig.Dt);
            fixture.Tree.Root.RemoveChild(window);   // the press is never released: the window took it away
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started"), new Seen("Canceled", InputEndReason.FocusLost) }, leftSeen);
            fixture.Tree.Root.AddChild(window);

            Mouse(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left, Position = new Vector2(300, 50) });
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started") }, rightSeen);   // not held back by the left user's old press
            Assert.Equal(2, leftSeen.Count);
        }
        finally { host.Free(); window.Free(); }
    }
}
