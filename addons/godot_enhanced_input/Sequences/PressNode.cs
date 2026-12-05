using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>What a <see cref="PressNode"/> or <see cref="MotionNode"/> reads.</summary>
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
    /// <summary>The action's input is genuinely let go (not taken away by a context, a device or a mode change).</summary>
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
}

/// <summary>
/// Waits for an input: a key, a button or an axis pushed past half (<see cref="StepSource.Input"/>) — pressed, let go,
/// or held — or another action (<see cref="StepSource.Action"/>): its input pressed, let go or held, or one of its
/// trigger events (started, triggered, completed, canceled). A release counts only when the input is let go: one taken
/// away (its context removed, its device lost, the mode changed) is not a release.
/// </summary>
[Tool]
public partial class PressNode : SequenceNode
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

    /// <summary>Which moment of the input counts (<see cref="StepSource.Input"/>).</summary>
    [Help("Press: it goes down. Release: it is let go. Hold: it is held for Hold Seconds.")]
    [Export] public PressMoment Moment { get; set; } = PressMoment.Press;

    /// <summary>Which moment of the action counts (<see cref="StepSource.Action"/>).</summary>
    [Help("Input Pressed / Released / Held: the action's input, before its triggers (a one-shot trigger fires once, but the input stays held). Started, Triggered, Completed, Canceled: its trigger events.")]
    [Export] public ActionStepMoment ActionMoment { get; set; } = ActionStepMoment.Triggered;

    /// <summary>How long it must be held (<see cref="PressMoment.Hold"/>, <see cref="ActionStepMoment.InputHeld"/>).</summary>
    [Help("With Hold: how long it must be held.")]
    [Export(PropertyHint.Range, "0,10,0.01,or_greater,suffix:s")] public float HoldSeconds { get; set; } = 0.5f;

    /// <inheritdoc/>
    public override bool TakesValue => true;

    /// <summary>A press of an input.</summary>
    public static PressNode Of(InputSource input, PressMoment moment = PressMoment.Press) => new() { Input = input, Moment = moment };

    /// <summary>A moment of an action (by default: it becomes triggered).</summary>
    public static PressNode Of(EnhancedInputAction action, ActionStepMoment moment = ActionStepMoment.Triggered)
        => new() { Source = StepSource.Action, Action = action, ActionMoment = moment };

    /// <inheritdoc/>
    public override bool ReadsUnsupportedValue => Source == StepSource.Input && IsStructured(Input);

    /// <inheritdoc/>
    public override ActionValueKind? StepValueKind => Source == StepSource.Input && Input != null ? KindOf(Input) : null;

    /// <inheritdoc/>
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
        var sample = Input.Read(player);
        return PushOf(Modify(context, run, sample, KindOf(Input, sample), Input.Nature)) >= 0.5f;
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
                {
                    if (Action == null) return NodeResult.Waiting;
                    var wanted = ActionMoment switch
                    {
                        ActionStepMoment.Started => ActionEvents.Started,
                        ActionStepMoment.Completed => ActionEvents.Completed,
                        _ => ActionEvents.Canceled,
                    };
                    // This step's events only, so two steps in a row never count the same event.
                    return (context.Player.GetEventsThisTick(Action) & wanted) != 0 ? NodeResult.Done : NodeResult.Waiting;
                }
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
    public override bool ReadsOtherActions => (Source == StepSource.Action && Action != null) || base.ReadsOtherActions;

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into)
    {
        if (Source == StepSource.Action && Action != null) into.Add(Action);
        base.CollectActions(into);
    }

    /// <inheritdoc/>
    internal override void CollectInputs(List<InputSource> into, HashSet<InputSequence> visiting)
    {
        if (Source == StepSource.Input && Input != null) into.Add(Input);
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
                ActionStepMoment.InputHeld => $"Hold {name} {HoldSeconds:0.##} s",
                ActionStepMoment.Started => $"{name} started",
                ActionStepMoment.Completed => $"{name} completed",
                ActionStepMoment.Canceled => $"{name} canceled",
                _ => $"{name} triggered",
            };
        }
        string what = NameOf(Input);
        return Moment switch
        {
            PressMoment.Release => $"Release {what}",
            PressMoment.Hold => $"Hold {what} {HoldSeconds:0.##} s",
            _ => $"Press {what}",
        };
    }

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        bool hidden = property["name"].AsString() switch
        {
            nameof(Input) => Source != StepSource.Input,
            nameof(Action) => Source != StepSource.Action,
            nameof(Moment) => Source != StepSource.Input,
            nameof(ActionMoment) => Source != StepSource.Action,
            nameof(HoldSeconds) => Source == StepSource.Action ? ActionMoment != ActionStepMoment.InputHeld : Moment != PressMoment.Hold,
            _ => false,
        };
        if (hidden) property["usage"] = (int)PropertyUsageFlags.NoEditor;
    }
}
