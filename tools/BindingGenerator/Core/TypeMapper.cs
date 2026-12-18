using Microsoft.CodeAnalysis;

namespace BindingGenerator.Core;

/// <summary>
/// Which C# types cross Godot's Variant boundary, and as what. Godot's C# glue exposes a method to scripts only when
/// every parameter and its return type are Variant-compatible; it leaves any other method out without a word, which is
/// why the analysis checks every script method's signature here instead of trusting that it compiled.
/// </summary>
internal static class TypeMapper
{
    // Godot's Variant structs, by their C# names (namespace Godot).
    private static readonly HashSet<string> Structs = new(StringComparer.Ordinal)
    {
        "Vector2", "Vector2I", "Rect2", "Rect2I", "Transform2D", "Vector3", "Vector3I", "Basis", "Quaternion", "Transform3D",
        "Vector4", "Vector4I", "Projection", "Aabb", "Color", "Plane",
    };

    // C# arrays Godot marshals as packed arrays, by element.
    private static readonly Dictionary<SpecialType, string> PackedBySpecial = new()
    {
        [SpecialType.System_Byte] = "PackedByteArray", [SpecialType.System_Int32] = "PackedInt32Array",
        [SpecialType.System_Int64] = "PackedInt64Array", [SpecialType.System_Single] = "PackedFloat32Array",
        [SpecialType.System_Double] = "PackedFloat64Array", [SpecialType.System_String] = "PackedStringArray",
    };

    private static readonly Dictionary<string, string> PackedByGodot = new(StringComparer.Ordinal)
    {
        ["Vector2"] = "PackedVector2Array", ["Vector3"] = "PackedVector3Array", ["Vector4"] = "PackedVector4Array", ["Color"] = "PackedColorArray",
    };

    /// <summary>The binding type of <paramref name="type"/> as a parameter or a return, or null with why it cannot cross.</summary>
    public static BindingType? Map(ITypeSymbol type, out string? why)
    {
        why = null;
        switch (type.SpecialType)
        {
            case SpecialType.System_Void: return BindingType.Void;
            case SpecialType.System_Boolean: return new BindingType(VariantKind.Bool, "bool");
            case SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_Int32 or SpecialType.System_Int64
                or SpecialType.System_Byte or SpecialType.System_UInt16 or SpecialType.System_UInt32 or SpecialType.System_UInt64:
                return new BindingType(VariantKind.Int, "int");
            case SpecialType.System_Single or SpecialType.System_Double: return new BindingType(VariantKind.Float, "float");
            case SpecialType.System_String: return new BindingType(VariantKind.String, "String");
            case SpecialType.System_Char: why = "char does not cross into scripts (use string or int)"; return null;
            case SpecialType.System_Object: why = "object does not cross into scripts (use Variant)"; return null;
        }

        if (type is IArrayTypeSymbol array)
        {
            if (array.Rank != 1) { why = "a multi-dimensional array does not cross into scripts"; return null; }
            var element = array.ElementType;
            if (PackedBySpecial.TryGetValue(element.SpecialType, out var packed)) return new BindingType(VariantKind.PackedArray, packed);
            if (IsGodot(element) && PackedByGodot.TryGetValue(element.Name, out packed)) return new BindingType(VariantKind.PackedArray, packed);
            if (IsGodotObject(element) || IsGodot(element) && element.Name is "StringName" or "NodePath" or "Rid")
                return new BindingType(VariantKind.Array, "Array", Map(element, out _));
            why = $"an array of {element.ToDisplayString()} does not cross into scripts";
            return null;
        }

        if (type.TypeKind == TypeKind.Enum)
        {
            bool flags = type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.FlagsAttribute");
            return new BindingType(VariantKind.Enum, type.Name, Flags: flags);
        }

        if (type is INamedTypeSymbol named)
        {
            if (named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
            {
                why = $"{type.ToDisplayString()} is nullable; scripts would need a Variant (null or the value)";
                return null;
            }
            if (IsGodot(named))
            {
                if (Structs.Contains(named.Name)) return new BindingType(VariantKind.Struct, named.Name);
                switch (named.Name)
                {
                    case "Variant": return BindingType.Variant;
                    case "StringName": return new BindingType(VariantKind.StringName, "StringName");
                    case "NodePath": return new BindingType(VariantKind.NodePath, "NodePath");
                    case "Rid": return new BindingType(VariantKind.Rid, "RID");
                    case "Callable": return new BindingType(VariantKind.Callable, "Callable");
                    case "Signal": return new BindingType(VariantKind.Signal, "Signal");
                }
            }
            if (IsGodotCollection(named, "Array"))
                return named.TypeArguments.Length == 0
                    ? new BindingType(VariantKind.Array, "Array")
                    : Map(named.TypeArguments[0], out why) is { } e ? new BindingType(VariantKind.Array, "Array", e) : null;
            if (IsGodotCollection(named, "Dictionary"))
            {
                if (named.TypeArguments.Length == 0) return new BindingType(VariantKind.Dictionary, "Dictionary");
                var k = Map(named.TypeArguments[0], out why);
                var v = k == null ? null : Map(named.TypeArguments[1], out why);
                return k != null && v != null ? new BindingType(VariantKind.Dictionary, "Dictionary", k, v) : null;
            }
            if (IsGodotObject(named)) return new BindingType(VariantKind.Object, named.Name);
        }

        why = $"{type.ToDisplayString()} is not a Godot Variant type";
        return null;
    }

    /// <summary>
    /// A C# return type the generator converts to a Variant type: a list of Godot objects to a typed Godot array, a list
    /// of strings to a string array. Null when <paramref name="type"/> needs no conversion or has none.
    /// </summary>
    public static (BindingType Type, Conversion Conversion, string CSharpType)? Convertible(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol { IsGenericType: true, TypeArguments.Length: 1 } named) return null;
        var definition = named.OriginalDefinition.ToDisplayString();
        if (definition is not ("System.Collections.Generic.IReadOnlyList<T>" or "System.Collections.Generic.IReadOnlyCollection<T>"
            or "System.Collections.Generic.IEnumerable<T>" or "System.Collections.Generic.List<T>" or "System.Collections.Generic.IList<T>"))
            return null;
        var element = named.TypeArguments[0];
        if (IsGodotObject(element))
            return (new BindingType(VariantKind.Array, "Array", new BindingType(VariantKind.Object, element.Name)), Conversion.ToTypedArray,
                $"Godot.Collections.Array<{CSharpName(element)}>");
        if (element.SpecialType == SpecialType.System_String)
            return (new BindingType(VariantKind.PackedArray, "PackedStringArray"), Conversion.ToStringArray, "string[]");
        return null;
    }

    /// <summary>The element type of a C# list type (IReadOnlyList&lt;T&gt;, List&lt;T&gt;…), or null.</summary>
    public static ITypeSymbol? ElementOfList(ITypeSymbol type)
        => type is INamedTypeSymbol { IsGenericType: true, TypeArguments.Length: 1 } named
           && named.OriginalDefinition.ToDisplayString() is "System.Collections.Generic.IReadOnlyList<T>" or "System.Collections.Generic.IReadOnlyCollection<T>"
               or "System.Collections.Generic.IEnumerable<T>" or "System.Collections.Generic.List<T>" or "System.Collections.Generic.IList<T>"
            ? named.TypeArguments[0] : null;

    /// <summary>The type as generated code names it (keywords for the built-ins, the short name inside the plugin).</summary>
    public static string CSharpName(ITypeSymbol type)
        => type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat
            .WithGenericsOptions(SymbolDisplayGenericsOptions.IncludeTypeParameters)
            .WithMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.UseSpecialTypes)) switch
        {
            // Godot.Collections types collide with System ones: always qualified.
            var s when IsGodotCollection(type as INamedTypeSymbol, "Array") || IsGodotCollection(type as INamedTypeSymbol, "Dictionary")
                => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.UseSpecialTypes))
                    .Replace("global::", "", StringComparison.Ordinal),
            var s => s,
        };

    public static bool IsGodot(ITypeSymbol type) => type.ContainingNamespace?.ToDisplayString() == "Godot";

    private static bool IsGodotCollection(INamedTypeSymbol? type, string name)
        => type != null && type.Name == name && type.ContainingNamespace?.ToDisplayString() == "Godot.Collections";

    public static bool IsGodotObject(ITypeSymbol type)
    {
        for (var t = type as INamedTypeSymbol; t != null; t = t.BaseType)
            if (t.Name == "GodotObject" && IsGodot(t)) return true;
        return false;
    }
}
