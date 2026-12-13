using System;
using System.Runtime.CompilerServices;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A reader of actions with the GDScript getters of <see cref="ScriptActionReads"/>: <see cref="InputUser"/> (the latest
/// tick) and <see cref="InputFrame"/> (a loop's publication). Its C# reads answer the getters.
/// </summary>
internal interface IScriptActionReader
{
    /// <summary>An action as GDScript gives it (the resource, its id or its name): null, with an error, when unknown.</summary>
    EnhancedInputAction ScriptAction(Variant action, string method);

    /// <summary>The facts the typed getters convert, for an action that is not null.</summary>
    ActionFacts ScriptFacts(EnhancedInputAction action);

    bool IsTriggered(EnhancedInputAction action);
    bool IsInputDown(EnhancedInputAction action);
    bool WasPressed(EnhancedInputAction action);
    bool WasReleased(EnhancedInputAction action);
    bool WasStarted(EnhancedInputAction action);
    bool WasTriggered(EnhancedInputAction action);
    bool WasCompleted(EnhancedInputAction action);
    bool WasCanceled(EnhancedInputAction action);
    bool HasBufferedTrigger(EnhancedInputAction action, double seconds);
    bool TryConsumeBufferedTrigger(EnhancedInputAction action, double withinSeconds);
    TriggerPhase GetPhase(EnhancedInputAction action);
    ActionSnapshot GetState(EnhancedInputAction action);
    ActionValue Read(EnhancedInputAction action);
}

/// <summary>
/// The GDScript getters of an <see cref="IScriptActionReader"/> (api-proposal.md §5), named after the calling export,
/// which reports its own name in an error. An action GDScript gives that is unknown reads as the neutral value.
/// </summary>
internal static class ScriptActionReads
{
    public static bool IsTriggered(IScriptActionReader reader, Variant action, [CallerMemberName] string method = null)
        => reader.ScriptAction(action, method) is { } a && reader.IsTriggered(a);

    public static bool IsInputDown(IScriptActionReader reader, Variant action, [CallerMemberName] string method = null)
        => reader.ScriptAction(action, method) is { } a && reader.IsInputDown(a);

    public static bool WasPressed(IScriptActionReader reader, Variant action, [CallerMemberName] string method = null)
        => reader.ScriptAction(action, method) is { } a && reader.WasPressed(a);

    public static bool WasReleased(IScriptActionReader reader, Variant action, [CallerMemberName] string method = null)
        => reader.ScriptAction(action, method) is { } a && reader.WasReleased(a);

    public static bool WasStarted(IScriptActionReader reader, Variant action, [CallerMemberName] string method = null)
        => reader.ScriptAction(action, method) is { } a && reader.WasStarted(a);

    public static bool WasTriggered(IScriptActionReader reader, Variant action, [CallerMemberName] string method = null)
        => reader.ScriptAction(action, method) is { } a && reader.WasTriggered(a);

    public static bool WasCompleted(IScriptActionReader reader, Variant action, [CallerMemberName] string method = null)
        => reader.ScriptAction(action, method) is { } a && reader.WasCompleted(a);

    public static bool WasCanceled(IScriptActionReader reader, Variant action, [CallerMemberName] string method = null)
        => reader.ScriptAction(action, method) is { } a && reader.WasCanceled(a);

    public static bool HasBufferedTrigger(IScriptActionReader reader, Variant action, double seconds, [CallerMemberName] string method = null)
        => reader.ScriptAction(action, method) is { } a && reader.HasBufferedTrigger(a, seconds);

    public static bool TryConsumeBufferedTrigger(IScriptActionReader reader, Variant action, double withinSeconds, [CallerMemberName] string method = null)
        => reader.ScriptAction(action, method) is { } a && reader.TryConsumeBufferedTrigger(a, withinSeconds);

    public static int Phase(IScriptActionReader reader, Variant action, [CallerMemberName] string method = null)
        => reader.ScriptAction(action, method) is { } a ? (int)reader.GetPhase(a) : 0;

    public static Godot.Collections.Dictionary State(IScriptActionReader reader, Variant action, [CallerMemberName] string method = null)
        => reader.ScriptAction(action, method) is { } a ? ScriptValues.SnapshotData(reader.GetState(a)) : null;

    public static Godot.Collections.Dictionary Value(IScriptActionReader reader, Variant action, [CallerMemberName] string method = null)
        => reader.ScriptAction(action, method) is { } a ? ScriptValues.ValueData(reader.Read(a)) : null;

    /// <summary>A typed read through <see cref="ScriptReads.Get{T}"/>.</summary>
    public static T Get<T>(IScriptActionReader reader, Variant action, T neutral = default, [CallerMemberName] string method = null)
    {
        var a = reader.ScriptAction(action, method);
        return ScriptReads.Get(a, Facts(reader, a), method, neutral);
    }

    /// <summary>A structured value as a Dictionary, through <see cref="ScriptReads.Structured"/>.</summary>
    public static Godot.Collections.Dictionary Structured(IScriptActionReader reader, Variant action, ActionValueKind kind,
                                                         Func<ActionValue, Godot.Collections.Dictionary> build, [CallerMemberName] string method = null)
    {
        var a = reader.ScriptAction(action, method);
        return ScriptReads.Structured(a, Facts(reader, a), kind, build, method);
    }

    public static Godot.Collections.Dictionary Sample(IScriptActionReader reader, Variant action, [CallerMemberName] string method = null)
    {
        var a = reader.ScriptAction(action, method);
        return ScriptValues.SampleData(a == null ? default : ScriptReads.Get<InputSample>(a, Facts(reader, a), method));
    }

    public static bool HasValue(IScriptActionReader reader, Variant action, [CallerMemberName] string method = null)
    {
        var a = reader.ScriptAction(action, method);
        return ScriptReads.Has(a, Facts(reader, a));
    }

    /// <summary>The read status as an int, through <see cref="ScriptReads.Status"/>.</summary>
    public static int ReadStatus(IScriptActionReader reader, Variant action, [CallerMemberName] string method = null)
    {
        var a = reader.ScriptAction(action, method);
        return (int)ScriptReads.Status(a, Facts(reader, a));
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
