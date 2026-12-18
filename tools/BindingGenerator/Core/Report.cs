using System.Text;
using BindingGenerator.Targets;

namespace BindingGenerator.Core;

/// <summary>Coverage and migration status of the bindings, for people.</summary>
internal static class Report
{
    public static string Summary(ApiModel model)
    {
        var methods = model.Types.SelectMany(t => t.Methods).ToList();
        var members = model.Types.SelectMany(t => t.Members).ToList();
        var hand = methods.Where(m => m.Origin == FormOrigin.HandWritten).ToList();
        return $"{model.Types.Count} script types, {members.Count} public members " +
               $"({members.Count(m => m.Class == MemberClass.Generated)} by the rules, {members.Count(m => m.Class == MemberClass.Manual)} manual, " +
               $"{members.Count(m => m.Class == MemberClass.CSharpOnly)} C# only); {methods.Count} script methods: " +
               $"{methods.Count(m => m.Origin == FormOrigin.Generated)} generated ({methods.Count(m => m.Origin == FormOrigin.Generated && m.Summary != null)} script-only entry points), {methods.Count(m => m.Origin == FormOrigin.Manual)} manual, " +
               $"{methods.Count(m => m.Origin == FormOrigin.ScriptOnly)} script-only, {methods.Count(m => m.Origin == FormOrigin.NotPublic)} not public but callable, " +
               $"{hand.Count} hand-written for members the rules cover " +
               $"({hand.Count(m => m.Reproduction == Reproduction.Exact)} exact forwarders, " +
               $"{hand.Count(m => m.Reproduction == Reproduction.ParameterNames)} forwarders with other parameter names, " +
               $"{hand.Count(m => m.Reproduction == Reproduction.EnumAsInt)} forwarders declaring int for an enum, " +
               $"{hand.Count(m => m.Reproduction == Reproduction.Attributes)} forwarders with other attributes, " +
               $"{hand.Count(m => m.Reproduction == Reproduction.Custom)} doing more than forwarding, " +
               $"{hand.Count(m => m.Reproduction == Reproduction.Signature)} with another signature); {model.Enums.Count} script enums.";
    }

    /// <summary>The members beside the generated API that Godot still registers for scripts, by rule (SB052's and SB053's exceptions).</summary>
    public static string Kept(IReadOnlyList<ScriptSurface.Exposed> kept)
        => kept.Count == 0 ? "" : $"{kept.Count} member(s) beside the generated API stay registered for scripts by rule ({string.Join(", ",
            kept.GroupBy(k => k.Kept).Select(g => $"{g.Count()}: {g.Key}"))}).";

    public static string Markdown(ApiModel model, IReadOnlyList<Diagnostic> diagnostics, IReadOnlyList<ScriptSurface.Exposed>? kept = null)
    {
        var text = new StringBuilder();
        text.Append("# Script binding report\n\n").Append(Summary(model)).Append("\n\n");
        text.Append("Hand-written methods for members the rules cover: **exact** ones the generator writes the same (delete and generate), ")
            .Append("**names** ones it writes with other parameter names, **custom** ones that do more than forward (mark the member ")
            .Append("[ScriptManual]), **signature** ones whose script signature differs from the member's.\n\n");
        if (diagnostics.Count > 0)
        {
            text.Append("## Diagnostics\n\n");
            foreach (var d in diagnostics) text.Append("- ").Append(d.ToString().Replace("|", "\\|", StringComparison.Ordinal)).Append('\n');
            text.Append('\n');
        }
        if (kept is { Count: > 0 })
        {
            text.Append("## Members kept registered beside the generated API\n\n").Append(Kept(kept)).Append("\n\n| Class | Member | Access | Reason |\n|---|---|---|---|\n");
            foreach (var k in kept.OrderBy(k => k.Type.ToDisplayString(), StringComparer.Ordinal).ThenBy(k => k.Member.Name, StringComparer.Ordinal))
                text.Append("| ").Append(k.Type.ToDisplayString()).Append(" | `").Append(k.Member.Name).Append("` | ")
                    .Append(k.Member.DeclaredAccessibility.ToString().ToLowerInvariant()).Append(" | ").Append(k.Kept).Append(" |\n");
            text.Append('\n');
        }
        foreach (var type in model.Types)
        {
            text.Append("## ").Append(type.Name).Append(" (").Append(type.BaseType).Append(")\n\n");
            text.Append("| Script method | Signature | Binding | C# member |\n|---|---|---|---|\n");
            foreach (var m in type.Methods)
            {
                var signature = $"({string.Join(", ", m.Parameters.Select(p => $"{p.Name}: {GDScriptTarget.TypeName(p.Type)}"))}) -> {GDScriptTarget.TypeName(m.Returns)}";
                var binding = m.Origin switch
                {
                    FormOrigin.HandWritten => "hand-written, " + m.Reproduction switch
                    {
                        Reproduction.Exact => "exact",
                        Reproduction.ParameterNames => "names",
                        Reproduction.EnumAsInt => "enum as int",
                        Reproduction.Attributes => "attributes",
                        Reproduction.Custom => "custom",
                        Reproduction.Signature => "signature",
                        _ => "",
                    },
                    FormOrigin.ScriptOnly => "script-only: " + m.Reason,
                    FormOrigin.NotPublic => "**not public** (" + m.Reason + ")",
                    var o => o.ToString().ToLowerInvariant(),
                };
                text.Append("| `").Append(m.Name).Append("` | `").Append(signature).Append("` | ").Append(binding).Append(" | ")
                    .Append(m.Member ?? "").Append(" |\n");
            }
            var csharp = type.Members.Where(m => m.Class == MemberClass.CSharpOnly).ToList();
            if (csharp.Count > 0)
            {
                text.Append("\nC# only: ");
                text.Append(string.Join("; ", csharp.Select(m => $"`{m.Member}` ({m.Reason})")));
                text.Append('\n');
            }
            text.Append('\n');
        }
        return text.ToString();
    }
}
