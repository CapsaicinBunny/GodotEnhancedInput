using System;
using System.Globalization;

namespace GodotEnhancedInput;

/// <summary>
/// How far one trigger of an action has come for a user, as of the latest tick: a hold's time held, a tap's press or
/// gap, the taps of a multi-tap, the pulses of a pulse and the wait for the next one, a dwell, a buffer window, a
/// cooldown. Read-only: a ring that fills while a hold charges, a counter of taps, a cooldown on an ability icon.
/// Read them with <see cref="InputUser.GetTriggerProgress(EnhancedInputAction)"/>.
/// </summary>
/// <remarks>
/// Progress describes the recognition of input, not gameplay: a buffered press or a cooldown here says what the
/// input did, and a game that must not let an ability fire twice keeps its own rule. The values are those of the
/// latest evaluation; between ticks they do not move.
/// </remarks>
public readonly struct TriggerProgress
{
    /// <summary>
    /// A trigger's own reading, for <see cref="InputTrigger.TryGetProgress"/>: <paramref name="elapsed"/> seconds of
    /// <paramref name="duration"/> (0: no timer), <paramref name="count"/> of <paramref name="target"/> (0: no count).
    /// </summary>
    public TriggerProgress(double elapsed, double duration, int count = 0, int target = 0)
    {
        Trigger = null;
        Binding = null;
        Context = null;
        Phase = TriggerPhase.Idle;
        Elapsed = double.IsFinite(elapsed) ? Math.Max(0.0, elapsed) : 0.0;   // NaN or infinity: nothing to show
        Duration = double.IsFinite(duration) ? Math.Max(0.0, duration) : 0.0;
        Count = Math.Max(0, count);
        Target = Math.Max(0, target);
    }

    private TriggerProgress(in TriggerProgress reading, InputTrigger trigger, ActionBinding binding, EnhancedInputMappingContext context, TriggerPhase phase)
    {
        this = reading;
        Trigger = trigger;
        Binding = binding;
        Context = context;
        Phase = phase;
    }

    internal TriggerProgress For(InputTrigger trigger, ActionBinding binding, EnhancedInputMappingContext context, TriggerPhase phase)
        => new(this, trigger, binding, context, phase);

    /// <summary>The trigger.</summary>
    public InputTrigger Trigger { get; }

    /// <summary>The binding whose trigger it is; null for one of the action's own triggers.</summary>
    public ActionBinding Binding { get; }

    /// <summary>The context the binding is active in; null for one of the action's own triggers.</summary>
    public EnhancedInputMappingContext Context { get; }

    /// <summary>What the trigger reported at its latest evaluation.</summary>
    public TriggerPhase Phase { get; }

    /// <summary>
    /// Seconds counted toward <see cref="Duration"/>: held, pressed, since the last tap or pulse, dwelt, since the
    /// buffered press or since the action last fired. It can pass the duration (a pulse owed after a long frame).
    /// </summary>
    public double Elapsed { get; }

    /// <summary>The seconds the trigger waits for, with the user's timing settings applied; 0 when it has no timer.</summary>
    public double Duration { get; }

    /// <summary>Taps made or pulses fired so far.</summary>
    public int Count { get; }

    /// <summary>The taps needed or the most pulses; 0 when there is none.</summary>
    public int Target { get; }

    /// <summary>Seconds left of <see cref="Duration"/> (0 with no timer, or once it has passed).</summary>
    public double Remaining => Duration > 0.0 ? Math.Max(0.0, Duration - Elapsed) : 0.0;

    /// <summary>
    /// From 0 to 1: <see cref="Elapsed"/> of <see cref="Duration"/>, else <see cref="Count"/> of <see cref="Target"/>,
    /// else 1 while triggered and 0 otherwise.
    /// </summary>
    public double Fraction
        => Duration > 0.0 ? Math.Clamp(Elapsed / Duration, 0.0, 1.0)
        : Target > 0 ? Math.Clamp((double)Count / Target, 0.0, 1.0)
        : Phase == TriggerPhase.Triggered ? 1.0 : 0.0;

    /// <inheritdoc/>
    public override string ToString()
        => string.Create(CultureInfo.InvariantCulture, $"{Trigger?.GetType().Name ?? "trigger"}: {Phase} {Elapsed:0.###}/{Duration:0.###}s {Count}/{Target}");
}
