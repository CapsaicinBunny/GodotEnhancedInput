using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Operations;

namespace BindingGenerator.Core;

/// <summary>
/// SB059 (#169): the builders of the collections the generated script forms return put every value in through
/// <c>ScriptData</c>, which releases the variants it makes and the nested collections the builder hands over before the
/// builder returns. A builder is any plugin method returning a Godot <c>Array</c> or <c>Dictionary</c> that a generated
/// collection-returning script form calls or names, directly or through another builder. In one, the check rejects:
/// an implicit conversion to <c>Variant</c> (an untyped indexer, <c>Add</c> or initializer makes one that only the .NET
/// finalizer releases), a <c>Variant</c> made by hand, a Godot collection changed directly, <c>Put</c>/<c>Append</c>
/// of a collection or of a <c>Variant</c> the builder made (the <c>…Owned</c> forms release them), and a typed
/// collection built from collections (their wrappers would be left behind).
/// </summary>
internal static class ScriptBuilders
{
    private const string Helper = "GodotEnhancedInput.ScriptData";
    private const string Release = "GodotEnhancedInput.ScriptCollectionRelease";
    private static readonly HashSet<string> Mutators = new(StringComparer.Ordinal)
        { "Add", "AddRange", "Insert", "Append", "AppendArray", "PushBack", "PushFront", "Merge", "Fill", "Resize", "Assign", "Set" };

    /// <summary>Whether <paramref name="type"/> is a Godot Array or Dictionary, typed or not.</summary>
    public static bool IsCollection(ITypeSymbol? type)
        => type is INamedTypeSymbol { ContainingNamespace: var ns, Name: "Array" or "Dictionary" } && ns?.ToDisplayString() == "Godot.Collections";

    private static bool IsVariant(ITypeSymbol? type) => type?.ToDisplayString() == "Godot.Variant";

    private static bool InAddon(string path, string addonRelative)
        => path.Replace('\\', '/').StartsWith(addonRelative.TrimEnd('/') + "/", StringComparison.Ordinal);

    private static bool IsBindings(string path) => SourceSet.IsGenerated(path) && path.EndsWith(".Bindings" + SourceSet.GeneratedSuffix, StringComparison.Ordinal);

    /// <summary>The builders: plugin methods returning a Godot collection that a generated collection form reaches.</summary>
    public static IReadOnlyCollection<IMethodSymbol> Builders(CSharpCompilation built, string addonRelative)
    {
        var found = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var work = new Queue<IOperation>();
        foreach (var tree in built.SyntaxTrees.Where(t => InAddon(t.FilePath, addonRelative) && IsBindings(t.FilePath)))
        {
            var model = built.GetSemanticModel(tree);
            foreach (var method in tree.GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>())
                if (model.GetDeclaredSymbol(method) is { } symbol && IsCollection(symbol.ReturnType) && model.GetOperation(method) is { } body)
                    work.Enqueue(body);
        }
        while (work.Count > 0)
        {
            foreach (var target in Targets(work.Dequeue()))
            {
                var method = target.ReducedFrom ?? target.OriginalDefinition;
                if (!IsCollection(method.ReturnType) || method.ContainingType?.ToDisplayString() is Helper or Release) continue;
                var source = method.DeclaringSyntaxReferences.Where(r => InAddon(r.SyntaxTree.FilePath, addonRelative) && !SourceSet.IsGenerated(r.SyntaxTree.FilePath)).ToList();
                if (source.Count == 0 || !found.Add(method)) continue;
                foreach (var reference in source)
                    if (built.GetSemanticModel(reference.SyntaxTree).GetOperation(reference.GetSyntax()) is { } op)
                        work.Enqueue(op);
            }
        }
        return found;
    }

    // The methods an operation calls or names (a method group passed as a delegate).
    private static IEnumerable<IMethodSymbol> Targets(IOperation root)
    {
        foreach (var op in root.DescendantsAndSelf())
            switch (op)
            {
                case IInvocationOperation call: yield return call.TargetMethod; break;
                case IMethodReferenceOperation reference: yield return reference.Method; break;
            }
    }

    /// <summary>SB059 in <paramref name="built"/> (the plugin with Godot's generators run).</summary>
    public static IEnumerable<Diagnostic> Check(CSharpCompilation built, string addonRelative)
    {
        foreach (var builder in Builders(built, addonRelative).OrderBy(m => m.ToDisplayString(), StringComparer.Ordinal))
            foreach (var reference in builder.DeclaringSyntaxReferences)
            {
                var model = built.GetSemanticModel(reference.SyntaxTree);
                if (model.GetOperation(reference.GetSyntax()) is not { } body) continue;
                var parameters = builder.Parameters.ToHashSet(SymbolEqualityComparer.Default);
                foreach (var op in body.DescendantsAndSelf())
                {
                    if (Problem(op, parameters) is not { } problem) continue;
                    var span = op.Syntax.GetLocation().GetLineSpan();
                    yield return new Diagnostic(Severity.Error, "SB059", $"{builder.ContainingType.Name}.{builder.Name} builds a collection scripts get: {problem} (#169)",
                        $"{span.Path}:{span.StartLinePosition.Line + 1}");
                }
            }
    }

    private static string? Problem(IOperation op, HashSet<ISymbol?> parameters)
    {
        switch (op)
        {
            case IConversionOperation { IsImplicit: true, OperatorMethod: { } conversion } c when IsVariant(c.Type) && IsVariant(conversion.ReturnType):
                return $"it converts a {c.Operand.Type?.ToDisplayString() ?? "value"} to a Variant implicitly, and only the .NET finalizer would release that Variant: put it in with ScriptData.Put or Append.";
            case IInvocationOperation call:
            {
                var m = call.TargetMethod;
                var type = m.ContainingType?.ToDisplayString();
                if (type == "Godot.Variant" && m.Name is "From" or "CreateFrom" or "CreateTakingOwnershipOfDisposableValue" || type == "Godot.NativeInterop.VariantUtils")
                    return $"it makes a Variant with {m.ContainingType!.Name}.{m.Name}: put values in with ScriptData, which releases the Variants it makes.";
                if (IsCollection(m.ContainingType) && Mutators.Contains(m.Name))
                    return $"it changes a {m.ContainingType!.Name} with {m.Name} directly: use ScriptData's Put, Append and their Owned forms.";
                if (type == "GodotEnhancedInput.ScriptData" && m.Name is "Put" or "Append" && m.TypeArguments.Length == 1)
                {
                    var value = call.Arguments.LastOrDefault()?.Value;
                    while (value is IConversionOperation { IsImplicit: true, OperatorMethod: null } plain) value = plain.Operand;
                    if (IsCollection(m.TypeArguments[0]))
                        return $"it puts in a {m.TypeArguments[0].Name} with {m.Name}, which leaves its wrapper behind: use {m.Name}Owned for a collection the builder made.";
                    if (IsVariant(m.TypeArguments[0]) && !(value is IParameterReferenceOperation { Parameter: var p } && parameters.Contains(p)))
                        return $"it puts in a Variant it made with {m.Name}: use {m.Name}Owned, which releases it.";
                }
                return null;
            }
            case IPropertyReferenceOperation { Property.IsIndexer: true } indexer when IsCollection(indexer.Property.ContainingType)
                && indexer.Parent is ISimpleAssignmentOperation assignment && assignment.Target == indexer:
                return $"it sets a {indexer.Property.ContainingType.Name} entry directly: use ScriptData.Put or PutOwned.";
            case IObjectCreationOperation { Type: INamedTypeSymbol { IsGenericType: true } created } creation
                when IsCollection(created) && created.TypeArguments.Any(IsCollection) && creation.Arguments.Length > 0:
                return $"it builds a {created.Name} of collections from a list, which leaves each collection's wrapper behind: add each with AppendOwned.";
            default:
                return null;
        }
    }
}
