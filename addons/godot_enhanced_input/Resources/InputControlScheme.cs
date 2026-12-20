using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>
/// A way of playing — "Keyboard &amp; mouse", "Gamepad", "Touch", "Wheel &amp; pedals", "Flight stick &amp;
/// throttle" — described by the device kinds it needs and may use, the binding groups it turns on,
/// and default settings (sensitivities, deadzones) for it. A user has a list of schemes and one
/// active scheme; it switches automatically to the scheme that fits the device the user last used,
/// unless the scheme is locked.
/// </summary>
[Tool]
public partial class InputControlScheme : Resource
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="InputControlScheme"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    public InputControlScheme() => ScriptRetention.EnsureOwnScript(this);

    /// <summary>Name for menus and logs.</summary>
    [Export] public string Name { get; set; } = string.Empty;

    /// <summary>Stable identifier (falls back to <see cref="Name"/>).</summary>
    [Export]
    public string Id
    {
        get => string.IsNullOrEmpty(_id) ? Name : _id;
        set => _id = value ?? string.Empty;
    }

    private string _id = string.Empty;

    /// <summary>Device kinds the scheme cannot work without (it is only chosen automatically when they are available).</summary>
    [Export] public DeviceKinds RequiredDevices { get; set; }

    /// <summary>
    /// Device roles that must each be present among the devices the user can use — e.g. Wheel and
    /// Pedals as two separate devices, or FlightStick and Throttle.
    /// </summary>
    [Export] public DeviceRoles RequiredRoles { get; set; }

    /// <summary>Capabilities at least one usable device must offer (e.g. motion sensors for gyro aiming).</summary>
    [Export] public ControllerFeatures RequiredFeatures { get; set; }

    /// <summary>
    /// Device kinds the scheme can also use (a pen beside the mouse, motion sensors): using one of them while this scheme is
    /// active keeps it, instead of switching to a scheme that <see cref="SwitchOn"/> lists that kind.
    /// </summary>
    [Export] public DeviceKinds OptionalDevices { get; set; }

    /// <summary>
    /// Binding groups active in this scheme. A binding with groups is evaluated only when one of them is
    /// active; a binding without groups is always evaluated.
    /// </summary>
    [Export] public string[] Groups { get; set; } = System.Array.Empty<string>();

    /// <summary>Using one of these device kinds switches an unlocked user to this scheme.</summary>
    [Export] public DeviceKinds SwitchOn { get; set; }

    /// <summary>Default values of settings while this scheme is active (a profile setting still wins).</summary>
    [Export] public Dictionary<string, double> SettingDefaults { get; set; } = new();

    /// <summary>Whether a binding group is active in this scheme.</summary>
    [IgnoreMember]
    public bool HasGroup(string group)
    {
        foreach (var g in Groups)
            if (string.Equals(g, group, System.StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Whether a binding with these groups is evaluated in this scheme.</summary>
    [IgnoreMember]
    public bool Allows(string[] bindingGroups)
    {
        if (bindingGroups == null || bindingGroups.Length == 0) return true;
        foreach (var g in bindingGroups)
            if (HasGroup(g)) return true;
        return false;
    }

    /// <summary>Creates a scheme in code.</summary>
    [IgnoreMember]
    public static InputControlScheme Create(string name, DeviceKinds required, string[] groups, DeviceKinds switchOn = DeviceKinds.None)
        => new() { Name = name, RequiredDevices = required, Groups = groups ?? System.Array.Empty<string>(), SwitchOn = switchOn };

    /// <inheritdoc/>
    public override string ToString() => string.IsNullOrEmpty(Name) ? "InputControlScheme" : Name;
}
