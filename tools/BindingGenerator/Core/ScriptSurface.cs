using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace BindingGenerator.Core;

/// <summary>
/// What Godot registers for scripts on the plugin's classes, read from what Godot's own source generators emit: the
/// MethodName table lists every method a script can call, PropertyName every property and field a script can read or
/// write. Godot registers members whatever their C# access, so a nonpublic one is reachable from any script unless it is
/// marked <c>[IgnoreMember]</c>. Scripts use the public API (the snake_case bindings); every nonpublic member Godot
/// would register must carry that attribute (SB052; --migrate adds it).
/// <para>
/// One exception, by rule: the fields and properties of a <c>[Tool]</c> class (or of a class nested in one, which Godot
/// also runs in the editor). Godot saves and restores exactly the members it registers when the editor reloads the
/// assembly, so hiding them would reset a live editor instance's state on every rebuild. They are listed as kept
/// (<see cref="Exposed.Kept"/>), never reported; a [Tool] class's methods are hidden like any other.
/// </para>
/// <para>
/// A member the plugin calls by its Godot name (<c>CallDeferred(MethodName.X)</c>) then fails to compile (SB050): call
/// it through a delegate instead (<c>Callable.From(X).CallDeferred()</c>).
/// </para>
/// </summary>
internal static class ScriptSurface
{
    public const string IgnoreAttribute = "Godot.IgnoreMemberAttribute";

    public const string ToolAttribute = "Godot.ToolAttribute";

    /// <param name="Kept">Why the member stays registered (a [Tool] class's data, for the editor's reload), or null: hide it.</param>
    public sealed record Exposed(INamedTypeSymbol Type, ISymbol Member, string Kind, string? Kept = null);

    /// <summary>
    /// Godot runs a script in the editor when its class has [Tool] itself (not inherited) or is nested in such a class;
    /// checked against the engine's Script.IsTool() for every plugin script class.
    /// </summary>
    public static bool IsTool(INamedTypeSymbol type)
        => HasTool(type) || type.ContainingType is { } outer && HasTool(outer);

    private static bool HasTool(INamedTypeSymbol type) => type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == ToolAttribute);

    /// <summary>The nonpublic members of the plugin's classes that Godot registers for scripts.</summary>
    public static List<Exposed> NonPublic(CSharpCompilation built, IReadOnlyList<SyntaxTree> godotTrees)
    {
        var godot = new HashSet<SyntaxTree>(godotTrees);
        var found = new List<Exposed>();
        foreach (var type in Types(built.Assembly.GlobalNamespace))
        {
            foreach (var (table, kind) in new[] { ("MethodName", "method"), ("PropertyName", "property") })
            {
                var names = type.GetTypeMembers(table)
                    .Where(t => t.DeclaringSyntaxReferences.Any(r => godot.Contains(r.SyntaxTree)))
                    .SelectMany(t => t.GetMembers().OfType<IFieldSymbol>().Select(f => f.Name))
                    .ToHashSet(StringComparer.Ordinal);
                foreach (var member in type.GetMembers().Where(m => names.Contains(m.Name) && !IsGodotGenerated(m, godot)))
                {
                    if (member.DeclaredAccessibility == Accessibility.Public) continue;
                    if (kind == "method" ? member is not IMethodSymbol { MethodKind: MethodKind.Ordinary } : member is not (IPropertySymbol or IFieldSymbol)) continue;
                    if (member.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() is IgnoreAttribute or "Godot.ExportAttribute")) continue;
                    found.Add(new Exposed(type, member, kind, kind == "property" && IsTool(type) ? "[Tool] class: the editor's reload restores it" : null));
                }
            }
        }
        return found;
    }

    public static Diagnostic ToDiagnostic(Exposed e)
    {
        var location = e.Member.Locations.FirstOrDefault(l => l.IsInSource)?.GetLineSpan();
        return new Diagnostic(Severity.Error, "SB052",
            $"Godot lets scripts {(e.Kind == "method" ? "call" : "read and write")} {e.Member.DeclaredAccessibility.ToString().ToLowerInvariant()} " +
            $"{e.Type.Name}.{e.Member.Name}: mark it [IgnoreMember] (--migrate adds it).",
            location is { } l ? $"{l.Path}:{l.StartLinePosition.Line + 1}" : null);
    }

    private static bool IsGodotGenerated(ISymbol member, HashSet<SyntaxTree> godot)
        => member.DeclaringSyntaxReferences.All(r => godot.Contains(r.SyntaxTree));

    private static IEnumerable<INamedTypeSymbol> Types(INamespaceSymbol ns)
    {
        foreach (var member in ns.GetMembers())
        {
            if (member is INamespaceSymbol child)
                foreach (var t in Types(child)) yield return t;
            else if (member is INamedTypeSymbol type && type.Locations.Any(l => l.IsInSource))
                foreach (var t in WithNested(type)) yield return t;
        }
    }

    private static IEnumerable<INamedTypeSymbol> WithNested(INamedTypeSymbol type) => type.GetTypeMembers().SelectMany(WithNested).Prepend(type);
}
