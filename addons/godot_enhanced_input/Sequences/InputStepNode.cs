using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The common base of the macro steps that read an input or another action — <see cref="PressNode"/>,
/// <see cref="MotionNode"/> and <see cref="TriggerNode"/>. It shares what follows from what a step reads: the actions
/// and inputs it reports, that it takes a value, and which of its input and action the Inspector shows. It cannot be
/// created itself.
/// </summary>
/// <remarks>
/// Each step declares its own exported <c>Source</c>, <c>Input</c> and <c>Action</c> (with its own help line) and hands
/// them over through internal accessors (<c>GetSource</c>, <c>GetInput</c>, <c>GetAction</c>): Godot lists a base
/// script's exported properties after the derived script's, so declared here they would move to the end of the
/// Inspector and of saved files. The accessors are methods, not properties, so Godot does not list them.
/// </remarks>
[Tool]
public abstract partial class InputStepNode : SequenceNode
{
    // The names the steps give the properties the Inspector shows or hides by source.
    private const string InputProperty = "Input";
    private const string ActionProperty = "Action";

    // Only the built-in steps derive from it.
    private protected InputStepNode() { }

    /// <summary>What the step reads (its exported <c>Source</c>).</summary>
    [IgnoreMember]
    private protected abstract StepSource GetSource();

    /// <summary>The input it reads with <see cref="StepSource.Input"/> (its exported <c>Input</c>).</summary>
    [IgnoreMember]
    private protected abstract InputSource GetInput();

    /// <summary>The action it reads with <see cref="StepSource.Action"/> (its exported <c>Action</c>).</summary>
    [IgnoreMember]
    private protected abstract EnhancedInputAction GetAction();

    /// <summary>Whether what the step reads (its action or its input, by source) has a structured value.</summary>
    [IgnoreMember]
    private protected bool ReadsStructured => GetSource() == StepSource.Action ? IsStructured(GetAction()) : IsStructured(GetInput());

    /// <summary>The name of what the step reads (its action or its input, by source), for its label.</summary>
    [IgnoreMember]
    private protected string SourceName => GetSource() == StepSource.Action ? NameOf(GetAction()) : NameOf(GetInput());

    /// <summary>
    /// The step's input (which must be set) read at this step through the step's modifiers, as <paramref name="kind"/>,
    /// or when null as the kind the input's sample reads as (<paramref name="readKind"/>: the kind used).
    /// </summary>
    private protected Vector4 ReadInput(in SequenceContext context, NodeRun run, ActionValueKind? kind, out ActionValueKind readKind)
    {
        var input = GetInput();
        var sample = input.Read(context.Player);
        readKind = kind ?? KindOf(input, sample);
        return Modify(context, run, sample, readKind, input.Nature);
    }

    /// <inheritdoc/>
    [IgnoreMember]
    internal override bool TakesValue => true;

    /// <inheritdoc/>
    public override bool ReadsOtherActions => (GetSource() == StepSource.Action && GetAction() != null) || base.ReadsOtherActions;

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into)
    {
        if (GetSource() == StepSource.Action && GetAction() is { } action) into.Add(action);
        base.CollectActions(into);
    }

    /// <inheritdoc/>
    internal override void CollectInputs(List<InputSource> into, HashSet<InputSequence> visiting)
    {
        if (GetSource() == StepSource.Input && GetInput() is { } input) into.Add(input);
    }

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        bool hidden = property["name"].AsString() switch
        {
            InputProperty => GetSource() != StepSource.Input,
            ActionProperty => GetSource() != StepSource.Action,
            _ => false,
        };
        PropertyVisibility.HideIf(property, hidden);
    }
}
