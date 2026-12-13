using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Evaluating one action: reading its bindings with consumption and ignore-until-release applied,
/// modifiers, triggers, accumulation, and the phase state machine.
/// </summary>
internal partial class InputPlayer : IChannelMask
{
    /// <summary>
    /// Evaluates one action for this tick.
    /// <list type="bullet">
    /// <item>A binding is <b>suppressed</b> when its context is blocked, the tree is paused (and the action
    /// does not run while paused), or every channel it reads is consumed by a higher context or ignored
    /// until released. A suppressed binding is not evaluated at all: its modifier and trigger memories are
    /// reset and it neither contributes a value nor a phase — so blocking never looks like a release.</item>
    /// <item>A binding <b>fires</b> when it has no triggers, or when its triggers are triggered. Only firing
    /// bindings contribute to the action's value; bindings whose triggers are idle or ongoing do not.</item>
    /// <item>With no action triggers, the phase is the strongest binding phase (a trigger-less binding counts
    /// as triggered while its value is non-zero). With action triggers, the action's triggers decide on the
    /// combined value, so release, tap and hold-release triggers work at action level; the action shows
    /// ongoing while a binding is partway (e.g. a chord is missing).</item>
    /// <item>When nothing is left to evaluate (all bindings suppressed, none bound, no injection), the action
    /// goes idle and its own memories are reset.</item>
    /// </list>
    /// </summary>
    [IgnoreMember]
    private void Resolve(EnhancedInputAction action)
    {
        if (_programs.TryGetValue(action, out var program))
        {
            if (_finalStep) ResolveFinal(program);
            else Resolve(program);
        }
        else Resolve(GetOrCreateState(action));
    }

    private ActionState StateOf(ActionProgram program)
        => program.State ?? GetOrCreateState(program.Action);

    [IgnoreMember]
    private void Resolve(ActionProgram program) => Resolve(StateOf(program), program);

    private void ResolveFinal(ActionProgram program)
    {
        var state = StateOf(program);
        if (state.ResolvedTick == _step || state.Resolving) return;
        if (program.SettledIdle && TryAdvanceSettled(program, state))
        {
            SleepFinalProgram(program, state, neutralChecked: true);
            return;
        }
        Resolve(state, program);
    }

    [IgnoreMember]
    private void Resolve(ActionState state, ActionProgram program = null, bool scheduled = false)
    {
        if (state.ResolvedTick == _step || state.Resolving) return;
        if (program != null)
        {
            if (program.SettledSuppressed || (program.SettledIdle && program.CanSleep)) WakeFinalProgram(program);
            program.SettledIdle = false;
            program.SettledSuppressed = false;
        }

        var action = state.Action;
        var list = program is { Bindings.Count: > 0 } ? program.Bindings : null;
        if (list == null && !scheduled) AddExtraTickAction(action);
        _stepResolved.Add(state);
        state.Resolving = true;
        // This action's own time: what passed since it was last evaluated in this tick.
        double savedDelta = _delta;
        bool evaluatedThisFrame = state.EvalTick == _tick;
        if (state.EvalTick != _tick)
        {
            state.EvalTick = _tick;
            state.EvalTime = 0;
        }
        _delta = Math.Max(0.0, _frameTime - state.EvalTime);
        bool wasTracked = state.IsTracked;
        bool tracked = false;
        // The read mask of the binding that asked for this action (a chord, a macro step): put back when done.
        var outerReadEntry = _readEntry;
        var outerReadControllers = _readControllers;
        var outerReadKeys = _readKeys;
        var outerActionKeys = _actionKeys;
        try
        {
            var kind = action.ValueKind;
            bool disabled = IsDisabled(action);
            bool silenced = disabled || (IsTreePaused && !action.TriggerWhenPaused);
            var mode = ActionAccumulation(action);
            var firing = Vector4.Zero;
            var raw = Vector4.Zero;
            var input = Vector4.Zero;
            var bindingPhase = TriggerPhase.Idle;
            bool triggerlessNonZero = false;
            bool resumedHeld = false;   // a binding shown again with its input held (held all along: see PrimeResumed)
            bool anyEvaluated = false;
            bool allEvaluated = true, allNeutral = true;
            InputEndReason? cut = null;
            InputEndReason? hiddenCut = null;   // a binding that gave input was hidden: a cut unless another still gives it
            ValueNature? nature = null;          // of every binding evaluated
            ValueNature? firingNature = null;    // of the bindings that gave the action a value: what its own modifiers see
            CompiledBinding strongest = null, strongestAny = null;
            float strongestMagnitude = -1f, strongestAnyMagnitude = -1f;
            bool passThrough = action.Evaluation == ActionEvaluation.PassThrough && _eventPhase;
            state.PassBinding = null;
            state.PassContext = null;
            // Profiling is opt-in: without a profiler none of the tracing below runs or allocates.
            var trace = _profileFrame != null ? BeginActionTrace(action) : null;

            if (ValueFields.IsStructured(kind))
            {
                // Poses, rays, contacts, pens and options: one whole sample from one binding (see InputPlayer.Structured.cs).
                ResolveStructured(action, state, list, kind, disabled, silenced, wasTracked, evaluatedThisFrame, passThrough, trace);
                return;
            }

            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var compiled = list[i];
                    var entry = compiled.Entry;
                    var memory = entry.GetMemory(compiled, out bool replaced);
                    var source = compiled.Source;
                    if (replaced && state.Phase != TriggerPhase.Idle) cut ??= _replacedReason;
                    if (Raw.AnyCanceled && AnyCanceled(compiled.Keys, out var reason))
                    {
                        // Cut off, not released: forget trigger and modifier history so nothing fires on it.
                        memory.Reset();
                        cut ??= reason;
                    }

                    // Hidden: blocked, paused, or its input in use taken by a context above (or ignored until released),
                    // all of it or what it needs (a chord whose key is taken reads nothing through its mask).
                    bool hidden = silenced || entry.Rank > _blockRank;
                    var value = Vector4.Zero;
                    bool read = false;
                    if (!hidden && ChannelUse(compiled) is var use && (use & HiddenInUse) != 0)
                    {
                        if ((use & VisibleInUse) == 0) hidden = true;
                        else
                        {
                            BeginBindingRead(compiled);
                            value = ModifierMath.Finite(source?.Read(this) ?? Vector4.Zero);
                            read = true;
                            hidden = value == Vector4.Zero;
                        }
                        // What it had was let go, and the rest of its input in use never was its own: a release, evaluated
                        // as one until the action is at rest (then it is hidden, with nothing to cut).
                        if (hidden && (use & HiddenTaken) == 0 && !memory.Suppressed && (memory.Held || state.Phase != TriggerPhase.Idle)) hidden = false;
                    }
                    if (hidden)
                    {
                        allEvaluated = false;
                        // Hidden while it gave the action input: taken away, never a release — also when another of the
                        // action's bindings is still read and the action goes on evaluating (applied after the loop).
                        if (!memory.Suppressed && memory.Held && state.Phase != TriggerPhase.Idle)
                            hiddenCut ??= silenced && !disabled ? InputEndReason.Paused : InputEndReason.Blocked;
                        memory.Held = false;
                        memory.Reset();
                        memory.Suppressed = true;
                        if (trace != null && _profiler.IncludeSuppressedBindings) trace.Bindings.Add(SuppressedTrace(compiled, disabled, silenced));
                        continue;
                    }
                    anyEvaluated = true;
                    var bindingNature = source?.Nature ?? ValueNature.State;
                    nature = nature == null || nature == bindingNature ? bindingNature : ValueNature.State;

                    // The binding reads through its context's mask (consumption, ignore-until-release, its
                    // controllers) — its source, and the raw inputs its triggers read (macro steps) as well.
                    BeginBindingRead(compiled);
                    // A device reading that is not a finite number (NaN, an infinity) is no input: the plug-in cannot
                    // refuse a device's sample, so it never reaches modifiers, triggers or the action's value.
                    if (!read) value = ModifierMath.Finite(source?.Read(this) ?? Vector4.Zero);
                    ProfiledBinding bindingTrace = null;
                    if (trace != null)
                    {
                        bindingTrace = BindingTrace(compiled);
                        bindingTrace.RawValue = value;
                        trace.Bindings.Add(bindingTrace);
                    }
                    bool resumed = memory.Suppressed;   // its triggers are primed once its modifiers ran (PrimeResumed)
                    memory.Suppressed = false;
                    bool bindingTracked = false;
                    for (int k = 0; k < compiled.Keys.Length && !bindingTracked; k++)
                        bindingTracked = Raw.IsTracked(compiled.Keys[k]);
                    tracked |= bindingTracked;

                    // Rotation actions keep all four components until their modifiers ran (a quaternion
                    // source converted to Euler angles needs its W); every value is shaped afterwards.
                    var shaped = ActionValue.Shape(kind, value);
                    input = Accumulate(kind, input, shaped, mode);
                    if (kind != ActionValueKind.Euler) value = shaped;
                    long faults = InputModifier.FaultCount;
                    value = ApplyModifiers(compiled.Modifiers, memory.Modifiers, value, kind, source?.Nature ?? ValueNature.State,
                        bindingTrace != null && compiled.Modifiers.Length != 0 ? bindingTrace.Modifiers : null);
                    bool faulted = InputModifier.FaultCount != faults;
                    if (faulted)
                    {
                        // A modifier threw: no input, and taken away rather than let go, so nothing fires on a release.
                        value = Vector4.Zero;
                        memory.Reset();
                        if (state.Phase != TriggerPhase.Idle) cut ??= InputEndReason.ExtensionFault;
                    }
                    if (kind == ActionValueKind.Euler) value = ActionValue.Shape(kind, value);
                    raw = Accumulate(kind, raw, value, mode);
                    memory.Held = !ActionValue.IsZeroOf(kind, value);   // after its modifiers: a stick inside its deadzone gives nothing
                    resumedHeld |= resumed && memory.Held;
                    allNeutral &= !memory.Held;

                    bool fires;
                    if (resumed && compiled.HasTriggers) PrimeResumed(compiled.Triggers, memory.Triggers, kind, value);
                    if (faulted)
                    {
                        fires = false;
                        if (bindingTrace != null) bindingTrace.Phase = TriggerPhase.Idle;
                    }
                    else if (compiled.HasTriggers && HasEnabledTriggers(compiled.Triggers))
                    {
                        var phases = bindingTrace == null ? null : TracePhases(compiled.Triggers.Length);
                        var phase = TriggerSet.Evaluate(compiled.Triggers, memory.Triggers, value, kind, _delta, this, action, phases, compiled.PairedTapDistance);
                        if (phase > bindingPhase) bindingPhase = phase;
                        fires = phase == TriggerPhase.Triggered;
                        if (fires) firing = Accumulate(kind, firing, value, mode);
                        if (bindingTrace != null)
                        {
                            CopyTriggerPhases(compiled.Triggers, bindingTrace.Triggers);
                            bindingTrace.Phase = phase;
                        }
                    }
                    else
                    {
                        if (compiled.HasTriggers) ClearDisabled(compiled.Triggers, memory.Triggers);
                        firing = Accumulate(kind, firing, value, mode);
                        // A tracked pose is input even at the origin or the identity rotation.
                        fires = bindingTracked || !ActionValue.IsZeroOf(kind, value);
                        if (fires) triggerlessNonZero = true;
                        if (bindingTrace != null) bindingTrace.Phase = fires ? TriggerPhase.Triggered : TriggerPhase.Idle;
                    }
                    if (bindingTrace != null)
                    {
                        bindingTrace.Value = value;
                        bindingTrace.Fires = fires;
                    }
                    // A binding firing with a zero value (an absolute input at its origin) gives no value, so no nature.
                    if (fires && !ActionValue.IsZeroOf(kind, value))
                        firingNature = firingNature == null || firingNature == bindingNature ? bindingNature : ValueNature.State;

                    // Where the input came from: the strongest firing binding (else the strongest at all).
                    float magnitude = ActionValue.MagnitudeOf(kind, value);
                    if (fires && magnitude > strongestMagnitude) { strongest = compiled; strongestMagnitude = magnitude; }
                    if (magnitude > strongestAnyMagnitude) { strongestAny = compiled; strongestAnyMagnitude = magnitude; }
                    if (passThrough && state.PassBinding == null && TouchesStep(compiled.Keys))
                    {
                        state.PassBinding = compiled.Binding;
                        state.PassContext = compiled.Entry?.Context;
                        state.PassKeys = compiled.Keys;
                        state.PassValue = new ActionValue(kind, Trim(kind, value));
                    }
                }
            }
            EndBindingRead();   // the action's own modifiers and triggers belong to no context

            bool injectedNow = false, injectedGives = false;
            if (!silenced && _injections.TryGetValue(action, out var injection) && injection.TryRead(out var injected))
            {
                anyEvaluated = injectedNow = true;   // injected values give no nature: the bindings' decides
                if (trace != null) trace.Injected = true;
                var injectedRaw = ActionValue.Shape(kind, injected.Raw);
                firing = Accumulate(kind, firing, injectedRaw, mode);
                raw = Accumulate(kind, raw, injectedRaw, mode);
                input = Accumulate(kind, input, injectedRaw, mode);
                if (!ActionValue.IsZeroOf(kind, injectedRaw)) triggerlessNonZero = injectedGives = true;
            }
            // Input taken away by hiding a binding cuts the action only when nothing else still gives it input: an action
            // still held through another binding goes on without a cut.
            if (hiddenCut.HasValue && ActionValue.IsZeroOf(kind, firing)) cut ??= hiddenCut;
            // The same for a binding that giving it input left with the control scheme.
            if (_planCuts.Count > 0 && _planCuts.Remove(action, out var planCut) && ActionValue.IsZeroOf(kind, firing)
                && state.Phase != TriggerPhase.Idle) cut ??= planCut;

            // The action's own modifiers and triggers as the layout has them (memories start afresh when it swaps them).
            var actionModifiers = ActionModifiers(action);
            var actionTriggers = ActionTriggers(action);
            KeepActionMemories(state, actionModifiers, actionTriggers);
            EnsureArray(ref state.ModifierMemories, actionModifiers?.Count ?? 0);
            EnsureArray(ref state.TriggerMemories, actionTriggers?.Count ?? 0);

            // Where the input came from: the strongest binding giving one. With none (a release), the binding it last came
            // from while that one is still bound, so an end names the input that was let go (API-4). Input injected from code
            // has no binding: while it alone gives the action input, and when it is let go, no idle binding stands in for it.
            var origin = strongest ?? (strongestAnyMagnitude > 0f ? strongestAny
                : injectedGives ? null
                : StillBound(list, state.SourceBinding) ?? (state.Injected ? null : strongestAny));
            state.SourceBinding = origin?.Binding;
            state.SourceContext = origin?.Entry?.Context;
            state.SourceKeys = origin?.Keys;
            _actionKeys = origin?.Keys;   // the action's own triggers measure presses where this binding's came from
            state.IsTracked = tracked;
            if (wasTracked && !tracked && state.Phase != TriggerPhase.Idle) cut ??= InputEndReason.TrackingLost;
            if (_injectionCuts.Count > 0 && _injectionCuts.Remove(action, out var injectionCut)) cut ??= injectionCut;
            if (InjectionJustEnded(state, injectedNow, anyEvaluated, silenced, list, cut)) anyEvaluated = true;   // its triggers see the zero once

            if (!anyEvaluated)
            {
                state.ToggleOn = false;
                state.TogglePressed = false;
                FinishWithoutInput(action, state, list, disabled, silenced, cut, ActionValue.Zero(kind));
            }
            else
            {
                state.HadBindings = list != null && list.Count > 0;
                if (cut.HasValue && ActionValue.IsZeroOf(kind, firing)) state.ResetMemories();
                // What the combined value is: the nature of the bindings that gave it (an idle alternate binding does
                // not turn motion into held state), else of every binding evaluated. Mixed natures count as held state.
                if (trace != null) trace.Combined = firing;
                long actionFaults = InputModifier.FaultCount;
                var value = Trim(kind, ApplyModifiers(actionModifiers, state.ModifierMemories, firing, kind, firingNature ?? nature ?? ValueNature.State,
                    trace != null && (actionModifiers?.Count ?? 0) != 0 ? trace.Modifiers : null));
                bool actionFaulted = InputModifier.FaultCount != actionFaults;
                if (actionFaulted)
                {
                    // One of the action's own modifiers threw: no input, taken away rather than let go (see the bindings').
                    value = Vector4.Zero;
                    state.ResetMemories();
                    if (state.Phase != TriggerPhase.Idle) cut ??= InputEndReason.ExtensionFault;
                }
                // Whole numbers are rounded (and limited) after the action's modifiers, the way the action says.
                if (kind == ActionValueKind.Integer) value = new Vector4(action.ToInteger(value.X), 0f, 0f, 0f);
                TriggerPhase finalPhase;
                if (state.TriggersHidden)
                {
                    // Only input that was hidden counts as held all along: a press injected now is a press.
                    state.TriggersHidden = false;
                    if (resumedHeld) PrimeResumed(actionTriggers, state.TriggerMemories, kind, value);
                }
                if (HasEnabledTriggers(actionTriggers))
                {
                    var phases = trace == null ? null : TracePhases(actionTriggers.Count);
                    finalPhase = TriggerSet.Evaluate(actionTriggers, state.TriggerMemories, value, kind, _delta, this, action, phases);
                    if (trace != null) CopyTriggerPhases(actionTriggers, trace.Triggers);
                    if (finalPhase == TriggerPhase.Idle && bindingPhase == TriggerPhase.Ongoing) finalPhase = TriggerPhase.Ongoing;
                }
                else
                {
                    ClearDisabled(actionTriggers, state.TriggerMemories);
                    finalPhase = bindingPhase;
                    if (triggerlessNonZero) finalPhase = TriggerPhase.Triggered;
                }
                // A tracked action is triggered exactly while tracked, whatever the value.
                if (action.Evaluation == ActionEvaluation.Tracked) finalPhase = tracked ? TriggerPhase.Triggered : TriggerPhase.Idle;
                if (IsHoldToToggle(action))
                {
                    // Accessibility: each press flips the action instead of having to hold it.
                    bool pressed = finalPhase == TriggerPhase.Triggered;
                    if (pressed && !state.TogglePressed)
                    {
                        state.ToggleOn = !state.ToggleOn;
                        if (state.ToggleOn) state.ToggleValue = !ActionValue.IsZeroOf(kind, value) ? value : ActionValue.Shape(kind, new Vector4(1f, 0f, 0f, 0f));
                    }
                    state.TogglePressed = pressed;
                    finalPhase = state.ToggleOn ? TriggerPhase.Triggered : TriggerPhase.Idle;
                    value = state.ToggleOn ? state.ToggleValue : Vector4.Zero;
                }
                if (actionFaulted)
                {
                    finalPhase = TriggerPhase.Idle;
                    state.ToggleOn = false;
                    value = Vector4.Zero;
                }
                bool latched = LatchToFrameEnd(state, list, ref finalPhase, cut, evaluatedThisFrame);
                if (latched) value = state.ValueRaw;
                state.SetInputRaw(Trim(kind, input));
                if (state.ValueRaw != value) state.LastChangeTime = StepClock;
                state.Advance(finalPhase, kind, value, _delta, Trim(kind, raw), _tick, cut);
                AfterAdvance(action, state, latched, cut);
            }

            state.LastTick = _tick;
            state.ResolvedTick = _step;
            state.StepId = _step;
            if (program?.CanSettle == true && _finalStep && anyEvaluated && allEvaluated && allNeutral && !injectedNow &&
                (actionModifiers?.Count ?? 0) == 0 && (actionTriggers?.Count ?? 0) == 0 &&
                state.Phase == TriggerPhase.Idle && state.PreviousPhase == TriggerPhase.Idle &&
                state.Events == ActionEvents.None && state.InputEdges == InputEdges.None && state.InputCut == null &&
                !state.IsInputDown && !state.IsTracked && !state.ToggleOn && !state.TogglePressed &&
                state.InputValueRaw == Vector4.Zero && state.RawValueRaw == Vector4.Zero && state.ValueRaw == Vector4.Zero &&
                program.Bindings.TrueForAll(CanReuseIdleTriggerResult))
            {
                program.SettledIdle = true;
                program.SettledKind = kind;
                SleepFinalProgram(program, state);
            }
            else if (_finalStep && _canSleep && program != null && !anyEvaluated && cut == null &&
                state.InputCut == InputEndReason.Blocked &&
                state.PreviousPhase == TriggerPhase.Idle && state.Events == ActionEvents.None &&
                state.InputEdges == InputEdges.None && !action.KeepBufferedWhenCanceled)
            {
                // The stacks do not run while every binding is hidden by stable masks. A mask,
                // enable or source-kind change wakes the action even while the input stays held.
                program.SettledSuppressed = true;
                SleepFinalProgram(program, state, neutralChecked: true);
            }
            if (trace != null) EndActionTrace(trace, state, cut);
        }
        finally
        {
            if (_captureFrameChanges && state.LastTick == _tick && (state.Events != ActionEvents.None || state.InputEdges != InputEdges.None))
                MarkFrameChange(state);
            state.Resolving = false;
            state.EvalTime = _frameTime;
            _delta = savedDelta;
            _readEntry = outerReadEntry;
            _readControllers = outerReadControllers;
            _readKeys = outerReadKeys;
            _actionKeys = outerActionKeys;
        }
    }

    private static bool CanReuseIdleTriggerResult(CompiledBinding binding)
    {
        // A regular hold clears its timer and one-shot flag at zero. A release hold does not
        // clear its one-shot flag, so evaluate it until the regular hold has cleared its history.
        foreach (var trigger in binding.Triggers)
            if (trigger is HoldTrigger { FireOnRelease: true }) return false;
        return true;
    }

    // The result of a settled action stays neutral while each binding is still neutral and
    // visible. Check live configuration because scripts may edit resources between evaluations.
    private bool TryAdvanceSettled(ActionProgram program, ActionState state)
    {
        if (state.InputCut != null || !_finalStep || _profileFrame != null || _layout != null || Raw.AnyCanceled) return false;
        var action = program.Action;
        if (action.ValueKind != program.SettledKind || IsDisabled(action) || (IsTreePaused && !action.TriggerWhenPaused) ||
            (action.Stages.Modifiers?.Count ?? 0) != 0 || (action.Stages.Triggers?.Count ?? 0) != 0 ||
            (_injections.Count != 0 && _injections.ContainsKey(action)) ||
            (_injectionCuts.Count != 0 && _injectionCuts.ContainsKey(action)))
            return false;
        foreach (var binding in program.Bindings)
            if (!IsNeutralBinding(binding)) return false;

        state.LastTick = state.EvalTick = _tick;
        state.EvalTime = _frameTime;
        state.ResolvedTick = state.StepId = _step;
        return true;
    }

    private bool IsNeutralBinding(CompiledBinding binding)
    {
        var entry = binding.Entry;
        var source = binding.Source;
        if (entry.Rank > _blockRank || entry.Ignored.Count != 0 || !CanProbeNeutral(source.Kind)) return false;
        if (source.Kind == SourceKind.Key && binding.Keys.Length == 1 && binding.Keys[0].Kind == RawKind.PhysicalKey)
        {
            var key = binding.Keys[0];
            return SourceKey.ForKey(source.Key, source.KeyMatch, source.KeySide) == key &&
                Raw.IsIdleDigitalChannel(key);   // a key at rest is nobody's: no claim hides it
        }
        if ((ChannelUse(binding) & HiddenInUse) != 0) return false;
        foreach (var key in binding.Keys)
            if (Raw.IsTracked(key)) return false;

        // A dependency can reach this action inside another binding's pipeline.
        var previousEntry = _readEntry;
        var previousControllers = _readControllers;
        var previousKeys = _readKeys;
        BeginBindingRead(binding);
        try { return source.Read(this) == Vector4.Zero; }
        finally
        {
            _readEntry = previousEntry;
            _readControllers = previousControllers;
            _readKeys = previousKeys;
        }
    }

    // The compiled binding of a binding resource among an action's bindings, or null.
    private static CompiledBinding StillBound(List<CompiledBinding> list, ActionBinding binding)
    {
        if (list == null || binding == null) return null;
        for (int i = 0; i < list.Count; i++)
            if (ReferenceEquals(list[i].Binding, binding)) return list[i];
        return null;
    }

    /// <summary>Reads that follow go through this binding's mask: its context's consumption and ignored channels, and its controllers.</summary>
    private void BeginBindingRead(CompiledBinding compiled)
    {
        _readEntry = compiled.Entry;
        _readControllers = compiled.Controllers;
        _readKeys = compiled.Keys;
    }

    /// <summary>Reads that follow are unmasked (the action's own stage, which belongs to no context).</summary>
    [IgnoreMember]
    private void EndBindingRead()
    {
        _readEntry = null;
        _readControllers = ControllerFamilies.None;
        _readKeys = null;
    }

    /// <summary>
    /// Where the pointer that supplied the press being evaluated is, in viewport pixels: a touch binding's own finger (on
    /// any finger: the one that went down in this step, else the lowest one down); at an action's own stage, the finger of
    /// the binding its input came from; the mouse for everything else — a mouse button, and an input without a pointer of
    /// its own (a key or pad button).
    /// </summary>
    [IgnoreMember]
    internal Vector2 PressPosition()
    {
        var keys = _readKeys ?? _actionKeys;
        if (keys == null) return Raw.MousePosition;
        for (int i = 0; i < keys.Length; i++)
        {
            var key = keys[i];
            if (key.Kind != RawKind.TouchPressed) continue;
            int finger = key.Device;
            for (int s = 0; finger < 0 && s < _stepKeys.Count; s++)
            {
                var changed = _stepKeys[s];
                if (changed.Kind == RawKind.TouchPressed && changed.Device >= 0 && ReadRaw(changed, null) != Vector4.Zero) finger = changed.Device;
            }
            var at = ReadRaw(SourceKey.ForTouch(TouchChannel.Position, finger), null);
            return new Vector2(at.X, at.Y);
        }
        return Raw.MousePosition;
    }

    // ------------------------------------------------------------------
    //  Finishing an evaluation: shared by numbers and structured samples
    // ------------------------------------------------------------------

    /// <summary>
    /// Whether injected input that was the action's only input ended with this evaluation (no cut-off, never bound, not
    /// paused): a genuine release, which the action's triggers see once as a zero value so release, tap and charge
    /// triggers fire for it. Remembers whether the injection gave input now.
    /// </summary>
    private static bool InjectionJustEnded(ActionState state, bool injectedNow, bool anyEvaluated, bool silenced, List<CompiledBinding> list, InputEndReason? cut)
    {
        bool ended = state.Injected && !injectedNow && !anyEvaluated && !silenced && cut == null
            && (list == null || list.Count == 0) && !state.HadBindings;
        state.Injected = injectedNow;
        return ended;
    }

    /// <summary>
    /// Nothing was left to evaluate (every binding suppressed, none bound, no injection): the action goes idle with its
    /// memories reset. That is never a release — the input was taken away — unless only injected input drove it.
    /// </summary>
    private void FinishWithoutInput(EnhancedInputAction action, ActionState state, List<CompiledBinding> list, bool disabled, bool silenced, InputEndReason? cut, in ActionValue none)
    {
        state.Rearmed = false;
        state.ResetMemories();
        state.InputValue = none;
        InputEndReason? why = cut ?? (disabled ? InputEndReason.Blocked : silenced ? InputEndReason.Paused
            : list != null && list.Count > 0 ? InputEndReason.Blocked
            : state.HadBindings ? _planChangeReason
            : null);   // only injected input drove it: its end is a genuine release
        // Bindings there but hidden (or the action off): the input may be held all along, as for a hidden binding.
        state.TriggersHidden = disabled || silenced || (list != null && list.Count > 0);
        state.HadBindings = false;
        if (!state.ValueContentEquals(none)) state.LastChangeTime = StepClock;
        state.Advance(TriggerPhase.Idle, none, _delta, none, _tick, why);
        // Taken away (context removed, disabled, paused…): a buffered press is not used later.
        if (why.HasValue && why.Value != InputEndReason.Released && !action.KeepBufferedWhenCanceled)
            state.ConsumedActivation = state.TriggerCount;
    }

    /// <summary>
    /// A one-shot that fired at an input event this frame (pressed, released, tap, macro…) stays triggered until the
    /// frame ends, as frame-based code expects; it ends on the next frame. That holds at the frame's final step, and at a
    /// later input event of the frame that does not change the action's own input (an unrelated key that evaluates it
    /// again, an action it reads): only its own input, let go within the frame, ends it there. True when the phase is
    /// carried over (the caller keeps the value it fired with).
    /// </summary>
    private bool LatchToFrameEnd(ActionState state, List<CompiledBinding> list, ref TriggerPhase phase, InputEndReason? cut, bool evaluatedThisFrame)
    {
        if (!evaluatedThisFrame || state.Phase != TriggerPhase.Triggered || phase == TriggerPhase.Triggered || cut.HasValue) return false;
        if (!_finalStep && (state.TriggeredTick != _tick || TouchesOwnInput(list))) return false;
        phase = TriggerPhase.Triggered;
        return true;
    }

    // Whether the event being evaluated changed a channel one of the action's bindings reads.
    private bool TouchesOwnInput(List<CompiledBinding> list)
    {
        if (list == null) return false;
        for (int i = 0; i < list.Count; i++)
            if (TouchesStep(list[i].Keys)) return true;
        return false;
    }

    /// <summary>After the transition: a carried-over phase raises nothing new; a cut-off forgets a buffered press; a new activation is counted.</summary>
    private void AfterAdvance(EnhancedInputAction action, ActionState state, bool latched, InputEndReason? cut)
    {
        if (latched) state.HoldOver();
        else if (cut.HasValue && state.Phase == TriggerPhase.Idle && !action.KeepBufferedWhenCanceled)
            state.ConsumedActivation = state.TriggerCount;
        else if (state.Phase == TriggerPhase.Triggered && (state.PreviousPhase != TriggerPhase.Triggered || state.Rearmed))
        {
            // Entered Triggered, or a new press taken while it stays triggered (a BufferTrigger's window restarted):
            // a new activation, which input buffering can use once.
            state.TriggerCount++;
            state.LastTriggeredTime = StepInputTime;
            state.TriggeredTick = _tick;
        }
        state.Rearmed = false;
    }

    /// <summary>
    /// A trigger of <paramref name="action"/> took a new press while the action may stay triggered (a
    /// <see cref="BufferTrigger"/> restarting its window): if it is triggered after this evaluation, that is a new
    /// activation (<see cref="ActionState.TriggerCount"/>), not the old one going on.
    /// </summary>
    [IgnoreMember]
    internal void Rearm(EnhancedInputAction action)
    {
        if (action != null && TryPeekState(action, out var state)) state.Rearmed = true;
    }

    /// <summary>Whether one of these channels changed in the event being evaluated.</summary>
    private bool TouchesStep(SourceKey[] keys)
    {
        for (int i = 0; i < keys.Length; i++)
        {
            var key = keys[i];
            for (int s = 0; s < _stepKeys.Count; s++)
            {
                var changed = _stepKeys[s];
                if (changed == key || (key.Device == SourceKey.AnyDevice && changed with { Device = SourceKey.AnyDevice } == key)) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Triggers evaluated again after their binding (or every binding of their action) was hidden, their memories reset:
    /// the input held now was held all along, so each starts as actuated where the value it sees now actuates it, by its
    /// own threshold. A held key does not look freshly pressed (closing a menu with Esc does not also press "pause"), and
    /// a value resting below a trigger's threshold is not taken for a release.
    /// </summary>
    private static void PrimeResumed(IList<InputTrigger> triggers, IReadOnlyList<TriggerMemory> memories, ActionValueKind kind, Vector4 value)
        => TriggerSet.Prime(triggers, memories, value, ActionValue.MagnitudeOf(kind, value), null);

    /// <summary>As <see cref="PrimeResumed(IList{InputTrigger}, IReadOnlyList{TriggerMemory}, ActionValueKind, Vector4)"/> for a structured sample, actuated by its flags.</summary>
    private static void PrimeResumed(IList<InputTrigger> triggers, IReadOnlyList<TriggerMemory> memories, bool actuated)
        => TriggerSet.Prime(triggers, memories, Vector4.Zero, 0f, actuated);

    private static bool HasTriggers(IList<InputTrigger> triggers)
    {
        if (triggers == null) return false;
        for (int i = 0; i < triggers.Count; i++)
            if (triggers[i] != null) return true;
        return false;
    }

    // A set whose triggers are all disabled is evaluated as having none: their memories are cleared as a disabled
    // trigger's always is, so one switched back on starts afresh (a few field writes per trigger).
    private static void ClearDisabled(IList<InputTrigger> triggers, IReadOnlyList<TriggerMemory> memories)
    {
        if (triggers == null || memories == null) return;
        for (int i = 0; i < triggers.Count && i < memories.Count; i++)
            if (triggers[i] != null) memories[i]?.Reset();
    }

    // Asked when evaluating (Enabled can be switched without a new plan): a set whose triggers are all disabled is
    // evaluated exactly as one with no triggers, a tracked value at rest included (see ClearDisabled for its memories).
    private static bool HasEnabledTriggers(IList<InputTrigger> triggers)
    {
        if (triggers == null) return false;
        for (int i = 0; i < triggers.Count; i++)
            if (triggers[i] is { Enabled: true }) return true;
        return false;
    }

    private bool AnyCanceled(SourceKey[] keys, out InputEndReason reason)
    {
        for (int i = 0; i < keys.Length; i++)
        {
            var key = keys[i];
            if (Raw.WasCanceled(Raw.PhysicalOf(key), out reason) || Raw.WasCanceled(key, out reason)) return true;
            if (key.Device == SourceKey.AnyDevice && key.IsPerDevice)
            {
                var devices = Raw.DeviceList(key.Kind);
                for (int n = 0; n < devices.Count; n++)
                    if (Raw.WasCanceled(key with { Device = devices[n] }, out reason)) return true;
            }
        }
        reason = InputEndReason.Released;
        return false;
    }

    // What ChannelUse finds among a binding's channels that have input now: hidden by a claim that took it while it was
    // held, seen by the binding, or hidden by a claim that began with its press (or ignored since before the context
    // opened): never this context's input.
    private const int HiddenTaken = 1, VisibleInUse = 2, HiddenFresh = 4, HiddenInUse = HiddenTaken | HiddenFresh;

    /// <summary>
    /// Which of a binding's channels that have input now (<see cref="RawInUse"/>; on any device, each device that gives
    /// it input) are hidden from its context — claimed above it or ignored in it until released — and which it sees
    /// (<see cref="HiddenTaken"/>, <see cref="HiddenFresh"/>, <see cref="VisibleInUse"/>). A binding left with hidden input
    /// only (or that reads nothing through its mask) is suppressed. Channels at rest hide nothing: input nobody above is
    /// using reaches it.
    /// </summary>
    private int ChannelUse(CompiledBinding binding)
    {
        var entry = binding.Entry;
        if (HasNoChannelMask(entry) || binding.Source == null || binding.Source.Kind == SourceKind.None || binding.Keys.Length == 0)
            return 0;
        int use = 0;
        var keys = binding.Keys;
        for (int i = 0; i < keys.Length && use != (HiddenInUse | VisibleInUse); i++)
        {
            var key = keys[i];
            if (key.Device != SourceKey.AnyDevice || !key.IsPerDevice)
            {
                use |= ExactUse(entry, key);
                continue;
            }
            var devices = Raw.DeviceList(key.Kind);
            for (int n = 0; n < devices.Count; n++)
            {
                var exact = key with { Device = devices[n] };
                // A device the mapping's controllers leave out is not its input at all.
                if (binding.Controllers != ControllerFamilies.None && IsControllerKey(exact) && !ControllerBrands.Allows(binding.Controllers, ControllerFamilyOf(exact))) continue;
                use |= ExactUse(entry, exact);
            }
        }
        return use;
    }

    private int ExactUse(ContextEntry entry, in SourceKey exact)
    {
        if (!RawInUse(exact)) return 0;
        var channel = Raw.PhysicalOf(exact);
        if (entry.Rank != 0 && _consumedBy.TryGetValue(channel, out var claim) && claim.Rank < entry.Rank) return claim.Taken ? HiddenTaken : HiddenFresh;
        if (entry.Ignored.Count > 0 && (entry.Ignored.Contains(channel) || entry.Ignored.Contains(channel with { Device = SourceKey.AnyDevice }))) return HiddenFresh;
        return VisibleInUse;
    }

    /// <summary>Whether a channel has input now, unmasked: non-zero or tracked; a finger's channels while it is down.</summary>
    private bool RawInUse(in SourceKey exact)
    {
        if (exact.IsTouch && exact.Device >= 0) return Raw.Read(SourceKey.ForTouch(TouchChannel.Pressed, exact.Device)) != Vector4.Zero;
        return ReadRaw(exact, null) != Vector4.Zero || Raw.IsTracked(exact);
    }

    private bool HasNoChannelMask(ContextEntry entry)
        => entry.Ignored.Count == 0 && (entry.Rank == 0 || _consumedBy.Count == 0);

    /// <summary>
    /// Whether a channel is hidden from a context: claimed by a higher-priority context or ignored until released. Claims
    /// are exact (one device or finger each), so for an any-device channel only an any-device ignore hides it entirely.
    /// </summary>
    private bool ChannelHidden(ContextEntry entry, in SourceKey key)
    {
        if (ConsumingRank(entry, key) >= 0) return true;
        if (entry.Ignored.Count > 0 && (entry.Ignored.Contains(key) || entry.Ignored.Contains(key with { Device = SourceKey.AnyDevice }))) return true;
        return false;
    }

    /// <summary>
    /// The rank of a higher-priority context that claims a channel from this one now, or −1. A binding limited to some
    /// controllers (<see cref="ActionBinding.Controllers"/>) reads only those, so it claims only their channels.
    /// </summary>
    private int ConsumingRank(ContextEntry entry, in SourceKey key)
    {
        if (entry.Rank == 0) return -1;
        return _consumedBy.TryGetValue(key, out var claim) && claim.Rank < entry.Rank ? claim.Rank : -1;
    }

    /// <summary>As <see cref="ConsumingRank"/> for a binding's channel: on any device, the first device claimed above.</summary>
    private int ClaimingRank(ContextEntry entry, in SourceKey key)
    {
        if (key.Device != SourceKey.AnyDevice || !key.IsPerDevice) return ConsumingRank(entry, Raw.PhysicalOf(key));
        var devices = Raw.DeviceList(key.Kind);
        for (int n = 0; n < devices.Count; n++)
        {
            int rank = ConsumingRank(entry, Raw.PhysicalOf(key with { Device = devices[n] }));
            if (rank >= 0) return rank;
        }
        return -1;
    }

    /// <summary>A pad's or an XR controller's channel (the kinds a mapping's <see cref="ActionBinding.Controllers"/> limit).</summary>
    private static bool IsControllerKey(in SourceKey key) => key.IsJoypad || IsXRKey(key);

    private ControllerFamily ControllerFamilyOf(in SourceKey key) => key.IsJoypad ? PadFamily(key.Device) : XRFamily(key.Device);

    /// <summary>
    /// Runs a modifier chain on a numeric value, in order, skipping the modifiers that do not support the action's kind
    /// (<see cref="InputModifier.SupportsValueKind"/>; <see cref="BindingValidator"/> reports them). With
    /// <paramref name="stages"/> (profiling), each step's output is recorded there too.
    /// </summary>
    private Vector4 ApplyModifiers(IList<InputModifier> modifiers, ModifierMemory[] memories, Vector4 value, ActionValueKind kind, ValueNature nature, List<ProfiledModifierStage> stages = null)
    {
        if (modifiers == null) return value;
        for (int i = 0; i < modifiers.Count; i++)
        {
            var modifier = modifiers[i];
            if (modifier == null) continue;
            if (!modifier.SupportsValueKind(kind))
            {
                TraceModifier(stages, modifier, value, skipped: true);
                continue;
            }
            long faults = InputModifier.FaultCount;
            value = modifier.Run(value, ModifierEvaluation(kind, memories[i], nature));
            TraceModifier(stages, modifier, value);
            if (InputModifier.FaultCount != faults) return Vector4.Zero;   // the rest of the chain cannot turn a fault into input
        }
        return value;
    }

    private ModifierContext ModifierEvaluation(ActionValueKind kind, ModifierMemory memory, ValueNature nature)
        => new(kind, _delta, this, memory, nature, _frameDelta, _finalStep);

    /// <summary>
    /// A modifier context for modifiers that run inside a trigger (a macro step's wired modifiers): during a tick, with the
    /// tick's timing — <see cref="ModifierContext.FrameDelta"/> and <see cref="ModifierContext.IsFrameSample"/> — as a
    /// binding's own modifiers get it, so sample windows count one sample per tick and delta inputs are measured over the
    /// tick. Outside a tick (a tool or test stepping a sequence by hand), every call is a sample of <paramref name="delta"/>.
    /// </summary>
    internal ModifierContext NestedModifierContext(ActionValueKind kind, double delta, ModifierMemory memory, ValueNature nature)
        => _ticking ? new(kind, delta, this, memory, nature, _frameDelta, _finalStep) : new(kind, delta, this, memory, nature);

    /// <summary>
    /// Combines the values of several bindings. Vectors: the strongest per component, or the sum.
    /// Rotations (quaternions): the largest rotation, or all rotations composed in order.
    /// </summary>
    [IgnoreMember]
    internal static Vector4 Accumulate(ActionValueKind kind, Vector4 accumulated, Vector4 value, ValueAccumulation mode)
    {
        if (kind == ActionValueKind.Quaternion)
        {
            if (ActionValue.IsZeroOf(kind, value)) return accumulated;
            if (ActionValue.IsZeroOf(kind, accumulated)) return value;
            if (mode == ValueAccumulation.Sum)
                return ActionValue.FromQuaternion(ActionValue.ToQuaternion(accumulated) * ActionValue.ToQuaternion(value));
            return ActionValue.MagnitudeOf(kind, value) > ActionValue.MagnitudeOf(kind, accumulated) ? value : accumulated;
        }
        if (mode == ValueAccumulation.Sum) return accumulated + value;
        return ActionValue.StrongerPerComponent(accumulated, value);
    }

    [IgnoreMember]
    private static Vector4 Trim(ActionValueKind kind, Vector4 value) => kind switch
    {
        ActionValueKind.Digital or ActionValueKind.Axis1D or ActionValueKind.Integer => new Vector4(value.X, 0f, 0f, 0f),
        ActionValueKind.Axis2D => new Vector4(value.X, value.Y, 0f, 0f),
        ActionValueKind.Axis3D or ActionValueKind.Euler => new Vector4(value.X, value.Y, value.Z, 0f),
        ActionValueKind.Quaternion => ActionValue.IsZeroOf(kind, value) ? Vector4.Zero : ActionValue.FromQuaternion(ActionValue.ToQuaternion(value)),
        _ => value,
    };

    bool IChannelMask.IsMasked(in SourceKey exactKey)
        => _readEntry != null && ((!HasNoChannelMask(_readEntry) && ChannelHidden(_readEntry, Raw.PhysicalOf(exactKey))) || OtherController(exactKey));

    /// <summary>
    /// A pad's or XR controller's channel while reading a mapping limited to other kinds of controller
    /// (<see cref="ActionBinding.Controllers"/>).
    /// </summary>
    private bool OtherController(in SourceKey key)
    {
        if (_readControllers == ControllerFamilies.None || key.Device < 0) return false;
        if (key.IsJoypad) return !ControllerBrands.Allows(_readControllers, PadFamily(key.Device));
        if (IsXRKey(key)) return !ControllerBrands.Allows(_readControllers, XRFamily(key.Device));
        return false;
    }

    private static bool IsXRKey(in SourceKey key)
        => key.Kind == RawKind.DeviceControl && key.Name != null && key.Name.StartsWith(XRInputBackend.DeviceType + "/", System.StringComparison.Ordinal);

    Vector4 ISourceReader.Read(in SourceKey key) => ReadRaw(key, _readEntry != null ? this : null);

    ulong ISourceReader.PressOrder(in SourceKey key) => Raw.PressOrder(key);

    IReadOnlyList<int> ISourceReader.DevicesWith(RawKind kind) => Raw.DeviceList(kind);

    bool ISourceReader.IsPresent(in SourceKey key) => !HiddenFromRead(key) && Raw.IsPresent(key);

    bool ISourceReader.IsTracked(in SourceKey key) => !HiddenFromRead(key) && Raw.IsTracked(key);

    uint ISourceReader.SequenceOf(in SourceKey key) => Raw.SequenceOf(key);

    ulong ISourceReader.StampOf(in SourceKey key) => Raw.StampOf(key);

    ulong ISourceReader.Frame => _tick;

    object ISourceReader.PayloadOf(in SourceKey key) => HiddenFromRead(key) ? null : Raw.PayloadOf(key);

    bool ISourceReader.WasCanceled(in SourceKey key, out InputEndReason reason) => Raw.WasCanceled(key, out reason);

    private bool HiddenFromRead(in SourceKey key)
        => _readEntry != null && key.Device != SourceKey.AnyDevice && ((IChannelMask)this).IsMasked(key);

    Vector2 ISourceReader.ReadStick(JoyAxis x, JoyAxis y, int device) => Raw.ReadStick(x, y, device, _readEntry != null ? this : null);

    private Vector4 ReadRaw(in SourceKey key, IChannelMask mask)
    {
        var value = Raw.Read(key, mask);
        if (key.Kind == RawKind.InputMapAction && PollInputMap && _replay == null && !string.IsNullOrEmpty(key.Name) && (mask == null || !mask.IsMasked(key)))
        {
            if (!_inputMapNames.TryGetValue(key.Name, out var name))
                _inputMapNames[key.Name] = name = new StringName(key.Name);
            if (InputMap.HasAction(name))
            {
                float polled = Input.GetActionRawStrength(name);
                if (polled > value.X) value = new Vector4(polled, 0f, 0f, 0f);
            }
        }
        return value;
    }
}
