using System.Globalization;
using System.Reflection;
using System.Text;
using Godot;

namespace GodotEnhancedInput.Tests.Compatibility;

/// <summary>
/// What a saved file of the plugin can hold, read from the code by reflection: every resource type (and every node
/// type a scene can hold) with its script path and uid, and every property Godot stores for it, with the enum numbers
/// a stored enum is saved as. Nothing here is listed by hand, so a new type or property is in the schema the moment it
/// exists.
/// </summary>
/// <remarks>
/// This file is also copied into the test project of an older version by tools/compat/capture-fixtures.sh, to
/// capture that version's schema and fixtures: it may use only Godot and reflection, never the plugin's API.
/// </remarks>
internal static class SavedSchema
{
    internal static Assembly Plugin => typeof(EnhancedInput).Assembly;

    internal const string AddonFolder = "res://addons/godot_enhanced_input/";

    /// <summary>One saved type: its C# name, script path, uid and stored properties.</summary>
    internal sealed record SavedType(string Name, bool IsNode, string Script, string Uid, List<SavedProperty> Properties);

    /// <summary>
    /// One stored property: its name, Godot type, and for an enum or flags property the names and numbers it is saved as
    /// (<see cref="EnumValues"/>, empty otherwise); for an object or array property the class it holds.
    /// </summary>
    internal sealed record SavedProperty(string Name, Variant.Type Type, string Holds, bool Flags, SortedDictionary<long, string> EnumValues, string Default = null);

    /// <summary>
    /// Every type a saved file can name: each concrete resource class of the plugin with a script (a sub-resource can be
    /// any of them), and each node class with a global name (the ones a scene can hold). Sorted by name.
    /// </summary>
    internal static List<Type> SavedTypes()
    {
        var types = new List<Type>();
        foreach (var type in Plugin.GetTypes())
        {
            if (type.IsAbstract || type.IsGenericType || type.GetConstructor(Type.EmptyTypes) == null) continue;
            // The add-on's own types only: the samples compile into the same assembly but ship apart from it.
            if (ScriptOf(type) is not { } script || !script.StartsWith(AddonFolder, StringComparison.Ordinal)) continue;
            bool resource = typeof(Resource).IsAssignableFrom(type);
            bool node = typeof(Node).IsAssignableFrom(type) && type.GetCustomAttribute<GlobalClassAttribute>() != null;
            if (resource || node) types.Add(type);
        }
        types.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return types;
    }

    /// <summary>
    /// The script Godot ties the type to: the one file named after it when the class is split over several (each part
    /// carries a script path), or null for a type without one.
    /// </summary>
    internal static string ScriptOf(Type type)
    {
        string only = null;
        foreach (var attribute in type.GetCustomAttributes<ScriptPathAttribute>(inherit: false))
        {
            if (attribute.Path.EndsWith("/" + type.Name + ".cs", StringComparison.Ordinal)) return attribute.Path;
            only ??= attribute.Path;
        }
        return only;
    }

    /// <summary>The schema of every saved type (<see cref="SavedTypes"/>).</summary>
    internal static List<SavedType> Read()
    {
        var all = new List<SavedType>();
        foreach (var type in SavedTypes())
        {
            var obj = (GodotObject)Activator.CreateInstance(type);
            try { all.Add(Describe(type, obj)); }
            finally { Free(obj); }
        }
        return all;
    }

    private static SavedType Describe(Type type, GodotObject obj)
    {
        string script = ScriptOf(type);
        var props = new List<SavedProperty>();
        foreach (var info in StoredProperties(obj))
        {
            var hint = (PropertyHint)(int)info["hint"];
            string hintString = (string)info["hint_string"];
            var kind = (Variant.Type)(int)info["type"];
            bool flags = hint == PropertyHint.Flags;
            var values = new SortedDictionary<long, string>();
            if (kind == Variant.Type.Int && (hint == PropertyHint.Enum || flags)) values = EnumValues(hintString, flags);
            string holds = kind switch
            {
                Variant.Type.Object => hint == PropertyHint.ResourceType || hint == PropertyHint.NodeType ? hintString : (string)info["class_name"],
                Variant.Type.Array or Variant.Type.Dictionary => hint == PropertyHint.TypeString || hint == PropertyHint.ArrayType || hint == PropertyHint.DictionaryType ? ElementClass(hintString) : "",
                _ => "",
            };
            if (HeldType(type, (string)info["name"]) is { } held) holds = held.Name;   // the C# class, where Godot only says "Resource"
            // The default matters as much as the name: Godot does not write a property that has its default value, so
            // a file saved with the default reads whatever the default is now.
            string name = (string)info["name"];
            props.Add(new SavedProperty(name, kind, holds ?? "", flags, values, SavedValues.Text(obj.Get(name)).Replace("\n", "\\n")));
        }
        props.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return new SavedType(type.Name, typeof(Node).IsAssignableFrom(type), script, UidOf(script), props);
    }

    /// <summary>
    /// The properties Godot stores for <paramref name="obj"/> that its script adds: storage usage, and not a property
    /// of the engine class beneath (resource_name, process_mode and the like).
    /// </summary>
    internal static IEnumerable<Godot.Collections.Dictionary> StoredProperties(GodotObject obj)
    {
        var native = new HashSet<string>();
        foreach (var p in ClassDB.ClassGetPropertyList(obj.GetClass())) native.Add((string)p["name"]);
        foreach (var p in obj.GetPropertyList())
        {
            string name = (string)p["name"];
            var usage = (PropertyUsageFlags)(long)p["usage"];
            if ((usage & PropertyUsageFlags.Storage) == 0 || (usage & (PropertyUsageFlags.Category | PropertyUsageFlags.Group | PropertyUsageFlags.Subgroup)) != 0) continue;
            // A name with a slash is the engine's (theme_override_*/..., metadata/...): none of the add-on's own has one.
            if (native.Contains(name) || name == "script" || name.Contains('/')) continue;
            yield return p;
        }
    }

    // "Bool,Axis1D:3,Axis2D" (enum: a name without a number takes the next one) or "A:1,B:2,C:4" (flags: without a
    // number, the next power of two).
    private static SortedDictionary<long, string> EnumValues(string hintString, bool flags)
    {
        var values = new SortedDictionary<long, string>();
        long next = flags ? 1 : 0;
        foreach (var part in hintString.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var pieces = part.Split(':');
            long value = pieces.Length > 1 && long.TryParse(pieces[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) ? n : next;
            values[value] = pieces[0].Trim();
            next = flags ? (value == 0 ? 1 : value << 1) : value + 1;
        }
        return values;
    }

    // "24/17:InputModifier" (an array of resources) -> InputModifier; "4:" -> String; "" -> "".
    private static string ElementClass(string hintString)
    {
        if (string.IsNullOrEmpty(hintString)) return "";
        int colon = hintString.LastIndexOf(':');
        if (colon >= 0 && colon < hintString.Length - 1) return hintString[(colon + 1)..];
        string head = colon >= 0 ? hintString[..colon] : hintString;
        int slash = head.IndexOf('/');
        if (slash >= 0) head = head[..slash];
        return int.TryParse(head, out int t) ? ((Variant.Type)t).ToString() : head;
    }

    /// <summary>
    /// The class a C# property holds: its type for a resource or node property, the element type for an
    /// Array&lt;T&gt;, the value type for a Dictionary&lt;K, V&gt;; null for anything else or a property C# does not declare.
    /// </summary>
    internal static Type HeldType(Type owner, string property)
    {
        var info = owner.GetProperty(property, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (info == null) return null;
        var t = info.PropertyType;
        if (typeof(GodotObject).IsAssignableFrom(t)) return t;
        if (t.IsGenericType && t.Namespace == "Godot.Collections")
        {
            var args = t.GetGenericArguments();
            var held = args[^1];
            return typeof(GodotObject).IsAssignableFrom(held) ? held : null;
        }
        return null;
    }

    /// <summary>The uid in the script's .uid file, or "" when it has none.</summary>
    internal static string UidOf(string script)
    {
        string path = script + ".uid";
        if (!Godot.FileAccess.FileExists(path)) return "";
        using var file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
        return file?.GetAsText().Trim() ?? "";
    }

    internal static void Free(GodotObject obj)
    {
        if (obj is Node node) node.Free();
        else obj.Dispose();
    }

    // ---- text form -------------------------------------------------------------------------------------------------

    /// <summary>
    /// The schema as text, one line per type and per property, sorted, so a diff shows exactly what changed:
    /// <c>resource Name script uid</c>, then <c>  Property Type [holds Class] [enum 0=A 1=B | flags 1=A 2=B] = default</c>.
    /// </summary>
    internal static string Write(IEnumerable<SavedType> types)
    {
        var text = new StringBuilder();
        foreach (var type in types)
        {
            text.Append(type.IsNode ? "node " : "resource ").Append(type.Name).Append(' ').Append(type.Script).Append(' ')
                .Append(string.IsNullOrEmpty(type.Uid) ? "-" : type.Uid).Append('\n');
            foreach (var p in type.Properties)
            {
                text.Append("  ").Append(p.Name).Append(' ').Append(p.Type);
                if (!string.IsNullOrEmpty(p.Holds)) text.Append(" holds ").Append(p.Holds);
                if (p.EnumValues.Count > 0)
                {
                    text.Append(p.Flags ? " flags" : " enum");
                    foreach (var pair in p.EnumValues) text.Append(' ').Append(pair.Key.ToString(CultureInfo.InvariantCulture)).Append('=').Append(pair.Value);
                }
                if (p.Default != null) text.Append(" = ").Append(p.Default);
                text.Append('\n');
            }
        }
        return text.ToString();
    }

    /// <summary>Reads text written by <see cref="Write"/>.</summary>
    internal static List<SavedType> Parse(string text)
    {
        var types = new List<SavedType>();
        SavedType current = null;
        foreach (var raw in text.Split('\n'))
        {
            if (raw.Length == 0 || raw.StartsWith('#')) continue;
            if (!raw.StartsWith("  ", StringComparison.Ordinal))
            {
                var head = raw.Split(' ');
                current = new SavedType(head[1], head[0] == "node", head[2], head[3] == "-" ? "" : head[3], new List<SavedProperty>());
                types.Add(current);
                continue;
            }
            string line = raw.Trim(), defaultValue = null;
            int eqSign = line.IndexOf(" = ", StringComparison.Ordinal);
            if (eqSign >= 0)
            {
                defaultValue = line[(eqSign + 3)..];
                line = line[..eqSign];
            }
            var parts = line.Split(' ');
            string holds = "";
            bool flags = false;
            var values = new SortedDictionary<long, string>();
            for (int i = 2; i < parts.Length; i++)
            {
                if (parts[i] == "holds") holds = parts[++i];
                else if (parts[i] is "enum" or "flags") flags = parts[i] == "flags";
                else
                {
                    int eq = parts[i].IndexOf('=');
                    values[long.Parse(parts[i][..eq], CultureInfo.InvariantCulture)] = parts[i][(eq + 1)..];
                }
            }
            current.Properties.Add(new SavedProperty(parts[0], Enum.Parse<Variant.Type>(parts[1]), holds, flags, values, defaultValue));
        }
        return types;
    }
}
