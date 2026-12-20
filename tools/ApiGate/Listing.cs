using System.Reflection;
using System.Text;

namespace GodotEnhancedInput.ApiGate;

/// <summary>
/// The public API listing of the plugin, one per tier, read from a built assembly as metadata only. It reproduces
/// GodotEnhancedInput.Tests/Api/PublicApiTests.Describe line for line (the alpha 6 listings are its first check), but it
/// runs none of the code it reads: types come from a <see cref="MetadataLoadContext"/>, attributes from their recorded
/// constructor arguments, and the tier lists from the assembly's own [ApiTier] records.
/// </summary>
public sealed class Listing
{
    public static readonly string[] Tiers = { "Gameplay", "Extension", "Tooling", "Unsupported" };

    /// <summary>The suffix of a type's header in a tier's listing that holds some of its members but not the type.</summary>
    public const string MembersOnly = "  // members only";

    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private readonly Assembly _assembly;
    private readonly Type _delegate, _object, _valueType, _godotObject;
    private readonly Dictionary<Type, string> _listed = new();

    public Listing(Assembly assembly, MetadataLoadContext context)
    {
        _assembly = assembly;
        var core = context.CoreAssembly;
        _delegate = core.GetType("System.Delegate", true);
        _object = core.GetType("System.Object", true);
        _valueType = core.GetType("System.ValueType", true);
        _godotObject = context.GetAssemblies().Select(a => a.GetType("Godot.GodotObject")).FirstOrDefault(t => t != null)
                       ?? context.LoadFromAssemblyName("GodotSharp").GetType("Godot.GodotObject", true);
        foreach (var attribute in assembly.GetCustomAttributesData().Where(a => a.AttributeType.FullName == "GodotEnhancedInput.ApiTierAttribute"))
        {
            string tier = TierName(attribute.ConstructorArguments[0].Value);
            if (attribute.ConstructorArguments.Count > 1 && attribute.ConstructorArguments[1].Value is IEnumerable<CustomAttributeTypedArgument> types)
                foreach (var t in types)
                    if (t.Value is Type type) _listed[type] = tier;
        }
    }

    private static string TierName(object value) => Tiers[Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture)];

    /// <summary>All four listings, by tier name.</summary>
    public IReadOnlyDictionary<string, string> DescribeAll() => Tiers.ToDictionary(t => t, Describe);

    /// <summary>
    /// The listing of one tier's types and members. A member marked for another tier than its type's is listed in that
    /// tier, under its type's header with <see cref="MembersOnly"/>.
    /// </summary>
    public string Describe(string tier)
    {
        var text = new StringBuilder();
        foreach (var type in _assembly.GetTypes().Where(IsVisible).OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            bool own = TierOf(type) == tier;
            var lines = new List<string>();
            if (type.IsEnum)
            {
                if (own)
                    foreach (var (name, value) in EnumValues(type))
                        lines.Add($"  {name} = {Literal(value)}");
            }
            else
            {
                foreach (var member in type.GetMembers(Declared))
                    if (TierOf(member) == tier && Line(type, member) is { } line) lines.Add("  " + line);
                lines.Sort(StringComparer.Ordinal);
            }
            if (!own && lines.Count == 0) continue;
            text.Append(TypeHeader(type)).Append(own ? "" : MembersOnly).Append('\n');
            foreach (var line in lines) text.Append(line).Append('\n');
        }
        return text.ToString();
    }

    // Enum.GetNames' order: by the values' binary (unsigned) magnitude, declaration order among equal values.
    private static IEnumerable<(string Name, object Value)> EnumValues(Type type)
        => type.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral)
            .Select((f, i) => (f.Name, Value: f.GetRawConstantValue(), Index: i))
            .OrderBy(x => Unsigned(x.Value)).ThenBy(x => x.Index)
            .Select(x => (x.Name, x.Value));

    private static ulong Unsigned(object value) => value switch
    {
        sbyte v => (byte)v,
        short v => (ushort)v,
        int v => (uint)v,
        long v => (ulong)v,
        byte v => v,
        ushort v => v,
        uint v => v,
        ulong v => v,
        char v => v,
        bool v => v ? 1UL : 0UL,
        _ => throw new NotSupportedException(value?.GetType().FullName),
    };

    // ------------------------------------------------------------------ tiers (ApiTiers.Of, read from metadata)

    public string TierOf(Type type)
    {
        while (type.DeclaringType != null) type = type.DeclaringType;
        if (type.IsConstructedGenericType) type = type.GetGenericTypeDefinition();
        if (_listed.TryGetValue(type, out var tier)) return tier;
        if (type.Namespace is { } ns && (ns == "GodotEnhancedInput.Demo" || ns.StartsWith("GodotEnhancedInput.Demo.", StringComparison.Ordinal)))
            return "Unsupported";
        foreach (var script in Attributes(type, "Godot.ScriptPathAttribute"))
        {
            var path = (string)script.ConstructorArguments[0].Value;
            if (path.Contains("/godot_enhanced_input/Editor/", StringComparison.Ordinal)
                || path.EndsWith("/godot_enhanced_input/EnhancedInputPlugin.cs", StringComparison.Ordinal))
                return "Tooling";
            if (path.Contains("/godot_enhanced_input_demo/", StringComparison.Ordinal)) return "Unsupported";
        }
        return "Unsupported";
    }

    private string TierOf(MemberInfo member)
    {
        if (member is Type type) return TierOf(type);
        if (Attributes(member, "GodotEnhancedInput.ApiTierAttribute").FirstOrDefault() is { } own) return TierName(own.ConstructorArguments[0].Value);
        if (member is MethodInfo { IsSpecialName: true } accessor && AccessorOwner(accessor) is { } owner) return TierOf(owner);
        return TierOf(member.DeclaringType);
    }

    private static MemberInfo AccessorOwner(MethodInfo method)
    {
        var declaring = method.DeclaringType;
        if (declaring == null) return null;
        foreach (var property in declaring.GetProperties(Declared))
            if (Same(property.GetMethod, method) || Same(property.SetMethod, method)) return property;
        foreach (var @event in declaring.GetEvents(Declared))
            if (Same(@event.AddMethod, method) || Same(@event.RemoveMethod, method) || Same(@event.RaiseMethod, method)) return @event;
        return null;
    }

    private static bool Same(MethodInfo a, MethodInfo b) => a != null && a.MetadataToken == b.MetadataToken && a.Module == b.Module;

    // ------------------------------------------------------------------ attributes, by name (nothing is constructed)

    private static IEnumerable<CustomAttributeData> Attributes(MemberInfo member, string fullName)
        => member.GetCustomAttributesData().Where(a => a.AttributeType.FullName == fullName);

    private static bool Has(MemberInfo member, string fullName) => Attributes(member, fullName).Any();

    private static bool Has(ParameterInfo parameter, string fullName) => parameter.GetCustomAttributesData().Any(a => a.AttributeType.FullName == fullName);

    // The runtime's IsDefined and GetCustomAttribute<T> also see an inheritable attribute on a base type or an
    // overridden member; the ones this listing asks about are CompilerGenerated and EditorBrowsable.
    private static IEnumerable<MemberInfo> WithInherited(MemberInfo member)
    {
        yield return member;
        switch (member)
        {
            case Type t:
                for (var b = t.BaseType; b != null; b = b.BaseType) yield return b;
                break;
            case MethodInfo m:
                for (var b = ParentDefinition(m); b != null; b = ParentDefinition(b)) yield return b;
                break;
        }
    }

    private static MethodInfo ParentDefinition(MethodInfo m)
    {
        if (!m.IsVirtual || (m.Attributes & MethodAttributes.NewSlot) != 0 || m.DeclaringType?.BaseType is not { } baseType) return null;
        var types = m.GetParameters().Select(p => p.ParameterType).ToArray();
        for (var t = baseType; t != null; t = t.BaseType)
        {
            var found = t.GetMethods(Declared).FirstOrDefault(x => x.Name == m.Name && x.IsVirtual
                && x.GetParameters().Select(p => p.ParameterType).SequenceEqual(types));
            if (found != null) return found;
        }
        return null;
    }

    private static bool IsCompilerGenerated(MemberInfo member)
        => WithInherited(member).Any(m => Has(m, "System.Runtime.CompilerServices.CompilerGeneratedAttribute"));

    private static bool Hidden(MemberInfo member)
        => WithInherited(member).Select(m => Attributes(m, "System.ComponentModel.EditorBrowsableAttribute").FirstOrDefault())
            .FirstOrDefault(a => a != null) is { } a && Convert.ToInt32(a.ConstructorArguments[0].Value, System.Globalization.CultureInfo.InvariantCulture) == 1;

    // ------------------------------------------------------------------ the listing (PublicApiTests' formatting)

    private bool IsDelegate(Type type) => _delegate.IsAssignableFrom(type);

    private bool IsVisible(Type type)
    {
        if (IsCompilerGenerated(type) || Hidden(type)) return false;
        for (var t = type; t != null; t = t.DeclaringType)
        {
            if (t.IsNested ? !(t.IsNestedPublic || t.IsNestedFamily || t.IsNestedFamORAssem) : !t.IsPublic) return false;
            if (t.IsNested && (Hidden(t) || Generated(t))) return false;
        }
        return true;
    }

    private bool Generated(Type nested)
        => nested.Name is "MethodName" or "PropertyName" or "SignalName" or "GodotInternal" && _godotObject.IsAssignableFrom(nested.DeclaringType);

    private string TypeHeader(Type type)
    {
        string kind = type.IsEnum ? "enum" : type.IsInterface ? "interface" : type.IsValueType ? (IsRecord(type) ? "record struct" : "struct")
            : IsDelegate(type) ? "delegate" : IsRecord(type) ? "record" : "class";
        var mods = new List<string>();
        if (type.IsClass && !IsDelegate(type))
        {
            if (type.IsAbstract && type.IsSealed) mods.Add("static");
            else if (type.IsAbstract) mods.Add("abstract");
            else if (type.IsSealed) mods.Add("sealed");
        }
        if (type.IsValueType && !type.IsEnum && Has(type, "System.Runtime.CompilerServices.IsReadOnlyAttribute")) mods.Add("readonly");
        var bases = new List<string>();
        if (type.IsEnum) bases.Add(Name(type.GetEnumUnderlyingType()));
        else if (type.IsClass && type.BaseType is { } b && b != _object && !IsDelegate(type)) bases.Add(Name(b));
        if (!IsDelegate(type))
            foreach (var i in type.GetInterfaces().Where(i => i.IsPublic || i.IsNestedPublic).Select(Name).Order(StringComparer.Ordinal))
                if (type.BaseType == null || !type.BaseType.GetInterfaces().Any(x => Name(x) == i)) bases.Add(i);
        string header = Obsolete(type) + string.Join(" ", mods.Append(kind).Append(Name(type)));
        if (IsDelegate(type) && type.GetMethod("Invoke") is { } invoke)
            header += $"({Parameters(invoke)}) -> {Name(invoke.ReturnType)}";
        header = bases.Count > 0 ? header + " : " + string.Join(", ", bases) : header;
        return header + (type.IsGenericTypeDefinition ? Constraints(type.GetGenericArguments().Where(a => a.DeclaringType == type).ToArray()) : "");
    }

    private static bool IsRecord(Type type)
        => type.IsValueType ? type.GetMethod("PrintMembers", BindingFlags.NonPublic | BindingFlags.Instance) != null : type.GetMethod("<Clone>$") != null;

    private string Line(Type owner, MemberInfo member)
    {
        if (Hidden(member) || IsCompilerGenerated(member)) return null;
        switch (member)
        {
            case ConstructorInfo c when Visible(c) && !IsDelegate(owner):
                return $"{Obsolete(c)}{Access(c)}{(c.IsStatic ? "static " : "")}.ctor({Parameters(c)})";
            case MethodInfo m when Visible(m) && (!m.IsSpecialName || m.Name.StartsWith("op_", StringComparison.Ordinal)) && !IsDelegate(owner):
                if (m.Name is "<Clone>$" or "Finalize") return null;
                return $"{Obsolete(m)}{Access(m)}{Modifiers(m)}{Return(m.ReturnParameter)} {m.Name}{Generics(m)}({Parameters(m)}){Constraints(m.IsGenericMethodDefinition ? m.GetGenericArguments() : Type.EmptyTypes)}";
            case PropertyInfo p:
            {
                var get = p.GetMethod is { } g && Visible(g) && !Hidden(g) ? g : null;
                var set = p.SetMethod is { } s && Visible(s) && !Hidden(s) ? s : null;
                if (get == null && set == null) return null;
                var any = get != null && set != null ? (get.IsPublic || !set.IsPublic ? get : set) : get ?? set;
                string index = p.GetIndexParameters().Length > 0 ? $"this[{string.Join(", ", p.GetIndexParameters().Select(Parameter))}]" : p.Name;
                bool init = set != null && set.ReturnParameter.GetRequiredCustomModifiers().Any(t => t.Name == "IsExternalInit");
                string Own(MethodInfo accessor) => accessor == any || Access(accessor) == Access(any) ? "" : Access(accessor);
                string accessors = (get != null ? Own(get) + "get; " : "") + (set != null ? Own(set) + (init ? "init; " : "set; ") : "");
                return $"{Obsolete(p)}{Access(any)}{Modifiers(any)}{Return(any == get ? get.ReturnParameter : null, p.PropertyType)} {index} {{ {accessors}}}";
            }
            case FieldInfo f when (f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly) && !f.IsSpecialName:
                string constant = f.IsLiteral ? $" = {Literal(f.GetRawConstantValue())}" : "";
                string fmods = f.IsLiteral ? "const " : (f.IsStatic ? "static " : "") + (f.IsInitOnly ? "readonly " : "");
                return $"{Obsolete(f)}{(f.IsPublic ? "public " : "protected ")}{fmods}{Name(f.FieldType)} {f.Name}{constant}";
            case EventInfo e when e.AddMethod is { } add && Visible(add):
                return $"{Obsolete(e)}{Access(add)}{(add.IsStatic ? "static " : "")}event {Name(e.EventHandlerType)} {e.Name}";
            case Type:
                return null;
        }
        return null;
    }

    private static bool Visible(MethodBase m) => m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly;

    private static string Access(MethodBase m) => m.IsPublic ? "public " : "protected ";

    private static string Modifiers(MethodInfo m)
    {
        if (m.IsStatic) return "static ";
        if (m.DeclaringType.IsInterface) return m.IsAbstract ? "" : "default ";
        if (m.IsAbstract) return "abstract ";
        if (m.IsVirtual && !m.IsFinal)
            return IsOverride(m) ? "override " : "virtual ";
        if (m.IsVirtual && IsOverride(m)) return "sealed override ";
        return "";
    }

    // The runtime's GetBaseDefinition() != m (not available on metadata): a virtual method that reuses a slot (no
    // newslot flag) overrides one of a base class; C# gives every new virtual, and every interface method it implements
    // without a base, a new slot.
    private static bool IsOverride(MethodInfo m) => m.IsVirtual && (m.Attributes & MethodAttributes.NewSlot) == 0;

    private static string Obsolete(MemberInfo member)
        => Attributes(member, "System.ObsoleteAttribute").FirstOrDefault() is { } o
            ? $"[Obsolete({Literal(o.ConstructorArguments.Count > 0 ? o.ConstructorArguments[0].Value : null)})] " : "";

    private string Return(ParameterInfo returned, Type type = null)
    {
        type ??= returned.ParameterType;
        if (!type.IsByRef) return Name(type);
        bool readOnly = returned?.GetRequiredCustomModifiers().Any(t => t.Name == "InAttribute") == true
                        || (returned != null && Has(returned, "System.Runtime.CompilerServices.IsReadOnlyAttribute"));
        return (readOnly ? "ref readonly " : "ref ") + Name(type.GetElementType());
    }

    private string Constraints(Type[] parameters)
    {
        var parts = new List<string>();
        foreach (var p in parameters)
        {
            var c = new List<string>();
            var a = p.GenericParameterAttributes;
            if ((a & GenericParameterAttributes.ReferenceTypeConstraint) != 0) c.Add("class");
            if ((a & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0) c.Add("struct");
            c.AddRange(p.GetGenericParameterConstraints().Where(t => t != _valueType).Select(Name));
            if ((a & GenericParameterAttributes.DefaultConstructorConstraint) != 0 && (a & GenericParameterAttributes.NotNullableValueTypeConstraint) == 0) c.Add("new()");
            if (c.Count > 0) parts.Add($" where {p.Name} : {string.Join(", ", c)}");
        }
        return string.Concat(parts);
    }

    private static string Generics(MethodInfo m)
        => m.IsGenericMethodDefinition ? "<" + string.Join(", ", m.GetGenericArguments().Select(a => a.Name)) + ">" : "";

    private string Parameters(MethodBase m) => string.Join(", ", m.GetParameters().Select(Parameter));

    private string Parameter(ParameterInfo p)
    {
        string type = p.ParameterType.IsByRef
            ? (p.IsOut ? "out " : p.IsIn ? "in " : "ref ") + Name(p.ParameterType.GetElementType())
            : (Has(p, "System.ParamArrayAttribute") ? "params " : "") + Name(p.ParameterType);
        string value = p.HasDefaultValue ? " = " + Literal(p.RawDefaultValue) : "";
        return $"{type} {p.Name}{value}";
    }

    internal static string Literal(object value) => value switch
    {
        null => "null",
        string s => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"",
        bool b => b ? "true" : "false",
        float f => f.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "f",
        double d => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        IFormattable x => x.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    private static readonly Dictionary<string, string> Aliases = new()
    {
        ["System.Void"] = "void", ["System.Boolean"] = "bool", ["System.Byte"] = "byte", ["System.SByte"] = "sbyte",
        ["System.Int16"] = "short", ["System.UInt16"] = "ushort", ["System.Int32"] = "int", ["System.UInt32"] = "uint",
        ["System.Int64"] = "long", ["System.UInt64"] = "ulong", ["System.Single"] = "float", ["System.Double"] = "double",
        ["System.Decimal"] = "decimal", ["System.Char"] = "char", ["System.String"] = "string", ["System.Object"] = "object",
    };

    internal static string Name(Type type)
    {
        if (!type.IsGenericParameter && !type.HasElementType && type.FullName is { } full && Aliases.TryGetValue(full, out var alias)) return alias;
        if (type.IsGenericParameter) return type.Name;
        if (type.IsArray) return Name(type.GetElementType()) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        if (type.IsPointer) return Name(type.GetElementType()) + "*";
        if (type.IsConstructedGenericType && type.GetGenericTypeDefinition().FullName == "System.Nullable`1") return Name(type.GetGenericArguments()[0]) + "?";
        string name = type.IsNested ? Name(type.DeclaringType) + "." + Plain(type) : (type.Namespace is { } ns ? ns + "." : "") + Plain(type);
        if (type.IsGenericType)
        {
            var args = type.GetGenericArguments();
            int own = args.Length - (type.IsNested ? type.DeclaringType.GetGenericArguments().Length : 0);
            if (own > 0) name += "<" + string.Join(", ", args.Skip(args.Length - own).Select(Name)) + ">";
        }
        return name;
    }

    private static string Plain(Type type) => type.Name is var n && n.IndexOf('`') is var i and >= 0 ? n[..i] : type.Name;
}
