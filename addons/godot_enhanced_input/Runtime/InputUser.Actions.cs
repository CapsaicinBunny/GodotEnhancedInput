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
    public bool IsTriggered(EnhancedInputAction action) => Reading(action)?.IsTriggered(action) ?? false;

    /// <summary>Whether the action's input is down now (its bindings' combined value is not zero), whatever its triggers do.</summary>
    public bool IsInputDown(EnhancedInputAction action) => Reading(action)?.IsInputDown(action) ?? false;

    /// <summary>True on the tick the action's input went down, whatever its triggers do. For the triggers' lifecycle read <see cref="WasStarted"/>.</summary>
    public bool WasPressed(EnhancedInputAction action) => Reading(action)?.WasPressed(action) ?? false;

    /// <summary>True on the tick the action's input was let go. Input taken away (a context removed, a device lost) is not a release.</summary>
    public bool WasReleased(EnhancedInputAction action) => Reading(action)?.WasReleased(action) ?? false;

    /// <summary>True on the tick the action started (left idle).</summary>
    public bool WasStarted(EnhancedInputAction action) => Reading(action)?.WasStarted(action) ?? false;

    /// <summary>True on the tick the action triggered.</summary>
    public bool WasTriggered(EnhancedInputAction action) => Reading(action)?.WasTriggered(action) ?? false;

    /// <summary>True on the tick the action completed (went idle after triggering).</summary>
    public bool WasCompleted(EnhancedInputAction action) => Reading(action)?.WasCompleted(action) ?? false;

    /// <summary>True on the tick the action was canceled or cut off.</summary>
    public bool WasCanceled(EnhancedInputAction action) => Reading(action)?.WasCanceled(action) ?? false;

    /// <summary>
    /// Whether the action became triggered within the last <paramref name="withinSeconds"/> of input time, or is triggered
    /// now, and that activation was not consumed by <see cref="TryConsumeBufferedTrigger"/>.
    /// </summary>
    public bool HasBufferedTrigger(EnhancedInputAction action, double withinSeconds = 0.0) => Reading(action)?.HasBufferedTrigger(action, withinSeconds) ?? false;

    /// <summary>
    /// Input buffering: true once for each activation of the action within the last <paramref name="withinSeconds"/>
    /// (or now) that was not consumed yet. The buffer belongs to the user, not to a loop: an activation consumed in
    /// physics is gone for process too. False on a closed user.
    /// </summary>
    public bool TryConsumeBufferedTrigger(EnhancedInputAction action, double withinSeconds = 0.0)
        => Reading(action) is { } runtime && IsOpen && runtime.TryConsumeBufferedTrigger(action, withinSeconds);

    /// <summary>The action's phase now.</summary>
    public TriggerPhase GetPhase(EnhancedInputAction action) => Reading(action)?.GetPhase(action) ?? TriggerPhase.Idle;

    /// <summary>The action's value now (the zero value of its kind when it has none).</summary>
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
    public T Read<T>(EnhancedInputAction action) => FactReads.Read<T>(action, ValueFacts(action));

    /// <summary>Like <see cref="Read{T}"/>, but never throws for a conversion: false when there is no usable value.</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    public bool TryRead<T>(EnhancedInputAction action, out T value) => ValueReads.TryConvert(action, ValueFacts(action), out value);

    /// <summary>
    /// Like <see cref="TryRead{T}(EnhancedInputAction, out T)"/>, also saying why there is no usable value: no state (a
    /// closed user, an action it has no state for), a value that is absent or present but not usable, or a type that does
    /// not fit. Never throws for a conversion; no allocation for value types.
    /// </summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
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
    public IReadOnlyList<TriggerProgress> GetTriggerProgress(EnhancedInputAction action)
    {
        var list = new List<TriggerProgress>();
        GetTriggerProgress(action, list);
        return list;
    }

    /// <summary>Adds the progress of the action's triggers to <paramref name="into"/> (see <see cref="GetTriggerProgress(EnhancedInputAction)"/>) and returns how many it added.</summary>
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

    /// <summary>The process loop's view: what happened between two rendered frames.</summary>
    public InputFrame Process => Live?.Frame(InputLoop.Process);

    /// <summary>The physics loop's view: what happened between two physics steps.</summary>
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
    public bool EmitActionSignals
    {
        get => Live?.Runtime?.EmitActionSignals ?? false;
        set => Changing().EmitActionSignals = value;
    }

    /// <summary>Every event of every action, after the subscriptions of its action.</summary>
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
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="events"/> is <see cref="ActionEvents.None"/> or holds a bit that is no event.</exception>
    /// <exception cref="ObjectDisposedException">The user is closing or closed.</exception>
    public ActionSubscription On(EnhancedInputAction action, ActionEvents events, Action<ActionEventArgs> callback)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(callback);
        var runtime = Changing();
        if (events == ActionEvents.None || (events & ~ActionEvents.All) != 0)
            throw new ArgumentOutOfRangeException(nameof(events), events, "Not a set of action events (Started, Ongoing, Triggered, Completed, Canceled).");
        return runtime.Bind(action, events, callback);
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
    public ActionSubscription OnTriggered(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Triggered, callback);

    /// <summary>Subscribes to the Started event with its arguments.</summary>
    public ActionSubscription OnStarted(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Started, callback);

    /// <summary>Subscribes to the Ongoing event with its arguments.</summary>
    public ActionSubscription OnOngoing(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Ongoing, callback);

    /// <summary>Subscribes to the Completed event with its arguments.</summary>
    public ActionSubscription OnCompleted(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Completed, callback);

    /// <summary>Subscribes to the Canceled event with its arguments.</summary>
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
    /// route). True when a running capture took it; false for no event. What it holds is the game's: the host's
    /// stuck-input check (<see cref="EnhancedInput.ReleaseStuckInput"/>) never lets it go, so feed the release too.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stage"/> is not an <see cref="IntakeStage"/>.</exception>
    /// <exception cref="ObjectDisposedException">The user is closing or closed.</exception>
    public bool Feed(InputEvent @event, IntakeStage stage = IntakeStage.Direct)
    {
        var runtime = Changing();
        if (!Enum.IsDefined(stage)) throw new ArgumentOutOfRangeException(nameof(stage), stage, "Not an intake stage (Direct, Early or Unhandled).");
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
    /// finite numbers.
    /// </summary>
    /// <exception cref="ArgumentException">A number of the value is NaN or an infinity, or plain numbers (any overload but
    /// this one) were given to a pose, ray, touch or pen action: nothing is injected.</exception>
    public void Inject(EnhancedInputAction action, ActionValue value) => Injecting(action).InjectInput(action, value);

    /// <inheritdoc cref="Inject(EnhancedInputAction, ActionValue)"/>
    public void Inject(EnhancedInputAction action, bool value) => InjectingNumbers(action).InjectInput(action, value);

    /// <inheritdoc cref="Inject(EnhancedInputAction, ActionValue)"/>
    public void Inject(EnhancedInputAction action, float value) => InjectingNumbers(action).InjectInput(action, value);

    /// <inheritdoc cref="Inject(EnhancedInputAction, ActionValue)"/>
    public void Inject(EnhancedInputAction action, Vector2 value) => InjectingNumbers(action).InjectInput(action, value);

    /// <inheritdoc cref="Inject(EnhancedInputAction, ActionValue)"/>
    public void Inject(EnhancedInputAction action, Vector3 value) => InjectingNumbers(action).InjectInput(action, value);

    /// <inheritdoc cref="Inject(EnhancedInputAction, ActionValue)"/>
    public void Inject(EnhancedInputAction action, Vector4 value) => InjectingNumbers(action).InjectInput(action, value);

    /// <inheritdoc cref="Inject(EnhancedInputAction, ActionValue)"/>
    public void Inject(EnhancedInputAction action, Quaternion value) => InjectingNumbers(action).InjectInput(action, value);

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
    /// <exception cref="ArgumentException">A number of the value is NaN or an infinity: nothing is injected.</exception>
    public InjectionHandle BeginInjection(EnhancedInputAction action, ActionValue value) => Injecting(action).BeginInjection(action, value);

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, ActionValue)"/>
    /// <exception cref="ArgumentException">The action is a structured kind (other than an option) that numbers cannot make, or a number is NaN or an infinity.</exception>
    public InjectionHandle BeginInjection(EnhancedInputAction action, Vector4 value)
    {
        var runtime = Injecting(action);
        return runtime.BeginInjection(action, InjectionHandle.FromNumbers(action, value));
    }

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    public InjectionHandle BeginInjection(EnhancedInputAction action, bool value) => BeginInjection(action, Lanes.Of(value));

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    public InjectionHandle BeginInjection(EnhancedInputAction action, float value) => BeginInjection(action, Lanes.Of(value));

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    public InjectionHandle BeginInjection(EnhancedInputAction action, Vector2 value) => BeginInjection(action, Lanes.Of(value));

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    public InjectionHandle BeginInjection(EnhancedInputAction action, Vector3 value) => BeginInjection(action, Lanes.Of(value));

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    public InjectionHandle BeginInjection(EnhancedInputAction action, Quaternion value) => BeginInjection(action, Lanes.Of(value));

    [IgnoreMember]
    private InputPlayer Injecting(EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return Changing();
    }

    // Plain numbers make no pose, ray, touch or pen sample: refused, as BeginInjection and GDScript's inject refuse them.
    [IgnoreMember]
    private InputPlayer InjectingNumbers(EnhancedInputAction action)
    {
        var runtime = Injecting(action);
        if (action.ValueKind != ActionValueKind.Enum && ValueFields.IsStructured(action.ValueKind))
            throw new ArgumentException($"{action} is a {action.ValueKind} action: plain numbers cannot make a {action.ValueKind} sample; give a whole ActionValue.", nameof(action));
        return runtime;
    }

    /// <summary>Sets a named virtual control (an on-screen stick, a test), held until changed or canceled.</summary>
    /// <exception cref="ArgumentException">A number of the value is NaN or an infinity: the control is left as it was.</exception>
    public void SetVirtualControl(string name, Vector4 value) => Changing().SetVirtualControl(name, value);

    /// <inheritdoc cref="SetVirtualControl(string, Vector4)"/>
    public void SetVirtualControl(string name, Vector3 value) => Changing().SetVirtualControl(name, value);

    /// <inheritdoc cref="SetVirtualControl(string, Vector4)"/>
    public void SetVirtualControl(string name, Vector2 value) => Changing().SetVirtualControl(name, value);

    /// <inheritdoc cref="SetVirtualControl(string, Vector4)"/>
    public void SetVirtualControl(string name, float value) => Changing().SetVirtualControl(name, value);

    /// <inheritdoc cref="SetVirtualControl(string, Vector4)"/>
    public void SetVirtualControl(string name, Quaternion value) => Changing().SetVirtualControl(name, value);

    /// <summary>Adds to a virtual control for the current tick only, alongside its held value (a drag's delta).</summary>
    /// <exception cref="ArgumentException">A number of the value is NaN or an infinity: the control is left as it was.</exception>
    public void AddToVirtualControl(string name, Vector4 delta) => Changing().AddToVirtualControl(name, delta);

    /// <inheritdoc cref="AddToVirtualControl(string, Vector4)"/>
    public void AddToVirtualControl(string name, Vector3 delta) => Changing().AddToVirtualControl(name, delta);

    /// <inheritdoc cref="AddToVirtualControl(string, Vector4)"/>
    public void AddToVirtualControl(string name, Vector2 delta) => Changing().AddToVirtualControl(name, delta);

    /// <summary>
    /// Cuts a virtual control off: what it held ends canceled with <paramref name="reason"/>, never released. Every handle
    /// holding it (<see cref="HoldVirtualControl(string, Vector4)"/>) ends too; to let one go, cancel its handle.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="reason"/> is not an <see cref="InputEndReason"/>.</exception>
    /// <exception cref="ObjectDisposedException">The user is closing or closed.</exception>
    public void CancelVirtualControl(string name, InputEndReason reason = InputEndReason.Cleared) => Changing().CancelVirtualControl(name, Defined(reason));

    /// <summary>
    /// Holds a named virtual control at <paramref name="value"/> through the returned handle, until it is released or
    /// canceled. Several handles (and <see cref="SetVirtualControl(string, Vector4)"/>) can hold one name: the control
    /// gives the strongest value, and one letting go does not release the others. While a replay plays, the handle comes
    /// back inactive (live input is ignored).
    /// </summary>
    /// <exception cref="ArgumentException">A number of the value is NaN or an infinity: the control is left as it was.</exception>
    public VirtualControlHandle HoldVirtualControl(string name, Vector4 value) => Changing().HoldVirtualControl(name, value);

    /// <inheritdoc cref="HoldVirtualControl(string, Vector4)"/>
    public VirtualControlHandle HoldVirtualControl(string name, float value) => HoldVirtualControl(name, Lanes.Of(value));

    /// <inheritdoc cref="HoldVirtualControl(string, Vector4)"/>
    public VirtualControlHandle HoldVirtualControl(string name, Vector2 value) => HoldVirtualControl(name, Lanes.Of(value));

    /// <inheritdoc cref="HoldVirtualControl(string, Vector4)"/>
    public VirtualControlHandle HoldVirtualControl(string name, Vector3 value) => HoldVirtualControl(name, Lanes.Of(value));

    /// <inheritdoc cref="HoldVirtualControl(string, Vector4)"/>
    public VirtualControlHandle HoldVirtualControl(string name, Quaternion value) => HoldVirtualControl(name, Lanes.Of(value));

    /// <summary>Cuts off everything the user holds (raw input, injections, virtual controls): actions end canceled with <paramref name="reason"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="reason"/> is not an <see cref="InputEndReason"/>.</exception>
    /// <exception cref="ObjectDisposedException">The user is closing or closed.</exception>
    public void ClearInput(InputEndReason reason = InputEndReason.Cleared) => Changing().ClearRawInput(Defined(reason));

    [IgnoreMember]

    private static InputEndReason Defined(InputEndReason reason)
        => Enum.IsDefined(reason) ? reason : throw new ArgumentOutOfRangeException(nameof(reason), reason, "Not an end reason.");

    /// <summary>
    /// Turns one action off or on without touching contexts. A disabled action receives no input: held input ends
    /// canceled (<see cref="InputEndReason.Blocked"/>), and it stays idle until enabled.
    /// </summary>
    public void SetActionEnabled(EnhancedInputAction action, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(action);
        Changing().SetActionEnabled(action, enabled);
    }

    /// <summary>Whether an action is enabled (false on a closed user).</summary>
    public bool IsActionEnabled(EnhancedInputAction action) => Reading(action)?.IsActionEnabled(action) ?? false;
}
