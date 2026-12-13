using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace BindingGenerator.Core;

/// <summary>
/// The plugin's stable diagnostic codes, from the InputDiagnosticCode enum and each member's [DiagnosticInfo(rule,
/// title)]: a static table (Generated/InputDiagnosticCodes.g.cs, with the validator's rule-id constants) and
/// docs/metadata/diagnostics.json. The check fails on a member without [DiagnosticInfo], a number or rule id used twice,
/// an empty title, a validator code outside the 1000s, and a code in the checked-in JSON that disappeared or changed its
/// rule: codes are a promise to tools, so they never move.
/// </summary>
internal static class DiagnosticCatalog
{
    private const string Ns = "GodotEnhancedInput.";
    public const string JsonPath = "docs/metadata/diagnostics.json";

    public sealed record Code(string Name, long Number, string Rule, string Title, string? Summary);

    public static List<Code> Read(SourceSet source, List<Diagnostic> diagnostics)
    {
        var c = source.Compilation;
        var codes = new List<Code>();
        var type = c.GetTypeByMetadataName(Ns + "InputDiagnosticCode");
        var info = c.GetTypeByMetadataName(Ns + "DiagnosticInfoAttribute");
        if (type == null || info == null) return codes;
        foreach (var field in type.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue))
        {
            string where = Where(field);
            long number = Convert.ToInt64(field.ConstantValue, System.Globalization.CultureInfo.InvariantCulture);
            var mark = field.GetAttributes().FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, info));
            if (mark is not { ConstructorArguments: [{ Value: string rule }, { Value: string title }] } || string.IsNullOrWhiteSpace(title))
            {
                diagnostics.Add(new Diagnostic(Severity.Error, "DG001", $"InputDiagnosticCode.{field.Name} needs [DiagnosticInfo(rule, title)].", where));
                continue;
            }
            if (number != 0 && string.IsNullOrWhiteSpace(rule))
                diagnostics.Add(new Diagnostic(Severity.Error, "DG001", $"InputDiagnosticCode.{field.Name} needs a rule id (kebab-case).", where));
            codes.Add(new Code(field.Name, number, rule, title, Summary(field)));
        }
        foreach (var g in codes.GroupBy(x => x.Number).Where(g => g.Count() > 1))
            diagnostics.Add(new Diagnostic(Severity.Error, "DG002", $"GEI{g.Key} is used by {string.Join(" and ", g.Select(x => x.Name))}: a number names one problem."));
        foreach (var g in codes.Where(x => x.Rule.Length > 0).GroupBy(x => x.Rule).Where(g => g.Count() > 1))
            diagnostics.Add(new Diagnostic(Severity.Error, "DG002", $"Rule id \"{g.Key}\" is used by {string.Join(" and ", g.Select(x => x.Name))}."));
        foreach (var x in codes.Where(x => x.Number != 0 && (x.Number < 1000 || x.Number > 9999)))
            diagnostics.Add(new Diagnostic(Severity.Error, "DG003", $"InputDiagnosticCode.{x.Name} = {x.Number} is outside 1000-9999 (1000s: validation, 2000s: running, then one range per area)."));

        // Numbering: the areas are 1000s, 2000s, 3000s… with no thousand skipped, and an area's codes run x001, x002… with no
        // gap, so a new code goes at the end of its range and a typo (GEI7777, or GEI2050 after GEI2005) cannot pass.
        var numbered = codes.Where(x => x.Number is >= 1000 and <= 9999).DistinctBy(x => x.Number).ToList();   // a duplicate is DG002
        var areas = numbered.GroupBy(x => x.Number / 1000).OrderBy(g => g.Key).ToList();
        for (int i = 0; i < areas.Count; i++)
        {
            long area = areas[i].Key;
            if (area != i + 1)
                diagnostics.Add(new Diagnostic(Severity.Error, "DG006", $"GEI{area}xxx skips the {i + 1}000s: a new area takes the next free thousand ({string.Join(", ", areas[i].Select(x => x.Name))})."));
            long expected = area * 1000 + 1;
            foreach (var x in areas[i].OrderBy(x => x.Number))
            {
                if (x.Number != expected)
                    diagnostics.Add(new Diagnostic(Severity.Error, "DG006", $"InputDiagnosticCode.{x.Name} = {x.Number}: the next code of its area is {expected} (codes run without gaps; add a code at the end of its range)."));
                expected = x.Number + 1;
            }
        }

        // Stability: every code the checked-in table lists is still there, with the same rule.
        var json = Path.Combine(source.Root, JsonPath);
        if (source.Root.Length > 0 && File.Exists(json))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(json));
            foreach (var old in document.RootElement.GetProperty("codes").EnumerateArray())
            {
                long number = old.GetProperty("number").GetInt64();
                string rule = old.GetProperty("rule").GetString() ?? "";
                var now = codes.FirstOrDefault(x => x.Number == number);
                if (now == null)
                    diagnostics.Add(new Diagnostic(Severity.Error, "DG005", $"GEI{number} ({rule}) is gone: tools may depend on it. Keep the member (mark it obsolete) rather than remove it."));
                else if (now.Rule != rule)
                    diagnostics.Add(new Diagnostic(Severity.Error, "DG005", $"GEI{number} was rule \"{rule}\" and is now \"{now.Rule}\": give the new rule a new number."));
            }
        }
        codes.Sort((a, b) => a.Number.CompareTo(b.Number));
        return codes;
    }

    public static void Emit(IReadOnlyList<Code> codes, string addonRelative, SortedDictionary<string, string> files)
    {
        if (codes.Count == 0) return;
        var cs = new StringBuilder();
        cs.Append("// <auto-generated>\n");
        cs.Append("//   Written by tools/BindingGenerator from InputDiagnosticCode's [DiagnosticInfo] attributes.\n");
        cs.Append("//   Do not edit. Change Runtime/InputDiagnosticCode.cs, then run: ").Append(CSharpBindingEmitter.Command).Append('\n');
        cs.Append("// </auto-generated>\n");
        cs.Append("namespace GodotEnhancedInput;\n\n");
        cs.Append("internal static partial class IssueRules\n{\n");
        foreach (var x in codes.Where(x => x.Number is >= 1000 and < 2000))
            cs.Append("    /// <summary>").Append(Xml(x.Summary ?? x.Title)).Append(" (GEI").Append(x.Number).Append(").</summary>\n")
              .Append("    public const string ").Append(x.Name).Append(" = ").Append(SymbolDisplay.FormatLiteral(x.Rule, true)).Append(";\n");
        cs.Append("}\n\n");
        cs.Append("public static partial class InputDiagnosticCodes\n{\n");
        cs.Append("    private static readonly (InputDiagnosticCode Code, string Rule, string Title)[] Table =\n    {\n");
        foreach (var x in codes)
            cs.Append("        (InputDiagnosticCode.").Append(x.Name).Append(", ").Append(SymbolDisplay.FormatLiteral(x.Rule, true))
              .Append(", ").Append(SymbolDisplay.FormatLiteral(x.Title, true)).Append("),\n");
        cs.Append("    };\n}\n");
        string path = $"{addonRelative}/{SourceSet.GeneratedFolder}/InputDiagnosticCodes{SourceSet.GeneratedSuffix}";
        files[path] = cs.ToString();
        files[path + ".uid"] = CSharpBindingEmitter.Uid(path) + "\n";

        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteString("$comment", "Written by tools/BindingGenerator from InputDiagnosticCode. Do not edit. A code never changes its number or rule.");
            json.WriteStartArray("codes");
            foreach (var x in codes.Where(x => x.Number != 0))
            {
                json.WriteStartObject();
                json.WriteString("code", "GEI" + x.Number);
                json.WriteNumber("number", x.Number);
                json.WriteString("name", x.Name);
                json.WriteString("rule", x.Rule);
                json.WriteString("title", x.Title);
                if (x.Summary != null && x.Summary != x.Title) json.WriteString("summary", x.Summary);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        files[JsonPath] = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n") + "\n";
    }

    // The member's <summary> as one line of text (crefs as their names).
    private static string? Summary(ISymbol symbol)
    {
        var xml = symbol.GetDocumentationCommentXml();
        if (string.IsNullOrWhiteSpace(xml)) return null;
        try
        {
            var summary = System.Xml.Linq.XElement.Parse(xml).Element("summary");
            if (summary == null) return null;
            foreach (var see in summary.Descendants("see").ToList())
                see.ReplaceWith((string?)see.Attribute("cref") is { } cref ? cref[(cref.LastIndexOf('.') + 1)..] : see.Value);
            return string.Join(" ", summary.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.');
        }
        catch (System.Xml.XmlException) { return null; }
    }

    private static string Xml(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static string Where(ISymbol symbol)
        => symbol.Locations.FirstOrDefault(l => l.IsInSource) is { } l ? $"{l.SourceTree!.FilePath}:{l.GetLineSpan().StartLinePosition.Line + 1}" : symbol.Name;
}
