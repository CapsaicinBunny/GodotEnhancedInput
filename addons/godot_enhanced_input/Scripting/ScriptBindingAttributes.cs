using System;
using System.Diagnostics;

// How the C# API reaches scripts. tools/BindingGenerator reads these attributes from the source (with Roslyn) and writes
// the script bindings (the snake_case methods Godot exposes to GDScript) and their manifest; see tools/BindingGenerator/
// README.md. They are internal and [Conditional]: nothing of them is compiled into the plugin, so they cost a game nothing.
//
// A script-facing type is named by [ScriptApi]. Every public member of one is then exactly one of:
// - generated: the generator writes its binding from the naming rules, or from the name [ScriptBind] gives;
// - manual: [ScriptManual] names the hand-written methods that are its binding (they do real work: validation, a
//   different failure contract, Variant arguments);
// - C# only: [ScriptIgnore] says why scripts reach it another way or not at all.
// And every snake_case method on one belongs to a member that way, or is [ScriptOnly] with a reason. Nothing is left out
// silently: the generator's --check fails on an unclassified member and on a script method whose C# member is gone.
//
// Each attribute goes on the member itself, or on the assembly naming the type and the member (use nameof), so the
// classification of a type can live in one place (Scripting/ScriptBindings.cs).

namespace GodotEnhancedInput;

/// <summary>Marks a type scripts use; every public member of it must be classified (generated, manual or C# only).</summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class, AllowMultiple = true)]
[Conditional("GEI_SCRIPT_BINDINGS")]
internal sealed class ScriptApiAttribute : Attribute
{
    /// <summary>On the type itself.</summary>
    public ScriptApiAttribute() { }

    /// <summary>On the assembly: these types.</summary>
    public ScriptApiAttribute(params Type[] types) { }
}

/// <summary>A generated binding under another name than the naming rules give (for a property: its getter's name), or the names of an overload.</summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Method | AttributeTargets.Property, AllowMultiple = true)]
[Conditional("GEI_SCRIPT_BINDINGS")]
internal sealed class ScriptBindAttribute : Attribute
{
    /// <summary>
    /// On the member itself (on a method with overloads: on each overload). Two names for a method with optional
    /// parameters: the short form (the required arguments; the others take their C# defaults) and the full form.
    /// </summary>
    public ScriptBindAttribute(params string[] names) { }

    /// <summary>On the assembly: the member of the type.</summary>
    public ScriptBindAttribute(Type type, string member, params string[] names) { }

    /// <summary>For a property with a public setter: the setter's script name.</summary>
    public string Setter { get; set; }

    /// <summary>For a property: scripts read it as a property (<c>user.layouts</c>), not through a getter method.</summary>
    public bool Property { get; set; }

    /// <summary>
    /// The shared internal adapter the form forwards to, for a member whose script form takes or answers something its C#
    /// signature cannot carry (a generic read, an out value): <c>Type.Method</c>, a static method taking the object, the
    /// script arguments and the script method's name. The script signature is the adapter's, without the object and the
    /// name.
    /// </summary>
    public string Via { get; set; }

    /// <summary>For a property with a public setter: the shared internal adapter its setter goes through (as <see cref="Via"/>).</summary>
    public string SetterVia { get; set; }

    /// <summary>
    /// For a static member: the script type that holds its forms (scripts call no C# statics), a host forwarder (the
    /// host's <c>manual_route</c> for <c>InputRoute.Manual</c>). The member's type need not be [ScriptApi].
    /// </summary>
    public Type On { get; set; }

    /// <summary>
    /// What the form answers when it refuses a call (a C# expression), where the neutral value (false, 0, null, an empty
    /// list) would read as an answer: <c>try_set_route</c>'s empty list means "no conflict", so a refusal is null.
    /// </summary>
    public string Refused { get; set; }
}

/// <summary>
/// On a reader's generic read (<c>Read&lt;T&gt;</c>): its script forms are the typed reads of the assembly's
/// [ScriptRead] list, one list for every reader (D6).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
[Conditional("GEI_SCRIPT_BINDINGS")]
internal sealed class ScriptReadsAttribute : Attribute
{
}

/// <summary>
/// One typed read scripts get from a reader's generic read: <c>form(action)</c> reads the action as <c>type</c>
/// (converted by the type's [ScriptReturn] when it does not cross as it is), or as the structured <c>kind</c>, converted
/// by <c>converter</c> (Type.Method, taking the action's value).
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
[Conditional("GEI_SCRIPT_BINDINGS")]
internal sealed class ScriptReadAttribute : Attribute
{
    /// <summary>The read as <paramref name="type"/>.</summary>
    public ScriptReadAttribute(string form, Type type) { }

    /// <summary>The read of a structured value of <paramref name="kind"/> (an ActionValueKind name: use nameof), as the dictionary <paramref name="converter"/> builds.</summary>
    public ScriptReadAttribute(string form, string kind, string converter) { }
}

/// <summary>The member's binding is written by hand: these script methods (on this type, or on <see cref="On"/>).</summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Event, AllowMultiple = true)]
[Conditional("GEI_SCRIPT_BINDINGS")]
internal sealed class ScriptManualAttribute : Attribute
{
    /// <summary>On the member itself.</summary>
    public ScriptManualAttribute(params string[] forms) { }

    /// <summary>On the assembly: the member of the type.</summary>
    public ScriptManualAttribute(Type type, string member, params string[] forms) { }

    /// <summary>The type that holds the script methods, when not the member's own (scripts call no C# statics).</summary>
    public Type On { get; set; }

    /// <summary>
    /// Why the binding cannot be generated yet. With <see cref="Plan"/>, it makes the form an allow-listed exception (D16,
    /// approved by the owner one by one): listed by every run, and not an error under --strict.
    /// </summary>
    public string Reason { get; set; }

    /// <summary>How the exception goes away (what the generator needs to write the form).</summary>
    public string Plan { get; set; }
}

/// <summary>The member is C# only: scripts reach the same another way, or its type cannot cross into a script.</summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Event, AllowMultiple = true)]
[Conditional("GEI_SCRIPT_BINDINGS")]
internal sealed class ScriptIgnoreAttribute : Attribute
{
    /// <summary>On the member itself.</summary>
    public ScriptIgnoreAttribute(string reason) { }

    /// <summary>On the assembly: the member of the type.</summary>
    public ScriptIgnoreAttribute(Type type, string member, string reason) { }
}

/// <summary>A script method with no C# member of its own (a script-only convenience), with why.</summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Method, AllowMultiple = true)]
[Conditional("GEI_SCRIPT_BINDINGS")]
internal sealed class ScriptOnlyAttribute : Attribute
{
    /// <summary>On the script method itself.</summary>
    public ScriptOnlyAttribute(string reason) { }

    /// <summary>On the assembly: the script method of the type.</summary>
    public ScriptOnlyAttribute(Type type, string method, string reason) { }
}

/// <summary>An enum scripts pass as an int, published under this name in the generated named-values script (gei.gd).</summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
[Conditional("GEI_SCRIPT_BINDINGS")]
internal sealed class ScriptEnumAttribute : Attribute
{
    /// <summary>The enum, and its name in scripts.</summary>
    public ScriptEnumAttribute(Type type, string name) { }
}

/// <summary>
/// A C# parameter type scripts pass as a Variant (for an action: the resource, its id or its name). A generated binding
/// takes the Variant and converts it with <c>resolver</c>, an instance method of the script type (or of an interface it
/// implements) taking the Variant and the script method's name and returning the C# value, or null after reporting the
/// error. On null the binding returns its neutral value (false, 0, null) without calling the member.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
[Conditional("GEI_SCRIPT_BINDINGS")]
internal sealed class ScriptParameterAttribute : Attribute
{
    /// <summary>The C# parameter type, and the name of the method that resolves a script's Variant to it.</summary>
    public ScriptParameterAttribute(Type type, string resolver) { }
}

/// <summary>
/// A C# return type scripts get converted: a generated binding returns <c>converter(value)</c>, a static method
/// (Type.Method) taking the C# value and returning a Variant-compatible one (for a snapshot: its dictionary).
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
[Conditional("GEI_SCRIPT_BINDINGS")]
internal sealed class ScriptReturnAttribute : Attribute
{
    /// <summary>The C# return type, and the static method (Type.Method) that converts it for scripts.</summary>
    public ScriptReturnAttribute(Type type, string converter) { }
}

/// <summary>
/// A script-only capability (D13): the generated script method <c>name</c> calls this adapter, a private instance method
/// marked [IgnoreMember] that takes the script arguments and the script method's name. For what scripts alone need
/// (a rule's functions, a loader C# reaches another way); it adds no C# API.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
[Conditional("GEI_SCRIPT_BINDINGS")]
internal sealed class ScriptEntryAttribute : Attribute
{
    /// <summary>The script method's name, and what it does (its doc comment, and the manifest's reason).</summary>
    public ScriptEntryAttribute(string name, string summary) { }

    /// <summary>What the form answers when it refuses a call (a C# expression), as for <see cref="ScriptBindAttribute.Refused"/>.</summary>
    public string Refused { get; set; }
}

/// <summary>
/// Keeps a type's (or a member's) public C# members registered for scripts under their C# names, with the reason
/// (the generator's SB053 hides the rest; the reason is listed with the members it keeps). For a capability scripts have
/// only that way, until an owner's decision gives it a generated form. On a nonpublic member (never through its class)
/// it is SB052's one exception: a member the engine must call by name, recorded with why (SB052 covers every class the
/// game's assembly compiles: the plugin's, the demo's and the samples'). Every member it keeps must also
/// be approved, with its signature and build configurations, in tools/BindingGenerator/script-reachable-approved.json
/// (SB055). Kept in the assembly (not conditional), so the engine test that lists what scripts reach reads the same reason.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property | AttributeTargets.Method | AttributeTargets.Field)]
internal sealed class ScriptReachableAttribute : Attribute
{
    /// <summary>Why scripts keep these members by their C# names.</summary>
    public ScriptReachableAttribute(string reason) => Reason = reason;

    /// <summary>Why scripts keep these members by their C# names.</summary>
    public string Reason { get; }
}

/// <summary>
/// The member's script form is a private GDScript-facing adapter, not C# API (C# code uses the member): it returns the
/// member's users as a typed array, as a public form would, and hands the array's C# wrapper to
/// <see cref="ScriptArrayRelease"/>, which disposes it on the engine thread once Godot's glue has its own reference
/// (#169). The generator writes the form private and [ScriptReachable] with the reason; each such form is an entry of
/// tools/BindingGenerator/script-reachable-approved.json, approved by the project owner one by one. Only a member whose
/// form returns a typed array of Godot objects can have it.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Property)]
[Conditional("GEI_SCRIPT_BINDINGS")]
internal sealed class ScriptReleasedArrayAttribute : Attribute
{
    /// <summary>Why the form releases its array this way (the [ScriptReachable] reason the generated form carries).</summary>
    public ScriptReleasedArrayAttribute(string reason) { }
}
