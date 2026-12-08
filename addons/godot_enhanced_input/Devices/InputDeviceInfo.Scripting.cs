namespace GodotEnhancedInput;

// The supported GDScript names of InputDeviceInfo (api-proposal.md §5). `is_connected` is Godot's own signal
// query on every object, so the device's connection state is `is_device_connected`.
public sealed partial class InputDeviceInfo
{
    /// <summary>GDScript: the stable id ("keyboard_mouse", "joypad:…", "xr:0").</summary>
    public string get_id() => Id;

    /// <summary>GDScript: the device family (<see cref="InputDeviceKind"/>).</summary>
    public InputDeviceKind get_kind() => Kind;

    /// <summary>GDScript: whether the device is a joypad.</summary>
    public bool is_joypad() => IsJoypad;

    /// <summary>GDScript: the current joypad or backend index (−1 for keyboard, touch and pen).</summary>
    public int get_index() => Index;

    /// <summary>GDScript: the device's own name.</summary>
    public string get_name() => Name;

    /// <summary>GDScript: a name for menus.</summary>
    public string get_display_name() => DisplayName;

    /// <summary>GDScript: the joypad GUID or backend identity.</summary>
    public string get_guid() => Guid;

    /// <summary>GDScript: the hardware serial, when known.</summary>
    public string get_serial() => Serial;

    /// <summary>GDScript: a backend device's type ("xr", "wheel"…).</summary>
    public string get_device_type() => DeviceType;

    /// <summary>GDScript: what the device is for (<see cref="DeviceRole"/>).</summary>
    public DeviceRole get_role() => Role;

    /// <summary>GDScript: whether the device is connected now.</summary>
    public bool is_device_connected() => IsDeviceConnected;
}
