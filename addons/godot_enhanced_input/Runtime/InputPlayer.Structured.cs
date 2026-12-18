using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Evaluating structured actions (poses, rays, touch contacts, pen samples, enum options). Their bindings are
/// never mixed: the value is one whole sample from one binding — the <b>owner</b>, chosen by the action's
/// <see cref="EnhancedInputAction.EffectiveOwnership"/> (by default kept while its sample is present, so a finger or
/// a controller never changes hands half-way and a contact's final Ended or Canceled sample is always delivered;
/// rays: while actuated). Enum actions pick by their selection instead.
/// The owner gives both the value and the binding phase; the other bindings are still evaluated so their
/// memories stay current. Flags never reach a modifier: modifiers change one field each, and only the fields
/// they support (<see cref="InputModifier.SupportedFieldsFor"/>).
/// </summary>
internal partial class InputPlayer
{
    private void ResolveStructured(EnhancedInputAction action, ActionState state, List<CompiledBinding> list, ActionValueKind kind, bool disabled, bool silenced,
        bool wasTracked, bool evaluatedThisFrame, bool passThrough, ProfiledAction trace)
    {
        bool isEnum = kind == ActionValueKind.Enum;
        var policy = isEnum ? BindingOwnership.WhilePresent : action.EffectiveOwnership;
        var ownerBinding = policy == BindingOwnership.Explicit ? state.ExplicitOwner : state.Owner;
        bool ownerIsInjection = policy == BindingOwnership.Explicit ? state.ExplicitOwnerIsInjection : state.OwnerIsInjection;
        bool anyEvaluated = false;
        bool resumedHeld = false;   // a binding shown again with its input actuated (held all along: see PrimeResumed)

        // Candidates: the current owner, the actuated one the policy prefers and the first present one. Injected input
        // is one more candidate, after the bound ones in priority order.
        OwnerCandidate owner = default, actuated = default, present = default;
        InputEndReason? ownerCut = null;   // the current owner was cut off (canceled, replaced) in this step
        InputEndReason? hiddenOwnerCut = null;   // the current owner's binding was hidden in this step
        ulong actuatedOrder = 0;
        float actuatedStrength = 0f;

        if (list != null)
        {
            for (int i = 0; i < list.Count; i++)
            {
                var compiled = list[i];
                var entry = compiled.Entry;
                var memory = entry.GetMemory(compiled, out bool replaced);
                // A user's explicit owner is an address: one binding as one context has it (api-proposal.md §2.6).
                bool isOwner = !ownerIsInjection && (policy == BindingOwnership.Explicit && state.ExplicitOwnerAddress.IsValid
                    ? ReferenceEquals(entry.Context, state.ExplicitOwnerAddress.Context) && compiled.Binding?.Id == state.ExplicitOwnerAddress.BindingId
                    : ownerBinding != null && ReferenceEquals(compiled.Binding, ownerBinding));
                InputEndReason? bindingCut = replaced && state.Phase != TriggerPhase.Idle ? _replacedReason : null;
                if (Raw.AnyCanceled && AnyCanceled(compiled.Keys, out var reason))
                {
                    // Cut off, not released: timers and smoothing start over. The reading itself keeps what it
                    // follows, so a canceled contact still gives its final Canceled sample.
                    memory.Reset();
                    bindingCut ??= reason;
                }
                // Only the owner's cut-offs end the action's activation: another binding's disconnect is not its business.
                if (isOwner) ownerCut ??= bindingCut;

                // Hidden: blocked, paused, or every channel of it in use claimed above (or ignored until released). What it
                // had was let go and the rest never was its own: evaluated (the sample ends) until the action is at rest.
                bool hidden = silenced || entry.Rank > _blockRank;
                if (!hidden && MaskedAbove(compiled))
                {
                    int use = ChannelUse(compiled, memory);
                    hidden = (use & HiddenInUse) != 0 && (use & VisibleInUse) == 0 &&
                        ((use & HiddenTaken) != 0 || memory.Suppressed || (memory.ActuatedSince == 0 && state.Phase == TriggerPhase.Idle));
                }
                else memory.HadTracked = false;
                if (hidden)
                {
                    // The owner hidden: its activation is taken away, never let go (RTV-8, judged by ownership, not by a
                    // non-zero value). Hiding a binding that does not own the action changes nothing.
                    if (isOwner && state.Phase != TriggerPhase.Idle)
                        hiddenOwnerCut ??= silenced && !disabled ? InputEndReason.Paused : InputEndReason.Blocked;
                    memory.Reset();
                    memory.Structured?.Reset();
                    memory.Suppressed = true;
                    memory.HeldClaims?.Clear();   // hidden: a failing binding keeps no claim (KeepOnlyHeldClaims)
                    memory.ActuatedSince = 0;
                    if (trace != null && _profiler.IncludeSuppressedBindings) trace.Bindings.Add(SuppressedTrace(compiled, disabled, silenced));
                    continue;
                }
                anyEvaluated = true;

                // Its source and the raw inputs its triggers read go through the binding's mask (see Resolve).
                BeginBindingRead(compiled);
                var input = isEnum ? ReadOptionSample(action, compiled) : ReadSampleOf(compiled, memory, kind);

                ProfiledBinding bindingTrace = null;
                if (trace != null)
                {
                    bindingTrace = BindingTrace(compiled);
                    bindingTrace.RawValue = input.Raw;
                    bindingTrace.Sample = input;
                    trace.Bindings.Add(bindingTrace);
                }
                int depthRefusals = ReentryGuard.DepthRefusals;   // a cut while priming or evaluating cuts the binding
                if (memory.Suppressed || memory.CutForNesting)
                {
                    // Shown again, or its stages run again after a cut: input held now counts as held all along only if
                    // it was held before this step (see PrimeResumed), as for numeric bindings; input that went down in
                    // this very step (a touch right after a blocking menu closed) is a press.
                    bool resumed = input.IsActuated && SampleHeldBeforeThisStep(compiled.Source, kind);
                    memory.Suppressed = false;
                    memory.CutForNesting = false;
                    resumedHeld |= resumed;
                    if (resumed && compiled.HasTriggers)
                    {
                        var primeWork = ReentryGuard.BeginWork();   // priming walks the graph too: a budget of its own
                        try { PrimeResumed(compiled.Triggers, memory.Triggers, true); }
                        finally { ReentryGuard.EndWork(primeWork); }
                    }
                }
                bool bindingTracked = false;
                for (int k = 0; k < compiled.Keys.Length && !bindingTracked; k++)
                    bindingTracked = Raw.IsTracked(compiled.Keys[k]);

                var outerWork = ReentryGuard.BeginWork();   // the binding's stages share one work budget
                ActionValue value;
                TriggerPhase phase;
                try
                {
                    // Refused while priming: none of its stages run (as on the numeric path, whose priming comes after its modifiers).
                    value = ReentryGuard.DepthRefusals != depthRefusals ? input
                        : ApplyFieldModifiers(compiled.Modifiers, memory.Modifiers, input, compiled.Source?.Nature ?? ValueNature.State,
                            bindingTrace != null && compiled.Modifiers.Length != 0 ? bindingTrace.Modifiers : null);
                    if (ReentryGuard.DepthRefusals != depthRefusals) phase = TriggerPhase.Idle;   // cut below: its triggers are not run
                    else if (compiled.HasTriggers && HasEnabledTriggers(compiled.Triggers))
                    {
                        var phases = bindingTrace == null ? null : TracePhases(compiled.Triggers.Length);
                        memory.Box ??= new SampleBox();
                        memory.Box.Value = value;
                        phase = TriggerSet.EvaluateStructured(compiled.Triggers, memory.Triggers, memory.Box, _delta, this, action, phases);
                        if (bindingTrace != null) CopyTriggerPhases(compiled.Triggers, bindingTrace.Triggers);
                    }
                    else
                    {
                        if (compiled.HasTriggers) ClearDisabled(compiled.Triggers, memory.Triggers);
                        phase = value.IsActuated ? TriggerPhase.Triggered : TriggerPhase.Idle;
                    }
                }
                finally { ReentryGuard.EndWork(outerWork); }   // closed also when an exception that is not refused leaves a stage
                if (ReentryGuard.DepthRefusals != depthRefusals)
                {
                    // Refused (nested too deep, past the work budget, or a stage of the project's failed): the binding gives
                    // nothing (as on the numeric path), and what the refused evaluation changed in its memories is dropped.
                    // Its owner is taken away, never let go, as a hidden owner is: the activation ends as cut off (a contact
                    // with its Canceled sample), or a pose or a ray hands over to another binding without a break.
                    RefuseEvaluation(action, compiled, isOwner && state.Phase != TriggerPhase.Idle);
                    memory.Reset();
                    memory.Structured?.Reset();   // a contact read again afterwards is a new one (Began), as after hiding
                    memory.CutForNesting = true;
                    value = isEnum ? ActionValue.Zero(ActionValueKind.Enum) : ActionValue.Zero(kind);
                    phase = TriggerPhase.Idle;
                    if (isOwner && state.Phase != TriggerPhase.Idle) hiddenOwnerCut ??= InputEndReason.BindingChanged;
                }
                else if (_failingStages != 0) StageEvaluated(action, compiled);
                if (bindingTrace != null)
                {
                    bindingTrace.Value = value.Raw;
                    bindingTrace.Sample = value;
                    bindingTrace.Phase = phase;
                    bindingTrace.Note = memory.Structured?.Incoherence ?? string.Empty;
                }
                // An option is selected only while its binding fires: a binding with triggers ("hold to switch") selects
                // once they trigger, not on the press.
                if (isEnum && compiled.HasTriggers && HasEnabledTriggers(compiled.Triggers) && phase != TriggerPhase.Triggered && value.IsActuated)
                    value = ActionValue.Zero(ActionValueKind.Enum);

                var candidate = new OwnerCandidate { Compiled = compiled, Value = value, Input = input, Phase = phase, Cut = bindingCut, Tracked = bindingTracked };
                if (isOwner && !owner.Exists) owner = candidate;
                // When it became actuated, by evaluation step (the events of one frame are steps in their order).
                if (!value.IsActuated) memory.ActuatedSince = 0;
                else if (memory.ActuatedSince == 0) memory.ActuatedSince = _step + 1;
                if (value.IsActuated)
                {
                    // Options: the selector pressed last wins (switching while another is held).
                    ulong order = isEnum ? PressOrderOf(compiled.Keys) : memory.ActuatedSince;
                    float strength = policy == BindingOwnership.Strongest ? value.Strength : 0f;
                    if (Prefer(actuated.Exists, isEnum, policy, order, actuatedOrder, strength, actuatedStrength))
                    {
                        actuated = candidate; actuatedOrder = order; actuatedStrength = strength;
                    }
                }
                if (value.IsPresent && !present.Exists) present = candidate;
                if (passThrough && state.PassBinding == null && TouchesStep(compiled.Keys))
                {
                    state.PassBinding = compiled.Binding;
                    state.PassContext = compiled.Entry?.Context;
                    state.PassKeys = compiled.Keys;
                    state.PassValue = value;
                }
            }
        }
        EndBindingRead();
        // The owner's binding left the plan while it owned the action (the control scheme leaves it out, the layout
        // disables it, its context was removed): taken away like a hidden owner, never a release.
        if (_planCuts.Count > 0 && _planCuts.Remove(action, out var planCut) && !owner.Exists && state.Phase != TriggerPhase.Idle)
            hiddenOwnerCut ??= planCut;

        // Injected input: one more candidate under the same policy, after the bound ones in priority order. Its cut-off
        // (StopInjecting with a reason) ends the activation only when it is the owner.
        InputEndReason? injectionCut = null;
        if (_injectionCuts.Count > 0 && _injectionCuts.Remove(action, out var stopped)) injectionCut = stopped;
        if (ownerIsInjection) ownerCut ??= injectionCut;
        bool injectedNow = false;
        if (!silenced && _injections.TryGetValue(action, out var injection) && injection.TryRead(out var injected))
        {
            anyEvaluated = injectedNow = true;
            if (trace != null) trace.Injected = true;
            if (injected.Kind != kind)
            {
                WarnInjectedKind(action, injected.Kind);
                injected = new ActionValue(kind, ActionValue.Shape(kind, injected.Raw));
            }
            var candidate = new OwnerCandidate
            {
                IsInjection = true, Value = injected, Input = injected,
                Phase = injected.IsActuated ? TriggerPhase.Triggered : TriggerPhase.Idle,
                Cut = injectionCut, Tracked = injected.IsPresent,
            };
            if (ownerIsInjection) owner = candidate;
            if (!injected.IsActuated) state.InjectionActuatedSince = 0;
            else
            {
                if (state.InjectionActuatedSince == 0) state.InjectionActuatedSince = _step + 1;
                float strength = policy == BindingOwnership.Strongest ? injected.Strength : 0f;
                // An enum's injected option comes after the bound selectors (it has no press order of its own).
                if (Prefer(actuated.Exists, false, isEnum ? BindingOwnership.WhilePresent : policy, state.InjectionActuatedSince, actuatedOrder, strength, actuatedStrength))
                    actuated = candidate;
            }
            if (injected.IsPresent && !present.Exists) present = candidate;
        }
        else state.InjectionActuatedSince = 0;

        // An enum's owner is its latest selector; other kinds keep theirs as long as their ownership policy says.
        bool ownerHolds = owner.Exists && policy switch
        {
            BindingOwnership.WhilePresent => owner.Value.IsPresent,
            BindingOwnership.WhileActuated => owner.Value.IsActuated,
            BindingOwnership.WhileTriggered => owner.Phase != TriggerPhase.Idle,
            BindingOwnership.Explicit => true,
            _ => false,   // Strongest, Latest: chosen afresh every step
        };
        OwnerCandidate chosen;
        if (!isEnum && ownerHolds) chosen = owner;
        else if (policy == BindingOwnership.Explicit) chosen = default;   // nothing but the owner set in code
        else if (actuated.Exists) chosen = actuated;
        // Nothing actuated: a still-present owner stays rather than handing over to the first present candidate.
        else if (!isEnum && owner.Exists && owner.Value.IsPresent) chosen = owner;
        else if (present.Exists) chosen = present;
        else chosen = default;

        // The owner hidden (RTV-8). With no other candidate the activation ends as cut off. A contact or a pen stroke
        // never goes on with another finger or pen: the owner's activation ends, and the other starts its own from the
        // next step. Other kinds hand over without a break, as when the owner's device is lost.
        if (hiddenOwnerCut != null)
        {
            if (chosen.Exists && kind is ActionValueKind.TouchContact or ActionValueKind.PenSample) chosen = default;
            if (!chosen.Exists) ownerCut ??= hiddenOwnerCut;
        }
        // A contact taken away still gives its final sample, as Canceled (never lost, never a release).
        ActionValue? terminal = null;
        if (hiddenOwnerCut != null && !chosen.Exists && kind == ActionValueKind.TouchContact
            && state.Value.Kind == kind && state.Value.TryAsTouch(out var lastContact) && lastContact.IsDown)
            terminal = ActionValue.FromTouch(lastContact with { Phase = ContactPhase.Canceled, Delta = Vector2.Zero });

        var chosenValue = terminal ?? (chosen.Exists ? chosen.Value : ActionValue.Zero(kind));
        var chosenInput = chosen.Exists ? chosen.Input : chosenValue;
        var bindingPhase = chosen.Exists ? chosen.Phase : TriggerPhase.Idle;
        // The activation follows its owner: the chosen candidate's cut-off, else (the owner changed or is gone) the
        // previous owner's. Tracking is the chosen candidate's too: another binding still tracked does not hide it.
        InputEndReason? cut = chosen.Cut ?? ownerCut;
        bool tracked = chosen.Exists && chosen.Tracked;

        // A contact ended as Canceled without the system canceling it was taken over by a newer finger: a cut-off, not
        // a release, so release-type triggers do not fire for it.
        if (chosenValue.Kind == ActionValueKind.TouchContact && chosenValue.Phase == ContactPhase.Canceled && cut == null) cut = InputEndReason.TakenOver;

        state.Owner = chosen.Compiled != null && chosenValue.IsPresent ? chosen.Compiled.Binding : null;
        state.OwnerIsInjection = chosen.IsInjection && chosenValue.IsPresent;
        // Where the input came from: the chosen binding. With none (an end), the binding it last came from while that one
        // is still bound, so the end names the input that was let go or taken away (RTV-9); injected input has none.
        if (chosen.Exists || StillBound(list, state.SourceBinding) == null)
        {
            state.SourceBinding = chosen.Compiled?.Binding;
            state.SourceContext = chosen.Compiled?.Entry?.Context;
            state.SourceKeys = chosen.Compiled?.Keys;
        }
        _actionKeys = state.SourceKeys;
        if (isEnum) chosenValue = SelectOption(action, state, chosen.Exists && chosenValue.IsActuated ? chosenValue : default);

        // The action's own modifiers and triggers as the layout has them (memories start afresh when it swaps them).
        var actionModifiers = ActionModifiers(action);
        var actionTriggers = ActionTriggers(action);
        KeepActionMemories(state, actionModifiers, actionTriggers);
        EnsureArray(ref state.ModifierMemories, actionModifiers?.Count ?? 0);
        EnsureArray(ref state.TriggerMemories, actionTriggers?.Count ?? 0);
        state.IsTracked = tracked;
        if (wasTracked && !tracked && state.Phase != TriggerPhase.Idle) cut ??= InputEndReason.TrackingLost;
        if (InjectionJustEnded(state, injectedNow, anyEvaluated, silenced, list, cut)) anyEvaluated = true;   // its triggers see the empty sample once

        if (!anyEvaluated)
        {
            state.Owner = null;
            FinishWithoutInput(action, state, list, disabled, silenced, cut, terminal ?? (isEnum ? SelectOption(action, state, default) : ActionValue.Zero(kind)));
        }
        else
        {
            state.HadBindings = list != null && list.Count > 0;
            if (cut.HasValue && !chosenValue.IsActuated) state.ResetMemories();
            if (trace != null) trace.Combined = chosenValue.Raw;
            var outerWork = ReentryGuard.BeginWork();   // the action's own stages share one work budget
            int actionDepthRefusals = ReentryGuard.DepthRefusals;
            ActionValue value;
            TriggerPhase finalPhase;
            try
            {
                // A terminal contact sample is the last value as it was given, the action's modifiers already applied.
                value = terminal ?? ApplyFieldModifiers(actionModifiers, state.ModifierMemories, chosenValue, ValueNature.State,
                    trace != null && (actionModifiers?.Count ?? 0) != 0 ? trace.Modifiers : null);

                if (state.TriggersHidden)
                {
                    // Only input that was hidden counts as held all along: a press injected now is a press.
                    state.TriggersHidden = false;
                    if (resumedHeld)
                    {
                        var primeWork = ReentryGuard.BeginWork();   // a budget of its own, apart from the action's evaluation
                        try { PrimeResumed(actionTriggers, state.TriggerMemories, value.IsActuated); }
                        finally { ReentryGuard.EndWork(primeWork); }
                    }
                }
                if (state.StagesCut && ReentryGuard.DepthRefusals == actionDepthRefusals)
                {
                    // Its own stages run again after a cut: input held now was held all along.
                    state.StagesCut = false;
                    var primeWork = ReentryGuard.BeginWork();
                    try { PrimeResumed(actionTriggers, state.TriggerMemories, value.IsActuated); }
                    finally { ReentryGuard.EndWork(primeWork); }
                }
                if (ReentryGuard.DepthRefusals != actionDepthRefusals) finalPhase = TriggerPhase.Idle;   // cut below
                else if (HasEnabledTriggers(actionTriggers))
                {
                    var phases = trace == null ? null : TracePhases(actionTriggers.Count);
                    state.Box ??= new SampleBox();
                    state.Box.Value = value;
                    finalPhase = TriggerSet.EvaluateStructured(actionTriggers, state.TriggerMemories, state.Box, _delta, this, action, phases);
                    if (trace != null) CopyTriggerPhases(actionTriggers, trace.Triggers);
                    if (finalPhase == TriggerPhase.Idle && bindingPhase == TriggerPhase.Ongoing) finalPhase = TriggerPhase.Ongoing;
                }
                else
                {
                    ClearDisabled(actionTriggers, state.TriggerMemories);
                    finalPhase = bindingPhase;
                }
            }
            finally { ReentryGuard.EndWork(outerWork); }   // closed also when an exception that is not refused leaves a stage
            bool actionCut = ReentryGuard.DepthRefusals != actionDepthRefusals;
            if (!actionCut && _failingStages != 0) StageEvaluated(action, null);
            if (actionCut)
            {
                // The action's own stages cut (refused as a binding's are): it gives nothing, its own memories start over,
                // and an activation ends as cut off, never as a release (a contact with its Canceled sample; an option
                // stays the one it held).
                RefuseEvaluation(action, null, state.Phase != TriggerPhase.Idle);
                state.ResetMemories();
                state.StagesCut = true;
                finalPhase = TriggerPhase.Idle;
                value = isEnum ? SelectOption(action, state, default)
                    : kind == ActionValueKind.TouchContact && state.Value.Kind == kind && state.Value.TryAsTouch(out var held) && held.IsDown
                        ? ActionValue.FromTouch(held with { Phase = ContactPhase.Canceled, Delta = Vector2.Zero })
                        : ActionValue.Zero(kind);
                if (state.Phase != TriggerPhase.Idle) cut ??= InputEndReason.BindingChanged;
            }
            if (action.Evaluation == ActionEvaluation.Tracked && !actionCut) finalPhase = tracked ? TriggerPhase.Triggered : TriggerPhase.Idle;

            bool latched = LatchToFrameEnd(state, list, ref finalPhase, cut, evaluatedThisFrame);
            if (latched) value = state.Value;
            state.InputValue = chosenInput;
            if (!state.ValueContentEquals(value)) state.LastChangeTime = StepClock;
            state.ResumedHeld = resumedHeld;   // given back held all along: not a press (InputEdges)
            state.Advance(finalPhase, value, _delta, chosenValue, _tick, cut);
            AfterAdvance(action, state, latched, cut);
        }

        state.LastTick = _tick;
        state.ResolvedTick = _step;
        state.StepId = _step;
        if (trace != null) EndActionTrace(trace, state, cut);
    }

    // One candidate for a structured action's value: a binding, or the injected input.
    private struct OwnerCandidate
    {
        public CompiledBinding Compiled;   // null for the injected input
        public bool IsInjection;
        public ActionValue Value, Input;
        public TriggerPhase Phase;
        public InputEndReason? Cut;        // cut off (canceled, replaced, injection stopped) in this step
        public bool Tracked;               // reads a tracked quantity that has a value
        public readonly bool Exists => Compiled != null || IsInjection;
    }

    // Whether an actuated candidate beats the best so far: options by press order; Latest by when it became actuated;
    // Strongest by strength; otherwise the first in priority order. Ties keep the earlier one.
    [IgnoreMember]
    private static bool Prefer(bool haveBest, bool isEnum, BindingOwnership policy, ulong order, ulong bestOrder, float strength, float bestStrength)
        => !haveBest
           || (isEnum && order > bestOrder)
           || (!isEnum && policy == BindingOwnership.Latest && order > bestOrder)
           || (!isEnum && policy == BindingOwnership.Strongest && strength > bestStrength);

    private readonly HashSet<EnhancedInputAction> _warnedInjectedKinds = new();

    /// <summary>Warns once per action that an injection of another kind lost its flags, lanes and payload.</summary>
    [IgnoreMember]
    private void WarnInjectedKind(EnhancedInputAction action, ActionValueKind injected)
    {
        if (!_warnedInjectedKinds.Add(action)) return;
        GD.PushWarning($"[GodotEnhancedInput] {action} is a {action.ValueKind} action but was given a {injected} value; only its numbers are kept "
                       + "(its flags, other fields and payload are dropped). Inject a value of the action's own kind.");
    }

    /// <summary>
    /// A value from plain numbers for an action (<see cref="InjectInput(EnhancedInputAction, Vector4)"/>, an
    /// <c>InputEventAction</c>): an enum action takes X as the option index; other structured kinds cannot be made
    /// from numbers (null, with a warning once).
    /// </summary>
    private ActionValue? FromNumbers(EnhancedInputAction action, Vector4 value)
    {
        var kind = action.ValueKind;
        if (kind == ActionValueKind.Enum)
            return value == Vector4.Zero ? ActionValue.Zero(kind) : ActionValue.FromOption((int)MathF.Round(value.X, MidpointRounding.AwayFromZero), actuated: true);
        if (ValueFields.IsStructured(kind))
        {
            if (_warnedInjectedKinds.Add(action))
                GD.PushWarning($"[GodotEnhancedInput] {action} is a {kind} action: plain numbers cannot make a {kind} sample, so they are ignored. "
                               + "Inject a whole value (InjectInput(action, ActionValue)).");
            return null;
        }
        return new ActionValue(kind, value);
    }

    // Whether a structured source gave input before the step being evaluated (through what hides it, as
    // HeldBeforeThisStep): read with a memory of its own, so the binding's selection (the finger or device it follows)
    // is left as it is.
    [IgnoreMember]
    private bool SampleHeldBeforeThisStep(InputSource source, ActionValueKind kind)
    {
        if (source == null) return false;
        long view = Raw.PeekBefore();
        _readHeldThrough = true;
        try { return source.ReadSample(this, kind, new StructuredReadMemory()).IsActuated; }
        finally
        {
            _readHeldThrough = false;
            Raw.EndPeekBefore(view);
        }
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
            if (modifier == null) continue;
            if (!modifier.Enabled)
            {
                memories[i]?.Reset();   // starts afresh when enabled again (InputModifier.Enabled)
                continue;
            }
            if (modifier is FieldMaskModifier mask)
            {
                // Works on the whole value: drops fields and their tracking flags.
                value = mask.ApplyTo(value);
                TraceModifier(stages, modifier, value.Raw);
                continue;
            }
            var field = ValueFields.Resolve(kind, modifier.Field);
            if (!modifier.SupportsField(kind, field))
            {
                // Skipped (BindingValidator reports it); the profiler shows it as skipped rather than leaving it out.
                TraceModifier(stages, modifier, value.Raw, field, skipped: true);
                continue;
            }
            value = ApplyFieldModifier(modifier, memories[i], value, field, nature);
            TraceModifier(stages, modifier, value.Raw, field);
        }
        return value;
    }

    /// <summary>Runs one modifier on one field of a structured value (rotation modifiers see directions and headings as rotations).</summary>
    private ActionValue ApplyFieldModifier(InputModifier modifier, ModifierMemory memory, ActionValue value, ValueField field, ValueNature nature)
    {
        var kind = value.Kind;
        var v = value.GetField(field);
        if (modifier.RotationIn(field))
        {
            // A rotation lane of all zero is no rotation (not reported), not the identity: rotation modifiers leave it so.
            if ((field == ValueField.Rotation || kind == ActionValueKind.Custom) && v == Vector4.Zero) return value;
            var direction = new Vector3(v.X, v.Y, v.Z);
            float length = direction.Length();
            var rotation = field switch
            {
                _ when field == ValueField.Rotation || kind == ActionValueKind.Custom => ActionValue.ToQuaternion(v),   // a custom lane is taken as a quaternion
                ValueField.Heading => new Quaternion(Vector3.Back, v.X),
                _ => length > 1e-6f ? new Quaternion(Vector3.Forward, direction / length) : Quaternion.Identity,
            };
            var result = ActionValue.ToQuaternion(modifier.Run(ActionValue.FromQuaternion(rotation),
                ModifierEvaluation(ActionValueKind.Quaternion, memory, ValueNature.Absolute)));
            v = field switch
            {
                _ when field == ValueField.Rotation || kind == ActionValueKind.Custom => ActionValue.FromQuaternion(result),
                ValueField.Heading => new Vector4(result.GetEuler().Z, 0f, 0f, 0f),
                _ => length > 1e-6f ? Vec(result * Vector3.Forward * length) : v,
            };
        }
        else
        {
            v = modifier.Run(v, ModifierEvaluation(modifier.ContextKindFor(kind, field), memory, NatureOf(field, nature)));
        }
        if (field == ValueField.Direction)
        {
            var d = new Vector3(v.X, v.Y, v.Z);
            v = d.LengthSquared() > 1e-12f ? Vec(d.Normalized()) : Vector4.Zero;
        }
        return value.WithField(field, v);
    }

    [IgnoreMember]
    private static ValueNature NatureOf(ValueField field, ValueNature fallback) => field switch
    {
        ValueField.Delta => ValueNature.Delta,
        ValueField.Position or ValueField.Origin or ValueField.Rotation or ValueField.Heading or ValueField.Direction => ValueNature.Absolute,
        ValueField.Primary => fallback,
        _ => ValueNature.State,
    };

    [IgnoreMember]
    private static Vector4 Vec(Vector3 v) => new(v.X, v.Y, v.Z, 0f);
}
