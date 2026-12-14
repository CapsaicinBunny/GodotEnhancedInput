using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Opt-in tracing of the whole pipeline for <see cref="InputProfiler"/>.</summary>
internal partial class InputPlayer
{
    private InputProfiler _profiler;
    private ProfiledFrame _profileFrame;
    [IgnoreMember]
    private ProfiledStepKind _profileStep;
    // Held in a plain class: an enum array field on a node would be saved by Godot when the editor
    // reloads the assembly.
    private sealed class TraceScratch
    {
        private const int PoolLimit = 128;
        public TriggerPhase[] Phases = Array.Empty<TriggerPhase>();
        public readonly Stack<ProfiledAction> Actions = new();
        public readonly Stack<ProfiledBinding> Bindings = new();
        public readonly Stack<ProfiledModifierStage> Modifiers = new();
        public readonly Stack<ProfiledTriggerResult> Triggers = new();

        // The profiler exposes retained entries to callers. Only traces rejected by Keep can be reused.
        public void Recycle(ProfiledAction action)
        {
            foreach (var binding in action.Bindings)
            {
                RecycleChildren(binding.ModifierStages, binding.TriggerResults);
                binding.Sample = default;
                if (Bindings.Count < PoolLimit && (binding.ModifierStages?.Capacity ?? 0) <= PoolLimit &&
                    (binding.TriggerResults?.Capacity ?? 0) <= PoolLimit)
                    Bindings.Push(binding);
            }
            action.Bindings.Clear();
            RecycleChildren(action.ModifierStages, action.TriggerResults);
            action.Sample = default;
            if (Actions.Count < PoolLimit && action.Bindings.Capacity <= PoolLimit &&
                (action.ModifierStages?.Capacity ?? 0) <= PoolLimit && (action.TriggerResults?.Capacity ?? 0) <= PoolLimit)
                Actions.Push(action);
        }

        private void RecycleChildren(List<ProfiledModifierStage> modifiers, List<ProfiledTriggerResult> triggers)
        {
            int modifierCount = Math.Min(modifiers?.Count ?? 0, PoolLimit - Modifiers.Count);
            for (int i = 0; i < modifierCount; i++) Modifiers.Push(modifiers[i]);
            int triggerCount = Math.Min(triggers?.Count ?? 0, PoolLimit - Triggers.Count);
            for (int i = 0; i < triggerCount; i++) Triggers.Push(triggers[i]);
            modifiers?.Clear();
            triggers?.Clear();
        }
    }

    private readonly TraceScratch _trace = new();

    /// <summary>
    /// The profiler recording this player's pipeline, or null (the default: nothing is traced and the
    /// pipeline allocates nothing for tracing). See <see cref="StartProfiling"/>.
    /// </summary>
    public InputProfiler Profiler
    {
        get => _profiler;
        set => _profiler = value;
    }

    /// <summary>Whether a profiler is attached and recording.</summary>
    [IgnoreMember]
    public bool IsProfiling => _profiler != null && _profiler.Enabled;

    /// <summary>
    /// Attaches a profiler that records the last <paramref name="capacity"/> ticks of this player's pipeline
    /// (raw values, every modifier and trigger, consumption, context priorities, arrival times, final
    /// values and events). Returns the attached profiler (an existing one is kept and re-enabled).
    /// </summary>
    public InputProfiler StartProfiling(int capacity = 600)
    {
        _profiler ??= new InputProfiler(capacity);
        _profiler.Enabled = true;
        return _profiler;
    }

    /// <summary>Detaches the profiler and returns it with what it recorded (null if none was attached).</summary>
    public InputProfiler StopProfiling()
    {
        var profiler = _profiler;
        _profiler = null;
        return profiler;
    }

    /// <summary>The hardware monitor watching this player's raw input, or null (see <see cref="StartHardwareMonitor"/>).</summary>
    public InputChannelMonitor HardwareMonitor => Raw.Observer as InputChannelMonitor;

    /// <summary>
    /// Starts hardware diagnostics: every value this player's devices write is measured (range, drift,
    /// noise, measured sample rate per control). Returns the monitor (an existing one is kept).
    /// </summary>
    public InputChannelMonitor StartHardwareMonitor()
    {
        if (Raw.Observer is InputChannelMonitor existing)
        {
            existing.Enabled = true;
            return existing;
        }
        var monitor = new InputChannelMonitor();
        Raw.Observer = monitor;
        return monitor;
    }

    /// <summary>Stops hardware diagnostics and returns the monitor with what it measured (null if none ran).</summary>
    public InputChannelMonitor StopHardwareMonitor()
    {
        var monitor = Raw.Observer as InputChannelMonitor;
        if (monitor != null) Raw.Observer = null;
        return monitor;
    }

    /// <summary>
    /// The memory of a modifier of an active binding (or of an action's own modifier, with a null
    /// binding and the action), for reading or seeding what a learning modifier knows — the centre an
    /// adaptive <see cref="DeadzoneModifier"/> learned, the bias of a <see cref="GyroCalibrationModifier"/>
    /// (see <see cref="CalibrationResult"/>). Null when the binding is not active or the modifier is not on it.
    /// </summary>
    public ModifierMemory GetModifierMemory(ActionBinding binding, InputModifier modifier, EnhancedInputAction action = null)
    {
        if (modifier == null) return null;
        if (binding == null)
        {
            var modifiers = action == null ? null : ActionModifiers(action);
            if (modifiers == null) return null;
            int at = modifiers.IndexOf(modifier);
            if (at < 0) return null;
            var state = GetOrCreateState(action);
            EnsureArray(ref state.ModifierMemories, modifiers.Count);
            return state.ModifierMemories[at];
        }
        if (PlanIsStale()) CompilePlan();
        for (int p = 0; p < _plan.Count; p++)
        {
            var compiled = _plan[p];
            if (!ReferenceEquals(compiled.Binding, binding)) continue;
            int index = Array.IndexOf(compiled.Modifiers, modifier);
            if (index < 0) return null;
            return compiled.Entry.GetMemory(compiled, out _).Modifiers[index];
        }
        return null;
    }

    [IgnoreMember]
    private void TraceEventStep(double fraction, double at)
    {
        var step = new ProfiledEventStep { ArrivalUsec = Raw.StepArrivalUsec, Fraction = fraction, TimeInTick = at };
        for (int i = 0; i < _stepKeys.Count; i++) step.Channels.Add(_stepKeys[i].ToString());
        _profileFrame.Events.Add(step);
    }

    private ProfiledAction BeginActionTrace(EnhancedInputAction action)
    {
        if (!_profiler.Wants(action)) return null;
        var trace = _trace.Actions.TryPop(out var reuse) ? reuse : new ProfiledAction();
        trace.Action = action.Name ?? string.Empty;
        trace.Kind = action.ValueKind;
        trace.Step = _profileStep;
        trace.TimeInTick = _frameTime;
        trace.Clock = StepClock;
        trace.ConsumesInput = action.ConsumeInput;
        trace.Combined = default;
        trace.Injected = false;
        return trace;
    }

    private void EndActionTrace(ProfiledAction trace, ActionState state, InputEndReason? cut)
    {
        trace.Value = state.ValueRaw;
        if (ValueFields.IsStructured(trace.Kind)) trace.Sample = state.Value;
        trace.RawValue = state.RawValueRaw;
        trace.InputValue = state.InputValueRaw;
        trace.Phase = state.Phase;
        trace.Events = state.StepId == _step ? state.StepEvents : ActionEvents.None;
        trace.EndReason = cut;
        if (_profiler.Keep(trace)) _profileFrame.Actions.Add(trace);
        else _trace.Recycle(trace);
    }

    private ProfiledBinding BindingTrace(CompiledBinding compiled)
    {
        var trace = _trace.Bindings.TryPop(out var reuse) ? reuse : new ProfiledBinding();
        trace.Context = InputProfiler.ContextName(compiled.Entry.Context);
        trace.ContextPriority = compiled.Entry.Priority;
        trace.Index = compiled.Index;
        trace.Source = _profiler.SourceName(compiled.Binding, compiled.Source);
        trace.Status = BindingTraceStatus.Evaluated;
        trace.SuppressedBy = string.Empty;
        trace.RawValue = trace.Value = default;
        trace.Phase = TriggerPhase.Idle;
        trace.Fires = false;
        trace.Note = string.Empty;
        return trace;
    }

    private void TraceModifier(List<ProfiledModifierStage> into, InputModifier modifier, Vector4 output, ValueField field = ValueField.None, bool skipped = false)
    {
        if (into == null) return;
        var stage = _trace.Modifiers.TryPop(out var reuse) ? reuse : new ProfiledModifierStage();
        stage.Modifier = InputProfiler.NameOf(modifier);
        stage.Output = output;
        stage.Field = field;
        stage.Skipped = skipped;
        into.Add(stage);
    }

    private ProfiledBinding SuppressedTrace(CompiledBinding compiled, bool disabled, bool silenced)
    {
        var trace = BindingTrace(compiled);
        var entry = compiled.Entry;
        if (disabled) trace.Status = BindingTraceStatus.Disabled;
        else if (silenced) trace.Status = BindingTraceStatus.Paused;
        else if (entry.Rank > _blockRank)
        {
            trace.Status = BindingTraceStatus.Blocked;
            if (_blockRank >= 0 && _blockRank < _ordered.Count) trace.SuppressedBy = InputProfiler.ContextName(_ordered[_blockRank].Context);
        }
        else
        {
            trace.Status = BindingTraceStatus.IgnoredUntilReleased;
            var keys = compiled.Keys;
            for (int i = 0; i < keys.Length; i++)
            {
                int rank = ConsumingRank(entry, Raw.PhysicalOf(keys[i]));
                if (rank >= 0)
                {
                    trace.Status = BindingTraceStatus.Consumed;
                    if (rank >= 0 && rank < _ordered.Count) trace.SuppressedBy = InputProfiler.ContextName(_ordered[rank].Context);
                    break;
                }
            }
        }
        return trace;
    }

    /// <summary>Scratch space for each trigger's own phase while tracing (null when not tracing).</summary>
    private TriggerPhase[] TracePhases(int count)
    {
        if (_trace.Phases.Length < count) _trace.Phases = new TriggerPhase[Math.Max(count, 8)];
        Array.Clear(_trace.Phases, 0, count);
        return _trace.Phases;
    }

    private void CopyTriggerPhases(IList<InputTrigger> triggers, List<ProfiledTriggerResult> into)
    {
        if (triggers == null) return;
        for (int i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            if (trigger == null) continue;
            var result = _trace.Triggers.TryPop(out var reuse) ? reuse : new ProfiledTriggerResult();
            result.Trigger = InputProfiler.NameOf(trigger);
            result.Phase = _trace.Phases[i];
            into.Add(result);
        }
    }
}
