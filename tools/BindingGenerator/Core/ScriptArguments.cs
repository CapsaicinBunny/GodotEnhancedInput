using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Operations;

namespace BindingGenerator.Core;

/// <summary>
/// SB060 (#169): a generated script form that takes a <c>Variant</c> disposes Godot's copy of it when it returns, and one
/// that takes a Godot collection (an <c>Array</c> or a <c>Dictionary</c>) disposes the managed wrapper Godot's glue made for
/// it, so nothing it hands that argument to may dispose it too. A Variant's second release throws in a game (Godot's
/// disposables tracker refuses it: "Disposable not registered"), and a struct copy disposed early leaves the form's own
/// copy dangling. The check follows every plugin method a generated form with such a parameter calls or names, directly
/// or through another such method, and rejects in one a <c>Dispose()</c> (or <c>?.Dispose()</c>) of such a parameter, or
/// a <c>using</c> of one.
/// </summary>
internal static class ScriptArguments
{
    // A Variant parameter (option B), or a Godot collection parameter whose glue-made wrapper the form disposes.
    private static bool IsReleased(ITypeSymbol? type)
        => type?.ToDisplayString() is "Godot.Variant" or "Godot.Collections.Array" or "Godot.Collections.Dictionary"
           || type is INamedTypeSymbol { IsGenericType: true } generic && generic.ConstructedFrom.ToDisplayString() is "Godot.Collections.Array<T>" or "Godot.Collections.Dictionary<TKey, TValue>";

    private static bool InAddon(string path, string addonRelative)
        => path.Replace('\\', '/').StartsWith(addonRelative.TrimEnd('/') + "/", StringComparison.Ordinal);

    private static bool IsBindings(string path) => SourceSet.IsGenerated(path) && path.EndsWith(".Bindings" + SourceSet.GeneratedSuffix, StringComparison.Ordinal);

    /// <summary>The plugin methods with a released parameter (a Variant or a Godot collection) that a generated form taking one reaches.</summary>
    public static IReadOnlyCollection<IMethodSymbol> Reached(CSharpCompilation built, string addonRelative)
    {
        var found = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var work = new Queue<IOperation>();
        foreach (var tree in built.SyntaxTrees.Where(t => InAddon(t.FilePath, addonRelative) && IsBindings(t.FilePath)))
        {
            var model = built.GetSemanticModel(tree);
            foreach (var method in tree.GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>())
                if (model.GetDeclaredSymbol(method) is { } symbol && symbol.Parameters.Any(p => IsReleased(p.Type)) && model.GetOperation(method) is { } body)
                    work.Enqueue(body);
        }
        while (work.Count > 0)
        {
            foreach (var target in Targets(work.Dequeue()))
            {
                var method = target.ReducedFrom ?? target.OriginalDefinition;
                // ScriptData's …Owned builders take a Variant the builder made, and own it by contract.
                if (!method.Parameters.Any(p => IsReleased(p.Type)) || method.ContainingType?.ToDisplayString() == "GodotEnhancedInput.ScriptData") continue;
                var source = method.DeclaringSyntaxReferences.Where(r => InAddon(r.SyntaxTree.FilePath, addonRelative) && !SourceSet.IsGenerated(r.SyntaxTree.FilePath)).ToList();
                if (source.Count == 0 || !found.Add(method)) continue;
                foreach (var reference in source)
                    if (built.GetSemanticModel(reference.SyntaxTree).GetOperation(reference.GetSyntax()) is { } op)
                        work.Enqueue(op);
            }
        }
        return found;
    }

    private static IEnumerable<IMethodSymbol> Targets(IOperation root)
    {
        foreach (var op in root.DescendantsAndSelf())
            switch (op)
            {
                case IInvocationOperation call: yield return call.TargetMethod; break;
                case IMethodReferenceOperation reference: yield return reference.Method; break;
            }
    }

    /// <summary>SB060 in <paramref name="built"/> (the plugin with Godot's generators run).</summary>
    public static IEnumerable<Diagnostic> Check(CSharpCompilation built, string addonRelative)
    {
        foreach (var method in Reached(built, addonRelative).OrderBy(m => m.ToDisplayString(), StringComparer.Ordinal))
            foreach (var reference in method.DeclaringSyntaxReferences)
            {
                var model = built.GetSemanticModel(reference.SyntaxTree);
                if (model.GetOperation(reference.GetSyntax()) is not { } body) continue;
                foreach (var op in body.DescendantsAndSelf())
                {
                    if (Disposed(op) is not { } parameter) continue;
                    var span = op.Syntax.GetLocation().GetLineSpan();
                    yield return new Diagnostic(Severity.Error, "SB060",
                        $"{method.ContainingType.Name}.{method.Name} disposes its parameter {parameter.Name} ({parameter.Type.ToDisplayString()}): the generated script form that passes it releases Godot's copy or wrapper when it returns, and a second release throws in a game (#169).",
                        $"{span.Path}:{span.StartLinePosition.Line + 1}");
                }
            }
    }

    // The released parameter an operation disposes: p.Dispose(), p?.Dispose(), using (p), using var x = p.
    private static IParameterSymbol? Disposed(IOperation op)
    {
        static IParameterSymbol? Parameter(IOperation? value)
        {
            while (value is IConversionOperation { IsImplicit: true } conversion) value = conversion.Operand;
            return value is IParameterReferenceOperation { Parameter: var p } && IsReleased(p.Type) ? p : null;
        }
        switch (op)
        {
            case IInvocationOperation { TargetMethod.Name: "Dispose", Instance: IConditionalAccessInstanceOperation }:
                return null;   // p?.Dispose(): reported at its IConditionalAccessOperation
            case IConditionalAccessOperation { Operation: var target, WhenNotNull: IInvocationOperation { TargetMethod.Name: "Dispose" } }:
                return Parameter(target);
            case IInvocationOperation { TargetMethod.Name: "Dispose", Instance: var instance }:
                return Parameter(instance);
            case IUsingOperation { Resources: var resources }:
                return resources is IVariableDeclarationGroupOperation group
                    ? group.Declarations.SelectMany(d => d.Declarators).Select(d => Parameter(d.Initializer?.Value)).FirstOrDefault(p => p != null)
                    : Parameter(resources);
            case IUsingDeclarationOperation { DeclarationGroup: var declarations }:
                return declarations.Declarations.SelectMany(d => d.Declarators).Select(d => Parameter(d.Initializer?.Value)).FirstOrDefault(p => p != null);
            default:
                return null;
        }
    }
}
