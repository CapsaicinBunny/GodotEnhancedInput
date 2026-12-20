using System.Threading;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// #169, the script subscriptions: a GDScript <c>on(...)</c> callback gets each event as a Dictionary holding the user,
/// the action, the binding and the device. A temporary native reference to the user left for the .NET finalizer lets
/// the finalizer thread swap the user's GC handle while the engine thread raises the user's typed C# events, which then
/// miss the signal. Every event of every listener kind must reach its listener: typed C# events, direct Godot
/// callables, GDScript connections and GDScript subscriptions, with the same objects, as often and in the same order.
/// </summary>
[Collection("Godot")]
public sealed class SignalArgumentLifetimeTests
{
    private const string ListenerSource = """
        extends RefCounted

        # [tag, event, action id, user id] for each on(...) callback with the event, in order.
        var with_args: Array = []
        # [tag, signal, action id] for each user signal, in order.
        var signals: Array = []
        var bare := 0
        var subs := {}

        static func id_of(o) -> int:
            return o.get_instance_id() if o != null else 0

        # The user is never kept: only the subscriptions and the connections hold it, as in a HUD that got it once.
        func listen(user, action, tag: String) -> void:
            subs[tag] = user.on(action, 31, func(e): with_args.append([tag, e["event"], id_of(e["action"]), id_of(e["user"])]))
            subs[tag + ":bare"] = user.on_started(action, func() -> void: bare += 1)

        func release(tag: String) -> void:
            subs[tag].release()
            subs[tag + ":bare"].release()

        func connect_signals(user) -> void:
            for s in ["ActionStarted", "ActionOngoing", "ActionTriggered", "ActionCompleted", "ActionCanceled"]:
                user.connect(s, func(a): signals.append([s, id_of(a)]))
            user.connect("ContextsChanged", func(): signals.append(["ContextsChanged", 0]))
            user.connect("Closed", func(): signals.append(["Closed", 0]))

        # Counts only, for long runs: every on(...) event and every action signal, and the events naming another user.
        var counted := 0
        var counted_signals := 0
        var wrong_user := 0

        func listen_counting(user, action, user_id: int) -> void:
            subs[action.get_instance_id()] = user.on(action, 31, count_event.bind(user_id, action.get_instance_id()))

        func count_event(e, user_id: int, action_id: int) -> void:
            counted += 1
            if id_of(e["user"]) != user_id or id_of(e["action"]) != action_id:
                wrong_user += 1

        func connect_counting(user) -> void:
            for s in ["ActionStarted", "ActionOngoing", "ActionTriggered", "ActionCompleted", "ActionCanceled"]:
                user.connect(s, func(_a) -> void: counted_signals += 1)
        """;

    private static readonly string[] ActionSignalNames =
        ["ActionStarted", "ActionOngoing", "ActionTriggered", "ActionCompleted", "ActionCanceled"];

    internal static GodotObject Listener()
    {
        var script = new GDScript { SourceCode = ListenerSource + "\n" };   // GDScript cannot end on a lambda
        Assert.Equal(Error.Ok, script.Reload());
        var listener = new RefCounted();
        listener.SetScript(script);
        return listener;
    }

    /// <summary>
    /// Calls the listener and releases the arguments' native references before returning: a temporary Variant of the
    /// user left in the test's own frame would hold the user until the test ends (a Debug build keeps it alive there).
    /// </summary>
    internal static void Invoke(GodotObject target, StringName method, params Variant[] args)
    {
        try { target.Call(method, args).Dispose(); }
        finally
        {
            foreach (var arg in args) arg.Dispose();
        }
    }

    /// <summary>Every user signal as the C# typed events and as direct Godot callables saw it, in order.</summary>
    private sealed class UserSignalLog
    {
        public List<string> Typed { get; } = new();
        public List<string> Direct { get; } = new();

        // The action events the user's runtime raised, in order (what every action signal listener must get).
        public List<string> Raised { get; } = new();

        public UserSignalLog(InputUser user)
        {
            user.State.Runtime.ActionEventRaised += e => Raised.Add(Entry(ActionSignals.Of(e.Event).ToString(), e.Action));
            user.ActionStarted += a => Typed.Add(Entry("ActionStarted", a));
            user.ActionOngoing += a => Typed.Add(Entry("ActionOngoing", a));
            user.ActionTriggered += a => Typed.Add(Entry("ActionTriggered", a));
            user.ActionCompleted += a => Typed.Add(Entry("ActionCompleted", a));
            user.ActionCanceled += a => Typed.Add(Entry("ActionCanceled", a));
            user.ContextsChanged += () => Typed.Add("ContextsChanged");
            user.Closed += () => Typed.Add("Closed");
            foreach (var name in ActionSignalNames)
                user.Connect(name, Callable.From<EnhancedInputAction>(a => Direct.Add(Entry(name, a))));
            user.Connect(InputUser.SignalName.ContextsChanged, Callable.From(() => Direct.Add("ContextsChanged")));
            user.Connect(InputUser.SignalName.Closed, Callable.From(() => Direct.Add("Closed")));
        }

        public static string Entry(string signal, GodotObject action) => $"{signal} {(action == null ? 0 : action.GetInstanceId())}";

        public List<string> ActionEntries(IEnumerable<string> log) => log.Where(e => e.StartsWith("Action", StringComparison.Ordinal)).ToList();
    }

    private static List<string> ScriptSignals(GodotObject listener)
        => listener.Get("signals").AsGodotArray().Select(v =>
        {
            var row = v.AsGodotArray();
            string name = row[0].AsString();
            return name.StartsWith("Action", StringComparison.Ordinal) ? $"{name} {row[1].AsUInt64()}" : name;
        }).ToList();

    private static List<(string Tag, string Event, ulong Action, ulong User)> ScriptEvents(GodotObject listener)
        => listener.Get("with_args").AsGodotArray().Select(v =>
        {
            var row = v.AsGodotArray();
            return (row[0].AsString(), row[1].AsString(), row[2].AsUInt64(), row[3].AsUInt64());
        }).ToList();

    private static void Press(EnhancedInput host, InputUser user, Key key)
    {
        user.Feed(Rig.KeyEvent(key, true));
        host.Tick(Rig.Dt);
        user.Feed(Rig.KeyEvent(key, false));
        host.Tick(Rig.Dt);
    }

    // ------------------------------------------------------------------
    //  Deterministic: no temporary reference is left for the finalizer
    // ------------------------------------------------------------------

    /// <summary>
    /// After a GDScript <c>on(...)</c> callback got its events, the user, the action, the binding and the device have
    /// the native references they had before: the event Dictionary's temporary values were released on the engine
    /// thread, not left for the .NET finalizer. A no-GC region keeps a pending finalizer from hiding one.
    /// </summary>
    [Fact]
    public void ScriptEventData_ReleasesItsNativeReferencesBeforeReturning()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("jump");
            var user = host.CreateUser(InputRoute.Manual());
            using var game = user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            var listener = Listener();
            Invoke(listener, "listen", user, jump, "jump");
            GodotObject binding = null, device = null;
            using var probe = user.On(jump, ActionEvents.Started, e => (binding, device) = (e.Binding, e.Device));

            Press(host, user, Key.Space);   // every cache an event fills is filled now
            Assert.NotNull(binding);
            LifecycleBoundsTests.Collect();
            int userRefs = user.GetReferenceCount(), actionRefs = jump.GetReferenceCount();
            int bindingRefs = RefsOf(binding), deviceRefs = RefsOf(device);
            int delivered = ScriptEvents(listener).Count;
            Assert.Equal(1, userRefs);   // the managed handle's own: nothing else holds this user

            Assert.True(GC.TryStartNoGCRegion(16 * 1024 * 1024));
            try
            {
                Press(host, user, Key.Space);
                Assert.True(ScriptEvents(listener).Count > delivered, "the script subscription got the events");
                Assert.Equal(userRefs, user.GetReferenceCount());
                Assert.Equal(actionRefs, jump.GetReferenceCount());
                Assert.Equal(bindingRefs, RefsOf(binding));
                Assert.Equal(deviceRefs, RefsOf(device));
            }
            finally { GC.EndNoGCRegion(); }
        }
        finally { host.Free(); }
    }

    private static int RefsOf(GodotObject o) => o is RefCounted r ? r.GetReferenceCount() : -1;

    // ------------------------------------------------------------------
    //  Delivery to every listener kind: identity, count and order
    // ------------------------------------------------------------------

    /// <summary>
    /// Typed C# events, direct Godot callables, GDScript connections and GDScript subscriptions on one user, with the
    /// finalizers run between steps: each gets every event, with the user and action that raised it, in the order the
    /// runtime raised them, through a replaced subscription and typed handler, contexts pushed and removed, and the
    /// user's closure (its held action's Canceled, then Closed). A released subscription gets nothing more.
    /// </summary>
    [Fact]
    public void EveryListenerKind_GetsEveryEvent_InOrder_AcrossCollectionReplacementContextsAndClosure()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("jump");
            var charge = Make.Action("charge");
            var user = host.CreateUser(InputRoute.Manual());
            ulong userId = user.GetInstanceId();
            var log = new UserSignalLog(user);
            var listener = Listener();
            Invoke(listener, "connect_signals", user);

            // The C# subscriptions each script subscription is compared with, made and released alongside it.
            var reference = new List<(string Tag, string Event, ulong Action, ulong User)>();
            ActionSubscription Mirror(EnhancedInputAction action, string tag)
                => user.On(action, ActionEvents.All, e => reference.Add((tag, e.Event.ToString(), e.Action.GetInstanceId(), e.User.GetInstanceId())));

            var replacedTyped = new List<string>();
            var currentTyped = new List<string>();
            InputUser.ActionStartedEventHandler first = a => replacedTyped.Add(a.Name);
            user.ActionStarted += first;

            user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            Invoke(listener, "listen", user, jump, "jump-a");
            var mirrorA = Mirror(jump, "jump-a");
            Press(host, user, Key.Space);
            LifecycleBoundsTests.Collect();

            // Replacement: the old script subscription and typed handler hear nothing more, the new ones everything.
            Invoke(listener, "release", "jump-a");
            mirrorA.Release();
            user.ActionStarted -= first;
            user.ActionStarted += a => currentTyped.Add(a.Name);
            Invoke(listener, "listen", user, jump, "jump-b");
            var mirrorB = Mirror(jump, "jump-b");
            Press(host, user, Key.Space);
            LifecycleBoundsTests.Collect();

            // A context pushed and removed between events.
            var extra = user.PushContext(Make.Context("charge", Make.Bind(charge, Key.C)));
            Invoke(listener, "listen", user, charge, "charge");
            Mirror(charge, "charge");
            Press(host, user, Key.C);
            Press(host, user, Key.Space);
            LifecycleBoundsTests.Collect();
            extra.Dispose();
            Press(host, user, Key.C);   // no longer bound: nothing
            LifecycleBoundsTests.Collect();

            // Closure while the jump is held: its Canceled, then Closed, reach every listener; nothing after.
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            LifecycleBoundsTests.Collect();
            user.Close();
            LifecycleBoundsTests.Collect();

            Assert.Contains(SignalLogEntry("ActionCanceled", jump), log.Raised);
            Assert.Equal(SignalLogEntry("ActionCanceled", jump), log.Raised[^1]);
            Assert.Equal(log.Raised, log.ActionEntries(log.Typed));
            Assert.Equal(log.Typed, log.Direct);
            Assert.Equal(log.Typed, ScriptSignals(listener));
            Assert.Equal("Closed", log.Typed[^1]);
            Assert.Equal(1, log.Typed.Count(e => e == "Closed"));
            Assert.True(log.Typed.Count(e => e == "ContextsChanged") >= 3, string.Join(", ", log.Typed));

            var scripted = ScriptEvents(listener);
            Assert.Equal(reference, scripted);
            Assert.All(scripted, e => Assert.Equal(userId, e.User));
            Assert.Contains(scripted, e => e.Tag == "jump-a");
            Assert.Contains(scripted, e => e.Tag == "jump-b" && e.Event == "Canceled");
            Assert.Contains(scripted, e => e.Tag == "charge" && e.Action == charge.GetInstanceId());
            Assert.DoesNotContain(scripted, e => e.Tag == "jump-a" && e.Event == "Canceled");
            Assert.Equal(scripted.Count(e => e.Event == "Started"), listener.Get("bare").AsInt32());
            Assert.Equal(new[] { "jump" }, replacedTyped);
            Assert.Equal(new[] { "jump", "charge", "jump", "jump" }, currentTyped);
            Assert.Equal(1, user.GetReferenceCount());
        }
        finally { host.Free(); }
    }

    private static string SignalLogEntry(string signal, GodotObject action) => UserSignalLog.Entry(signal, action);

    // ------------------------------------------------------------------
    //  Stress (explicit): the race itself
    // ------------------------------------------------------------------

    /// <summary>
    /// The race (explicit, slow): a second thread runs the garbage collector and the finalizers every millisecond while
    /// the engine thread taps L, whose action has a GDScript <c>on(...)</c> subscription (a HUD's), then taps Space, bound
    /// to many actions only C# and Godot listeners hear (the game's), several times. Every action signal must reach the
    /// typed C# events, the direct callables and the GDScript connections, and the subscription must get every event of
    /// its action, naming its user; the bridge must report no uninitialized handle. Before the fix, each of the
    /// subscription's events left a reference to the user for the finalizer, whose release could swap the user's GC
    /// handle while Space's signals were raised. <c>GEI_LIFETIME_SECONDS</c> (default 60), <c>GEI_LIFETIME_ACTIONS</c>
    /// (Space's actions, default 32) and <c>GEI_LIFETIME_GC_PAUSE_MS</c> (default 1) tune it.
    /// </summary>
    [Fact(Explicit = true)]
    public void ScriptSubscriptions_UnderConcurrentFinalization_LoseNoTypedCallback()
    {
        double seconds = double.TryParse(System.Environment.GetEnvironmentVariable("GEI_LIFETIME_SECONDS"), System.Globalization.CultureInfo.InvariantCulture, out double t) ? t : 60;
        int rounds = 0;
        int pause = int.TryParse(System.Environment.GetEnvironmentVariable("GEI_LIFETIME_GC_PAUSE_MS"), out int ms) ? ms : 1;
        int count = int.TryParse(System.Environment.GetEnvironmentVariable("GEI_LIFETIME_ACTIONS"), out int n) ? n : 32;
        var errors = new EngineErrorLog();
        OS.AddLogger(errors);
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var stop = 0;
        Thread collector = null;
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var hud = Make.Action("hud");
            var actions = Enumerable.Range(0, count).Select(i => Make.Action($"a{i}")).ToArray();
            using var game = user.PushContext(Make.Context("game",
                actions.Select(a => Make.Bind(a, Key.Space)).Append(Make.Bind(hud, Key.L)).ToArray()));
            var listener = Listener();
            Invoke(listener, "listen_counting", user, hud, user.GetInstanceId());
            Invoke(listener, "connect_counting", user);
            int hudEvents = 0;
            using var hudReference = user.On(hud, ActionEvents.All, _ => hudEvents++);
            int raised = 0, typed = 0, direct = 0;
            user.State.Runtime.ActionEventRaised += _ => raised++;
            user.ActionStarted += _ => typed++;
            user.ActionTriggered += _ => typed++;
            user.ActionCompleted += _ => typed++;
            user.ActionCanceled += _ => typed++;
            user.ActionOngoing += _ => typed++;
            foreach (var name in ActionSignalNames) user.Connect(name, Callable.From<EnhancedInputAction>(_ => direct++));

            collector = new Thread(() =>
            {
                while (Volatile.Read(ref stop) == 0)
                {
                    GC.Collect(0);   // the temporaries are young: a cheap collection finds them
                    GC.WaitForPendingFinalizers();
                    if (pause > 0) Thread.Sleep(pause);   // the engine thread runs at full speed between collections
                }
            })
            { IsBackground = true };
            collector.Start();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                Press(host, user, Key.L);
                for (int i = 0; i < 4; i++) Press(host, user, Key.Space);
                rounds++;
            }
            Volatile.Write(ref stop, 1);
            collector.Join();
            LifecycleBoundsTests.Collect();

            int scripted = listener.Get("counted_signals").AsInt32();
            int scriptEvents = listener.Get("counted").AsInt32();
            int wrongUser = listener.Get("wrong_user").AsInt32();
            int handleErrors = errors.Entries.Count(e => e.Message.Contains("Handle is not initialized", StringComparison.Ordinal));
            string summary = $"rounds={rounds} raised={raised} typed={typed} direct={direct} gdscript-signals={scripted} "
                + $"gdscript-on={scriptEvents} of {hudEvents} wrong-user={wrongUser} handle-errors={handleErrors}";
            Console.WriteLine($"GEI169-STRESS {summary}");
            Assert.True(raised == typed && raised == direct && raised == scripted && hudEvents == scriptEvents
                        && wrongUser == 0 && handleErrors == 0, summary);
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
