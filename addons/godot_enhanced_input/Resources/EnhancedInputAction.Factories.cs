using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Factories for actions of each value kind (<c>EnhancedInputAction.Button("jump")</c>). Reading an action is a user's
/// (<see cref="InputUser.IsTriggered"/>, <see cref="InputUser.Read{T}"/>): an action asks nobody about itself.
/// </summary>
public partial class EnhancedInputAction
{
    /// <summary>An on/off action ("jump", "fire").</summary>
    [IgnoreMember]
    public static EnhancedInputAction Button(string name) => Create(name, ActionValueKind.Digital);

    /// <summary>A one-axis action ("throttle", "zoom").</summary>
    [IgnoreMember]
    public static EnhancedInputAction Axis(string name) => Create(name, ActionValueKind.Axis1D);

    /// <summary>A two-axis action ("move", "look").</summary>
    [IgnoreMember]
    public static EnhancedInputAction Axis2D(string name) => Create(name, ActionValueKind.Axis2D);

    /// <summary>A three-axis action ("fly", a tracked position).</summary>
    [IgnoreMember]
    public static EnhancedInputAction Axis3D(string name) => Create(name, ActionValueKind.Axis3D);

    /// <summary>A rotation action (a controller's or the headset's orientation), read as a quaternion.</summary>
    [IgnoreMember]
    public static EnhancedInputAction Rotation(string name) => Create(name, ActionValueKind.Quaternion);

    /// <summary>A whole-number action ("gear", "fingers").</summary>
    [IgnoreMember]
    public static EnhancedInputAction Integer(string name) => Create(name, ActionValueKind.Integer);

    /// <summary>A multi-position action ("gear_select", "fire_mode") with options by id, in order.</summary>
    [IgnoreMember]
    public static EnhancedInputAction Enum(string name, params string[] optionIds)
    {
        var action = Create(name, ActionValueKind.Enum);
        foreach (var id in optionIds ?? System.Array.Empty<string>()) action.Options.Add(InputEnumOption.Create(id));
        return action;
    }

    /// <summary>A tracked 3D pose action (an XR controller, the headset).</summary>
    [IgnoreMember]
    public static EnhancedInputAction Pose(string name) => Create(name, ActionValueKind.Pose3D);

    /// <summary>A 2D pose action (position and heading).</summary>
    [IgnoreMember]
    public static EnhancedInputAction Pose2D(string name) => Create(name, ActionValueKind.Pose2D);

    /// <summary>A ray action (gaze, pointing, aiming).</summary>
    [IgnoreMember]
    public static EnhancedInputAction Ray(string name) => Create(name, ActionValueKind.Ray3D);

    /// <summary>A touch-contact action (one finger as a coherent sample).</summary>
    [IgnoreMember]
    public static EnhancedInputAction Contact(string name) => Create(name, ActionValueKind.TouchContact);

    /// <summary>A pen action (pen samples while drawing).</summary>
    [IgnoreMember]
    public static EnhancedInputAction Pen(string name) => Create(name, ActionValueKind.PenSample);

    /// <summary>A skeleton action (a tracked hand or body).</summary>
    [IgnoreMember]
    public static EnhancedInputAction Skeleton(string name) => Create(name, ActionValueKind.Skeleton);

    /// <summary>A custom action (a third-party device's own record).</summary>
    [IgnoreMember]
    public static EnhancedInputAction Custom(string name) => Create(name, ActionValueKind.Custom);
}
