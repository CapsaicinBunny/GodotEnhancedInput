using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BindingGenerator.Core;

/// <summary>
/// The annotation maintenance (--annotate), kept apart from generation: it marks [IgnoreMember] on what Godot would
/// register for scripts beside the generated API (SB052, SB053). It is the one source edit the tool makes outside the
/// generated files, it runs only when asked, and --check and --write never call it. It edits nothing else.
/// </summary>
internal static class Annotations
{
    /// <summary>
    /// Marks every member SB052 or SB053 names [IgnoreMember] (with <c>using Godot;</c> in the file, or qualified): a
    /// line above the declaration, at its indentation. One mark per declaration (a field declaration with several names has one).
    /// </summary>
    public static List<string> HideRegistered(string root, GeneratorResult result)
    {
        var changes = new List<string>();
        var declarations = result.ToHide
            .SelectMany(e => e.Member.DeclaringSyntaxReferences.Take(1))
            .Select(r => (Path: r.SyntaxTree.FilePath, Node: Declaration(r.GetSyntax())))
            .Where(x => x.Node != null && !string.IsNullOrEmpty(x.Path))
            .GroupBy(x => x.Path);
        foreach (var file in declarations)
        {
            var full = Path.Combine(root, file.Key);
            var text = File.ReadAllText(full);
            var tree = CSharpSyntaxTree.ParseText(text);
            bool usesGodot = tree.GetCompilationUnitRoot().Usings.Any(u => u.Name?.ToString() == "Godot" && u.Alias == null && u.StaticKeyword == default);
            string attribute = usesGodot ? "[IgnoreMember]" : "[Godot.IgnoreMember]";
            var starts = file.Select(x => x.Node!.SpanStart).Distinct().OrderByDescending(p => p).ToList();
            foreach (var start in starts)
            {
                int lineStart = text.LastIndexOf('\n', start - 1) + 1;
                string indent = text[lineStart..start];
                if (indent.Trim().Length != 0) indent = new string(' ', indent.Length - indent.TrimStart().Length);
                text = text[..start] + attribute + "\n" + indent + text[start..];
            }
            File.WriteAllText(full, text);
            changes.Add($"marked {starts.Count} member(s) [IgnoreMember] in {file.Key}");
        }
        return changes;
    }

    // The declaration a member's attributes go on: a field's whole declaration, a property's, a method's.
    private static MemberDeclarationSyntax? Declaration(SyntaxNode node) => node switch
    {
        VariableDeclaratorSyntax v => v.Parent?.Parent as FieldDeclarationSyntax,
        MemberDeclarationSyntax m => m,
        _ => null,
    };
}
