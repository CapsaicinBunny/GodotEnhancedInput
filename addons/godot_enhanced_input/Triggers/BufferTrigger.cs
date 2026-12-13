using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Input buffering in data: a press stays triggered for <see cref="BufferSeconds"/>, held or not, so an
/// input that comes a little early is not lost — Jump pressed just before landing, an attack pressed
/// during the previous one's recovery. A new press restarts the window and is a new activation of the action (its
/// <see cref="ActionState.TriggerCount"/> goes up, though it stays triggered). Read the action with
/// <see cref="InputUser.TryConsumeBufferedTrigger"/> (<c>user.TryConsumeBufferedTrigger(jump)</c>) so one press is used once;
/// polling <c>IsTriggered</c> sees it for the whole window. The action completes when the window ends,
/// not on release (use another action, or <see cref="ActionSnapshot.IsInputDown"/>, to read the release).
/// </summary>
[Tool]
[BuiltInStage("Timing", "Keeps a press for a moment, so an early press is not lost.")]
public partial class BufferTrigger : InputTrigger
{
    /// <summary>How long a press stays available.</summary>
    [Export(PropertyHint.Range, "0.01,2,0.01,suffix:s")] public float BufferSeconds { get; set; } = 0.15f;

    /// <inheritdoc/>
    public override bool TryGetProgress(in TriggerContext context, out TriggerProgress progress)
    {
        // Since the buffered press, of the window (0 while no press is buffered).
        var m = context.Memory;
        progress = new TriggerProgress(m.Flag ? m.Timer : 0.0, BufferSeconds);
        return true;
    }

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var m = context.Memory;   // Flag: window open · Timer: time since the press
        if (actuated && !wasActuated)
        {
            // A press while the window is open keeps the action triggered: it is still a new activation, so
            // TryConsumeBufferedTrigger can use it once.
            if (m.Flag) context.Player?.Rearm(context.Action);
            m.Flag = true;
            m.Timer = 0;
            return TriggerPhase.Triggered;
        }
        if (!m.Flag) return TriggerPhase.Idle;
        m.Timer += context.Delta;
        if (m.Timer > BufferSeconds + TimeEpsilon)
        {
            m.Flag = false;
            return TriggerPhase.Idle;
        }
        return TriggerPhase.Triggered;
    }
}
