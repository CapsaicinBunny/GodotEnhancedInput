using Godot;
using GodotEnhancedInput;

namespace GodotEnhancedInput.Samples.Brawler;

/// <summary>
/// Triggers once a 1D input has flipped direction <see cref="Flips"/> times with no gap longer than
/// <see cref="GapSeconds"/> between flips: mash left-right to break free of a grab.
/// </summary>
[Tool]
public partial class WaggleTrigger : InputTrigger
{
    [Export] public int Flips { get; set; } = 6;
    [Export] public float GapSeconds { get; set; } = 0.3f;

    private sealed class State
    {
        public int Sign;
        public int Count;
        public double SinceFlip;
    }

    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var state = context.Memory.GetCustom<State>();
        state.SinceFlip += context.Delta;
        if (state.SinceFlip > GapSeconds) state.Count = 0;

        int sign = actuated ? Mathf.Sign(context.Value.X) : 0;
        if (sign != 0 && sign != state.Sign)
        {
            if (state.Sign != 0) state.Count++;
            state.Sign = sign;
            state.SinceFlip = 0;
        }

        if (state.Count >= Flips)
        {
            state.Count = 0;
            return TriggerPhase.Triggered;
        }
        return state.Count > 0 ? TriggerPhase.Ongoing : TriggerPhase.Idle;
    }

    public override bool TryGetProgress(in TriggerContext context, out TriggerProgress progress)
    {
        if (context.Memory.TryGetCustom<State>(out var state))
        {
            progress = new TriggerProgress(state.SinceFlip, GapSeconds, state.Count, Flips);
            return true;
        }
        progress = default;
        return false;
    }

    // Reads only its own value.
    public override bool ReadsOtherActions => false;
}
