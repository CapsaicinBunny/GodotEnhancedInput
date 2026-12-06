using Godot;

namespace GodotEnhancedInput;

/// <summary>How <see cref="CombineModifier"/> uses the other action.</summary>
public enum CombineOperation
{
    /// <summary>Times the other action's strength (0…1 for a trigger): an analog sprint, aim-down-sights slowing the look.</summary>
    Multiply,
    /// <summary>Plus the other action's value: an offset, a second stick nudging the first.</summary>
    Add,
    /// <summary>Between this value and the other action's, by <see cref="CombineModifier.Weight"/> (0: this, 1: the other).</summary>
    Blend,
    /// <summary>Per component, whichever of the two is stronger.</summary>
    Strongest,
    /// <summary>This value only while the other action is triggered, else zero.</summary>
    Gate,
    /// <summary>Zero while the other action is triggered, else this value.</summary>
    Block,
}

/// <summary>
/// Combines the value with another action's: scaled by its strength, offset by it, blended with it, the stronger of the
/// two, or passed only while it is triggered (or only while it is not). The other action is read as it stands at that
/// moment of the tick (its action is evaluated at every step, as for chords). Rotations: Multiply scales the turn, Add
/// composes the two, Blend turns part of the way.
/// </summary>
[Tool]
public partial class CombineModifier : InputModifier
{
    private CombineOperation _operation = CombineOperation.Multiply;

    /// <summary>The other action.</summary>
    [Export] public EnhancedInputAction Action { get; set; }

    /// <summary>What is done with it.</summary>
    [Export]
    public CombineOperation Operation
    {
        get => _operation;
        set { _operation = value; NotifyPropertyListChanged(); }
    }

    /// <summary>How much of the other action's value (Blend): 0 keeps this value, 1 takes the other's.</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float Weight { get; set; } = 0.5f;

    /// <inheritdoc/>
    public override bool ReadsOtherActions => Action != null;

    /// <inheritdoc/>
    public override Vector4 Apply(Vector4 value, in ModifierContext context)
    {
        var player = context.Player;
        bool rotation = context.Kind == ActionValueKind.Quaternion;
        // No other action (or no player): it gives nothing and is never triggered. The other action as of this step,
        // whichever is listed first.
        var state = Action != null ? player?.GetStateThisTick(Action) : null;
        var other = state?.Value ?? ActionValue.Zero(ActionValueKind.Axis1D);
        bool triggered = state != null && state.IsTriggered;
        var theirs = ActionValue.Shape(context.Kind, other.Raw);
        switch (_operation)
        {
            case CombineOperation.Multiply:
                return rotation ? ActionValue.ScaleRotation(value, other.Magnitude) : value * other.Magnitude;
            case CombineOperation.Add:
                if (!rotation) return value + theirs;
                if (theirs == Vector4.Zero) return value;
                return value == Vector4.Zero ? theirs : ActionValue.FromQuaternion(ActionValue.ToQuaternion(value) * ActionValue.ToQuaternion(theirs));
            case CombineOperation.Blend:
            {
                float w = Mathf.Clamp(Weight, 0f, 1f);
                if (!rotation) return value.Lerp(theirs, w);
                return ActionValue.FromQuaternion(ActionValue.ToQuaternion(value).Slerp(ActionValue.ToQuaternion(theirs), w));
            }
            case CombineOperation.Strongest:
                if (rotation) return ActionValue.MagnitudeOf(context.Kind, theirs) > ActionValue.MagnitudeOf(context.Kind, value) ? theirs : value;
                return new Vector4(Stronger(value.X, theirs.X), Stronger(value.Y, theirs.Y), Stronger(value.Z, theirs.Z), Stronger(value.W, theirs.W));
            case CombineOperation.Gate:
                return triggered ? value : Vector4.Zero;
            default:
                return triggered ? Vector4.Zero : value;
        }
    }

    private static float Stronger(float a, float b) => Mathf.Abs(b) > Mathf.Abs(a) ? b : a;

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        if (property["name"].AsString() == nameof(Weight) && _operation != CombineOperation.Blend)
            property["usage"] = (int)PropertyUsageFlags.NoEditor;
    }
}
