using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>What a node reported for one step.</summary>
public enum NodeResult
{
    /// <summary>Still waiting.</summary>
    Waiting,
    /// <summary>Done: the sequence moves on to the nodes after it.</summary>
    Done,
}

/// <summary>What a node is given each step.</summary>
public readonly struct SequenceContext
{
    /// <summary>A context for one step, for no user (tests and tools: every read of another action is neutral).</summary>
    public SequenceContext(EnhancedInputAction action, double delta) : this(null, action, delta) { }

    internal SequenceContext(InputPlayer player, EnhancedInputAction action, double delta)
    {
        Player = player;
        Action = action;
        Delta = delta;
    }

    /// <summary>The runtime (null in isolated tests and tools). Extensions read through the methods below.</summary>
    internal InputPlayer Player { get; }

    /// <summary>The action the sequence belongs to.</summary>
    public EnhancedInputAction Action { get; }

    /// <summary>Seconds since the previous step.</summary>
    public double Delta { get; }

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
/// A node of an <see cref="InputSequence"/>: an input to wait for, a motion, a wait, a condition, an event, or the start
/// or end. Each node is reached when one before it is done, and is done itself within its window
/// (<see cref="MinSeconds"/> to <see cref="MaxSeconds"/> after it was reached) while <see cref="Only"/> holds. Nodes
/// keep no state: a user's progress is kept by the user, per sequence.
/// </summary>
[Tool]
[Icon("res://addons/godot_enhanced_input/Icons/InputTrigger.svg")]
public abstract partial class SequenceNode : Resource
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="SequenceNode"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    protected SequenceNode() => ScriptRetention.EnsureOwnScript(this);

    /// <summary>The node's id in its sequence (links refer to it).</summary>
    [Export] public int Id { get; set; }

    /// <summary>Where the node sits in the graph editor.</summary>
    [Export] public Vector2 GraphPosition { get; set; }

    /// <summary>The earliest it counts after it was reached, in seconds (an earlier input is ignored).</summary>
    [Help("The earliest it counts after the previous step, in seconds. An earlier input is ignored.")]
    [Export(PropertyHint.Range, "0,10,0.01,or_greater,suffix:s")] public float MinSeconds { get; set; }

    /// <summary>The latest it counts after it was reached, in seconds (0: no limit). Later, the run breaks.</summary>
    [Help("The latest it counts after the previous step, in seconds (0: no limit). Later, the sequence starts over.")]
    [Export(PropertyHint.Range, "0,10,0.01,or_greater,suffix:s")] public float MaxSeconds { get; set; }

    /// <summary>A condition that must hold for the node to count (empty: always).</summary>
    [Help("Only counts while this holds: in a context, on the ground, with a gamepad…")]
    [Export] public InputCondition Only { get; set; }

    /// <summary>True for nodes that are done as soon as they are reached (start, events, end).</summary>
    internal virtual bool IsInstant => false;

    /// <summary>False for nodes that are not steps of the sequence (modifier nodes, which only change a step's value).</summary>
    internal virtual bool IsStep => true;

    /// <summary>
    /// True for steps that read a value and take modifier nodes wired into it: the graph runs them on the value the step
    /// passes to <see cref="Modify"/>, in the order they are wired.
    /// </summary>
    public virtual bool TakesValue => false;

    /// <summary>True for nodes with their own timing, which have no window.</summary>
    public virtual bool HasWindow => !IsInstant;

    /// <summary>
    /// True when the step would read a structured value (a pose, a ray, a contact, a pen, a skeleton…) as numbers: steps
    /// run triggers, modifiers and motions on plain numbers, which would lose its fields, flags and sample. Such a step
    /// never counts, and the validator reports it (<c>sequence-structured-value</c>).
    /// </summary>
    internal virtual bool ReadsUnsupportedValue => false;

    /// <summary>Whether an action's values are structured (steps can wait for its input and events, not read its value).</summary>
    [IgnoreMember]
    private protected static bool IsStructured(EnhancedInputAction action) => action != null && ValueFields.IsStructured(action.ValueKind);

    /// <summary>Whether an input gives a structured sample (a pose or ray composite) rather than numbers.</summary>
    [IgnoreMember]
    private protected static bool IsStructured(InputSource source) => source != null && source.IsSampleComposite;

    /// <summary>
    /// The kind of value the step runs its wired modifiers on, or null when it runs none. The validator warns about a
    /// wired modifier that cannot apply to that kind (and about every wired modifier when it is null).
    /// </summary>
    public virtual ActionValueKind? StepValueKind => null;

    /// <summary>How many parts the node tracks (chords).</summary>
    internal virtual int Parts => 0;

    /// <summary>True when the node reads other actions.</summary>
    public virtual bool ReadsOtherActions => Only != null && Only.ReadsActions();

    /// <summary>Adds the actions the node reads.</summary>
    public virtual void CollectActions(List<EnhancedInputAction> into) => Only?.GatherActions(into);

    /// <summary>
    /// Adds the raw inputs the node reads itself (keys, buttons, sticks; not the inputs of actions it reads), so its
    /// mapping's context can ignore those held when it opens. <paramref name="visiting"/> holds the sequences being
    /// walked (a sequence nested in itself is walked once).
    /// </summary>
    internal virtual void CollectInputs(List<InputSource> into, HashSet<InputSequence> visiting) { }

    /// <summary>Called when the node is reached (the run's state is already reset).</summary>
    public virtual void Enter(in SequenceContext context, NodeRun run) { }

    /// <summary>One step while the node is waited for.</summary>
    /// <remarks>
    /// While an action is evaluated, a node of your own whose <see cref="Enter"/> or <see cref="Update"/> throws, or whose
    /// Update returns a value that is not a <see cref="NodeResult"/>, refuses the evaluation of the binding (or action)
    /// whose sequence it is in: the binding gives no input that step, its stage memories (the sequence's run with them)
    /// start over, and an action it was holding ends canceled (<see cref="InputEndReason.BindingChanged"/>).
    /// </remarks>
    public abstract NodeResult Update(in SequenceContext context, NodeRun run);

    // Whether this node's type is the plugin's or a project's (null until first asked).
    private StageGuard.Origin _origin;

    /// <summary>
    /// <see cref="Update"/> from the sequence's run: during an evaluation a refused evaluation steps nothing more, and a
    /// project's node is guarded (see <see cref="StageGuard"/>).
    /// </summary>
    internal NodeResult Step(in SequenceContext context, NodeRun run)
    {
        if (!StageGuard.Evaluating) return Update(context, run);
        if (StageGuard.Refused) return NodeResult.Waiting;
        if (StageGuard.IsProjects(this, ref _origin))
        {
            NodeResult result;
            StageGuard.Enter();
            try { result = Update(context, run); }
            catch (System.Exception e) when (StageGuard.Refusable(e))
            {
                StageGuard.Refuse(this, nameof(Update), e);
                return NodeResult.Waiting;
            }
            finally { StageGuard.Leave(); }
            if ((uint)result > (uint)NodeResult.Done)
            {
                StageGuard.RefuseResult(this, nameof(Update), $"returned {(int)result}, which is not a NodeResult");
                return NodeResult.Waiting;
            }
            return result;
        }
        if (!StageGuard.InProjectCode) return Update(context, run);
        try { return Update(context, run); }
        catch (System.Exception e) when (StageGuard.MarkInternal(e)) { throw; }
    }

    /// <summary><see cref="Enter"/> from the sequence's run, guarded as <see cref="Step"/> is.</summary>
    internal void Reach(in SequenceContext context, NodeRun run)
    {
        if (!StageGuard.Evaluating)
        {
            Enter(context, run);
            return;
        }
        if (StageGuard.Refused) return;
        if (StageGuard.IsProjects(this, ref _origin))
        {
            StageGuard.Enter();
            try { Enter(context, run); }
            catch (System.Exception e) when (StageGuard.Refusable(e)) { StageGuard.Refuse(this, nameof(Enter), e); }
            finally { StageGuard.Leave(); }
            return;
        }
        if (!StageGuard.InProjectCode)
        {
            Enter(context, run);
            return;
        }
        try { Enter(context, run); }
        catch (System.Exception e) when (StageGuard.MarkInternal(e)) { throw; }
    }

    /// <summary>The node in a few words ("Press A", "L stick ⟲ 270°").</summary>
    public abstract string Describe();

    // The plugin reads this node's overridable members through these: a project's that throws there is put down to it
    // (StageGuard.Read), refusing the evaluation, or the binding while the plan is compiled or validated.
    [IgnoreMember]
    internal bool ReadsActions() => StageGuard.Read(this, ref _origin, nameof(ReadsOtherActions), static s => ((SequenceNode)s).ReadsOtherActions, true);

    [IgnoreMember]
    internal void GatherActions(List<EnhancedInputAction> into)
        => StageGuard.Collect(this, ref _origin, nameof(CollectActions), into, static (s, list) => ((SequenceNode)s).CollectActions(list));

    [IgnoreMember]
    internal bool Takes() => StageGuard.Read(this, ref _origin, nameof(TakesValue), static s => ((SequenceNode)s).TakesValue, false);

    [IgnoreMember]
    internal ActionValueKind? StepKind() => StageGuard.Read(this, ref _origin, nameof(StepValueKind), static s => ((SequenceNode)s).StepValueKind, null);

    [IgnoreMember]
    internal bool Windowed() => StageGuard.Read(this, ref _origin, nameof(HasWindow), static s => ((SequenceNode)s).HasWindow, true);

    [IgnoreMember]
    internal string DescribeSafely() => StageGuard.Describe(this, ref _origin, static s => ((SequenceNode)s).Describe());

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        string name = property["name"].AsString();
        bool hidden = name is nameof(MinSeconds) or nameof(MaxSeconds) ? !HasWindow : name == nameof(Only) && IsInstant;
        PropertyVisibility.HideIf(property, hidden);
    }

    /// <summary>
    /// The value after the modifier nodes wired into this step (in order; ones that cannot apply are skipped).
    /// <paramref name="nature"/> is what the value is — an input's own (<see cref="InputSource.Nature"/>: mouse motion is
    /// an amount per tick) — so delta-time modifiers treat it as a binding's modifiers would. During a tick they also get the
    /// tick's timing, as a binding's modifiers do: sample windows count one sample per tick, and deltas are measured over it.
    /// </summary>
    protected static Vector4 Modify(in SequenceContext context, NodeRun run, Vector4 value, ActionValueKind kind, ValueNature nature = ValueNature.State)
    {
        var chain = run.Chain;
        for (int i = 0; i < chain.Length; i++)
        {
            var modifier = chain[i].Modifier;
            if (modifier == null || !modifier.SupportsKind(kind)) continue;
            var memory = run.Memories[i];
            value = modifier.Run(value, context.Player != null
                ? context.Player.NestedModifierContext(kind, context.Delta, memory, nature)
                : new ModifierContext(kind, context.Delta, null, memory, nature));
        }
        return value;
    }

    /// <summary>
    /// The kind of value an input gives, as the input says (<see cref="InputSource.Axes"/>: a button one axis, a stick
    /// two…); for an input that does not say (a virtual or device control), the widest kind, as the editor shows it.
    /// </summary>
    [IgnoreMember]
    private protected static ActionValueKind KindOf(InputSource source) => ValueKinds.AxisKind(source?.Axes ?? 4);

    /// <summary>
    /// The kind of value an input gives at this sample: what the input says, else what the sample holds (its last
    /// non-zero axis), so a virtual control set to a number is never handed to modifiers as four axes.
    /// </summary>
    [IgnoreMember]
    private protected static ActionValueKind KindOf(InputSource source, Vector4 sample) => ValueKinds.AxisKind(source?.Axes ?? AxesOf(sample));

    [IgnoreMember]
    private static int AxesOf(Vector4 sample) => sample.W != 0f ? 4 : sample.Z != 0f ? 3 : sample.Y != 0f ? 2 : 1;

    /// <summary>A step whose input does not say its shape: the kind of its value comes from each sample (see <see cref="KindOf(InputSource, Vector4)"/>).</summary>
    internal virtual bool StepKindFromSamples => false;

    /// <summary>How strongly a raw value is pushed: a button's press, a stick's length.</summary>
    [IgnoreMember]
    private protected static float PushOf(Vector4 value) => Mathf.Max(new Vector2(value.X, value.Y).Length(), Mathf.Max(Mathf.Abs(value.Z), Mathf.Abs(value.W)));

    /// <summary>The name of an input for summaries.</summary>
    [IgnoreMember]
    protected static string NameOf(InputSource source) => source == null || source.Kind == SourceKind.None ? "(no input)" : InputSourcePath.Format(source);

    /// <summary>The name of an action for summaries.</summary>
    [IgnoreMember]
    protected static string NameOf(EnhancedInputAction action) => action == null ? "(no action)" : action.GetDisplayName();
}
