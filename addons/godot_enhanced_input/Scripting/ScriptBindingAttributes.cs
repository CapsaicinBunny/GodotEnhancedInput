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

/// <summary>A generated binding under another name than the naming rules give (for a property: its getter's name).</summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Method | AttributeTargets.Property, AllowMultiple = true)]
[Conditional("GEI_SCRIPT_BINDINGS")]
internal sealed class ScriptBindAttribute : Attribute
{
    /// <summary>On the member itself.</summary>
    public ScriptBindAttribute(string name) { }

    /// <summary>On the assembly: the member of the type.</summary>
    public ScriptBindAttribute(Type type, string member, string name) { }

    /// <summary>For a property with a public setter: the setter's script name.</summary>
    public string Setter { get; set; }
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
