using Godot;
using System.Globalization;

namespace GodotEnhancedInput;

/// <summary>What an <see cref="InputStepNode"/> (a press, motion or trigger step) reads.</summary>
public enum StepSource
{
    /// <summary>A physical input (a key, a button, a stick), as Listen captures it.</summary>
    Input,
    /// <summary>Another action (its bindings, modifiers and triggers apply).</summary>
    Action,
}

/// <summary>Which moment of a press a <see cref="PressNode"/> waits for.</summary>
public enum PressMoment
{
    /// <summary>The input goes down (a fresh press: one already held when the node is reached does not count).</summary>
    Press,
    /// <summary>The input is let go.</summary>
    Release,
    /// <summary>The input is held for <see cref="PressNode.HoldSeconds"/>.</summary>
    Hold,
}

/// <summary>What a <see cref="PressNode"/> on an action waits for: its input, or one of its trigger events.</summary>
public enum ActionStepMoment
{
    /// <summary>The action's input goes down (before its triggers: a fresh press).</summary>
    InputPressed,
    /// <summary>The action's input is genuinely let go (not taken away by a context, a device or a control scheme change).</summary>
    InputReleased,
    /// <summary>The action's input is held for <see cref="PressNode.HoldSeconds"/>.</summary>
    InputHeld,
    /// <summary>The action starts (leaves idle).</summary>
    Started,
    /// <summary>The action becomes triggered (a fresh trigger: one already triggered when the step is reached does not count).</summary>
    Triggered,
    /// <summary>The action completes (triggered, then idle).</summary>
    Completed,
    /// <summary>The action is canceled (ongoing, then idle without triggering, or cut off).</summary>
    Canceled,
    /// <summary>
    /// Any of the action's events in <see cref="PressNode.AnyOfEvents"/> (several at once, Ongoing among them; none: never).
    /// Each counts at every step it happens in: a triggered action counts while it stays triggered.
    /// </summary>
    AnyOf,
}

/// <summary>
/// Waits for an input: a key, a button or an axis pushed past half (<see cref="StepSource.Input"/>) — pressed, let go,
/// or held — or another action (<see cref="StepSource.Action"/>): its input pressed, let go or held, or one of its
/// trigger events (started, triggered, completed, canceled). A release counts only when the input is let go: one taken
/// away (its context removed, its device lost, the control scheme changed) is not a release.
/// </summary>
[Tool]
[BuiltInStage("Inputs", "A key, button or action: pressed, let go, or held for a time.")]
public partial class PressNode : InputStepNode
{
    /// <summary>What is read.</summary>
    [Help("Input: a key, a button or an axis (Listen captures it). Action: another action, with its own triggers.")]
    [Export] public StepSource Source { get; set; } = StepSource.Input;

    /// <summary>The input (with <see cref="StepSource.Input"/>).</summary>
    [Help("The key, button or axis to wait for.")]
    [Export] public InputSource Input { get; set; }

    /// <summary>The action (with <see cref="StepSource.Action"/>).</summary>
    [Help("The action to wait for.")]
    [Export] public EnhancedInputAction Action { get; set; }

    /// <inheritdoc/>
    [IgnoreMember]
    private protected override StepSource GetSource() => Source;

    /// <inheritdoc/>
    [IgnoreMember]
    private protected override InputSource GetInput() => Input;

    /// <inheritdoc/>
    [IgnoreMember]
    private protected override EnhancedInputAction GetAction() => Action;

    /// <summary>Which moment of the input counts (<see cref="StepSource.Input"/>).</summary>
    [Help("Press: it goes down. Release: it is let go. Hold: it is held for Hold Seconds.")]
    [Export] public PressMoment Moment { get; set; } = PressMoment.Press;

    /// <summary>Which moment of the action counts (<see cref="StepSource.Action"/>).</summary>
    [Help("Input Pressed / Released / Held: the action's input, before its triggers (a one-shot trigger fires once, but the input stays held). Started, Triggered, Completed, Canceled: its trigger events. Any Of: any of the events picked below.")]
    [Export] public ActionStepMoment ActionMoment { get; set; } = ActionStepMoment.Triggered;

    /// <summary>How long it must be held (<see cref="PressMoment.Hold"/>, <see cref="ActionStepMoment.InputHeld"/>).</summary>
    [Help("With Hold: how long it must be held.")]
    [Export(PropertyHint.Range, "0,10,0.01,or_greater,suffix:s")] public float HoldSeconds { get; set; } = 0.5f;

    /// <summary>
    /// The events that complete the step with <see cref="ActionStepMoment.AnyOf"/>: any one of them (none: the step is never
    /// done).
    /// </summary>
    [Help("With Any Of: the events of the action that complete the step, any one of them (several, Ongoing too). None: never.")]
    [Export(PropertyHint.Flags, "Started:1,Ongoing:2,Triggered:4,Completed:8,Canceled:16")]
    public ActionEvents AnyOfEvents { get; set; } = ActionEvents.Triggered;

    /// <summary>A press of an input.</summary>
    public static PressNode Of(InputSource input, PressMoment moment = PressMoment.Press) => new() { Input = input, Moment = moment };

    /// <summary>A moment of an action (by default: it becomes triggered).</summary>
    public static PressNode Of(EnhancedInputAction action, ActionStepMoment moment = ActionStepMoment.Triggered)
        => new() { Source = StepSource.Action, Action = action, ActionMoment = moment };

    /// <summary>
    /// The action's events this step waits for: one for the event moments (Started, Triggered, Completed, Canceled),
    /// <see cref="AnyOfEvents"/> for Any Of; none for a step on an input or on an action's input.
    /// </summary>
    [IgnoreMember]
    internal ActionEvents WaitsForEvents => Source != StepSource.Action ? ActionEvents.None : ActionMoment switch
    {
        ActionStepMoment.Started => ActionEvents.Started,
        ActionStepMoment.Triggered => ActionEvents.Triggered,
        ActionStepMoment.Completed => ActionEvents.Completed,
        ActionStepMoment.Canceled => ActionEvents.Canceled,
        ActionStepMoment.AnyOf => AnyOfEvents,
        _ => ActionEvents.None,
    };

    /// <summary>
    /// True for a step that waits for one or more of an action's events (not its input): what a sequence's
    /// <see cref="InputSequence.StrictOrder"/> and <see cref="InputSequence.ToleranceSeconds"/> look at.
    /// </summary>
    [IgnoreMember]
    internal bool IsEventStep => Source == StepSource.Action && Action != null
        && ActionMoment is ActionStepMoment.Started or ActionStepMoment.Triggered or ActionStepMoment.Completed or ActionStepMoment.Canceled or ActionStepMoment.AnyOf;

    /// <summary>Whether one of the events this step waits for happened in the step being evaluated (whether it is waited for or not).</summary>
    [IgnoreMember]
    internal bool EventThisStep(InputPlayer player)
        => IsEventStep && (player.GetEventsThisTick(Action) & WaitsForEvents) != 0;

    /// <inheritdoc/>
    [IgnoreMember]
    internal override bool ReadsUnsupportedValue => Source == StepSource.Input && IsStructured(Input);

    /// <inheritdoc/>
    internal override ActionValueKind? StepValueKind => Source == StepSource.Input && Input != null ? KindOf(Input) : null;

    /// <inheritdoc/>
    [IgnoreMember]
    internal override bool StepKindFromSamples => Source == StepSource.Input && Input != null && Input.Axes == null;

    // What "down" is: the input pushed, the action's input held (actuated, for structured actions), or the action triggered.
    private bool IsDown(in SequenceContext context, NodeRun run)
    {
        if (ReadsUnsupportedValue) return false;
        var player = context.Player;
        if (Source == StepSource.Action)
        {
            if (Action == null) return false;
            var phase = player.GetPhaseThisTick(Action);
            return ActionMoment is ActionStepMoment.InputPressed or ActionStepMoment.InputReleased or ActionStepMoment.InputHeld
                ? player.GetState(Action).InputValue.IsNonZero
                : phase == TriggerPhase.Triggered;
        }
        if (Input == null) return false;
        return PushOf(ReadInput(context, run, null, out _)) >= 0.5f;
    }

    // Whether the input was taken away in this step rather than let go.
    private bool WasCut(in SequenceContext context)
        => Source == StepSource.Action
            ? Action != null && context.Player.GetState(Action).InputCut.HasValue
            : context.Player.WasCut(Input);

    /// <inheritdoc/>
    public override void Enter(in SequenceContext context, NodeRun run) => run.WasDown = IsDown(context, run);

    /// <inheritdoc/>
    public override NodeResult Update(in SequenceContext context, NodeRun run)
    {
        bool down = IsDown(context, run);
        bool was = run.WasDown;
        run.WasDown = down;
        if (Source == StepSource.Action)
        {
            switch (ActionMoment)
            {
                case ActionStepMoment.Started:
                case ActionStepMoment.Completed:
                case ActionStepMoment.Canceled:
                case ActionStepMoment.AnyOf:
                    // This step's events only, so two steps in a row never count the same event.
                    return EventThisStep(context.Player) ? NodeResult.Done : NodeResult.Waiting;
                case ActionStepMoment.InputReleased:
                    return was && !down && !WasCut(context) ? NodeResult.Done : NodeResult.Waiting;
                case ActionStepMoment.InputHeld:
                    run.Timer = down ? run.Timer + context.Delta : 0;
                    return down && run.Timer + 1e-6 >= HoldSeconds ? NodeResult.Done : NodeResult.Waiting;
                default:   // InputPressed, Triggered: a fresh edge
                    return down && !was ? NodeResult.Done : NodeResult.Waiting;
            }
        }
        switch (Moment)
        {
            case PressMoment.Release:
                return was && !down && !WasCut(context) ? NodeResult.Done : NodeResult.Waiting;
            case PressMoment.Hold:
                run.Timer = down ? run.Timer + context.Delta : 0;
                return down && run.Timer + 1e-6 >= HoldSeconds ? NodeResult.Done : NodeResult.Waiting;
            default:
                return down && !was ? NodeResult.Done : NodeResult.Waiting;
        }
    }

    /// <inheritdoc/>
    public override string Describe()
    {
        if (Source == StepSource.Action)
        {
            string name = NameOf(Action);
            return ActionMoment switch
            {
                ActionStepMoment.InputPressed => $"Press {name}",
                ActionStepMoment.InputReleased => $"Release {name}",
                ActionStepMoment.InputHeld => string.Create(CultureInfo.InvariantCulture, $"Hold {name} {HoldSeconds:0.##} s"),
                ActionStepMoment.Started => $"{name} started",
                ActionStepMoment.Completed => $"{name} completed",
                ActionStepMoment.Canceled => $"{name} canceled",
                ActionStepMoment.AnyOf => AnyOfEvents == ActionEvents.None ? $"{name}: no event (never)" : $"{name} {EventWords(AnyOfEvents)}",
                _ => $"{name} triggered",
            };
        }
        string what = NameOf(Input);
        return Moment switch
        {
            PressMoment.Release => $"Release {what}",
            PressMoment.Hold => string.Create(CultureInfo.InvariantCulture, $"Hold {what} {HoldSeconds:0.##} s"),
            _ => $"Press {what}",
        };
    }

    // "started or completed", in the events' order.
    [IgnoreMember]
    private static string EventWords(ActionEvents events)
    {
        var words = new System.Collections.Generic.List<string>(5);
        if ((events & ActionEvents.Started) != 0) words.Add("started");
        if ((events & ActionEvents.Ongoing) != 0) words.Add("ongoing");
        if ((events & ActionEvents.Triggered) != 0) words.Add("triggered");
        if ((events & ActionEvents.Completed) != 0) words.Add("completed");
        if ((events & ActionEvents.Canceled) != 0) words.Add("canceled");
        return string.Join(" or ", words);
    }

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        bool hidden = property["name"].AsString() switch
        {
            nameof(Moment) => Source != StepSource.Input,
            nameof(ActionMoment) => Source != StepSource.Action,
            nameof(AnyOfEvents) => Source != StepSource.Action || ActionMoment != ActionStepMoment.AnyOf,
            nameof(HoldSeconds) => Source == StepSource.Action ? ActionMoment != ActionStepMoment.InputHeld : Moment != PressMoment.Hold,
            _ => false,
        };
        PropertyVisibility.HideIf(property, hidden);
    }
}
