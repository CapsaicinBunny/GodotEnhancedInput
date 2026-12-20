using System.Collections.Immutable;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;

namespace GodotEnhancedInput.ApiGate;

/// <summary>
/// A method body as text, one instruction per entry, with every token spelled out by name (types, members, strings) and
/// branch targets relative, so the same source gives the same text in any build. Used for what only an initializer
/// says, such as an exported property's default: two equal texts compute the same value from the same calls. It reads
/// the IL bytes; nothing is run.
/// </summary>
public sealed class IlText : IDisposable
{
    private static readonly Dictionary<ushort, OpCode> OpCodesByValue = typeof(OpCodes).GetFields()
        .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)).ToDictionary(o => (ushort)o.Value);

    private readonly PEReader _pe;
    private readonly MetadataReader _md;

    public IlText(string assemblyPath)
    {
        _pe = new PEReader(File.OpenRead(assemblyPath));
        _md = _pe.GetMetadataReader();
    }

    public void Dispose() => _pe.Dispose();

    /// <summary>One instruction as text, and the token of the method or field of this assembly it names (0 for none).</summary>
    public readonly record struct Instruction(string Text, int Local);

    /// <summary>The instructions of the method with this metadata token, or null when it has no body.</summary>
    public List<string> Instructions(int methodToken) => Decode(methodToken)?.Select(x => x.Text).ToList();

    /// <summary>
    /// The instructions, each with the method or field of this assembly it names, so a caller can follow what an
    /// initializer depends on.
    /// </summary>
    public List<Instruction> Decode(int methodToken)
    {
        var handle = (MethodDefinitionHandle)MetadataTokens.EntityHandle(methodToken);
        var method = _md.GetMethodDefinition(handle);
        if (method.RelativeVirtualAddress == 0) return null;
        var body = _pe.GetMethodBody(method.RelativeVirtualAddress);
        var il = body.GetILBytes();
        var lines = new List<Instruction>();
        var offsets = new List<int>();
        int i = 0;
        // First pass: instruction offsets, so branches can name an instruction index instead of a byte offset.
        while (i < il.Length)
        {
            offsets.Add(i);
            var op = Read(il, ref i);
            i += OperandSize(op, il, i);
        }
        int Index(int offset) { int k = offsets.BinarySearch(offset); return k >= 0 ? k : -1; }
        i = 0;
        int n = 0;
        while (i < il.Length)
        {
            var op = Read(il, ref i);
            string operand = "";
            int localToken = 0;
            switch (op.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineBrTarget: { int t = i + 1 + (sbyte)il[i]; operand = "@" + (Index(t) - n); break; }
                case OperandType.InlineBrTarget: { int t = i + 4 + BitConverter.ToInt32(il, i); operand = "@" + (Index(t) - n); break; }
                case OperandType.ShortInlineI: operand = (op == OpCodes.Ldc_I4_S ? (int)(sbyte)il[i] : il[i]).ToString(System.Globalization.CultureInfo.InvariantCulture); break;
                case OperandType.ShortInlineVar: operand = il[i].ToString(System.Globalization.CultureInfo.InvariantCulture); break;
                case OperandType.InlineVar: operand = BitConverter.ToUInt16(il, i).ToString(System.Globalization.CultureInfo.InvariantCulture); break;
                case OperandType.InlineI: operand = BitConverter.ToInt32(il, i).ToString(System.Globalization.CultureInfo.InvariantCulture); break;
                case OperandType.InlineI8: operand = BitConverter.ToInt64(il, i).ToString(System.Globalization.CultureInfo.InvariantCulture); break;
                case OperandType.ShortInlineR: operand = BitConverter.ToSingle(il, i).ToString("R", System.Globalization.CultureInfo.InvariantCulture); break;
                case OperandType.InlineR: operand = BitConverter.ToDouble(il, i).ToString("R", System.Globalization.CultureInfo.InvariantCulture); break;
                case OperandType.InlineString: operand = Listing.Literal(_md.GetUserString(MetadataTokens.UserStringHandle(BitConverter.ToInt32(il, i) & 0xFFFFFF))); break;
                case OperandType.InlineSwitch:
                {
                    int count = BitConverter.ToInt32(il, i), end = i + 4 + 4 * count;
                    operand = string.Join(",", Enumerable.Range(0, count).Select(k => "@" + (Index(end + BitConverter.ToInt32(il, i + 4 + 4 * k)) - n)));
                    break;
                }
                default:
                {
                    int token = BitConverter.ToInt32(il, i);
                    operand = Token(token);
                    var kind = MetadataTokens.EntityHandle(token).Kind;
                    if (kind == HandleKind.MethodDefinition || kind == HandleKind.FieldDefinition) localToken = token;
                    else if (kind == HandleKind.MethodSpecification
                             && _md.GetMethodSpecification((MethodSpecificationHandle)MetadataTokens.EntityHandle(token)).Method is { Kind: HandleKind.MethodDefinition } generic)
                        localToken = MetadataTokens.GetToken(generic);
                    break;
                }
            }
            i += OperandSize(op, il, i);
            lines.Add(new Instruction(operand.Length == 0 ? op.Name : op.Name + " " + operand, localToken));
            n++;
        }
        return lines;
    }

    /// <summary>
    /// What sets a static field of this assembly: the instructions of its type's static constructor from the previous
    /// static field store up to its own store, or null when it is a constant, an instance field or set nowhere there.
    /// </summary>
    public List<Instruction> StaticInitializer(int fieldToken)
    {
        var handle = (FieldDefinitionHandle)MetadataTokens.EntityHandle(fieldToken);
        var field = _md.GetFieldDefinition(handle);
        if ((field.Attributes & System.Reflection.FieldAttributes.Static) == 0 || (field.Attributes & System.Reflection.FieldAttributes.Literal) != 0) return null;
        var type = _md.GetTypeDefinition(field.GetDeclaringType());
        foreach (var m in type.GetMethods())
        {
            if (_md.GetString(_md.GetMethodDefinition(m).Name) != ".cctor") continue;
            var body = Decode(MetadataTokens.GetToken(m));
            if (body == null) return null;
            int end = body.FindIndex(x => x.Text.StartsWith("stsfld ", StringComparison.Ordinal) && x.Local == fieldToken);
            if (end < 0) return null;
            int begin = end == 0 ? 0 : body.FindLastIndex(end - 1, end, x => x.Text.StartsWith("stsfld ", StringComparison.Ordinal)) + 1;
            return body.GetRange(begin, end - begin + 1);
        }
        return null;
    }

    public bool IsMethod(int token) => MetadataTokens.EntityHandle(token).Kind == HandleKind.MethodDefinition;

    private static OpCode Read(byte[] il, ref int i)
    {
        ushort value = il[i++];
        if (value == 0xFE) value = (ushort)(0xFE00 | il[i++]);
        return OpCodesByValue[value];
    }

    private static int OperandSize(OpCode op, byte[] il, int i) => op.OperandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
        _ => 4,
    };

    // ------------------------------------------------------------------ tokens by name

    public string Token(int token)
    {
        var handle = MetadataTokens.EntityHandle(token);
        return handle.Kind switch
        {
            HandleKind.TypeDefinition or HandleKind.TypeReference or HandleKind.TypeSpecification => TypeName(handle),
            HandleKind.MethodDefinition => MethodName((MethodDefinitionHandle)handle),
            HandleKind.FieldDefinition => FieldName((FieldDefinitionHandle)handle),
            HandleKind.MemberReference => MemberRefName((MemberReferenceHandle)handle),
            HandleKind.MethodSpecification => MethodSpecName((MethodSpecificationHandle)handle),
            HandleKind.StandaloneSignature => "sig",
            _ => handle.Kind.ToString(),
        };
    }

    private string TypeName(EntityHandle handle)
    {
        switch (handle.Kind)
        {
            case HandleKind.TypeDefinition:
            {
                var t = _md.GetTypeDefinition((TypeDefinitionHandle)handle);
                var name = _md.GetString(t.Name);
                var declaring = t.GetDeclaringType();
                return declaring.IsNil ? Join(_md.GetString(t.Namespace), name) : TypeName(declaring) + "/" + name;
            }
            case HandleKind.TypeReference:
            {
                var t = _md.GetTypeReference((TypeReferenceHandle)handle);
                var name = _md.GetString(t.Name);
                return t.ResolutionScope.Kind == HandleKind.TypeReference ? TypeName((EntityHandle)t.ResolutionScope) + "/" + name : Join(_md.GetString(t.Namespace), name);
            }
            case HandleKind.TypeSpecification:
                return _md.GetTypeSpecification((TypeSpecificationHandle)handle).DecodeSignature(new Names(this), null);
            default:
                return handle.Kind.ToString();
        }
    }

    private static string Join(string ns, string name) => ns.Length == 0 ? name : ns + "." + name;

    private string MethodName(MethodDefinitionHandle handle)
    {
        var m = _md.GetMethodDefinition(handle);
        var sig = m.DecodeSignature(new Names(this), null);
        return $"{sig.ReturnType} {TypeName(m.GetDeclaringType())}::{_md.GetString(m.Name)}({string.Join(",", sig.ParameterTypes)})";
    }

    private string FieldName(FieldDefinitionHandle handle)
    {
        var f = _md.GetFieldDefinition(handle);
        return $"{f.DecodeSignature(new Names(this), null)} {TypeName(f.GetDeclaringType())}::{_md.GetString(f.Name)}";
    }

    private string MemberRefName(MemberReferenceHandle handle)
    {
        var r = _md.GetMemberReference(handle);
        string parent = r.Parent.Kind switch
        {
            HandleKind.MethodDefinition => MethodName((MethodDefinitionHandle)r.Parent),
            _ => TypeName(r.Parent),
        };
        string name = _md.GetString(r.Name);
        if (r.GetKind() == MemberReferenceKind.Field) return $"{r.DecodeFieldSignature(new Names(this), null)} {parent}::{name}";
        var sig = r.DecodeMethodSignature(new Names(this), null);
        return $"{sig.ReturnType} {parent}::{name}({string.Join(",", sig.ParameterTypes)})";
    }

    private string MethodSpecName(MethodSpecificationHandle handle)
    {
        var s = _md.GetMethodSpecification(handle);
        var args = s.DecodeSignature(new Names(this), null);
        return Token(MetadataTokens.GetToken(s.Method)) + "<" + string.Join(",", args) + ">";
    }

    private sealed class Names(IlText owner) : ISignatureTypeProvider<string, object>
    {
        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode.ToString();
        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => owner.TypeName(handle);
        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => owner.TypeName(handle);
        public string GetTypeFromSpecification(MetadataReader reader, object context, TypeSpecificationHandle handle, byte rawTypeKind) => owner.TypeName(handle);
        public string GetSZArrayType(string elementType) => elementType + "[]";
        public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[" + new string(',', shape.Rank - 1) + "]";
        public string GetByReferenceType(string elementType) => elementType + "&";
        public string GetPointerType(string elementType) => elementType + "*";
        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => genericType + "<" + string.Join(",", typeArguments) + ">";
        public string GetGenericTypeParameter(object context, int index) => "!" + index;
        public string GetGenericMethodParameter(object context, int index) => "!!" + index;
        public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";
        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType + (isRequired ? " modreq(" : " modopt(") + modifier + ")";
        public string GetPinnedType(string elementType) => elementType + " pinned";
    }
}
