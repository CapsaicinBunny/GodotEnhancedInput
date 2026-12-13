using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// For movement values (mouse motion, touch drag, deltas): adds up how far the value has moved since it
/// started moving and is triggered once the total reaches <see cref="Distance"/> — "drag at least 20
/// pixels before it counts". Ongoing before that. The total starts over after
/// <see cref="ResetSeconds"/> without movement; a shorter pause is part of the same movement, so past the distance it
/// stays triggered through frames with no motion (whatever the frame rate). With <see cref="OneShot"/> it triggers once
/// per movement. A sample that is not a finite number (NaN, an infinity) counts as no movement.
/// </summary>
[Tool]
[BuiltInStage("Motion and pointing", "Once movement adds up to a distance (drag 20 px first).")]
public partial class DistanceTrigger : InputTrigger
{
    /// <summary>How far the movement must add up to.</summary>
    [Export(PropertyHint.Range, "0,1000,0.1,or_greater")] public float Distance { get; set; } = 20f;
    /// <summary>A pause this long starts the count over.</summary>
    [Export(PropertyHint.Range, "0,2,0.01,suffix:s")] public float ResetSeconds { get; set; } = 0.15f;
    /// <summary>Trigger once per movement instead of on every tick past the distance.</summary>
    [Export] public bool OneShot { get; set; }

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var m = context.Memory;   // Timer2: distance so far · Timer: time without movement · Flag: fired
        float step;
        // A broken sample (NaN, an infinity) is no movement and no position: it must not stay in the total.
        bool finite = float.IsFinite(context.Value4.LengthSquared());
        if (context.IsStructured && ValueFields.IsAbsolute(Field))
        {
            // A position (not a per-frame amount): the distance is how far it moved since the last sample.
            bool present = actuated && finite;
            step = m.HasPreviousSample && present ? (context.Value4 - m.PreviousValue4).Length() : 0f;
            m.PreviousValue4 = present ? context.Value4 : Vector4.Zero;
            m.HasPreviousSample = present;
        }
        else step = finite ? context.Value4.Length() : 0f;
        if (step == 0f)
        {
            m.Timer += context.Delta;
            if (m.Timer > ResetSeconds + TimeEpsilon)
            {
                m.Timer2 = 0;
                m.Flag = false;
                return TriggerPhase.Idle;
            }
            // A pause shorter than the reset time is part of the same movement: at a frame rate above the input's own
            // rate (a 125 Hz mouse at 240 fps) every other frame has no motion, and the action must not flicker.
            if (m.Timer2 <= 0) return TriggerPhase.Idle;
            if (!m.Flag) return TriggerPhase.Ongoing;
            return OneShot ? TriggerPhase.Idle : TriggerPhase.Triggered;
        }

        m.Timer = 0;
        m.Timer2 += step;
        if (m.Timer2 + TimeEpsilon < Distance) return TriggerPhase.Ongoing;
        if (OneShot && m.Flag) return TriggerPhase.Idle;
        m.Flag = true;
        return TriggerPhase.Triggered;
    }

    /// <inheritdoc/>
    public override bool SupportsFieldTargeting => true;
}
