using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace BindingGenerator.Core;

/// <summary>
/// The capability metadata of the plugin's own stages (modifiers, triggers, conditions, sequence steps), from their
/// [BuiltInStage(category, summary)]: a static C# table the runtime and editor read (Generated/BuiltInStages.g.cs, no
/// reflection at run time) and a JSON file for docs and tools (docs/metadata/stages.json). The check fails on a stage
/// type with no [BuiltInStage], an empty category or line, and a stage with no reference page under docs/reference.
/// Adding a stage is then its class and its page: every list that names stages comes from here.
/// </summary>
internal static class StageCatalog
{
    private const string Ns = "GodotEnhancedInput.";

    // The stage bases, in the order the table lists the kinds (the StageKind enum's names).
    private static readonly (string Base, string Kind)[] Bases =
    {
        ("InputModifier", "Modifier"), ("InputTrigger", "Trigger"), ("InputCondition", "Condition"), ("SequenceNode", "SequenceNode"),
    };

    public sealed record Stage(string Type, string Kind, string Category, string Summary, string? Location);

    public static List<Stage> Read(SourceSet source, List<Diagnostic> diagnostics)
    {
        var c = source.Compilation;
        var attribute = c.GetTypeByMetadataName(Ns + "BuiltInStageAttribute");
        var bases = Bases.Select(b => (Symbol: c.GetTypeByMetadataName(Ns + b.Base), b.Kind)).Where(b => b.Symbol != null).ToList();
        var stages = new List<Stage>();
        if (attribute == null || bases.Count == 0) return stages;
        foreach (var type in AllTypes(c.Assembly.GlobalNamespace))
        {
            if (type.TypeKind != TypeKind.Class || !type.Locations.Any(l => l.IsInSource)) continue;
            string? kind = null;
            for (var t = type.BaseType; t != null && kind == null; t = t.BaseType)
                kind = bases.FirstOrDefault(b => SymbolEqualityComparer.Default.Equals(t, b.Symbol)).Kind;
            var mark = type.GetAttributes().FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, attribute));
            string where = Where(type);
            if (kind == null)
            {
                if (mark != null) diagnostics.Add(new Diagnostic(Severity.Error, "ST004", $"{type.Name} is [BuiltInStage] but is not a modifier, trigger, condition or sequence step.", where));
                continue;
            }
            if (type.IsAbstract || type.DeclaredAccessibility != Accessibility.Public)
            {
                if (mark != null) diagnostics.Add(new Diagnostic(Severity.Error, "ST004", $"{type.Name} is [BuiltInStage] but is abstract or not public: lists cannot offer it.", where));
                continue;
            }
            if (mark == null)
            {
                diagnostics.Add(new Diagnostic(Severity.Error, "ST001",
                    $"{type.Name} is one of the plugin's {kind.ToLowerInvariant()}s but has no [BuiltInStage(category, summary)]: add it (lists, docs and the scheduler read it).", where));
                continue;
            }
            if (mark.ConstructorArguments is not [{ Value: string category }, { Value: string summary }]
                || string.IsNullOrWhiteSpace(category) || string.IsNullOrWhiteSpace(summary))
            {
                diagnostics.Add(new Diagnostic(Severity.Error, "ST002", $"{type.Name}'s [BuiltInStage] needs a category and a line saying what it does.", where));
                continue;
            }
            stages.Add(new Stage(type.Name, kind, category, summary, where));
        }
        stages.Sort((a, b) => Order(a).CompareTo(Order(b)) is var k && k != 0 ? k : string.CompareOrdinal(a.Type, b.Type));
        if (stages.GroupBy(s => s.Type).FirstOrDefault(g => g.Count() > 1) is { } twice)
            diagnostics.Add(new Diagnostic(Severity.Error, "ST005", $"Two stage types are named {twice.Key}: lists and pages tell stages apart by name."));

        // Every built-in stage has its reference page (docs/reference/<area>/<Type>.md), when the repository has them.
        var reference = Path.Combine(source.Root, "docs", "reference");
        if (source.Root.Length > 0 && Directory.Exists(reference))
        {
            var pages = Directory.EnumerateFiles(reference, "*.md", SearchOption.AllDirectories).Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.Ordinal);
            foreach (var stage in stages.Where(s => !pages.Contains(s.Type)))
                diagnostics.Add(new Diagnostic(Severity.Error, "ST003", $"{stage.Type} has no reference page: add docs/reference/<area>/{stage.Type}.md (and its toc entry).", stage.Location));
        }
        return stages;
    }

    private static int Order(Stage s) => Array.FindIndex(Bases, b => b.Kind == s.Kind);

    public static void Emit(IReadOnlyList<Stage> stages, string addonRelative, SortedDictionary<string, string> files)
    {
        if (stages.Count == 0) return;
        var cs = new StringBuilder();
        cs.Append("// <auto-generated>\n");
        cs.Append("//   Written by tools/BindingGenerator from the [BuiltInStage] attributes: the plugin's own stages.\n");
        cs.Append("//   Do not edit. Change a stage's [BuiltInStage(category, summary)], then run: ").Append(CSharpBindingEmitter.Command).Append('\n');
        cs.Append("// </auto-generated>\n");
        cs.Append("namespace GodotEnhancedInput;\n\n");
        cs.Append("internal static partial class BuiltInStages\n{\n");
        cs.Append("    /// <summary>Every built-in modifier, trigger, condition and sequence step, by kind then name.</summary>\n");
        cs.Append("    public static readonly BuiltInStageInfo[] All =\n    {\n");
        foreach (var s in stages)
            cs.Append("        new(typeof(").Append(s.Type).Append("), StageKind.").Append(s.Kind).Append(", ")
              .Append(SymbolDisplay.FormatLiteral(s.Category, true)).Append(", ").Append(SymbolDisplay.FormatLiteral(s.Summary, true)).Append("),\n");
        cs.Append("    };\n}\n");
        string path = $"{addonRelative}/{SourceSet.GeneratedFolder}/BuiltInStages{SourceSet.GeneratedSuffix}";
        files[path] = cs.ToString();
        files[path + ".uid"] = CSharpBindingEmitter.Uid(path) + "\n";

        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteString("$comment", "Written by tools/BindingGenerator from the [BuiltInStage] attributes. Do not edit.");
            json.WriteStartArray("stages");
            foreach (var s in stages)
            {
                json.WriteStartObject();
                json.WriteString("type", s.Type);
                json.WriteString("kind", s.Kind);
                json.WriteString("category", s.Category);
                json.WriteString("summary", s.Summary);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        files["docs/metadata/stages.json"] = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n") + "\n";
    }

    private static IEnumerable<INamedTypeSymbol> AllTypes(INamespaceSymbol root)
    {
        var stack = new Stack<INamespaceOrTypeSymbol>();
        stack.Push(root);
        while (stack.Count > 0)
            foreach (var member in stack.Pop().GetMembers())
            {
                if (member is INamedTypeSymbol t) { yield return t; stack.Push(t); }
                else if (member is INamespaceSymbol n) stack.Push(n);
            }
    }

    private static string Where(ISymbol symbol)
        => symbol.Locations.FirstOrDefault(l => l.IsInSource) is { } l ? $"{l.SourceTree!.FilePath}:{l.GetLineSpan().StartLinePosition.Line + 1}" : symbol.Name;
}
