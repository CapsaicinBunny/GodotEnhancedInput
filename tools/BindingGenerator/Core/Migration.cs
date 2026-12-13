using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BindingGenerator.Core;

/// <summary>
/// The migration step (--migrate): deletes every hand-written method the generator writes the same (an exact forwarder:
/// same script signature, same attributes, a body that only forwards), with its doc comment, so that --write generates
/// it instead. It also deletes the forwarders that differ only where a script cannot tell: another parameter name
/// (script calls are positional) or int declared for an enum (an enum crosses to GDScript as an int either way; the
/// generated form names the enum in its hint). Nothing else is touched; run --write and the tests after it.
/// </summary>
internal static class Migration
{
    public static List<string> RemoveExactForwarders(string root, GeneratorResult result)
    {
        var exact = result.Model.Types.SelectMany(t => t.Methods)
            .Where(m => m.Origin == FormOrigin.HandWritten && m.Reproduction is Reproduction.Exact or Reproduction.ParameterNames or Reproduction.EnumAsInt && !m.IsProperty && m.Location != null)
            .Select(m => (Path: m.Location![..m.Location!.LastIndexOf(':')], Line: int.Parse(m.Location![(m.Location!.LastIndexOf(':') + 1)..], System.Globalization.CultureInfo.InvariantCulture), m.Name))
            .GroupBy(x => x.Path);
        var changes = new List<string>();
        foreach (var file in exact)
        {
            var full = Path.Combine(root, file.Key);
            var text = File.ReadAllText(full);
            var tree = CSharpSyntaxTree.ParseText(text);
            var lines = text.Split('\n').ToList();
            var remove = new List<(int Start, int End)>();
            foreach (var (_, line, name) in file)
            {
                var method = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .FirstOrDefault(m => m.Identifier.Text == name && m.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1 == line);
                if (method == null) continue;
                // From the first doc-comment or attribute line to the method's last line.
                int start = method.GetLocation().GetLineSpan().StartLinePosition.Line;
                var trivia = method.GetLeadingTrivia().FirstOrDefault(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || t.IsKind(SyntaxKind.SingleLineCommentTrivia));
                if (trivia != default) start = Math.Min(start, trivia.GetLocation().GetLineSpan().StartLinePosition.Line);
                if (method.AttributeLists.Count > 0) start = Math.Min(start, method.AttributeLists[0].GetLocation().GetLineSpan().StartLinePosition.Line);
                int end = method.GetLocation().GetLineSpan().EndLinePosition.Line;
                remove.Add((start, end));
            }
            foreach (var (start, end) in remove.OrderByDescending(r => r.Start))
            {
                lines.RemoveRange(start, end - start + 1);
                // One blank line between members: drop the blank line the method leaves behind.
                if (start < lines.Count && string.IsNullOrWhiteSpace(lines[start]) && start > 0 && (string.IsNullOrWhiteSpace(lines[start - 1]) || lines[start - 1].TrimEnd().EndsWith('{')))
                    lines.RemoveAt(start);
                else if (start < lines.Count && lines[start].Trim() == "}" && start > 0 && string.IsNullOrWhiteSpace(lines[start - 1]))
                    lines.RemoveAt(start - 1);
            }
            File.WriteAllText(full, string.Join('\n', lines));
            changes.Add($"removed {remove.Count} forwarder(s) from {file.Key}");
        }
        return changes;
    }
}
