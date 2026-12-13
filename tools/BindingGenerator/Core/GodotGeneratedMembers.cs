using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BindingGenerator.Core;

/// <summary>
/// Stand-ins for the members Godot's C# source generators add to every script class: the MethodName, PropertyName and
/// SignalName tables, and the event and backing_ field of each [Signal] delegate. The analysis does not run Godot's
/// generators, so without these the compilation has errors; with them, every remaining error is a real one, and the
/// check requires none. The stand-ins only declare names: they are compiled for that check, never read by the analysis.
/// </summary>
internal static class GodotGeneratedMembers
{
    public const string PathPrefix = "<godot-generated>/";

    public static IEnumerable<SyntaxTree> For(CSharpCompilation compilation, CSharpParseOptions options)
    {
        var godotObject = compilation.GetTypeByMetadataName("Godot.GodotObject");
        if (godotObject == null) yield break;
        var stubbed = SourceTypes(compilation.Assembly.GlobalNamespace)
            .Where(t => t.TypeKind == TypeKind.Class && Inherits(t, godotObject) && IsPartialAllTheWay(t))
            .ToList();
        var set = new HashSet<INamedTypeSymbol>(stubbed, SymbolEqualityComparer.Default);
        int i = 0;
        foreach (var type in stubbed)
            yield return CSharpSyntaxTree.ParseText(Emit(type, set), options, $"{PathPrefix}{i++}_{type.Name}.g.cs");
    }

    private static string Emit(INamedTypeSymbol type, HashSet<INamedTypeSymbol> stubbed)
    {
        // Explicit interface implementations (IFoo.Bar) are not script members.
        var members = type.GetMembers().Where(m => !m.IsImplicitlyDeclared && SyntaxFacts.IsValidIdentifier(m.Name)).ToList();
        var signals = type.GetTypeMembers()
            .Where(d => d.TypeKind == TypeKind.Delegate && d.Name.EndsWith("EventHandler", StringComparison.Ordinal)
                        && d.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "Godot.SignalAttribute"))
            .ToList();
        var tables = new (string Table, IEnumerable<string> Names)[]
        {
            ("MethodName", members.OfType<IMethodSymbol>().Where(m => m.MethodKind == MethodKind.Ordinary).Select(m => m.Name)),
            ("PropertyName", members.Where(m => m is IPropertySymbol { IsIndexer: false } or IFieldSymbol).Select(m => m.Name)),
            ("SignalName", signals.Select(d => d.Name[..^"EventHandler".Length])),
        };

        var body = new StringBuilder();
        foreach (var (table, names) in tables)
        {
            var baseTable = BaseWithTables(type.BaseType, stubbed) is { } b ? $" : {b.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}.{table}" : "";
            body.Append($"public new class {table}{baseTable} {{\n");
            foreach (var name in names.Distinct().Where(n => n != table))
                body.Append($"    public new static readonly global::Godot.StringName {Identifier(name)} = \"{name}\";\n");
            body.Append("}\n");
        }
        foreach (var d in signals)
        {
            string name = d.Name[..^"EventHandler".Length];
            if (type.GetMembers(name).Any()) continue;
            // Godot keeps the handlers in a backing_<Name> field, which plugin code may read.
            body.Append($"private {Identifier(d.Name)} backing_{name};\n");
            body.Append($"{Access(d.DeclaredAccessibility)} event {Identifier(d.Name)} {Identifier(name)} {{ add => backing_{name} += value; remove => backing_{name} -= value; }}\n");
        }

        // Wrap in the containing types and the namespace, as partial declarations.
        string text = body.ToString();
        for (var t = type; t != null; t = t.ContainingType)
            text = $"partial {Keyword(t)} {Identifier(t.Name)}{TypeParameters(t)} {{\n{text}}}\n";
        var ns = type.ContainingNamespace;
        return ns is { IsGlobalNamespace: false } ? $"namespace {ns.ToDisplayString()} {{\n{text}}}\n" : text;
    }

    // The nearest base class that has the tables: a Godot class (from metadata) or a source class this file also stubs.
    private static INamedTypeSymbol? BaseWithTables(INamedTypeSymbol? type, HashSet<INamedTypeSymbol> stubbed)
    {
        for (; type != null; type = type.BaseType)
            if (!type.Locations.Any(l => l.IsInSource) ? type.GetTypeMembers("MethodName").Any() : stubbed.Contains(type.OriginalDefinition))
                return type;
        return null;
    }

    private static IEnumerable<INamedTypeSymbol> SourceTypes(INamespaceSymbol ns)
    {
        foreach (var member in ns.GetMembers())
        {
            if (member is INamespaceSymbol child)
                foreach (var t in SourceTypes(child)) yield return t;
            else if (member is INamedTypeSymbol type && type.Locations.Any(l => l.IsInSource))
                foreach (var t in WithNested(type)) yield return t;
        }
    }

    private static IEnumerable<INamedTypeSymbol> WithNested(INamedTypeSymbol type)
        => type.GetTypeMembers().SelectMany(WithNested).Prepend(type);

    private static bool Inherits(INamedTypeSymbol type, INamedTypeSymbol baseType)
    {
        for (var t = type.BaseType; t != null; t = t.BaseType)
            if (SymbolEqualityComparer.Default.Equals(t, baseType)) return true;
        return false;
    }

    // Godot's generators need partial classes; a type that is not partial (or sits in one that is not) gets nothing.
    private static bool IsPartialAllTheWay(INamedTypeSymbol type)
    {
        for (var t = type; t != null; t = t.ContainingType)
            if (!t.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is TypeDeclarationSyntax d && d.Modifiers.Any(SyntaxKind.PartialKeyword)))
                return false;
        return true;
    }

    private static string Keyword(INamedTypeSymbol type)
    {
        var d = (TypeDeclarationSyntax)type.DeclaringSyntaxReferences.First().GetSyntax();
        return d is RecordDeclarationSyntax { ClassOrStructKeyword.RawKind: not 0 } r ? $"record {r.ClassOrStructKeyword.Text}" : d.Keyword.Text;
    }

    private static string TypeParameters(INamedTypeSymbol type)
        => type.TypeParameters.Length == 0 ? "" : "<" + string.Join(", ", type.TypeParameters.Select(p => Identifier(p.Name))) + ">";

    private static string Identifier(string name) => SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

    private static string Access(Accessibility a) => a switch
    {
        Accessibility.Public => "public",
        Accessibility.Internal => "internal",
        Accessibility.Protected => "protected",
        Accessibility.ProtectedOrInternal => "protected internal",
        Accessibility.ProtectedAndInternal => "private protected",
        _ => "private",
    };
}
