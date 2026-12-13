using Godot;

namespace GodotEnhancedInput;

/// <summary>The component order produced by <see cref="SwizzleModifier"/>, read as "new X, new Y, new Z".</summary>
public enum SwizzleOrder
{
    /// <summary>Unchanged.</summary>
    XYZ,
    /// <summary>Swaps X and Y — e.g. to put a key (which feeds X) on the Y axis.</summary>
    YXZ,
    /// <summary>Swaps Y and Z.</summary>
    XZY,
    /// <summary>Swaps X and Z.</summary>
    ZYX,
    /// <summary>New X is old Y, new Y is old Z, new Z is old X.</summary>
    YZX,
    /// <summary>New X is old Z, new Y is old X, new Z is old Y.</summary>
    ZXY,
    /// <summary>All four components, as <see cref="SwizzleModifier.Components"/> picks them (W included).</summary>
    Custom,
}

/// <summary>
/// Reorders the components of the value. The named orders move X, Y and Z and leave W; <see cref="SwizzleOrder.Custom"/>
/// picks all four (<see cref="Components"/>).
/// </summary>
[Tool]
[BuiltInStage("Axes and space", "Reorders or swaps the axes (puts a key's X on Y).")]
public partial class SwizzleModifier : InputModifier
{
    /// <summary>The new order of the components.</summary>
    [Export]
    public SwizzleOrder Order
    {
        get => _order;
        set { _order = value; NotifyPropertyListChanged(); }
    }

    [IgnoreMember]
    private SwizzleOrder _order = SwizzleOrder.YXZ;

    /// <summary>
    /// For <see cref="SwizzleOrder.Custom"/>: where each new component comes from, as the old component's index
    /// (0 = X, 1 = Y, 2 = Z, 3 = W) — (3, 0, 1, 2) moves W to the front, (0, 1, 2, 2) copies Z into W. Any other number
    /// gives zero there: (0, 1, -1, -1) keeps X and Y and drops the rest.
    /// </summary>
    [Export] public Vector4I Components { get; set; } = new(0, 1, 2, 3);

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        PropertyVisibility.HideIf(property, nameof(Components), Order != SwizzleOrder.Custom);
    }

    /// <inheritdoc/>
    public override Vector4 Apply(Vector4 value, in ModifierContext context)
    {
        if (Order != SwizzleOrder.Custom) return base.Apply(value, context);
        return new Vector4(Pick(value, Components.X), Pick(value, Components.Y), Pick(value, Components.Z), Pick(value, Components.W));
    }

    [IgnoreMember]
    private static float Pick(Vector4 value, int index) => index switch { 0 => value.X, 1 => value.Y, 2 => value.Z, 3 => value.W, _ => 0f };

    /// <inheritdoc/>
    internal override Vector3 ApplyXyz(Vector3 v, in ModifierContext context) => Order switch
    {
        SwizzleOrder.YXZ => new Vector3(v.Y, v.X, v.Z),
        SwizzleOrder.XZY => new Vector3(v.X, v.Z, v.Y),
        SwizzleOrder.ZYX => new Vector3(v.Z, v.Y, v.X),
        SwizzleOrder.YZX => new Vector3(v.Y, v.Z, v.X),
        SwizzleOrder.ZXY => new Vector3(v.Z, v.X, v.Y),
        // The three-component form has no W: it reads as zero, and what lands in W is dropped.
        SwizzleOrder.Custom => new Vector3(Pick(v, Components.X), Pick(v, Components.Y), Pick(v, Components.Z)),
        _ => v,
    };

    [IgnoreMember]
    private static float Pick(Vector3 value, int index) => index switch { 0 => value.X, 1 => value.Y, 2 => value.Z, _ => 0f };
}
