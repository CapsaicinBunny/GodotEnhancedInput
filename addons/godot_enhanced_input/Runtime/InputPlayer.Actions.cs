using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Reading actions (polling), subscribing to their events, and feeding them values from code.</summary>
internal partial class InputPlayer
{
    /// <summary>
    /// Feeds a value to an action for the next tick only, as if from an extra binding with no
    /// modifiers or triggers. The action's own modifiers and triggers still apply. For an
    /// <see cref="ActionValueKind.Enum"/> action, X is the option index; other structured kinds (poses, rays,
    /// contacts…) cannot be made from numbers — inject a whole <see cref="ActionValue"/> (plain numbers are
    /// ignored, with a warning).
    /// </summary>
    public void InjectInput(EnhancedInputAction action, Vector4 value)
    {
        if (action == null) return;
        if (FromNumbers(action, value) is { } injected) InjectInput(action, injected);
    }

    /// <summary>
    /// Feeds a whole value to an action for the next tick only — for structured kinds (a pose, a ray, a touch
    /// contact, a pen sample, an option) with every field, its flags, phase and sample, as from one more binding.
    /// Injected while a tick runs (from an event callback, a trigger, a fire-action event), it is for the tick after.
    /// </summary>
    public void InjectInput(EnhancedInputAction action, ActionValue value)
    {
        if (action == null || LiveInputBlocked) return;
        if (IsRecording) Record(RecordedInput.Injection(RecordedInputKind.Inject, action.Id, value));
        if (_ticking) GetInjection(action).AddPending(value);
        else GetInjection(action).AddPeak(value);
    }

    /// <inheritdoc cref="InjectInput(EnhancedInputAction, Vector4)"/>
    public void InjectInput(EnhancedInputAction action, Vector3 value) => InjectInput(action, Lanes.Of(value));

    /// <inheritdoc cref="InjectInput(EnhancedInputAction, Vector4)"/>
    public void InjectInput(EnhancedInputAction action, Quaternion value) => InjectInput(action, Lanes.Of(value));

    /// <inheritdoc cref="InjectInput(EnhancedInputAction, Vector4)"/>
    public void InjectInput(EnhancedInputAction action, Vector2 value) => InjectInput(action, Lanes.Of(value));

    /// <inheritdoc cref="InjectInput(EnhancedInputAction, Vector4)"/>
    public void InjectInput(EnhancedInputAction action, float value) => InjectInput(action, Lanes.Of(value));

    /// <inheritdoc cref="InjectInput(EnhancedInputAction, Vector4)"/>
    public void InjectInput(EnhancedInputAction action, bool value) => InjectInput(action, value ? 1f : 0f);

    /// <summary>Feeds a value to an action on every tick until <see cref="StopInjecting"/>.</summary>
    public void StartInjecting(EnhancedInputAction action, Vector3 value) => StartInjecting(action, Lanes.Of(value));

    /// <summary>Feeds a rotation to an action on every tick until <see cref="StopInjecting"/>.</summary>
    public void StartInjecting(EnhancedInputAction action, Quaternion value) => StartInjecting(action, Lanes.Of(value));

    /// <summary>
    /// Feeds a value to an action on every tick until <see cref="StopInjecting"/> (numbers as in
    /// <see cref="InjectInput(EnhancedInputAction, Vector4)"/>).
    /// </summary>
    public void StartInjecting(EnhancedInputAction action, Vector4 value)
    {
        if (action == null) return;
        if (FromNumbers(action, value) is { } injected) StartInjecting(action, injected);
    }

    /// <summary>Feeds a whole value (see <see cref="InjectInput(EnhancedInputAction, ActionValue)"/>) on every tick until <see cref="StopInjecting"/>.</summary>
    public void StartInjecting(EnhancedInputAction action, ActionValue value)
    {
        if (action == null || LiveInputBlocked) return;
        bool shared = _injections.TryGetValue(action, out var before) && before.HasHandles;
        StartInjectingCore(action, value);
        if (!IsRecording) return;
        if (!shared) Record(RecordedInput.Injection(RecordedInputKind.InjectStart, action.Id, value));
        else RecordShared(action, value);
    }

    private void StartInjectingCore(EnhancedInputAction action, ActionValue value)
    {
        var injection = GetInjection(action);
        injection.Continuous = true;
        injection.ContinuousValue = value;
        injection.ContinuousSequence = ++_injectionSequence;
        // Like a handle's press: seen once by the coming tick, or during a tick by the next one.
        AddHandlePress(injection, value);
    }

    /// <summary>
    /// Stops the plain continuous injection (<see cref="StartInjecting(EnhancedInputAction, ActionValue)"/>). Injection
    /// handles (<see cref="BeginInjection"/>) go on. A press that started this tick is still seen once.
    /// </summary>
    public void StopInjecting(EnhancedInputAction action)
    {
        if (action == null || LiveInputBlocked) return;
        StopInjectingCore(action);
        if (!IsRecording) return;
        if (_injections.TryGetValue(action, out var injection) && injection.HasHandles) RecordShared(action, null);
        else Record(new RecordedInput { Kind = RecordedInputKind.InjectStop, Name = action.Id });
    }

    private void StopInjectingCore(EnhancedInputAction action)
    {
        if (_injections.TryGetValue(action, out var injection)) injection.Continuous = false;
    }

    // With handles, a recording keeps what all continuous contributors give together, as one plain injection held with no
    // press of its own (InjectHold), and each contribution's own press beside it (Inject): a replay then holds what the
    // action was held at, whoever held it, and sees the same press when everything lets go within one tick. With only the
    // plain injection, the records are StartInjecting's own (InjectStart, InjectStop), as before handles existed.
    private void RecordShared(EnhancedInputAction action, ActionValue? press)
    {
        if (!IsRecording) return;
        if (_injections.TryGetValue(action, out var injection) && injection.IsHeld)
            Record(RecordedInput.Injection(RecordedInputKind.InjectHold, action.Id, injection.Held()));
        else
            Record(new RecordedInput { Kind = RecordedInputKind.InjectStop, Name = action.Id });
        if (press is { } value) Record(RecordedInput.Injection(RecordedInputKind.Inject, action.Id, value));
    }

    /// <summary>A replayed <see cref="RecordedInputKind.InjectHold"/>: the plain injection holds the value, with no press of its own.</summary>
    private void HoldInjected(EnhancedInputAction action, ActionValue value)
    {
        var injection = GetInjection(action);
        injection.Continuous = true;
        injection.ContinuousValue = value;
        injection.ContinuousSequence = ++_injectionSequence;
    }

    /// <summary>
    /// Starts a continuous injection owned by the returned handle: the action gets <paramref name="value"/> on every
    /// tick until the handle is released or canceled. Each handle is its own contributor, so several systems can feed one
    /// action and none ends another's input (see <see cref="Injection.Held"/> for how they combine). Begun, changed or
    /// ended while a tick runs (a callback, a trigger), it counts from the next tick. While a replay plays, live input is
    /// ignored: the handle comes back inactive.
    /// </summary>
    internal InjectionHandle BeginInjection(EnhancedInputAction action, ActionValue value)
    {
        var handle = new InjectionHandle(this, action, value);
        if (LiveInputBlocked)
        {
            handle.Ended = true;
            return handle;
        }
        handle.Sequence = ++_injectionSequence;
        var injection = GetInjection(action);
        (injection.Handles ??= new List<InjectionHandle>()).Add(handle);
        AddHandlePress(injection, value);
        RecordShared(action, value);
        return handle;
    }

    /// <summary>A handle's new value; false (and nothing changes) when it no longer injects.</summary>
    internal bool UpdateInjection(InjectionHandle handle, ActionValue value)
    {
        if (handle.Ended || LiveInputBlocked) return false;
        handle.HeldValue = value;
        handle.Sequence = ++_injectionSequence;
        AddHandlePress(GetInjection(handle.InjectedAction), value);
        RecordShared(handle.InjectedAction, value);
        return true;
    }

    // A handle's value is also a press of the coming tick (seen once even when let go before it); during a tick, of the next.
    private void AddHandlePress(Injection injection, in ActionValue value)
    {
        if (_ticking) injection.AddPending(value);
        else injection.AddPeak(value);
    }

    /// <summary>
    /// Ends a handle's injection. Released (<paramref name="cut"/> null), the action ends as when its input is let go,
    /// unless another contributor still holds it. Cut, it ends canceled with that reason when the contributors gave input
    /// before and give none now; canceling a handle that gave nothing changes nothing.
    /// </summary>
    internal void EndInjection(InjectionHandle handle, InputEndReason? cut)
    {
        if (handle.Ended) return;
        handle.Ended = true;
        var action = handle.InjectedAction;
        if (!_injections.TryGetValue(action, out var injection)) return;
        bool gave = injection.HeldActuated;
        injection.Handles?.Remove(handle);
        RecordShared(action, null);
        if (cut is { } reason && gave && !injection.HeldActuated)
        {
            if (IsRecording) Record(new RecordedInput { Kind = RecordedInputKind.InjectCut, Name = action.Id, Reason = reason });
            CutInjection(action, reason);
        }
    }

    // The action's injected input ends canceled with the reason. One-shot input injected before the cut is forgotten when
    // nothing holds the action; what is injected after it waits for the tick after the cut-off. During a tick, the cut is
    // for the next tick, like everything injected during it.
    private void CutInjection(EnhancedInputAction action, InputEndReason reason)
    {
        _injections.TryGetValue(action, out var injection);
        if (_ticking)
        {
            _injectionCutsNextTick[action] = reason;
            if (injection is { IsHeld: false })
            {
                injection.HasPending = false;
                injection.Pending = default;
                injection.DropHeldOffPeak();   // a held-off tick would carry it past the cut
            }
            return;
        }
        _injectionCuts[action] = reason;
        _handleCuts.Add(action);
        if (injection is { IsHeld: false }) injection.ClearUnowned();
    }

    // Actions whose waiting cut-off came from a handle's Cancel (live or replayed).
    private readonly HashSet<EnhancedInputAction> _handleCuts = new();

    // A handle's cut-off waits while its action is still active or its input still down (a Pressed trigger is idle while held): that tick sees no injected input, so the activation
    // ends canceled, and what was injected after the cut starts a new one on the next tick. Other cut-offs (ClearInput,
    // focus loss) keep their behaviour: input injected after them is seen on the same tick.
    private bool HandleCutWaits(EnhancedInputAction action)
        => _handleCuts.Count != 0 && _handleCuts.Contains(action) && _injectionCuts.ContainsKey(action)
           && TryPeekState(action, out var state) && (state.Phase != TriggerPhase.Idle || state.IsInputDown);

    private readonly System.Collections.Generic.Dictionary<EnhancedInputAction, InputEndReason> _injectionCutsNextTick = new();
    private Injection GetInjection(EnhancedInputAction action)
    {
        if (!_injections.TryGetValue(action, out var injection))
            _injections[action] = injection = new Injection();
        return injection;
    }

    /// <summary>An action's state if the player has one, without creating it (tools that must not change the player).</summary>
    internal bool TryPeekState(EnhancedInputAction action, out ActionState state)
        => _states.TryGetValue(action, out state) || _dormantStates.TryGetValue(action, out state);

    /// <summary>The state of an action for this player (an idle state if it has never been evaluated).</summary>
    public ActionState GetState(EnhancedInputAction action) => action == null ? null : GetOrCreateState(action);

    /// <summary>
    /// Makes <paramref name="binding"/> the owner of a structured action whose ownership is
    /// <see cref="BindingOwnership.Explicit"/>: its sample is the action's value from the next evaluation on, whatever
    /// it is, until another is set (null: none, so no binding gives a value, and injected input neither). Kept across
    /// contexts and resets, but not recorded: set it again before replaying a recording. Other policies ignore it (with
    /// a warning).
    /// </summary>
    public void SetBindingOwner(EnhancedInputAction action, ActionBinding binding)
    {
        if (action == null) return;
        WarnUnlessExplicit(action);
        var state = GetOrCreateState(action);
        state.ExplicitOwner = binding;
        state.ExplicitOwnerIsInjection = false;
        state.InvalidatePublishedFacts();
    }

    /// <summary>
    /// Makes the injected input (<see cref="InjectInput(EnhancedInputAction, ActionValue)"/>, <see cref="StartInjecting"/>)
    /// the owner of a structured action whose ownership is <see cref="BindingOwnership.Explicit"/>: only injected values
    /// reach it, until <see cref="SetBindingOwner"/> sets a binding (or none). Like that, not recorded.
    /// </summary>
    public void SetInjectedInputOwner(EnhancedInputAction action)
    {
        if (action == null) return;
        WarnUnlessExplicit(action);
        var state = GetOrCreateState(action);
        state.ExplicitOwner = null;
        state.ExplicitOwnerIsInjection = true;
        state.InvalidatePublishedFacts();
    }

    private static void WarnUnlessExplicit(EnhancedInputAction action)
    {
        if (action.EffectiveOwnership != BindingOwnership.Explicit)
            GD.PushWarning($"[GodotEnhancedInput] {action}'s ownership is {action.EffectiveOwnership}, not Explicit: the owner set for it is kept but not used.");
    }

    /// <summary>The action's value this tick.</summary>
    public ActionValue GetValue(EnhancedInputAction action)
        => action != null && TryPeekState(action, out var s) ? s.Value : ActionValue.Zero(action?.ValueKind ?? ActionValueKind.Digital);

    /// <summary>The action's phase this tick.</summary>
    public TriggerPhase GetPhase(EnhancedInputAction action)
        => action != null && TryPeekState(action, out var s) ? s.Phase : TriggerPhase.Idle;

    /// <summary>The events the action raised on the last tick.</summary>
    public ActionEvents GetEvents(EnhancedInputAction action)
        => action != null && TryPeekState(action, out var s) && s.LastTick == _tick ? s.Events : ActionEvents.None;

    /// <summary>The action's input edges on the last tick (its input going down or up, whatever its triggers do).</summary>
    public InputEdges GetInputEdges(EnhancedInputAction action)
        => action != null && TryPeekState(action, out var s) && s.LastTick == _tick ? s.InputEdges : InputEdges.None;

    /// <summary>Whether the action's input is down now (see <see cref="ActionState.IsInputDown"/>).</summary>
    public bool IsInputDown(EnhancedInputAction action) => action != null && TryPeekState(action, out var s) && s.IsInputDown;

    /// <summary>Whether the action is triggered this tick.</summary>
    public bool IsTriggered(EnhancedInputAction action) => GetPhase(action) == TriggerPhase.Triggered;

    /// <summary>Whether the action started on the last tick.</summary>
    public bool WasStarted(EnhancedInputAction action) => (GetEvents(action) & ActionEvents.Started) != 0;

    /// <summary>Whether the action was ongoing on the last tick.</summary>
    public bool WasOngoing(EnhancedInputAction action) => (GetEvents(action) & ActionEvents.Ongoing) != 0;

    /// <summary>Whether the action triggered on the last tick.</summary>
    public bool WasTriggered(EnhancedInputAction action) => (GetEvents(action) & ActionEvents.Triggered) != 0;

    /// <summary>Whether the action completed on the last tick.</summary>
    public bool WasCompleted(EnhancedInputAction action) => (GetEvents(action) & ActionEvents.Completed) != 0;

    /// <summary>Whether the action was canceled on the last tick.</summary>
    public bool WasCanceled(EnhancedInputAction action) => (GetEvents(action) & ActionEvents.Canceled) != 0;

    /// <summary>
    /// The action's value with its validity: <see cref="InputSample.IsTracked"/> for tracked input (an XR
    /// pose at the identity is a reading; a lost pose is not), and when it last changed.
    /// </summary>
    public InputSample GetSample(EnhancedInputAction action)
    {
        if (action == null || !TryPeekState(action, out var s))
            return new InputSample(ActionValue.Zero(action?.ValueKind ?? ActionValueKind.Digital), false, false, 0);
        return new InputSample(s.Value, s.IsTracked, s.IsTracked || s.Value.IsNonZero, s.LastChangeTime);
    }

    /// <summary>
    /// Counts changes to the states this player holds or their order (<see cref="GetAllStates"/>): a state made, retired
    /// or brought back. A loop's frame records its publication's actions again only when it moved.
    /// </summary>
    internal int StateSetVersion { get; private set; }

    /// <summary>Every action state this player holds.</summary>
    public IEnumerable<ActionState> GetAllStates()
    {
        foreach (var state in _states.Values) yield return state;
        for (int i = 0; i < _dormantOrder.Count; i++)
            if (_dormantOrder[i].TryGetTarget(out var state)) yield return state;
    }

    /// <summary>The live states, in <see cref="GetAllStates"/> order (the dormant ones follow: <see cref="DormantStateAt"/>).</summary>
    internal Dictionary<EnhancedInputAction, ActionState>.ValueCollection ActiveStates => _states.Values;

    /// <summary>How many dormant states <see cref="DormantStateAt"/> can give (some may since have been collected).</summary>
    internal int DormantStateCount => _dormantOrder.Count;

    /// <summary>The <paramref name="index"/>th dormant state in retirement order, or null when its action was collected.</summary>
    internal ActionState DormantStateAt(int index) => _dormantOrder[index].TryGetTarget(out var state) ? state : null;

    private void AddDormant(EnhancedInputAction action, ActionState state)
    {
        _dormantStates.Add(action, state);
        // Drop the references of collected actions' states first, so the list stays as long as the table.
        for (int i = _dormantOrder.Count - 1; i >= 0; i--)
            if (!_dormantOrder[i].TryGetTarget(out _)) FreeDormantRef(i);
        if (_freeDormantRefs.TryPop(out var reference)) reference.SetTarget(state);
        else reference = new WeakReference<ActionState>(state);
        _dormantOrder.Add(reference);
    }

    private void RemoveDormant(EnhancedInputAction action, ActionState state)
    {
        _dormantStates.Remove(action);
        for (int i = _dormantOrder.Count - 1; i >= 0; i--)
            if (_dormantOrder[i].TryGetTarget(out var held) && ReferenceEquals(held, state))
            {
                FreeDormantRef(i);
                return;
            }
    }

    private void FreeDormantRef(int index)
    {
        var reference = _dormantOrder[index];
        _dormantOrder.RemoveAt(index);
        reference.SetTarget(null);
        _freeDormantRefs.Push(reference);
    }

    /// <summary>
    /// For triggers that depend on other actions: the other action's phase this tick (evaluating it
    /// first if needed). In a dependency cycle the previous tick's phase is returned.
    /// </summary>
    public TriggerPhase GetPhaseThisTick(EnhancedInputAction action)
    {
        if (action == null) return TriggerPhase.Idle;
        if (_ticking) Resolve(action);
        return GetPhase(action);
    }

    /// <summary>
    /// For modifiers, triggers and conditions that read another action: its whole state as of the step being evaluated
    /// (it is evaluated first if it has not been in this step), so the order bindings are listed in never matters.
    /// In a dependency cycle — the action is being evaluated and is asked for again on the way — its state from its last
    /// evaluation is given. Outside a tick: the last tick's state.
    /// </summary>
    public ActionState GetStateThisTick(EnhancedInputAction action)
    {
        if (action == null) return null;
        if (_ticking) Resolve(action);
        return GetOrCreateState(action);
    }

    /// <summary>
    /// Like <see cref="GetPhaseThisTick"/>, for the events the other action raises. During a tick these are
    /// the events of the step being evaluated (so a macro sees its steps in the order they happened, even
    /// within one frame); outside a tick, the last tick's.
    /// </summary>
    public ActionEvents GetEventsThisTick(EnhancedInputAction action)
    {
        if (action == null) return ActionEvents.None;
        if (!_ticking) return GetEvents(action);
        Resolve(action);
        return _states.TryGetValue(action, out var state) && state.StepId == _step ? state.StepEvents : ActionEvents.None;
    }

    private ActionState GetOrCreateState(EnhancedInputAction action)
    {
        if (_states.TryGetValue(action, out var state)) return state;
        if (_dormantStates.TryGetValue(action, out state)) RemoveDormant(action, state);
        else state = new ActionState(action);
        _states.Add(action, state);
        StateSetVersion++;
        if (_programs.TryGetValue(action, out var program))
        {
            program.State = state;
            _plannedStateCount++;
        }
        return state;
    }

    /// <summary>
    /// Calls <paramref name="callback"/> once for each of the given events the action raises. Callbacks
    /// run after the whole tick has been evaluated. Dispose the returned handle to unsubscribe.
    /// </summary>
    public ActionSubscription Bind(EnhancedInputAction action, ActionEvents events, Action<ActionEventArgs> callback)
    {
        if (action == null) throw new ArgumentNullException(nameof(action));
        if (callback == null) throw new ArgumentNullException(nameof(callback));
        var subscription = new ActionSubscription(this, action, events, callback);
        if (!_subscriptions.TryGetValue(action, out var list))
            _subscriptions[action] = list = new List<ActionSubscription>();
        list.Add(subscription);
        return subscription;
    }

    /// <summary>Removes a subscription.</summary>
    public void Unbind(ActionSubscription subscription)
    {
        if (subscription == null || !subscription.Active) return;
        subscription.Active = false;
        if (!_dispatching && _subscriptions.TryGetValue(subscription.ActionKey, out var list)) list.Remove(subscription);
    }

    /// <summary>Removes every subscription of an action.</summary>
    public void UnbindAll(EnhancedInputAction action)
    {
        if (action == null || !_subscriptions.TryGetValue(action, out var list)) return;
        foreach (var s in list)
        {
            s.Active = false;
            s.EndScriptCallable();
        }
        if (!_dispatching) list.Clear();
    }
}
