using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Ongoing while the value is actuated; triggered for one tick on release if it was released within
/// <see cref="TapSeconds"/>. Held longer, it goes idle (canceling the action) until released.
/// <para>With <see cref="Taps"/> above 1 it is a multi-tap (2 for a double tap): triggered on the release that
/// completes the taps, each press released within <see cref="TapSeconds"/> and the next one started within
/// <see cref="GapSeconds"/>. Ongoing while a sequence is under way; a press held too long or a gap too long starts
/// over (canceling the action). With <see cref="MaxDistance"/>, a press too far from the first one (in pixels, measured
/// at the pointer that made it: a touch binding's finger, else the mouse) starts a new sequence — a double tap must
/// land on the same spot.</para>
/// <para>With <see cref="Exclusive"/> it fires only when exactly <see cref="Taps"/> taps are made: after the last
/// release it waits <see cref="GapSeconds"/> for another tap, and one that comes makes the sequence too long for it. A
/// single tap and a double tap on the same input can share a sequence. Give them matching press durations, gaps,
/// thresholds and distances. For simple digital mouse or touch bindings in the same context, a single tap with no
/// distance takes the matching double tap's distance. The single tap fires when the gap passes or the next press
/// is outside its distance or is held too long to count as a tap.</para>
/// <para>A <see cref="TapSeconds"/> of 0 accepts presses of any length: with several taps, that counts mashing
/// ("press 5 times within the gaps").</para>
/// </summary>
[Tool]
[BuiltInStage("Timing", "On a quick release; a double tap or more; mashing.")]
public partial class TapTrigger : InputTrigger
{
    /// <summary>The longest press that still counts as a tap (0: any length).</summary>
    [Help("The longest press that counts as a tap. 0: a press of any length (count presses, as in mashing).")]
    [Export(PropertyHint.Range, "0,2,0.01,or_greater,suffix:s")] public float TapSeconds { get; set; } = 0.2f;

    /// <summary>How many taps are needed (1: a single tap).</summary>
    [Help("How many taps are needed: 1 a tap, 2 a double tap, more for mashing.")]
    [Export(PropertyHint.Range, "1,8,1,or_greater")] public int Taps { get; set; } = 1;

    /// <summary>With several taps (or <see cref="Exclusive"/>): the longest pause allowed between them.</summary>
    [Help("With several taps, or Exclusive: the longest pause between taps.")]
    [Export(PropertyHint.Range, "0.01,2,0.01,or_greater,suffix:s")] public float GapSeconds { get; set; } = 0.3f;

    /// <summary>
    /// With several taps: how far (in pixels) a press may be from where the first tap was pressed; 0 = anywhere. Each
    /// press is measured at the pointer that made it: a touch binding's finger, the mouse for a mouse button and for an
    /// input with no pointer of its own.
    /// </summary>
    [Help("With several taps or Exclusive: how far a press may be from the first tap, in pixels. A simple exclusive single tap at 0 can inherit its matching double tap's distance.")]
    [Export(PropertyHint.Range, "0,200,1,or_greater,suffix:px")] public float MaxDistance { get; set; }

    /// <summary>
    /// Fire only when exactly <see cref="Taps"/> taps are made: wait <see cref="GapSeconds"/> after the last release, and
    /// stay quiet if another tap in the sequence comes.
    /// </summary>
    [Help("Fire only for exactly this many taps: wait the gap after the last release in case another tap in the sequence follows.")]
    [Export] public bool Exclusive { get; set; }

    private double TapWindow(in TriggerContext context)
        => TapSeconds <= 0f ? double.PositiveInfinity : Scaled(context, TapSeconds, TapTimeScaleSetting);

    private static Vector2 Pointer(in TriggerContext context) => context.Player?.PressPosition() ?? Vector2.Zero;

    /// <inheritdoc/>
    public override bool TryGetProgress(in TriggerContext context, out TriggerProgress progress)
    {
        var m = context.Memory;
        double tap = TapSeconds <= 0f ? 0.0 : Scaled(context, TapSeconds, TapTimeScaleSetting);
        if (Taps <= 1 && !Exclusive)
        {
            // How long the press has lasted, of the longest tap (none for one held since before the binding was shown).
            progress = new TriggerProgress(m.WasActuated && !m.Flag ? m.Timer : 0.0, tap, 0, 1);
            return true;
        }
        int taps = System.Math.Max(1, Taps);
        // Pressing a candidate tap: its length, of the longest tap. Between taps: the pause, of the longest gap.
        progress = m.Flag
            ? new TriggerProgress(m.Timer2, tap, m.Count, taps)
            : new TriggerProgress(m.Count > 0 ? m.Timer : 0.0, m.Count > 0 ? Scaled(context, GapSeconds, TapTimeScaleSetting) : 0.0, m.Count, taps);
        return true;
    }

    // Held all along while the binding was hidden: its release is no tap. A single tap marks it in Flag (a multi-tap's
    // Flag, "pressing a candidate tap", stays clear for it already).
    internal override void PrimeHeld(TriggerMemory memory, Vector4 value, float magnitude)
    {
        if (Taps <= 1 && !Exclusive) memory.Flag = IsActuated(magnitude);
    }

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
        => Taps <= 1 && !Exclusive ? UpdateSingle(context, actuated, wasActuated) : UpdateMulti(context, actuated, wasActuated);

    private TriggerPhase UpdateSingle(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var memory = context.Memory;   // Timer: press length · Flag: held since before the binding was shown
        double tap = TapWindow(context);
        if (actuated)
        {
            if (memory.Flag) return TriggerPhase.Idle;
            memory.Timer += context.Delta;
            return memory.Timer <= tap + TimeEpsilon ? TriggerPhase.Ongoing : TriggerPhase.Idle;
        }

        bool fire = wasActuated && !memory.Flag && memory.Timer <= tap + TimeEpsilon;
        memory.Timer = 0;
        memory.Flag = false;
        return fire ? TriggerPhase.Triggered : TriggerPhase.Idle;
    }

    private TriggerPhase UpdateMulti(in TriggerContext context, bool actuated, bool wasActuated)
    {
        int taps = System.Math.Max(1, Taps);
        double tapSeconds = TapWindow(context), gapSeconds = Scaled(context, GapSeconds, TapTimeScaleSetting);
        float maxDistance = MaxDistance > 0f ? MaxDistance : context.PairedTapDistance;
        // Count: taps done (above Taps: too many, for Exclusive) · Timer: time since last release · Timer2: press length
        var m = context.Memory;
        var result = TriggerPhase.Ongoing;
        if (actuated)
        {
            if (!wasActuated)
            {
                if (m.Count > 0 && m.Timer > gapSeconds + TimeEpsilon) m.Count = 0;
                if (maxDistance > 0f)
                {
                    var at = Pointer(context);
                    if (m.Count > 0 && at.DistanceTo(new Vector2(m.PreviousValue.X, m.PreviousValue.Y)) > maxDistance)
                    {
                        // Somewhere else: a new sequence. One that had exactly its taps is complete now.
                        if (Exclusive && m.Count == taps) result = TriggerPhase.Triggered;
                        m.Count = 0;
                    }
                    if (m.Count == 0) m.PreviousValue = new Vector3(at.X, at.Y, 0f);   // where the sequence started
                }
                m.Timer2 = 0;
                m.Flag = true;   // pressing a candidate tap
            }
            if (!m.Flag) return TriggerPhase.Idle;   // held too long: wait for release
            m.Timer2 += context.Delta;
            if (m.Timer2 > tapSeconds + TimeEpsilon)
            {
                // Held too long: not a tap. A sequence that already had exactly its taps (Exclusive) was complete: it fires.
                bool complete = Exclusive && m.Count == taps;
                m.Count = 0;
                m.Flag = false;
                return complete || result == TriggerPhase.Triggered ? TriggerPhase.Triggered : TriggerPhase.Idle;
            }
            return result;
        }

        if (wasActuated && m.Flag)
        {
            m.Flag = false;
            m.Count++;
            m.Timer = 0;
            if (m.Count == taps && !Exclusive)
            {
                m.Count = 0;
                return TriggerPhase.Triggered;
            }
            return m.Count > taps ? TriggerPhase.Idle : TriggerPhase.Ongoing;   // Exclusive: wait for the gap
        }

        if (m.Count > 0)
        {
            m.Timer += context.Delta;
            if (m.Timer > gapSeconds + TimeEpsilon)
            {
                bool exactly = Exclusive && m.Count == taps;
                m.Count = 0;
                return exactly ? TriggerPhase.Triggered : TriggerPhase.Idle;
            }
            return m.Count > taps ? TriggerPhase.Idle : TriggerPhase.Ongoing;
        }
        return TriggerPhase.Idle;
    }
}
