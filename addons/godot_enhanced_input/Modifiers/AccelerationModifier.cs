using Godot;

namespace GodotEnhancedInput;

/// <summary>What makes <see cref="AccelerationModifier"/> amplify.</summary>
public enum AccelerationMode
{
    /// <summary>Speed: faster movement is amplified more (pointer acceleration, for mouse and other movement values).</summary>
    Speed,
    /// <summary>
    /// Holding at the edge: once a stick has stayed past <see cref="AccelerationModifier.EdgeThreshold"/> for
    /// <see cref="AccelerationModifier.RampDelay"/>, the gain rises to <see cref="AccelerationModifier.MaxGain"/> over
    /// <see cref="AccelerationModifier.RampTime"/> (turn acceleration for look sticks); it drops back when the stick leaves
    /// the edge.
    /// </summary>
    EdgeRamp,
}

/// <summary>
/// Pointer acceleration for movement values: faster movement is amplified more. The gain is
/// <c>1 + Acceleration · speed^Exponent</c>, capped at <see cref="MaxGain"/>, where speed is the value's
/// length per second for movement values (mouse motion, drags: the tick's motion over the tick's time) and the value's
/// own length for held values (a stick pushed halfway is speed 0.5), so the gain is the same at any frame rate. Slow, precise movement stays close to 1:1. Or, for look sticks, turn acceleration: the gain ramps up
/// while the stick is held at its edge (<see cref="AccelerationMode.EdgeRamp"/>).
/// </summary>
[Tool]
[BuiltInStage("Scale and sensitivity", "Faster movement amplified more, or turning speeds up while a stick is held at its edge.")]
public partial class AccelerationModifier : InputModifier
{
    [IgnoreMember]
    private AccelerationMode _mode = AccelerationMode.Speed;

    /// <summary>What makes it amplify: speed, or holding at the edge.</summary>
    [Export]
    public AccelerationMode Mode
    {
        get => _mode;
        set { _mode = value; NotifyPropertyListChanged(); }
    }

    /// <summary>How much faster movement is amplified (Speed).</summary>
    [Export(PropertyHint.Range, "0,1,0.0001,or_greater")] public float Acceleration { get; set; } = 0.001f;

    /// <summary>How the gain grows with speed (Speed; 1: linearly).</summary>
    [Export(PropertyHint.Range, "0.1,3,0.01")] public float Exponent { get; set; } = 1f;

    /// <summary>The largest gain applied.</summary>
    [Export(PropertyHint.Range, "1,20,0.1,or_greater")] public float MaxGain { get; set; } = 4f;

    /// <summary>How far the stick must be pushed to count as at the edge (EdgeRamp).</summary>
    [Export(PropertyHint.Range, "0.1,1,0.01")] public float EdgeThreshold { get; set; } = 0.9f;

    /// <summary>How long at the edge before the gain starts to rise (EdgeRamp).</summary>
    [Export(PropertyHint.Range, "0,2,0.01,or_greater,suffix:s")] public float RampDelay { get; set; } = 0.15f;

    /// <summary>How long the gain takes to rise from 1 to <see cref="MaxGain"/> (EdgeRamp).</summary>
    [Export(PropertyHint.Range, "0,5,0.01,or_greater,suffix:s")] public float RampTime { get; set; } = 0.5f;

    /// <inheritdoc/>
    internal override Vector3 ApplyXyz(Vector3 value, in ModifierContext context)
    {
        if (_mode == AccelerationMode.EdgeRamp)
        {
            var memory = context.Memory;   // Previous.X: seconds at the edge
            memory.Previous.X = value.Length() >= EdgeThreshold ? memory.Previous.X + (float)context.Delta : 0f;
            float held = memory.Previous.X - RampDelay;
            if (held <= 0f) return value;
            float ramp = RampTime <= 0f ? 1f : Mathf.Min(1f, held / RampTime);
            return value * FiniteGain(1f + (MaxGain - 1f) * ramp);
        }
        float speed;
        if (context.Nature == ValueNature.Delta)
        {
            // A delta source returns the whole tick's motion in its final sample: its speed is that motion per second.
            if (!context.IsFrameSample || context.FrameDelta <= 0) return value;
            speed = value.Length() / (float)context.FrameDelta;
        }
        // A held value (a stick, a trigger) already is a rate: its length is the speed, at any frame rate.
        else speed = value.Length();
        float gain = Mathf.Min(1f + Acceleration * Mathf.Pow(speed, Exponent), MaxGain);
        return value * FiniteGain(gain);
    }

    // A setting that is not a finite number (an infinite MaxGain or Acceleration set from code) gives no acceleration
    // rather than an infinite value.
    [IgnoreMember]
    private static float FiniteGain(float gain) => float.IsFinite(gain) ? gain : 1f;

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        bool edge = _mode == AccelerationMode.EdgeRamp;
        bool shown = property["name"].AsString() switch
        {
            nameof(Acceleration) or nameof(Exponent) => !edge,
            nameof(EdgeThreshold) or nameof(RampDelay) or nameof(RampTime) => edge,
            _ => true,
        };
        PropertyVisibility.ShowIf(property, shown);
    }
}
