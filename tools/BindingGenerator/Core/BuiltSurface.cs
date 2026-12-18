using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace BindingGenerator.Core;

/// <summary>
/// What Godot really registers for scripts in a compiled plugin assembly (<c>--check-built</c>): read from the
/// metadata and IL of the DLL a build configuration produced, not from the source. Godot's source generators (4.8) give
/// each script class a nested <c>GodotInternal</c> class whose <c>GetGodotMethodTrampolines</c> and
/// <c>GetGodotPropertyTrampolines</c> declare one trampoline (a static local function) per method, property or field a
/// script can call, read or write; the engine collects those trampolines and calls nothing else. Each trampoline's IL
/// names the member it reaches (a call to the method or accessor, a load or store of the field), so the members those
/// trampolines reference are exactly the script surface of that build.
/// <para>
/// The assembly is read with System.Reflection.Metadata: nothing is loaded or run, no Godot assembly needs to be
/// resolved, and the conditional code of each configuration (#if TOOLS) is what the compiler kept. A DLL whose
/// trampolines cannot be read this way (Godot changed its generators: a trampoline that names no member of its class,
/// or tables and trampolines that disagree) fails the check instead of passing it.
/// </para>
/// </summary>
internal static class BuiltSurface
{
    /// <summary>One member a trampoline reaches.</summary>
    /// <param name="Rule">Why a nonpublic member stays registered by rule (a [Tool] class's data, an [Export]), or null.</param>
    /// <param name="Decision">The reason of the [ScriptReachable] decision that keeps it (on the member, or for a public member on its class), or null.</param>
    /// <param name="ScriptPath">The res:// path of the script class (its own [ScriptPath], or its outer class's), or null when it has none.</param>
    public sealed record Reached(string DeclaringType, string Kind, string Name, string Signature, bool NonPublic, string? Rule, string? Decision, string Via,
        string? ScriptPath = null)
    {
        public DecidedMember ToDecided() => new(DeclaringType, Kind, Name, Signature, null);
    }

    public const string Internal = "GodotInternal";
    private static readonly string[] Collectors = { "GetGodotMethodTrampolines", "GetGodotPropertyTrampolines" };

    /// <summary>Every member the assembly's script trampolines reach; throws <see cref="InvalidDataException"/> when they cannot be read.</summary>
    public static List<Reached> Read(byte[] image)
    {
        using var pe = new PEReader(ImmutableArray.Create(image));
        if (!pe.HasMetadata) throw new InvalidDataException("not a .NET assembly");
        var md = pe.GetMetadataReader();
        var found = new Dictionary<EntityHandle, Reached>();
        int collectors = 0;
        foreach (var internalHandle in md.TypeDefinitions)
        {
            var godotInternal = md.GetTypeDefinition(internalHandle);
            if (md.GetString(godotInternal.Name) != Internal || godotInternal.GetDeclaringType().IsNil) continue;
            var script = godotInternal.GetDeclaringType();
            var scriptName = TypeName(md, script);
            if (godotInternal.GetMethods().Any(h => md.GetString(md.GetMethodDefinition(h).Name) == "GetGodotClassTrampolines")) collectors++;
            // What Godot names (the MethodName and PropertyName tables) and what it reaches (the trampolines) must agree:
            // a trampoline this check does not recognize fails it instead of going unseen.
            var named = new HashSet<string>(StringComparer.Ordinal);
            var trampolined = new HashSet<string>(StringComparer.Ordinal);
            foreach (var table in new[] { "MethodName", "PropertyName" })
                foreach (var nested in md.GetTypeDefinition(script).GetNestedTypes().Where(n => md.GetString(md.GetTypeDefinition(n).Name) == table))
                    foreach (var field in md.GetTypeDefinition(nested).GetFields())
                        named.Add(table + "." + md.GetString(md.GetFieldDefinition(field).Name));
            foreach (var methodHandle in godotInternal.GetMethods())
            {
                var method = md.GetMethodDefinition(methodHandle);
                var name = md.GetString(method.Name);
                // A static local function of a collector: <GetGodotMethodTrampolines>g__trampoline_2_Name|0_0.
                var collector = Collectors.FirstOrDefault(c => name.StartsWith("<" + c + ">g__trampoline_", StringComparison.Ordinal));
                if (collector == null) continue;
                int bar = name.IndexOf('|', StringComparison.Ordinal);
                var local = bar < 0 ? throw new InvalidDataException($"{scriptName}: trampoline {name} is not a local function.")
                    : name[(name.IndexOf(">g__", StringComparison.Ordinal) + 4)..bar];
                if (method.RelativeVirtualAddress == 0) throw new InvalidDataException($"{scriptName}: trampoline {name} has no body.");
                var references = References(md, pe.GetMethodBody(method.RelativeVirtualAddress), $"{scriptName}.{name}");
                var (key, reached) = collector == Collectors[0]
                    ? ReachedMethod(md, script, local, references, scriptName)
                    : ReachedData(md, script, local, references, scriptName);
                trampolined.Add((collector == Collectors[0] ? "MethodName." : "PropertyName.") + reached.Name);
                // A property is reached once per accessor: it is nonpublic for scripts when either accessor they use is.
                if (found.TryGetValue(key, out var seen) && (seen.NonPublic || !reached.NonPublic)) continue;
                found[key] = reached with { Via = $"{scriptName}.{Internal}.{local}", ScriptPath = ScriptPathOf(md, script) };
            }
            if (!named.SetEquals(trampolined))
                throw new InvalidDataException($"{scriptName}: Godot's tables and the trampolines differ ({string.Join(", ", named.Except(trampolined).Select(n => "no trampoline for " + n).Concat(trampolined.Except(named).Select(n => n + " not in the tables")))}).");
        }
        if (collectors == 0) throw new InvalidDataException("no GodotInternal.GetGodotClassTrampolines: not a plugin built with Godot 4.8's source generators?");
        return found.Values.OrderBy(r => r.DeclaringType, StringComparer.Ordinal).ThenBy(r => r.Signature, StringComparer.Ordinal).ToList();
    }

    // trampoline_{argument count}_{name}: the script type's own method of that name and arity (the one the IL calls,
    // among overloads of that arity). The IL may call it through the declaration it overrides.
    private static (EntityHandle, Reached) ReachedMethod(MetadataReader md, TypeDefinitionHandle script, string local, List<(EntityHandle Handle, string Name)> references, string scriptName)
    {
        var match = System.Text.RegularExpressions.Regex.Match(local, @"^trampoline_(\d+)_(.+)$");
        if (!match.Success) throw new InvalidDataException($"{scriptName}: unexpected method trampoline {local}.");
        int arity = int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var member = match.Groups[2].Value;
        if (references.All(r => r.Name != member)) throw new InvalidDataException($"{scriptName}: trampoline {local} does not call {member}.");
        var candidates = md.GetTypeDefinition(script).GetMethods()
            .Where(h => md.GetString(md.GetMethodDefinition(h).Name) == member
                        && md.GetMethodDefinition(h).DecodeSignature(new TypeNames(), null).ParameterTypes.Length == arity)
            .ToList();
        if (candidates.Count > 1) candidates = candidates.Where(c => references.Any(r => r.Handle == (EntityHandle)c)).ToList();
        if (candidates.Count != 1) throw new InvalidDataException($"{scriptName}: trampoline {local} matches {candidates.Count} method(s) {member} with {arity} argument(s).");
        return (candidates[0], DescribeMethod(md, candidates[0]));
    }

    // trampoline_get_{name} or trampoline_set_{name}: the script type's own property, or field, of that name.
    private static (EntityHandle, Reached) ReachedData(MetadataReader md, TypeDefinitionHandle script, string local, List<(EntityHandle Handle, string Name)> references, string scriptName)
    {
        var match = System.Text.RegularExpressions.Regex.Match(local, @"^trampoline_(get|set)_(.+)$");
        if (!match.Success) throw new InvalidDataException($"{scriptName}: unexpected property trampoline {local}.");
        var accessor = match.Groups[1].Value;
        var member = match.Groups[2].Value;
        var type = md.GetTypeDefinition(script);
        foreach (var handle in type.GetProperties())
        {
            var p = md.GetPropertyDefinition(handle);
            if (md.GetString(p.Name) != member) continue;
            if (references.All(r => r.Name != accessor + "_" + member)) throw new InvalidDataException($"{scriptName}: trampoline {local} does not call {accessor}_{member}.");
            var used = accessor == "get" ? p.GetAccessors().Getter : p.GetAccessors().Setter;
            if (used.IsNil) throw new InvalidDataException($"{scriptName}: trampoline {local}: {member} has no {accessor} accessor.");
            return (handle, DescribeProperty(md, handle, used));
        }
        foreach (var handle in type.GetFields())
        {
            if (md.GetString(md.GetFieldDefinition(handle).Name) != member) continue;
            if (references.All(r => r.Name != member)) throw new InvalidDataException($"{scriptName}: trampoline {local} does not access {member}.");
            return (handle, DescribeField(md, handle));
        }
        throw new InvalidDataException($"{scriptName}: trampoline {local}: no property or field {member} on the type.");
    }

    /// <summary>
    /// The configuration's script surface against the rules, as the generator applies them to the source: every nonpublic
    /// member a trampoline reaches on a class games ship (<paramref name="shipped"/>, the classes of the ExportRelease
    /// assembly; editor-only classes are left out, as for SB052) must be a [Tool] class's data or an [Export] (by rule)
    /// or kept by a [ScriptReachable] decision; and every member a decision keeps, on any of the plugin's classes, public
    /// or not, must be approved for <paramref name="configuration"/>, and every entry approved for it present (SB055).
    /// </summary>
    public static List<Diagnostic> Check(IReadOnlyList<Reached> reached, IReadOnlyList<ApprovedMember> approved, string configuration, string dll,
        IReadOnlySet<string> shipped)
    {
        var problems = new List<Diagnostic>();
        reached = Plugin(reached);
        foreach (var r in reached.Where(r => r.NonPublic && r.Rule == null && r.Decision == null && shipped.Contains(r.DeclaringType)))
            problems.Add(new Diagnostic(Severity.Error, "SB052",
                $"the {configuration} build ({dll}) registers {r.Kind} {r.DeclaringType}.{r.Name} ({r.Signature}) for scripts ({r.Via}): " +
                "mark it [IgnoreMember]."));
        problems.AddRange(Approvals.Check(reached.Where(r => r.Decision != null).Select(r => r.ToDecided()).ToList(), approved, configuration,
            $"the compiled assembly ({dll}) of"));
        return problems;
    }

    /// <summary>Every type the assembly defines, by the names <see cref="Reached.DeclaringType"/> uses.</summary>
    public static HashSet<string> Types(byte[] image)
    {
        using var pe = new PEReader(ImmutableArray.Create(image));
        var md = pe.GetMetadataReader();
        return md.TypeDefinitions.Select(t => TypeName(md, t)).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The plugin's folder, as Godot names it: the classes the check covers (the demo and the samples are not the plugin).</summary>
    public const string PluginScripts = "res://" + Generator.AddonRelative + "/";

    /// <summary>
    /// The members of the plugin's classes: a class whose script path is under the plugin's folder, and a class Godot
    /// gives no script path (one outside a file of its name), which the check cannot place and so covers.
    /// </summary>
    public static List<Reached> Plugin(IEnumerable<Reached> reached)
        => reached.Where(r => r.ScriptPath == null || r.ScriptPath.StartsWith(PluginScripts, StringComparison.Ordinal)).ToList();

    // Every method and field a method body calls, loads or stores (in this assembly or another), with its name.
    private static List<(EntityHandle Handle, string Name)> References(MetadataReader md, MethodBodyBlock body, string where)
    {
        var found = new List<(EntityHandle, string)>();
        var il = body.GetILReader();
        while (il.RemainingBytes > 0)
        {
            int code = il.ReadByte();
            if (code == 0xFE) code = 0xFE00 | il.ReadByte();
            if (!Operands.TryGetValue((short)code, out var operand)) throw new InvalidDataException($"{where}: unknown IL opcode 0x{code:X}.");
            switch (operand)
            {
                case OperandType.InlineMethod or OperandType.InlineField:
                    var handle = MetadataTokens.EntityHandle(il.ReadInt32());
                    if (handle.Kind == HandleKind.MethodSpecification) handle = md.GetMethodSpecification((MethodSpecificationHandle)handle).Method;
                    found.Add((handle, handle.Kind switch
                    {
                        HandleKind.MethodDefinition => md.GetString(md.GetMethodDefinition((MethodDefinitionHandle)handle).Name),
                        HandleKind.FieldDefinition => md.GetString(md.GetFieldDefinition((FieldDefinitionHandle)handle).Name),
                        HandleKind.MemberReference => md.GetString(md.GetMemberReference((MemberReferenceHandle)handle).Name),
                        _ => "",
                    }));
                    break;
                case OperandType.InlineSwitch:
                    il.Offset += 4 * il.ReadInt32();
                    break;
                default:
                    il.Offset += Size(operand);
                    break;
            }
        }
        return found;
    }

    private static Reached DescribeField(MetadataReader md, FieldDefinitionHandle handle)
    {
        var f = md.GetFieldDefinition(handle);
        var access = Access(f.Attributes & FieldAttributes.FieldAccessMask);
        var name = md.GetString(f.Name);
        var signature = $"{access} {((f.Attributes & FieldAttributes.Static) != 0 ? "static " : "")}{f.DecodeSignature(new TypeNames(), null)} {name}";
        return Classify(md, f.GetDeclaringType(), "field", name, signature, access != "public", f.GetCustomAttributes());
    }

    // Nonpublic for scripts when the accessor they use is (beside a public getter, a private setter).
    private static Reached DescribeProperty(MetadataReader md, PropertyDefinitionHandle handle, MethodDefinitionHandle used)
    {
        var p = md.GetPropertyDefinition(handle);
        var accessors = p.GetAccessors();
        MethodDefinition? get = accessors.Getter.IsNil ? null : md.GetMethodDefinition(accessors.Getter);
        MethodDefinition? set = accessors.Setter.IsNil ? null : md.GetMethodDefinition(accessors.Setter);
        var any = md.GetMethodDefinition(used);
        var name = md.GetString(p.Name);
        var signature = $"{((any.Attributes & MethodAttributes.Static) != 0 ? "static " : "")}{p.DecodeSignature(new TypeNames(), null).ReturnType} {name} {{ "
                        + (get is { } g ? Access(g.Attributes & MethodAttributes.MemberAccessMask) + " get; " : "")
                        + (set is { } s ? Access(s.Attributes & MethodAttributes.MemberAccessMask) + " set; " : "") + "}";
        return Classify(md, any.GetDeclaringType(), "property", name, signature, Access(any.Attributes & MethodAttributes.MemberAccessMask) != "public", p.GetCustomAttributes());
    }

    private static Reached DescribeMethod(MetadataReader md, MethodDefinitionHandle handle)
    {
        var m = md.GetMethodDefinition(handle);
        var name = md.GetString(m.Name);
        var access = Access(m.Attributes & MethodAttributes.MemberAccessMask);
        var decoded = m.DecodeSignature(new TypeNames(), null);
        var signature = $"{access} {((m.Attributes & MethodAttributes.Static) != 0 ? "static " : "")}{decoded.ReturnType} {name}({string.Join(", ", decoded.ParameterTypes)})";
        return Classify(md, m.GetDeclaringType(), "method", name, signature, access != "public", m.GetCustomAttributes());
    }

    private static Reached Classify(MetadataReader md, TypeDefinitionHandle type, string kind, string name, string signature, bool nonPublic,
        CustomAttributeHandleCollection attributes)
    {
        var typeName = TypeName(md, type);
        var decision = ReachableReason(md, attributes) ?? (nonPublic ? null : ReachableReason(md, md.GetTypeDefinition(type).GetCustomAttributes()));
        string? rule = null;
        if (nonPublic && kind != "method" && IsTool(md, type)) rule = "[Tool] class: the editor's reload restores it";
        else if (nonPublic && Has(md, attributes, "Godot.ExportAttribute")) rule = "[Export]";
        return new Reached(typeName, kind, name, signature, nonPublic, rule, rule == null ? decision : null, "");
    }

    public const string ScriptPathAttribute = "Godot.ScriptPathAttribute";

    // The [ScriptPath("res://...")] Godot's generator gives a class in a file of its name; a nested class has its outer class's.
    private static string? ScriptPathOf(MetadataReader md, TypeDefinitionHandle type)
    {
        for (var t = type; !t.IsNil; t = md.GetTypeDefinition(t).GetDeclaringType())
            foreach (var handle in md.GetTypeDefinition(t).GetCustomAttributes())
            {
                var attribute = md.GetCustomAttribute(handle);
                if (AttributeType(md, attribute) != ScriptPathAttribute) continue;
                var blob = md.GetBlobReader(attribute.Value);
                if (blob.ReadUInt16() != 1) throw new InvalidDataException("a [ScriptPath] attribute blob without its prolog");
                return blob.ReadSerializedString();
            }
        return null;
    }

    // Godot runs a class in the editor when it has [Tool] itself (not inherited) or is nested in such a class.
    private static bool IsTool(MetadataReader md, TypeDefinitionHandle type)
    {
        var t = md.GetTypeDefinition(type);
        return Has(md, t.GetCustomAttributes(), ScriptSurface.ToolAttribute)
               || !t.GetDeclaringType().IsNil && Has(md, md.GetTypeDefinition(t.GetDeclaringType()).GetCustomAttributes(), ScriptSurface.ToolAttribute);
    }

    private static bool Has(MetadataReader md, CustomAttributeHandleCollection attributes, string type)
        => attributes.Any(a => AttributeType(md, md.GetCustomAttribute(a)) == type);

    private static string? ReachableReason(MetadataReader md, CustomAttributeHandleCollection attributes)
    {
        foreach (var handle in attributes)
        {
            var attribute = md.GetCustomAttribute(handle);
            if (AttributeType(md, attribute) != ScriptSurface.ReachableAttribute) continue;
            var blob = md.GetBlobReader(attribute.Value);
            if (blob.ReadUInt16() != 1) throw new InvalidDataException("a [ScriptReachable] attribute blob without its prolog");
            return blob.ReadSerializedString() ?? "";
        }
        return null;
    }

    private static string AttributeType(MetadataReader md, CustomAttribute attribute)
    {
        EntityHandle type = attribute.Constructor.Kind switch
        {
            HandleKind.MethodDefinition => md.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType(),
            HandleKind.MemberReference => md.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent,
            _ => default,
        };
        return type.Kind switch
        {
            HandleKind.TypeDefinition => TypeName(md, (TypeDefinitionHandle)type),
            HandleKind.TypeReference => TypeNames.Reference(md, (TypeReferenceHandle)type),
            _ => "",
        };
    }

    public static string TypeName(MetadataReader md, TypeDefinitionHandle handle)
    {
        var t = md.GetTypeDefinition(handle);
        var name = md.GetString(t.Name);
        if (!t.GetDeclaringType().IsNil) return TypeName(md, t.GetDeclaringType()) + "+" + name;
        var ns = md.GetString(t.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    private static string Access(FieldAttributes access) => access switch
    {
        FieldAttributes.Public => "public",
        FieldAttributes.Assembly => "internal",
        FieldAttributes.Family => "protected",
        FieldAttributes.FamORAssem => "protected internal",
        FieldAttributes.FamANDAssem => "private protected",
        _ => "private",
    };

    private static string Access(MethodAttributes access) => access switch
    {
        MethodAttributes.Public => "public",
        MethodAttributes.Assembly => "internal",
        MethodAttributes.Family => "protected",
        MethodAttributes.FamORAssem => "protected internal",
        MethodAttributes.FamANDAssem => "private protected",
        _ => "private",
    };

    private static readonly Dictionary<short, OperandType> Operands = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(o => o.Value, o => o.OperandType);

    private static int Size(OperandType operand) => operand switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        _ => 4,
    };

    /// <summary>Type names as <see cref="Signatures"/> writes them.</summary>
    private sealed class TypeNames : ISignatureTypeProvider<string, object?>
    {
        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => "System." + typeCode switch
        {
            PrimitiveTypeCode.IntPtr => "IntPtr",
            PrimitiveTypeCode.UIntPtr => "UIntPtr",
            var c => c.ToString(),
        };

        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => TypeName(reader, handle);
        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => Reference(reader, handle);
        public string GetTypeFromSpecification(MetadataReader reader, object? context, TypeSpecificationHandle handle, byte rawTypeKind)
            => reader.GetTypeSpecification(handle).DecodeSignature(this, context);
        public string GetSZArrayType(string elementType) => elementType + "[]";
        public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[" + new string(',', shape.Rank - 1) + "]";
        public string GetByReferenceType(string elementType) => elementType + "&";
        public string GetPointerType(string elementType) => elementType + "*";
        public string GetPinnedType(string elementType) => elementType;
        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;
        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => genericType + "[" + string.Join(",", typeArguments) + "]";
        public string GetGenericTypeParameter(object? genericContext, int index) => "!" + index;
        public string GetGenericMethodParameter(object? genericContext, int index) => "!!" + index;
        public string GetFunctionPointerType(MethodSignature<string> signature) => "method*";

        public static string Reference(MetadataReader reader, TypeReferenceHandle handle)
        {
            var r = reader.GetTypeReference(handle);
            var name = reader.GetString(r.Name);
            if (r.ResolutionScope.Kind == HandleKind.TypeReference) return Reference(reader, (TypeReferenceHandle)r.ResolutionScope) + "+" + name;
            var ns = reader.GetString(r.Namespace);
            return ns.Length == 0 ? name : ns + "." + name;
        }
    }
}
