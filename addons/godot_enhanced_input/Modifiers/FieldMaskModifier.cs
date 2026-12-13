using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Drops fields of a structured value (a pose's rotation, a contact's pressure, a ray's origin): they read as zero, and
/// their tracking flag is cleared (a pose without its rotation reads as position-only). For structured actions only;
/// it works on the whole value, so its <see cref="InputModifier.Field"/> does not matter.
/// </summary>
[Tool]
[BuiltInStage("Axes and space", "Drops fields of a pose, ray, touch or pen sample (rotation, pressure…).")]
public partial class FieldMaskModifier : InputModifier
{
    /// <summary>The fields dropped.</summary>
    [Export(PropertyHint.Flags, "Primary,Position,Rotation,Direction,Origin,Velocity,Angular Velocity,Delta,Pressure,Tilt,Heading,Lane 1,Lane 2,Lane 3")]
    public ValueField Fields { get; set; } = ValueField.Rotation;

    /// <summary>The value with <see cref="Fields"/> dropped (fields the kind does not have are ignored).</summary>
    internal ActionValue ApplyTo(ActionValue value)
    {
        if (!Enabled || Fields == ValueField.None) return value;
        var kind = value.Kind;
        var flags = value.Flags;
        for (int bit = 0; bit < 16; bit++)
        {
            var field = (ValueField)(1 << bit);
            if ((Fields & field) == 0) continue;
            var resolved = ValueFields.Resolve(kind, field);
            if (!ValueFields.Has(kind, resolved)) continue;
            value = value.WithField(resolved, Vector4.Zero);
            flags &= ~TrackedFlagOf(resolved);
        }
        return flags == value.Flags ? value : value.WithFlags(flags);
    }

    [IgnoreMember]
    private static ActionValueFlags TrackedFlagOf(ValueField field) => field switch
    {
        ValueField.Position or ValueField.Origin => ActionValueFlags.PositionTracked,
        ValueField.Rotation or ValueField.Heading or ValueField.Direction => ActionValueFlags.RotationTracked,
        ValueField.Velocity => ActionValueFlags.LinearVelocityTracked,
        ValueField.AngularVelocity => ActionValueFlags.AngularVelocityTracked,
        _ => ActionValueFlags.None,
    };

    /// <inheritdoc/>
    public override ValueField SupportedFieldsFor(ActionValueKind kind)
        => ValueFields.IsStructured(kind) || kind == ActionValueKind.Custom ? ValueFields.Of(kind) | ValueField.Primary : ValueField.None;
}
