using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Where third-party code runs inside the plugin: each slot has its own isolation rule (docs/extensions.md, "Faults").
/// </summary>
public enum ExtensionSlot
{
    /// <summary>A modifier's <see cref="InputModifier.Apply"/>: its output is zero for that tick.</summary>
    Modifier,
    /// <summary>A trigger's update: the set it is in does not fire that tick (an action already firing ends).</summary>
    Trigger,
    /// <summary>A condition's <see cref="InputCondition.Evaluate"/>: it reads as not met.</summary>
    Condition,
    /// <summary>A sequence node's <see cref="SequenceNode.Enter"/> or <see cref="SequenceNode.Update"/>: the sequence starts over.</summary>
    SequenceNode,
    /// <summary>A sequence's <see cref="IEventEffect"/>: the effect is skipped; the sequence goes on.</summary>
    EventEffect,
    /// <summary>A backend's attach, detach, poll, posted action or event handling: that call is skipped.</summary>
    Backend,
    /// <summary>A rumble, force feedback or adaptive trigger output: that call is skipped; stops are retried.</summary>
    Output,
    /// <summary>A custom payload's own methods, or its registered reader: the payload is left out.</summary>
    Payload,
    /// <summary>An <see cref="IRawInputObserver"/>: the observation is skipped; input is not affected.</summary>
    Observer,
    /// <summary>A callback or event handler of game code (action callbacks, signals' C# events): that handler is skipped.</summary>
    Callback,
}

/// <summary>
/// One exception thrown by third-party code that the plugin caught (<see cref="ExtensionFaults"/>). The exception never
/// leaves the tick: the slot's rule says what the plugin did instead (<see cref="ExtensionSlot"/>).
/// </summary>
public sealed class ExtensionFault
{
    internal ExtensionFault(ExtensionSlot slot, Type extensionType, string member, Exception exception, InputUserId user, string action,
        bool isInternal = false)
    {
        IsInternal = isInternal;
        Slot = slot;
        ExtensionType = extensionType;
        Member = member ?? string.Empty;
        Exception = exception;
        User = user;
        Action = action ?? string.Empty;
    }

    /// <summary>The kind of extension point.</summary>
    public ExtensionSlot Slot { get; }

    /// <summary>The type of the code that threw (the custom trigger's class, the backend's…); null for a delegate's target that is unknown.</summary>
    public Type ExtensionType { get; }

    /// <summary>The member that threw ("Apply", "Update", "Poll"…).</summary>
    public string Member { get; }

    /// <summary>What it threw.</summary>
    public Exception Exception { get; }

    /// <summary>The user being evaluated, or the default id when the call belongs to no user (a backend's poll).</summary>
    public InputUserId User { get; }

    /// <summary>The id of the action being evaluated, or empty.</summary>
    public string Action { get; }

    /// <summary>
    /// True when the code that threw is the plugin's own (a built-in modifier, trigger, backend or output, not a class
    /// or handler of yours): a bug in the plugin, isolated the same way, logged as one, and thrown instead under
    /// <see cref="ExtensionFaults.ThrowInternalFaults"/>.
    /// </summary>
    public bool IsInternal { get; }

    /// <inheritdoc/>
    public override string ToString()
        => $"{(IsInternal ? "internal " : "")}{Slot} {ExtensionType?.FullName ?? "?"}.{Member}{(Action.Length > 0 ? $" (action {Action})" : "")}: {Exception?.GetType().Name}: {Exception?.Message}";
}

/// <summary>
/// The exceptions third-party extensions threw inside the plugin and what was done about them. A custom trigger,
/// modifier, condition, sequence node, backend, output or payload that throws never stops input for anyone: the call is
/// isolated, the slot fails closed (no input rather than wrong or stuck input) and the fault is reported here.
/// </summary>
/// <remarks>
/// Each distinct fault (slot, type and member) is logged once with <c>GD.PushError</c> until <see cref="Clear"/>; every
/// occurrence is counted and raised on <see cref="Raised"/>. <see cref="Recent"/> keeps the last
/// <see cref="RecentCapacity"/>. Reported on the thread that caught it (the main thread, except a backend's posted actions,
/// which run on the main thread too).
/// </remarks>
public static class ExtensionFaults
{
    /// <summary>How many faults <see cref="Recent"/> keeps.</summary>
    public const int RecentCapacity = 32;

    private static readonly object Gate = new();
    private static readonly Queue<ExtensionFault> RecentQueue = new();
    private static readonly HashSet<(ExtensionSlot, Type, string)> Logged = new();
    private static long _count;

    /// <summary>
    /// Strict mode for tests and debugging: a fault of the plugin's own code (<see cref="ExtensionFault.IsInternal"/>)
    /// is recorded and then thrown out of the call that caught it, with its original stack, instead of being isolated, so
    /// a bug in the plugin fails the test that hit it rather than quietly turning input off. Faults of third-party code
    /// are isolated either way. Off by default: a shipped game reports the bug and keeps running.
    /// </summary>
    public static bool ThrowInternalFaults { get; set; }

    /// <summary>Raised for every fault, after it is recorded. A handler that throws is ignored.</summary>
    public static event Action<ExtensionFault> Raised;

    /// <summary>How many faults were caught since the start or the last <see cref="Clear"/>.</summary>
    public static long Count { get { lock (Gate) return _count; } }

    /// <summary>The last faults, oldest first (at most <see cref="RecentCapacity"/>).</summary>
    public static IReadOnlyList<ExtensionFault> Recent { get { lock (Gate) return RecentQueue.ToArray(); } }

    /// <summary>Forgets every fault: the count, <see cref="Recent"/>, and which ones were logged.</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            RecentQueue.Clear();
            Logged.Clear();
            _count = 0;
        }
    }

    /// <summary>Records a fault caught from <paramref name="extension"/> (an object, or the <see cref="Type"/> itself).</summary>
    internal static ExtensionFault Report(ExtensionSlot slot, object extension, string member, Exception exception,
        InputPlayer player = null, EnhancedInputAction action = null)
    {
        // A delegate (a stop command, a handler) is named by the code that threw, not by the closure that called it.
        var type = extension as Type ?? (extension is null or Delegate || IsClosure(extension.GetType())
            ? exception?.TargetSite?.DeclaringType ?? (extension as Delegate)?.Method.DeclaringType
            : extension.GetType());
        var user = player?.OwningUser?.Id ?? default;
        // A bug of the plugin's own: the code that threw is the plugin's AND the slot holds the plugin's own object. A
        // built-in wrapper around third-party code (the eye-tracker backend around a tracker) is not, and neither is a
        // game's callback that called into the plugin and got an exception back.
        var holder = extension switch { Type t => t, Delegate del => del.Method.DeclaringType, null => null, _ => extension.GetType() };
        bool isInternal = holder?.Assembly == PluginAssembly && ThrowerAssembly(exception) == PluginAssembly;
        var fault = new ExtensionFault(slot, type, member, exception, user, action?.Id.ToString(), isInternal);
        bool log;
        lock (Gate)
        {
            _count++;
            RecentQueue.Enqueue(fault);
            while (RecentQueue.Count > RecentCapacity) RecentQueue.Dequeue();
            log = Logged.Add((slot, type, member ?? string.Empty));
        }
        if (log)
            GD.PushError(isInternal
                ? $"[GodotEnhancedInput] INTERNAL ERROR, a bug in the plugin (please report it): {fault} — isolated; reported once (ExtensionFaults). {exception}"
                : $"[GodotEnhancedInput] {fault} — isolated; reported once (ExtensionFaults). {exception}");
        var handlers = Raised;
        if (handlers != null)
        {
            foreach (Action<ExtensionFault> handler in handlers.GetInvocationList())
            {
                try { handler(fault); }
                catch (Exception) { /* a fault handler must not become a fault of its own */ }
            }
        }
        if (isInternal && ThrowInternalFaults && exception != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception).Throw();
        return fault;
    }

    private static readonly System.Reflection.Assembly PluginAssembly = typeof(ExtensionFaults).Assembly;

    // The assembly of the innermost frame that is not the .NET or Godot runtime: whose code threw (a
    // KeyNotFoundException thrown by a dictionary counts against the code that looked the key up).
    private static System.Reflection.Assembly ThrowerAssembly(Exception exception)
    {
        if (exception == null) return null;
        var frames = new System.Diagnostics.StackTrace(exception, false).GetFrames();
        foreach (var frame in frames)
        {
            var assembly = frame.GetMethod()?.DeclaringType?.Assembly;
            if (assembly == null || IsRuntime(assembly)) continue;
            return assembly;
        }
        return exception.TargetSite?.DeclaringType?.Assembly;
    }

    private static bool IsRuntime(System.Reflection.Assembly assembly)
    {
        var name = assembly.GetName().Name ?? string.Empty;
        return name == "System.Private.CoreLib" || name == "mscorlib" || name == "netstandard"
            || name.StartsWith("System.", StringComparison.Ordinal) || name.StartsWith("Microsoft.", StringComparison.Ordinal)
            || name == "GodotSharp" || name.StartsWith("GodotSharp", StringComparison.Ordinal);
    }

    private static bool IsClosure(Type type) => type.Name.StartsWith("<>", StringComparison.Ordinal);
}
