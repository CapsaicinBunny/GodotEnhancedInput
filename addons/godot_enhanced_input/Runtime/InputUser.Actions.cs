using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

// The user's one action-query vocabulary, its events and the input that does not come from a route
// (api-proposal.md §2.3, §2.4, §2.5). Reads answer for the latest tick; a closed user reads idle or absent. Changes
// throw ObjectDisposedException once the user is closing or closed. A null action is an ArgumentNullException.
public sealed partial class InputUser
{
    /// <summary>The runtime to read an action through: null once the user is closed (reads then answer idle).</summary>
    [IgnoreMember]
    private InputPlayer Reading(EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return Live?.Runtime;
    }

    /// <summary>The runtime to change, once the user is checked to be open.</summary>
    [IgnoreMember]
    private InputPlayer Changing()
    {
        ThrowIfNotOpen();
        return Live.Runtime;
    }

    // ------------------------------------------------------------------
    //  Queries (the latest tick)
    // ------------------------------------------------------------------

    /// <summary>Whether the action is triggered now.</summary>
    [IgnoreMember]
    public bool IsTriggered(EnhancedInputAction action) => Reading(action)?.IsTriggered(action) ?? false;

    /// <summary>Whether the action's input is down now (its bindings' combined value is not zero), whatever its triggers do.</summary>
    [IgnoreMember]
    public bool IsInputDown(EnhancedInputAction action) => Reading(action)?.IsInputDown(action) ?? false;

    /// <summary>True on the tick the action's input went down, whatever its triggers do. For the triggers' lifecycle read <see cref="WasStarted"/>.</summary>
    [IgnoreMember]
    public bool WasPressed(EnhancedInputAction action) => Reading(action)?.WasPressed(action) ?? false;

    /// <summary>True on the tick the action's input was let go. Input taken away (a context removed, a device lost) is not a release.</summary>
    [IgnoreMember]
    public bool WasReleased(EnhancedInputAction action) => Reading(action)?.WasReleased(action) ?? false;

    /// <summary>True on the tick the action started (left idle).</summary>
    [IgnoreMember]
    public bool WasStarted(EnhancedInputAction action) => Reading(action)?.WasStarted(action) ?? false;

    /// <summary>True on the tick the action triggered.</summary>
    [IgnoreMember]
    public bool WasTriggered(EnhancedInputAction action) => Reading(action)?.WasTriggered(action) ?? false;

    /// <summary>True on the tick the action completed (went idle after triggering).</summary>
    [IgnoreMember]
    public bool WasCompleted(EnhancedInputAction action) => Reading(action)?.WasCompleted(action) ?? false;

    /// <summary>True on the tick the action was canceled or cut off.</summary>
    [IgnoreMember]
    public bool WasCanceled(EnhancedInputAction action) => Reading(action)?.WasCanceled(action) ?? false;

    /// <summary>
    /// Whether the action became triggered within the last <paramref name="withinSeconds"/> of input time, or is triggered
    /// now, and that activation was not consumed by <see cref="TryConsumeBufferedTrigger"/>.
    /// </summary>
    [IgnoreMember]
    public bool HasBufferedTrigger(EnhancedInputAction action, double withinSeconds) => Reading(action)?.HasBufferedTrigger(action, withinSeconds) ?? false;

    /// <summary>
    /// Input buffering: true once for each activation of the action within the last <paramref name="withinSeconds"/>
    /// (or now) that was not consumed yet. The buffer belongs to the user, not to a loop: an activation consumed in
    /// physics is gone for process too. False on a closed user.
    /// </summary>
    [IgnoreMember]
    public bool TryConsumeBufferedTrigger(EnhancedInputAction action, double withinSeconds)
        => Reading(action) is { } runtime && IsOpen && runtime.TryConsumeBufferedTrigger(action, withinSeconds);

    /// <summary>The action's phase now.</summary>
    [IgnoreMember]
    public TriggerPhase GetPhase(EnhancedInputAction action) => Reading(action)?.GetPhase(action) ?? TriggerPhase.Idle;

    /// <summary>The action's value now (the zero value of its kind when it has none).</summary>
    [ScriptBind("read")]
    public ActionValue Read(EnhancedInputAction action)
        => Reading(action)?.GetValue(action) ?? ActionValue.Zero(action.ValueKind);

    /// <summary>
    /// The action's value converted strictly to <typeparamref name="T"/>: <c>bool</c>,
    /// <c>float</c>, <c>int</c> (an Enum's option index), <c>string</c> (an Enum's option id), <c>Vector2</c>,
    /// <c>Vector3</c>, <c>Vector4</c>, <c>Quaternion</c>, a structured value of the action's kind, <see cref="InputSample"/>,
    /// or a custom payload's type. A value that is not there reads as the absent value; a closed user, or an action the
    /// user has no state for, reads as the neutral value.
    /// </summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    /// <exception cref="NotSupportedException"><typeparamref name="T"/> is not a type actions read as.</exception>
    /// <exception cref="InvalidCastException">The action's kind does not read as <typeparamref name="T"/>.</exception>
    [ScriptReads]
    public T Read<T>(EnhancedInputAction action) => FactReads.Read<T>(action, ValueFacts(action));

    /// <summary>Like <see cref="Read{T}"/>, but never throws for a conversion: false when there is no usable value.</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    [ScriptBind("has_value", Via = "ScriptActionReads.HasValue")]
    public bool TryRead<T>(EnhancedInputAction action, out T value) => ValueReads.TryConvert(action, ValueFacts(action), out value);

    /// <summary>
    /// Like <see cref="TryRead{T}(EnhancedInputAction, out T)"/>, also saying why there is no usable value: no state (a
    /// closed user, an action it has no state for), a value that is absent or present but not usable, or a type that does
    /// not fit. Never throws for a conversion; no allocation for value types.
    /// </summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    [ScriptBind("get_read_status", Via = "ScriptActionReads.ReadStatus")]
    public bool TryRead<T>(EnhancedInputAction action, out T value, out ReadStatus status)
        => ValueReads.TryConvertWithStatus(action, ValueFacts(action), out value, out status);

    private ActionFacts ValueFacts(EnhancedInputAction action) => Reading(action)?.ValueFactsOf(action) ?? ActionFacts.None(action);

    /// <summary>
    /// An immutable copy of the action's state, with the counts and the ordered event log of the latest tick
    ///. Copying allocates: the queries above do not.
    /// </summary>
    public ActionSnapshot GetState(EnhancedInputAction action)
        => Reading(action)?.SnapshotOf(action)
           ?? new ActionSnapshot(action, ActionFacts.None(action), ActionEvents.None, InputEdges.None, 0, 0, null, default);

    /// <summary>A snapshot of every action the user holds a state for (empty once closed).</summary>
    public IReadOnlyList<ActionSnapshot> GetAllStates() => Live?.Runtime?.AllSnapshots() ?? new List<ActionSnapshot>();

    /// <summary>
    /// How far the action's triggers have come, as of the latest tick: a hold's time held, a tap's press or the pause
    /// before the next tap and the taps made, a pulse's wait for the next pulse and the pulses fired, a dwell, a
    /// buffer window, a cooldown (see <see cref="TriggerProgress"/>). One entry per enabled trigger that has a timer
    /// or a count, triggers inside groups included: those of each active binding of the action, in priority order,
    /// then the action's own. Empty for a closed user or an action with no such trigger. Allocates a list: a UI that
    /// reads it every frame passes its own to <see cref="GetTriggerProgress(EnhancedInputAction, List{TriggerProgress})"/>.
    /// </summary>
    [ScriptBind("get_trigger_progress")]
    public IReadOnlyList<TriggerProgress> GetTriggerProgress(EnhancedInputAction action)
    {
        var list = new List<TriggerProgress>();
        GetTriggerProgress(action, list);
        return list;
    }

    /// <summary>Adds the progress of the action's triggers to <paramref name="into"/> (see <see cref="GetTriggerProgress(EnhancedInputAction)"/>) and returns how many it added.</summary>
    [ScriptIgnore("fills a C# list; scripts get an Array from get_trigger_progress")]
    public int GetTriggerProgress(EnhancedInputAction action, List<TriggerProgress> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        int before = into.Count;
        Reading(action)?.CollectTriggerProgress(action, into);
        return into.Count - before;
    }

    /// <summary>
    /// An immutable copy of the whole frame, as of the latest completed tick: the tick, the input time and every
    /// action's state (see <see cref="InputFrameSnapshot"/>). Opt-in and allocating, for rollback checks, desync reports
    /// and tests; a closed user's capture is empty.
    /// </summary>
    /// <exception cref="InvalidOperationException">Called from a callback during one of the user's ticks, when the
    /// frame is only partly evaluated.</exception>
    [IgnoreMember]
    public InputFrameSnapshot CaptureTick()
    {
        var state = Live;
        var runtime = state?.Runtime;
        if (runtime != null && runtime.IsBusy)
            throw new InvalidOperationException("A frame is captured between ticks: this tick is still being evaluated. Capture it after the tick returns.");
        return runtime == null
            ? new InputFrameSnapshot(state, 0, 0, 0, null)
            : new InputFrameSnapshot(state, runtime.TickCount, runtime.InputTime, runtime.LastDelta, runtime.AllSnapshots());
    }

    /// <summary>
    /// The process loop's view: what happened between two rendered frames. Null for a user made with
    /// <c>new InputUser()</c>, which belongs to no host and reads as closed.
    /// </summary>
    [IgnoreMember]
    public InputFrame Process => Live?.Frame(InputLoop.Process);

    /// <summary>
    /// The physics loop's view: what happened between two physics steps. Null for a user made with
    /// <c>new InputUser()</c>, which belongs to no host and reads as closed.
    /// </summary>
    [IgnoreMember]
    public InputFrame Physics => Live?.Frame(InputLoop.Physics);

    // ------------------------------------------------------------------
    //  Events
    // ------------------------------------------------------------------

    /// <summary>Raised when an action starts (with <see cref="EmitActionSignals"/>).</summary>
    [Signal] public delegate void ActionStartedEventHandler(EnhancedInputAction action);

    /// <summary>Raised while an action is ongoing.</summary>
    [Signal] public delegate void ActionOngoingEventHandler(EnhancedInputAction action);

    /// <summary>Raised when an action triggers.</summary>
    [Signal] public delegate void ActionTriggeredEventHandler(EnhancedInputAction action);

    /// <summary>Raised when an action completes.</summary>
    [Signal] public delegate void ActionCompletedEventHandler(EnhancedInputAction action);

    /// <summary>Raised when an action is canceled or cut off.</summary>
    [Signal] public delegate void ActionCanceledEventHandler(EnhancedInputAction action);

    /// <summary>Raised when an event named <paramref name="name"/> runs for <paramref name="action"/> (a macro step, or the action's event at a moment).</summary>
    [Signal] public delegate void SequenceEventEventHandler(EnhancedInputAction action, StringName name);

    /// <summary>Emit the action signals as well as the C# callbacks (on by default). Off saves a signal per event.</summary>
    [IgnoreMember]
    [UserChange]
    public bool EmitActionSignals
    {
        get => Live?.Runtime?.EmitActionSignals ?? false;
        set => Changing().EmitActionSignals = value;
    }

    /// <summary>Every event of every action, after the subscriptions of its action.</summary>
    /// <remarks>
    /// A handler that throws is logged, and the other actions' events and callbacks go on. As for any C# event, the
    /// handlers added after it are not called for that event; a per-action subscription (<c>OnStarted</c> and the others)
    /// is called on its own, so one that throws does not keep the next from running.
    /// </remarks>
    public event Action<ActionEventArgs> ActionEvent
    {
        add => Changing().ActionEventRaised += value;
        remove { if (Live?.Runtime is { } runtime) runtime.ActionEventRaised -= value; }
    }

    /// <summary>A named event ran, with when and why (fire-action, haptic and variable events act by themselves).</summary>
    public event Action<SequenceEventArgs> SequenceEventRaised
    {
        add => Changing().SequenceEventRaised += value;
        remove { if (Live?.Runtime is { } runtime) runtime.SequenceEventRaised -= value; }
    }

    /// <summary>
    /// Calls <paramref name="callback"/> once for each of the given events the action raises, after each evaluation step,
    /// until the subscription is released, its scope ends or the user closes.
    /// </summary>
    [ScriptBind("on", Via = "ScriptOn")]
    public ActionSubscription On(EnhancedInputAction action, ActionEvents events, Action<ActionEventArgs> callback)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(callback);
        return Changing().Bind(action, events, callback);
    }

    /// <summary>Calls <paramref name="callback"/> each time the action triggers.</summary>
    public ActionSubscription OnTriggered(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Triggered, Bare(callback));

    /// <summary>Calls <paramref name="callback"/> each time the action starts.</summary>
    public ActionSubscription OnStarted(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Started, Bare(callback));

    /// <summary>Calls <paramref name="callback"/> each time the action completes.</summary>
    public ActionSubscription OnCompleted(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Completed, Bare(callback));

    /// <summary>Calls <paramref name="callback"/> each time the action is canceled or cut off.</summary>
    public ActionSubscription OnCanceled(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Canceled, Bare(callback));

    /// <summary>Subscribes to the Triggered event with its arguments.</summary>
    [ScriptBind("on_triggered", Via = "ScriptOnTriggered")]
    public ActionSubscription OnTriggered(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Triggered, callback);

    /// <summary>Subscribes to the Started event with its arguments.</summary>
    [ScriptBind("on_started", Via = "ScriptOnStarted")]
    public ActionSubscription OnStarted(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Started, callback);

    /// <summary>Subscribes to the Ongoing event with its arguments.</summary>
    [ScriptBind("on_ongoing", Via = "ScriptOnOngoing")]
    public ActionSubscription OnOngoing(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Ongoing, callback);

    /// <summary>Subscribes to the Completed event with its arguments.</summary>
    [ScriptBind("on_completed", Via = "ScriptOnCompleted")]
    public ActionSubscription OnCompleted(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Completed, callback);

    /// <summary>Subscribes to the Canceled event with its arguments.</summary>
    [ScriptBind("on_canceled", Via = "ScriptOnCanceled")]
    public ActionSubscription OnCanceled(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Canceled, callback);

    /// <summary>Calls the callback for each ongoing event.</summary>
    public ActionSubscription OnOngoing(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Ongoing, Bare(callback));

    private static Action<ActionEventArgs> Bare(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _ => callback();
    }

    /// <summary>
    /// Ends every subscription to one action, whoever made it. A forceful operation: to end only your own callbacks, release
    /// their <see cref="ActionSubscription"/> or the <see cref="InputScope"/> that keeps them.
    /// </summary>
    [IgnoreMember]
    [UserChange]
    public void ForceUnbindAll(EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Changing().UnbindAll(action);
    }

    // ------------------------------------------------------------------
    //  Input that does not come from a route
    // ------------------------------------------------------------------

    /// <summary>
    /// Gives the user an event, as if its route had delivered it (the only intake of a <see cref="InputRoute.Manual"/>
    /// route). True when a running capture took it. What it holds is the game's: the host's stuck-input check
    /// (<see cref="EnhancedInput.ReleaseStuckInput"/>) never lets it go, so feed the release too. GDScript's
    /// <c>feed</c> and <c>feed_at_stage</c> return whether the event was given (false, with an error, for no event, an
    /// unknown stage or a closed user), not whether a capture took it.
    /// </summary>
    [IgnoreMember]
    [ScriptBind("feed", Via = nameof(ScriptFeed))]
    [ScriptBind("feed_at_stage", Via = nameof(ScriptFeedAtStage))]
    public bool Feed(InputEvent @event, IntakeStage stage = IntakeStage.Direct)
    {
        var runtime = Changing();
        if (@event == null) return false;
        var raw = runtime.Raw;
        bool was = raw.WritingFed;
        raw.WritingFed = true;
        try { return runtime.FeedEvent(@event, stage); }
        finally { raw.WritingFed = was; }
    }

    /// <summary>
    /// Feeds a whole value to an action for one tick, as from one more binding with no modifiers or triggers (the
    /// action's own still apply). Injected from a callback, it applies from the next tick. Values given from code must be
    /// finite numbers: a NaN or an infinity is refused with an error, and nothing is injected.
    /// </summary>
    [IgnoreMember]
    [ScriptBind("inject", Via = "ScriptInject")]
    public void Inject(EnhancedInputAction action, ActionValue value) => Injecting(action).InjectInput(action, value);

    /// <inheritdoc cref="Inject(EnhancedInputAction, ActionValue)"/>
    [IgnoreMember]
    public void Inject(EnhancedInputAction action, bool value) => Injecting(action).InjectInput(action, value);

    /// <inheritdoc cref="Inject(EnhancedInputAction, ActionValue)"/>
    [IgnoreMember]
    public void Inject(EnhancedInputAction action, float value) => Injecting(action).InjectInput(action, value);

    /// <inheritdoc cref="Inject(EnhancedInputAction, ActionValue)"/>
    [IgnoreMember]
    public void Inject(EnhancedInputAction action, Vector2 value) => Injecting(action).InjectInput(action, value);

    /// <inheritdoc cref="Inject(EnhancedInputAction, ActionValue)"/>
    [IgnoreMember]
    public void Inject(EnhancedInputAction action, Vector3 value) => Injecting(action).InjectInput(action, value);

    /// <inheritdoc cref="Inject(EnhancedInputAction, ActionValue)"/>
    [IgnoreMember]
    public void Inject(EnhancedInputAction action, Vector4 value) => Injecting(action).InjectInput(action, value);

    /// <inheritdoc cref="Inject(EnhancedInputAction, ActionValue)"/>
    [IgnoreMember]
    public void Inject(EnhancedInputAction action, Quaternion value) => Injecting(action).InjectInput(action, value);

    // The shared continuous slot: one per action, which StopInjecting ends for everyone. Internal since alpha 6: replays and
    // tests use it; games own their continuous input through BeginInjection handles.
    /// <summary>Feeds a value to an action on every tick until <see cref="StopInjecting"/>.</summary>
    [IgnoreMember]
    internal void StartInjecting(EnhancedInputAction action, ActionValue value) => Injecting(action).StartInjecting(action, value);

    /// <inheritdoc cref="StartInjecting(EnhancedInputAction, ActionValue)"/>
    [IgnoreMember]
    internal void StartInjecting(EnhancedInputAction action, bool value) => Injecting(action).StartInjecting(action, Lanes.Of(value));

    /// <inheritdoc cref="StartInjecting(EnhancedInputAction, ActionValue)"/>
    [IgnoreMember]
    internal void StartInjecting(EnhancedInputAction action, float value) => Injecting(action).StartInjecting(action, Lanes.Of(value));

    /// <inheritdoc cref="StartInjecting(EnhancedInputAction, ActionValue)"/>
    [IgnoreMember]
    internal void StartInjecting(EnhancedInputAction action, Vector2 value) => Injecting(action).StartInjecting(action, Lanes.Of(value));

    /// <inheritdoc cref="StartInjecting(EnhancedInputAction, ActionValue)"/>
    [IgnoreMember]
    internal void StartInjecting(EnhancedInputAction action, Vector3 value) => Injecting(action).StartInjecting(action, value);

    /// <inheritdoc cref="StartInjecting(EnhancedInputAction, ActionValue)"/>
    [IgnoreMember]
    internal void StartInjecting(EnhancedInputAction action, Vector4 value) => Injecting(action).StartInjecting(action, value);

    /// <inheritdoc cref="StartInjecting(EnhancedInputAction, ActionValue)"/>
    [IgnoreMember]
    internal void StartInjecting(EnhancedInputAction action, Quaternion value) => Injecting(action).StartInjecting(action, value);

    /// <summary>
    /// Stops the continuous injection <see cref="StartInjecting(EnhancedInputAction, ActionValue)"/> started. Handles
    /// (<see cref="BeginInjection(EnhancedInputAction, ActionValue)"/>) go on injecting. A press that started this tick is
    /// still seen once.
    /// </summary>
    [IgnoreMember]
    internal void StopInjecting(EnhancedInputAction action) => Injecting(action).StopInjecting(action);

    /// <summary>
    /// Starts a continuous injection that the returned handle owns: the action gets <paramref name="value"/> on every
    /// tick until the handle is released or canceled, and <see cref="InjectionHandle.Update(ActionValue)"/> changes it.
    /// Each handle is its own contributor: several systems can feed one action, and one ending leaves the others' input
    /// alone. While a replay plays, the handle comes back inactive (live input is ignored).
    /// </summary>
    /// <remarks>A value with a number that is NaN or an infinity is refused with an error: the handle comes back inactive.</remarks>
    [IgnoreMember]
    [ScriptBind("begin_injection", Via = "ScriptBeginInjection")]
    public InjectionHandle BeginInjection(EnhancedInputAction action, ActionValue value) => Injecting(action).BeginInjection(action, value);

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, ActionValue)"/>
    /// <exception cref="ArgumentException">The action is a structured kind (other than an option) that numbers cannot make.</exception>
    [IgnoreMember]
    public InjectionHandle BeginInjection(EnhancedInputAction action, Vector4 value)
    {
        var runtime = Injecting(action);
        return runtime.BeginInjection(action, InjectionHandle.FromNumbers(action, value));
    }

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    [IgnoreMember]
    public InjectionHandle BeginInjection(EnhancedInputAction action, bool value) => BeginInjection(action, Lanes.Of(value));

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    [IgnoreMember]
    public InjectionHandle BeginInjection(EnhancedInputAction action, float value) => BeginInjection(action, Lanes.Of(value));

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    [IgnoreMember]
    public InjectionHandle BeginInjection(EnhancedInputAction action, Vector2 value) => BeginInjection(action, Lanes.Of(value));

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    [IgnoreMember]
    public InjectionHandle BeginInjection(EnhancedInputAction action, Vector3 value) => BeginInjection(action, Lanes.Of(value));

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    [IgnoreMember]
    public InjectionHandle BeginInjection(EnhancedInputAction action, Quaternion value) => BeginInjection(action, Lanes.Of(value));

    [IgnoreMember]
    private InputPlayer Injecting(EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return Changing();
    }

    /// <summary>Sets a named virtual control (an on-screen stick, a test), held until changed or canceled.</summary>
    /// <remarks>A number that is NaN or an infinity is refused with an error: the control is left as it was.</remarks>
    [IgnoreMember]
    [ScriptBind("set_virtual_control", Via = "ScriptSetVirtualControl")]
    public void SetVirtualControl(string name, Vector4 value) => Changing().SetVirtualControl(name, value);

    /// <inheritdoc cref="SetVirtualControl(string, Vector4)"/>
    [IgnoreMember]
    public void SetVirtualControl(string name, Vector3 value) => Changing().SetVirtualControl(name, value);

    /// <inheritdoc cref="SetVirtualControl(string, Vector4)"/>
    [IgnoreMember]
    public void SetVirtualControl(string name, Vector2 value) => Changing().SetVirtualControl(name, value);

    /// <inheritdoc cref="SetVirtualControl(string, Vector4)"/>
    [IgnoreMember]
    public void SetVirtualControl(string name, float value) => Changing().SetVirtualControl(name, value);

    /// <inheritdoc cref="SetVirtualControl(string, Vector4)"/>
    [IgnoreMember]
    public void SetVirtualControl(string name, Quaternion value) => Changing().SetVirtualControl(name, value);

    /// <summary>Adds to a virtual control for the current tick only, alongside its held value (a drag's delta).</summary>
    /// <remarks>A number that is NaN or an infinity is refused with an error: the control is left as it was.</remarks>
    [IgnoreMember]
    [ScriptBind("add_to_virtual_control", Via = "ScriptAddToVirtualControl")]
    public void AddToVirtualControl(string name, Vector4 delta) => Changing().AddToVirtualControl(name, delta);

    /// <inheritdoc cref="AddToVirtualControl(string, Vector4)"/>
    [IgnoreMember]
    public void AddToVirtualControl(string name, Vector3 delta) => Changing().AddToVirtualControl(name, delta);

    /// <inheritdoc cref="AddToVirtualControl(string, Vector4)"/>
    [IgnoreMember]
    public void AddToVirtualControl(string name, Vector2 delta) => Changing().AddToVirtualControl(name, delta);

    /// <summary>
    /// Cuts a virtual control off: what it held ends canceled with <paramref name="reason"/>, never released. Every handle
    /// holding it (<see cref="HoldVirtualControl(string, Vector4)"/>) ends too; to let one go, cancel its handle.
    /// </summary>
    [IgnoreMember]
    [UserChange]
    [ScriptBind("cancel_virtual_control", "cancel_virtual_control_with_reason")]
    public void CancelVirtualControl(string name, InputEndReason reason = InputEndReason.Cleared) => Changing().CancelVirtualControl(name, reason);

    /// <summary>
    /// Holds a named virtual control at <paramref name="value"/> through the returned handle, until it is released or
    /// canceled. Several handles (and <see cref="SetVirtualControl(string, Vector4)"/>) can hold one name: the control
    /// gives the strongest value, and one letting go does not release the others. While a replay plays, the handle comes
    /// back inactive (live input is ignored).
    /// </summary>
    /// <remarks>A value with a number that is NaN or an infinity is refused with an error: the handle comes back inactive.</remarks>
    [IgnoreMember]
    [ScriptBind("hold_virtual_control", Via = "ScriptHoldVirtualControl")]
    public VirtualControlHandle HoldVirtualControl(string name, Vector4 value) => Changing().HoldVirtualControl(name, value);

    /// <inheritdoc cref="HoldVirtualControl(string, Vector4)"/>
    [IgnoreMember]
    public VirtualControlHandle HoldVirtualControl(string name, float value) => HoldVirtualControl(name, Lanes.Of(value));

    /// <inheritdoc cref="HoldVirtualControl(string, Vector4)"/>
    [IgnoreMember]
    public VirtualControlHandle HoldVirtualControl(string name, Vector2 value) => HoldVirtualControl(name, Lanes.Of(value));

    /// <inheritdoc cref="HoldVirtualControl(string, Vector4)"/>
    [IgnoreMember]
    public VirtualControlHandle HoldVirtualControl(string name, Vector3 value) => HoldVirtualControl(name, Lanes.Of(value));

    /// <inheritdoc cref="HoldVirtualControl(string, Vector4)"/>
    [IgnoreMember]
    public VirtualControlHandle HoldVirtualControl(string name, Quaternion value) => HoldVirtualControl(name, Lanes.Of(value));

    /// <summary>Cuts off everything the user holds (raw input, injections, virtual controls): actions end canceled with <paramref name="reason"/>.</summary>
    [IgnoreMember]
    [UserChange]
    [ScriptBind("clear_input", "clear_input_with_reason")]
    public void ClearInput(InputEndReason reason = InputEndReason.Cleared) => Changing().ClearRawInput(reason);

    /// <summary>
    /// Turns one action off or on without touching contexts. A disabled action receives no input: held input ends
    /// canceled (<see cref="InputEndReason.Blocked"/>), and it stays idle until enabled.
    /// </summary>
    [IgnoreMember]
    [UserChange]
    public void SetActionEnabled(EnhancedInputAction action, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(action);
        Changing().SetActionEnabled(action, enabled);
    }

    /// <summary>Whether an action is enabled (false on a closed user).</summary>
    [IgnoreMember]
    public bool IsActionEnabled(EnhancedInputAction action) => Reading(action)?.IsActionEnabled(action) ?? false;
}
