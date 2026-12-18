using Godot;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>
/// A callback a run's users did not deliver to one of their listeners (#169): the trace properties compare state, and
/// the state is right when a typed C# callback is skipped. A race, so the trace is not shrunk.
/// </summary>
public sealed class CallbackLossException(string message) : Exception(message);

/// <summary>
/// Listens to every user of a trace run the ways a game does, and checks at the end that each listener got what the
/// user's runtime raised (#169): the user's typed C# action events, direct Godot callables and GDScript connections on
/// its action signals each get every event with its action, as often and in the order raised; a GDScript
/// <c>on(...)</c> subscription to the scenario's first <see cref="SubscribedActions"/> actions (a HUD's: each event
/// costs a script call) gets the event Dictionary of every event the same C# subscription gets, naming its user and
/// action; and the .NET bridge reports no uninitialized handle (where it skips a
/// typed callback). Holds no native reference to a user: what the harness holds must not hide a release by the
/// finalizer. Throws <see cref="CallbackLossException"/> from <see cref="Verify"/>.
/// </summary>
internal sealed class CallbackAudit : IDisposable
{
    private const string Source = """
        extends RefCounted

        # [user index, action id, event, user id] per on(...) callback, in order.
        var on_events: Array = []
        # [user index, signal, action id] per action signal, in order.
        var signals: Array = []
        var subs: Array = []

        static func id_of(o) -> int:
            return o.get_instance_id() if o != null else 0

        func listen(user, index: int, actions: Array) -> void:
            for s in ["ActionStarted", "ActionOngoing", "ActionTriggered", "ActionCompleted", "ActionCanceled"]:
                user.connect(s, func(a): signals.append([index, s, id_of(a)]))
            for action in actions:
                subs.append(user.on(action, 31, func(e): on_events.append([index, id_of(e["action"]), e["event"], id_of(e["user"])])))

        """;

    /// <summary>The actions per user a GDScript subscription listens to (and the same C# one).</summary>
    internal const int SubscribedActions = 2;

    internal static readonly string[] ActionSignalNames =
        ["ActionStarted", "ActionOngoing", "ActionTriggered", "ActionCompleted", "ActionCanceled"];

    /// <summary>For the harness's own test only: the typed callbacks of user 0 not recorded, as if they were lost.</summary>
    [ThreadStatic] internal static int DropTypedForTest;

    private sealed class UserLog
    {
        public ulong Id;
        public readonly List<(string Signal, ulong Action)> Raised = new(), Typed = new(), Direct = new();
        public readonly List<(ulong Action, string Event)> Subscribed = new();
    }

    private readonly GodotObject _listener;
    private readonly EngineErrorLog _errors = new();
    private readonly List<UserLog> _users = new();
    private int _dropTyped;

    public CallbackAudit()
    {
        var script = new GDScript { SourceCode = Source };
        if (script.Reload() != Error.Ok) throw new InvalidOperationException("the callback audit's GDScript does not compile");
        _listener = new RefCounted();
        _listener.SetScript(script);
        _dropTyped = DropTypedForTest;
        OS.AddLogger(_errors);
    }

    private static ulong Id(GodotObject o) => o == null ? 0 : o.GetInstanceId();

    /// <summary>Listens to <paramref name="user"/> (the run's user <paramref name="index"/>) and its scenario's <paramref name="actions"/>.</summary>
    public void Listen(InputUser user, int index, IReadOnlyList<EnhancedInputAction> scenarioActions)
    {
        var actions = scenarioActions.Take(SubscribedActions).ToList();
        var log = new UserLog { Id = user.GetInstanceId() };
        _users.Add(log);
        user.State.Runtime.ActionEventRaised += e => log.Raised.Add(((ActionSignals.Of(e.Event) ?? InputUser.SignalName.ActionCanceled).ToString(), Id(e.Action)));
        void Typed(string signal, EnhancedInputAction a)
        {
            if (index == 0 && _dropTyped > 0) { _dropTyped--; return; }
            log.Typed.Add((signal, Id(a)));
        }
        user.ActionStarted += a => Typed("ActionStarted", a);
        user.ActionOngoing += a => Typed("ActionOngoing", a);
        user.ActionTriggered += a => Typed("ActionTriggered", a);
        user.ActionCompleted += a => Typed("ActionCompleted", a);
        user.ActionCanceled += a => Typed("ActionCanceled", a);
        foreach (var signal in ActionSignalNames)
            user.Connect(signal, Callable.From<EnhancedInputAction>(a => log.Direct.Add((signal, Id(a)))));
        foreach (var action in actions)
            user.On(action, ActionEvents.All, e => log.Subscribed.Add((Id(e.Action), e.Event.ToString())));

        // Every argument's Variant is released here: one left in this frame would hold the user for the finalizer.
        using var userArg = Variant.From(user);
        using var indexArg = Variant.From(index);
        using var list = (Godot.Collections.Array)new Godot.Collections.Array<EnhancedInputAction>(actions);
        using var listArg = Variant.From(list);
        _listener.Call("listen", userArg, indexArg, listArg).Dispose();
    }

    /// <summary>Throws <see cref="CallbackLossException"/> when a listener did not get what its user raised.</summary>
    public void Verify()
    {
        var problems = new List<string>();
        var signals = Rows("signals");
        var subscribed = Rows("on_events");
        for (int u = 0; u < _users.Count; u++)
        {
            var log = _users[u];
            Compare(problems, u, "typed C# events", log.Raised, log.Typed);
            Compare(problems, u, "direct callables", log.Raised, log.Direct);
            Compare(problems, u, "GDScript connections", log.Raised,
                signals.Where(r => r[0].AsInt32() == u).Select(r => (r[1].AsString(), r[2].AsUInt64())).ToList());
            var script = subscribed.Where(r => r[0].AsInt32() == u).ToList();
            Compare(problems, u, "GDScript on(...) subscriptions", log.Subscribed,
                script.Select(r => (r[1].AsUInt64(), r[2].AsString())).ToList());
            int foreign = script.Count(r => r[3].AsUInt64() != log.Id);
            if (foreign > 0) problems.Add($"user {u}: {foreign} GDScript on(...) events named another user");
        }
        int handles = _errors.Entries.Count(e => e.Message.Contains("Handle is not initialized", StringComparison.Ordinal));
        if (handles > 0) problems.Add($"the .NET bridge reported {handles} uninitialized handle(s), where a typed callback is skipped");
        if (problems.Count > 0) throw new CallbackLossException("callback delivery: " + string.Join("; ", problems));
    }

    private List<Godot.Collections.Array> Rows(string name)
    {
        using var rows = _listener.Get(name).AsGodotArray();
        return rows.Select(v => v.AsGodotArray()).ToList();
    }

    private static void Compare<T>(List<string> problems, int user, string listener, List<T> expected, List<T> actual)
    {
        if (expected.SequenceEqual(actual)) return;
        int at = 0;
        while (at < expected.Count && at < actual.Count && EqualityComparer<T>.Default.Equals(expected[at], actual[at])) at++;
        string want = at < expected.Count ? expected[at].ToString() : "(nothing)";
        string got = at < actual.Count ? actual[at].ToString() : "(nothing)";
        problems.Add($"user {user}: {listener} got {actual.Count} of {expected.Count}, first different at {at}: expected {want}, got {got}");
    }

    public void Dispose() => OS.RemoveLogger(_errors);
}
