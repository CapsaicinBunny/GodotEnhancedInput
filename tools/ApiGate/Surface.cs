using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace GodotEnhancedInput.ApiGate;

/// <summary>
/// What Godot registers for scripts and saved files on each script class of the plugin, read from metadata: the
/// signals (with their arguments), the methods and properties Godot's source generators register (every one of them,
/// public or not, so the script-only forms count), each property's export attributes, and its default value as the
/// initializer that computes it. Script paths come from [ScriptPath]; their uids are read from the .uid files beside the
/// scripts when a source tree is given. Nothing is run.
/// </summary>
public sealed class Surface
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private readonly Assembly _assembly;
    private readonly Listing _listing;
    private readonly IlText _il;
    private readonly string _sourceRoot;

    public Surface(Assembly assembly, Listing listing, IlText il, string sourceRoot)
    {
        _assembly = assembly;
        _listing = listing;
        _il = il;
        _sourceRoot = sourceRoot;
    }

    /// <summary>The listing, and the full initializer of every default (Defaults.txt) for reviewing a changed one.</summary>
    public (string Surface, string Defaults) Describe()
    {
        var text = new StringBuilder();
        var defaults = new StringBuilder();
        var scripts = _assembly.GetTypes()
            .Select(t => (Type: t, Path: ScriptPath(t)))
            .Where(x => x.Path != null && x.Path.StartsWith("res://addons/godot_enhanced_input/", StringComparison.Ordinal))
            .OrderBy(x => x.Type.FullName, StringComparer.Ordinal);
        foreach (var (type, path) in scripts)
        {
            var flags = new List<string>();
            foreach (var a in type.GetCustomAttributesData().Where(a => a.AttributeType.Namespace == "Godot" && a.AttributeType.Name != "ScriptPathAttribute"))
                flags.Add(Attribute(a));
            text.Append($"script {Listing.Name(type)} : {(type.BaseType == null ? "-" : Listing.Name(type.BaseType))} {path}{Uid(path)} tier={_listing.TierOf(type)}");
            if (flags.Count > 0) text.Append(' ').Append(string.Join(" ", flags.Order(StringComparer.Ordinal)));
            text.Append('\n');

            var lines = new List<string>();
            foreach (var signal in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
                         .Where(t => t.GetCustomAttributesData().Any(a => a.AttributeType.FullName == "Godot.SignalAttribute")))
            {
                var invoke = signal.GetMethod("Invoke");
                string name = signal.Name.EndsWith("EventHandler", StringComparison.Ordinal) ? signal.Name[..^"EventHandler".Length] : signal.Name;
                lines.Add($"  signal {name}({string.Join(", ", invoke.GetParameters().Select(p => $"{Listing.Name(p.ParameterType)} {p.Name}"))})");
            }

            foreach (var name in Registered(type, "MethodName"))
                foreach (var m in type.GetMethods(Declared).Where(m => m.Name == name))
                    lines.Add($"  method {name}: {Access(m)}{(m.IsStatic ? "static " : "")}{Listing.Name(m.ReturnType)} ({string.Join(", ", m.GetParameters().Select(Parameter))})");

            var initializers = Initializers(type);
            foreach (var name in Registered(type, "PropertyName"))
            {
                MemberInfo member = (MemberInfo)type.GetProperty(name, Declared) ?? type.GetField(name, Declared);
                if (member == null) { lines.Add($"  property {name}: (no member)"); continue; }
                var (memberType, access) = member switch
                {
                    PropertyInfo p => (p.PropertyType, $"{(p.GetMethod != null ? Access(p.GetMethod) + "get " : "")}{(p.SetMethod != null ? Access(p.SetMethod) + "set" : "")}".Trim()),
                    FieldInfo f => (f.FieldType, (f.IsPublic ? "public" : f.IsFamily ? "protected" : f.IsAssembly ? "internal" : "private") + (f.IsInitOnly ? " readonly" : "")),
                    _ => (null, ""),
                };
                var attributes = member.GetCustomAttributesData().Where(a => a.AttributeType.Namespace == "Godot").Select(Attribute).Order(StringComparer.Ordinal);
                string line = $"  property {name}: {Listing.Name(memberType)} {access}";
                foreach (var a in attributes) line += " " + a;
                if (initializers.TryGetValue(name, out var init))
                {
                    line += " default " + Default(init);
                    defaults.Append($"{Listing.Name(type)}.{name} {Hash(init)}\n");
                    foreach (var instruction in init) defaults.Append("  ").Append(instruction).Append('\n');
                }
                lines.Add(line);
            }
            lines.Sort(StringComparer.Ordinal);
            foreach (var line in lines) text.Append(line).Append('\n');
        }
        return (text.ToString(), defaults.ToString());
    }

    private static string ScriptPath(Type type)
        => type.GetCustomAttributesData().FirstOrDefault(a => a.AttributeType.FullName == "Godot.ScriptPathAttribute")?.ConstructorArguments[0].Value as string;

    private string Uid(string path)
    {
        if (_sourceRoot == null) return "";
        string file = Path.Combine(_sourceRoot, path["res://".Length..]) + ".uid";
        return File.Exists(file) ? " " + File.ReadAllText(file).Trim() : " (no uid)";
    }

    // The names a generated nested class (MethodName, PropertyName) registers for this type itself.
    private static IEnumerable<string> Registered(Type type, string nested)
        => type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault(t => t.Name == nested) is { } names
            ? names.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly).Select(f => f.Name).Order(StringComparer.Ordinal)
            : Enumerable.Empty<string>();

    /// <summary>
    /// Each property's default, from the generated GetGodotPropertyDefaultValues (TOOLS builds), whose body is, per
    /// property, <c>T local = initializer; values.Add(PropertyName.X, Variant.From(local));</c>. A property's entry is
    /// its initializer's instructions and the Variant conversion, with nops and local slot numbers left out, so adding
    /// or removing another property changes no other entry.
    /// </summary>
    private Dictionary<string, List<string>> Initializers(Type type)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var method = type.GetMethod("GetGodotPropertyDefaultValues", Declared);
        if (method == null) return result;
        var body = _il.Decode(method.MetadataToken);
        if (body == null) return result;
        // The dictionary's construction (its capacity counts the properties): up to the first stloc after its newobj.
        int start = body.FindIndex(i => i.Text.StartsWith("newobj ", StringComparison.Ordinal) && i.Text.Contains("Dictionary`2<Godot.StringName,Godot.Variant>::.ctor", StringComparison.Ordinal));
        if (start < 0) return result;
        start = body.FindIndex(start, i => i.Text.StartsWith("stloc", StringComparison.Ordinal)) + 1;
        var segment = new List<IlText.Instruction>();
        string key = null;
        for (int k = start; k < body.Count; k++)
        {
            var decoded = body[k];
            string instruction = decoded.Text;
            if (instruction == "nop") continue;
            if (instruction.StartsWith("ldsfld ", StringComparison.Ordinal) && instruction.Contains("/PropertyName::", StringComparison.Ordinal))
            {
                key = instruction[(instruction.LastIndexOf("::", StringComparison.Ordinal) + 2)..];
                if (segment.Count > 0 && segment[^1].Text.StartsWith("ldloc", StringComparison.Ordinal)) segment.RemoveAt(segment.Count - 1);   // the dictionary
                continue;
            }
            if (key != null && instruction.StartsWith("callvirt ", StringComparison.Ordinal) && instruction.Contains("::Add(", StringComparison.Ordinal))
            {
                result[key] = WithDependencies(segment);
                segment = new List<IlText.Instruction>();
                key = null;
                continue;
            }
            segment.Add(decoded with { Text = LocalFree(instruction) });
        }
        return result;
    }

    // An initializer that reads a static field or calls a method of the plugin depends on what those compute: their
    // instructions are appended (static fields: what their static constructor stores; methods: their bodies), up to
    // three steps away, each once.
    private List<string> WithDependencies(List<IlText.Instruction> segment)
    {
        var result = segment.Select(x => x.Text).ToList();
        var seen = new HashSet<int>();
        var pending = segment.Where(x => x.Local != 0).Select(x => x.Local).ToList();
        for (int depth = 0; depth < 3 && pending.Count > 0; depth++)
        {
            var next = new List<int>();
            foreach (var token in pending)
            {
                if (!seen.Add(token)) continue;
                var body = _il.IsMethod(token) ? _il.Decode(token) : _il.StaticInitializer(token);
                if (body == null) continue;
                result.Add("// depends on " + _il.Token(token));
                result.AddRange(body.Where(x => x.Text != "nop").Select(x => LocalFree(x.Text)));
                next.AddRange(body.Where(x => x.Local != 0).Select(x => x.Local));
            }
            pending = next;
        }
        return result;
    }

    private static string LocalFree(string instruction)
    {
        foreach (var op in new[] { "stloc", "ldloca", "ldloc" })
            if (instruction.StartsWith(op + ".", StringComparison.Ordinal) || instruction.StartsWith(op + " ", StringComparison.Ordinal))
                return op;
        return instruction;
    }

    // A default as a value when its initializer is one constant, else as the hash of its instructions (Defaults.txt has them).
    private static string Default(List<string> init)
    {
        if (init.Count == 4 && init[1] == "stloc" && init[2] is "ldloca" or "ldloc" && init[3].StartsWith("call Godot.Variant Godot.Variant::", StringComparison.Ordinal))
        {
            string load = init[0], type = init[3][(init[3].LastIndexOf('<') + 1)..^1];
            string value = load switch
            {
                "ldnull" => "null",
                _ when load.StartsWith("ldc.i4.m1", StringComparison.Ordinal) => "-1",
                _ when load.StartsWith("ldc.i4.", StringComparison.Ordinal) && !load.StartsWith("ldc.i4.s", StringComparison.Ordinal) => load["ldc.i4.".Length..],
                _ when load.StartsWith("ldc.i4 ", StringComparison.Ordinal) || load.StartsWith("ldc.i4.s ", StringComparison.Ordinal)
                       || load.StartsWith("ldc.i8 ", StringComparison.Ordinal) || load.StartsWith("ldc.r8 ", StringComparison.Ordinal) => load[(load.IndexOf(' ') + 1)..],
                _ when load.StartsWith("ldc.r4 ", StringComparison.Ordinal) => load[(load.IndexOf(' ') + 1)..] + "f",
                _ when load.StartsWith("ldstr ", StringComparison.Ordinal) => load["ldstr ".Length..],
                "ldsfld String System.String::Empty" => "\"\"",
                _ when load.StartsWith("call !!0[] System.Array::Empty()<", StringComparison.Ordinal) => "[]",
                _ when load.StartsWith("newobj Void Godot.Collections.Array`1<", StringComparison.Ordinal) && load.EndsWith("::.ctor()", StringComparison.Ordinal) => "[]",
                _ when load.StartsWith("newobj Void Godot.Collections.Dictionary`2<", StringComparison.Ordinal) && load.EndsWith("::.ctor()", StringComparison.Ordinal) => "{}",
                _ => null,
            };
            if (value != null && type == "Boolean") value = value == "0" ? "false" : value == "1" ? "true" : value;
            if (value != null) return $"= {value} ({type})";
        }
        return "= il:" + Hash(init);
    }

    private static string Hash(List<string> instructions)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", instructions))))[..12];

    private static string Access(MethodBase m)
        => m.IsPublic ? "public " : m.IsFamily ? "protected " : m.IsFamilyOrAssembly ? "protected internal " : m.IsAssembly ? "internal " : m.IsFamilyAndAssembly ? "private protected " : "private ";

    private static string Parameter(ParameterInfo p)
    {
        string type = p.ParameterType.IsByRef ? (p.IsOut ? "out " : p.IsIn ? "in " : "ref ") + Listing.Name(p.ParameterType.GetElementType()) : Listing.Name(p.ParameterType);
        return $"{type} {p.Name}" + (p.HasDefaultValue ? " = " + Listing.Literal(p.RawDefaultValue) : "");
    }

    private static string Attribute(CustomAttributeData a)
    {
        var args = a.ConstructorArguments.Select(Value)
            .Concat(a.NamedArguments.Select(n => $"{n.MemberName}={Value(n.TypedValue)}"));
        string name = a.AttributeType.Name.EndsWith("Attribute", StringComparison.Ordinal) ? a.AttributeType.Name[..^"Attribute".Length] : a.AttributeType.Name;
        return $"[{name}({string.Join(", ", args)})]";
    }

    private static string Value(CustomAttributeTypedArgument v)
        => v.Value switch
        {
            IEnumerable<CustomAttributeTypedArgument> items => "{" + string.Join(", ", items.Select(Value)) + "}",
            Type t => "typeof(" + Listing.Name(t) + ")",
            _ => v.ArgumentType.IsEnum ? $"({Listing.Name(v.ArgumentType)}){Listing.Literal(v.Value)}" : Listing.Literal(v.Value),
        };
}
