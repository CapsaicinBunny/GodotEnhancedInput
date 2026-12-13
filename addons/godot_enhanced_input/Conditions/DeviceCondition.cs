using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// True while the user's last used device is of a kind — "using a controller", "on the touchscreen" — and,
/// optionally, of a controller family ("a DualSense").
/// </summary>
[Tool]
[BuiltInStage("Player", "The device in use (a controller, a PlayStation controller).")]
public partial class DeviceCondition : InputCondition
{
    /// <summary>The kind of device the user must be using.</summary>
    [Help("The kind of device the player must be using (the one used last): Joypad, KeyboardMouse, Touch…")]
    [Export] public DeviceKind Kind { get; set; } = DeviceKind.Joypad;

    /// <summary>When set, the device must also be of this family (<see cref="ControllerFamily.Unknown"/>: any).</summary>
    [Help("Also a controller family (PlayStation, Xbox, Nintendo…). Unknown: any controller.")]
    [Export] public ControllerFamily Family { get; set; } = ControllerFamily.Unknown;

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context)
    {
        var player = context.Player;
        if (player == null || player.LastDeviceKind != Kind) return false;
        return Family == ControllerFamily.Unknown || player.CurrentDevice?.Family == Family;
    }

    /// <inheritdoc/>
    public override string Describe() => Family == ControllerFamily.Unknown ? $"{Kind} in use" : $"{Family} in use";
}
