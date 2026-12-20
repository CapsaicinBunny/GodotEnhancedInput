using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace BindingGenerator.Core;

/// <summary>
/// What Godot registers for scripts on the plugin's classes, read from what Godot's own source generators emit: the
/// MethodName table lists every method a script can call, PropertyName every property and field a script can read or
/// write. Godot registers members whatever their C# access, so a nonpublic one is reachable from any script unless it is
/// marked <c>[IgnoreMember]</c>. Scripts use the public API (the snake_case bindings); every nonpublic member Godot
/// would register must carry that attribute (SB052; --annotate adds it).
/// <para>
/// One exception, by rule: the fields and properties of a <c>[Tool]</c> class (or of a class nested in one, which Godot
/// also runs in the editor). Godot saves and restores exactly the members it registers when the editor reloads the
/// assembly, so hiding them would reset a live editor instance's state on every rebuild. They are listed as kept
/// (<see cref="Exposed.Kept"/>), never reported; a [Tool] class's methods are hidden like any other.
/// </para>
/// <para>
/// And one by decision: a nonpublic member that itself carries <c>[ScriptReachable("reason")]</c> (on the member, not
/// its class), such as a callback the engine must call by name. It is listed as kept with that reason, and it must be
/// an entry of the approved list for each configuration that registers it (<see cref="Approvals"/>, SB055).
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
    /// <param name="Decided">
    /// Kept by a [ScriptReachable] decision (not by a rule): it must be an entry of the approved list for the configuration
    /// (<see cref="Approvals"/>, SB055).
    /// </param>
    public sealed record Exposed(INamedTypeSymbol Type, ISymbol Member, string Kind, string? Kept = null, bool Decided = false)
    {
        public DecidedMember ToDecided()
        {
            var location = Member.Locations.FirstOrDefault(l => l.IsInSource)?.GetLineSpan();
            return new DecidedMember(Signatures.TypeName(Type), Signatures.KindOf(Member), Member.Name, Signatures.Of(Member),
                location is { } l ? $"{l.Path}:{l.StartLinePosition.Line + 1}" : null);
        }
    }

    /// <summary>
    /// Godot runs a script in the editor when its class has [Tool] itself (not inherited) or is nested in such a class;
    /// checked against the engine's Script.IsTool() for every plugin script class.
    /// </summary>
    public static bool IsTool(INamedTypeSymbol type)
        => HasTool(type) || type.ContainingType is { } outer && HasTool(outer);

    private static bool HasTool(INamedTypeSymbol type) => type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == ToolAttribute);

    public const string ScriptApiAttribute = "GodotEnhancedInput.ScriptApiAttribute";

    /// <summary>
    /// The second surface (D12, extended to every class by the owner's U-A): the public C# members of the plugin's
    /// classes that Godot registers under their C# names, beside the generated snake_case API that scripts use. Each must
    /// be [IgnoreMember] (SB053), but for what Godot or the editor needs by that name: an engine callback (a <c>_</c>
    /// name, or an override of an engine member), an [Export] (the inspector, saved files), a virtual member (a
    /// subclass's override), a [Tool] class's data (the editor's reload), or one kept by a recorded decision
    /// ([ScriptReachable]). Those are kept, with the reason. The generated files (the script API itself) are not looked
    /// at; editor-only classes are left out by the caller (Generator.Shipped).
    /// </summary>
    public static List<Exposed> SecondSurface(CSharpCompilation built, IReadOnlyList<SyntaxTree> godotTrees)
    {
        var godot = new HashSet<SyntaxTree>(godotTrees);
        var found = new List<Exposed>();
        foreach (var type in Types(built.Assembly.GlobalNamespace))
        {
            foreach (var (table, kind) in new[] { ("MethodName", "method"), ("PropertyName", "property") })
            {
                var names = Table(type, table, godot);
                foreach (var member in type.GetMembers().Where(m => names.Contains(m.Name) && !IsGodotGenerated(m, godot)))
                {
                    if (member.DeclaredAccessibility != Accessibility.Public) continue;
                    if (kind == "method" ? member is not IMethodSymbol { MethodKind: MethodKind.Ordinary } : member is not (IPropertySymbol or IFieldSymbol)) continue;
                    if (member.DeclaringSyntaxReferences.Any(r => r.SyntaxTree.FilePath.EndsWith(SourceSet.GeneratedSuffix, StringComparison.Ordinal))) continue;
                    if (member.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == IgnoreAttribute)) continue;
                    var kept = KeptByName(type, member, kind, built.Assembly);
                    found.Add(new Exposed(type, member, kind, kept, Decided: kept != null && kept.StartsWith(AcceptedPrefix, StringComparison.Ordinal)));
                }
            }
        }
        return found;
    }

    public const string ReachableAttribute = "GodotEnhancedInput.ScriptReachableAttribute";

    // Why Godot or the editor needs a public member under its C# name, or null.
    private static string? KeptByName(INamedTypeSymbol type, ISymbol member, string kind, IAssemblySymbol plugin)
    {
        if (member.Name.StartsWith('_')) return "engine callback";
        if ((Reachable(member) ?? Reachable(type)) is { } reason) return AcceptedPrefix + reason;
        if (member.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "Godot.ExportAttribute")) return "[Export]";
        var overridden = member switch { IMethodSymbol m => (ISymbol?)m.OverriddenMethod, IPropertySymbol p => p.OverriddenProperty, _ => null };
        for (var o = overridden; o != null; o = o switch { IMethodSymbol m => m.OverriddenMethod, IPropertySymbol p => p.OverriddenProperty, _ => null })
            if (!SymbolEqualityComparer.Default.Equals(o.ContainingAssembly, plugin)) return "overrides an engine or .NET member";
        if (member.IsVirtual || member.IsAbstract || member.IsOverride) return "virtual";
        if (kind == "property" && IsTool(type)) return "[Tool] class: the editor's reload restores it";
        return null;
    }

    /// <summary>The start of the reason of a member kept by a [ScriptReachable] decision.</summary>
    public const string AcceptedPrefix = "accepted: ";

    // [ScriptReachable("reason")]: kept by an explicit, recorded decision.
    private static string? Reachable(ISymbol symbol)
        => symbol.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == ReachableAttribute)?.ConstructorArguments.FirstOrDefault().Value as string;

    private static HashSet<string> Table(INamedTypeSymbol type, string table, HashSet<SyntaxTree> godot)
        => type.GetTypeMembers(table)
            .Where(t => t.DeclaringSyntaxReferences.Any(r => godot.Contains(r.SyntaxTree)))
            .SelectMany(t => t.GetMembers().OfType<IFieldSymbol>().Select(f => f.Name))
            .ToHashSet(StringComparer.Ordinal);

    private static Diagnostic ToSecondSurfaceDiagnostic(Exposed e)
    {
        var location = e.Member.Locations.FirstOrDefault(l => l.IsInSource)?.GetLineSpan();
        return new Diagnostic(Severity.Error, "SB053",
            $"Godot lets scripts {(e.Kind == "method" ? "call" : "read and write")} {e.Type.Name}.{e.Member.Name} under its C# name, beside the " +
            "generated script API: mark it [IgnoreMember] (--annotate adds it).",
            location is { } l ? $"{l.Path}:{l.StartLinePosition.Line + 1}" : null);
    }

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
                    if (!IsNonPublic(member)) continue;
                    if (kind == "method" ? member is not IMethodSymbol { MethodKind: MethodKind.Ordinary } : member is not (IPropertySymbol or IFieldSymbol)) continue;
                    if (member.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() is IgnoreAttribute or "Godot.ExportAttribute")) continue;
                    // A recorded decision on the member itself ([ScriptReachable] on it, never inherited from its class)
                    // keeps it: a callback the engine calls by name, say. One member at a time, each with its reason.
                    bool tool = kind == "property" && IsTool(type);
                    string? kept = tool ? "[Tool] class: the editor's reload restores it"
                        : Reachable(member) is { } reason ? AcceptedPrefix + reason : null;
                    found.Add(new Exposed(type, member, kind, kept, Decided: !tool && kept != null));
                }
            }
        }
        return found;
    }

    public static Diagnostic ToDiagnostic(Exposed e)
    {
        if (!IsNonPublic(e.Member)) return ToSecondSurfaceDiagnostic(e);
        var location = e.Member.Locations.FirstOrDefault(l => l.IsInSource)?.GetLineSpan();
        var what = e.Member.DeclaredAccessibility != Accessibility.Public ? $"{Signatures.Access(e.Member.DeclaredAccessibility)} {e.Type.Name}.{e.Member.Name}"
            : $"{e.Type.Name}.{e.Member.Name} through its nonpublic accessor";
        return new Diagnostic(Severity.Error, "SB052",
            $"Godot lets scripts {(e.Kind == "method" ? "call" : "read and write")} {what}: mark it [IgnoreMember] (--annotate adds it).",
            location is { } l ? $"{l.Path}:{l.StartLinePosition.Line + 1}" : null);
    }

    /// <summary>
    /// Nonpublic for scripts: the member's access, or for a property either accessor's (a public getter beside a private
    /// setter lets scripts write what C# cannot), as the built check reads each trampoline's accessor.
    /// </summary>
    public static bool IsNonPublic(ISymbol member)
        => member.DeclaredAccessibility != Accessibility.Public
           || member is IPropertySymbol p && (p.GetMethod is { DeclaredAccessibility: not Accessibility.Public } || p.SetMethod is { DeclaredAccessibility: not Accessibility.Public });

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
