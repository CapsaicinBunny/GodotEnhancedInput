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

/// <summary>
/// Waits for an input: a key, a button or an axis pushed past half (<see cref="StepSource.Input"/>), or another action's
/// events (<see cref="StepSource.Action"/>) — pressed, let go, or held for a time.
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

    /// <summary>Which moment counts.</summary>
    [Help("Press: it goes down. Release: it is let go. Hold: it is held for Hold Seconds.")]
    [Export] public PressMoment Moment { get; set; } = PressMoment.Press;

    /// <summary>How long it must be held (<see cref="PressMoment.Hold"/>).</summary>
    [Help("With Hold: how long it must be held.")]
    [Export(PropertyHint.Range, "0,10,0.01,or_greater,suffix:s")] public float HoldSeconds { get; set; } = 0.5f;

    /// <inheritdoc/>
    public override bool TakesValue => true;

    /// <summary>A press of an input.</summary>
    public static PressNode Of(InputSource input, PressMoment moment = PressMoment.Press) => new() { Input = input, Moment = moment };

    /// <summary>A press of an action (its Triggered event).</summary>
    public static PressNode Of(EnhancedInputAction action, PressMoment moment = PressMoment.Press) => new() { Source = StepSource.Action, Action = action, Moment = moment };

    private bool IsDown(in SequenceContext context, NodeRun run)
    {
        var player = context.Player;
        if (Source == StepSource.Action)
            return Action != null && player.GetPhaseThisTick(Action) == TriggerPhase.Triggered;
        return Input != null && PushOf(Modify(context, run, Input.Read(player), KindOf(Input))) >= 0.5f;
    }

    /// <inheritdoc/>
    public override void Enter(in SequenceContext context, NodeRun run) => run.WasDown = IsDown(context, run);

    /// <inheritdoc/>
    public override NodeResult Update(in SequenceContext context, NodeRun run)
    {
        bool down = IsDown(context, run);
        bool was = run.WasDown;
        run.WasDown = down;
        switch (Moment)
        {
            case PressMoment.Release:
                return was && !down ? NodeResult.Done : NodeResult.Waiting;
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
    public override string Describe()
    {
        string what = Source == StepSource.Action ? NameOf(Action) : NameOf(Input);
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
            nameof(HoldSeconds) => Moment != PressMoment.Hold,
            _ => false,
        };
        if (hidden) property["usage"] = (int)PropertyUsageFlags.NoEditor;
    }
}
