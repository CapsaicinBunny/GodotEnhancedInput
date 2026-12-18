using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A reader of actions scripts read through the generated bindings: <see cref="InputUser"/> (the latest tick) and
/// <see cref="InputFrame"/> (a loop's publication). The typed reads (<see cref="ScriptActionReads"/>) convert its facts.
/// </summary>
internal interface IScriptActionReader
{
    /// <summary>An action as GDScript gives it (the resource, its id or its name): null, with an error, when unknown.</summary>
    EnhancedInputAction ScriptAction(Variant action, string method);

    /// <summary>The facts the typed getters convert, for an action that is not null.</summary>
    ActionFacts ScriptFacts(EnhancedInputAction action);
}

/// <summary>
/// The shared adapters of the generated typed reads (D6: one generic read for every type of the assembly's [ScriptRead]
/// list) and of TryRead's script forms. Each takes the script method's name, which it reports in an error. An action a
/// script gives that is unknown reads as the neutral value.
/// </summary>
internal static class ScriptActionReads
{
    /// <summary>A typed read through <see cref="ScriptReads.Get{T}"/>; the neutral value is the type's (an empty string, the identity rotation).</summary>
    public static T Get<T>(IScriptActionReader reader, Variant action, string method)
    {
        var a = reader.ScriptAction(action, method);
        return ScriptReads.Get(a, Facts(reader, a), method, Neutral<T>());
    }

    /// <summary>A structured value as a Dictionary, through <see cref="ScriptReads.Structured"/>.</summary>
    public static Godot.Collections.Dictionary Structured(IScriptActionReader reader, Variant action, ActionValueKind kind,
                                                         Func<ActionValue, Godot.Collections.Dictionary> build, string method)
    {
        var a = reader.ScriptAction(action, method);
        if (kind != ActionValueKind.Custom || reader is IScriptCalls) return ScriptReads.Structured(a, Facts(reader, a), kind, build, method);
        // A reader whose bindings have no script-call guard (InputFrame): a payload that cannot give itself to GDScript
        // (ScriptValues.CustomData) refuses the read as that guard does, with an error naming the call and null.
        try { return ScriptReads.Structured(a, Facts(reader, a), kind, build, method); }
        catch (InvalidOperationException e) when (e.InnerException != null)
        {
            GD.PushError($"[GodotEnhancedInput] {method} on {reader}: {e.Message}");
            return null;
        }
    }

    /// <summary>has_value: whether the action has a usable value of its own kind (TryRead's answer).</summary>
    public static bool HasValue(IScriptActionReader reader, Variant action, string method)
    {
        var a = reader.ScriptAction(action, method);
        return ScriptReads.Has(a, Facts(reader, a));
    }

    /// <summary>get_read_status: TryRead's status for the action's own kind, through <see cref="ScriptReads.Status"/>.</summary>
    public static ReadStatus ReadStatus(IScriptActionReader reader, Variant action, string method)
    {
        var a = reader.ScriptAction(action, method);
        return ScriptReads.Status(a, Facts(reader, a));
    }

    private static T Neutral<T>()
    {
        if (typeof(T) == typeof(string)) return (T)(object)string.Empty;
        if (typeof(T) == typeof(Quaternion)) return (T)(object)Quaternion.Identity;
        return default;
    }

    private static ActionFacts Facts(IScriptActionReader reader, EnhancedInputAction action) => action == null ? default : reader.ScriptFacts(action);
}

/// <summary>The strict typed read every reader of <see cref="ActionFacts"/> shares: <c>Read&lt;T&gt;</c> throws what <c>TryRead&lt;T&gt;</c> reports as false.</summary>
internal static class FactReads
{
    /// <exception cref="ArgumentNullException">No action.</exception>
    /// <exception cref="NotSupportedException"><typeparamref name="T"/> is not a type actions read as.</exception>
    /// <exception cref="InvalidCastException">The action's kind does not read as <typeparamref name="T"/>.</exception>
    public static T Read<T>(EnhancedInputAction action, in ActionFacts facts)
    {
        if (!ValueReads.TryConvert(action, facts, out T value, out var error) && error != null) throw error;
        return value;
    }
}
