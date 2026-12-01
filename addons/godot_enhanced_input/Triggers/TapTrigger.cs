using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Ongoing while the value is actuated; triggered for one tick on release if it was released within
/// <see cref="TapSeconds"/>. Held longer, it goes idle (canceling the action) until released.
/// <para>With <see cref="Taps"/> above 1 it is a multi-tap (2 for a double tap): triggered on the release that
/// completes the taps, each press released within <see cref="TapSeconds"/> and the next one started within
/// <see cref="GapSeconds"/>. Ongoing while a sequence is under way; a press held too long or a gap too long starts
/// over (canceling the action). With <see cref="MaxDistance"/>, a press too far from the first one (in pointer
/// pixels) starts a new sequence — a double-click must land on the same spot.</para>
/// <para>A <see cref="TapSeconds"/> of 0 accepts presses of any length: with several taps, that counts mashing
/// ("press 5 times within the gaps").</para>
/// </summary>
[Tool]
public partial class TapTrigger : InputTrigger
{
    /// <summary>The longest press that still counts as a tap (0: any length).</summary>
    [Help("The longest press that counts as a tap. 0: a press of any length (count presses, as in mashing).")]
    [Export(PropertyHint.Range, "0,2,0.01,or_greater,suffix:s")] public float TapSeconds { get; set; } = 0.2f;

    /// <summary>How many taps are needed (1: a single tap).</summary>
    [Help("How many taps are needed: 1 a tap, 2 a double tap, more for mashing.")]
    [Export(PropertyHint.Range, "1,8,1,or_greater")] public int Taps { get; set; } = 1;

    /// <summary>With several taps: the longest pause allowed between them.</summary>
    [Help("With several taps: the longest pause between them.")]
    [Export(PropertyHint.Range, "0.01,2,0.01,or_greater,suffix:s")] public float GapSeconds { get; set; } = 0.3f;

    /// <summary>
    /// With several taps: how far (in pixels) the pointer may be from where the first tap was pressed; 0 = anywhere.
    /// Uses the mouse position, which touches also move unless touch-to-mouse emulation is off.
    /// </summary>
    [Help("With several taps: how far the pointer may be from the first tap, in pixels (0: anywhere).")]
    [Export(PropertyHint.Range, "0,200,1,or_greater,suffix:px")] public float MaxDistance { get; set; }

    private double TapWindow(in TriggerContext context)
        => TapSeconds <= 0f ? double.PositiveInfinity : Scaled(context, TapSeconds, TapTimeScaleSetting);

    private static Vector2 Pointer(in TriggerContext context) => context.Player?.Raw.MousePosition ?? Vector2.Zero;

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
        => Taps <= 1 ? UpdateSingle(context, actuated, wasActuated) : UpdateMulti(context, actuated, wasActuated);

    private TriggerPhase UpdateSingle(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var memory = context.Memory;
        double tap = TapWindow(context);
        if (actuated)
        {
            memory.Timer += context.Delta;
            return memory.Timer <= tap + TimeEpsilon ? TriggerPhase.Ongoing : TriggerPhase.Idle;
        }

        bool fire = wasActuated && memory.Timer <= tap + TimeEpsilon;
        memory.Timer = 0;
        return fire ? TriggerPhase.Triggered : TriggerPhase.Idle;
    }

    private TriggerPhase UpdateMulti(in TriggerContext context, bool actuated, bool wasActuated)
    {
        double tapSeconds = TapWindow(context), gapSeconds = Scaled(context, GapSeconds, TapTimeScaleSetting);
        var m = context.Memory;   // Count: taps done · Timer: time since last release · Timer2: current press length
        if (actuated)
        {
            if (!wasActuated)
            {
                if (m.Count > 0 && m.Timer > gapSeconds + TimeEpsilon) m.Count = 0;
                if (MaxDistance > 0f)
                {
                    var at = Pointer(context);
                    if (m.Count > 0 && at.DistanceTo(new Vector2(m.PreviousValue.X, m.PreviousValue.Y)) > MaxDistance) m.Count = 0;
                    if (m.Count == 0) m.PreviousValue = new Vector3(at.X, at.Y, 0f);   // where the sequence started
                }
                m.Timer2 = 0;
                m.Flag = true;   // pressing a candidate tap
            }
            if (!m.Flag) return TriggerPhase.Idle;   // held too long: wait for release
            m.Timer2 += context.Delta;
            if (m.Timer2 > tapSeconds + TimeEpsilon)
            {
                m.Count = 0;
                m.Flag = false;
                return TriggerPhase.Idle;
            }
            return TriggerPhase.Ongoing;
        }

        if (wasActuated && m.Flag)
        {
            m.Flag = false;
            m.Count++;
            m.Timer = 0;
            if (m.Count >= Taps)
            {
                m.Count = 0;
                return TriggerPhase.Triggered;
            }
            return TriggerPhase.Ongoing;
        }

        if (m.Count > 0)
        {
            m.Timer += context.Delta;
            if (m.Timer > gapSeconds + TimeEpsilon)
            {
                m.Count = 0;
                return TriggerPhase.Idle;
            }
            return TriggerPhase.Ongoing;
        }
        return TriggerPhase.Idle;
    }
}
