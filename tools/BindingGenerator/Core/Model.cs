namespace BindingGenerator.Core;

// The language-neutral model of the script API: which C# members reach scripts and as which Godot-callable methods. A
// target (Targets/) renders it for one scripting language: names its types, checks its own rules, writes its files.
// Godot exposes a C# method to every script language by the same name through its object system, so the bindings and
// their names are shared; only the rendering (type names, reserved words, reference docs) is per language.

/// <summary>A type as it crosses Godot's Variant boundary.</summary>
internal enum VariantKind
{
    Void, Bool, Int, Float, String, StringName, NodePath, Struct, Object, Array, Dictionary, PackedArray, Variant, Enum, Callable, Signal, Rid,
}

/// <summary>A Godot-callable type. <see cref="Name"/>: the struct, class, enum or packed-array name.</summary>
internal sealed record BindingType(VariantKind Kind, string? Name = null, BindingType? Element = null, BindingType? Value = null, bool Flags = false)
{
    public static readonly BindingType Void = new(VariantKind.Void);
    public static readonly BindingType Variant = new(VariantKind.Variant);

    public override string ToString() => Kind switch
    {
        VariantKind.Array when Element != null => $"Array<{Element}>",
        VariantKind.Dictionary when Element != null => $"Dictionary<{Element}, {Value}>",
        _ when Name != null => Name,
        _ => Kind.ToString(),
    };
}

/// <summary>How a value is converted between the C# member and its binding.</summary>
internal enum Conversion
{
    None,
    /// <summary>A C# list of Godot objects returned as a typed Godot array.</summary>
    ToTypedArray,
    /// <summary>A C# list of strings returned as a string array (a PackedStringArray in scripts).</summary>
    ToStringArray,
}

internal sealed record BindingParameter(string Name, BindingType Type, string CSharpType)
{
    /// <summary>For a Variant a [ScriptParameter] adapter resolves: the C# type it resolves to (EnhancedInputAction).</summary>
    public string? Accepts { get; init; }
}

/// <summary>Where a script method comes from.</summary>
internal enum FormOrigin
{
    /// <summary>Written by the generator from a C# member.</summary>
    Generated,
    /// <summary>Written by hand for a [ScriptManual] member.</summary>
    Manual,
    /// <summary>Written by hand for a member the naming rules cover: the generator could write it (migration pending).</summary>
    HandWritten,
    /// <summary>Written by hand with no C# member ([ScriptOnly]).</summary>
    ScriptOnly,
    /// <summary>
    /// A snake_case method that is not public: Godot exposes every method of a script class whatever its C# access, so
    /// scripts can still call it. Listed so the manifest says what scripts can call; an error under --strict.
    /// </summary>
    NotPublic,
}

/// <summary>One script method: the contract a script sees.</summary>
internal sealed record ScriptMethod(
    string Type, string Name, IReadOnlyList<BindingParameter> Parameters, BindingType Returns, FormOrigin Origin, string? Member,
    string? Reason, Conversion Conversion = Conversion.None)
{
    /// <summary>For a generated form: the C# expression it forwards to, in terms of its parameters.</summary>
    public string? Body { get; init; }

    /// <summary>
    /// For a generated form: the checks that run before the call, each a statement that returns <see cref="Refused"/>
    /// when an argument is refused (an action that does not resolve, a number the enum's type cannot hold).
    /// </summary>
    public IReadOnlyList<string> Pre { get; init; } = Array.Empty<string>();

    /// <summary>For a generated form: how the call is guarded (the type's shared script-call contract, D7).</summary>
    public Guard Guard { get; init; }

    /// <summary>
    /// For a generated change on a type that implements <c>IScriptCalls.ScriptOpen</c> (a user feature, the tester): a
    /// closed object is refused before an action or context argument is looked up, not reported as an unknown name.
    /// </summary>
    public bool OpenBeforeLookup { get; init; }

    /// <summary>For a generated form of a void member on a guarded type: the script form answers whether it ran.</summary>
    public bool VoidAsBool { get; init; }

    /// <summary>For a generated form: what it returns when it refuses (null: <c>default</c>).</summary>
    public string? Refused { get; init; }

    /// <summary>Attributes a generated form carries, copied from its member ([UserRead], [UserChange], [ApiTier]).</summary>
    public IReadOnlyList<string> Attributes { get; init; } = Array.Empty<string>();

    /// <summary>For a generated form: the cref of its member in the doc comment (with the parameters, for an overload).</summary>
    public string? Cref { get; init; }

    /// <summary>For a generated script-only entry point (D13): what it does, its doc comment (it has no C# member to inherit from).</summary>
    public string? Summary { get; init; }

    /// <summary>
    /// For a generated form that returns a Godot collection or takes a Variant: written private (GDScript's form, not C#
    /// API; Godot registers it all the same), its collection released on the engine thread after Godot marshals it, its
    /// Variant arguments when it returns (#169).
    /// </summary>
    public bool Private { get; init; }

    /// <summary>
    /// For a generated form that takes a Variant: the parameters whose glue-made copies it disposes when it returns, on
    /// every path (#169 option B); such a form is private, GDScript's alone. Empty for any other form.
    /// </summary>
    public IReadOnlyList<string> ReleasedArguments { get; init; } = Array.Empty<string>();

    /// <summary>The C# return type the generated form declares.</summary>
    public string? CSharpReturn { get; init; }

    /// <summary>For a hand-written form: whether it is a plain forwarder the generator writes the same (see Reproduction).</summary>
    public Reproduction Reproduction { get; init; }

    /// <summary>A script property (read as <c>object.name</c>) rather than a method.</summary>
    public bool IsProperty { get; init; }

    /// <summary>The method's tier when [ApiTier] on it or on its C# member puts it apart from its type; else null.</summary>
    public string? Tier { get; init; }

    /// <summary>For a script property: whether scripts can assign it.</summary>
    public bool Writable { get; init; }

    /// <summary>For a generated script property scripts assign: its set accessor (checks and body in terms of <c>value</c>).</summary>
    public ScriptMethod? Setter { get; init; }

    /// <summary>The source file and line of a hand-written form.</summary>
    public string? Location { get; init; }
}

/// <summary>For a hand-written form of a member the rules cover: how close the generator's version is.</summary>
internal enum Reproduction
{
    NotApplicable,
    /// <summary>The generator writes the same method: same signature, same forwarding body.</summary>
    Exact,
    /// <summary>Same signature and body, other parameter names (the names scripts see in docs and completion).</summary>
    ParameterNames,
    /// <summary>A forwarder that declares int where the member has an enum: the generator declares the enum (an int to scripts).</summary>
    EnumAsInt,
    /// <summary>A forwarder with other attributes than the generator copies from the member.</summary>
    Attributes,
    /// <summary>The hand-written body does more than forward: it should become [ScriptManual], or lose that work.</summary>
    Custom,
    /// <summary>The signature differs from what the generator writes.</summary>
    Signature,
}

/// <summary>How a generated form runs its member (the type's <c>IScriptCalls</c>, when it has one).</summary>
internal enum Guard
{
    /// <summary>A plain call: whatever the member throws reaches the script.</summary>
    None,
    /// <summary>A caller error (ArgumentException, InvalidOperationException) is reported and answered with the refused value.</summary>
    Catch,
    /// <summary>A change ([UserChange], a feature's setter): as <see cref="Catch"/>, and a void member answers whether it ran.</summary>
    Change,
}

internal enum MemberClass { Generated, Manual, CSharpOnly }

/// <summary>A public C# member of a script-facing type and how it reaches scripts.</summary>
internal sealed record MemberEntry(string Type, string Member, string MemberKind, MemberClass Class, IReadOnlyList<string> Forms, string? Reason, string? FormsOn, bool Explicit);

internal sealed record EnumEntry(string ScriptName, string CSharpName, bool Flags, IReadOnlyList<(string Name, long Value)> Members);

internal sealed record TypeEntry(string Name, string BaseType, IReadOnlyList<string> BaseChain, IReadOnlyList<MemberEntry> Members, IReadOnlyList<ScriptMethod> Methods)
{
    /// <summary>The type's compatibility tier (ApiTier: Gameplay, Extension, Tooling, Unsupported), from the assembly's lists.</summary>
    public string Tier { get; init; } = "Unsupported";
}

internal sealed record ApiModel(IReadOnlyList<TypeEntry> Types, IReadOnlyList<EnumEntry> Enums);

internal enum Severity { Error, Warning, Info }

internal sealed record Diagnostic(Severity Severity, string Code, string Message, string? Location = null)
{
    public override string ToString() => $"{(Location != null ? Location + ": " : "")}{Severity.ToString().ToLowerInvariant()} {Code}: {Message}";
}
