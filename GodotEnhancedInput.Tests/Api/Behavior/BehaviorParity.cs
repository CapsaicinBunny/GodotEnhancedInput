using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Godot;

namespace GodotEnhancedInput.Tests.Api.Behavior;

/// <summary>
/// One row of the behavioral parity table: the same operation done from C# and from a real GDScript, each in a fresh
/// <see cref="ParityWorld"/> built the same way, then compared by <see cref="BehaviorParityTests"/>.
/// </summary>
/// <param name="Name">What the row checks, unique in the table.</param>
/// <param name="Covers">The snake_case members the GDScript calls, as <c>Type.member</c> (<c>InputUser.is_triggered</c>).</param>
/// <param name="Arrange">Run on both worlds before the operation (the same C# both times), or null.</param>
/// <param name="CSharp">The operation through the C# API. Its return value is compared with the script's; an
/// exception it throws means the script must refuse the call (see <see cref="BehaviorParityTests"/>).</param>
/// <param name="Gd">The body of <c>func run(w: Dictionary)</c>, GDScript, one statement per line, indented with four
/// spaces or a tab relative to the body. <c>w</c> holds the world's objects by name (<see cref="ParityWorld.Objects"/>).
/// It must <c>return</c> what it compares.</param>
/// <param name="Observe">What else must match after the operation (state the call changed), or null.</param>
/// <param name="Neutral">When C# throws: the value the script must return instead (null: any neutral value).</param>
public sealed record BehaviorCase(
    string Name,
    string[] Covers,
    Action<ParityWorld> Arrange,
    Func<ParityWorld, object> CSharp,
    string Gd,
    Func<ParityWorld, object> Observe = null,
    object Neutral = null)
{
    public override string ToString() => Name;
}

/// <summary>Builds rows: <c>Case.Same(…)</c>.</summary>
public static class Case
{
    /// <summary>A row covering one member.</summary>
    public static BehaviorCase Same(string covers, string name, Func<ParityWorld, object> cs, string gd,
                                    Action<ParityWorld> arrange = null, Func<ParityWorld, object> observe = null, object neutral = null)
        => new(name, new[] { covers }, arrange, cs, gd, observe, neutral);

    /// <summary>A row covering several members.</summary>
    public static BehaviorCase Many(string[] covers, string name, Func<ParityWorld, object> cs, string gd,
                                    Action<ParityWorld> arrange = null, Func<ParityWorld, object> observe = null, object neutral = null)
        => new(name, covers, arrange, cs, gd, observe, neutral);

    /// <summary>The value C# methods returning nothing compare as.</summary>
    public static readonly object Void = new VoidResult();

    private sealed class VoidResult
    {
        public override string ToString() => "void";
    }

    /// <summary>Runs a C# statement and answers <see cref="Void"/>: the script's call must return null.</summary>
    public static object Do(Action action)
    {
        action();
        return Void;
    }
}

/// <summary>
/// Marks a static method of <see cref="BehaviorCases"/> that yields rows. Each area keeps its rows in its own file
/// (<c>BehaviorCases.User.cs</c>…), so a new method adds a row next to its neighbours.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class CaseSetAttribute : Attribute;

/// <summary>The table: every <see cref="CaseSetAttribute"/> method's rows.</summary>
public static partial class BehaviorCases
{
    public static IReadOnlyList<BehaviorCase> All => _all.Value;

    private static readonly Lazy<IReadOnlyList<BehaviorCase>> _all = new(() =>
        typeof(BehaviorCases).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(m => m.GetCustomAttribute<CaseSetAttribute>() != null)
            .OrderBy(m => m.Name, StringComparer.Ordinal)
            .SelectMany(m => (IEnumerable<BehaviorCase>)m.Invoke(null, null)!)
            .ToList());
}

/// <summary>
/// A host with two users, two pads and a few actions, built the same way every time. Everything a row needs is here,
/// by name, for C# (fields) and for GDScript (<see cref="Objects"/>). A row that needs more adds it in its Arrange.
/// </summary>
public sealed class ParityWorld : IDisposable
{
    /// <summary>The profile id of the world's users: their files stay under <see cref="Scratch"/>.</summary>
    public const string ProfileId = "gei_behavior";
    /// <summary>Where the world's files go (GDScript: <c>w.scratch</c>); deleted before and after each side runs.</summary>
    public const string Scratch = "user://input/" + ProfileId;

    public readonly EnhancedInput Host = new() { IsMainHost = false, TickMode = TickMode.Manual };
    public readonly EnhancedInputAction Jump = Make.Action("jump");
    public readonly EnhancedInputAction Fire = Make.Action("fire");
    public readonly EnhancedInputAction Throttle = Make.Action("throttle", ActionValueKind.Axis1D);
    public readonly EnhancedInputAction Move = Make.Action("move", ActionValueKind.Axis2D);
    public readonly EnhancedInputMappingContext Game, Menu;
    public readonly InputUser User, Other;
    public readonly InputDeviceInfo Keyboard, Pad, Pad2;

    /// <summary>What GDScript sees as <c>w</c>: the objects above by snake_case name, plus what rows add.</summary>
    public readonly Godot.Collections.Dictionary Objects = new();

    private readonly List<IDisposable> _owned = new();
    private readonly List<Node> _nodes = new();
    private readonly List<InputUser> _users = new();

    public ParityWorld()
    {
        Game = Make.Context("game",
            Make.Bind(Jump, Key.Space), Make.Bind(Jump, InputSource.ForJoyButton(JoyButton.A)),
            Make.Bind(Fire, InputSource.ForMouseButton(MouseButton.Left)),
            Make.Bind(Throttle, InputSource.ForKeyAxis1D(Key.E, Key.Q)),
            Make.Bind(Move, InputSourcePath.Parse("wasd")));
        Menu = Make.Context("menu", Make.Bind(Jump, Key.Enter));
        Host.NotifyJoypadConnection(0, true, "parity-pad", "parity-serial-0", "Pad 0");
        Host.NotifyJoypadConnection(1, true, "parity-pad", "parity-serial-1", "Pad 1");
        Keyboard = Host.GetDevice("keyboard_mouse");
        Pad = Host.GetJoypadDevice(0);
        Pad2 = Host.GetJoypadDevice(1);
        User = NewUser("p1");
        Other = NewUser("p2");
        Add("host", Host).Add("user", User).Add("other", Other).Add("jump", Jump).Add("fire", Fire).Add("throttle", Throttle)
            .Add("move", Move).Add("game", Game).Add("menu", Menu).Add("keyboard", Keyboard).Add("pad", Pad).Add("pad2", Pad2)
            .Add("scratch", Scratch);
    }

    /// <summary>A manual-route user with the world's profile id, holding <see cref="Game"/>.</summary>
    public InputUser NewUser(string name)
    {
        var user = Track(Host.CreateUser(InputRoute.Manual(), new InputUserOptions { ProfileId = ProfileId }));
        user.Name = name;
        user.PushContext(Game);
        return user;
    }

    public ParityWorld Add(string name, Variant value)
    {
        Objects[name] = value;
        return this;
    }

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

    public T Dispose<T>(T thing) where T : IDisposable
    {
        _owned.Add(thing);
        return thing;
    }

    /// <summary>Presses (or lets go) a key for a user and ticks.</summary>
    public void Press(InputUser user, Key key, bool pressed, double tick = 1.0 / 60)
    {
        user.Feed(Rig.KeyEvent(key, pressed));
        Host.Tick(tick);
    }

    public void Tick(double delta = 1.0 / 60) => Host.Tick(delta);

    public void Dispose()
    {
        Objects.Clear();
        foreach (var thing in _owned) thing.Dispose();
        foreach (var node in _nodes)
            if (GodotObject.IsInstanceValid(node))
            {
                node.GetParent()?.RemoveChild(node);
                node.Free();
            }
        if (GodotObject.IsInstanceValid(Host)) Host.Free();
        foreach (var user in _users) user.Dispose();
        DeleteScratch();
    }

    public static void DeleteScratch()
    {
        var folder = ProjectSettings.GlobalizePath(Scratch);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }
}

/// <summary>
/// Turns what C# and GDScript return into one text, so a C# <c>List&lt;InputDeviceInfo&gt;</c> and a GDScript
/// <c>Array</c> of the same devices read alike. Objects are named by what identifies them in a world (a user's name,
/// a device's id, a resource's name), never by instance ids, which differ between the two worlds.
/// </summary>
public static class Describe
{
    public static string Of(object value) => Normalize(Write(value, 0));

    // Numbers that differ only by a host's or an object's instance number.
    private static string Normalize(string text)
        => Regex.Replace(Regex.Replace(text, @"@\d+", "@#"), @"#-?\d{4,}", "#id");

    private static string Write(object value, int depth)
    {
        if (depth > 8) return "…";
        switch (value)
        {
            case null: return "null";
            case Variant v: return Variant(v, depth);
            case string s: return Quote(s);
            case StringName sn: return Quote(sn.ToString());
            case NodePath np: return Quote(np.ToString());
            case bool b: return b ? "true" : "false";
            case Enum e: return Convert.ToInt64(e, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
            case float f: return Number(f);
            case double d: return Number(d);
            case sbyte or byte or short or ushort or int or uint or long or ulong:
                return Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
            case Godot.Collections.Dictionary gd: return Dict(gd.Select(kv => (Write(kv.Key, depth + 1), Write(kv.Value, depth + 1))));
            case Godot.Collections.Array ga: return List(ga.Select(x => Write(x, depth + 1)));
            case GodotObject o: return Object(o, depth);
            case IDictionary dict:
                var pairs = new List<(string, string)>();
                foreach (DictionaryEntry kv in dict) pairs.Add((Write(kv.Key, depth + 1), Write(kv.Value, depth + 1)));
                return Dict(pairs);
            case IEnumerable list when value is not string:
                var items = new List<string>();
                foreach (var x in list) items.Add(Write(x, depth + 1));
                return List(items);
            case Vector2 or Vector2I or Vector3 or Vector3I or Vector4 or Vector4I or Quaternion or Color or Rect2 or Rect2I or Transform2D or Transform3D or Basis:
                return Variant(VariantOf(value), depth);
            default:
                if (value.GetType().IsValueType && TryVariant(value, out var asVariant)) return Variant(asVariant, depth);
                return $"{value.GetType().Name}({value})";
        }
    }

    private static Variant VariantOf(object value)
        => (Variant)typeof(Variant).GetMethod(nameof(Godot.Variant.From))!.MakeGenericMethod(value.GetType()).Invoke(null, new[] { value })!;

    private static bool TryVariant(object value, out Variant variant)
    {
        try
        {
            variant = VariantOf(value);
            return true;
        }
        catch (TargetInvocationException)
        {
            variant = default;
            return false;
        }
        catch (ArgumentException)
        {
            variant = default;
            return false;
        }
    }

    private static string Variant(Variant v, int depth) => v.VariantType switch
    {
        Godot.Variant.Type.Nil => "null",
        Godot.Variant.Type.Bool => v.AsBool() ? "true" : "false",
        Godot.Variant.Type.Int => v.AsInt64().ToString(CultureInfo.InvariantCulture),
        Godot.Variant.Type.Float => Number(v.AsDouble()),
        Godot.Variant.Type.String or Godot.Variant.Type.StringName or Godot.Variant.Type.NodePath => Quote(v.AsString()),
        Godot.Variant.Type.Object => v.AsGodotObject() is { } o ? Object(o, depth) : "null",
        Godot.Variant.Type.Dictionary => Write(v.AsGodotDictionary(), depth),
        Godot.Variant.Type.Array => Write(v.AsGodotArray(), depth),
        Godot.Variant.Type.Vector2 => Vec(v.AsVector2().X, v.AsVector2().Y),
        Godot.Variant.Type.Vector3 => Vec(v.AsVector3().X, v.AsVector3().Y, v.AsVector3().Z),
        Godot.Variant.Type.Vector4 => Vec(v.AsVector4().X, v.AsVector4().Y, v.AsVector4().Z, v.AsVector4().W),
        Godot.Variant.Type.Quaternion => "Q" + Vec(v.AsQuaternion().X, v.AsQuaternion().Y, v.AsQuaternion().Z, v.AsQuaternion().W),
        Godot.Variant.Type.PackedStringArray => List(v.AsStringArray().Select(Quote)),
        Godot.Variant.Type.PackedInt32Array => List(v.AsInt32Array().Select(i => i.ToString(CultureInfo.InvariantCulture))),
        Godot.Variant.Type.PackedInt64Array => List(v.AsInt64Array().Select(i => i.ToString(CultureInfo.InvariantCulture))),
        Godot.Variant.Type.PackedFloat32Array => List(v.AsFloat32Array().Select(f => Number(f))),
        Godot.Variant.Type.PackedFloat64Array => List(v.AsFloat64Array().Select(Number)),
        Godot.Variant.Type.PackedByteArray => "bytes[" + v.AsByteArray().Length + "]",
        _ => $"{v.VariantType}({v})",
    };

    private static string Object(GodotObject o, int depth)
    {
        if (!GodotObject.IsInstanceValid(o)) return "<freed>";
        return o switch
        {
            InputUser u => $"InputUser({u.Name}{(u.IsOpen ? "" : ", closed")})",
            InputDeviceInfo d => $"Device({d.Id})",
            EnhancedInputAction a => $"Action({a.ResourceName})",
            EnhancedInputMappingContext c => $"Context({c.ResourceName})",
            EnhancedInput => "Host",
            InputEvent e => $"{e.GetClass()}({e.AsText()})",
            Resource r when !string.IsNullOrEmpty(r.ResourceName) => $"{r.GetClass()}({r.ResourceName})",
            _ => $"{o.GetType().Name}({o})",
        };
    }

    private static string Number(double d)
    {
        if (double.IsNaN(d)) return "nan";
        if (double.IsInfinity(d)) return d > 0 ? "inf" : "-inf";
        // Compared at float precision: C# floats cross into GDScript as doubles of the same value.
        var f = (float)d;
        return f == MathF.Round(f) && Math.Abs(f) < 1e7 ? ((long)f).ToString(CultureInfo.InvariantCulture) : f.ToString("G7", CultureInfo.InvariantCulture);
    }

    private static string Vec(params float[] parts) => "(" + string.Join(", ", parts.Select(p => Number(p))) + ")";
    private static string Quote(string s) => "\"" + s + "\"";
    private static string List(IEnumerable<string> items) => "[" + string.Join(", ", items) + "]";
    private static string Dict(IEnumerable<(string Key, string Value)> pairs)
        => "{" + string.Join(", ", pairs.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}: {p.Value}")) + "}";
}

/// <summary>Records every Godot signal of a world's objects, in order, from a GDScript that connects to each.</summary>
internal static class SignalTap
{
    public const string Source = """
        extends RefCounted

        var log: Array = []

        func tap(name: String, target: Object) -> void:
            for s in target.get_signal_list():
                var sig: String = s["name"]
                if sig.begins_with("_") or sig in ["script_changed", "property_list_changed", "changed", "setup_local_to_scene_requested", "ready", "renamed", "tree_entered", "tree_exiting", "tree_exited", "child_entered_tree", "child_exiting_tree", "child_order_changed", "replacing_by", "editor_description_changed", "editor_state_changed"]:
                    continue
                var tag := name + "." + sig
                match s["args"].size():
                    0: target.connect(sig, func(): log.append([tag]))
                    1: target.connect(sig, func(a): log.append([tag, a]))
                    2: target.connect(sig, func(a, b): log.append([tag, a, b]))
                    3: target.connect(sig, func(a, b, c): log.append([tag, a, b, c]))
                    4: target.connect(sig, func(a, b, c, d): log.append([tag, a, b, c, d]))
                    5: target.connect(sig, func(a, b, c, d, e): log.append([tag, a, b, c, d, e]))
                    _: push_error("SignalTap: %s has too many arguments" % tag)
        """;
}
