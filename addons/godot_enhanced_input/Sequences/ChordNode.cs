using System.Collections.Generic;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>
/// Waits for several inputs pressed together, in any order, all within <see cref="WindowSeconds"/> of each other:
/// "A + B", "LB + RB + X". Each must be a fresh press after the node is reached.
/// </summary>
[Tool]
[BuiltInStage("Inputs", "Several inputs pressed together, in any order, within a window.")]
public partial class ChordNode : SequenceNode
{
    /// <summary>The inputs (keys, buttons, axes).</summary>
    [Help("The keys, buttons or axes to press together.")]
    [Export] public Array<InputSource> Inputs { get; set; } = new();

    /// <summary>Actions that are part of the chord too: one counts while its input is held (not only while it is triggered).</summary>
    [Help("Actions that are part of the chord too (they count while their input is held).")]
    [Export] public Array<EnhancedInputAction> Actions { get; set; } = new();

    /// <summary>The longest time between the first and the last press.</summary>
    [Help("The longest time between the first and the last press of the chord.")]
    [Export(PropertyHint.Range, "0,1,0.01,or_greater,suffix:s")] public float WindowSeconds { get; set; } = 0.1f;

    /// <inheritdoc/>
    [IgnoreMember]
    internal override int Parts => (Inputs?.Count ?? 0) + (Actions?.Count ?? 0);

    /// <inheritdoc/>
    [IgnoreMember]
    internal override bool ReadsUnsupportedValue
    {
        get
        {
            if (Inputs != null)
                foreach (var input in Inputs)
                    if (IsStructured(input)) return true;
            return false;
        }
    }

    private bool IsDown(in SequenceContext context, int part)
    {
        int inputs = Inputs?.Count ?? 0;
        if (part < inputs) return Inputs[part] != null && !IsStructured(Inputs[part]) && PushOf(Inputs[part].Read(context.Player)) >= 0.5f;
        // An action part is down while its input is held (not while it is triggered: a one-shot trigger fires for one step).
        var action = Actions[part - inputs];
        if (action == null) return false;
        context.Player.GetPhaseThisTick(action);
        return context.Player.GetState(action).InputValue.IsNonZero;
    }

    /// <inheritdoc/>
    public override void Enter(in SequenceContext context, NodeRun run)
    {
        // -1: up, waiting for a press. -2: down already (or pressed too long ago): it must be let go and pressed again.
        for (int i = 0; i < Parts; i++) run.PartTimes[i] = IsDown(context, i) ? -2 : -1;
    }

    /// <inheritdoc/>
    public override NodeResult Update(in SequenceContext context, NodeRun run)
    {
        int parts = Parts;
        if (parts == 0) return NodeResult.Waiting;
        double now = run.Elapsed;
        bool all = true;
        for (int i = 0; i < parts; i++)
        {
            bool down = IsDown(context, i);
            double at = run.PartTimes[i];
            if (!down) at = -1;                              // let go: no longer part of the chord
            else if (at == -1) at = now;                     // a fresh press
            if (at >= 0 && now - at > WindowSeconds + 1e-6) at = -2;   // too long ago: must be pressed again
            run.PartTimes[i] = at;
            if (at < 0) all = false;
        }
        return all ? NodeResult.Done : NodeResult.Waiting;
    }

    /// <inheritdoc/>
    public override bool ReadsOtherActions => (Actions != null && Actions.Count > 0) || base.ReadsOtherActions;

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into)
    {
        if (Actions != null)
            foreach (var action in Actions)
                if (action != null) into.Add(action);
        base.CollectActions(into);
    }

    /// <inheritdoc/>
    internal override void CollectInputs(List<InputSource> into, HashSet<InputSequence> visiting)
    {
        if (Inputs == null) return;
        foreach (var input in Inputs)
            if (input != null) into.Add(input);
    }

    /// <inheritdoc/>
    public override string Describe()
    {
        var names = new List<string>();
        if (Inputs != null) foreach (var input in Inputs) names.Add(NameOf(input));
        if (Actions != null) foreach (var action in Actions) names.Add(NameOf(action));
        return names.Count == 0 ? "Chord (empty)" : string.Join(" + ", names);
    }
}
