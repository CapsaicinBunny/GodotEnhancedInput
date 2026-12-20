using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

public partial class EnhancedInput
{
    /// <summary>
    /// Raised when a device connects or disconnects, after the users' devices follow the change (a user's
    /// <see cref="InputUser.DeviceLost"/> and <see cref="InputUser.DeviceRegained"/> say what it means for that user).
    /// </summary>
    [Signal] public delegate void DeviceConnectionChangedEventHandler(InputDeviceInfo device, bool connected);

    // A device came or went: every user's prompts may name it (its style, its profile's button names) differently now.
    [IgnoreMember]
    private void RaiseDeviceConnectionChanged(InputDeviceInfo device, bool connected)
    {
        var open = _world.Open;
        for (int i = 0; i < open.Count; i++) open[i].Runtime?.InvalidatePrompts();
        this.EmitAndRelease(SignalName.DeviceConnectionChanged, device, connected);
    }

    /// <summary>Profiles for wheels, pedals, flight sticks and other devices (first match wins).</summary>
    [Export] public Godot.Collections.Array<DeviceProfile> DeviceProfiles { get; set; } = new();

    private readonly List<InputDeviceInfo> _devices = new();

    // Whether a device object is one of this host's (another host's can carry the same index or id).
    [IgnoreMember]
    internal bool IsOwnDevice(InputDeviceInfo device) => device != null && _devices.Contains(device);
    private readonly List<InputBackend> _backends = new();
    [IgnoreMember]
    private bool _builtinDevicesAdded;

    /// <summary>Every device known so far, connected or not: keyboard and mouse, touchscreen, pen, joypads, backend devices.</summary>
    public IReadOnlyList<InputDeviceInfo> Devices
    {
        get
        {
            EnsureBuiltinDevices();
            return _devices;
        }
    }

    private readonly List<int> _connectedJoypads = new();
    [IgnoreMember]
    private bool _connectedJoypadsValid;
    [IgnoreMember]
    private double _joypadCheckTimer;

    /// <summary>The joypad indices connected now (cached; refreshed on connection changes and checked every few seconds).</summary>
    internal List<int> ConnectedJoypads
    {
        get
        {
            if (!_connectedJoypadsValid)
            {
                _connectedJoypads.Clear();
                foreach (var d in Input.GetConnectedJoypads()) _connectedJoypads.Add(d);
                _connectedJoypadsValid = true;
            }
            return _connectedJoypads;
        }
    }

    /// <summary>The backends added with <see cref="AddBackend"/>.</summary>
    public IReadOnlyList<InputBackend> Backends => _backends;

    [IgnoreMember]
    private void EnsureBuiltinDevices()
    {
        if (_builtinDevicesAdded) return;
        _builtinDevicesAdded = true;
        _devices.Add(new InputDeviceInfo("keyboard_mouse", InputDeviceKind.KeyboardMouse, -1, "Keyboard and mouse") { Role = DeviceRole.KeyboardMouse });
        _devices.Add(new InputDeviceInfo("touch", InputDeviceKind.Touch, -1, "Touchscreen") { Role = DeviceRole.Touchscreen, IsDeviceConnected = DisplayServer.IsTouchscreenAvailable() });
        _devices.Add(new InputDeviceInfo("pen", InputDeviceKind.Pen, -1, "Pen") { Role = DeviceRole.Pen });
        foreach (var index in Input.GetConnectedJoypads())
        {
            _godotJoypads.Add(index);
            ConnectJoypadRecord(index, ReadJoypad(index, GuidOf(index), null, null), out _, out _);
        }
    }

    /// <summary>The device with an id, or null.</summary>
    [IgnoreMember]
    public InputDeviceInfo GetDevice(string id)
    {
        EnsureBuiltinDevices();
        foreach (var device in _devices)
            if (device.Id == id) return device;
        return null;
    }

    /// <summary>The joypad device currently at a Godot device index, or null.</summary>
    [IgnoreMember]
    public InputDeviceInfo GetJoypadDevice(int index)
    {
        EnsureBuiltinDevices();
        InputDeviceInfo found = null;
        foreach (var device in _devices)
            if (device.Kind == InputDeviceKind.Joypad && device.Index == index && (found == null || device.IsDeviceConnected)) found = device;
        return found;
    }

    [IgnoreMember]
    private DeviceProfile FindProfile(string name, string guid, string serial = null) => DeviceProfile.Find(DeviceProfiles, name, guid, serial);

    /// <summary>
    /// The device a raw channel belongs to: a joypad (by index), the keyboard and mouse, touch, the pen, or a
    /// backend device. Null when the channel names no device (an "any pad" channel, a virtual control).
    /// </summary>
    internal InputDeviceInfo GetDeviceForChannel(SourceKey channel)
    {
        EnsureBuiltinDevices();
        if (channel.IsKeyboardMouse) return GetDevice("keyboard_mouse");
        switch (channel.Kind)
        {
            case RawKind.JoyButton:
            case RawKind.JoyAxis:
            case RawKind.JoyTouchpad:
                return channel.Device >= 0 ? GetJoypadDevice(channel.Device) : null;
            case RawKind.Motion:
                return channel.Device == SourceKey.Handheld ? GetDevice("touch") : channel.Device >= 0 ? GetJoypadDevice(channel.Device) : null;
            case RawKind.DeviceControl:
            {
                var name = channel.Name ?? string.Empty;
                int slash = name.IndexOf('/');
                return slash > 0 && channel.Device >= 0 ? GetCustomDevice(name.AsSpan(0, slash), channel.Device) : null;
            }
            case RawKind.TouchPressed:
            case RawKind.TouchPosition:
            case RawKind.TouchDrag:
            case RawKind.TouchPressure:
            case RawKind.TouchVelocity:
            case RawKind.TouchCount:
            case RawKind.Gesture:
                return GetDevice("touch");
            case RawKind.PenPressure:
            case RawKind.PenTilt:
            case RawKind.PenEraser:
                return GetDevice("pen");
            default:
                return null;
        }
    }

    // ------------------------------------------------------------------
    //  Custom backends
    // ------------------------------------------------------------------

    /// <summary>A copy of a joypad axis event with the device profile's calibration and inversion applied, or the event itself.</summary>
    [IgnoreMember]
    private InputEvent ApplyDeviceProfile(InputEvent @event)
    {
        if (@event is not InputEventJoypadMotion motion || DeviceProfiles.Count == 0) return @event;
        var profile = GetJoypadDevice(motion.Device)?.Profile;
        if (profile == null) return @event;
        var adjusted = (InputEventJoypadMotion)motion.Duplicate();
        adjusted.AxisValue = profile.AdjustAxis((int)motion.Axis, motion.AxisValue);
        return adjusted;
    }
}
