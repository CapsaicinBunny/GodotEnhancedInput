using System.Reflection;
using System.Text.RegularExpressions;
using Godot;

namespace GodotEnhancedInput.Tests.Api;

/// <summary>
/// GDScript validation (docs/gdscript.md, "Errors"): no snake_case method of the plugin lets a C# exception escape into
/// GDScript, whatever it is given. Every snake_case method of every GDScript-facing class is found by reflection (so a
/// method or class added later is covered without a change here) and called FROM GDSCRIPT (<c>target.callv(name,
/// args)</c>) with hostile arguments: all nulls, values of the wrong type, objects of the wrong class, and plausible
/// values; on a live object, on a dead one (a closed user, a released handle, a closed tester) and on one Godot made
/// (<c>Class.new()</c>, attached to nothing).
/// </summary>
/// <remarks>
/// How an escaped exception is seen: Godot's .NET interop catches an exception that leaves a C# method Godot called
/// (GDScript's call goes through the method's generated trampoline) and reports it with
/// <c>Godot.NativeInterop.ExceptionUtils.LogException</c> as an engine error whose text is the exception's
/// <c>ToString()</c>; GDScript just gets null back and nothing reaches the C# caller. So every call runs with an
/// <see cref="EngineErrorLog"/> (a <see cref="Logger"/> registered with <see cref="OS.AddLogger"/>) that records each
/// error Godot reports; an error raised by <c>ExceptionUtils.LogException</c>, or whose text is an exception's
/// (<c>System.ArgumentException: …</c>), is an escaped exception. The plugin's own reports (<c>GD.PushError</c>,
/// "[GodotEnhancedInput] …") are allowed, and checked for consistency: they name the method called, and the method
/// returns its neutral value (false, null, empty) when it reports one.
/// </remarks>
[Collection("Godot")]
public sealed class GdscriptValidationTests
{
    private const string CallerSource = """
        extends RefCounted

        func invoke(target, method: String, args: Array):
            return target.callv(method, args)

        func read(target, property: String):
            return target.get(property)

        func noop(_a = null, _b = null, _c = null):
            pass
        """;

    // The profile id of the users made here: a path argument and every profile file stay under user://input/<it>/.
    private const string ProfileId = "gei_validation";
    private const string ScratchFolder = "user://input/" + ProfileId;

    // ------------------------------------------------------------------
    //  Which classes and methods
    // ------------------------------------------------------------------

    /// <summary>The snake_case methods GDScript sees on <paramref name="type"/> (its own and its plugin bases').</summary>
    internal static List<MethodInfo> SnakeCase(Type type)
        => type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => !m.IsSpecialName && m.DeclaringType!.Assembly == typeof(EnhancedInput).Assembly && !m.IsGenericMethod)
            .Where(m => m.Name.Length > 0 && char.IsLower(m.Name[0]) && m.Name.All(c => char.IsLower(c) || char.IsDigit(c) || c == '_'))
            .OrderBy(m => m.Name, StringComparer.Ordinal).ThenBy(m => m.GetParameters().Length).ToList();

    /// <summary>The snake_case properties GDScript reads on <paramref name="type"/> (<c>user.control_schemes</c>, <c>user.physics</c>).</summary>
    internal static List<PropertyInfo> SnakeCaseProperties(Type type)
        => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && p.DeclaringType!.Assembly == typeof(EnhancedInput).Assembly)
            .Where(p => char.IsLower(p.Name[0]) && p.Name.All(c => char.IsLower(c) || char.IsDigit(c) || c == '_'))
            .OrderBy(p => p.Name, StringComparer.Ordinal).ToList();

    /// <summary>
    /// Every class GDScript can make or get with snake_case methods: public, concrete, a Godot object, in the plugin.
    /// </summary>
    private static List<Type> GdscriptTypes()
        => typeof(EnhancedInput).Assembly.GetTypes()
            .Where(t => t.IsPublic && !t.IsAbstract && typeof(GodotObject).IsAssignableFrom(t) && SnakeCase(t).Count > 0)
            .Where(t => t.GetCustomAttributes<ScriptPathAttribute>(inherit: false).Any())   // a script Godot knows: its own file
            .OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();

    // Classes whose snake_case methods are not called here, each with its reason. Everything else is.
    private static readonly Dictionary<Type, string> NotCalled = new()
    {
        // A rule's own functions: RuleCondition evaluates the rule with the runtime set (internal), and the scope is
        // never handed to a game; a scope made by Godot has no runtime and answers idle (each member checks it).
        // Still called below as a blank instance: listed here only so no live variant is required.
    };

    // ------------------------------------------------------------------
    //  The world each call runs in: a fresh one per call, so calls never see each other's changes
    // ------------------------------------------------------------------

    private sealed class World : IDisposable
    {
        public readonly EnhancedInput Host = new() { IsMainHost = false, TickMode = TickMode.Manual };
        public readonly EnhancedInputAction Jump = Make.Action("jump");
        public readonly EnhancedInputAction Move = Make.Action("move", ActionValueKind.Axis2D);
        public readonly EnhancedInputMappingContext Game;
        public readonly InputUser User, Closed;
        public readonly InputDeviceInfo Keyboard, Pad, GonePad;
        private readonly List<Node> _nodes = new();
        private readonly List<InputTester> _testers = new();
        private readonly List<InputUser> _users = new();

        public World()
        {
            Game = Make.Context("game", Make.Bind(Jump, Key.Space), Make.Bind(Move, InputSourcePath.Parse("wasd")));
            User = NewUser();
            Closed = NewUser();
            Keyboard = Host.GetDevice("keyboard_mouse");
            Host.NotifyJoypadConnection(2, true, "validation-pad", "validation-serial-2", "Pad");
            Pad = Host.GetJoypadDevice(2);
            Host.NotifyJoypadConnection(3, true, "validation-pad", "validation-serial-3", "Gone Pad");
            GonePad = Host.GetJoypadDevice(3);
            Host.NotifyJoypadConnection(3, false);
        }

        public InputUser NewUser()
        {
            var user = Track(Host.CreateUser(InputRoute.Manual(), new InputUserOptions { ProfileId = ProfileId }));
            user.PushContext(Game);
            return user;
        }

        // Every handle the world makes is disposed with it, on the main thread. A handle left to the .NET finalizer is
        // released on the finalizer's thread whenever it runs, and anything Godot reports then landed in whichever
        // call the sweep was making at the time (seen on Windows and macOS CI, never on Linux).
        public InputUser Track(InputUser user)
        {
            _users.Add(user);
            return user;
        }

        public T Own<T>(T node) where T : Node
        {
            _nodes.Add(node);
            return node;
        }

        public InputTester Own(InputTester tester)
        {
            _testers.Add(tester);
            return tester;
        }

        public void Dispose()
        {
            foreach (var tester in _testers) tester.Close();
            foreach (var node in _nodes)
                if (GodotObject.IsInstanceValid(node))
                {
                    node.GetParent()?.RemoveChild(node);
                    node.Free();
                }
            if (GodotObject.IsInstanceValid(Host)) Host.Free();
            foreach (var user in _users) user.Dispose();
        }
    }

    // How each class is had alive and dead. A class not listed is had only as Godot makes it (`Class.new()`).
    private delegate GodotObject Factory(World w);

    private static readonly Dictionary<Type, (Factory Live, Factory Dead)> Instances = new()
    {
        [typeof(EnhancedInput)] = (w => w.Host, null),
        [typeof(InputUser)] = (w => w.User, w => Closing(w, u => u)),
        [typeof(InputFrame)] = (w => w.User.Process, w => Closing(w, u => u.Physics)),
        [typeof(InputFrameSnapshot)] = (w => w.User.CaptureTick(), w => Closing(w, u => u.CaptureTick())),
        [typeof(InputUserLayouts)] = (w => w.User.Layouts, w => Closing(w, u => u.Layouts)),
        [typeof(InputUserPrompts)] = (w => w.User.Prompts, w => Closing(w, u => u.Prompts)),
        [typeof(InputUserControlSchemes)] = (w => w.User.ControlSchemes, w => Closing(w, u => u.ControlSchemes)),
        [typeof(InputUserView)] = (w => w.User.View, w => Closing(w, u => u.View)),
        [typeof(InputUserSensors)] = (w => w.User.Sensors, w => Closing(w, u => u.Sensors)),
        [typeof(InputUserRebinding)] = (w => w.User.Rebinding, w => Closing(w, u => u.Rebinding)),
        [typeof(InputUserProfiles)] = (w => w.User.Profiles, w => Closing(w, u => u.Profiles)),
        [typeof(InputUserOwnership)] = (w => w.User.Ownership, w => Closing(w, u => u.Ownership)),
        [typeof(InputUserHaptics)] = (w => w.User.Haptics, w => Closing(w, u => u.Haptics)),
        [typeof(InputUserRecording)] = (w => w.User.Recording, w => Closing(w, u => u.Recording)),
        [typeof(InputUserDiagnostics)] = (w => w.User.Diagnostics, w => Closing(w, u => u.Diagnostics)),
        [typeof(InputRebindSession)] = (w => w.User.Rebinding.BeginSession(), w => Closing(w, u => u.Rebinding.BeginSession())),
        [typeof(ContextHandle)] = (w => w.User.PushContext(Make.Context("extra")), w => Released(w.User.PushContext(Make.Context("extra")), h => h.Release())),
        [typeof(InputScope)] = (w => w.User.CreateScope(), w => Released(w.User.CreateScope(), s => s.Release())),
        [typeof(ActionSubscription)] = (w => w.User.On(w.Jump, ActionEvents.Triggered, _ => { }),
                                        w => Released(w.User.On(w.Jump, ActionEvents.Triggered, _ => { }), s => s.Release())),
        [typeof(InjectionHandle)] = (w => w.User.BeginInjection(w.Jump, true), w => Released(w.User.BeginInjection(w.Jump, true), h => h.Release())),
        [typeof(VirtualControlHandle)] = (w => w.User.HoldVirtualControl("touch", 1f), w => Released(w.User.HoldVirtualControl("touch", 1f), h => h.Release())),
        [typeof(InputRoute)] = (w => InputRoute.ForDevices(w.Pad), null),
        [typeof(InputDeviceInfo)] = (w => w.Keyboard, w => w.GonePad),
        [typeof(InputRouteConflict)] = (w => Conflict(w), null),
        [typeof(InputTester)] = (w => w.Own(new InputTester()), w => Released(w.Own(new InputTester()), t => t.Close())),
    };

    // A user's object, taken while the user is open, then the user closed.
    private static GodotObject Closing(World w, Func<InputUser, GodotObject> take)
    {
        var user = w.NewUser();
        var taken = take(user);
        user.Close();
        return taken;
    }

    private static GodotObject Released<T>(T handle, Action<T> release) where T : GodotObject
    {
        release(handle);
        return handle;
    }

    private static GodotObject Conflict(World w)
    {
        var exclusive = InputRoute.ForDevices(DeviceFilter.AnyJoypad);
        w.Track(w.Host.CreateUser(exclusive));
        w.User.TrySetRoute(exclusive, out var conflicts);
        return conflicts.Count > 0 ? conflicts[0] : null;
    }

    // A node that has a user: given the world's user (live) or a closed one (dead).
    private static GodotObject NodeWithUser(World w, Type type, bool live)
    {
        var node = w.Own((Node)Activator.CreateInstance(type)!);
        var user = type.GetProperty("User", BindingFlags.Public | BindingFlags.Instance);
        if (user?.CanWrite == true && user.PropertyType == typeof(InputUser))
            user.SetValue(node, live ? w.User : Closing(w, u => u));
        return node;
    }

    private static IEnumerable<(string Variant, Factory Make)> VariantsOf(Type type)
    {
        if (Instances.TryGetValue(type, out var known))
        {
            yield return ("live", known.Live);
            if (known.Dead != null) yield return ("dead", known.Dead);
        }
        else if (typeof(Node).IsAssignableFrom(type) && type.GetProperty("User")?.PropertyType == typeof(InputUser))
        {
            yield return ("live", w => NodeWithUser(w, type, live: true));
            yield return ("dead", w => NodeWithUser(w, type, live: false));
        }
        if (type.GetConstructor(Type.EmptyTypes) is { IsPublic: true })
            yield return ("blank", w => typeof(Node).IsAssignableFrom(type)
                ? w.Own((Node)Activator.CreateInstance(type)!)
                : (GodotObject)Activator.CreateInstance(type));
    }

    // ------------------------------------------------------------------
    //  Arguments
    // ------------------------------------------------------------------

    private enum Hostility { Nulls, WrongType, WrongObject, Plausible, UndefinedEnum, PropertyRead }

    // A number no enum here defines, for UndefinedEnum.
    private const int Undefined = 1_234_567;

    // A parameter that takes an enum: a C# enum (scripts pass any int for it), or an int a hand-written form documents as
    // one (an IntakeStage, a device kind, a trigger side).
    internal static bool TakesAnEnum(ParameterInfo p)
        => p.ParameterType.IsEnum || p.ParameterType == typeof(int) && p.Name is "stage" or "kind" or "side";

    private static Variant Argument(World w, GodotObject caller, ParameterInfo p, Hostility how)
    {
        var t = p.ParameterType;
        string name = p.Name ?? string.Empty;
        bool isPath = t == typeof(string) && (name.Contains("path") || name == "file");
        if (how == Hostility.Nulls) return default;
        if (how == Hostility.UndefinedEnum) return TakesAnEnum(p) ? Undefined : Plausible(w, caller, t, name);
        if (isPath) return how == Hostility.Plausible ? $"{ScratchFolder}/hostile.json" : $"{ScratchFolder}/../{ProfileId}/no/such/dir/x.json";
        switch (how)
        {
            case Hostility.WrongType:
                if (t == typeof(int) || t == typeof(long) || t == typeof(float) || t == typeof(double) || t.IsEnum) return -1;
                if (t == typeof(string) || t == typeof(StringName)) return "no_such_name";
                if (t == typeof(bool)) return "yes";
                if (t == typeof(Variant)) return "no_such_action";
                if (t == typeof(Godot.Collections.Array) || t.Name.StartsWith("Array`")) return new Godot.Collections.Array { 7, "x", default };
                if (t == typeof(Godot.Collections.Dictionary) || t.Name.StartsWith("Dictionary`")) return new Godot.Collections.Dictionary { ["bogus"] = 7 };
                return 7;   // an int where an object, a struct or a Callable is expected
            case Hostility.WrongObject:
                // An object of a class nobody expects, where any object is taken. Not to a parameter of a GodotObject
                // subclass: Godot's .NET call converts that argument with a cast before the method runs (an
                // InvalidCastException no method can catch), and GDScript's typed calls catch it at compile time.
                var foreign = new RefCounted();
                if (t == typeof(Variant) || t == typeof(GodotObject) || t == typeof(RefCounted)) return foreign;
                if (typeof(GodotObject).IsAssignableFrom(t)) return default;
                if (t == typeof(Godot.Collections.Array) || t.Name.StartsWith("Array`")) return new Godot.Collections.Array { foreign };
                if (t == typeof(Godot.Collections.Dictionary)) return new Godot.Collections.Dictionary { [foreign] = foreign };
                if (t == typeof(int) || t == typeof(long) || t.IsEnum) return int.MinValue;
                if (t == typeof(float) || t == typeof(double)) return double.NaN;
                if (t == typeof(string)) return "../\\:*?\"<>|";
                return foreign;
            default:
                return Plausible(w, caller, t, name);
        }
    }

    private static Variant Plausible(World w, GodotObject caller, Type t, string name)
    {
        if (t == typeof(Variant))
        {
            if (name.Contains("action")) return "jump";
            if (name.Contains("context")) return "game";
            if (name.Contains("event")) return "triggered";
            if (name.Contains("call")) return new Callable(caller, "noop");
            if (name.Contains("device")) return w.Keyboard;
            if (name.Contains("source")) return InputSource.ForKey(Key.J);
            if (name.Contains("value") || name.Contains("priority")) return 1;
            return default;
        }
        if (t == typeof(string)) return name.Contains("device") ? "keyboard_mouse" : name.Contains("name") || name.Contains("id") ? "jump" : "x";
        if (t == typeof(StringName)) return new StringName("x");
        if (t == typeof(bool)) return true;
        if (t == typeof(int) || t == typeof(long) || t.IsEnum) return name.Contains("milli") ? 10 : 1;
        if (t == typeof(float) || t == typeof(double)) return 0.5;
        if (t == typeof(Callable)) return new Callable(caller, "noop");
        if (t == typeof(Godot.Collections.Array) || t.Name.StartsWith("Array`")) return new Godot.Collections.Array();
        if (t == typeof(Godot.Collections.Dictionary) || t.Name.StartsWith("Dictionary`")) return new Godot.Collections.Dictionary();
        if (t == typeof(EnhancedInputAction)) return w.Jump;
        if (t == typeof(EnhancedInputMappingContext)) return w.Game;
        if (t == typeof(ActionBinding)) return w.Game.Bindings[0];
        if (t == typeof(InputUser)) return w.User;
        if (t == typeof(EnhancedInput)) return w.Host;
        if (t == typeof(InputDeviceInfo)) return w.Keyboard;
        if (t == typeof(InputRoute)) return InputRoute.Manual();
        if (t == typeof(InputEvent)) return Rig.KeyEvent(Key.Space, true);
        if (typeof(Node).IsAssignableFrom(t)) return Concrete(t) is { } node ? w.Own((Node)Activator.CreateInstance(node)!) : default;
        if (typeof(GodotObject).IsAssignableFrom(t)) return Concrete(t) is { } type ? (GodotObject)Activator.CreateInstance(type) : default;
        if (t.IsValueType)   // Vector2, Color, … at their default
            return (Variant)typeof(Variant).GetMethod(nameof(Variant.From))!.MakeGenericMethod(t).Invoke(null, new[] { Activator.CreateInstance(t) })!;
        return default;
    }

    // A class of t's that `new` can make: t, or its first concrete subclass.
    private static Type Concrete(Type t)
    {
        if (!t.IsAbstract && t.GetConstructor(Type.EmptyTypes) != null) return t;
        if (t == typeof(Viewport)) return typeof(SubViewport);
        if (t == typeof(Texture2D)) return typeof(ImageTexture);
        return t.Assembly.GetTypes().Concat(typeof(EnhancedInput).Assembly.GetTypes())
            .Where(s => s.IsSubclassOf(t) && !s.IsAbstract && s.IsPublic && s.GetConstructor(Type.EmptyTypes) != null)
            .OrderBy(s => s.FullName, StringComparer.Ordinal).FirstOrDefault();
    }

    // ------------------------------------------------------------------
    //  The sweep
    // ------------------------------------------------------------------

    // What a call returned is kept as a summary, not as the Variant: a returned handle (a user, a frame) held by this
    // static result stayed alive to the end of the run, and Godot reported each at exit as a leaked reference.
    private sealed record Call(string Type, string Variant, string Method, Hostility How, Variant.Type ResultType,
                               bool ResultIsNeutral, string ResultShown, string ResultText, Type ReturnType,
                               List<EngineErrorLog.Entry> Errors)
    {
        public override string ToString() => $"{Type}.{Method} ({Variant}, {How})";
    }

    private sealed class Sweep
    {
        public readonly List<Call> Calls = new();
        public readonly List<string> Setup = new();
        public readonly List<string> Teardown = new();
        public readonly List<string> OffMainThread = new();
        public long NodesBefore, NodesAfter;
        public int Classes;
    }

    private static readonly Lazy<Sweep> Result = new(Run);

    private static Sweep Run()
    {
        var sweep = new Sweep();
        var script = new GDScript { SourceCode = CallerSource };
        if (script.Reload() != Error.Ok) throw new InvalidOperationException("the caller script did not compile");
        DeleteScratch();   // a run that stopped half way left its files
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        sweep.NodesBefore = (long)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        try
        {
            using (var caller = new RefCounted())
            {
                caller.SetScript(script);
                foreach (var type in GdscriptTypes())
                {
                    sweep.Classes++;
                    var methods = SnakeCase(type);
                    foreach (var (variant, make) in VariantsOf(type))
                        foreach (var method in methods)
                            foreach (var how in Enum.GetValues<Hostility>().Where(h => h != Hostility.PropertyRead))
                            {
                                if (variant != "live" && how is Hostility.WrongType or Hostility.WrongObject or Hostility.UndefinedEnum) continue;
                                if (how == Hostility.UndefinedEnum && !method.GetParameters().Any(TakesAnEnum)) continue;
                                if (method.GetParameters().Length == 0 && how != Hostility.Plausible) continue;
                                var w = new World();
                                try
                                {
                                    GodotObject target;
                                    log.Clear();
                                    try { target = make(w); }
                                    catch (Exception e)
                                    {
                                        sweep.Setup.Add($"{type.Name} ({variant}): {e.GetType().Name}: {e.Message}");
                                        continue;
                                    }
                                    if (target == null)
                                    {
                                        sweep.Setup.Add($"{type.Name} ({variant}): no instance");
                                        continue;
                                    }
                                    var args = new Godot.Collections.Array(method.GetParameters().Select(p => Argument(w, caller, p, how)));
                                    log.Clear();
                                    using var result = caller.Call("invoke", target, method.Name, args);
                                    Record(sweep, Made(type.Name, variant, method.Name, how, result, method.ReturnType), log);
                                }
                                finally { TearDown(sweep, w, log, $"{type.Name}.{method.Name} ({variant}, {how})"); }
                            }
                    foreach (var (variant, make) in VariantsOf(type))
                        foreach (var property in SnakeCaseProperties(type))
                        {
                            var w = new World();
                            try
                            {
                                log.Clear();
                                var target = make(w);
                                if (target == null) continue;
                                log.Clear();
                                using var result = caller.Call("read", target, property.Name);
                                Record(sweep, Made(type.Name, variant, property.Name, Hostility.PropertyRead, result, property.PropertyType), log);
                            }
                            finally { TearDown(sweep, w, log, $"{type.Name}.{property.Name} ({variant}, {Hostility.PropertyRead})"); }
                        }
                }
            }
        }
        finally
        {
            OS.RemoveLogger(log);
            DeleteScratch();
        }
        sweep.NodesAfter = (long)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        // GEI_VALIDATION_DUMP=<file>: every call with its result and reports, one per line, to review by eye.
        if (System.Environment.GetEnvironmentVariable("GEI_VALIDATION_DUMP") is { Length: > 0 } dump)
            File.WriteAllLines(dump, sweep.Calls.Select(c =>
                $"{c.Type}\t{c.Method}\t{c.Variant}\t{c.How}\t{c.ResultType}\t{c.ResultShown}\t{string.Join(" | ", c.Errors.Select(e => FirstLine(e.Message)))}"));
        return sweep;
    }

    // A call's errors are those raised on the main thread while it ran. One raised on another thread (the finalizer
    // releasing an object some earlier test never disposed) is kept apart: it is not the call's report.
    private static Call Made(string type, string variant, string member, Hostility how, Variant result, Type returnType)
        => new(type, variant, member, how, result.VariantType, IsNeutral(result, returnType), Show(result), result.ToString(), returnType, null);

    private static void Record(Sweep sweep, Call call, EngineErrorLog log)
    {
        var entries = log.Entries;
        sweep.Calls.Add(call with { Errors = entries.Where(e => e.OnMainThread).ToList() });
        sweep.OffMainThread.AddRange(entries.Where(e => !e.OnMainThread).Select(e => $"during {call}: {FirstLine(e.Message)}"));
    }

    // Closing the world (its users, its host, its handles) reports nothing: a report here is a lifecycle error.
    private static void TearDown(Sweep sweep, World w, EngineErrorLog log, string after)
    {
        log.Clear();
        w.Dispose();
        foreach (var e in log.Entries)
        {
            if (!e.OnMainThread) sweep.OffMainThread.Add($"tearing down after {after}: {FirstLine(e.Message)}");
            else if (e.ErrorType == ErrorTypeError) sweep.Teardown.Add($"after {after}: {FirstLine(e.Message)}");
        }
        log.Clear();
    }

    private static void DeleteScratch()
    {
        var folder = ProjectSettings.GlobalizePath(ScratchFolder);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    // ------------------------------------------------------------------
    //  What is checked
    // ------------------------------------------------------------------

    private const string Prefix = "[GodotEnhancedInput] ";

    /// <summary>An error that is an exception Godot's interop caught at the boundary, not a report.</summary>
    internal static bool IsEscapedException(EngineErrorLog.Entry e)
        => e.Function.Contains("ExceptionUtils.LogException") || Regex.IsMatch(e.Message, @"^\s*System(\.\w+)*\.\w*Exception\b")
           || e.Message.Contains("CallViaTrampoline");

    [Fact]
    public void TheSweepCallsEveryGdscriptClass()
    {
        var sweep = Result.Value;
        Assert.Empty(sweep.Setup);
        var called = sweep.Calls.Select(c => c.Type).ToHashSet();
        var missing = GdscriptTypes().Where(t => !called.Contains(t.Name) && !NotCalled.ContainsKey(t)).Select(t => t.Name).ToList();
        Assert.Empty(missing);
        // Classes the parity test names are among them.
        foreach (var t in new[] { typeof(InputUser), typeof(EnhancedInput), typeof(InputUserControlSchemes), typeof(InputRebindSession), typeof(VirtualButton), typeof(InputDebugOverlay) })
            Assert.Contains(t.Name, called);
        // Every call ran (a call GDScript could not make is an engine error naming callv).
        var notRun = sweep.Calls.Where(c => c.Errors.Any(e => e.Message.Contains("callv") || e.Function == "callv")).Select(c => $"{c}: {c.Errors[0]}").ToList();
        Assert.Empty(notRun);
    }

    [Fact]
    public void NoSnakeCaseMethod_LetsAnExceptionEscapeIntoGDScript()
    {
        var escaped = Result.Value.Calls
            .SelectMany(c => c.Errors.Where(IsEscapedException).Select(e => $"{c}: {FirstLine(e.Message)} {Origin(e.Message)}"))
            .Distinct().ToList();
        Assert.True(escaped.Count == 0, $"{escaped.Count} exceptions escaped:\n" + string.Join("\n", escaped));
    }

    // Scripts pass enums as ints, so any number reaches a method that takes one, generated or hand-written. A number the
    // enum does not define is refused: the neutral value and an error that names the method, never used as if it were one.
    [Fact]
    public void AnUndefinedEnumValue_IsRefusedWithAReport()
    {
        var calls = Result.Value.Calls.Where(c => c.How == Hostility.UndefinedEnum).ToList();
        Assert.True(calls.Count >= 10, $"{calls.Count} calls with an undefined enum value");
        var problems = calls
            .Where(c => !c.ResultIsNeutral || !c.Errors.Any(e => !IsEscapedException(e) && e.ErrorType == ErrorTypeError))
            .Select(c => $"{c}: returned {c.ResultType} {c.ResultText} with {c.Errors.Count} error(s)")
            .Distinct().ToList();
        Assert.True(problems.Count == 0, $"{problems.Count} methods accept an undefined enum value:\n" + string.Join("\n", problems));
    }

    [Fact]
    public void ReportsNameTheirMethod_AndReturnTheNeutralValue()
    {
        var problems = new List<string>();
        foreach (var c in Result.Value.Calls)
        {
            // Errors only: a warning on the way (a file that is not a recording) is information, not the report.
            var reports = c.Errors.Where(e => !IsEscapedException(e) && e.ErrorType == ErrorTypeError).ToList();
            if (reports.Count == 0) continue;
            string name = QualifiedName(c);
            foreach (var r in reports)
            {
                if (!r.Message.StartsWith(Prefix)) problems.Add($"{c}: an error that is not the plugin's: {FirstLine(r.Message)}");
                else if (!Regex.IsMatch(r.Message, $@"(^|[^a-z_.]){Regex.Escape(name)}([^a-z_]|$)"))
                    problems.Add($"{c}: the report does not name {name}: {FirstLine(r.Message)}");
            }
            if (!c.ResultIsNeutral) problems.Add($"{c}: reported an error but returned {c.ResultType} {c.ResultText}");
        }
        problems = problems.Distinct().ToList();
        Assert.True(problems.Count == 0, $"{problems.Count} inconsistent reports:\n" + string.Join("\n", problems));
    }

    // InputDiagnosticCode's contract: tools read a refused call's problem by its code, not by parsing the message. So
    // every error the plugin reports for a refused script call carries one ("… (GEI2004)") and is raised on
    // InputDiagnosticCodes.Reported, not only logged as text. Found by the API and metadata foundations audit: most
    // script refusals are still plain GD.PushError text with no code.
    [Fact]
    public void EveryReportOfARefusedCall_CarriesAStableCode()
    {
        var uncoded = Result.Value.Calls
            .SelectMany(c => c.Errors.Where(e => !IsEscapedException(e) && e.ErrorType == ErrorTypeError && e.Message.StartsWith(Prefix))
                .Where(e => !Regex.IsMatch(FirstLine(e.Message), @"\(GEI\d{4}\)\s*$"))
                .Select(e => $"{QualifiedName(c)}: {FirstLine(e.Message)}"))
            .Select(line => Regex.Replace(line, @"\d+", "#"))
            .Distinct().Order(StringComparer.Ordinal).ToList();
        int methods = uncoded.Select(l => l[..l.IndexOf(':')]).Distinct().Count();
        Assert.True(uncoded.Count == 0, $"{uncoded.Count} kinds of report from {methods} script methods carry no diagnostic code:\n" + string.Join("\n", uncoded));
    }

    [Fact]
    public void ClosingEachWorld_ReportsNothing()
    {
        // Every handle the sweep made is disposed on the main thread, so an engine error from releasing one (a C#
        // event's signal connection already gone, say) is raised here, deterministically, and not later by the
        // finalizer into an unrelated call.
        var teardown = Result.Value.Teardown.Distinct().ToList();
        Assert.True(teardown.Count == 0, $"{teardown.Count} errors closing a world:\n" + string.Join("\n", teardown.Take(20)));
    }

    [Fact]
    public void TheSweepLeaksNoNodes()
    {
        var sweep = Result.Value;
        Assert.Equal(sweep.NodesBefore, sweep.NodesAfter);
    }

    // Godot's error types (ERR_HANDLER_*): GD.PushError's and engine errors are 0, warnings 1.
    private const int ErrorTypeError = 0;

    // How a report names the method: a feature's as GDScript reaches it ("control_schemes.lock"), the tester's as "tester.tick",
    // the rest by the method's name alone.
    private static string QualifiedName(Call c)
    {
        var type = typeof(EnhancedInput).Assembly.GetType("GodotEnhancedInput." + c.Type);
        if (type != null && typeof(IUserFeature).IsAssignableFrom(type))
            return System.Text.RegularExpressions.Regex.Replace(c.Type["InputUser".Length..], "(?<=.)([A-Z])", "_$1").ToLowerInvariant() + "." + c.Method;
        if (type == typeof(InputTester)) return "tester." + c.Method;
        return c.Method;
    }

    private static bool IsNeutral(Variant v, Type returnType)
    {
        if (returnType == typeof(void)) return true;
        if (returnType == typeof(int) || returnType == typeof(long) || returnType.IsEnum) return true;   // an Error code, a count
        return v.VariantType switch
        {
            Variant.Type.Nil => true,
            Variant.Type.Bool => !v.AsBool(),
            Variant.Type.Int => true,
            Variant.Type.Float => v.AsDouble() == 0,
            Variant.Type.String => v.AsString().Length == 0,
            Variant.Type.Object => v.AsGodotObject() == null,
            Variant.Type.Array => v.AsGodotArray().Count == 0,
            Variant.Type.Dictionary => true,   // a result record (its "ok" says it failed), or an absent value
            Variant.Type.PackedStringArray => v.AsStringArray().Length == 0,
            _ => true,   // a vector, a color, a quaternion: its idle value
        };
    }

    private static string Show(Variant v) => v.VariantType switch
    {
        Variant.Type.Nil => "null",
        Variant.Type.Object => v.AsGodotObject()?.GetType().Name ?? "null",
        Variant.Type.Dictionary => $"{{{v.AsGodotDictionary().Count} keys}}",
        Variant.Type.Array => $"[{v.AsGodotArray().Count}]",
        _ => v.ToString(),
    };

    private static string FirstLine(string s) => (s ?? "").Split('\n')[0].Trim();

    // The plugin frame an exception left from (the first stack line in the plugin's sources).
    private static string Origin(string s)
    {
        var line = (s ?? "").Split('\n').FirstOrDefault(l => l.Contains("addons/godot_enhanced_input"));
        return line == null ? "" : "[" + Regex.Replace(line.Trim(), @"^at\s+", "") + "]";
    }
}
