using System.Threading;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// #169, the signal arguments: an object the add-on passes to a signal through an implicit <see cref="Variant"/> keeps
/// a native reference that the .NET finalizer releases later, on its own thread. For an object only C# holds (a device,
/// a route, a context or an action built in code) that release takes the count back to one and swaps the object's GC
/// handle on the finalizer thread, while the engine thread hands the same object to a typed C# handler.
/// </summary>
[Collection("Godot")]
public sealed class SignalArgumentReleaseTests
{
    private static InputEventJoypadButton PadA(int device, bool pressed) => new() { Device = device, ButtonIndex = JoyButton.A, Pressed = pressed };

    // ------------------------------------------------------------------
    //  Deterministic: no argument is left for the finalizer
    // ------------------------------------------------------------------

    private static int RefsOf(GodotObject o) => o is RefCounted r ? r.GetReferenceCount() : -1;

    /// <summary>
    /// Runs <paramref name="act"/> once to fill its caches, then again in a no-GC region, and compares the native count of
    /// each object it names right after it with the count once the finalizers have run. A difference is a reference the
    /// act left for the .NET finalizer to release.
    /// </summary>
    private static void AssertNothingLeftForTheFinalizer(Func<IEnumerable<GodotObject>> act)
    {
        Assert.NotEmpty(act());
        LifecycleBoundsTests.Collect();
        List<GodotObject> objects;
        int[] inside;
        Assert.True(GC.TryStartNoGCRegion(16 * 1024 * 1024));
        try
        {
            objects = act().Where(o => o != null).Distinct().ToList();
            inside = objects.Select(RefsOf).ToArray();
        }
        finally { GC.EndNoGCRegion(); }
        LifecycleBoundsTests.Collect();
        var after = objects.Select(RefsOf).ToArray();
        var changed = objects.Select((o, i) => (o, i)).Where(x => inside[x.i] != after[x.i])
            .Select(x => $"{x.o.GetType().Name}: {inside[x.i]} right after, {after[x.i]} once the finalizers ran").ToList();
        Assert.True(changed.Count == 0, string.Join("; ", changed));
    }

    [Fact]
    public void UnclaimedDeviceUsed_ReleasesItsArgumentsBeforeReturning()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-r1", "serial-r1", "Pad");
            var seen = new List<GodotObject>();
            host.UnclaimedDeviceUsed += (device, ev) => { seen.Add(device); seen.Add(ev); };
            AssertNothingLeftForTheFinalizer(() =>
            {
                seen.Clear();
                host.FeedEvent(PadA(0, true));
                host.FeedEvent(PadA(0, false));
                return seen.ToList();
            });
        }
        finally { host.Free(); }
    }

    [Fact]
    public void DeviceConnectionChanged_ReleasesItsDeviceBeforeReturning()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var seen = new List<GodotObject>();
            host.DeviceConnectionChanged += (device, _) => seen.Add(device);
            AssertNothingLeftForTheFinalizer(() =>
            {
                seen.Clear();
                host.NotifyJoypadConnection(1, true, "guid-r2", "serial-r2", "Pad");
                host.NotifyJoypadConnection(1, false);
                return seen.ToList();
            });
        }
        finally { host.Free(); }
    }

    [Fact]
    public void DeviceLostAndRegained_ReleaseTheirDeviceBeforeReturning()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-r3", "serial-r3", "Pad");
            var user = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(0)));
            var seen = new List<GodotObject>();
            user.DeviceLost += device => seen.Add(device);
            user.DeviceRegained += device => seen.Add(device);
            AssertNothingLeftForTheFinalizer(() =>
            {
                seen.Clear();
                host.NotifyJoypadConnection(0, false);
                host.NotifyJoypadConnection(0, true, "guid-r3", "serial-r3", "Pad");
                Assert.Equal(2, seen.Count);
                return seen.ToList();
            });
        }
        finally { host.Free(); }
    }

    [Fact]
    public void RouteChanged_ReleasesItsRouteBeforeReturning()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-r4", "serial-r4", "Pad");
            var user = host.CreateUser(InputRoute.Manual());
            var seen = new List<GodotObject>();
            user.RouteChanged += route => seen.Add(route);
            AssertNothingLeftForTheFinalizer(() =>
            {
                seen.Clear();
                Assert.True(user.TrySetRoute(InputRoute.ForDevices(host.GetJoypadDevice(0)), out _));
                Assert.True(user.TrySetRoute(InputRoute.Manual(), out _));
                Assert.Equal(2, seen.Count);
                return seen.ToList();
            });
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ContextAddedAndRemoved_ReleaseTheirContextBeforeReturning()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var context = Make.Context("menu", Make.Bind(Make.Action("open"), Key.M));
            var seen = new List<GodotObject>();
            user.State.Runtime.ContextAdded += (c, _) => seen.Add(c);
            user.State.Runtime.ContextRemoved += c => seen.Add(c);
            AssertNothingLeftForTheFinalizer(() =>
            {
                seen.Clear();
                user.PushContext(context).Dispose();
                Assert.Equal(2, seen.Count);
                return seen.ToList();
            });
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ControlSchemeChanged_ReleasesItsSchemeBeforeReturning()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var keys = InputControlScheme.Create("Keys", DeviceKinds.KeyboardMouse, new[] { "kbm" }, DeviceKinds.KeyboardMouse);
            var pad = InputControlScheme.Create("Pad", DeviceKinds.Joypad, new[] { "pad" }, DeviceKinds.Joypad);
            var config = new EnhancedInputConfig();
            config.Contexts.Add(Make.Context("game", Make.Bind(Make.Action("jump"), Key.Space)));
            config.ControlSchemes.Add(keys);
            config.ControlSchemes.Add(pad);
            var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = config });
            var seen = new List<GodotObject>();
            user.ControlSchemes.ControlSchemeChanged += scheme => seen.Add(scheme);
            user.State.Runtime.ControlSchemeChanged += scheme => seen.Add(scheme);
            AssertNothingLeftForTheFinalizer(() =>
            {
                seen.Clear();
                user.ControlSchemes.Active = pad;
                user.ControlSchemes.Active = keys;
                Assert.Equal(4, seen.Count);
                return seen.ToList();
            });
        }
        finally { host.Free(); }
    }

    [Fact]
    public void RebindCaptured_ReleasesItsSourceBeforeReturning()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var context = Make.Context("game");
            context.Add(Make.Action("jump"), InputSource.ForKey(Key.Space)).Rebindable("jump_key");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(context);
            var seen = new List<GodotObject>();
            user.Rebinding.RebindCaptured += (_, source) => seen.Add(source);
            user.State.Runtime.RebindCaptured += (_, source) => seen.Add(source);
            var keys = new[] { Key.J, Key.K };
            int round = 0;
            AssertNothingLeftForTheFinalizer(() =>
            {
                seen.Clear();
                Assert.True(user.Rebinding.StartCapture("jump_key"));
                Assert.True(user.Feed(Rig.KeyEvent(keys[round++ % 2], true)));
                Assert.Equal(2, seen.Count);
                return seen.ToList();
            });
        }
        finally { host.Free(); }
    }

    [Fact]
    public void PredicateCallable_ReleasesItsScopeBeforeReturning()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            RuleScope seen = null;
            var condition = new PredicateCondition { Callable = Callable.From((RuleScope scope) => { seen = scope; return true; }) };
            AssertNothingLeftForTheFinalizer(() =>
            {
                Assert.True(condition.Evaluate(user));
                return new GodotObject[] { seen };
            });
        }
        finally { host.Free(); }
    }

    [Fact]
    public void SequenceEvent_ReleasesItsActionBeforeReturning()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("jump");
            jump.Events.Add(new ActionEventEffect { Kind = SequenceEventKind.Event, Name = "boom", When = ActionEventMoment.Triggered });
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            var seen = new List<GodotObject>();
            user.SequenceEvent += (action, _) => seen.Add(action);
            AssertNothingLeftForTheFinalizer(() =>
            {
                seen.Clear();
                user.Feed(Rig.KeyEvent(Key.Space, true));
                host.Tick(Rig.Dt);
                user.Feed(Rig.KeyEvent(Key.Space, false));
                host.Tick(Rig.Dt);
                Assert.NotEmpty(seen);
                return seen.ToList();
            });
        }
        finally { host.Free(); }
    }

    [Fact]
    public void UserNodeActionSignals_ReleaseTheirActionBeforeReturning()
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        var node = new InputUserNode { Name = "ReleaseUser", OwnHost = true, Route = InputUserNodeRoute.Manual, TickInProcess = false, ListenToInput = false };
        root.AddChild(node);
        try
        {
            var jump = Make.Action("jump");
            node.User.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            var seen = new List<GodotObject>();
            node.ActionStarted += action => seen.Add(action);
            node.ActionTriggered += action => seen.Add(action);
            node.ActionCompleted += action => seen.Add(action);
            AssertNothingLeftForTheFinalizer(() =>
            {
                seen.Clear();
                node.User.Feed(Rig.KeyEvent(Key.Space, true));
                node.Host.Tick(Rig.Dt);
                node.User.Feed(Rig.KeyEvent(Key.Space, false));
                node.Host.Tick(Rig.Dt);
                Assert.NotEmpty(seen);
                return seen.ToList();
            });
        }
        finally { node.Free(); }
    }

    /// <summary>
    /// The race itself, for the host's <c>UnclaimedDeviceUsed</c>: an unclaimed pad pressed again and again, with a
    /// thread collecting all the time. Every emission must reach the typed C# handler as it reaches a direct callable.
    /// GEI_LIFETIME_SECONDS sets the length (default 30 s).
    /// </summary>
    [Fact(Explicit = true)]
    public void UnclaimedDeviceUsed_UnderConcurrentFinalization_LosesNoTypedCallback()
    {
        double seconds = double.TryParse(System.Environment.GetEnvironmentVariable("GEI_LIFETIME_SECONDS"), System.Globalization.CultureInfo.InvariantCulture, out double t) ? t : 30;
        var errors = new EngineErrorLog();
        OS.AddLogger(errors);
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var stop = 0;
        Thread collector = null;
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-r0", "serial-r0", "Pad");
            var pad = host.GetJoypadDevice(0);
            int typed = 0, direct = 0, rounds = 0, wrong = 0;
            host.UnclaimedDeviceUsed += (d, ev) => { typed++; if (!ReferenceEquals(d, pad) || ev == null) wrong++; };
            host.FeedEvent(PadA(0, true));
            host.FeedEvent(PadA(0, false));
            LifecycleBoundsTests.Collect();
            Assert.Equal(1, pad.GetReferenceCount());   // only C# holds the device: the finalizer's release swaps its handle
            typed = wrong = 0;
            host.Connect(EnhancedInput.SignalName.UnclaimedDeviceUsed, Callable.From<InputDeviceInfo, InputEvent>((_, _) => direct++));
            collector = new Thread(() =>
            {
                while (Volatile.Read(ref stop) == 0)
                {
                    GC.Collect(0);
                    GC.WaitForPendingFinalizers();
                    Thread.Sleep(1);
                }
            })
            { IsBackground = true };
            collector.Start();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                host.FeedEvent(PadA(0, true));
                host.FeedEvent(PadA(0, false));
                if (++rounds % 64 == 0) host.Tick(Rig.Dt);
            }
            Volatile.Write(ref stop, 1);
            collector.Join();
            LifecycleBoundsTests.Collect();
            int handleErrors = errors.Entries.Count(e => e.Message.Contains("Handle is not initialized", StringComparison.Ordinal));
            string summary = $"rounds={rounds} direct={direct} typed={typed} wrong={wrong} handle-errors={handleErrors} errors={errors.Entries.Count}";
            Console.WriteLine($"GEI169-ARGS {summary}");
            Assert.True(direct > 0 && typed == direct && wrong == 0 && handleErrors == 0, summary);
        }
        finally
        {
            Volatile.Write(ref stop, 1);
            collector?.Join();
            host.Free();
            OS.RemoveLogger(errors);
        }
    }
}
