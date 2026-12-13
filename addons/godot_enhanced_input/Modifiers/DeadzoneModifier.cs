using Godot;

namespace GodotEnhancedInput;

/// <summary>How <see cref="DeadzoneModifier"/> measures the value.</summary>
public enum DeadzoneShape
{
    /// <summary>Each component on its own.</summary>
    Axial,
    /// <summary>The length of the vector, keeping its direction.</summary>
    Radial,
}

/// <summary>
/// Ignores small values and rescales the rest. Below <see cref="Lower"/> the value is zero; between
/// <see cref="Lower"/> and <see cref="Upper"/> it is stretched to 0…1; above <see cref="Upper"/> it is 1.
/// <see cref="DeadzoneShape.Axial"/> does this per component (keeping each sign);
/// <see cref="DeadzoneShape.Radial"/> does it on the vector's length (keeping its direction).
/// Turn off <see cref="RescaleRadial"/> to preserve the length across the active range and cap it at <see cref="Upper"/>.
/// <para>
/// <see cref="Adaptive"/> makes it a radial deadzone that adapts to the stick: it learns where a drifting stick rests and
/// how much it jitters there, and centres the deadzone on that rest point with a radius just above the jitter — so a worn
/// pad stops creeping without every user raising a fixed deadzone. It learns only while the stick rests: near the
/// centre (within <see cref="LearnRadius"/>) and still (moving less than <see cref="StillThreshold"/> per tick) for
/// <see cref="RestSeconds"/>, so a stick held a little off-centre on purpose is not mistaken for drift once it moves; the
/// learned centre never goes further than <see cref="MaxCenterOffset"/>, and <see cref="FreezeLearning"/> stops learning.
/// The radius stays between <see cref="MinDeadzone"/> and <see cref="MaxDeadzone"/>; outside it the value is rescaled to
/// 0…1 from the learned centre (up to <see cref="Upper"/>). It works on the first two components (a stick); the rest pass
/// through.
/// </para>
/// </summary>
[Tool]
[BuiltInStage("Deadzones and calibration", "Ignores small values and rescales the rest; can learn a drifting stick's rest point.")]
public partial class DeadzoneModifier : InputModifier
{
    [IgnoreMember]
    private bool _adaptive;
    [IgnoreMember]
    private DeadzoneShape _shape = DeadzoneShape.Radial;

    /// <summary>Per component (axial) or on the vector's length (radial, keeps the direction).</summary>
    [Export]
    public DeadzoneShape Shape
    {
        get => _shape;
        set { _shape = value; NotifyPropertyListChanged(); }
    }

    /// <summary>Stretch radial values above the deadzone to 0…1. Off: preserve their length and cap it at Upper.</summary>
    [Help("Stretch radial values above Lower to 0…1. Off: keep the original magnitude above Lower and cap it at Upper.")]
    [Export] public bool RescaleRadial { get; set; } = true;

    /// <summary>Below this the output is zero (for rotations: a fraction of half a turn).</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float Lower { get; set; } = 0.2f;

    /// <summary>Above this the output is full, or capped at this value when radial rescaling is off.</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float Upper { get; set; } = 1f;

    /// <summary>Optional user setting that replaces <see cref="Lower"/> (e.g. "stick_deadzone"), so users can tune it.</summary>
    [Export] public string LowerSetting { get; set; } = string.Empty;

    /// <summary>Learn the stick's rest point and jitter, and centre a radial deadzone on them (see the class summary).</summary>
    [Export]
    public bool Adaptive
    {
        get => _adaptive;
        set { _adaptive = value; NotifyPropertyListChanged(); }
    }

    /// <summary>The smallest deadzone radius (adaptive).</summary>
    [Export(PropertyHint.Range, "0,0.5,0.005")] public float MinDeadzone { get; set; } = 0.05f;

    /// <summary>The largest deadzone radius, however noisy the stick (adaptive).</summary>
    [Export(PropertyHint.Range, "0,0.9,0.005")] public float MaxDeadzone { get; set; } = 0.3f;

    /// <summary>Readings within this distance of the centre are taken as "at rest" and learned from (adaptive).</summary>
    [Export(PropertyHint.Range, "0.01,0.9,0.01")] public float LearnRadius { get; set; } = 0.3f;

    /// <summary>How fast the rest point and jitter are followed, per second (adaptive).</summary>
    [Export(PropertyHint.Range, "0.01,10,0.01,suffix:/s")] public float LearnRate { get; set; } = 0.5f;

    /// <summary>The deadzone radius is the learned jitter times this (adaptive).</summary>
    [Export(PropertyHint.Range, "1,5,0.05")] public float Margin { get; set; } = 1.5f;

    /// <summary>How long the stick must rest (near the centre and still) before anything is learned (adaptive).</summary>
    [Export(PropertyHint.Range, "0,5,0.05,suffix:s")] public float RestSeconds { get; set; } = 0.5f;

    /// <summary>Movement per tick below which the stick counts as still (adaptive).</summary>
    [Export(PropertyHint.Range, "0.001,0.2,0.001")] public float StillThreshold { get; set; } = 0.02f;

    /// <summary>The furthest the learned centre may move from (0, 0) (adaptive).</summary>
    [Export(PropertyHint.Range, "0,0.5,0.01")] public float MaxCenterOffset { get; set; } = 0.2f;

    /// <summary>Stop learning: the centre and jitter learned so far are kept (adaptive).</summary>
    [Export] public bool FreezeLearning { get; set; }

    /// <summary>Forgets what an adaptive deadzone learned for a memory (a "recalibrate" button).</summary>
    [ApiTier(ApiTier.Tooling)]
    public static void Reset(ModifierMemory memory) => memory?.Reset();

    /// <summary>The rest point an adaptive deadzone learned so far for a memory (for debugging and calibration screens).</summary>
    [ApiTier(ApiTier.Tooling)]
    public static Vector2 LearnedCenter(ModifierMemory memory) => memory == null ? Vector2.Zero : new Vector2(memory.Previous4.X, memory.Previous4.Y);

    /// <summary>The radius an adaptive deadzone uses for a memory.</summary>
    [ApiTier(ApiTier.Tooling)]
    public float CurrentDeadzone(ModifierMemory memory)
        => Mathf.Clamp((memory?.Previous4.Z ?? 0f) * Margin, MinDeadzone, Mathf.Max(MinDeadzone, MaxDeadzone));

    /// <inheritdoc/>
    public override Vector4 Apply(Vector4 value, in ModifierContext context)
    {
        if (_adaptive) return base.Apply(value, context);   // a stick: X and Y (ApplyXyz), the rest passes through
        float lower = LowerOf(context);
        if (context.Kind == ActionValueKind.Quaternion)
        {
            // Small rotations are ignored and the rest rescaled, on the rotation angle.
            float angle = ActionValue.MagnitudeOf(context.Kind, value);
            if (angle <= 0f) return Vector4.Zero;
            float remapped = Remap(angle, lower);
            return remapped == 0f ? Vector4.Zero : ActionValue.ScaleRotation(value, remapped / angle);
        }
        return ApplyFixed(value, lower);
    }

    // The fixed (not adaptive) deadzone, axial or radial, on all four components (W stays zero for fewer).
    [IgnoreMember]
    private Vector4 ApplyFixed(Vector4 value, float lower)
    {
        if (Shape == DeadzoneShape.Axial)
            return new Vector4(Remap(value.X, lower), Remap(value.Y, lower), Remap(value.Z, lower), Remap(value.W, lower));
        float length = value.Length();
        if (length <= 0f) return Vector4.Zero;
        return value / length * Remap(length, lower);
    }

    private float LowerOf(in ModifierContext context)
        => ModifierMath.FiniteOr(!string.IsNullOrEmpty(LowerSetting) && context.Player != null ? (float)context.Player.GetSetting(LowerSetting, Lower) : Lower, 0f);

    [IgnoreMember]
    private float Remap(float v, float lower)
    {
        float magnitude = Mathf.Abs(v);
        if (magnitude == 0f || magnitude < lower) return 0f;
        float upper = ModifierMath.FiniteOr(Upper, 1f);
        if (Shape == DeadzoneShape.Radial && !RescaleRadial) return Mathf.Sign(v) * Mathf.Clamp(magnitude, 0f, Mathf.Max(0f, upper));
        float range = upper - lower;
        float scaled = range <= 0f ? 1f : Mathf.Clamp((magnitude - lower) / range, 0f, 1f);
        return Mathf.Sign(v) * scaled;
    }

    // The adaptive deadzone, reached only through base.Apply: Apply handles the fixed one itself.
    internal override Vector3 ApplyXyz(Vector3 value, in ModifierContext context)
    {
        value = ModifierMath.Finite(value);   // a broken reading is no reading: it never moves the learned centre
        var m = context.Memory;   // Previous4: (centre x, centre y, jitter, rest time) · Previous: last reading
        var v = new Vector2(value.X, value.Y);
        var center = new Vector2(m.Previous4.X, m.Previous4.Y);
        float jitter = m.Previous4.Z;
        float rest = m.Previous4.W;
        if (context.Delta > 0)
        {
            var last = new Vector2(m.Previous.X, m.Previous.Y);
            bool resting = v.Length() <= LearnRadius && (!m.HasPrevious || (v - last).Length() <= StillThreshold);
            rest = resting ? rest + (float)context.Delta : 0f;
            m.Previous = new Vector3(v.X, v.Y, 0f);
            m.HasPrevious = true;
            if (!FreezeLearning && rest >= RestSeconds)
            {
                float k = 1f - Mathf.Exp(-LearnRate * (float)context.Delta);
                center += (v - center) * k;
                if (center.Length() > MaxCenterOffset) center = center.Normalized() * MaxCenterOffset;
                float spread = (v - center).Length();
                // Jitter rises quickly to a new spread and falls slowly.
                jitter += (spread - jitter) * (spread > jitter ? Mathf.Min(1f, k * 8f) : k);
            }
            m.Previous4 = new Vector4(center.X, center.Y, jitter, rest);
        }
        float deadzone = CurrentDeadzone(m);
        var offset = v - center;
        float length = offset.Length();
        if (length <= deadzone) return new Vector3(0f, 0f, value.Z);
        float scaled = Mathf.Min(1f, (length - deadzone) / Mathf.Max(1e-4f, Upper - deadzone));
        var result = offset / length * scaled;
        return new Vector3(result.X, result.Y, value.Z);
    }

    /// <inheritdoc/>
    public override ValueField SupportedFieldsFor(ActionValueKind kind) => kind switch
    {
        ActionValueKind.Pose2D or ActionValueKind.Pose3D => ValueField.Velocity | ValueField.AngularVelocity,
        ActionValueKind.TouchContact => ValueField.Delta | ValueField.Velocity | ValueField.Pressure,
        ActionValueKind.PenSample => ValueField.Delta | ValueField.Pressure,   // a pen sample has no velocity
        _ => base.SupportedFieldsFor(kind),
    };

    /// <inheritdoc/>
    [IgnoreMember]
    protected override ValueField StructuredFields => ValueField.AngularVelocity | ValueField.Delta | ValueField.Pressure | ValueField.Velocity;

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        bool shown = property["name"].AsString() switch
        {
            nameof(Shape) or nameof(Lower) or nameof(LowerSetting) => !_adaptive,
            nameof(RescaleRadial) => !_adaptive && Shape == DeadzoneShape.Radial,
            nameof(MinDeadzone) or nameof(MaxDeadzone) or nameof(LearnRadius) or nameof(LearnRate) or nameof(Margin)
                or nameof(RestSeconds) or nameof(StillThreshold) or nameof(MaxCenterOffset) or nameof(FreezeLearning) => _adaptive,
            _ => true,
        };
        PropertyVisibility.ShowIf(property, shown);
    }
}
