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

    /// <summary>GDScript: the index the device had before its last disconnect, −1 if it never moved (<see cref="PreviousIndex"/>).</summary>
    public int get_previous_index() => PreviousIndex;

    /// <summary>GDScript: how many times the device has (re)connected (<see cref="ConnectionCount"/>).</summary>
    public int get_connection_count() => ConnectionCount;

    /// <summary>GDScript: when the device last connected, in engine milliseconds (<see cref="ConnectedAtMs"/>).</summary>
    public ulong get_connected_at_ms() => ConnectedAtMs;

    /// <summary>GDScript: the pad's model however it is connected (<see cref="ModelKey"/>), or "".</summary>
    public string get_model_key() => ModelKey;

    /// <summary>GDScript: the matching <see cref="DeviceProfile"/>, or null.</summary>
    public DeviceProfile get_profile() => Profile;

    /// <summary>GDScript: which controller this is (<see cref="ControllerFamily"/>).</summary>
    public ControllerFamily get_family() => Family;

    /// <summary>GDScript: the button-label style for prompts (<see cref="JoypadStyle"/>).</summary>
    public JoypadStyle get_style() => Style;

    /// <summary>GDScript: what can be used through Godot on the device now (<see cref="ControllerFeatures"/> flags).</summary>
    public ControllerFeatures get_features() => Features;

    /// <summary>GDScript: what the controller has in hardware (<see cref="ControllerFeatures"/> flags).</summary>
    public ControllerFeatures get_hardware_features() => HardwareFeatures;

    /// <summary>GDScript: the USB vendor id (0 when unknown).</summary>
    public int get_vendor_id() => VendorId;

    /// <summary>GDScript: the USB product id (0 when unknown).</summary>
    public int get_product_id() => ProductId;

    /// <summary>GDScript: whether the device can vibrate (<see cref="CanVibrate"/>).</summary>
    public bool can_vibrate() => CanVibrate;

    /// <summary>GDScript: whether the device has a light that can be coloured (<see cref="HasLight"/>).</summary>
    public bool has_light() => HasLight;

    /// <summary>GDScript: whether the device has motion sensors (<see cref="HasMotionSensors"/>).</summary>
    public bool has_motion_sensors() => HasMotionSensors;
}
