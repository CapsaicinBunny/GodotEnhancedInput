using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Waits until a trigger fires on an input or an action: any of the plugin's triggers (or the project's own) as a
/// step — "hold A for 1 s", "double-tap X", "pulse while held", "the throttle passes 80 %". The trigger keeps its own
/// memory for this step and player; it starts afresh each time the step is reached, so an input already held then
/// does not fire a press.
/// </summary>
[Tool]
public partial class TriggerNode : SequenceNode
{
    /// <summary>What is read.</summary>
    [Help("Input: a key, a button, an axis or a stick (Listen captures it). Action: another action's value.")]
    [Export] public StepSource Source { get; set; } = StepSource.Input;

    /// <summary>The input (with <see cref="StepSource.Input"/>).</summary>
    [Help("The input the trigger watches.")]
    [Export] public InputSource Input { get; set; }

    /// <summary>The action (with <see cref="StepSource.Action"/>).</summary>
    [Help("The action whose value the trigger watches.")]
    [Export] public EnhancedInputAction Action { get; set; }

    /// <summary>The trigger; the step is done the moment it is triggered.</summary>
    [Help("The trigger: the step is done the moment it fires.")]
    [Export] public InputTrigger Trigger { get; set; }

    /// <summary>A step for a trigger on an input.</summary>
    public static TriggerNode Of(InputSource input, InputTrigger trigger) => new() { Input = input, Trigger = trigger };

    /// <inheritdoc/>
    public override bool TakesValue => true;

    private TriggerPhase Evaluate(in SequenceContext context, NodeRun run, double delta)
    {
        if (Trigger == null) return TriggerPhase.Idle;
        Vector4 value;
        ActionValueKind kind;
        if (Source == StepSource.Action)
        {
            if (Action == null) return TriggerPhase.Idle;
            context.Player.GetPhaseThisTick(Action);
            kind = Action.ValueKind;
            value = Modify(context, run, context.Player.GetValue(Action).Raw, kind);
        }
        else
        {
            if (Input == null) return TriggerPhase.Idle;
            kind = KindOf(Input);
            value = Modify(context, run, Input.Read(context.Player), kind);
        }
        run.Trigger ??= new TriggerMemory();
        return Trigger.Evaluate(new TriggerContext(value, kind, delta, context.Player, run.Trigger, context.Action));
    }

    /// <inheritdoc/>
    public override void Enter(in SequenceContext context, NodeRun run)
    {
        // A fresh memory, primed with what is held now (no time passes), so a press already down does not count.
        run.Trigger ??= new TriggerMemory();
        run.Trigger.Reset();
        Evaluate(context, run, 0);
    }

    /// <inheritdoc/>
    public override NodeResult Update(in SequenceContext context, NodeRun run)
        => Evaluate(context, run, context.Delta) == TriggerPhase.Triggered ? NodeResult.Done : NodeResult.Waiting;

    /// <inheritdoc/>
    public override bool ReadsOtherActions => (Source == StepSource.Action && Action != null) || (Trigger != null && Trigger.ReadsOtherActions) || base.ReadsOtherActions;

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
        return Trigger == null ? $"(no trigger) {what}" : $"{BindingEditing.ShortName(Trigger)} {what}";
    }

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        bool hidden = property["name"].AsString() switch
        {
            nameof(Input) => Source != StepSource.Input,
            nameof(Action) => Source != StepSource.Action,
            _ => false,
        };
        if (hidden) property["usage"] = (int)PropertyUsageFlags.NoEditor;
    }
}
