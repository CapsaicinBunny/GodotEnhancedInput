using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

// Refused evaluations: one log line when a binding's (or an action's own) stages start failing, one when they evaluate
// normally again, and nothing in between, however many ticks it goes on (see StageGuard).
internal partial class InputPlayer
{
    // The failures under way, by action and binding (null: the action's own stages): the authored binding, not its compiled
    // form, so a rebuilt plan does not make an old failure look new. Bounded by the bindings there are (see ForgetStageFaults).
    [IgnoreMember]
    private readonly Dictionary<(EnhancedInputAction Action, ActionBinding Binding), StageFault> _stageFaults = new();

    // What a refused binding (or action, compiled null) gives: nothing. Logs a stage failure when it is new for the binding;
    // a refusal for depth or work warns as it always did (CutTooDeep).
    [IgnoreMember]
    private Vector4 RefuseEvaluation(EnhancedInputAction action, CompiledBinding compiled, bool heldIt)
    {
        var fault = StageGuard.TakeFault();
        if (fault == null) return CutTooDeep(action);
        var key = (action, compiled?.Binding);
        if (_stageFaults.TryGetValue(key, out var known) && known.SameAs(fault)) return Vector4.Zero;
        _stageFaults[key] = fault;
        GD.PushError($"[GodotEnhancedInput] {Who()}: {action} {Where(compiled)}: {fault.Where} {fault.What}. "
            + (compiled == null ? "The action's own stages give nothing" : "The binding gives nothing")
            + (heldIt ? " and the activation it held is canceled (BindingChanged) unless another binding still holds it" : "")
            + " until it evaluates normally again (logged once until then)."
            + (fault.Exception != null ? $"\n{fault.Exception}" : ""));
        return Vector4.Zero;
    }

    // Whether a refused binding's triggers were keeping an activation without input (a buffered press, a pulse): their
    // phase as last evaluated (this step's, for the triggers that ran before the refusal).
    private static bool KeptActivation(BindingMemory memory)
    {
        foreach (var trigger in memory.Triggers)
            if (trigger != null && trigger.LastPhase != TriggerPhase.Idle) return true;
        return false;
    }

    // A binding (or action) evaluated whole: a failure it had is over.
    [IgnoreMember]
    private void StageEvaluated(EnhancedInputAction action, CompiledBinding compiled)
    {
        if (!_stageFaults.Remove((action, compiled?.Binding), out var fault)) return;
        GD.Print($"[GodotEnhancedInput] {Who()}: {action} {Where(compiled)}: evaluates normally again ({fault.Where} had failed).");
    }

    /// <summary>
    /// Forgets the failures of bindings no longer in the plan (a removed context or binding), so what is kept stays bounded
    /// by the bindings there are. A binding still there keeps its failure, so a rebuild logs nothing new for it.
    /// </summary>
    [IgnoreMember]
    private void ForgetStageFaults()
    {
        if (_stageFaults.Count == 0) return;
        List<(EnhancedInputAction, ActionBinding)> gone = null;
        foreach (var key in _stageFaults.Keys)
            if (!StillInPlan(key.Action, key.Binding)) (gone ??= new()).Add(key);
        if (gone != null) foreach (var key in gone) _stageFaults.Remove(key);
    }

    // An action's own stages stay with the action (one entry per action at most, even while it is unbound).
    [IgnoreMember]
    private bool StillInPlan(EnhancedInputAction action, ActionBinding binding)
    {
        if (binding == null) return true;
        if (!_programs.TryGetValue(action, out var program)) return false;
        foreach (var compiled in program.Bindings)
            if (ReferenceEquals(compiled.Binding, binding)) return true;
        return false;
    }

    [IgnoreMember]
    private string Who() => OwningUser is { } user ? $"User {user.Name} ({user.Id})" : $"Player {PlayerIndex}";

    [IgnoreMember]
    private static string Where(CompiledBinding compiled)
        => compiled == null ? "(its own modifiers and triggers)"
            : $"binding {compiled.Source?.ToString() ?? "(no source)"} in {ContextName(compiled.Entry?.Context)}";

    [IgnoreMember]
    private static string ContextName(EnhancedInputMappingContext context)
        => context == null ? "no context" : context.ResourceName is { Length: > 0 } name ? name : context.ToString();
}
