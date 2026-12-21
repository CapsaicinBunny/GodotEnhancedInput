using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Phase 3, slice 4: one lifecycle fixture for every feature object of a user (api-proposal.md §2.3, "One lifecycle
/// contract for every feature object"). The feature types are found on <see cref="InputUser"/>, so a feature added
/// later is held to the same contract without a test of its own. Every public method is marked as a read or a change
/// (<c>UserRead</c>, <c>UserChange</c>), and C# property setters are changes. With real arguments: on a closed user
/// every read answers, every C# change throws <see cref="ObjectDisposedException"/> and every GDScript change reports an
/// error and returns false or null; on a disposed handle every member throws. Every C# member has its snake_case form,
/// and every signal a feature declares is let go when the user closes, with a GDScript lambda on it.
/// </summary>
[Collection("Godot")]
public sealed class InputUserFeatureLifecycleTests
{
    private static readonly Type ReadMark = typeof(InputUser).Assembly.GetType("GodotEnhancedInput.UserReadAttribute", true);
    private static readonly Type ChangeMark = typeof(InputUser).Assembly.GetType("GodotEnhancedInput.UserChangeAttribute", true);

    private static readonly PropertyInfo[] FeatureProperties = typeof(InputUser)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => typeof(IUserFeature).IsAssignableFrom(p.PropertyType) && char.IsUpper(p.Name[0]))
        .ToArray();

    private static GodotObject FeatureOf(InputUser user, PropertyInfo property) => (GodotObject)property.GetValue(user);

    private static IEnumerable<MethodInfo> Methods(Type type)
        => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(m => !m.IsSpecialName);

    private static IEnumerable<PropertyInfo> Properties(Type type)
        => type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

    private static bool IsChange(MethodInfo m) => m.GetCustomAttribute(ChangeMark) != null;

    // Real arguments: the members check the user before or after their arguments, and either way must be reached.
    private sealed record Arguments(EnhancedInputAction Action, EnhancedInputMappingContext Context, ActionBinding Binding, InputControlScheme Mode, InputBindingLayout Layout);

    private static Arguments MakeArguments()
    {
        var action = Make.Action("jump");
        var binding = Make.Bind(action, Key.Space);
        return new Arguments(action, Make.Context("game", binding), binding, new InputControlScheme { Id = "pad" }, new InputBindingLayout { Id = "alt" });
    }

    private static object Argument(ParameterInfo p, Arguments a)
    {
        var t = p.ParameterType;
        if (t == typeof(EnhancedInputAction)) return a.Action;
        if (t == typeof(EnhancedInputMappingContext)) return a.Context;
        if (t == typeof(ActionBinding)) return a.Binding;
        if (t == typeof(InputControlScheme)) return a.Mode;
        if (t == typeof(InputBindingLayout)) return a.Layout;
        if (t == typeof(HapticEffect)) return HapticEffect.Constant(0.5f, 0.5f, 0.1f);
        if (t == typeof(InputRecording)) return new InputRecording();
        if (t == typeof(InputModifier)) return new ScaleModifier();
        if (t == typeof(string)) return "x";
        if (t == typeof(Variant))
            return p.Name switch
            {
                "action" => Variant.From(a.Action),
                "context" => Variant.From(a.Context),
                "layout" => Variant.From(a.Layout),
                _ => default(Variant),
            };
        return t.IsValueType ? Activator.CreateInstance(t) : null;
    }

    private static (object Result, Exception Error) Invoke(object target, MethodInfo method, Arguments a)
    {
        try { return (method.Invoke(target, method.GetParameters().Select(p => Argument(p, a)).ToArray()), null); }
        catch (TargetInvocationException e) { return (null, e.InnerException); }
    }

    private static string Name(object target, MemberInfo m) => $"{target.GetType().Name}.{m.Name}";

    [Fact]
    public void TheFeatureObjects_AreFound_AndEveryMethodIsAReadOrAChange()
    {
        Assert.Superset(new HashSet<string> { "Layouts", "Prompts", "ControlSchemes", "Settings", "View", "Sensors", "Rebinding", "Profiles", "Ownership", "Haptics", "Recording", "Diagnostics" },
            FeatureProperties.Select(p => p.Name).ToHashSet());
        foreach (var property in FeatureProperties)
        {
            var type = property.PropertyType;
            Assert.True(type.IsSealed && type.BaseType == typeof(RefCounted), $"{type.Name} is a sealed RefCounted: no public base class");
            var script = System.Text.RegularExpressions.Regex.Replace(property.Name, "(?<=.)([A-Z])", "_$1").ToLowerInvariant();
            var lower = typeof(InputUser).GetProperty(script);
            Assert.True(lower != null && lower.PropertyType == type, $"GDScript reads it as user.{script}");
            foreach (var m in Methods(type))
                Assert.True((m.GetCustomAttribute(ReadMark) != null) ^ IsChange(m), $"{type.Name}.{m.Name} is marked as a read or a change, not both");
        }
    }

    // Every C# member has its snake_case form (api-proposal.md §5): a method X is x (snake_case); a property P is get_p,
    // and set_p when it has a public setter (a bool IsP is is_p). The exceptions are listed with their reason.
    private static readonly Dictionary<string, string> Exceptions = new()
    {
        ["InputUserPrompts.BBCode"] = "bbcode",
        ["InputUserPrompts.DeviceSwitched"] = "",            // a C# event: GDScript has the InputDeviceChanged signal
        ["InputUserView.PointerRayProjector"] = "",          // a C# delegate
        ["InputUserControlSchemes.Lock"] = "lock",
        ["InputUserLayouts.Set"] = "set_layout",                // `set` would hide Object.set from typed GDScript
        ["InputUserLayouts.TrySet"] = "set_layout",             // GDScript reports a failure the Try way already
        ["InputUserOwnership.Get"] = "get_owner",              // `get` would hide Object.get from typed GDScript
        ["InputUserRebinding.RebindCompleted"] = "",           // a C# event: GDScript has the result of rebind()
        ["InputUserProfiles.Current"] = "",                     // an InputProfile is a plain C# object, not a Godot one
        ["InputUserHaptics.Output"] = "",                       // an IHapticsOutput is a C# interface
        ["InputUserRecording.StartReplay"] = "replay_file",    // an InputRecording is a C# object: GDScript replays a file
        ["InputUserDiagnostics.Profiler"] = "",                 // C# objects: the profiler, the monitor, a modifier's memory
        ["InputUserDiagnostics.HardwareMonitor"] = "",
        ["InputUserDiagnostics.GetModifierMemory"] = "",
        ["InputUserDiagnostics.ReadRaw"] = "",                  // a SourceKey is a C# struct
    };

    // A Godot signal's C# event: generated code, and GDScript keeps the signal's own name (api-proposal.md §5).
    private static bool IsSignalEvent(EventInfo e)
        => e.DeclaringType!.GetNestedType(e.Name + "EventHandler") is { } handler && handler.GetCustomAttribute<SignalAttribute>() != null;

    private static IEnumerable<EventInfo> PlainEvents(Type type)
        => type.GetEvents(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(e => !IsSignalEvent(e));

    private static bool LoadsAProfile(MethodInfo m)
        => m.DeclaringType == typeof(InputUserProfiles) && m.Name is "load" or "load_named" or "apply_preset";

    private static string Snake(string name) => string.Concat(name.Select((c, i) => char.IsUpper(c) ? (i > 0 ? "_" : "") + char.ToLowerInvariant(c) : c.ToString()));

    [Fact]
    public void EveryFeatureMember_HasItsSnakeCaseForm()
    {
        foreach (var property in FeatureProperties)
        {
            var type = property.PropertyType;
            // A form is public, or private and kept for scripts (a form returning a collection is GDScript's alone, #169).
            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(m => m.IsPublic || m.GetCustomAttribute<ScriptReachableAttribute>() != null).Select(m => m.Name).ToHashSet();
            var expected = new List<string>();
            foreach (var m in Methods(type).Where(m => char.IsUpper(m.Name[0]))) expected.Add(Exceptions.GetValueOrDefault($"{type.Name}.{m.Name}") ?? Snake(m.Name));
            foreach (var p in Properties(type))
            {
                if (Exceptions.TryGetValue($"{type.Name}.{p.Name}", out var special)) { expected.Add(special); continue; }
                bool isBool = p.PropertyType == typeof(bool) && p.Name.StartsWith("Is");
                expected.Add(isBool ? Snake(p.Name) : "get_" + Snake(p.Name));
                if (p.SetMethod is { IsPublic: true }) expected.Add("set_" + Snake(p.Name));
            }
            foreach (var e in PlainEvents(type)) expected.Add(Exceptions.GetValueOrDefault($"{type.Name}.{e.Name}") ?? Snake(e.Name));
            var missing = expected.Where(n => n.Length > 0 && !methods.Contains(n)).ToList();
            Assert.True(missing.Count == 0, $"{type.Name} has no GDScript form for: {string.Join(", ", missing)}");
        }
    }

    [Fact]
    public void AFeature_IsTheSameHandle_AndListsEverySignalItDeclares()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            foreach (var property in FeatureProperties)
            {
                var feature = FeatureOf(user, property);
                Assert.Same(feature, FeatureOf(user, property));
                Assert.Same(user, property.PropertyType.GetProperty("User")!.GetValue(feature));
                var declared = property.PropertyType.GetNestedTypes()
                    .Where(t => t.GetCustomAttribute<SignalAttribute>() != null)
                    .Select(t => t.Name[..^"EventHandler".Length]).Order().ToArray();
                Assert.Equal(declared, ((IUserFeature)feature).Signals.Select(s => s.ToString()).Order().ToArray());
            }
        }
        finally { host.Free(); }
    }

    [Fact]
    public void OnAClosedUser_ReadsAnswer_AndEveryChangeIsRejected()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var a = MakeArguments();
            var user = host.CreateUser(InputRoute.Manual());
            var features = FeatureProperties.Select(p => FeatureOf(user, p)).ToList();
            user.Close();
            foreach (var (feature, property) in features.Zip(FeatureProperties))
            {
                Assert.Same(feature, FeatureOf(user, property));                  // still handed out
                Assert.Null(((IUserFeature)feature).Access.State.Runtime);        // kept past close, it holds nothing
                foreach (var m in Methods(feature.GetType()))
                {
                    var (result, error) = Invoke(feature, m, a);
                    if (!IsChange(m))
                        Assert.True(error == null, $"{Name(feature, m)}, a read, threw {error} on a closed user");
                    else if (char.IsUpper(m.Name[0]))
                        Assert.True(error is ObjectDisposedException, $"{Name(feature, m)}, a change, on a closed user: {error?.GetType().Name ?? "no error"}");
                    else
                        // The neutral result: false, null, ERR_UNAVAILABLE (a GDScript save returns Godot's Error), or
                        // ProfileLoadStatus.None (a GDScript load returns how it went); scripts get either as an int.
                        Assert.True(error == null && (result is null or false || result is int or Error or ProfileLoadStatus && Convert.ToInt32(result) is var code
                                && (code == (int)Error.Unavailable || (LoadsAProfile(m) && code == (int)ProfileLoadStatus.None))),
                            $"{Name(feature, m)}, a GDScript change, on a closed user gave {result} / {error}");
                }
                foreach (var p in Properties(feature.GetType()))
                {
                    var get = Invoke(feature, p.GetMethod!, a);
                    Assert.True(get.Error == null, $"{Name(feature, p)} threw {get.Error} on a closed user");
                    if (p.SetMethod is not { IsPublic: true }) continue;
                    var set = Invoke(feature, p.SetMethod, a);
                    Assert.True(set.Error is ObjectDisposedException, $"setting {Name(feature, p)} on a closed user: {set.Error?.GetType().Name ?? "no error"}");
                }
            }
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ADisposedFeature_ThrowsOnEveryMember_AndTheUserHandsOutAFreshOne()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var a = MakeArguments();
            var user = host.CreateUser(InputRoute.Manual());
            foreach (var property in FeatureProperties)
            {
                var feature = FeatureOf(user, property);
                feature.Dispose();
                var members = Methods(feature.GetType()).Cast<MethodInfo>()
                    .Concat(Properties(feature.GetType()).SelectMany(p => new[] { p.GetMethod, p.SetMethod }).Where(m => m is { IsPublic: true }))
                    .Concat(PlainEvents(feature.GetType()).SelectMany(e => new[] { e.AddMethod, e.RemoveMethod }));
                foreach (var m in members)
                {
                    var (_, error) = Invoke(feature, m, a);
                    Assert.True(error is ObjectDisposedException, $"{Name(feature, m)} on a disposed handle: {error?.GetType().Name ?? "no error"}");
                }
                var fresh = FeatureOf(user, property);
                Assert.NotSame(feature, fresh);
                Assert.Same(user, property.PropertyType.GetProperty("User")!.GetValue(fresh));
            }
        }
        finally { host.Free(); }
    }

    [Fact]
    public void FreeingTheHost_ClosesTheUser_SoItsFeaturesReadAsClosed()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var user = host.CreateUser(InputRoute.Manual());
        var features = FeatureProperties.Select(p => FeatureOf(user, p)).ToList();
        host.Free();
        Assert.All(features, f => Assert.Null(((IUserFeature)f).Access.State.Runtime));
        Assert.Equal(string.Empty, user.Layouts.Id);
        Assert.Null(user.ControlSchemes.Active);
        Assert.Throws<ObjectDisposedException>(() => user.Layouts.Set("any"));
    }

    private const string LambdaSource = """
        extends RefCounted
        var count := 0
        func run(signals: Array) -> int:
            for entry in signals:   # [feature, signal name, argument count]
                connect_one(entry[0], entry[1], entry[2])
            return signals.size()
        func connect_one(f: Object, signal_name: String, args: int) -> void:
            var none := func() -> void: count += 1
            var one := func(_a) -> void: count += 1
            var two := func(_a, _b) -> void: count += 1
            f.connect(signal_name, none if args == 0 else (one if args == 1 else two))
        func connect_all(signals: Array) -> void:
            run(signals)
        func on_closed(host, signals: Array) -> void:
            var handler := func(_u) -> void: connect_all(signals)
            host.UserClosed.connect(handler)
        """;

    private static Godot.Collections.Array SignalsOf(InputUser user)
    {
        var signals = new Godot.Collections.Array();
        foreach (var property in FeatureProperties)
            foreach (var type in property.PropertyType.GetNestedTypes().Where(t => t.GetCustomAttribute<SignalAttribute>() != null))
                signals.Add(new Godot.Collections.Array
                {
                    FeatureOf(user, property), type.Name[..^"EventHandler".Length], type.GetMethod("Invoke")!.GetParameters().Length,
                });
        return signals;
    }

    // A GDScript lambda that uses `self` on every signal of every feature, connected while the user is open and again
    // from the host's UserClosed handler (on_closed, after the user's own cleanup): closing the user, or freeing its host, lets every one go at once. A regression
    // shows as a crashed run (exit 127 after the run), not a failed assertion.
    [Fact]
    public void GDScript_LambdasOnEveryFeatureSignal_AreLetGoWhenTheUserCloses()
    {
        for (int i = 0; i < 20; i++)
        {
            var host = new EnhancedInput { TickMode = TickMode.Manual };
            try
            {
                var config = new EnhancedInputConfig();
                config.Layouts.Add(new InputBindingLayout { Id = "alt" });
                var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = config });
                var signals = SignalsOf(user);
                var script = new GDScript { SourceCode = LambdaSource };
                Assert.Equal(Error.Ok, script.Reload());
                var runner = new RefCounted();
                runner.SetScript(script);
                Assert.True(runner.Call("run", signals).AsInt32() > 0);
                runner.Call("on_closed", host, signals);
                Assert.True(user.Layouts.TrySet("alt"));
                Assert.True(runner.Get("count").AsInt32() > 0, "a feature signal reached its lambda");
                runner.Dispose();
                if (i % 2 == 0) user.Close();
            }
            finally { host.Free(); }
        }
    }

    private const string BridgeConnections = @"
extends RefCounted
func on_signal(_a = null) -> void: pass
func run(o: Object, s: String) -> void:
	o.connect(s, func(_a = null): pass)
	o.connect(s, on_signal)
";

    // Closing keeps each owner's own bridge to its C# event handlers and ends every other connection. The bridge's
    // target can read back from the engine as null or as another wrapper of the same object, and is still the bridge:
    // ending it made the owner's disposal log "Attempt to disconnect a nonexistent connection".
    [Fact]
    public void OwnBridge_IsKnownHoweverItsTargetReadsBack()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var runner = new RefCounted();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var schemes = user.ControlSchemes;
            var other = new RefCounted();
            foreach (var (owner, signal) in new (GodotObject, StringName)[]
                     { (user, InputUser.SignalName.ActionStarted), (schemes, InputUserControlSchemes.SignalName.ControlSchemeChanged) })
            {
                var script = new GDScript { SourceCode = BridgeConnections };
                script.Reload();
                runner.SetScript(script);
                runner.Call("run", owner, signal);
                owner.Connect(signal, Callable.From<Variant>(_ => { }));
                var kinds = new List<string>();
                foreach (var connection in owner.GetSignalConnectionList(signal))
                {
                    var callable = connection["callable"].AsCallable();
                    kinds.Add($"{(callable.Delegate != null ? "delegate" : callable.Target == owner ? "bridge" : callable.Target == null ? "lambda" : "method")}={EnhancedInput.IsOwnBridge(owner, signal, callable)}");
                }
                Assert.Equal(new[] { "bridge=True", "delegate=False", "lambda=False", "method=False" }, kinds.Order().ToArray());

                Assert.True(EnhancedInput.IsOwnBridge(owner, signal, new Callable(null, signal)), "a bridge whose target read back as null");
                Assert.False(EnhancedInput.IsOwnBridge(owner, signal, new Callable(other, signal)), "another object's method of that name");
                Assert.False(EnhancedInput.IsOwnBridge(owner, signal, new Callable(null, "on_signal")), "another name, no target");
            }
            other.Dispose();
            runner.SetScript(default);

            user.Close();
            Assert.Single(user.GetSignalConnectionList(InputUser.SignalName.ActionStarted));   // the bridge alone stays
            Assert.Single(schemes.GetSignalConnectionList(InputUserControlSchemes.SignalName.ControlSchemeChanged));
        }
        finally
        {
            runner.Dispose();
            host.Free();
        }
    }

    private const string CountingConnections = @"
extends RefCounted
var counts := {}
func watch(o: Object, s: String) -> void:
	counts[s] = 0
	o.connect(s, func(_a = null, _b = null): counts[s] += 1)
func count(s: String) -> int:
	return counts[s]
";

    private static bool IsBridgeText(Variant callable, StringName signal) => callable.ToString().EndsWith($"::EventSignalMiddleman::{signal}", StringComparison.Ordinal);

    // Each owner's connections of a signal, as (own bridges by Godot's own name for them, everything else).
    private static (int Bridges, int Others) ConnectionsOf(GodotObject owner, StringName signal)
    {
        int bridges = 0, others = 0;
        foreach (var connection in owner.GetSignalConnectionList(signal))
            if (IsBridgeText(connection["callable"], signal)) bridges++;
            else others++;
        return (bridges, others);
    }

    private static IEnumerable<(GodotObject Owner, StringName Signal)> EveryBridgedSignal(InputUser user)
    {
        foreach (var signal in EnhancedInput.UserSignals) yield return (user, signal);
        foreach (var property in FeatureProperties)
        {
            var feature = FeatureOf(user, property);
            foreach (var signal in ((IUserFeature)feature).Signals) yield return (feature, signal);
        }
    }

    private static int DisconnectErrors(EngineErrorLog log)
        => log.Entries.Count(e => e.Message.Contains("Attempt to disconnect a nonexistent connection", StringComparison.Ordinal));

    // One user of two closes. Its own bridges stay on the user and on every feature, and its other connections end;
    // the other user's C# events and GDScript connections keep receiving. Disposing the closed user's features and
    // handle afterwards finds every bridge in place: no engine error.
    [Fact]
    public void OwnBridges_DeliverWhileOpen_StayAtClose_AndDisposeCleanly_ForEachUser()
    {
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var runners = new List<RefCounted>();
        try
        {
            var jump = Make.Action("jump");
            var context = Make.Context("game");
            context.Add(jump, InputSource.ForKey(Key.Space)).Rebindable("jump_key");
            var keys = InputControlScheme.Create("Keys", DeviceKinds.KeyboardMouse, new[] { "kbm" }, DeviceKinds.KeyboardMouse);
            var pad = InputControlScheme.Create("Pad", DeviceKinds.Joypad, new[] { "pad" }, DeviceKinds.Joypad);
            var config = new EnhancedInputConfig();
            config.Contexts.Add(context);
            config.ControlSchemes.Add(keys);
            config.ControlSchemes.Add(pad);
            var users = new[] { host.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = config }), host.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = config }) };
            var csharp = new Dictionary<string, int>();
            void Count(string key) => csharp[key] = csharp.GetValueOrDefault(key) + 1;
            var watched = new List<(InputUser User, GodotObject Owner, StringName Signal, RefCounted Runner)>();
            for (int u = 0; u < users.Length; u++)
            {
                var user = users[u];
                string tag = $"u{u}";
                user.ContextsChanged += () => Count($"{tag} contexts");
                user.ControlSchemes.ControlSchemeChanged += _ => Count($"{tag} schemes");
                user.Rebinding.BindingsChanged += () => Count($"{tag} bindings");
                foreach (var (owner, signal) in new (GodotObject, StringName)[]
                         {
                             (user, InputUser.SignalName.ContextsChanged),
                             (user.ControlSchemes, InputUserControlSchemes.SignalName.ControlSchemeChanged),
                             (user.Rebinding, InputUserRebinding.SignalName.BindingsChanged),
                         })
                {
                    var script = new GDScript { SourceCode = CountingConnections };
                    script.Reload();
                    var runner = new RefCounted();
                    runner.SetScript(script);
                    runner.Call("watch", owner, signal);
                    runners.Add(runner);
                    string key = $"{tag} delegate {signal}";
                    owner.Connect(signal, signal == InputUserControlSchemes.SignalName.ControlSchemeChanged
                        ? Callable.From<Variant>(_ => Count(key))   // the signal's one argument
                        : Callable.From(() => Count(key)));
                    watched.Add((user, owner, signal, runner));
                }
            }

            int pushed = 0;
            void Raise(InputUser user)
            {
                user.PushContext(Make.Context($"extra{pushed++}"));          // ContextsChanged: a context not yet active
                user.ControlSchemes.Active = user.ControlSchemes.Active == pad ? keys : pad;   // ControlSchemeChanged, through the relay
                user.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J)); // BindingsChanged, through the relay
            }
            foreach (var user in users) Raise(user);
            for (int u = 0; u < users.Length; u++)
                foreach (var kind in new[] { "contexts", "schemes", "bindings" })
                    Assert.True(csharp.GetValueOrDefault($"u{u} {kind}") > 0, $"u{u}: the C# {kind} event is delivered through the bridge");
            foreach (var (user, owner, signal, runner) in watched)
            {
                Assert.True(runner.Call("count", signal).AsInt32() > 0, $"{signal}: the GDScript connection receives");
                Assert.True(csharp.GetValueOrDefault($"u{Array.IndexOf(users, user)} delegate {signal}") > 0, $"{signal}: the C# delegate connection receives");
            }
            foreach (var user in users)
                foreach (var (owner, signal) in EveryBridgedSignal(user))
                    Assert.Equal(1, ConnectionsOf(owner, signal).Bridges);

            var closed = users[0];
            var features = FeatureProperties.Select(p => FeatureOf(closed, p)).ToList();
            closed.Close();
            foreach (var (owner, signal) in EveryBridgedSignal(closed))
                Assert.Equal((1, 0), ConnectionsOf(owner, signal));   // the bridge alone

            var open = users[1];
            var before = new Dictionary<string, int>(csharp);
            var gdBefore = watched.Where(w => w.User == open).ToDictionary(w => w.Signal.ToString(), w => w.Runner.Call("count", w.Signal).AsInt32());
            Raise(open);
            foreach (var kind in new[] { "contexts", "schemes", "bindings" })
                Assert.True(csharp.GetValueOrDefault($"u1 {kind}") > before.GetValueOrDefault($"u1 {kind}"), $"the open user's C# {kind} event still arrives");
            foreach (var w in watched.Where(w => w.User == open))
                Assert.True(w.Runner.Call("count", w.Signal).AsInt32() > gdBefore[w.Signal.ToString()], $"{w.Signal}: the open user's GDScript connection still receives");

            log.Clear();
            foreach (var feature in features) feature.Dispose();
            closed.Dispose();
            Assert.Equal(0, DisconnectErrors(log));
        }
        finally
        {
            foreach (var runner in runners) runner.Dispose();
            host.Free();
            OS.RemoveLogger(log);
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static List<string> CloseHostWithUsers(int count)
    {
        var problems = new List<string>();
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var users = Enumerable.Range(0, count).Select(_ => host.CreateUser(InputRoute.Manual())).ToList();
        foreach (var user in users)
        {
            user.ActionStarted += _ => { };
            user.ControlSchemes.ControlSchemeChanged += _ => { };
            user.Rebinding.RebindCaptureCanceled += (_, _) => { };
            user.ControlSchemes.Connect(InputUserControlSchemes.SignalName.ControlSchemeChanged, Callable.From<Variant>(_ => { }));
        }
        host.Free();   // host closure closes every user
        foreach (var user in users)
            foreach (var (owner, signal) in EveryBridgedSignal(user))
                if (ConnectionsOf(owner, signal) != (1, 0)) problems.Add($"{owner.GetClass()} {signal}: {ConnectionsOf(owner, signal)}");
        return problems;   // every handle and feature is left to the .NET collector
    }

    // Closing the host closes its users. Each keeps only its bridges, and handles and features left to the .NET
    // collector are finalized without a disconnect error (the finalizer form the engine-log gate failed on).
    [Fact]
    public void OwnBridges_StayAtHostClosure_AndFinalizeCleanly()
    {
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            var problems = new List<string>();
            for (int round = 0; round < 5; round++) problems.AddRange(CloseHostWithUsers(3));
            LifecycleBoundsTests.Collect();
            Assert.Empty(problems);
            Assert.Equal(0, DisconnectErrors(log));
        }
        finally { OS.RemoveLogger(log); }
    }
}
