using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Per-binding, per-player memory a trigger may keep between ticks. Trigger resources are shared,
/// so timers and counters belong here, never in the resource.
/// </summary>
/// <remarks>
/// The extension contract: a trigger of your own keeps its state in one class of its own, read with
/// <see cref="GetCustom{T}"/> (or <see cref="TryGetCustom{T}"/>), and reads <see cref="LastPhase"/>. The scratch storage
/// the built-in triggers use is internal: it can change between versions without breaking a custom trigger.
/// </remarks>
public sealed class TriggerMemory
{
    /// <summary>A general-purpose timer in seconds.</summary>
    internal double Timer;

    /// <summary>A second general-purpose timer in seconds.</summary>
    internal double Timer2;

    /// <summary>A general-purpose counter.</summary>
    internal int Count;

    /// <summary>A general-purpose flag.</summary>
    internal bool Flag;

    /// <summary>
    /// A one-shot that fired in this pause of input (<see cref="IdleTrigger"/>): kept when the binding is hidden or cut
    /// off and its memory starts over (<see cref="ResetKeepingSpent"/>), so it does not fire again before new input.
    /// </summary>
    internal bool Spent;

    /// <summary>Whether the value was actuated last tick (kept up to date by <see cref="InputTrigger.Evaluate"/>).</summary>
    internal bool WasActuated;

    /// <summary>The phase this trigger reported last tick.</summary>
    public TriggerPhase LastPhase { get; internal set; }

    /// <summary>A value remembered from an earlier tick (e.g. the previous value).</summary>
    internal Vector3 PreviousValue;

    /// <summary>A four-component value remembered from an earlier tick.</summary>
    internal Vector4 PreviousValue4;

    /// <summary>The custom state (<see cref="GetCustom{T}"/>).</summary>
    internal object Custom;

    /// <summary>
    /// This memory's custom state as a <typeparamref name="T"/>, created the first time (and again after a
    /// <see cref="Reset"/>, which drops it). Keep a trigger's own state in one class and read it with this, as a
    /// modifier does with <see cref="ModifierMemory.GetCustom{T}"/>.
    /// </summary>
    /// <remarks>
    /// Custom state of another type is replaced: one trigger owns its memory. A dropped or replaced state is
    /// not disposed; hold nothing in it that needs releasing.
    /// </remarks>
    public T GetCustom<T>() where T : class, new() => CustomSlot.Get<T>(ref Custom);

    /// <summary>This memory's custom state if it is a <typeparamref name="T"/> (false before the first <see cref="GetCustom{T}"/> and after a reset).</summary>
    public bool TryGetCustom<T>(out T state) where T : class => CustomSlot.TryGet(Custom, out state);

    /// <summary>A whole structured value remembered from an earlier tick (fields, flags and phase).</summary>
    internal ActionValue PreviousSample;

    /// <summary>Whether <see cref="PreviousSample"/> has been set.</summary>
    internal bool HasPreviousSample;

    // A copy of another memory, its custom state shared by reference (progress reads one: see InputPlayer.Progress).
    internal void CopyFrom(TriggerMemory other)
    {
        PreviousSample = other.PreviousSample;
        HasPreviousSample = other.HasPreviousSample;
        Timer = other.Timer;
        Timer2 = other.Timer2;
        Count = other.Count;
        Flag = other.Flag;
        Spent = other.Spent;
        WasActuated = other.WasActuated;
        LastPhase = other.LastPhase;
        PreviousValue = other.PreviousValue;
        PreviousValue4 = other.PreviousValue4;
        Custom = other.Custom;
    }

    /// <summary>Forgets everything.</summary>
    public void Reset()
    {
        PreviousSample = default;
        HasPreviousSample = false;
        Timer = 0;
        Timer2 = 0;
        Count = 0;
        Flag = false;
        Spent = false;
        WasActuated = false;
        LastPhase = TriggerPhase.Idle;
        PreviousValue = Vector3.Zero;
        PreviousValue4 = Vector4.Zero;
        Custom = null;
    }

    // Starts over when the binding is hidden or its input cut off, all but Spent: hiding a binding is no input, so a
    // one-shot that fired in the pause stays spent until input comes. Disabling the trigger resets it fully.
    internal void ResetKeepingSpent()
    {
        bool spent = Spent;
        Reset();
        Spent = spent;
    }
}

/// <summary>What a trigger is given besides the value.</summary>
public readonly struct TriggerContext
{
    /// <summary>Creates a context from a three-component value, for no user (tests and tools: every read is neutral).</summary>
    public TriggerContext(Vector3 value, ActionValueKind kind, double delta, TriggerMemory memory)
        : this(new Vector4(value.X, value.Y, value.Z, 0f), kind, delta, null, memory) { }

    /// <summary>Creates a context for no user (tests and tools: every read of another action is neutral).</summary>
    public TriggerContext(Vector4 value, ActionValueKind kind, double delta, TriggerMemory memory, EnhancedInputAction action = null)
        : this(value, kind, delta, null, memory, action) { }

    /// <summary>
    /// Creates a context for a structured value (a pose, ray, contact, pen sample or option), for no user:
    /// <paramref name="value"/> is the field the trigger looks at, and <see cref="Sample"/> the whole value, whose flags
    /// decide actuation.
    /// </summary>
    public TriggerContext(in ActionValue sample, Vector4 value, double delta, TriggerMemory memory, EnhancedInputAction action = null)
        : this(value, sample.Kind, delta, null, memory, action, new SampleBox { Value = sample }) { }

    internal TriggerContext(Vector3 value, ActionValueKind kind, double delta, InputPlayer player, TriggerMemory memory)
        : this(new Vector4(value.X, value.Y, value.Z, 0f), kind, delta, player, memory) { }

    internal TriggerContext(Vector4 value, ActionValueKind kind, double delta, InputPlayer player, TriggerMemory memory)
        : this(value, kind, delta, player, memory, null) { }

    internal TriggerContext(in ActionValue sample, Vector4 value, double delta, InputPlayer player, TriggerMemory memory, EnhancedInputAction action = null)
        : this(value, sample.Kind, delta, player, memory, action, new SampleBox { Value = sample }) { }

    internal TriggerContext(Vector4 value, ActionValueKind kind, double delta, InputPlayer player, TriggerMemory memory, EnhancedInputAction action,
        SampleBox sample, float pairedTapDistance = 0f)
        : this(value, kind, delta, player, memory, action)
    {
        _sample = sample;
        PairedTapDistance = pairedTapDistance;
    }

    private readonly SampleBox _sample;
    internal float PairedTapDistance { get; }

    // The structured value as the set holds it (null for numbers): a trigger group hands it on to the triggers inside.
    internal SampleBox SampleBox => _sample;

    /// <summary>True when the action's value is structured: actuation then comes from <see cref="Sample"/>'s flags, never from a magnitude.</summary>
    public bool IsStructured => _sample != null;

    /// <summary>The whole structured value (fields, flags, phase, sample information); the default value for numeric actions.</summary>
    public ActionValue Sample => _sample != null ? _sample.Value : default;

    internal TriggerContext(Vector4 value, ActionValueKind kind, double delta, InputPlayer player, TriggerMemory memory, EnhancedInputAction action)
    {
        _sample = null;
        PairedTapDistance = 0f;
        Action = action;
        Value4 = value;
        Value = new Vector3(value.X, value.Y, value.Z);
        Magnitude = ActionValue.MagnitudeOf(kind, value);
        Kind = kind;
        Delta = delta;
        Player = player;
        Memory = memory ?? new TriggerMemory();
    }

    /// <summary>The first three components of the value after modifiers.</summary>
    public Vector3 Value { get; }

    /// <summary>All four components of the value after modifiers.</summary>
    public Vector4 Value4 { get; }

    /// <summary>How strongly the value is actuated (see <see cref="ActionValue.MagnitudeOf"/>).</summary>
    public float Magnitude { get; }

    /// <summary>The kind of the action being evaluated.</summary>
    public ActionValueKind Kind { get; }

    /// <summary>Seconds since the previous evaluation of the action (an input event part-way through a tick evaluates it again).</summary>
    public double Delta { get; }

    /// <summary>The runtime being ticked (null in isolated tests and tools). Extensions read through the methods below.</summary>
    internal InputPlayer Player { get; }

    /// <summary>This trigger's memory for this binding and user.</summary>
    public TriggerMemory Memory { get; }

    /// <summary>The action being evaluated (null in isolated tests and tools).</summary>
    public EnhancedInputAction Action { get; }

    // ------------------------------------------------------------------
    //  Reads for extensions: other actions as of the step being evaluated
    // ------------------------------------------------------------------

    /// <summary>The user being evaluated, or null (a context made in an isolated test or a tool).</summary>
    public InputUser User => StepReads.User(Player);

    /// <summary>
    /// Another action's value as of the step being evaluated: an action not evaluated yet in this step is evaluated
    /// first, so the order bindings are listed in never matters; in a dependency cycle the action being evaluated gives
    /// its state from its last evaluation. Outside a tick, the last tick's value. The zero value without a user.
    /// </summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    public ActionValue Read(EnhancedInputAction action) => StepReads.Read(Player, action);

    /// <summary>
    /// <see cref="Read(EnhancedInputAction)"/> converted strictly to <typeparamref name="T"/>, with the conversion of
    /// <see cref="InputUser.Read{T}"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    /// <exception cref="NotSupportedException"><typeparamref name="T"/> is not a type actions read as.</exception>
    /// <exception cref="InvalidCastException">The action's kind does not read as <typeparamref name="T"/>.</exception>
    public T Read<T>(EnhancedInputAction action) => StepReads.Read<T>(Player, action);

    /// <summary>Like <see cref="Read{T}"/>, but never throws for a conversion: false when there is no usable value.</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    public bool TryRead<T>(EnhancedInputAction action, out T value) => StepReads.TryRead(Player, action, out value);

    /// <summary>Another action's phase as of the step being evaluated (see <see cref="Read(EnhancedInputAction)"/>).</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    public TriggerPhase GetPhase(EnhancedInputAction action) => StepReads.Phase(Player, action);

    /// <summary>The events another action raises in the step being evaluated (outside a tick: the last tick's).</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    public ActionEvents GetEvents(EnhancedInputAction action) => StepReads.Events(Player, action);

    /// <summary>Whether another action's input is down as of the step being evaluated, whatever its triggers say.</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    public bool IsInputDown(EnhancedInputAction action) => StepReads.InputDown(Player, action);

    /// <summary>One of the user's settings (<see cref="InputUserSettings.SetValue"/>), or <paramref name="fallback"/>.</summary>
    public double GetSetting(string name, double fallback = 0) => StepReads.Setting(Player, name, fallback);

}

/// <summary>
/// Decides, every tick, whether an action is idle, ongoing or triggered, from the value it receives
/// and from its own memory. See <see cref="TriggerRole"/> for how several triggers combine.
/// </summary>
[Tool]
[Icon("res://addons/godot_enhanced_input/Icons/InputTrigger.svg")]
public abstract partial class InputTrigger : Resource
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="InputTrigger"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    protected InputTrigger() => ScriptRetention.EnsureOwnScript(this);

    /// <summary>Tiny tolerance for comparing accumulated tick times against configured durations.</summary>
    protected const double TimeEpsilon = 1e-6;

    /// <summary>
    /// A disabled trigger is left out of its set, as if it were not there: a disabled implicit trigger no longer holds
    /// its action back, and a binding or action whose triggers are all disabled is evaluated exactly as one with no
    /// triggers (a tracked value at rest included). Its memory is cleared while it is disabled, so it starts afresh when
    /// enabled again: a Pressed trigger switched back on while its input is held fires at once. A macro Trigger step whose
    /// triggers are all disabled is never done. Switching it needs no new plan. It is a setting of the trigger resource,
    /// so it applies to every binding and user that share the resource.
    /// </summary>
    [Help("Off: the trigger is left out of its set, as if it were not there.")]
    [Export]
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            if (this is ConditionTrigger or TriggerGroup) InputPlayer.ChordResourceEdited();   // a chord shown or not
        }
    }

    private bool _enabled = true;

    /// <summary>
    /// The magnitude at which a value counts as actuated. Zero is never actuated, whatever the threshold.
    /// </summary>
    [Help("How far the input must be pushed to count as pressed (0…1). Zero never counts.")]
    [Export(PropertyHint.Range, "0,1,0.01,or_greater")] public float ActuationThreshold { get; set; } = 0.5f;

    /// <summary>
    /// Where a pressed value counts as let go again, below <see cref="ActuationThreshold"/> (0: at the actuation
    /// threshold, the same both ways). Press at 0.55 and release at 0.45, and an analog trigger hovering around 0.5 stays
    /// pressed: a Pressed trigger fires once, a Hold keeps its progress, a Tap ends on the lower crossing. Structured
    /// values are actuated by their flags and ignore it.
    /// </summary>
    [Help("Where a pressed input counts as let go (below the actuation threshold): a band that keeps a noisy analog input from pressing twice. 0: the actuation threshold.")]
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float ReleaseThreshold { get; set; }

    /// <summary>
    /// For structured actions: the field this trigger looks at (<see cref="ValueField.Primary"/>: the kind's first
    /// field) — a contact's pressure for a threshold, a pose's velocity for a flick. Only triggers that measure a
    /// quantity (<see cref="SupportsFieldTargeting"/>) use it; actuation always comes from the value's flags.
    /// </summary>
    [Help("For structured values: the field this trigger measures (a contact's pressure, a pose's velocity).")]
    [Export] public ValueField Field { get; set; } = ValueField.Primary;

    /// <summary>True for triggers that measure a quantity and can be pointed at a field of a structured value.</summary>
    public virtual bool SupportsFieldTargeting => false;

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        if (property["name"].AsString() == nameof(Field) && !SupportsFieldTargeting)
            property["usage"] = (int)PropertyUsageFlags.NoEditor;
    }

    /// <summary>User setting that scales hold times (hold, hold-release, long presses). 1 when not set.</summary>
    public const string HoldTimeScaleSetting = "hold_time_scale";

    /// <summary>User setting that scales tap windows (tap, multi-tap). 1 when not set.</summary>
    public const string TapTimeScaleSetting = "tap_time_scale";

    /// <summary>User setting that scales repeat and pulse intervals. 1 when not set.</summary>
    public const string RepeatTimeScaleSetting = "repeat_time_scale";

    /// <summary>A duration scaled by one of the user's timing settings (accessibility, comfort).</summary>
    protected static double Scaled(in TriggerContext context, double seconds, string setting)
        => seconds * (context.Player?.GetSetting(setting, 1.0) ?? 1.0);

    /// <summary>How this trigger combines with others in the same set.</summary>
    public virtual TriggerRole Role => TriggerRole.Explicit;

    /// <summary>
    /// True for triggers that look at other actions (conditions, macros, cooldowns, code): their action is evaluated at
    /// the steps where what they read changes (at every step when that cannot be known), so it sees the other actions'
    /// changes in order. A project's own trigger that
    /// does not override this counts as reading other actions, since what it reads cannot be known; override it to return
    /// false when the trigger reads only its own value, so its action is evaluated at the steps where its own inputs change
    /// and at the frame's final sample, not at every step.
    /// </summary>
    public virtual bool ReadsOtherActions => BuiltInTypes.MayReadOtherActions(this);

    // The plugin reads this trigger's overridable members through these: a project's that throws there is put down to
    // it (StageGuard.Read), refusing the evaluation, or the binding while the plan is compiled or validated.
    [IgnoreMember]
    internal bool ReadsActions() => StageGuard.Read(this, ref _origin, nameof(ReadsOtherActions), static s => ((InputTrigger)s).ReadsOtherActions, true);

    [IgnoreMember]
    internal TriggerRole ReadRole() => StageGuard.Read(this, ref _origin, nameof(Role), static s => ((InputTrigger)s).Role, TriggerRole.Explicit);

    [IgnoreMember]
    internal bool TargetsFields() => StageGuard.Read(this, ref _origin, nameof(SupportsFieldTargeting), static s => ((InputTrigger)s).SupportsFieldTargeting, false);

    /// <summary>
    /// Adds the raw inputs the trigger reads itself, apart from the value it is given (a macro's keys and sticks), so the
    /// mapping's context can ignore those already held when it opens. Most triggers read none.
    /// </summary>
    internal virtual void CollectInputs(System.Collections.Generic.List<InputSource> into, System.Collections.Generic.HashSet<InputSequence> visiting) { }

    /// <summary>
    /// Evaluates this trigger for one tick. Keeps the memory's record of whether the value was actuated and
    /// <see cref="TriggerMemory.LastPhase"/> up to date around <see cref="Update"/>.
    /// </summary>
    /// <remarks>
    /// While an action is evaluated, a trigger of your own whose <see cref="Update"/> throws, or returns a value that is
    /// not a <see cref="TriggerPhase"/>, refuses the evaluation of the binding (or action) it belongs to: the binding gives
    /// no input that step, the triggers after it do not run, its stage memories start over, and an action it was holding
    /// ends canceled (<see cref="InputEndReason.BindingChanged"/>), never released or fired. Called from code outside an
    /// evaluation, an exception reaches the caller.
    /// </remarks>
    public TriggerPhase Evaluate(in TriggerContext context)
    {
        // Structured values are actuated by their own flags (a contact down, a pose tracked), never by a magnitude.
        bool actuated = context.IsStructured ? context.Sample.IsActuated : IsActuated(context.Magnitude, context.Memory.WasActuated);
        TriggerPhase phase;
        if (!StageGuard.Evaluating) phase = Update(context, actuated, context.Memory.WasActuated);
        else if (!TryUpdateEvaluating(context, actuated, out phase)) return TriggerPhase.Idle;
        context.Memory.WasActuated = actuated;
        context.Memory.LastPhase = phase;
        return phase;
    }

    // Whether this trigger's type is the plugin's or a project's (null until first asked).
    private StageGuard.Origin _origin;

    // Inside an evaluation: a refused evaluation runs no further trigger; a project's trigger is guarded and its phase
    // checked. False when the evaluation is (or now was) refused: nothing of this trigger's is kept.
    private bool TryUpdateEvaluating(in TriggerContext context, bool actuated, out TriggerPhase phase)
    {
        phase = TriggerPhase.Idle;
        if (StageGuard.Refused) return false;
        if (StageGuard.IsProjects(this, ref _origin))
        {
            StageGuard.Enter();
            try { phase = Update(context, actuated, context.Memory.WasActuated); }
            catch (Exception e) when (StageGuard.Refusable(e))
            {
                StageGuard.Refuse(this, nameof(Update), e);
                phase = TriggerPhase.Idle;
                return false;
            }
            finally { StageGuard.Leave(); }
            if ((uint)phase > (uint)TriggerPhase.Triggered)
            {
                StageGuard.RefuseResult(this, nameof(Update), $"returned {(int)phase}, which is not a TriggerPhase");
                phase = TriggerPhase.Idle;
                return false;
            }
            return true;
        }
        if (StageGuard.InProjectCode)
        {
            try { phase = Update(context, actuated, context.Memory.WasActuated); }
            catch (Exception e) when (StageGuard.MarkInternal(e)) { throw; }
        }
        else phase = Update(context, actuated, context.Memory.WasActuated);
        return true;
    }

    /// <summary>
    /// After <see cref="TriggerMemory.WasActuated"/> is primed for input held all along while the binding was hidden (its
    /// memory reset): a trigger that keeps an edge of its own in its memory sets it as if the value had been there all
    /// along, so it reports no fresh edge. <paramref name="value"/> and <paramref name="magnitude"/> are what it sees now.
    /// </summary>
    internal virtual void PrimeHeld(TriggerMemory memory, Vector4 value, float magnitude) { }

    /// <summary>The trigger's logic for one tick.</summary>
    /// <param name="context">Value, timing, user and memory.</param>
    /// <param name="actuated">Whether the value is actuated this tick.</param>
    /// <param name="wasActuated">Whether it was actuated last tick.</param>
    protected abstract TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated);

    /// <summary>
    /// How far the trigger has come, read from <paramref name="context"/>'s memory between ticks (its value and delta
    /// are zero): override it in a trigger with a timer or a count to show. False (the default) for a trigger with
    /// nothing to show; it is then left out of <see cref="InputUser.GetTriggerProgress(EnhancedInputAction)"/>.
    /// The memory is a copy of the trigger's own, so writing to its fields changes nothing the evaluator keeps; its
    /// custom state (<see cref="TriggerMemory.GetCustom{T}"/>) is the trigger's own object, though, shared by reference: read it with
    /// <see cref="TriggerMemory.TryGetCustom{T}"/> and change nothing in it. Reading progress again from here (of
    /// any action) works and leaves the outer read alone; an exception reaches the caller of
    /// <see cref="InputUser.GetTriggerProgress(EnhancedInputAction)"/>.
    /// </summary>
    public virtual bool TryGetProgress(in TriggerContext context, out TriggerProgress progress)
    {
        progress = default;
        return false;
    }

    /// <summary>Whether a value reaches <see cref="ActuationThreshold"/> (and is non-zero).</summary>
    [IgnoreMember]
    public bool IsActuated(Vector3 value) => IsActuated(value.Length());

    /// <summary>Whether a magnitude reaches <see cref="ActuationThreshold"/> (and is non-zero).</summary>
    [IgnoreMember]
    public bool IsActuated(float magnitude) => magnitude > 0f && magnitude >= ActuationThreshold;

    /// <summary>
    /// Whether a magnitude counts as actuated, given whether it was: a pressed value stays pressed down to
    /// <see cref="ReleaseThreshold"/> when that is set below <see cref="ActuationThreshold"/>.
    /// </summary>
    [IgnoreMember]
    public bool IsActuated(float magnitude, bool wasActuated)
    {
        if (magnitude <= 0f) return false;
        float threshold = wasActuated && ReleaseThreshold > 0f && ReleaseThreshold < ActuationThreshold ? ReleaseThreshold : ActuationThreshold;
        return magnitude >= threshold;
    }
}

/// <summary>Holds a structured value for trigger contexts (one per binding or action, reused every tick).</summary>
internal sealed class SampleBox
{
    public ActionValue Value;
}
