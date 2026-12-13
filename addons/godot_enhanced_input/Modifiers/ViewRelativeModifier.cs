using Godot;

namespace GodotEnhancedInput;

/// <summary>What <see cref="ViewRelativeModifier"/> turns directions with.</summary>
public enum RelativeTo
{
    /// <summary>The user's view: its camera, or <see cref="InputUserView.BasisOverride"/>.</summary>
    View,
    /// <summary>
    /// The first node in a group (<see cref="ViewRelativeModifier.Group"/>): a Node3D's orientation (a vehicle, the
    /// character's facing), or a Node2D's rotation for 2D values.
    /// </summary>
    NodeInGroup,
}

/// <summary>
/// Rotates a world direction by the user's view (its camera, or <see cref="InputUserView.BasisOverride"/>), or by a
/// node's orientation, so "forward" means "away from the camera" (or "where the ship points"). With
/// <see cref="YawOnly"/>, only the heading is used and the result stays on the ground plane. Usually placed after
/// <see cref="WorldAxesModifier"/>. A Node2D turns a 2D value by its rotation.
/// </summary>
[Tool]
[BuiltInStage("Axes and space", "Turns a direction with the camera or a node: forward is away from it.")]
public partial class ViewRelativeModifier : InputModifier
{
    [IgnoreMember]
    private RelativeTo _relativeTo = RelativeTo.View;

    /// <summary>What directions are turned with: the view, or a node.</summary>
    [Export]
    public RelativeTo RelativeTo
    {
        get => _relativeTo;
        set { _relativeTo = value; NotifyPropertyListChanged(); }
    }

    /// <summary>The group whose first node gives the orientation (NodeInGroup): "player", "vehicle"…</summary>
    [Export] public string Group { get; set; } = string.Empty;

    /// <summary>Use only the heading (movement stays on the ground).</summary>
    [Export] public bool YawOnly { get; set; } = true;

    /// <inheritdoc/>
    internal override Vector3 ApplyXyz(Vector3 value, in ModifierContext context)
    {
        Basis basis;
        if (_relativeTo == RelativeTo.NodeInGroup)
        {
            var node = !string.IsNullOrEmpty(Group) && context.Player is { } player && player.IsInsideTree()
                ? player.GetTree().GetFirstNodeInGroup(Group) : null;
            switch (node)
            {
                case Node2D node2D:
                {
                    var turned = new Vector2(value.X, value.Y).Rotated(node2D.GlobalRotation);
                    return new Vector3(turned.X, turned.Y, value.Z);
                }
                case Node3D node3D:
                    basis = node3D.GlobalBasis.Orthonormalized();
                    break;
                default:
                    return value;   // no such node (yet): unchanged
            }
        }
        else basis = context.Player?.GetViewBasis() ?? Basis.Identity;

        if (YawOnly)
        {
            // Heading of the forward (−Z) on the ground plane.
            var forward = -basis.Z;
            // Looking straight down, the view's up points forward; looking straight up, it points backward.
            if (Mathf.IsZeroApprox(forward.X) && Mathf.IsZeroApprox(forward.Z)) forward = forward.Y < 0f ? basis.Y : -basis.Y;
            float yaw = Mathf.Atan2(-forward.X, -forward.Z);
            basis = new Basis(Vector3.Up, yaw);
        }
        return basis * value;
    }

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        PropertyVisibility.HideIf(property, nameof(Group), _relativeTo != RelativeTo.NodeInGroup);
    }
}
