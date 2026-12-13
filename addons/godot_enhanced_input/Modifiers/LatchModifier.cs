using Godot;

namespace GodotEnhancedInput;

/// <summary>What <see cref="LatchModifier"/> keeps.</summary>
public enum LatchMode
{
    /// <summary>
    /// The last value that was not zero, once the input returns to zero: a facing direction that stays after the stick
    /// is let go (forgotten after <see cref="LatchModifier.ForgetAfter"/> seconds when that is set).
    /// </summary>
    LastNonZero,
    /// <summary>
    /// The strongest recent value: held for <see cref="LatchModifier.HoldSeconds"/>, then falling towards the input at
    /// <see cref="LatchModifier.DecayRate"/> per second — a charge meter, a hit's strength.
    /// </summary>
    Peak,
    /// <summary>
    /// While <see cref="LatchModifier.Action"/> is triggered, the value the input had when it began (sample and hold:
    /// lock an aim while a button is held); otherwise the input as it is.
    /// </summary>
    Sample,
}

/// <summary>
/// Keeps a value: the last one that was not zero, the strongest recent one (held, then decaying), or the one the input
/// had when another action began (held while it is triggered). Memory is kept per binding and user.
/// </summary>
[Tool]
[BuiltInStage("Other actions and logic", "Keeps the last non-zero value, the recent peak, or a sample while held.")]
public partial class LatchModifier : InputModifier
{
    [IgnoreMember]
    private LatchMode _mode = LatchMode.LastNonZero;

    /// <summary>What is kept.</summary>
    [Export]
    public LatchMode Mode
    {
        get => _mode;
        set { _mode = value; NotifyPropertyListChanged(); }
    }

    /// <summary>Forget the kept value after this long at zero (LastNonZero); 0 keeps it until the input moves again.</summary>
    [Export(PropertyHint.Range, "0,30,0.05,or_greater,suffix:s")] public float ForgetAfter { get; set; }

    /// <summary>How long a peak is held before it falls (Peak).</summary>
    [Export(PropertyHint.Range, "0,10,0.05,or_greater,suffix:s")] public float HoldSeconds { get; set; } = 0.5f;

    /// <summary>How fast a held peak falls towards the input after the hold, per second (Peak).</summary>
    [Export(PropertyHint.Range, "0,100,0.05,or_greater,suffix:/s")] public float DecayRate { get; set; } = 2f;

    /// <summary>While this action is triggered, the value it began with is kept (Sample).</summary>
    [Export] public EnhancedInputAction Action { get; set; }

    /// <inheritdoc/>
    public override bool ReadsOtherActions => (_mode == LatchMode.Sample && Action != null) || BuiltInTypes.MayReadOtherActions(this);

    /// <inheritdoc/>
    public override Vector4 Apply(Vector4 value, in ModifierContext context)
    {
        value = ModifierMath.Finite(value);   // a broken sample counts as zero: it is never kept
        var m = context.Memory;   // Previous4: the kept value · Previous.X: seconds since it was kept
        float dt = (float)context.Delta;
        switch (_mode)
        {
            case LatchMode.LastNonZero:
                if (value != Vector4.Zero)
                {
                    m.Previous4 = value;
                    m.Previous = Vector3.Zero;
                    m.HasPrevious = true;
                    return value;
                }
                if (!m.HasPrevious) return value;
                m.Previous.X += dt;
                if (ForgetAfter > 0f && m.Previous.X >= ForgetAfter)
                {
                    m.HasPrevious = false;
                    return value;
                }
                return m.Previous4;

            case LatchMode.Peak:
            {
                float now = ActionValue.MagnitudeOf(context.Kind, value);
                if (!m.HasPrevious || now >= ActionValue.MagnitudeOf(context.Kind, m.Previous4))
                {
                    m.Previous4 = value;
                    m.Previous = Vector3.Zero;
                    m.HasPrevious = true;
                    return value;
                }
                m.Previous.X += dt;
                if (m.Previous.X > HoldSeconds)
                    m.Previous4 = context.Kind == ActionValueKind.Quaternion ? value : MoveToward(m.Previous4, value, Mathf.Max(0f, DecayRate) * dt);
                return m.Previous4;
            }

            default:
            {
                bool held = Action != null && context.Player?.GetStateThisTick(Action) is { IsTriggered: true };   // as of this step
                if (!held)
                {
                    m.HasPrevious = false;
                    return value;
                }
                if (!m.HasPrevious)
                {
                    m.Previous4 = value;
                    m.HasPrevious = true;
                }
                return m.Previous4;
            }
        }
    }

    [IgnoreMember]
    private static Vector4 MoveToward(Vector4 from, Vector4 to, float step)
    {
        var gap = to - from;
        float length = gap.Length();
        return length <= step || length <= 1e-6f ? to : from + gap / length * step;
    }

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        bool shown = property["name"].AsString() switch
        {
            nameof(ForgetAfter) => _mode == LatchMode.LastNonZero,
            nameof(HoldSeconds) or nameof(DecayRate) => _mode == LatchMode.Peak,
            nameof(Action) => _mode == LatchMode.Sample,
            _ => true,
        };
        PropertyVisibility.ShowIf(property, shown);
    }
}
