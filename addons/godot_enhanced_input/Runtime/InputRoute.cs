using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Which devices a filter route selects (api-proposal.md §2.2 rule 4). A filter is a live rule, not a claim.</summary>
public enum DeviceFilter
{
    /// <summary>Every joypad that no route claims explicitly.</summary>
    AnyJoypad,
    /// <summary>Every joypad that no route claims explicitly and no other filter selects. Never conflicts.</summary>
    UnclaimedJoypads,
    /// <summary>Every XR device (the XR backend's) that no route claims explicitly.</summary>
    AnyXR,
    /// <summary>Every backend device (XR included) that no route claims explicitly.</summary>
    AnyBackendDevice,
}

/// <summary>
/// How events reach an <see cref="InputUser"/> (api-proposal.md §2.2). Immutable: every With… returns a new route.
/// A route claims a window (its keyboard, mouse, touch, pen and InputEventAction events), joypads and backend
/// devices named explicitly, and devices selected by a filter. It is exclusive unless it is <see cref="Shared"/>.
/// A <see cref="Manual"/> route receives nothing from Godot. Pointer regions and InputMap polling come later.
/// </summary>
[GlobalClass]
public sealed partial class InputRoute : RefCounted
{
    private static readonly InputDeviceInfo[] NoDevices = Array.Empty<InputDeviceInfo>();
    private InputDeviceInfo[] _devices = NoDevices;
    private bool _built;   // made by a factory below, not by Godot's parameterless constructor

    /// <summary>A route that receives nothing from Godot: only what is fed or injected through the user.</summary>
    public static InputRoute Manual() => new() { IsManual = true, _built = true };

    /// <summary>A window's keyboard, mouse, touch, pen and InputEventAction events, as the window receives them.</summary>
    /// <exception cref="ArgumentNullException">No window.</exception>
    public static InputRoute ForWindow(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return new InputRoute { Window = window, _built = true };
    }

    /// <summary>
    /// Joypads and backend devices, claimed explicitly. The keyboard, mouse, touch and pen are not claimed one by
    /// one: they come with a window (<see cref="ForWindow"/>).
    /// </summary>
    /// <exception cref="ArgumentException">A null device, or one that is not a joypad or a backend device.</exception>
    public static InputRoute ForDevices(params InputDeviceInfo[] devices)
        => new() { _devices = Checked(devices), _built = true };

    /// <summary>The devices a filter selects, re-evaluated as devices come and go and claims change.</summary>
    public static InputRoute ForDevices(DeviceFilter filter) => new() { Filter = filter, _built = true };

    /// <summary>Whether the route takes nothing from Godot.</summary>
    public bool IsManual { get; private init; }

    /// <summary>The window whose events the route claims, or null.</summary>
    public Window Window { get; private init; }

    /// <summary>The devices the route claims explicitly, in the order they were added.</summary>
    public IReadOnlyList<InputDeviceInfo> Devices => _devices;

    /// <summary>The filter that selects more devices, or null.</summary>
    public DeviceFilter? Filter { get; private init; }

    /// <summary>Whether the route's claims may overlap other shared claims (sharing is mutual, §2.2 rule 2).</summary>
    public bool IsShared { get; private init; }

    /// <summary>This route plus more devices, claimed explicitly.</summary>
    /// <exception cref="ArgumentException">A manual route, or a device that cannot be claimed (see <see cref="ForDevices(InputDeviceInfo[])"/>).</exception>
    public InputRoute WithDevices(params InputDeviceInfo[] devices)
    {
        if (IsManual) throw new ArgumentException("A manual route takes no devices.", nameof(devices));
        var added = new List<InputDeviceInfo>(_devices);
        foreach (var device in Checked(devices))
            if (!added.Contains(device)) added.Add(device);
        return Copy(added.ToArray());
    }

    /// <summary>This route without these devices (a device it does not claim is ignored).</summary>
    public InputRoute WithoutDevices(params InputDeviceInfo[] devices)
    {
        var kept = new List<InputDeviceInfo>(_devices);
        foreach (var device in devices ?? NoDevices) kept.Remove(device);
        return Copy(kept.ToArray());
    }

    /// <summary>This route with one device in place of another (the new one at the old one's place).</summary>
    /// <exception cref="ArgumentException">The route does not claim <paramref name="from"/>, or <paramref name="to"/> cannot be claimed.</exception>
    public InputRoute Replace(InputDeviceInfo from, InputDeviceInfo to)
    {
        int at = Array.IndexOf(_devices, from);
        if (at < 0) throw new ArgumentException($"The route does not claim {from}.", nameof(from));
        var devices = new List<InputDeviceInfo>(_devices);
        devices.RemoveAt(at);
        var replacement = Checked(new[] { to })[0];
        if (!devices.Contains(replacement)) devices.Insert(at, replacement);
        return Copy(devices.ToArray());
    }

    /// <summary>This route, with claims that may overlap other shared claims.</summary>
    public InputRoute Shared() => new()
    {
        IsManual = IsManual, Window = Window, _devices = _devices, Filter = Filter, IsShared = true, _built = _built,
    };

    /// <summary>Whether the route was made by one of its factories (Godot's parameterless constructor makes an empty one).</summary>
    internal bool IsBuilt => _built;

    internal bool ClaimsDevice(InputDeviceInfo device) => Array.IndexOf(_devices, device) >= 0;

    /// <summary>Whether the filter selects this device at all, before claims and other filters are considered.</summary>
    internal static bool FilterMatches(DeviceFilter filter, InputDeviceInfo device) => filter switch
    {
        DeviceFilter.AnyJoypad or DeviceFilter.UnclaimedJoypads => device.Kind == InputDeviceKind.Joypad,
        DeviceFilter.AnyXR => device.Kind == InputDeviceKind.Custom && device.DeviceType == XRInputBackend.DeviceType,
        DeviceFilter.AnyBackendDevice => device.Kind == InputDeviceKind.Custom,
        _ => false,
    };

    /// <summary>Whether two filters can select the same device (UnclaimedJoypads yields to every other filter).</summary>
    internal static bool FiltersOverlap(DeviceFilter a, DeviceFilter b)
    {
        if (a == DeviceFilter.UnclaimedJoypads || b == DeviceFilter.UnclaimedJoypads) return false;
        if (a == b) return true;
        return (a, b) is (DeviceFilter.AnyXR, DeviceFilter.AnyBackendDevice) or (DeviceFilter.AnyBackendDevice, DeviceFilter.AnyXR);
    }

    private InputRoute Copy(InputDeviceInfo[] devices) => new()
    {
        IsManual = IsManual, Window = Window, _devices = devices, Filter = Filter, IsShared = IsShared, _built = _built,
    };

    private static InputDeviceInfo[] Checked(InputDeviceInfo[] devices)
    {
        if (devices == null || devices.Length == 0) return NoDevices;
        var list = new List<InputDeviceInfo>(devices.Length);
        foreach (var device in devices)
        {
            if (device == null) throw new ArgumentException("A route cannot claim a null device.", nameof(devices));
            if (device.Kind is not (InputDeviceKind.Joypad or InputDeviceKind.Custom))
                throw new ArgumentException($"{device.Id} is not claimed by device: the keyboard, mouse, touch and pen come with a window (InputRoute.ForWindow).", nameof(devices));
            if (!list.Contains(device)) list.Add(device);
        }
        return list.ToArray();
    }

    // ------------------------------------------------------------------
    //  GDScript (api-proposal.md §5). The constructors are host methods (window_route, device_route, manual_route):
    //  GDScript cannot call a C# class's static methods.
    // ------------------------------------------------------------------

    /// <summary>GDScript: this route plus more devices (<see cref="WithDevices"/>). Null, with an error, when it cannot.</summary>
    public InputRoute with_devices(Godot.Collections.Array devices) => Scripted(() => WithDevices(EnhancedInput.DevicesOf(devices)), "with_devices");

    /// <summary>GDScript: this route without these devices (<see cref="WithoutDevices"/>).</summary>
    public InputRoute without_devices(Godot.Collections.Array devices) => Scripted(() => WithoutDevices(EnhancedInput.DevicesOf(devices)), "without_devices");

    /// <summary>GDScript: this route with one device in place of another (<see cref="Replace"/>).</summary>
    public InputRoute replace(InputDeviceInfo from, InputDeviceInfo to) => Scripted(() => Replace(from, to), "replace");

    /// <summary>GDScript: this route, shared (<see cref="Shared"/>).</summary>
    public InputRoute shared() => Shared();

    /// <summary>GDScript: whether the route takes nothing from Godot.</summary>
    public bool is_manual() => IsManual;

    /// <summary>GDScript: whether the route is shared.</summary>
    public bool is_shared() => IsShared;

    /// <summary>GDScript: the claimed window, or null.</summary>
    public Window get_window() => Window;

    /// <summary>GDScript: the devices claimed explicitly.</summary>
    public Godot.Collections.Array<InputDeviceInfo> get_devices() => new(_devices);

    /// <summary>GDScript: the filter's name ("any_joypad", "unclaimed_joypads", "any_xr", "any_backend_device"), or "".</summary>
    public string get_filter() => Filter switch
    {
        DeviceFilter.AnyJoypad => "any_joypad",
        DeviceFilter.UnclaimedJoypads => "unclaimed_joypads",
        DeviceFilter.AnyXR => "any_xr",
        DeviceFilter.AnyBackendDevice => "any_backend_device",
        _ => string.Empty,
    };

    private static InputRoute Scripted(Func<InputRoute> make, string name)
    {
        try { return make(); }
        catch (ArgumentException e)
        {
            GD.PushError($"[GodotEnhancedInput] {name}: {e.Message}");
            return null;
        }
    }

    public override string ToString()
    {
        if (IsManual) return "manual";
        if (!_built) return "(empty route)";
        var parts = new List<string>();
        if (Window != null) parts.Add(IsInstanceValid(Window) ? $"window {Window.Name}" : "window (freed)");
        foreach (var device in _devices) parts.Add(device.Id);
        if (Filter is { } filter) parts.Add(filter.ToString());
        var text = parts.Count == 0 ? "no devices" : string.Join(", ", parts);
        return IsShared ? text + " (shared)" : text;
    }
}
