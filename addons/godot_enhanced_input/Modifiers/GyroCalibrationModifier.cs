using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Removes gyroscope drift: while the reading stays close to the learned resting bias (the device is
/// still), the bias slowly follows it; the output is the reading minus the bias. Put it first on a
/// gyroscope binding.
/// <para>
/// The first bias is taken only once the reading has held steady (changing by no more than <see cref="StillThreshold"/>
/// per component from one tick to the next) for <see cref="RestSeconds"/>: a device that is moving when the binding
/// starts (its memory is new, or was reset when a context hid it or the device was lost) is not mistaken for drift.
/// Until then the reading passes through uncorrected. With <see cref="RestSeconds"/> at 0 the first reading is the bias
/// and the first tick outputs zero.
/// </para>
/// </summary>
[Tool]
[BuiltInStage("Deadzones and calibration", "Removes gyroscope drift while the device is still.")]
public partial class GyroCalibrationModifier : InputModifier
{
    /// <summary>Readings within this distance of the bias (per component) count as still.</summary>
    [Export(PropertyHint.Range, "0,1,0.001")] public float StillThreshold { get; set; } = 0.05f;

    /// <summary>How fast the bias follows the resting reading, per second.</summary>
    [Export(PropertyHint.Range, "0.01,10,0.01")] public float LearnRate { get; set; } = 1f;

    /// <summary>How long the reading must hold steady before the first bias is taken (0: the first reading).</summary>
    [Help("How long the device must be held still before the first bias is learned. 0: the first reading is the bias.")]
    [Export(PropertyHint.Range, "0,5,0.01,or_greater,suffix:s")] public float RestSeconds { get; set; } = 0.25f;

    /// <inheritdoc/>
    internal override Vector3 ApplyXyz(Vector3 value, in ModifierContext context)
    {
        value = ModifierMath.Finite(value);   // a broken reading counts as zero, never as the bias
        var m = context.Memory;   // Previous: the bias (HasPrevious: learned) · Previous4: last reading, seconds steady (SampleCount 1: has one)
        if (!m.HasPrevious)
        {
            var last = new Vector3(m.Previous4.X, m.Previous4.Y, m.Previous4.Z);
            float steady = m.SampleCount > 0 && Within(value - last) ? m.Previous4.W + (float)System.Math.Max(0.0, context.Delta) : 0f;
            m.Previous4 = new Vector4(value.X, value.Y, value.Z, steady);
            m.SampleCount = 1;
            if (steady + 1e-6f < RestSeconds) return value;   // not still yet: no bias known, nothing to take off
            m.Previous = value;
            m.HasPrevious = true;
            return Vector3.Zero;
        }
        var offset = value - m.Previous;
        if (Within(offset))
        {
            float t = 1f - Mathf.Exp(-LearnRate * (float)context.Delta);
            m.Previous = m.Previous.Lerp(value, t);
            offset = value - m.Previous;
        }
        return offset;
    }

    [IgnoreMember]
    private bool Within(Vector3 offset)
        => Mathf.Abs(offset.X) <= StillThreshold && Mathf.Abs(offset.Y) <= StillThreshold && Mathf.Abs(offset.Z) <= StillThreshold;
}
