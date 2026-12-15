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

    // Tests: how many failures and recoveries were logged (one line each).
    [IgnoreMember]
    internal int StageFaultsLogged, StageRecoveriesLogged;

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
        StageFaultsLogged++;
        GD.PushError($"[GodotEnhancedInput] {Who()}: {action} {Where(compiled)}: {fault.Where} {fault.What}. "
            + (compiled == null ? "The action's own stages give nothing" : "The binding gives nothing")
            + (heldIt ? " and the activation it held is canceled (BindingChanged) unless another binding still holds it" : "")
            + " until it evaluates normally again (logged once until then)."
            + (fault.Exception != null ? $"\n{fault.Exception}" : ""));
        return Vector4.Zero;
    }

    // Bindings (binding null: an action's own stages) whose stages threw while a plan read what it needs of them, kept
    // from plan to plan while they still do so a rebuild logs nothing new; bounded by the bindings of the active
    // contexts (an entry no plan failed on is dropped). The ones failing in the plan being compiled, and the actions
    // whose own stages were checked in it.
    [IgnoreMember]
    private readonly Dictionary<(EnhancedInputAction Action, ActionBinding Binding), StageFault> _compileFaults = new();
    [IgnoreMember]
    private readonly HashSet<(EnhancedInputAction, ActionBinding)> _compileFailing = new();
    [IgnoreMember]
    private readonly Dictionary<EnhancedInputAction, bool> _actionStagesCompile = new();
    [IgnoreMember]
    private ReadCollector _compileProbe;

    [IgnoreMember]
    private void BeginCompileChecks()
    {
        _compileFailing.Clear();
        _actionStagesCompile.Clear();
    }

    // After a plan is compiled: a binding that failed in an earlier plan and not in this one compiles again (logged when
    // it is in the plan now; dropped silently when it left the contexts).
    [IgnoreMember]
    private void EndCompileChecks()
    {
        if (_compileFaults.Count == _compileFailing.Count) return;
        List<(EnhancedInputAction, ActionBinding)> over = null;
        foreach (var key in _compileFaults.Keys)
            if (!_compileFailing.Contains(key)) (over ??= new()).Add(key);
        if (over == null) return;
        foreach (var key in over)
        {
            _compileFaults.Remove(key, out var fault);
            if (!StillInPlan(key.Item1, key.Item2) || !_programs.ContainsKey(key.Item1)) continue;
            StageRecoveriesLogged++;
            GD.Print($"[GodotEnhancedInput] {Who()}: {key.Item1} {Where(key.Item1, key.Item2)}: compiles again ({fault.Where} had failed).");
        }
    }

    // Whether the plan can read what it needs of a binding's stages (and of its action's own, once per plan) without a
    // stage of the project's throwing: the reads the plan's scheduling makes (ScheduleReads), made once ahead in a scope.
    [IgnoreMember]
    private bool CompilesSafely(CompiledBinding compiled)
    {
        var action = compiled.Action;
        if (!_actionStagesCompile.TryGetValue(action, out bool actionCompiles))
        {
            bool shared = _layout != null || action.Stages.Shared;
            _actionStagesCompile[action] = actionCompiles = StagesCompile(action, null, shared ? ActionTriggers(action) : null, shared ? ActionModifiers(action) : null);
        }
        return actionCompiles && StagesCompile(action, compiled.Binding, compiled.Triggers, compiled.Modifiers);
    }

    [IgnoreMember]
    private bool StagesCompile(EnhancedInputAction action, ActionBinding binding, IList<InputTrigger> triggers, IList<InputModifier> modifiers)
    {
        if ((triggers == null || triggers.Count == 0) && (modifiers == null || modifiers.Count == 0)) return true;
        var outer = StageGuard.BeginScope();
        StageFault fault;
        try
        {
            if (ReadsOtherActions(triggers) || ModifiersReadOtherActions(modifiers))
            {
                var probe = _compileProbe ??= new ReadCollector(FindAction);
                probe.Clear();
                if (triggers != null) foreach (var trigger in triggers) probe.Trigger(trigger);
                if (modifiers != null) foreach (var modifier in modifiers) probe.Modifier(modifier);
                probe.Clear();
            }
        }
        finally { fault = StageGuard.EndScope(outer); }
        if (fault == null) return true;
        CompileFailed(action, binding, fault);
        return false;
    }

    // A binding (binding null: the action's own stages) the plan could not compile: logged when the failure is new for it.
    [IgnoreMember]
    private void CompileFailed(EnhancedInputAction action, ActionBinding binding, StageFault fault, bool scheduling = false)
    {
        var key = (action, binding);
        _compileFailing.Add(key);
        if (_compileFaults.TryGetValue(key, out var known) && known.SameAs(fault)) return;
        _compileFaults[key] = fault;
        StageFaultsLogged++;
        GD.PushError($"[GodotEnhancedInput] {Who()}: {action} {Where(action, binding)}: {fault.Where} {fault.What} while the plan was compiled. "
            + (scheduling ? "The action is evaluated at every step instead."
                : (binding == null ? "The action's bindings are" : "The binding is") + " left out of the plan (an activation it held is canceled, BindingChanged)"
                  + " until a plan compiles it: after an edit of its stages or contexts, or RefreshBindings().")
            + $"\n{fault.Exception}");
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
        StageRecoveriesLogged++;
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
    private string Who() => OwningUser is { } user ? (user.Name == user.Id.ToString() ? $"User {user.Id}" : $"User {user.Name} ({user.Id})") : $"Player {PlayerIndex}";

    [IgnoreMember]
    private static string Where(CompiledBinding compiled)
        => compiled == null ? "(its own modifiers and triggers)"
            : $"binding {compiled.Source?.Describe() ?? "(no input)"} in {ContextName(compiled.Entry?.Context)}";

    [IgnoreMember]
    private static string Where(EnhancedInputAction action, ActionBinding binding)
        => binding == null ? "(its own modifiers and triggers)" : $"binding {binding.Source?.Describe() ?? "(no input)"}";

    [IgnoreMember]
    private static string ContextName(EnhancedInputMappingContext context)
        => context == null ? "no context" : context.ResourceName is { Length: > 0 } name ? name : context.ToString();
}
