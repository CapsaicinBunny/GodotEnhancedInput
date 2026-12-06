using System.Collections.Generic;
using Godot;
using Godot.Collections;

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

    /// <summary>
    /// The triggers, combined as on a binding: the step is done when the explicit ones are satisfied (any of them; with
    /// none, a pushed input), every implicit one is triggered, and no blocker is.
    /// </summary>
    [Help("The triggers: the step is done when they fire, combined as on a binding (explicit, implicit, blockers).")]
    [Export] public Array<InputTrigger> Triggers { get; set; } = new();

    /// <summary>The first trigger (setting it makes it the only one; older saves had one trigger).</summary>
    [Export]
    public InputTrigger Trigger
    {
        get => Triggers != null && Triggers.Count > 0 ? Triggers[0] : null;
        set => Triggers = value == null ? new Array<InputTrigger>() : new Array<InputTrigger> { value };
    }

    /// <summary>A step for a trigger on an input.</summary>
    public static TriggerNode Of(InputSource input, params InputTrigger[] triggers)
    {
        var node = new TriggerNode { Input = input };
        foreach (var trigger in triggers) node.Triggers.Add(trigger);
        return node;
    }

    /// <inheritdoc/>
    public override bool TakesValue => true;

    /// <inheritdoc/>
    public override bool ReadsUnsupportedValue => Source == StepSource.Action ? IsStructured(Action) : IsStructured(Input);

    /// <inheritdoc/>
    public override ActionValueKind? StepValueKind => Source == StepSource.Action ? Action?.ValueKind : Input == null ? null : KindOf(Input);

    /// <inheritdoc/>
    internal override bool StepKindFromSamples => Source != StepSource.Action && Input != null && Input.Axes == null;

    // Whether the step has a trigger at all: a step without one is never done (the validator reports it).
    private bool HasTrigger()
    {
        if (Triggers == null) return false;
        foreach (var trigger in Triggers)
            if (trigger != null) return true;
        return false;
    }

    // The step's phase: its triggers combined exactly as a binding's are (TriggerSet), on the step's value.
    private TriggerPhase Evaluate(in SequenceContext context, NodeRun run, double delta)
    {
        int count = Triggers?.Count ?? 0;
        if (!HasTrigger() || ReadsUnsupportedValue) return TriggerPhase.Idle;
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
            var sample = Input.Read(context.Player);
            kind = KindOf(Input, sample);
            value = Modify(context, run, sample, kind, Input.Nature);
        }
        if (run.TriggerMemories.Length < count)
        {
            System.Array.Resize(ref run.TriggerMemories, count);
            for (int i = 0; i < count; i++) run.TriggerMemories[i] ??= new TriggerMemory();
        }
        return TriggerSet.Evaluate(Triggers, run.TriggerMemories, value, kind, delta, context.Player, context.Action);
    }

    /// <inheritdoc/>
    public override void Enter(in SequenceContext context, NodeRun run)
    {
        // Fresh memories, primed with what is held now (no time passes), so a press already down does not count.
        foreach (var memory in run.TriggerMemories) memory?.Reset();
        Evaluate(context, run, 0);
    }

    /// <inheritdoc/>
    public override NodeResult Update(in SequenceContext context, NodeRun run)
        => Evaluate(context, run, context.Delta) == TriggerPhase.Triggered ? NodeResult.Done : NodeResult.Waiting;

    /// <inheritdoc/>
    public override bool ReadsOtherActions
    {
        get
        {
            if ((Source == StepSource.Action && Action != null) || base.ReadsOtherActions) return true;
            if (Triggers != null)
                foreach (var trigger in Triggers)
                    if (trigger != null && trigger.ReadsOtherActions) return true;
            return false;
        }
    }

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
        if (Triggers == null) return;
        foreach (var trigger in Triggers) trigger?.CollectInputs(into, visiting);   // a macro nested as a trigger
    }

    /// <inheritdoc/>
    public override string Describe()
    {
        string what = Source == StepSource.Action ? NameOf(Action) : NameOf(Input);
        if (Triggers == null || Triggers.Count == 0) return $"(no trigger) {what}";
        return $"{string.Join(" + ", System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(Triggers, t => t != null), t => BindingEditing.ShortName(t)))} {what}";
    }

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        bool hidden = property["name"].AsString() switch
        {
            nameof(Input) => Source != StepSource.Input,
            nameof(Action) => Source != StepSource.Action,
            nameof(Trigger) => true,   // loads older saves; Triggers holds them now
            _ => false,
        };
        if (hidden) property["usage"] = (int)PropertyUsageFlags.NoEditor;
        if (property["name"].AsString() == nameof(Trigger)) property["usage"] = (int)PropertyUsageFlags.None;
    }
}
