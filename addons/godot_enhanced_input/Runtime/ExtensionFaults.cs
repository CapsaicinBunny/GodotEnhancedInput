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

/// <summary>
/// The members of an extension the plugin reads outside the stage's own isolated call (<see cref="InputTrigger.Role"/>,
/// <c>ReadsOtherActions</c>): each is read here, so a member that throws is a fault of its slot, never an exception out of a
/// tick or a context change. What stands in for it fails closed: a trigger with no role blocks its set, and a stage that
/// cannot say what it reads is taken to read other actions (its action is evaluated at every step).
/// </summary>
internal static class GuardedMembers
{
    internal static bool ReadsOtherActions(InputTrigger trigger)
    {
        if (trigger == null) return false;
        try { return trigger.ReadsOtherActions; }
        catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.Trigger, trigger, nameof(InputTrigger.ReadsOtherActions), e); return true; }
    }

    internal static bool ReadsOtherActions(InputModifier modifier)
    {
        if (modifier == null) return false;
        try { return modifier.ReadsOtherActions; }
        catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.Modifier, modifier, nameof(InputModifier.ReadsOtherActions), e); return true; }
    }

    internal static bool ReadsOtherActions(InputCondition condition)
    {
        if (condition == null) return false;
        try { return condition.ReadsOtherActions; }
        catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.Condition, condition, nameof(InputCondition.ReadsOtherActions), e); return true; }
    }

    internal static bool ReadsOtherActions(SequenceNode node)
    {
        if (node == null) return false;
        try { return node.ReadsOtherActions; }
        catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.SequenceNode, node, nameof(SequenceNode.ReadsOtherActions), e); return true; }
    }

    /// <summary>Whether the trigger reads one field of a structured value, or false (reported) when that threw.</summary>
    internal static bool TrySupportsFieldTargeting(InputTrigger trigger, InputPlayer player, EnhancedInputAction action, out bool targets)
    {
        try { targets = trigger.SupportsFieldTargeting; return true; }
        catch (Exception e)
        {
            ExtensionFaults.Report(ExtensionSlot.Trigger, trigger, nameof(InputTrigger.SupportsFieldTargeting), e, player, action);
            targets = false;
            return false;
        }
    }

    /// <summary>Whether a sequence node has a time window, or false (reported) when that threw: the run starts over.</summary>
    internal static bool TryHasWindow(SequenceNode node, in SequenceContext context, out bool hasWindow)
    {
        try { hasWindow = node.HasWindow; return true; }
        catch (Exception e)
        {
            ExtensionFaults.Report(ExtensionSlot.SequenceNode, node, nameof(SequenceNode.HasWindow), e, context.Player, context.Action);
            hasWindow = false;
            return false;
        }
    }

    /// <summary>The actions a node waits for, added to <paramref name="into"/>; a node that throws adds none (reported).</summary>
    internal static void CollectActions(SequenceNode node, System.Collections.Generic.List<EnhancedInputAction> into)
    {
        if (node == null) return;
        try { node.CollectActions(into); }
        catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.SequenceNode, node, nameof(SequenceNode.CollectActions), e); }
    }

    /// <summary>The trigger's role, or false (reported) when reading it threw: the caller fails its set closed.</summary>
    internal static bool TryRole(InputTrigger trigger, InputPlayer player, EnhancedInputAction action, out TriggerRole role)
    {
        try { role = trigger.Role; return true; }
        catch (Exception e)
        {
            ExtensionFaults.Report(ExtensionSlot.Trigger, trigger, nameof(InputTrigger.Role), e, player, action);
            role = TriggerRole.Blocker;
            return false;
        }
    }
}

/// <summary>
/// Raises a C# event of the plugin one handler at a time: a handler that throws is reported as a
/// <see cref="ExtensionSlot.Callback"/> fault and skipped, and the handlers after it still run, so game code that throws
/// never ends a tick, loses the input that raised the event or keeps the plugin's own handlers from running.
/// </summary>
internal static class GuardedEvents
{
    internal static void Raise(Action handlers, string member, InputPlayer player = null)
    {
        if (handlers == null) return;
        if (handlers.HasSingleTarget)
        {
            try { handlers(); }
            catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.Callback, handlers, member, e, player); }
            return;
        }
        foreach (var handler in Delegate.EnumerateInvocationList(handlers))
        {
            try { handler(); }
            catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.Callback, handler, member, e, player); }
        }
    }

    internal static void Raise<T>(Action<T> handlers, T arg, string member, InputPlayer player = null, EnhancedInputAction action = null)
    {
        if (handlers == null) return;
        if (handlers.HasSingleTarget)
        {
            try { handlers(arg); }
            catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.Callback, handlers, member, e, player, action); }
            return;
        }
        foreach (var handler in Delegate.EnumerateInvocationList(handlers))
        {
            try { handler(arg); }
            catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.Callback, handler, member, e, player, action); }
        }
    }

    internal static void Raise<T1, T2>(Action<T1, T2> handlers, T1 first, T2 second, string member, InputPlayer player = null)
    {
        if (handlers == null) return;
        if (handlers.HasSingleTarget)
        {
            try { handlers(first, second); }
            catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.Callback, handlers, member, e, player); }
            return;
        }
        foreach (var handler in Delegate.EnumerateInvocationList(handlers))
        {
            try { handler(first, second); }
            catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.Callback, handler, member, e, player); }
        }
    }

    internal static void Raise<T1, T2, T3>(Action<T1, T2, T3> handlers, T1 first, T2 second, T3 third, string member)
    {
        if (handlers == null) return;
        foreach (var handler in Delegate.EnumerateInvocationList(handlers))
        {
            try { handler(first, second, third); }
            catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.Callback, handler, member, e); }
        }
    }
}
