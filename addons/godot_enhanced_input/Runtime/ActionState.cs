using Godot;
using System.Globalization;

namespace GodotEnhancedInput;

/// <summary>
/// One action's state for one user, updated every tick: value, phase, the events of the last tick,
/// and timings.
/// </summary>
internal sealed class ActionState
{
    internal ActionState(EnhancedInputAction action)
    {
        Action = action;
        _facts.Exists = true;
        _facts.LastTriggeredTime = double.NegativeInfinity;
        _facts.Kind = action?.ValueKind ?? ActionValueKind.Digital;
        _structured = ValueFields.IsStructured(_facts.Kind);
        if (_structured) _samples = new StructuredValues(_facts.Kind);
    }

    /// <summary>The action this state belongs to.</summary>
    public EnhancedInputAction Action { get; }

    /// <summary>
    /// The action's value: the combined value of the bindings that fire this tick (bindings without
    /// triggers, and bindings whose triggers are triggered), after the action's modifiers. Bindings
    /// held back by their triggers (a hold not reached, a chord missing, a threshold not met) do not
    /// add to it.
    /// </summary>
    public ActionValue Value => _structured ? _samples.Value : new ActionValue(_facts.Kind, _facts.NumericValue);

    // Storage: numeric actions keep only their kind and numbers (the tick never builds or copies a whole
    // ActionValue for them); structured actions keep their whole samples. Readers get an ActionValue either way.
    private ActionStateFacts _facts;
    internal ref readonly ActionStateFacts FrameFacts => ref _facts;
    private bool _structured;
    internal bool HasStructuredValue => _structured;
    private Vector4 _rawRaw, _inputRaw;
    private StructuredValues _samples;

    private sealed class StructuredValues(ActionValueKind kind)
    {
        public ActionValue Value = ActionValue.Zero(kind);
        public ActionValue Raw = ActionValue.Zero(kind);
        public ActionValue Input = ActionValue.Zero(kind);
    }

    /// <summary>The value's primary lane, read without building an <see cref="ActionValue"/>.</summary>
    internal Vector4 ValueRaw => _structured ? _samples.Value.Raw : _facts.NumericValue;

    /// <summary>The raw value's primary lane.</summary>
    internal Vector4 RawValueRaw => _structured ? _samples.Raw.Raw : _rawRaw;

    /// <summary>The input value's primary lane.</summary>
    internal Vector4 InputValueRaw => _structured ? _samples.Input.Raw : _inputRaw;

    /// <summary>Whether the stored value has the same numbers, flags and phase as <paramref name="other"/>.</summary>
    internal bool ValueContentEquals(in ActionValue other)
        => _structured ? _samples.Value.ContentEquals(other)
            : other.Kind == _facts.Kind && other.Raw == _facts.NumericValue && other.Flags == ActionValueFlags.None && other.Phase == ContactPhase.None
              && other.Lane1 == Vector4.Zero && other.Lane2 == Vector4.Zero && other.Lane3 == Vector4.Zero;

    /// <summary>
    /// The combined value of every evaluated binding (after binding modifiers, before the action's
    /// modifiers), whether or not its triggers fire — e.g. how far an analog trigger is pulled before it
    /// reaches the threshold, or the progress of a charge. Suppressed bindings are not included.
    /// </summary>
    public ActionValue RawValue => _structured ? _samples.Raw : new ActionValue(_facts.Kind, _rawRaw);

    /// <summary>
    /// The untouched input: the evaluated bindings' source values combined before any modifier, trigger
    /// or action processing (shaped to the action's kind). Read it for raw sensor or stick values next to
    /// the processed <see cref="Value"/>.
    /// </summary>
    public ActionValue InputValue
    {
        get => _structured ? _samples.Input : new ActionValue(_facts.Kind, _inputRaw);
        internal set
        {
            if (ValueFields.IsStructured(value.Kind)) (_samples ??= new StructuredValues(_facts.Kind)).Input = value;
            else _inputRaw = value.Raw;
        }
    }

    /// <summary>Sets a numeric action's input value (its numbers only).</summary>
    internal void SetInputRaw(Vector4 raw) => _inputRaw = raw;

    /// <summary>The phase this tick.</summary>
    public TriggerPhase Phase { get => _facts.Phase; private set => _facts.Phase = value; }

    /// <summary>The phase the tick before.</summary>
    public TriggerPhase PreviousPhase { get => _facts.PreviousPhase; private set => _facts.PreviousPhase = value; }

    /// <summary>
    /// The events raised during the last tick. When several changes arrived in one frame (a press and its
    /// release), the tick evaluates them in order and this holds all their events (Started, Triggered,
    /// Completed…); callbacks receive them one by one.
    /// </summary>
    public ActionEvents Events { get; private set; }

    /// <summary>The events of the latest evaluation step only.</summary>
    public ActionEvents StepEvents { get; private set; }

    /// <summary>
    /// Whether the action's input is down: its bindings combined after their own modifiers (and injected input) are
    /// non-zero, whatever its triggers do. See <see cref="InputEdges"/>.
    /// </summary>
    public bool IsInputDown { get => _facts.IsInputDown; private set => _facts.IsInputDown = value; }

    /// <summary>
    /// The input edges of the last tick: <see cref="GodotEnhancedInput.InputEdges.Pressed"/> when the input went down,
    /// <see cref="GodotEnhancedInput.InputEdges.Released"/> when it was let go (both when a press and its release came
    /// in one frame). Unlike <see cref="Events"/>, which follow the triggers (a Pressed trigger completes while the
    /// key is still held), these follow the input itself. Input taken away (a cut) is not let go, and input given back
    /// held all along (a claim above let go, a blocking context removed) is not pressed.
    /// </summary>
    public InputEdges InputEdges { get; private set; }

    /// <summary>
    /// Why the action last went idle: <see cref="InputEndReason.Released"/> for a genuine release, or the
    /// reason it was cut off (device lost, focus lost, context removed…). Cut-off actions raise
    /// <see cref="ActionEvents.Canceled"/>, never <see cref="ActionEvents.Completed"/>, and release-based
    /// triggers do not fire for them.
    /// </summary>
    public InputEndReason EndReason { get => _facts.EndReason; private set => _facts.EndReason = value; }

    /// <summary>
    /// Seconds since the action started (left idle), including the tick it started on. Kept on the
    /// tick it completes or cancels; zero while idle afterwards.
    /// </summary>
    public double ElapsedSeconds { get => _facts.ElapsedSeconds; private set => _facts.ElapsedSeconds = value; }

    /// <summary>Seconds spent triggered since the action started. Same lifetime as <see cref="ElapsedSeconds"/>.</summary>
    public double TriggeredSeconds { get => _facts.TriggeredSeconds; private set => _facts.TriggeredSeconds = value; }

    /// <summary>The user tick on which this state was last evaluated.</summary>
    public ulong LastTick
    {
        get => SettledClock == null ? _lastTick : System.Math.Max(_lastTick, SettledClock.Tick);
        internal set { _lastTick = value; SettledClock = null; }
    }

    private ulong _lastTick;
    internal SettledEvaluationClock SettledClock;

    internal void StopSharingEvaluationClock()
    {
        if (SettledClock == null) return;
        _lastTick = LastTick;
        SettledClock = null;
    }

    /// <summary>True when the phase is <see cref="TriggerPhase.Triggered"/>.</summary>
    public bool IsTriggered => Phase == TriggerPhase.Triggered;

    /// <summary>True when the phase is not idle or something was raised this tick (so it still needs ticking).</summary>
    internal bool IsActive => Phase != TriggerPhase.Idle || StepEvents != ActionEvents.None;

    // Evaluation bookkeeping (owned by InputPlayer).
    internal ulong ResolvedTick;
    internal ulong StepId;
    internal bool HadBindings;

    // Every binding of the action was hidden (blocked, consumed, paused, the action disabled), so its own trigger
    // memories were reset: when it is evaluated again they start as a resumed binding's do (InputPlayer.PrimeResumed).
    internal bool TriggersHidden;

    /// <summary>
    /// Set while the action's own stages are cut for their nesting: when they run again, its triggers are primed as
    /// held when its input is held, so mending the graph is not a fresh press.
    /// </summary>
    internal bool StagesCut;
    internal double EvalTime;            // seconds into the current tick of the last evaluation
    internal ulong EvalTick;
    internal ActionEvents FrameDispatched;
    internal ulong FrameDispatchTick;
    internal ulong FrameCollectTick;
    internal FrameData.PublishedFacts ProcessFacts, PhysicsFacts;

    internal void InvalidatePublishedFacts()
    {
        if (ProcessFacts != null) ProcessFacts.CapturedSettled = false;
        if (PhysicsFacts != null) PhysicsFacts.CapturedSettled = false;
    }
    internal ActionValue LastDispatchedValue;
    internal ActionBinding PassBinding;
    internal EnhancedInputMappingContext PassContext;
    internal SourceKey[] PassKeys;
    internal ActionValue PassValue;
    internal SourceKey[] SourceKeys;

    /// <summary>
    /// The binding the action's input came from at its last evaluation: the strongest one that fired (else
    /// the strongest evaluated). Null for input injected from code or when nothing was bound.
    /// </summary>
    public ActionBinding SourceBinding { get; internal set; }

    /// <summary>
    /// The context <see cref="SourceBinding"/> was read in. A binding resource may sit in several contexts, and a layout
    /// overrides it in each on its own, so pass this with the binding to the user's <c>GetEffective…</c> lookups.
    /// </summary>
    public EnhancedInputMappingContext SourceContext { get; internal set; }

    /// <summary>
    /// True while one of the action's bindings reads a tracked quantity that has a value — an XR pose, a
    /// tracked position, a gaze — even at the origin or the identity rotation. Such an action counts as
    /// input (triggered, without triggers of its own) for as long as it is tracked. For a structured action, only
    /// its owner counts: another binding still tracked does not hide the owner's tracking loss.
    /// </summary>
    public bool IsTracked { get => _facts.IsTracked; internal set => _facts.IsTracked = value; }

    /// <summary>When the action's value last changed, in seconds on the user's clock.</summary>
    public double LastChangeTime { get => _facts.LastChangeTime; internal set => _facts.LastChangeTime = value; }

    /// <summary>
    /// How many times the action has become triggered (entered <see cref="TriggerPhase.Triggered"/> from
    /// another phase, or taken a new press while it stays triggered: a <see cref="BufferTrigger"/> restarting its window).
    /// Each is one activation; <see cref="InputUser.TryConsumeBufferedTrigger"/> uses each once.
    /// </summary>
    public ulong TriggerCount { get => _facts.ActivationCount; internal set => _facts.ActivationCount = value; }

    /// <summary>
    /// When the action's last activation (<see cref="TriggerCount"/>) came, in the user's input time
    /// (<see cref="InputUserDiagnostics.InputTime"/>); negative infinity if it never was.
    /// </summary>
    public double LastTriggeredTime { get => _facts.LastTriggeredTime; internal set => _facts.LastTriggeredTime = value; }

    // Structured kinds: the binding whose sample is the action's value (kept while that sample is present, so a
    // contact or pose never changes hands half-way and its final Ended or Canceled sample is delivered).
    internal ActionBinding Owner;

    /// <summary>
    /// The binding set with <see cref="InputUserOwnership.SelectBinding"/>: the owner of an action whose ownership is
    /// <see cref="BindingOwnership.Explicit"/> (null: none). Kept until changed, across contexts and resets.
    /// </summary>
    public ActionBinding ExplicitOwner { get; internal set; }

    /// <summary>
    /// The owner set for an <see cref="BindingOwnership.Explicit"/> action is its injected input
    /// (<see cref="InputUserOwnership.SelectInjection"/>) rather than a binding.
    /// </summary>
    public bool ExplicitOwnerIsInjection { get => _facts.ExplicitOwnerIsInjection; internal set => _facts.ExplicitOwnerIsInjection = value; }

    /// <summary>A user's explicit owner, by address (context and binding id): set through <see cref="InputUserOwnership"/>.</summary>
    internal BindingAddress ExplicitOwnerAddress { get => _facts.ExplicitOwnerAddress; set => _facts.ExplicitOwnerAddress = value; }

    // The injected input gave the value last time and owns the action (structured kinds).
    internal bool OwnerIsInjection;

    // Injected input reached the action at its last evaluation (its end, when it was the only input, is a release).
    internal bool Injected;

    // The step (plus one) the injected input became actuated, 0 while it is not (BindingOwnership.Latest).
    internal ulong InjectionActuatedSince;

    // Enum actions: the option currently selected or kept (−1: none yet).
    internal int EnumIndex = -1;

    // The action's structured value as its own triggers see it (created on first use).
    internal SampleBox Box;

    // The activation (TriggerCount) last used by TryConsumeBufferedTrigger.
    internal ulong ConsumedActivation;

    // A trigger took a new press while the action stays triggered (a BufferTrigger restarting its window): counted as a
    // new activation when the action is advanced (InputPlayer.AfterAdvance), forgotten after it.
    internal bool Rearmed;

    // The player tick the action last became triggered on (a one-shot of this frame stays triggered to its end).
    internal ulong TriggeredTick;

    // The player tick a one-shot was held over to the frame end although its triggers had let go of it
    // (InputPlayer.LatchToFrameEnd): its triggers firing again in that frame are a new activation, not the held-over one.
    internal ulong HeldOverTick;

    // This step's Triggered is a new activation of an action that stayed triggered through a hold-over: raised at once,
    // like a phase change, not as a steady event of a held action.
    internal bool StepReactivated;

    // Set by the player just before an evaluation advances the action: its input is down again only because a binding
    // hidden from it (claimed above, blocked, paused) was shown again with that input held all along. Not a press.
    internal bool ResumedHeld;
    internal bool ToggleOn;
    internal bool TogglePressed;
    internal Vector4 ToggleValue;
    internal bool Resolving;
    internal ModifierMemory[] ModifierMemories = System.Array.Empty<ModifierMemory>();
    internal TriggerMemory[] TriggerMemories = System.Array.Empty<TriggerMemory>();
    internal object ModifierList, TriggerList;   // the lists the memories belong to (a layout may swap them)
    internal InputModifier[] ModifierEntries;     // what each memory belongs to, by position (see InputPlayer.KeepActionMemories)
    internal InputTrigger[] TriggerEntries;
    internal int StackPlan = -1;                  // the plan compile the entries were last compared at

    // The action as a signal argument, made once. It holds a native reference to the action, which the player lets
    // go of when it is freed (ReleaseSignalArg), not the .NET finalizer (#169).
    internal Variant SignalArg;
    internal bool SignalArgReady;

    /// <summary>
    /// Releases the cached signal argument now, on the calling thread: its native reference to the action goes, and the
    /// action itself is left as it is. Safe to call again; the next emission would make the argument anew.
    /// </summary>
    internal void ReleaseSignalArg()
    {
        if (!SignalArgReady) return;
        SignalArgReady = false;
        var arg = SignalArg;
        SignalArg = default;
        arg.Dispose();
    }

    /// <summary>
    /// Moves to the next phase and works out the events of the transition:
    /// Idle→Ongoing: Started+Ongoing · Idle→Triggered: Started+Triggered · Ongoing→Ongoing: Ongoing ·
    /// Ongoing→Triggered: Triggered · Triggered→Triggered: Triggered · Triggered→Ongoing: Ongoing ·
    /// Ongoing→Idle: Canceled · Triggered→Idle: Completed · Idle→Idle: nothing.
    /// </summary>
    internal void Advance(TriggerPhase next, in ActionValue value, double delta) => Advance(next, value, delta, value);

    internal void Advance(TriggerPhase next, in ActionValue value, double delta, in ActionValue rawValue) => Advance(next, value, delta, rawValue, 0, null);

    internal void Advance(TriggerPhase next, in ActionValue value, double delta, in ActionValue rawValue, ulong tick, InputEndReason? cut)
    {
        _facts.Kind = value.Kind;
        _structured = ValueFields.IsStructured(_facts.Kind);
        if (_structured)
        {
            var samples = _samples ??= new StructuredValues(_facts.Kind);
            samples.Value = value;
            samples.Raw = rawValue;
        }
        else
        {
            _samples = null;
            _facts.NumericValue = value.Raw;
            _rawRaw = rawValue.Raw;
        }
        AdvancePhase(next, delta, tick, cut);
    }

    /// <summary>Advances a numeric action: its kind and numbers only.</summary>
    internal void Advance(TriggerPhase next, ActionValueKind kind, Vector4 value, double delta, Vector4 rawValue, ulong tick, InputEndReason? cut)
    {
        _facts.Kind = kind;
        _structured = false;
        _samples = null;
        _facts.NumericValue = value;
        _rawRaw = rawValue;
        AdvancePhase(next, delta, tick, cut);
    }

    /// <summary>
    /// Why the action's input was taken away in the latest evaluation step (a context removed, a device lost, a control
    /// scheme change…), or null when it was not. A value that drops to nothing with a cut is not a release.
    /// </summary>
    public InputEndReason? InputCut { get; private set; }

    private void AdvancePhase(TriggerPhase next, double delta, ulong tick, InputEndReason? cut)
    {
        InputCut = cut;
        StepReactivated = false;
        bool resumedHeld = ResumedHeld;
        ResumedHeld = false;
        var previous = _facts.Phase;
        _facts.PreviousPhase = previous;
        _facts.Phase = next;

        var events = ActionEvents.None;
        if (next == TriggerPhase.Idle)
        {
            if (previous != TriggerPhase.Idle) _facts.EndReason = cut ?? InputEndReason.Released;
            if (previous == TriggerPhase.Triggered) events = cut.HasValue ? ActionEvents.Canceled : ActionEvents.Completed;
            else if (previous == TriggerPhase.Ongoing) events = ActionEvents.Canceled;
            else
            {
                _facts.ElapsedSeconds = 0;
                _facts.TriggeredSeconds = 0;
            }
        }
        else
        {
            if (previous == TriggerPhase.Idle)
            {
                events |= ActionEvents.Started;
                _facts.ElapsedSeconds = 0;
                _facts.TriggeredSeconds = 0;
            }

            _facts.ElapsedSeconds += delta;
            if (next == TriggerPhase.Triggered)
            {
                events |= ActionEvents.Triggered;
                _facts.TriggeredSeconds += delta;
            }
            else
            {
                events |= ActionEvents.Ongoing;
            }
        }

        StepEvents = events;
        bool sameTick = tick != 0 && LastTick == tick;
        if (!sameTick) Events = events;
        else Events |= events;

        // The input's own edges: down while the bindings' combined value is non-zero; taken away is not let go.
        bool down = _structured ? _samples.Raw.IsActuated : !ActionValue.IsZeroOf(_facts.Kind, _rawRaw);
        var edges = InputEdges.None;
        if (down && !_facts.IsInputDown && !resumedHeld) edges = InputEdges.Pressed;   // given back held all along is not pressed
        else if (!down && _facts.IsInputDown && !cut.HasValue) edges = InputEdges.Released;
        _facts.IsInputDown = down;
        if (!sameTick)
        {
            InputEdges = edges;
            TickPresses = TickReleases = 0;
        }
        else InputEdges |= edges;
        if (edges == InputEdges.Pressed) TickPresses++;
        else if (edges == InputEdges.Released) TickReleases++;
    }

    // Counts and the ordered log of the latest tick (api-proposal.md §2.5): edges counted as the input goes down or up,
    // events logged as they are dispatched (LogTick says which tick the log is of). Read through ActionSnapshot.
    internal int TickPresses, TickReleases;
    internal System.Collections.Generic.List<ActionEventRecord> TickLog { get; private set; }
    internal ulong LogTick;

    internal void Log(ulong tick, in ActionEventRecord record)
    {
        if (LogTick != tick)
        {
            TickLog?.Clear();
            LogTick = tick;
        }
        (TickLog ??= new()).Add(record);
    }

    /// <summary>This evaluation only carried an earlier state to the frame's end: it raises no new events.</summary>
    internal void HoldOver() => StepEvents = ActionEvents.None;

    /// <summary>Back to idle without raising anything (used when a user is reset).</summary>
    internal void Reset()
    {
        InvalidatePublishedFacts();
        _facts.Phase = TriggerPhase.Idle;
        _facts.PreviousPhase = TriggerPhase.Idle;
        Events = ActionEvents.None;
        StepEvents = ActionEvents.None;
        _facts.IsInputDown = false;
        InputEdges = InputEdges.None;
        TickPresses = TickReleases = 0;
        TickLog?.Clear();
        _facts.ElapsedSeconds = 0;
        _facts.TriggeredSeconds = 0;
        _facts.Kind = Action?.ValueKind ?? ActionValueKind.Digital;
        _structured = ValueFields.IsStructured(_facts.Kind);
        _samples = _structured ? new StructuredValues(_facts.Kind) : null;
        _facts.NumericValue = _rawRaw = _inputRaw = Vector4.Zero;
        ConsumedActivation = TriggerCount;   // nothing from before the reset can be consumed
        Injected = false;
        TriggersHidden = false;
        StagesCut = false;
        ResetMemories(full: true);
    }

    /// <summary>
    /// Forgets the action-level modifier and trigger memories (when the action loses all its input). An idle one-shot
    /// that fired stays spent (<see cref="TriggerMemory.Spent"/>) unless <paramref name="full"/>.
    /// </summary>
    internal void ResetMemories(bool full = false)
    {
        foreach (var m in ModifierMemories) m?.Reset();
        foreach (var m in TriggerMemories)
        {
            if (full) m?.Reset();
            else m?.ResetKeepingSpent();
        }
    }

    /// <inheritdoc/>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Action}: {Phase} {Value} [{Events}] {ElapsedSeconds:0.###}s/{TriggeredSeconds:0.###}s");
}

/// <summary>
/// An action's value together with whether it means anything right now: for tracked input (XR poses,
/// positions, gaze) the identity rotation or the origin is a real reading while <see cref="IsTracked"/>,
/// and "no reading" when it is not.
/// </summary>
public readonly struct InputSample
{
    /// <summary>Creates a sample.</summary>
    public InputSample(ActionValue value, bool isTracked, bool isValid, double timestamp)
    {
        Value = value;
        IsTracked = isTracked;
        IsValid = isValid;
        Timestamp = timestamp;
    }

    /// <summary>The action's value.</summary>
    public ActionValue Value { get; }

    /// <summary>True while a tracked quantity the action reads has a value.</summary>
    public bool IsTracked { get; }

    /// <summary>True when the value is a real reading: tracked, or non-zero input.</summary>
    public bool IsValid { get; }

    /// <summary>When the value last changed, in seconds on the user's clock.</summary>
    public double Timestamp { get; }

    /// <inheritdoc/>
    public override string ToString() => IsValid ? string.Create(CultureInfo.InvariantCulture, $"{Value}{(IsTracked ? " (tracked)" : "")} @ {Timestamp:0.###}s") : "no reading";
}

/// <summary>
/// Where an action's input came from: the binding with its context, the exact channel, the device,
/// and whether the event is one binding's own input (pass-through). Empty for input injected from code.
/// </summary>
public readonly struct InputProvenance
{
    internal InputProvenance(ActionBinding binding, EnhancedInputMappingContext context, SourceKey? source, InputDeviceInfo device, bool passThrough)
    {
        Binding = binding;
        Context = context;
        Source = source;
        Device = device;
        DeviceId = device?.Id ?? string.Empty;
        _bindingId = binding?.Id;
        PassThrough = passThrough;
    }

    /// <summary>The binding resource the input came from, or null.</summary>
    public ActionBinding Binding { get; }

    /// <summary>The context that binding was read in, or null.</summary>
    public EnhancedInputMappingContext Context { get; }

    /// <summary>The binding's address (context and binding id); empty for injected input.</summary>
    public BindingAddress Address => Context != null && !string.IsNullOrEmpty(_bindingId) ? new BindingAddress(Context, _bindingId) : default;

    private readonly string _bindingId;

    /// <summary>The exact channel (key, button, axis with its device or finger), when known.</summary>
    public SourceKey? Source { get; }

    /// <summary>
    /// The device the input came from, when known, as it was resolved when the provenance was taken: a later reconnect
    /// that reuses the device's index never changes it. This is the registry's live record: its connection state can change.
    /// </summary>
    public InputDeviceInfo Device { get; }

    /// <summary>The device's stable identity (<see cref="InputDeviceInfo.Id"/>) when the provenance was taken; empty when unknown.</summary>
    public string DeviceId { get; }

    /// <summary>The event is one binding's own input (pass-through): its value is that binding's.</summary>
    public bool PassThrough { get; }
}

/// <summary>Passed to action callbacks: one event of one action.</summary>
public readonly struct ActionEventArgs
{
    internal ActionEventArgs(InputPlayer player, EnhancedInputAction action, ActionEvents @event, ActionState state)
        : this(player, null, action, @event, state, default, state?.LastChangeTime ?? 0) { }

    internal ActionEventArgs(InputPlayer player, InputUser user, EnhancedInputAction action, ActionEvents @event, ActionState state, InputProvenance origin, double timestamp)
    {
        Player = player;
        User = user;
        Action = action;
        Event = @event;
        Value = origin.PassThrough ? state.PassValue : state.Value;
        Phase = state.Phase;
        ElapsedSeconds = state.ElapsedSeconds;
        TriggeredSeconds = state.TriggeredSeconds;
        Binding = origin.Binding;
        BindingAddress = origin.Address;
        Source = origin.Source;
        Device = origin.Device;
        Timestamp = timestamp;
        EndReason = @event is ActionEvents.Completed or ActionEvents.Canceled ? state.EndReason : null;
    }

    /// <summary>
    /// The binding the input came from: the strongest one that fired (for a pass-through action, the one
    /// whose input changed). Null for input injected from code.
    /// </summary>
    public ActionBinding Binding { get; }

    /// <summary>The binding's address: its context and id (empty for input injected from code).</summary>
    public BindingAddress BindingAddress { get; }

    /// <summary>The exact channel the input came from (key, button, axis with its device or finger), when known.</summary>
    public SourceKey? Source { get; }

    /// <summary>The device the input came from (a pad, the keyboard and mouse, touch, a backend device), when known.</summary>
    public InputDeviceInfo Device { get; }

    /// <summary>When it happened, in seconds on the user's clock (within the frame, by arrival time).</summary>
    public double Timestamp { get; }

    /// <summary>For <see cref="ActionEvents.Completed"/> and <see cref="ActionEvents.Canceled"/>: why the action ended.</summary>
    public InputEndReason? EndReason { get; }

    /// <summary>The user the event belongs to (null only for an internal runtime's event).</summary>
    public InputUser User { get; }

    internal InputPlayer Player { get; }

    /// <summary>The action.</summary>
    public EnhancedInputAction Action { get; }

    /// <summary>Exactly one event flag.</summary>
    public ActionEvents Event { get; }

    /// <summary>The action's value this tick.</summary>
    public ActionValue Value { get; }

    /// <summary>The action's phase this tick.</summary>
    public TriggerPhase Phase { get; }

    /// <summary>See <see cref="ActionSnapshot.ElapsedSeconds"/>.</summary>
    public double ElapsedSeconds { get; }

    /// <summary>See <see cref="ActionSnapshot.TriggeredSeconds"/>.</summary>
    public double TriggeredSeconds { get; }
}

internal sealed class SettledEvaluationClock
{
    public ulong Tick;
}
