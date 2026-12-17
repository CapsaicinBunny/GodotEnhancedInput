using System.Runtime.CompilerServices;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Phase 3, slice 1: a user's identity and lifecycle (api-proposal.md §2.1, §2.3). Users are made by a host, identified
/// by world, slot and generation, and end through Open → Closing → Closed: held input is cut off (never released)
/// before Closed is raised, and nothing a handler does while closing reopens, re-closes or changes the user.
/// </summary>
[Collection("Godot")]
public sealed class InputUserLifecycleTests
{
    private sealed record Seen(string What, InputEndReason? Reason = null);

    private static (EnhancedInput Host, EnhancedInputAction Jump) Host()
        => (new EnhancedInput { TickMode = TickMode.Manual }, Make.Action("jump"));

    // A user holding Space on Jump, with every Jump event recorded.
    private static InputUser HoldingJump(EnhancedInput host, EnhancedInputAction jump, List<Seen> seen)
    {
        var user = host.CreateUser(InputRoute.Manual());
        user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
        user.On(jump, ActionEvents.Started | ActionEvents.Triggered | ActionEvents.Completed | ActionEvents.Canceled,
            e => seen.Add(new Seen(e.Event.ToString(), e.Event is ActionEvents.Completed or ActionEvents.Canceled ? e.EndReason : null)));
        user.Feed(Rig.KeyEvent(Key.Space, true));
        host.Tick(Rig.Dt);
        return user;
    }

    [Fact]
    public void CreateUser_GivesAnOpenUser_ListedInCreationOrder()
    {
        var (host, _) = Host();
        try
        {
            var created = new List<InputUser>();
            host.UserCreated += u => created.Add(u);
            var a = host.CreateUser(InputRoute.Manual());
            var b = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Name = "p2" });

            Assert.True(a.IsOpen);
            Assert.Same(host, a.Host);
            Assert.True(a.Route.IsManual);
            Assert.Equal(a.Id.ToString(), a.Name);
            Assert.Equal("p2", b.Name);
            Assert.Equal(new[] { a, b }, host.Users);
            Assert.Equal(new[] { a, b }, created);
            Assert.Same(a, host.GetUser(a.Id));
            Assert.NotEqual(a.Id, b.Id);
            Assert.Throws<ArgumentNullException>(() => host.CreateUser(null));
            Assert.Throws<ArgumentException>(() => host.CreateUser(new InputRoute()));   // an unbuilt route
            Assert.False(a.State.Runtime.MirrorsToInputMap, "a user presses Godot's InputMap actions only when its options ask");
            Assert.Contains("users: 2", host.DescribeState());
            Assert.Contains("User p2", host.DescribeState());
        }
        finally { host.Free(); }
    }

    [Fact]
    public void HostUserSignals_ReleaseTheirNativeReferenceBeforeReturning()
    {
        var (host, _) = Host();
        try
        {
            InputUser payload = null;
            host.UserCreated += user => payload = user;
            host.UserClosed += user => payload = user;

            // A pending GC must not make the old, finalizer-owned argument pass this test.
            Assert.True(GC.TryStartNoGCRegion(16 * 1024 * 1024));
            try
            {
                var user = host.CreateUser(InputRoute.Manual());
                Assert.Same(user, payload);
                Assert.Equal(1, user.GetReferenceCount());

                payload = null;
                user.Close();
                Assert.Same(user, payload);
                Assert.Equal(1, user.GetReferenceCount());
            }
            finally { GC.EndNoGCRegion(); }
        }
        finally { host.Free(); }
    }

    [Fact]
    public void LiveAndRecreatedHandles_DeliverTheSameOrderedActionSignalsToBothListeners()
    {
        var (host, jump) = Host();
        try
        {
            var retired = host.CreateUser(InputRoute.Manual());
            var id = retired.Id;
            int retiredCallbacks = 0;
            retired.ActionStarted += _ => retiredCallbacks++;
            retired.Dispose();
            var user = host.GetUser(id);
            Assert.NotSame(retired, user);
            Assert.Same(user, host.GetUser(id));

            var other = host.CreateUser(InputRoute.Manual());
            var charge = Make.Action("charge");
            using var userContext = user.PushContext(Make.Context("charge", Make.Bind(charge, Key.C,
                new HoldTrigger { HoldSeconds = 0.05f })));
            using var otherContext = other.PushContext(Make.Context("jump", Make.Bind(jump, Key.Space)));
            var expected = new List<(ActionEvents, EnhancedInputAction)>();
            var userSignals = new ActionSignalLog(user);
            var otherSignals = new ActionSignalLog(other);
            user.State.Runtime.ActionEventRaised += e => expected.Add((e.Event, e.Action));

            user.Feed(Rig.KeyEvent(Key.C, true));
            host.Tick(0.01);
            host.Tick(0.02);
            host.Tick(0.05);
            user.Feed(Rig.KeyEvent(Key.C, false));
            host.Tick(0.01);

            // A close requested by a typed handler ends this action and leaves the other user's dispatch live.
            user.ActionOngoing += _ => user.Close();
            user.Feed(Rig.KeyEvent(Key.C, true));
            other.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(0.01);
            host.Tick(0.02);

            Assert.False(user.IsOpen);
            Assert.Equal(0, retiredCallbacks);
            Assert.Contains((ActionEvents.Started, charge), expected);
            Assert.Contains((ActionEvents.Ongoing, charge), expected);
            Assert.Contains((ActionEvents.Triggered, charge), expected);
            Assert.Contains((ActionEvents.Completed, charge), expected);
            Assert.Contains((ActionEvents.Canceled, charge), expected);
            Assert.Equal((ActionEvents.Canceled, charge), expected[^1]);
            Assert.Equal(expected, userSignals.Typed);
            Assert.Equal(expected, userSignals.Direct);
            int closedCount = expected.Count;

            var previouslyOpen = ReleaseApplicationHandle(host);
            LifecycleBoundsTests.Collect();
            CloseRetainedView(host, previouslyOpen);
            LifecycleBoundsTests.Collect();
            Assert.False(previouslyOpen.Handle.IsAlive);
            other.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(Rig.Dt);
            Assert.Contains((ActionEvents.Started, jump), otherSignals.Typed);
            Assert.Contains((ActionEvents.Completed, jump), otherSignals.Typed);
            Assert.Equal(otherSignals.Direct, otherSignals.Typed);
            Assert.Equal(closedCount, userSignals.Typed.Count);
            Assert.Equal(closedCount, userSignals.Direct.Count);
        }
        finally { host.Free(); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (InputUserId Id, WeakReference Handle) ReleaseApplicationHandle(EnhancedInput host)
    {
        var user = host.CreateUser(InputRoute.Manual());
        return (user.Id, new WeakReference(user));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CloseRetainedView(EnhancedInput host, (InputUserId Id, WeakReference Handle) prior)
    {
        var current = host.GetUser(prior.Id);
        Assert.NotNull(current);
        Assert.Same(prior.Handle.Target, current);
        current.Close();
    }

    [Fact]
    public void DeviceAndContextNotifications_ReachBothListenersOnALiveHandle()
    {
        var (host, jump) = Host();
        try
        {
            host.NotifyJoypadConnection(1, true, "signal-pad", "signal-serial", "Signal Pad");
            var pad = host.GetJoypadDevice(1);
            var user = host.CreateUser(InputRoute.ForDevices(pad));
            var typed = new List<(string Name, object Argument)>();
            var direct = new List<(string Name, object Argument)>();
            user.ContextsChanged += () => typed.Add(("context", null));
            user.DeviceLost += d => typed.Add(("lost", d));
            user.DeviceRegained += d => typed.Add(("regained", d));
            user.DevicesAvailableChanged += available => typed.Add(("available", available));
            user.Connect(InputUser.SignalName.ContextsChanged, Callable.From(() => direct.Add(("context", null))));
            user.Connect(InputUser.SignalName.DeviceLost, Callable.From<InputDeviceInfo>(d => direct.Add(("lost", d))));
            user.Connect(InputUser.SignalName.DeviceRegained, Callable.From<InputDeviceInfo>(d => direct.Add(("regained", d))));
            user.Connect(InputUser.SignalName.DevicesAvailableChanged, Callable.From<bool>(available => direct.Add(("available", available))));

            using var context = user.PushContext(Make.Context("game", Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A))));
            host.NotifyJoypadConnection(1, false);
            host.NotifyJoypadConnection(2, true, "signal-pad", "signal-serial", "Signal Pad");

            Assert.Equal(new (string, object)[] { ("context", null), ("lost", pad), ("available", false), ("regained", pad), ("available", true) }, typed);
            Assert.Equal(typed, direct);
        }
        finally { host.Free(); }
    }

    private sealed class ActionSignalLog
    {
        public List<(ActionEvents, EnhancedInputAction)> Typed { get; } = new();
        public List<(ActionEvents, EnhancedInputAction)> Direct { get; } = new();

        public ActionSignalLog(InputUser user)
        {
            user.ActionStarted += a => Typed.Add((ActionEvents.Started, a));
            user.ActionOngoing += a => Typed.Add((ActionEvents.Ongoing, a));
            user.ActionTriggered += a => Typed.Add((ActionEvents.Triggered, a));
            user.ActionCompleted += a => Typed.Add((ActionEvents.Completed, a));
            user.ActionCanceled += a => Typed.Add((ActionEvents.Canceled, a));
            Connect(InputUser.SignalName.ActionStarted, ActionEvents.Started);
            Connect(InputUser.SignalName.ActionOngoing, ActionEvents.Ongoing);
            Connect(InputUser.SignalName.ActionTriggered, ActionEvents.Triggered);
            Connect(InputUser.SignalName.ActionCompleted, ActionEvents.Completed);
            Connect(InputUser.SignalName.ActionCanceled, ActionEvents.Canceled);

            void Connect(StringName signal, ActionEvents flag)
                => user.Connect(signal, Callable.From<EnhancedInputAction>(a => Direct.Add((flag, a))));
        }
    }

    [Fact]
    public void Ids_NeverMatchAcrossHosts_OrAcrossUsersOfOneSlot()
    {
        var (first, _) = Host();
        var (second, _) = Host();
        try
        {
            var a = first.CreateUser(InputRoute.Manual());
            var b = second.CreateUser(InputRoute.Manual());
            Assert.Equal(a.Id.Slot, b.Id.Slot);
            Assert.Equal(a.Id.Generation, b.Id.Generation);
            Assert.NotEqual(a.Id, b.Id);                    // the world tells them apart
            Assert.Null(first.GetUser(b.Id));

            var old = a.Id;
            a.Close();
            var c = first.CreateUser(InputRoute.Manual());
            Assert.Equal(old.Slot, c.Id.Slot);                // the slot is reused…
            Assert.NotEqual(old, c.Id);                       // …with a new generation
            Assert.Null(first.GetUser(old));
            Assert.Equal(old, a.Id);                          // the closed handle keeps its id
            Assert.False(default(InputUserId).IsValid);
        }
        finally { first.Free(); second.Free(); }
    }

    [Fact]
    public void AManualUser_GetsOnlyWhatItIsFed()
    {
        var (host, jump) = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            host.FeedEvent(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            Assert.False(user.IsTriggered(jump), "the host's keyboard does not reach a manual route");
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            Assert.True(user.IsTriggered(jump));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Closing_CutsHeldInputOff_ThenRaisesClosed_AndLeavesATombstone()
    {
        var (host, jump) = Host();
        try
        {
            var seen = new List<Seen>();
            var user = HoldingJump(host, jump, seen);
            user.Closed += () => seen.Add(new Seen("Closed"));
            host.UserClosed += u => seen.Add(new Seen(u == user ? "UserClosed" : "other"));
            seen.Clear();

            user.Close();
            Assert.Equal(new[] { new Seen("Canceled", InputEndReason.Cleared), new Seen("Closed"), new Seen("UserClosed") }, seen);
            Assert.False(user.IsOpen);
            Assert.Null(user.Host);
            Assert.True(user.Route.IsManual);
            Assert.Null(user.State.Runtime);
            Assert.Empty(host.Users);
            Assert.Throws<ObjectDisposedException>(() => user.Feed(Rig.KeyEvent(Key.Space, false)));
            user.Name = "after";                              // a label stays settable
            Assert.Equal("after", user.Name);

            user.Close();                                     // idempotent: no second Closed
            Assert.Equal(3, seen.Count);
            host.Tick(Rig.Dt);
            Assert.Equal(3, seen.Count);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void WhileClosing_HandlersCannotCloseAgain_OrFeedTheUser()
    {
        var (host, jump) = Host();
        try
        {
            var seen = new List<Seen>();
            var user = HoldingJump(host, jump, seen);
            var rejected = new List<string>();
            int closedCount = 0;
            // The cut event's handler and the Closed handler both try.
            user.On(jump, ActionEvents.Canceled, _ =>
            {
                Assert.False(user.IsOpen);
                user.Close();
                try { user.Feed(Rig.KeyEvent(Key.Space, true)); }
                catch (ObjectDisposedException) { rejected.Add("cut handler"); }
            });
            user.Closed += () =>
            {
                closedCount++;
                user.Close();
                try { user.Feed(Rig.KeyEvent(Key.Space, true)); }
                catch (ObjectDisposedException) { rejected.Add("Closed handler"); }
            };

            user.Close();
            Assert.Equal(1, closedCount);
            Assert.Equal(new[] { "cut handler", "Closed handler" }, rejected);
            Assert.Contains(new Seen("Canceled", InputEndReason.Cleared), seen);
            Assert.DoesNotContain(seen, s => s.What == "Completed");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ClosingFromItsOwnCallback_StopsItsCallbacks_AndFinishesWhenTheTickEnds()
    {
        var (host, jump) = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            var seen = new List<Seen>();
            user.On(jump, ActionEvents.Started, _ => { seen.Add(new Seen("Started")); user.Close(); });
            user.On(jump, ActionEvents.Started | ActionEvents.Triggered, e => seen.Add(new Seen("later " + e.Event)));
            user.On(jump, ActionEvents.Canceled, e => seen.Add(new Seen("Canceled", e.EndReason)));
            user.Closed += () => seen.Add(new Seen("Closed"));

            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started"), new Seen("Canceled", InputEndReason.Cleared), new Seen("Closed") }, seen);
            Assert.False(user.IsOpen);
            Assert.Null(user.State.Runtime);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ClosingFromItsOwnCallback_EvaluatesNothingAfterThatStep()
    {
        var (host, jump) = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            var seen = new List<Seen>();
            user.On(jump, ActionEvents.Started, _ => { seen.Add(new Seen("Started")); user.Close(); });
            user.On(jump, ActionEvents.Completed | ActionEvents.Canceled, e => seen.Add(new Seen(e.Event.ToString(), e.EndReason)));
            user.Closed += () => seen.Add(new Seen("Closed"));

            // Pressed and released within one frame: the release comes after the step that closed the user, so it is
            // never evaluated, and the subscriber hears the press end as cut off.
            user.Feed(Rig.KeyEvent(Key.Space, true));
            user.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(Rig.Dt);
            Assert.Equal(new[] { new Seen("Started"), new Seen("Canceled", InputEndReason.Cleared), new Seen("Closed") }, seen);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void InputFedButNotEvaluated_IsDroppedOnClose()
    {
        var (host, jump) = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            var seen = new List<Seen>();
            user.On(jump, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled, e => seen.Add(new Seen(e.Event.ToString())));
            user.Feed(Rig.KeyEvent(Key.Space, true));
            user.Close();
            Assert.Empty(seen);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ClosedHandlers_SeeNoHost_AndTheirConnectionsEnd()
    {
        var (host, _) = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            bool? hostSeen = null, hostSeenByHostSignal = null;
            user.Closed += () => hostSeen = user.Host == null;
            host.UserClosed += u => hostSeenByHostSignal = u.Host == null;
            int engineHandlerCalls = 0;
            var engineHandler = Callable.From(() => engineHandlerCalls++);   // a connection the engine holds
            user.Connect(InputUser.SignalName.Closed, engineHandler);
            user.Close();
            Assert.True(hostSeen);
            Assert.True(hostSeenByHostSignal);
            Assert.Equal(1, engineHandlerCalls);
            Assert.False(user.IsConnected(InputUser.SignalName.Closed, engineHandler));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AClosedHandlerThatDisposesTheHandle_StillLetsTheCloseFinish()
    {
        var (host, _) = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Name = "gone" });
            var id = user.Id;
            user.Closed += () => user.Dispose();
            InputUser heard = null;
            host.UserClosed += u => heard = u;
            user.Close();
            Assert.NotNull(heard);                            // a fresh tombstone, the disposed handle is not passed on
            Assert.True(GodotObject.IsInstanceValid(heard));
            Assert.Equal(id, heard.Id);
            Assert.False(heard.IsOpen);
            Assert.Empty(host.Users);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void TheHostHearsTheClose_EvenWhenTheOnlyHandleWasDisposed()
    {
        var (host, _) = Host();
        var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Name = "orphan" });
        var id = user.Id;
        user.Dispose();
        InputUser heard = null;
        bool createRejected = false;
        host.UserClosed += u =>
        {
            heard = u;
            try { host.CreateUser(InputRoute.Manual()); }
            catch (InvalidOperationException) { createRejected = true; }
        };
        host.Free();
        Assert.NotNull(heard);
        Assert.Equal(id, heard.Id);
        Assert.Equal("orphan", heard.Name);
        Assert.False(heard.IsOpen);
        Assert.True(createRejected, "a host being deleted creates no more users");
    }

    [Fact]
    public void DisposingTheHandle_LeavesTheUserOpen_AndTheHostHandsOutAFreshOne()
    {
        var (host, _) = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Name = "kept" });
            var id = user.Id;
            user.Dispose();
            var again = host.GetUser(id);
            Assert.NotNull(again);
            Assert.NotSame(user, again);
            Assert.True(again.IsOpen);
            Assert.Equal("kept", again.Name);
            Assert.Same(again, host.Users.Single());

            // The disposed handle is no way to the user: neither changes nor reads go through it.
            Assert.Throws<ObjectDisposedException>(() => user.Feed(Rig.KeyEvent(Key.Space, true)));
            Assert.Throws<ObjectDisposedException>(() => user.Close());
            Assert.Throws<ObjectDisposedException>(() => user.SetRoute(InputRoute.Manual()));
            Assert.Throws<ObjectDisposedException>(() => user.IsOpen);
            Assert.Throws<ObjectDisposedException>(() => user.Id);
            Assert.Throws<ObjectDisposedException>(() => user.Name = "changed");
            Assert.Contains("disposed handle", user.ToString());
            Assert.True(again.IsOpen);
            Assert.Equal("kept", again.Name);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void FreeingTheHost_ClosesItsUsers_ThroughClosing()
    {
        var (host, jump) = Host();
        var seen = new List<Seen>();
        var user = HoldingJump(host, jump, seen);
        user.Closed += () => seen.Add(new Seen("Closed"));
        seen.Clear();
        host.Free();
        Assert.Equal(new[] { new Seen("Canceled", InputEndReason.Cleared), new Seen("Closed") }, seen);
        Assert.False(user.IsOpen);
        Assert.Null(user.Host);
        Assert.Throws<ObjectDisposedException>(() => user.Feed(Rig.KeyEvent(Key.Space, false)));
    }

    [Fact]
    public void AUserMadeWithNew_BelongsToNoHost_AndReadsAsClosed()
    {
        var user = new InputUser();
        Assert.False(user.IsOpen);
        Assert.False(user.Id.IsValid);
        Assert.Null(user.Host);
        user.Close();
        Assert.Throws<ObjectDisposedException>(() => user.Feed(Rig.KeyEvent(Key.Space, true)));
    }

    private const string ScriptSource = """
        extends RefCounted
        var closed := 0
        func run(host) -> Dictionary:
            var user = host.create_user(host.manual_route(), null)
            user.Closed.connect(func() -> void: closed += 1)
            var id = user.get_id()
            user.set_name("gd")
            var out := {"open": user.is_open(), "name": user.get_name(), "manual": user.get_route().is_manual(),
                "fed": user.feed(InputEventKey.new()), "listed": host.get_users().size(), "same_host": user.get_host() == host}
            user.close()
            user.close()
            out["open_after"] = user.is_open()
            out["id_kept"] = user.get_id() == id
            out["fed_after"] = user.feed(InputEventKey.new())
            out["closed"] = closed
            out["listed_after"] = host.get_users().size()
            out["host_after"] = user.get_host() == null
            return out
        """;

    [Fact]
    public void GDScript_CreatesFeedsAndClosesAUser()
    {
        var (host, _) = Host();
        try
        {
            var script = new GDScript { SourceCode = ScriptSource };
            Assert.Equal(Error.Ok, script.Reload());
            var runner = new RefCounted();
            runner.SetScript(script);
            var r = runner.Call("run", host).AsGodotDictionary();
            Assert.True(r["open"].AsBool());
            Assert.Equal("gd", r["name"].AsString());
            Assert.True(r["manual"].AsBool());
            Assert.True(r["fed"].AsBool());
            Assert.Equal(1, r["listed"].AsInt32());
            Assert.True(r["same_host"].AsBool());
            Assert.False(r["open_after"].AsBool());
            Assert.True(r["id_kept"].AsBool());
            Assert.False(r["fed_after"].AsBool());       // an error, not an exception, in GDScript
            Assert.Equal(1, r["closed"].AsInt32());
            Assert.Equal(0, r["listed_after"].AsInt32());
            Assert.True(r["host_after"].AsBool());
        }
        finally { host.Free(); }
    }

    private const string LambdaSource = """
        extends RefCounted
        var closed := 0
        func run(host) -> int:
            var user = host.create_user(host.manual_route(), null)
            user.Closed.connect(func() -> void: closed += 1)   # uses self: holds this script instance
            user.close()
            return closed
        """;

    // A GDScript lambda that uses `self`, connected to Closed, must not be released by the .NET finalizer: its callable
    // released after the engine shut GDScript down ends the process (exit 127 after the run). Closed's connections
    // therefore end when it is raised, and no engine copy of them is left to the collector. The runner is disposed, so
    // the user's connection is the lambda's only holder. A regression shows as a crashed run (a non-zero exit), not
    // as a failed assertion: all but certain when this class runs alone, while in the full suite a collection that
    // happens to run in between can hide it.
    [Fact]
    public void GDScript_ALambdaOnClosed_IsReleasedWhenTheUserCloses()
    {
        for (int i = 0; i < 20; i++)
        {
            var (host, _) = Host();
            try
            {
                var script = new GDScript { SourceCode = LambdaSource };
                Assert.Equal(Error.Ok, script.Reload());
                var runner = new RefCounted();
                runner.SetScript(script);
                Assert.Equal(1, runner.Call("run", host).AsInt32());
                runner.Dispose();
            }
            finally { host.Free(); }   // no forced collection: what the collector would release is left for the exit
        }
    }
}
