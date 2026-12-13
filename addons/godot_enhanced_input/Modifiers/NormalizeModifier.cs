using Godot;

namespace GodotEnhancedInput;

/// <summary>What <see cref="NormalizeModifier"/> does with a vector's length.</summary>
public enum NormalizeMode
{
    /// <summary>Scales to unit length (or, with <see cref="NormalizeModifier.OnlyIfLonger"/>, shortens only vectors longer than 1).</summary>
    Unit,
    /// <summary>
    /// A round stick gate to a square (X and Y): a full diagonal reaches (1, 1), so diagonal movement is as fast on each
    /// axis as straight movement.
    /// </summary>
    CircleToSquare,
    /// <summary>A square stick gate (or keys) to a circle (X and Y): (1, 1) becomes (0.71, 0.71), so diagonals are not faster.</summary>
    SquareToCircle,
}

/// <summary>
/// Scales the value to unit length, so diagonals are not faster than straight lines. Vectors shorter
/// than <see cref="MinLength"/> become zero. With <see cref="OnlyIfLonger"/>, vectors up to length 1
/// are kept as they are and only longer ones are shortened. Or it changes a stick's gate shape (X and Y): a round gate
/// to a square, or a square one to a circle.
/// </summary>
[Tool]
[BuiltInStage("Response curves", "Scales to length 1 (diagonals not faster), or turns a round stick gate square or back.")]
public partial class NormalizeModifier : InputModifier
{
    [IgnoreMember]
    private NormalizeMode _mode = NormalizeMode.Unit;

    /// <summary>Unit length, or a stick's gate shape.</summary>
    [Export]
    public NormalizeMode Mode
    {
        get => _mode;
        set { _mode = value; NotifyPropertyListChanged(); }
    }

    /// <summary>Shorter vectors become zero.</summary>
    [Export] public float MinLength { get; set; } = 0.001f;

    /// <summary>Only shorten vectors longer than 1; keep shorter ones (Unit).</summary>
    [Export] public bool OnlyIfLonger { get; set; }

    /// <inheritdoc/>
    internal override Vector3 ApplyXyz(Vector3 value, in ModifierContext context)
    {
        if (_mode != NormalizeMode.Unit) return Gate(value);
        var unit = Unit(new Vector4(value.X, value.Y, value.Z, 0f));
        return new Vector3(unit.X, unit.Y, unit.Z);
    }

    /// <inheritdoc/>
    public override Vector4 Apply(Vector4 value, in ModifierContext context)
    {
        if (context.Kind == ActionValueKind.Quaternion)
            return ActionValue.IsZeroOf(context.Kind, value) ? Vector4.Zero : ActionValue.FromQuaternion(ActionValue.ToQuaternion(value));
        if (_mode != NormalizeMode.Unit)
        {
            var xyz = Gate(new Vector3(value.X, value.Y, value.Z));
            return new Vector4(xyz.X, xyz.Y, xyz.Z, value.W);
        }
        return Unit(value);
    }

    // Unit mode (a three-component value comes with W zero, which stays zero).
    [IgnoreMember]
    private Vector4 Unit(Vector4 value)
    {
        float length = value.Length();
        if (length == 0f || length < MinLength) return Vector4.Zero;
        if (OnlyIfLonger && length <= 1f) return value;
        return value / length;
    }

    // A round gate to a square or back, on X and Y (Z passes through).
    [IgnoreMember]
    private Vector3 Gate(Vector3 value)
    {
        var flat = new Vector2(value.X, value.Y);
        float length = flat.Length();
        if (length == 0f || length < MinLength) return new Vector3(0f, 0f, value.Z);
        float largest = Mathf.Max(Mathf.Abs(flat.X), Mathf.Abs(flat.Y));
        var shaped = _mode == NormalizeMode.CircleToSquare ? flat * (length / largest) : flat * (largest / length);
        return new Vector3(shaped.X, shaped.Y, value.Z);
    }

    /// <inheritdoc/>
    public override ValueField SupportedFieldsFor(ActionValueKind kind) => kind switch
    {
        ActionValueKind.Ray3D => ValueField.Direction,
        _ => base.SupportedFieldsFor(kind),
    };

    /// <inheritdoc/>
    [IgnoreMember]
    protected override ValueField StructuredFields => ValueField.Direction;

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        PropertyVisibility.HideIf(property, nameof(OnlyIfLonger), _mode != NormalizeMode.Unit);
    }
}
