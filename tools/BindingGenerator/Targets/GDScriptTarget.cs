using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using BindingGenerator.Core;

namespace BindingGenerator.Targets;

/// <summary>
/// GDScript (https://docs.godotengine.org/en/stable/tutorials/scripting/gdscript/gdscript_basics.html): type names as
/// GDScript writes them (int and float are 64-bit; Array[T], Dictionary[K, V], packed arrays), its reserved words, and
/// two files: the binding manifest (docs/bindings/gdscript.json, for the reference docs and parity reports) and the
/// named-values script for the plugin's enums (gei.gd, class_name GEI, members in CONSTANT_CASE).
/// </summary>
internal sealed class GDScriptTarget : IScriptTarget
{
    public const string ManifestPath = "docs/bindings/gdscript.json";
    private readonly string _addon;

    public GDScriptTarget(string addonRelative = "addons/godot_enhanced_input") => _addon = addonRelative;

    public string Name => "gdscript";

    public string ConstantsPath => _addon + "/Scripting/gei.gd";

    // The language's keywords, and the operators, constants and built-in type names it reserves (gdscript_basics,
    // "Keywords"). A method with one of these names cannot be declared or called by name in GDScript.
    public static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "if", "elif", "else", "for", "while", "match", "when", "break", "continue", "pass", "return", "class", "class_name", "extends", "is",
        "in", "as", "self", "super", "signal", "func", "static", "const", "enum", "var", "breakpoint", "preload", "await", "yield", "assert",
        "void", "and", "or", "not", "null", "true", "false", "bool", "int", "float",
    };

    public IEnumerable<Diagnostic> Validate(ApiModel model, Analyzer analyzer)
    {
        foreach (var type in model.Types)
        {
            var inherited = analyzer.InheritedGodotNames(type.Name);
            foreach (var m in type.Methods)
            {
                if (Reserved.Contains(m.Name))
                    yield return new Diagnostic(Severity.Error, "GD001", $"{type.Name}.{m.Name}: \"{m.Name}\" is reserved in GDScript.", m.Location);
                if (inherited.TryGetValue(m.Name, out var owner))
                    yield return new Diagnostic(Severity.Error, "GD002",
                        $"{type.Name}.{m.Name} hides {owner}.{m.Name}, which GDScript calls on every {owner}: rename it ([ScriptBind] or [ScriptManual]).", m.Location);
                foreach (var p in m.Parameters.Where(p => Reserved.Contains(p.Name)))
                    yield return new Diagnostic(Severity.Warning, "GD003", $"{type.Name}.{m.Name}: parameter \"{p.Name}\" is reserved in GDScript.", m.Location);
            }
        }
    }

    public SortedDictionary<string, string> Emit(ApiModel model)
        => new(StringComparer.Ordinal) { [ManifestPath] = Manifest(model), [ConstantsPath] = Constants(model) };

    /// <summary>A binding type as GDScript writes it.</summary>
    public static string TypeName(BindingType type, IReadOnlyDictionary<string, string>? enums = null) => type.Kind switch
    {
        VariantKind.Void => "void",
        VariantKind.Variant => type.Name ?? "Variant",
        VariantKind.Array when type.Element != null => $"Array[{TypeName(type.Element, enums)}]",
        VariantKind.Array => "Array",
        VariantKind.Dictionary when type.Element != null => $"Dictionary[{TypeName(type.Element, enums)}, {TypeName(type.Value!, enums)}]",
        VariantKind.Dictionary => "Dictionary",
        // An enum crosses as an int; scripts name its values through GEI when it is published there.
        VariantKind.Enum => "int",
        _ => type.Name ?? type.Kind.ToString(),
    };

    // ------------------------------------------------------------------
    //  Manifest
    // ------------------------------------------------------------------

    /// <summary>Every script method of every script-facing type, and every member scripts do not get, with why.</summary>
    public static string Manifest(ApiModel model)
    {
        var enums = model.Enums.ToDictionary(e => e.CSharpName, e => "GEI." + e.ScriptName, StringComparer.Ordinal);
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteString("$comment", "Written by tools/BindingGenerator (--write) from the C# API; checked by --check. Do not edit.");
            json.WriteString("language", "gdscript");
            json.WriteStartArray("types");
            foreach (var type in model.Types)
            {
                json.WriteStartObject();
                json.WriteString("name", type.Name);
                json.WriteString("extends", type.BaseType);
                json.WriteString("tier", type.Tier);
                json.WriteStartArray("methods");
                foreach (var m in type.Methods)
                {
                    json.WriteStartObject();
                    json.WriteString("name", m.Name);
                    if (m.IsProperty) json.WriteString("kind", m.Writable ? "property" : "read-only property");
                    json.WriteStartArray("parameters");
                    foreach (var p in m.Parameters)
                    {
                        json.WriteStartObject();
                        json.WriteString("name", p.Name);
                        json.WriteString("type", TypeName(p.Type));
                        if (p.Type.Kind == VariantKind.Enum) json.WriteString("enum", enums.GetValueOrDefault(p.Type.Name!) ?? p.Type.Name);
                        if (p.Accepts != null) json.WriteString("accepts", p.Accepts);
                        json.WriteEndObject();
                    }
                    json.WriteEndArray();
                    json.WriteString("returns", TypeName(m.Returns));
                    if (m.Returns.Kind == VariantKind.Enum) json.WriteString("returnsEnum", enums.GetValueOrDefault(m.Returns.Name!) ?? m.Returns.Name);
                    json.WriteString("binding", m.Origin switch
                    {
                        FormOrigin.Generated => "generated",
                        FormOrigin.Manual => "manual",
                        FormOrigin.ScriptOnly => "script-only",
                        FormOrigin.NotPublic => "not-public",
                        _ => "hand-written",
                    });
                    if (m.Tier != null) json.WriteString("tier", m.Tier);
                    if (m.Member != null) json.WriteString("member", m.Member);
                    if (m.Reason != null) json.WriteString("reason", m.Reason);
                    json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WriteStartArray("csharpOnly");
                foreach (var member in type.Members.Where(x => x.Class == MemberClass.CSharpOnly))
                {
                    json.WriteStartObject();
                    json.WriteString("member", member.Member);
                    json.WriteString("reason", member.Reason);
                    json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WriteEndObject();
            }
            json.WriteEndArray();
            // The enums gei.gd publishes, by script name and C# type (the tests check gei.gd's values against these).
            json.WriteStartArray("enums");
            foreach (var e in model.Enums)
            {
                json.WriteStartObject();
                json.WriteString("name", e.ScriptName);
                json.WriteString("csharp", e.CSharpName);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    // ------------------------------------------------------------------
    //  gei.gd
    // ------------------------------------------------------------------

    /// <summary>The named values of the [ScriptEnum] enums, as a GDScript class (GEI.ConflictPolicy.SWAP).</summary>
    public static string Constants(ApiModel model)
    {
        var text = new StringBuilder();
        text.Append("## Named values for the plugin's enums, for GDScript: pass GEI.ConflictPolicy.SWAP where a method takes a\n");
        text.Append("## policy, and compare GEI.TriggerPhase.TRIGGERED with what get_phase returns. Written from the C# enums by\n");
        text.Append("## tools/BindingGenerator (--write): do not edit by hand.\n");
        text.Append("class_name GEI\nextends Object\n");
        foreach (var e in model.Enums) // in the order ScriptBindings.cs lists them
        {
            text.Append('\n');
            if (e.Flags) text.Append("## Flags: combine with |.\n");
            text.Append("enum ").Append(e.ScriptName).Append(" {\n");
            foreach (var (name, value) in e.Members)
                text.Append('\t').Append(Naming.Constant(name)).Append(" = ").Append(value.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(",\n");
            text.Append("}\n");
        }
        return text.ToString();
    }
}
