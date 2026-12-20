using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Which devices a filter route selects. A filter is a live rule, not a claim.</summary>
public enum DeviceFilter
{
    /// <summary>Every joypad that no route claims explicitly.</summary>
    AnyJoypad,
    /// <summary>Every joypad that no route claims explicitly and no other filter selects. Two such routes conflict unless both are shared.</summary>
    UnclaimedJoypads,
    /// <summary>Every XR device (the XR backend's) that no route claims explicitly.</summary>
    AnyXR,
    /// <summary>Every backend device (XR included) that no route claims explicitly.</summary>
    AnyBackendDevice,
}

/// <summary>
/// How events reach an <see cref="InputUser"/>. Immutable: every With… returns a new route.
/// A route claims a window (its keyboard, mouse, touch, pen and InputEventAction events), joypads and backend
/// devices named explicitly, and devices selected by a filter. It is exclusive unless it is <see cref="Shared"/>.
/// A <see cref="Manual"/> route receives nothing from Godot. A window route can narrow its pointer events to a
/// region (split screen), and one route of the main host can poll Godot's InputMap.
/// </summary>
[GlobalClass]
public sealed partial class InputRoute : RefCounted, IScriptCalls
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    bool IScriptCalls.ScriptRefused(string method, Exception error)
    {
        GD.PushError($"[GodotEnhancedInput] {method}: {error.Message}");
        return true;
    }

    private static readonly InputDeviceInfo[] NoDevices = Array.Empty<InputDeviceInfo>();
    [IgnoreMember]
    private InputDeviceInfo[] _devices = NoDevices;
    [IgnoreMember]
    private bool _built;   // made by a factory below, not by Godot's parameterless constructor

    /// <summary>A route that receives nothing from Godot: only what is fed or injected through the user.</summary>
    [IgnoreMember]
    public static InputRoute Manual() => new() { IsManual = true, _built = true };

    /// <summary>A window's keyboard, mouse, touch, pen and InputEventAction events, as the window receives them.</summary>
    /// <exception cref="ArgumentNullException">No window.</exception>
    [IgnoreMember]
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
    [IgnoreMember]
    [ScriptBind("device_route", Via = "ScriptDeviceRoute", On = typeof(EnhancedInput))]
    public static InputRoute ForDevices(params InputDeviceInfo[] devices)
        => new() { _devices = Checked(devices), _built = true };

    /// <summary>The devices a filter selects, re-evaluated as devices come and go and claims change.</summary>
    [IgnoreMember]
    [ScriptIgnore("device_route takes a filter name as well as an array of devices")]
    public static InputRoute ForDevices(DeviceFilter filter) => new() { Filter = filter, _built = true };

    /// <summary>Whether the route takes nothing from Godot.</summary>
    [IgnoreMember]
    public bool IsManual { get; private init; }

    /// <summary>The window whose events the route claims, or null.</summary>
    [IgnoreMember]
    public Window Window { get; private init; }

    private System.Collections.ObjectModel.ReadOnlyCollection<InputDeviceInfo> _devicesView;

    /// <summary>The devices the route claims explicitly, in the order they were added (read-only: no cast changes a route).</summary>
    public IReadOnlyList<InputDeviceInfo> Devices => _devicesView ??= Array.AsReadOnly(_devices);

    /// <summary>The filter that selects more devices, or null.</summary>
    public DeviceFilter? Filter { get; private init; }

    /// <summary>Whether <see cref="Filter"/> yields to every other route's filter (<see cref="WithYieldingFilter"/>).</summary>
    [IgnoreMember]
    internal bool FilterYields { get; private init; }

    /// <summary>Whether the route's claims may overlap other shared claims (sharing is mutual, §2.2 rule 2).</summary>
    [IgnoreMember]
    public bool IsShared { get; private init; }

    /// <summary>The region its window's pointer events must start in to reach the user, or null (the whole window).</summary>
    [IgnoreMember]
    public Control PointerRegion { get; private init; }

    /// <summary>Whether the user polls Godot's InputMap (<see cref="WithInputMap"/>).</summary>
    [IgnoreMember]
    [ScriptBind("polls_input_map")]
    public bool PollsInputMap { get; private init; }

    /// <summary>
    /// This route with its window's pointer events (mouse, touch, pen) narrowed to a region: an event inside the region
    /// reaches the user, and a press, drag or touch that starts inside stays with the user until it is released, even
    /// outside (§2.2 rule 7). The window's other events are not narrowed. Two users that split one window share it:
    /// both routes are <see cref="Shared"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">No region.</exception>
    /// <exception cref="ArgumentException">The route claims no window.</exception>
    [IgnoreMember]
    public InputRoute WithPointerRegion(Control region)
    {
        ArgumentNullException.ThrowIfNull(region);
        if (Window == null) throw new ArgumentException("A pointer region narrows a window route: make one with InputRoute.ForWindow.", nameof(region));
        return Copy(_devices, region, PollsInputMap);
    }

    /// <summary>
    /// This route plus Godot's InputMap, polled: global state that bypasses routes and the GUI (§2.2 rule 10). Only a
    /// route of the main host (<see cref="EnhancedInput.IsMainHost"/>, <see cref="EnhancedInput.Instance"/>) can ask for it, and only one
    /// route at a time.
    /// </summary>
    /// <exception cref="ArgumentException">A manual route, which receives nothing from Godot.</exception>
    [IgnoreMember]
    public InputRoute WithInputMap()
    {
        if (IsManual) throw new ArgumentException("A manual route receives nothing from Godot, InputMap included.");
        return Copy(_devices, PointerRegion, true);
    }

    /// <summary>This route plus more devices, claimed explicitly.</summary>
    /// <exception cref="ArgumentException">A manual route, or a device that cannot be claimed (see <see cref="ForDevices(InputDeviceInfo[])"/>).</exception>
    [IgnoreMember]
    [ScriptBind("with_devices", Via = nameof(ScriptWithDevices))]
    public InputRoute WithDevices(params InputDeviceInfo[] devices)
    {
        if (IsManual) throw new ArgumentException("A manual route takes no devices.", nameof(devices));
        var added = new List<InputDeviceInfo>(_devices);
        foreach (var device in Checked(devices))
            if (!added.Contains(device)) added.Add(device);
        return Copy(added.ToArray(), PointerRegion, PollsInputMap);
    }

    /// <summary>
    /// This route plus the devices a filter selects, in place of any filter it had: a window route that also takes every
    /// pad no other route claims (<c>InputRoute.ForWindow(window).WithDevices(DeviceFilter.AnyJoypad)</c>), the usual
    /// single-player route. Its claims conflict like the window's and the filter's would apart.
    /// </summary>
    /// <exception cref="ArgumentException">A manual route.</exception>
    [IgnoreMember]
    [ScriptBind("with_filter", Via = nameof(ScriptWithFilter))]
    public InputRoute WithDevices(DeviceFilter filter)
    {
        if (IsManual) throw new ArgumentException("A manual route takes no devices.", nameof(filter));
        if (!Enum.IsDefined(filter)) throw new ArgumentException($"{filter} is not a device filter.", nameof(filter));
        return new InputRoute
        {
            // A yield belongs to the filter it was given with (the Single Player preset's pads): a new filter does not yield.
            Window = Window, _devices = _devices, Filter = filter, FilterYields = FilterYields && filter == Filter, IsShared = IsShared,
            _built = _built, PointerRegion = PointerRegion, PollsInputMap = PollsInputMap,
        };
    }

    /// <summary>
    /// This route with its filter yielding to every other route's: the devices it selects reach the user only while no
    /// route claims them and no other route's filter (<see cref="DeviceFilter.UnclaimedJoypads"/> included) selects them,
    /// and it conflicts with no filter. The <see cref="InputUserNodeRoute.SinglePlayer"/> preset's pads.
    /// </summary>
    [IgnoreMember]
    internal InputRoute WithYieldingFilter() => new()
    {
        IsManual = IsManual, Window = Window, _devices = _devices, Filter = Filter, FilterYields = Filter != null, IsShared = IsShared,
        _built = _built, PointerRegion = PointerRegion, PollsInputMap = PollsInputMap,
    };

    /// <summary>This route without these devices (a device it does not claim is ignored).</summary>
    [IgnoreMember]
    [ScriptBind("without_devices", Via = nameof(ScriptWithoutDevices))]
    public InputRoute WithoutDevices(params InputDeviceInfo[] devices)
    {
        var kept = new List<InputDeviceInfo>(_devices);
        foreach (var device in devices ?? NoDevices) kept.Remove(device);
        return Copy(kept.ToArray(), PointerRegion, PollsInputMap);
    }

    /// <summary>This route with one device in place of another (the new one at the old one's place).</summary>
    /// <exception cref="ArgumentException">The route does not claim <paramref name="from"/>, or <paramref name="to"/> cannot be claimed.</exception>
    [IgnoreMember]
    public InputRoute Replace(InputDeviceInfo from, InputDeviceInfo to)
    {
        int at = Array.IndexOf(_devices, from);
        if (at < 0) throw new ArgumentException($"The route does not claim {from}.", nameof(from));
        var devices = new List<InputDeviceInfo>(_devices);
        devices.RemoveAt(at);
        var replacement = Checked(new[] { to })[0];
        if (!devices.Contains(replacement)) devices.Insert(at, replacement);
        return Copy(devices.ToArray(), PointerRegion, PollsInputMap);
    }

    /// <summary>This route, with claims that may overlap other shared claims.</summary>
    [IgnoreMember]
    public InputRoute Shared() => new()
    {
        IsManual = IsManual, Window = Window, _devices = _devices, Filter = Filter, FilterYields = FilterYields, IsShared = true, _built = _built,
        PointerRegion = PointerRegion, PollsInputMap = PollsInputMap,
    };

    /// <summary>Whether the route was made by one of its factories (Godot's parameterless constructor makes an empty one).</summary>
    [IgnoreMember]
    internal bool IsBuilt => _built;

    [IgnoreMember]
    internal bool ClaimsDevice(InputDeviceInfo device) => Array.IndexOf(_devices, device) >= 0;

    /// <summary>Whether the filter selects this device at all, before claims and other filters are considered.</summary>
    [IgnoreMember]
    internal static bool FilterMatches(DeviceFilter filter, InputDeviceInfo device) => filter switch
    {
        DeviceFilter.AnyJoypad or DeviceFilter.UnclaimedJoypads => device.Kind == InputDeviceKind.Joypad,
        DeviceFilter.AnyXR => device.Kind == InputDeviceKind.Custom && device.DeviceType == XRInputBackend.DeviceType,
        DeviceFilter.AnyBackendDevice => device.Kind == InputDeviceKind.Custom,
        _ => false,
    };

    /// <summary>
    /// Whether two filters can select the same device. UnclaimedJoypads yields to every other filter, so it overlaps
    /// only another UnclaimedJoypads route: those share the leftover pads only when both are shared, like any claim.
    /// </summary>
    [IgnoreMember]
    internal static bool FiltersOverlap(DeviceFilter a, DeviceFilter b)
    {
        if (a == b) return true;
        if (a == DeviceFilter.UnclaimedJoypads || b == DeviceFilter.UnclaimedJoypads) return false;
        return (a, b) is (DeviceFilter.AnyXR, DeviceFilter.AnyBackendDevice) or (DeviceFilter.AnyBackendDevice, DeviceFilter.AnyXR);
    }

    [IgnoreMember]
    private InputRoute Copy(InputDeviceInfo[] devices, Control region, bool pollsInputMap) => new()
    {
        IsManual = IsManual, Window = Window, _devices = devices, Filter = Filter, FilterYields = FilterYields, IsShared = IsShared, _built = _built,
        PointerRegion = region, PollsInputMap = pollsInputMap,
    };

    [IgnoreMember]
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

    // Generated from the members above; these adapters take the devices as an array and the filter by name (null,
    // with an error, when it cannot). get_filter reads the filter's name (FilterName).

    [IgnoreMember]
    private InputRoute ScriptWithDevices(Godot.Collections.Array devices, string method) => Scripted(() => WithDevices(EnhancedInput.DevicesOf(devices)), method);

    // with_filter: "any_joypad", "unclaimed_joypads", "any_xr" or "any_backend_device".
    [IgnoreMember]
    private InputRoute ScriptWithFilter(string filter, string method)
    {
        if (ParseFilter(filter) is not { } parsed)
        {
            GD.PushError($"[GodotEnhancedInput] {method}: expected any_joypad, unclaimed_joypads, any_xr or any_backend_device, got \"{filter}\".");
            return null;
        }
        return Scripted(() => WithDevices(parsed), method);
    }

    [IgnoreMember]
    private InputRoute ScriptWithoutDevices(Godot.Collections.Array devices, string method) => Scripted(() => WithoutDevices(EnhancedInput.DevicesOf(devices)), method);

    /// <summary>A filter's GDScript name (see <see cref="ParseFilter"/>), or "" for none.</summary>
    internal static string FilterName(DeviceFilter? filter) => filter switch
    {
        DeviceFilter.AnyJoypad => "any_joypad",
        DeviceFilter.UnclaimedJoypads => "unclaimed_joypads",
        DeviceFilter.AnyXR => "any_xr",
        DeviceFilter.AnyBackendDevice => "any_backend_device",
        _ => string.Empty,
    };

    /// <summary>A filter from its GDScript name (see <see cref="FilterName"/>), or null for any other text.</summary>
    internal static DeviceFilter? ParseFilter(string name) => name switch
    {
        "any_joypad" => DeviceFilter.AnyJoypad,
        "unclaimed_joypads" => DeviceFilter.UnclaimedJoypads,
        "any_xr" => DeviceFilter.AnyXR,
        "any_backend_device" => DeviceFilter.AnyBackendDevice,
        _ => null,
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
        if (Filter is { } filter) parts.Add(FilterYields ? $"{filter} (yields)" : filter.ToString());
        if (PointerRegion != null) parts.Add(IsInstanceValid(PointerRegion) ? $"region {PointerRegion.Name}" : "region (freed)");
        if (PollsInputMap) parts.Add("InputMap");
        var text = parts.Count == 0 ? "no devices" : string.Join(", ", parts);
        return IsShared ? text + " (shared)" : text;
    }
}
