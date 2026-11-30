using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Evaluating structured actions (poses, rays, touch contacts, pen samples, enum options). Their bindings are
/// never mixed: the value is one whole sample from one binding — the <b>owner</b>, kept while its sample is
/// present (so a finger or a controller never changes hands half-way, and a contact's final Ended or Canceled
/// sample is always delivered), else the first actuated binding in priority order, else the first present one.
/// The owner gives both the value and the binding phase; the other bindings are still evaluated so their
/// memories stay current. Flags never reach a modifier: modifiers change one field each, and only the fields
/// they support (<see cref="InputModifier.SupportedFieldsFor"/>).
/// </summary>
public partial class InputPlayer
{
    private void ResolveStructured(EnhancedInputAction action, ActionState state, ActionValueKind kind, bool disabled, bool silenced,
        bool wasTracked, bool evaluatedThisFrame, bool passThrough, ProfiledAction trace)
    {
        bool isEnum = kind == ActionValueKind.Enum;
        bool anyEvaluated = false;
        bool tracked = false;
        InputEndReason? cut = null;

        // Candidates: the current owner, the first actuated and the first present binding.
        CompiledBinding owner = null, actuated = null, present = null;
        ActionValue ownerValue = default, actuatedValue = default, presentValue = default;
        ActionValue ownerInput = default, actuatedInput = default, presentInput = default;
        TriggerPhase ownerPhase = TriggerPhase.Idle, actuatedPhase = TriggerPhase.Idle, presentPhase = TriggerPhase.Idle;
        ulong actuatedOrder = 0;

        if (_bindingsByAction.TryGetValue(action, out var list))
        {
            for (int i = 0; i < list.Count; i++)
            {
                var compiled = list[i];
                var entry = compiled.Entry;
                var memory = entry.GetMemory(compiled, out bool replaced);
                if (replaced && state.Phase != TriggerPhase.Idle) cut ??= InputEndReason.BindingChanged;
                if (Raw.AnyCanceled && AnyCanceled(compiled.Keys, out var reason))
                {
                    // Cut off, not released: timers and smoothing start over. The reading itself keeps what it
                    // follows, so a canceled contact still gives its final Canceled sample.
                    memory.Reset();
                    cut ??= reason;
                }

                if (silenced || entry.Rank > _blockRank || IsFullySuppressed(entry, compiled.Source, compiled.Keys))
                {
                    memory.Reset();
                    memory.Structured?.Reset();
                    memory.Suppressed = true;
                    if (trace != null && _profiler.IncludeSuppressedBindings) trace.Bindings.Add(SuppressedTrace(compiled, disabled, silenced));
                    continue;
                }
                anyEvaluated = true;

                _readEntry = entry;
                var input = isEnum ? ReadOptionSample(action, compiled) : ReadSampleOf(compiled, memory, kind);
                _readEntry = null;

                ProfiledBinding bindingTrace = null;
                if (trace != null)
                {
                    bindingTrace = BindingTrace(compiled);
                    bindingTrace.RawValue = input.Raw;
                    bindingTrace.Sample = input;
                    trace.Bindings.Add(bindingTrace);
                }
                if (memory.Suppressed) memory.Resume(held: input.IsActuated);
                for (int k = 0; k < compiled.Keys.Length && !tracked; k++)
                    tracked = Raw.IsTracked(compiled.Keys[k]);

                var value = ApplyFieldModifiers(compiled.Modifiers, memory.Modifiers, input, compiled.Source?.Nature ?? ValueNature.State, bindingTrace?.Modifiers);
                TriggerPhase phase;
                if (compiled.HasTriggers)
                {
                    var phases = bindingTrace == null ? null : TracePhases(compiled.Triggers.Length);
                    memory.Box ??= new SampleBox();
                    memory.Box.Value = value;
                    phase = TriggerSet.EvaluateStructured(compiled.Triggers, memory.Triggers, memory.Box, _delta, this, action, phases);
                    if (bindingTrace != null) CopyTriggerPhases(compiled.Triggers, bindingTrace.Triggers);
                }
                else phase = value.IsActuated ? TriggerPhase.Triggered : TriggerPhase.Idle;
                if (bindingTrace != null)
                {
                    bindingTrace.Value = value.Raw;
                    bindingTrace.Sample = value;
                    bindingTrace.Phase = phase;
                }

                if (ReferenceEquals(compiled.Binding, state.Owner) && value.IsPresent && owner == null)
                {
                    owner = compiled; ownerValue = value; ownerInput = input; ownerPhase = phase;
                }
                if (value.IsActuated)
                {
                    // Options: the selector pressed last wins (switching while another is held); others: priority order.
                    ulong order = isEnum ? PressOrderOf(compiled.Keys) : 0;
                    if (actuated == null || (isEnum && order > actuatedOrder))
                    {
                        actuated = compiled; actuatedValue = value; actuatedInput = input; actuatedPhase = phase; actuatedOrder = order;
                    }
                }
                if (value.IsPresent && present == null)
                {
                    present = compiled; presentValue = value; presentInput = input; presentPhase = phase;
                }
                if (passThrough && state.PassBinding == null && TouchesStep(compiled.Keys))
                {
                    state.PassBinding = compiled.Binding;
                    state.PassKeys = compiled.Keys;
                    state.PassValue = value;
                }
            }
        }

        // An enum's owner is its latest selector; other kinds keep theirs while its sample lasts.
        CompiledBinding chosen;
        ActionValue chosenValue, chosenInput;
        TriggerPhase bindingPhase;
        if (!isEnum && owner != null) { chosen = owner; chosenValue = ownerValue; chosenInput = ownerInput; bindingPhase = ownerPhase; }
        else if (actuated != null) { chosen = actuated; chosenValue = actuatedValue; chosenInput = actuatedInput; bindingPhase = actuatedPhase; }
        else if (present != null) { chosen = present; chosenValue = presentValue; chosenInput = presentInput; bindingPhase = presentPhase; }
        else { chosen = null; chosenValue = ActionValue.Zero(kind); chosenInput = chosenValue; bindingPhase = TriggerPhase.Idle; }

        // Injected input counts as one more binding, after the bound ones unless it is actuated and they are not.
        if (!silenced && _injections.TryGetValue(action, out var injection) && injection.TryRead(out var injected))
        {
            anyEvaluated = true;
            if (trace != null) trace.Injected = true;
            if (injected.Kind != kind) injected = new ActionValue(kind, ActionValue.Shape(kind, injected.Raw));
            if (chosen == null || (injected.IsActuated && !chosenValue.IsActuated))
            {
                chosen = null;
                chosenValue = injected;
                chosenInput = injected;
                bindingPhase = injected.IsActuated ? TriggerPhase.Triggered : TriggerPhase.Idle;
            }
        }

        state.Owner = chosen != null && chosenValue.IsPresent ? chosen.Binding : null;
        state.SourceBinding = chosen?.Binding;
        state.SourceKeys = chosen?.Keys;
        if (isEnum) chosenValue = SelectOption(action, state, chosen != null && chosenValue.IsActuated ? chosenValue : default);

        EnsureArray(ref state.ModifierMemories, action.Modifiers?.Count ?? 0);
        EnsureArray(ref state.TriggerMemories, action.Triggers?.Count ?? 0);
        state.IsTracked = tracked;
        if (wasTracked && !tracked && state.Phase != TriggerPhase.Idle) cut ??= InputEndReason.TrackingLost;
        if (_injectionCuts.Count > 0 && _injectionCuts.Remove(action, out var injectionCut)) cut ??= injectionCut;

        if (!anyEvaluated)
        {
            state.ResetMemories();
            state.Owner = null;
            var none = isEnum ? SelectOption(action, state, default) : ActionValue.Zero(kind);
            state.InputValue = none;
            InputEndReason? why = cut ?? (disabled ? InputEndReason.Blocked : silenced ? InputEndReason.Paused
                : list != null && list.Count > 0 ? InputEndReason.Blocked
                : state.HadBindings ? _planChangeReason
                : null);
            state.HadBindings = false;
            if (!state.ValueContentEquals(none)) state.LastChangeTime = StepClock;
            state.Advance(TriggerPhase.Idle, none, _delta, none, _tick, why);
            if (why.HasValue && why.Value != InputEndReason.Released && !action.KeepBufferedWhenCanceled)
                state.ConsumedActivation = state.TriggerCount;
        }
        else
        {
            state.HadBindings = list != null && list.Count > 0;
            if (cut.HasValue && !chosenValue.IsActuated) state.ResetMemories();
            if (trace != null) trace.Combined = chosenValue.Raw;
            var value = ApplyFieldModifiers(action.Modifiers, state.ModifierMemories, chosenValue, ValueNature.State, trace?.Modifiers);

            TriggerPhase finalPhase;
            if (HasTriggers(action.Triggers))
            {
                var phases = trace == null ? null : TracePhases(action.Triggers.Count);
                state.Box ??= new SampleBox();
                state.Box.Value = value;
                finalPhase = TriggerSet.EvaluateStructured(action.Triggers, state.TriggerMemories, state.Box, _delta, this, action, phases);
                if (trace != null) CopyTriggerPhases(action.Triggers, trace.Triggers);
                if (finalPhase == TriggerPhase.Idle && bindingPhase == TriggerPhase.Ongoing) finalPhase = TriggerPhase.Ongoing;
            }
            else finalPhase = bindingPhase;
            if (action.Evaluation == ActionEvaluation.Tracked) finalPhase = tracked ? TriggerPhase.Triggered : TriggerPhase.Idle;

            // A one-shot that fired at an input event this frame stays triggered until the frame ends.
            bool latched = false;
            if (_finalStep && evaluatedThisFrame && state.Phase == TriggerPhase.Triggered && finalPhase != TriggerPhase.Triggered && !cut.HasValue)
            {
                finalPhase = TriggerPhase.Triggered;
                value = state.Value;
                latched = true;
            }
            state.InputValue = chosenInput;
            if (!state.ValueContentEquals(value)) state.LastChangeTime = StepClock;
            state.Advance(finalPhase, value, _delta, chosenValue, _tick, cut);
            if (latched) state.HoldOver();
            else if (cut.HasValue && state.Phase == TriggerPhase.Idle && !action.KeepBufferedWhenCanceled)
                state.ConsumedActivation = state.TriggerCount;
            else if (state.Phase == TriggerPhase.Triggered && state.PreviousPhase != TriggerPhase.Triggered)
            {
                state.TriggerCount++;
                state.LastTriggeredTime = StepInputTime;
            }
        }

        state.LastTick = _tick;
        state.ResolvedTick = _step;
        state.StepId = _step;
        if (trace != null) EndActionTrace(trace, state, cut);
    }

    private ActionValue ReadSampleOf(CompiledBinding compiled, BindingMemory memory, ActionValueKind kind)
    {
        var source = compiled.Source;
        if (source == null) return ActionValue.Zero(kind);
        memory.Structured ??= new StructuredReadMemory();
        return source.ReadSample(this, kind, memory.Structured);
    }

    private ulong PressOrderOf(SourceKey[] keys)
    {
        ulong latest = 0;
        for (int i = 0; i < keys.Length; i++)
        {
            ulong order = Raw.PressOrder(keys[i]);
            if (order > latest) latest = order;
        }
        return latest;
    }

    // ------------------------------------------------------------------
    //  Enum options
    // ------------------------------------------------------------------

    /// <summary>
    /// One binding's reading for an enum action: the option it selects while its input is held (the index is
    /// resolved from the binding's option id), or — with <see cref="EnumSelection.Direct"/> — its value as the index
    /// while its input is there. An unknown id reads as index −1 (the action's <see cref="InvalidOption"/> decides).
    /// </summary>
    private ActionValue ReadOptionSample(EnhancedInputAction action, CompiledBinding compiled)
    {
        var raw = compiled.Source?.Read(this) ?? Vector4.Zero;
        if (action.Selection == EnumSelection.Direct)
        {
            bool there = raw != Vector4.Zero;
            for (int k = 0; k < compiled.Keys.Length && !there; k++) there = ((ISourceReader)this).IsPresent(compiled.Keys[k]);
            if (!there) return ActionValue.Zero(ActionValueKind.Enum);
            return ActionValue.FromOption((int)MathF.Round(raw.X, MidpointRounding.AwayFromZero), actuated: true);
        }
        if (raw == Vector4.Zero) return ActionValue.Zero(ActionValueKind.Enum);
        return ActionValue.FromOption(action.IndexOfOption(compiled.Binding.OptionId), actuated: true);
    }

    /// <summary>The option the action holds this step: the selected one (checked), else the default or the kept one.</summary>
    private static ActionValue SelectOption(EnhancedInputAction action, ActionState state, ActionValue selected)
    {
        int count = action.Options?.Count ?? 0;
        if (count == 0) return ActionValue.Zero(ActionValueKind.Enum);
        int fallback = action.DefaultOptionIndex;
        if (selected.Kind == ActionValueKind.Enum && selected.IsActuated)
        {
            int index = selected.AsOptionIndex();
            if (index < 0 || index >= count)
            {
                index = action.InvalidOption switch
                {
                    InvalidOption.KeepCurrent => state.EnumIndex >= 0 ? state.EnumIndex : fallback,
                    InvalidOption.Clamp => Math.Clamp(index, 0, count - 1),
                    _ => fallback,
                };
            }
            state.EnumIndex = index;
            return ActionValue.FromOption(index, actuated: true);
        }
        if (action.Selection == EnumSelection.WhileHeld || state.EnumIndex < 0 || state.EnumIndex >= count)
        {
            if (action.Selection == EnumSelection.WhileHeld) state.EnumIndex = fallback;
            return ActionValue.FromOption(fallback, actuated: false);
        }
        return ActionValue.FromOption(state.EnumIndex, actuated: false, latched: true);
    }

    // ------------------------------------------------------------------
    //  Modifiers on fields
    // ------------------------------------------------------------------

    /// <summary>
    /// Runs modifiers on a structured value, each on its <see cref="InputModifier.Field"/>. A modifier that does
    /// not support the field (or the kind) is skipped — <see cref="BindingValidator"/> reports it. Flags, phase and
    /// sample information pass through untouched; a ray's direction stays a unit vector.
    /// </summary>
    private ActionValue ApplyFieldModifiers(IList<InputModifier> modifiers, ModifierMemory[] memories, ActionValue value, ValueNature nature, List<ProfiledModifierStage> stages)
    {
        if (modifiers == null) return value;
        var kind = value.Kind;
        for (int i = 0; i < modifiers.Count; i++)
        {
            var modifier = modifiers[i];
            if (modifier == null || !modifier.Enabled) continue;
            var field = ValueFields.Resolve(kind, modifier.Field);
            if (!modifier.Supports(kind, field)) continue;
            value = ApplyFieldModifier(modifier, memories[i], value, field, nature, _delta, this);
            stages?.Add(new ProfiledModifierStage { Modifier = InputProfiler.NameOf(modifier), Output = value.Raw, Field = field });
        }
        return value;
    }

    /// <summary>Runs one modifier on one field of a structured value (rotation modifiers see directions and headings as rotations).</summary>
    internal static ActionValue ApplyFieldModifier(InputModifier modifier, ModifierMemory memory, ActionValue value, ValueField field, ValueNature nature, double delta, InputPlayer player)
    {
        var kind = value.Kind;
        var v = value.GetField(field);
        var (_, _, count) = ValueFields.Slot(kind, field);
        if (modifier.WorksOnRotations)
        {
            var direction = new Vector3(v.X, v.Y, v.Z);
            float length = direction.Length();
            var rotation = field switch
            {
                _ when field == ValueField.Rotation || kind == ActionValueKind.Custom => ActionValue.ToQuaternion(v),   // a custom lane is taken as a quaternion
                ValueField.Heading => new Quaternion(Vector3.Back, v.X),
                _ => length > 1e-6f ? new Quaternion(Vector3.Forward, direction / length) : Quaternion.Identity,
            };
            var result = ActionValue.ToQuaternion(modifier.Run(ActionValue.FromQuaternion(rotation), new ModifierContext(ActionValueKind.Quaternion, delta, player, memory, ValueNature.Absolute)));
            v = field switch
            {
                _ when field == ValueField.Rotation || kind == ActionValueKind.Custom => ActionValue.FromQuaternion(result),
                ValueField.Heading => new Vector4(result.GetEuler().Z, 0f, 0f, 0f),
                _ => length > 1e-6f ? Vec(result * Vector3.Forward * length) : v,
            };
        }
        else
        {
            var fieldKind = count switch { 1 => ActionValueKind.Axis1D, 2 => ActionValueKind.Axis2D, 4 => ActionValueKind.Axis4D, _ => ActionValueKind.Axis3D };
            v = modifier.Run(v, new ModifierContext(fieldKind, delta, player, memory, NatureOf(field, nature)));
        }
        if (field == ValueField.Direction)
        {
            var d = new Vector3(v.X, v.Y, v.Z);
            v = d.LengthSquared() > 1e-12f ? Vec(d.Normalized()) : Vector4.Zero;
        }
        return value.WithField(field, v);
    }

    private static ValueNature NatureOf(ValueField field, ValueNature fallback) => field switch
    {
        ValueField.Delta => ValueNature.Delta,
        ValueField.Position or ValueField.Origin or ValueField.Rotation or ValueField.Heading or ValueField.Direction => ValueNature.Absolute,
        ValueField.Primary => fallback,
        _ => ValueNature.State,
    };

    private static Vector4 Vec(Vector3 v) => new(v.X, v.Y, v.Z, 0f);
}
