using System.Text.Json;
using Microsoft.CodeAnalysis;

namespace BindingGenerator.Core;

/// <summary>
/// One member the project owner approved to stay registered for scripts by a <c>[ScriptReachable]</c> decision: its
/// declaring type (the metadata name, nested types with <c>+</c>), its kind (method, property or field), its name, its
/// complete signature (<see cref="Signatures"/>) and the build configurations it may be registered in.
/// </summary>
internal sealed record ApprovedMember(string DeclaringType, string Kind, string Name, string Signature, IReadOnlyList<string> Configurations,
    string Reason, string Approval)
{
    public string Key => $"{DeclaringType} {Kind} {Signature}";
}

/// <summary>A member kept registered for scripts by a [ScriptReachable] decision, as one build configuration has it.</summary>
internal sealed record DecidedMember(string DeclaringType, string Kind, string Name, string Signature, string? Location)
{
    public string Key => $"{DeclaringType} {Kind} {Signature}";
}

/// <summary>
/// The single authoritative list of SB052's (and SB053's) approved exceptions:
/// <see cref="RelativePath"/>. A member that stays registered for scripts because of <c>[ScriptReachable]</c> (on the
/// member, or on its class for its public members) must be an entry here, with the same declaring type, signature and
/// a configuration it is approved for; anything else fails (SB055). The generator checks each configuration's source as
/// Godot's generators register it, <c>--check-built</c> checks each configuration's compiled assembly, and the engine
/// test checks the running editor build: all three read this file. Only the project owner adds an entry.
/// </summary>
internal static class Approvals
{
    public const string RelativePath = "tools/BindingGenerator/script-reachable-approved.json";

    public static IReadOnlyList<string> Kinds { get; } = new[] { "method", "property", "field" };

    public static IReadOnlyList<ApprovedMember> Load(string root) => Parse(File.ReadAllText(Path.Combine(root, RelativePath)), RelativePath);

    /// <summary>Reads the list; a malformed one (a missing field, an unknown kind or configuration, a duplicate) throws.</summary>
    public static IReadOnlyList<ApprovedMember> Parse(string json, string source = "the approved list")
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Disallow });
        var configurations = BuildConfiguration.All.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var list = new List<ApprovedMember>();
        foreach (var entry in document.RootElement.GetProperty("approved").EnumerateArray())
        {
            string Text(string name) => entry.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s
                ? s : throw new InvalidDataException($"{source}: an entry has no \"{name}\".");
            var member = new ApprovedMember(Text("declaringType"), Text("kind"), Text("name"), Text("signature"),
                entry.TryGetProperty("configurations", out var c) && c.ValueKind == JsonValueKind.Array
                    ? c.EnumerateArray().Select(x => x.GetString() ?? "").ToList()
                    : throw new InvalidDataException($"{source}: an entry has no \"configurations\"."),
                Text("reason"), Text("approval"));
            if (!Kinds.Contains(member.Kind)) throw new InvalidDataException($"{source}: {member.Name}: unknown kind {member.Kind} (method, property or field).");
            if (member.Configurations.Count == 0 || member.Configurations.Any(x => !configurations.Contains(x)) || member.Configurations.Distinct().Count() != member.Configurations.Count)
                throw new InvalidDataException($"{source}: {member.Name}: configurations must be some of {string.Join(", ", configurations)}, each once.");
            if (!member.Signature.Contains(" " + member.Name + (member.Kind == "method" ? "(" : ""), StringComparison.Ordinal))
                throw new InvalidDataException($"{source}: {member.Name}: the signature does not name the member.");
            if (list.Any(x => x.Key == member.Key)) throw new InvalidDataException($"{source}: {member.Name} is listed twice.");
            list.Add(member);
        }
        return list;
    }

    /// <summary>
    /// SB055: <paramref name="decided"/> (one configuration's members kept by a [ScriptReachable] decision) against the
    /// list: each must be approved for <paramref name="configuration"/>, and each entry approved for it must be there.
    /// </summary>
    public static IEnumerable<Diagnostic> Check(IReadOnlyList<DecidedMember> decided, IReadOnlyList<ApprovedMember> approved, string configuration, string what)
    {
        foreach (var d in decided.DistinctBy(d => d.Key).OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            var entry = approved.FirstOrDefault(a => a.Key == d.Key);
            if (entry != null && entry.Configurations.Contains(configuration)) continue;
            var near = approved.Where(a => a.DeclaringType == d.DeclaringType && a.Name == d.Name).Select(a => a.Signature).ToList();
            yield return new Diagnostic(Severity.Error, "SB055",
                $"{what} {configuration}: {d.DeclaringType}.{d.Name} ({d.Kind} {d.Signature}) stays registered for scripts by [ScriptReachable], " +
                (entry != null ? $"but {RelativePath} approves it only for {string.Join(", ", entry.Configurations)}."
                    : near.Count > 0 ? $"but {RelativePath} approves another signature: {string.Join("; ", near)}."
                    : $"but {RelativePath} does not approve it. Only the project owner approves an exception: mark it [IgnoreMember]."),
                d.Location);
        }
        foreach (var a in approved.Where(a => a.Configurations.Contains(configuration) && decided.All(d => d.Key != a.Key)))
            yield return new Diagnostic(Severity.Error, "SB055",
                $"{what} {configuration}: {a.DeclaringType}.{a.Name} ({a.Kind} {a.Signature}) is approved for this configuration in {RelativePath}, " +
                "but it is not registered for scripts there by [ScriptReachable]: correct the entry (only with the owner's approval) or the member.");
    }
}

/// <summary>
/// The member signatures the approved list records, the same text from Roslyn symbols (the generator), from metadata
/// (<see cref="BuiltSurface"/>) and from reflection (the engine test): types by their metadata names (<c>System.Int64</c>,
/// nested <c>Outer+Inner</c>, generic <c>List`1[System.Int32]</c>, <c>T[]</c>, by reference <c>T&amp;</c>), and the
/// C# access of the member or of each property accessor.
/// <list type="bullet">
/// <item>method: <c>private [static ]System.Void Name(System.Int64, System.Boolean)</c></item>
/// <item>property: <c>[static ]System.Int32 Name { public get; private set; }</c></item>
/// <item>field: <c>private [static ]System.Int32 Name</c></item>
/// </list>
/// </summary>
internal static class Signatures
{
    public static string Access(Accessibility access) => access switch
    {
        Accessibility.Public => "public",
        Accessibility.Internal => "internal",
        Accessibility.Protected => "protected",
        Accessibility.ProtectedOrInternal => "protected internal",
        Accessibility.ProtectedAndInternal => "private protected",
        _ => "private",
    };

    public static string KindOf(ISymbol member) => member switch { IMethodSymbol => "method", IPropertySymbol => "property", _ => "field" };

    public static string Of(ISymbol member) => member switch
    {
        IMethodSymbol m => $"{Access(m.DeclaredAccessibility)} {(m.IsStatic ? "static " : "")}{Type(m.ReturnType)}{(m.RefKind != RefKind.None ? "&" : "")} {m.Name}("
                           + string.Join(", ", m.Parameters.Select(p => Type(p.Type) + (p.RefKind != RefKind.None ? "&" : ""))) + ")",
        IPropertySymbol p => $"{(p.IsStatic ? "static " : "")}{Type(p.Type)}{(p.RefKind != RefKind.None ? "&" : "")} {p.Name} {{ "
                             + (p.GetMethod is { } g ? Access(g.DeclaredAccessibility) + " get; " : "")
                             + (p.SetMethod is { } s ? Access(s.DeclaredAccessibility) + " set; " : "") + "}",
        IFieldSymbol f => $"{Access(f.DeclaredAccessibility)} {(f.IsStatic ? "static " : "")}{Type(f.Type)} {f.Name}",
        _ => member.ToDisplayString(),
    };

    public static string TypeName(INamedTypeSymbol type)
    {
        var name = type.MetadataName;
        for (var t = type.ContainingType; t != null; t = t.ContainingType) name = t.MetadataName + "+" + name;
        return type.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() + "." + name : name;
    }

    public static string Type(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol a => Type(a.ElementType) + (a.IsSZArray ? "[]" : "[" + new string(',', a.Rank - 1) + "]"),
        IPointerTypeSymbol p => Type(p.PointedAtType) + "*",
        ITypeParameterSymbol t => (t.TypeParameterKind == TypeParameterKind.Method ? "!!" : "!") + t.Ordinal,
        IDynamicTypeSymbol => "System.Object",
        INamedTypeSymbol { IsGenericType: true } n when !SymbolEqualityComparer.Default.Equals(n, n.OriginalDefinition)
            => TypeName(n.OriginalDefinition) + "[" + string.Join(",", AllTypeArguments(n).Select(Type)) + "]",
        INamedTypeSymbol n => TypeName(n),
        _ => type.ToDisplayString(),
    };

    // A nested type of a generic type carries its outer type's arguments first, as in metadata.
    private static IEnumerable<ITypeSymbol> AllTypeArguments(INamedTypeSymbol type)
        => (type.ContainingType is { } outer ? AllTypeArguments(outer) : Enumerable.Empty<ITypeSymbol>()).Concat(type.TypeArguments);
}
