using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Triggered once the value has stayed at rest (not actuated) for <see cref="IdleSeconds"/>: away-from-keyboard
/// detection, an attract mode, recentring the camera after the look stick is let go, a hint after a pause. Bind every
/// input that counts as activity to the action (or put it on the action, which sees them all combined). With
/// <see cref="OneShot"/> (the default) it fires once per pause, then waits for input; without, it stays triggered while
/// the pause lasts. Idle while counting, so the action does not look busy; its progress shows the count. Any input
/// starts it over. The time scales with the user's "hold_time_scale" setting.
/// </summary>
[Tool]
[BuiltInStage("Timing", "After no input for a time: away from keyboard, attract mode, recentring.")]
public partial class IdleTrigger : InputTrigger
{
    /// <summary>How long the value must stay at rest.</summary>
    [Help("How long without input before it fires.")]
    [Export(PropertyHint.Range, "0,600,0.1,or_greater,suffix:s")] public float IdleSeconds { get; set; } = 30f;

    /// <summary>Fire once per pause (on), or stay triggered while it lasts (off).</summary>
    [Help("Fire once per pause; off: stay triggered for as long as the pause lasts.")]
    [Export] public bool OneShot { get; set; } = true;

    /// <inheritdoc/>
    public override bool TryGetProgress(in TriggerContext context, out TriggerProgress progress)
    {
        progress = new TriggerProgress(context.Memory.Timer, Scaled(context, IdleSeconds, HoldTimeScaleSetting));
        return true;
    }

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var m = context.Memory;   // Timer: seconds at rest · Flag: fired in this pause
        if (actuated)
        {
            m.Timer = 0;
            m.Flag = false;
            return TriggerPhase.Idle;
        }
        m.Timer += System.Math.Max(0.0, context.Delta);
        if (m.Timer + TimeEpsilon < Scaled(context, IdleSeconds, HoldTimeScaleSetting)) return TriggerPhase.Idle;
        if (OneShot && m.Flag) return TriggerPhase.Idle;
        m.Flag = true;
        return TriggerPhase.Triggered;
    }
}
