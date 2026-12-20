using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace BindingGenerator.Core;

/// <summary>
/// The add-on's signals, emitted the one approved way (#169). For every <c>[Signal]</c> the plugin declares, a generated
/// internal <c>Emit&lt;Signal&gt;Signal</c> method takes the signal's own parameters, makes the argument variants itself, emits,
/// and releases those variants before it returns, on the emitting thread. Left to the .NET finalizer, a variant of an
/// object only C# holds (a device, a route, a source built in code) takes the object's count back to one on the
/// finalizer's thread, and Godot then swaps the object's GC handle there while the engine thread may be using it.
/// <para>
/// What the method releases is only what it made: never a variant, object or collection the caller passed (a
/// <c>Variant</c> parameter is handed on as it is, and the borrowed overload hands on the caller's variants untouched).
/// A variant is released even when a later argument fails to convert or a handler throws, and nothing is shared
/// between calls, so a handler may raise the same signal again. The arguments go to Godot as a span: no array is made.
/// </para>
/// <para>
/// SB058 keeps every emission of a plugin signal on this path: plugin code may not call <c>EmitSignal</c> (or Godot's
/// generated <c>EmitSignal&lt;Signal&gt;</c>) for a signal a plugin class declares, nor with a signal name it cannot
/// tell. Engine signals (<c>BaseButton.SignalName.Pressed</c>, a resource's <c>Changed</c>) and signals added at run
/// time with <c>AddUserSignal</c> stay with <c>EmitSignal</c>.
/// </para>
/// </summary>
internal static class SignalEmitters
{
    public const string SignalAttribute = "Godot.SignalAttribute";
    public const string Suffix = ".Signals";
    private const string Handler = "EventHandler";

    public sealed record Signal(INamedTypeSymbol Owner, INamedTypeSymbol Delegate, string Name, IReadOnlyList<IParameterSymbol> Parameters);

    /// <summary>The plugin's [Signal] declarations, by declaring class, in source order.</summary>
    public static List<Signal> Declared(Compilation compilation, string addonRelative)
    {
        var found = new List<Signal>();
        foreach (var tree in compilation.SyntaxTrees.Where(t => InAddon(t.FilePath, addonRelative) && !SourceSet.IsGenerated(t.FilePath)))
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<DelegateDeclarationSyntax>())
            {
                if (model.GetDeclaredSymbol(declaration) is not { } d || d.ContainingType is not { } owner) continue;
                if (!d.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == SignalAttribute)) continue;
                if (!d.Name.EndsWith(Handler, StringComparison.Ordinal)) continue;   // Godot refuses it (GD0201)
                found.Add(new Signal(owner, d, d.Name[..^Handler.Length], d.DelegateInvokeMethod!.Parameters));
            }
        }
        return found;
    }

    private static bool InAddon(string path, string addonRelative)
        => path.Replace('\\', '/').StartsWith(addonRelative.TrimEnd('/') + "/", StringComparison.Ordinal);

    public static string MethodName(string signal) => "Emit" + signal + "Signal";

    /// <summary>The form for variants the caller owns and reuses: <c>Emit&lt;Signal&gt;SignalBorrowed</c>.</summary>
    public const string BorrowedSuffix = "Borrowed";

    private static readonly SymbolDisplayFormat Qualified = SymbolDisplayFormat.FullyQualifiedFormat
        .WithMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    private static bool IsVariant(ITypeSymbol type) => type.ToDisplayString() == "Godot.Variant";

    // A reference-type argument whose wrapper owns a native value: a GodotObject, or a Godot collection, StringName or
    // NodePath (each is IDisposable). A string is copied into native memory by value and needs nothing.
    private static bool IsWrapper(ITypeSymbol type)
        => type.IsReferenceType && type.SpecialType != SpecialType.System_String
           && (Derives(type, "Godot.GodotObject") || type.AllInterfaces.Any(i => i.SpecialType == SpecialType.System_IDisposable));

    private static bool Derives(ITypeSymbol type, string name)
    {
        for (var t = type as INamedTypeSymbol; t != null; t = t.BaseType)
            if (t.ToDisplayString() == name) return true;
        return false;
    }

    /// <summary>The generated files: one partial class per plugin class that declares signals.</summary>
    public static SortedDictionary<string, string> Emit(Compilation compilation, string addonRelative)
    {
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var group in Declared(compilation, addonRelative).GroupBy(s => s.Owner, SymbolEqualityComparer.Default))
        {
            var owner = (INamedTypeSymbol)group.Key!;
            var text = new StringBuilder();
            text.Append("// <auto-generated>\n");
            text.Append("//   Written by tools/BindingGenerator from the C# API: the signal emitters of ").Append(owner.Name).Append(" (#169).\n");
            text.Append("//   Do not edit. Change the [Signal] delegate, then run: ").Append(CSharpBindingEmitter.Command).Append('\n');
            text.Append("// </auto-generated>\n");
            text.Append("#nullable disable\n\n");
            var containers = new List<INamedTypeSymbol>();
            for (var t = owner; t != null; t = t.ContainingType) containers.Insert(0, t);
            if (!owner.ContainingNamespace.IsGlobalNamespace)
                text.Append("namespace ").Append(owner.ContainingNamespace.ToDisplayString()).Append(";\n\n");
            string indent = "";
            foreach (var c in containers)
            {
                text.Append(indent).Append("partial ").Append(c.TypeKind == TypeKind.Struct ? "struct " : "class ").Append(c.Name).Append('\n');
                text.Append(indent).Append("{\n");
                indent += "    ";
            }
            bool first = true;
            foreach (var signal in group)
            {
                if (!first) text.Append('\n');
                first = false;
                Typed(text, signal, indent);
                if (signal.Parameters.Any(p => !IsVariant(p.Type)))
                {
                    text.Append('\n');
                    Borrowed(text, signal, indent);
                }
            }
            for (int i = containers.Count - 1; i >= 0; i--)
            {
                indent = indent[..^4];
                text.Append(indent).Append("}\n");
            }
            var path = $"{addonRelative}/{SourceSet.GeneratedFolder}/{FileName(owner)}{Suffix}{SourceSet.GeneratedSuffix}";
            files[path] = text.ToString();
            files[path + ".uid"] = CSharpBindingEmitter.Uid(path) + "\n";
        }
        return files;
    }

    private static string FileName(INamedTypeSymbol owner)
    {
        var name = owner.Name;
        for (var t = owner.ContainingType; t != null; t = t.ContainingType) name = t.Name + "." + name;
        return name;
    }

    private static string ParameterName(IParameterSymbol p) => SyntaxFacts.GetKeywordKind(p.Name) != SyntaxKind.None ? "@" + p.Name : p.Name;

    // The usual form: the signal's own parameters; the variants it makes are released before it returns.
    private static void Typed(StringBuilder text, Signal signal, string indent)
    {
        var ps = signal.Parameters;
        text.Append(indent).Append("/// <summary>Emits <see cref=\"").Append(signal.Delegate.Name).Append("\"/>, releasing the argument variants it makes before it returns (#169).</summary>\n");
        text.Append(indent).Append("[global::Godot.IgnoreMember]\n");
        text.Append(indent).Append("internal global::Godot.Error ").Append(MethodName(signal.Name)).Append('(')
            .Append(string.Join(", ", ps.Select(p => p.Type.ToDisplayString(Qualified) + " " + ParameterName(p)))).Append(")\n");
        text.Append(indent).Append("{\n");
        var made = ps.Select((p, i) => (p, i)).Where(x => !IsVariant(x.p.Type)).ToList();
        string Arg(IParameterSymbol p, int i) => IsVariant(p.Type) ? ParameterName(p) : "a" + i;
        string call = ps.Count == 0
            ? $"EmitSignal(SignalName.{signal.Name})"
            : $"EmitSignal(SignalName.{signal.Name}, [{string.Join(", ", ps.Select((p, i) => Arg(p, i)))}])";
        if (made.Count == 0)
        {
            text.Append(indent).Append("    return ").Append(call).Append(";\n");
        }
        else
        {
            text.Append(indent).Append("    global::Godot.Variant ").Append(string.Join(", ", made.Select(x => "a" + x.i + " = default"))).Append(";\n");
            text.Append(indent).Append("    try\n");
            text.Append(indent).Append("    {\n");
            foreach (var (p, i) in made)
                text.Append(indent).Append("        a").Append(i).Append(" = global::Godot.Variant.From(").Append(ParameterName(p)).Append(");\n");
            text.Append(indent).Append("        return ").Append(call).Append(";\n");
            text.Append(indent).Append("    }\n");
            text.Append(indent).Append("    finally\n");
            text.Append(indent).Append("    {\n");
            foreach (var (_, i) in Enumerable.Reverse(made))
                text.Append(indent).Append("        a").Append(i).Append(".Dispose();\n");
            // Every Godot wrapper argument stays reachable until its variant is made, emitted and released. An object
            // only this call holds (a fresh Duplicate()) has a weak handle until Godot's count reaches 2, so optimized
            // code could otherwise let a collection clear it inside Variant.From and C# listeners would hear null; a
            // collection or name wrapper could be finalized while its native value is copied (#169). Reference types
            // only, so nothing is boxed.
            foreach (var (p, _) in made.Where(x => IsWrapper(x.p.Type)))
                text.Append(indent).Append("        global::System.GC.KeepAlive(").Append(ParameterName(p)).Append(");\n");
            text.Append(indent).Append("    }\n");
        }
        text.Append(indent).Append("}\n");
    }

    // For a caller that keeps its own variants (made once and reused): handed on as they are, never released here.
    private static void Borrowed(StringBuilder text, Signal signal, string indent)
    {
        var ps = signal.Parameters;
        text.Append(indent).Append("/// <summary>Emits <see cref=\"").Append(signal.Delegate.Name).Append("\"/> with variants the caller owns: they are handed on as they are, never released here.</summary>\n");
        text.Append(indent).Append("[global::Godot.IgnoreMember]\n");
        text.Append(indent).Append("internal global::Godot.Error ").Append(MethodName(signal.Name)).Append(BorrowedSuffix).Append('(')
            .Append(string.Join(", ", ps.Select(p => "in global::Godot.Variant " + ParameterName(p)))).Append(")\n");
        text.Append(indent).Append("    => EmitSignal(SignalName.").Append(signal.Name).Append(", [").Append(string.Join(", ", ps.Select(ParameterName))).Append("]);\n");
    }

    // ------------------------------------------------------------------ SB058

    /// <summary>
    /// SB058: an emission of a plugin signal that bypasses the generated emitters, in <paramref name="built"/> (the
    /// plugin with Godot's generators run, so <c>SignalName.X</c> resolves to the class that declares it).
    /// </summary>
    public static IEnumerable<Diagnostic> Check(CSharpCompilation built, string addonRelative)
    {
        var declared = Declared(built, addonRelative);
        var byOwner = declared.ToLookup(s => s.Owner, SymbolEqualityComparer.Default);
        var names = declared.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var tree in built.SyntaxTrees.Where(t => InAddon(t.FilePath, addonRelative)))
        {
            if (SourceSet.IsGenerated(tree.FilePath) && tree.FilePath.EndsWith(Suffix + SourceSet.GeneratedSuffix, StringComparison.Ordinal)) continue;
            var model = built.GetSemanticModel(tree);
            foreach (var invocation in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (model.GetOperation(invocation) is not IInvocationOperation call) continue;
                var method = call.TargetMethod;
                string? problem = null;
                if (method.Name == "EmitSignal" && method.ContainingType.ToDisplayString() == "Godot.GodotObject")
                {
                    var name = call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 0)?.Value;
                    problem = Classify(name, call, byOwner, names, out var signal) switch
                    {
                        Kind.Plugin => $"emits the plugin signal {signal} with EmitSignal: call the generated {MethodName(signal!)}(...) instead, which releases its argument variants on the emitting thread (#169).",
                        Kind.Unknown => "emits a signal whose name the check cannot tell: call the generated Emit<Signal>Signal(...) method of a plugin signal, or name an engine or user signal by a constant.",
                        _ => null,
                    };
                }
                else if (method.Name.StartsWith("EmitSignal", StringComparison.Ordinal) && method.Name.Length > "EmitSignal".Length
                         && byOwner.Contains(method.ContainingType) && byOwner[method.ContainingType].Any(s => "EmitSignal" + s.Name == method.Name))
                {
                    var signal = method.Name["EmitSignal".Length..];
                    problem = $"emits the plugin signal {signal} with Godot's {method.Name}: call the generated {MethodName(signal)}(...) instead (#169).";
                }
                else if (IsEmitter(method))
                {
                    // A variant made for a Variant parameter at the call is the caller's, and nothing releases it.
                    var made = call.Arguments.FirstOrDefault(a => a.Parameter != null && IsVariant(a.Parameter.Type)
                        && a.Value is IConversionOperation { IsImplicit: true, OperatorMethod: not null });
                    if (made != null)
                        problem = $"converts {made.Parameter!.Name} to a variant for {method.Name}, and nothing releases that variant: pass a variant the caller releases, or call the typed emitter (#169).";
                }
                if (problem == null) continue;
                var span = invocation.GetLocation().GetLineSpan();
                yield return new Diagnostic(Severity.Error, "SB058", problem, $"{span.Path}:{span.StartLinePosition.Line + 1}");
            }
        }
    }

    private static bool IsEmitter(IMethodSymbol method)
        => method.DeclaringSyntaxReferences.Any(r => r.SyntaxTree.FilePath.EndsWith(Suffix + SourceSet.GeneratedSuffix, StringComparison.Ordinal));

    private enum Kind { Engine, Plugin, Unknown }

    private static Kind Classify(IOperation? name, IInvocationOperation call, ILookup<ISymbol?, Signal> byOwner, HashSet<string> names, out string? signal)
    {
        signal = null;
        while (name is IConversionOperation conversion) name = conversion.Operand;
        switch (name)
        {
            // SignalName.X: Godot's table of the class that declares X (an inherited one names its base's).
            case IFieldReferenceOperation { Field: var field } when field.ContainingType is { Name: "SignalName", ContainingType: { } declaring }:
                signal = field.Name;
                return byOwner.Contains(declaring) && byOwner[declaring].Any(s => s.Name == field.Name) ? Kind.Plugin
                    : declaring.Locations.Any(l => l.IsInSource) && names.Contains(field.Name) ? Kind.Plugin
                    : Kind.Engine;
            case ILiteralOperation { ConstantValue: { HasValue: true, Value: string text } }:
                signal = text;
                return names.Contains(text) ? Kind.Plugin : Kind.Engine;
            // A name kept in a static readonly field set from a constant (a user signal: AddUserSignal("fired")).
            case IFieldReferenceOperation { Field: { IsStatic: true, IsReadOnly: true } field }
                when Initializer(field) is { } text:
                signal = text;
                return names.Contains(text) ? Kind.Plugin : Kind.Engine;
            default:
                return Kind.Unknown;
        }
    }

    private static string? Initializer(IFieldSymbol field)
    {
        foreach (var reference in field.DeclaringSyntaxReferences)
            if (reference.GetSyntax() is VariableDeclaratorSyntax { Initializer.Value: LiteralExpressionSyntax literal } && literal.Token.Value is string text)
                return text;
        return null;
    }
}
