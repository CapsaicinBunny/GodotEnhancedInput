using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Opt-in tracing of the whole pipeline for <see cref="InputProfiler"/>.</summary>
public partial class InputPlayer
{
    private InputProfiler _profiler;
    private ProfiledFrame _profileFrame;
    private ProfiledStepKind _profileStep;
    // Held in a plain class: an enum array field on a node would be saved by Godot when the editor
    // reloads the assembly.
    private sealed class TraceScratch
    {
        public TriggerPhase[] Phases = Array.Empty<TriggerPhase>();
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

    private void TraceEventStep(double fraction, double at)
    {
        var step = new ProfiledEventStep { ArrivalUsec = Raw.StepArrivalUsec, Fraction = fraction, TimeInTick = at };
        for (int i = 0; i < _stepKeys.Count; i++) step.Channels.Add(_stepKeys[i].ToString());
        _profileFrame.Events.Add(step);
    }

    private ProfiledAction BeginActionTrace(EnhancedInputAction action)
    {
        if (!_profiler.Wants(action)) return null;
        return new ProfiledAction
        {
            Action = action.Name ?? string.Empty,
            Kind = action.ValueKind,
            Step = _profileStep,
            TimeInTick = _frameTime,
            Clock = StepClock,
            ConsumesInput = action.ConsumeInput,
        };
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
    }

    private ProfiledBinding BindingTrace(CompiledBinding compiled)
        => new()
        {
            Context = InputProfiler.ContextName(compiled.Entry.Context),
            ContextPriority = compiled.Entry.Priority,
            Index = compiled.Index,
            Source = _profiler.SourceName(compiled.Binding, compiled.Source),
        };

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
                var key = Raw.PhysicalOf(keys[i]);
                if ((_consumedBy.TryGetValue(key, out int rank) && rank < entry.Rank)
                    || (key.Device != SourceKey.AnyDevice && _consumedBy.TryGetValue(key with { Device = SourceKey.AnyDevice }, out rank) && rank < entry.Rank))
                {
                    trace.Status = BindingTraceStatus.Consumed;
                    if (rank >= 0 && rank < _ordered.Count) trace.SuppressedBy = InputProfiler.ContextName(_ordered[rank].Context);
                    break;
                }
            }
        }
        return trace;
    }

    private Vector4 ApplyModifiersTraced(IList<InputModifier> modifiers, ModifierMemory[] memories, Vector4 value, ActionValueKind kind, ValueNature nature, List<ProfiledModifierStage> stages)
    {
        if (modifiers == null) return value;
        for (int i = 0; i < modifiers.Count; i++)
        {
            var modifier = modifiers[i];
            if (modifier == null) continue;
            value = modifier.Run(value, new ModifierContext(kind, _delta, this, memories[i], nature));
            stages.Add(new ProfiledModifierStage { Modifier = InputProfiler.NameOf(modifier), Output = value });
        }
        return value;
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
            if (triggers[i] != null) into.Add(new ProfiledTriggerResult { Trigger = InputProfiler.NameOf(triggers[i]), Phase = _trace.Phases[i] });
    }
}
