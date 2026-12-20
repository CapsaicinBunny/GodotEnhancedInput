using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>
/// Describes a family of devices — a wheel, a set of pedals, a flight stick — so they work well out of
/// the box: which devices it matches (by name or GUID), what they are, friendly names for numbered
/// buttons and axes (used in prompts), per-axis calibration and inversion applied to every event from a
/// matching device before anything else sees it. Add profiles to <see cref="EnhancedInput.DeviceProfiles"/>.
/// </summary>
[Tool]
public partial class DeviceProfile : Resource
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="DeviceProfile"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    public DeviceProfile() => ScriptRetention.EnsureOwnScript(this);

    /// <summary>The profile matches a joypad whose name contains any of these (case-insensitive).</summary>
    [Export] public string[] NameContains { get; set; } = System.Array.Empty<string>();

    /// <summary>The profile matches a joypad with any of these GUIDs.</summary>
    [Export] public string[] Guids { get; set; } = System.Array.Empty<string>();

    /// <summary>What the device is.</summary>
    [Export] public DeviceRole Role { get; set; } = DeviceRole.Gamepad;

    /// <summary>A name for menus.</summary>
    [Export] public string DisplayName { get; set; } = string.Empty;

    /// <summary>Names for numbered buttons ("12" → "Paddle Shift Up").</summary>
    [Export] public Dictionary<int, string> ButtonNames { get; set; } = new();

    /// <summary>Names for numbered axes ("0" → "Steering").</summary>
    [Export] public Dictionary<int, string> AxisNames { get; set; } = new();

    /// <summary>Per axis: (min, centre, max) of the raw reading, mapped to −1…0…1 (see <see cref="CalibrationModifier"/>).</summary>
    [Export] public Dictionary<int, Vector3> AxisCalibration { get; set; } = new();

    /// <summary>Axes whose direction is flipped.</summary>
    [Export] public int[] InvertedAxes { get; set; } = System.Array.Empty<int>();

    /// <summary>
    /// Serial numbers of single units this profile is for (empty: every unit of the model or name it matches).
    /// A unit's profile wins over its model's. Only devices that report a serial number can be matched this way.
    /// </summary>
    [Export] public string[] Serials { get; set; } = System.Array.Empty<string>();

    /// <summary>Whether the profile is for single units (see <see cref="Serials"/>).</summary>
    internal bool IsForUnits => Serials != null && Serials.Length > 0;

    /// <summary>
    /// Whether the profile describes this device: a unit profile matches its serial numbers only; any other
    /// matches the name or GUID.
    /// </summary>
    [IgnoreMember]
    internal bool Matches(string name, string guid, string serial)
    {
        if (!IsForUnits) return Matches(name, guid);
        if (string.IsNullOrEmpty(serial)) return false;
        foreach (var s in Serials)   // IsForUnits: not null
            if (string.Equals(s, serial, System.StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>A joypad's serial number, or an empty string when it reports none (many drivers do not).</summary>
    [IgnoreMember]
    internal static string SerialOf(int joypad)
    {
        return JoypadFacts.IsConnected(joypad) ? JoypadFacts.Read(joypad).Serial : string.Empty;
    }

    /// <summary>The profile for a device: a unit profile matching its serial first, then one matching its name or GUID.</summary>
    internal static DeviceProfile Find(System.Collections.Generic.IEnumerable<DeviceProfile> profiles, string name, string guid, string serial)
    {
        DeviceProfile model = null;
        foreach (var profile in profiles)
        {
            if (profile == null) continue;
            if (profile.IsForUnits)
            {
                if (profile.Matches(name, guid, serial)) return profile;
            }
            else if (model == null && profile.Matches(name, guid)) model = profile;
        }
        return model;
    }

    /// <summary>Whether the profile describes a joypad with this name and GUID.</summary>
    [IgnoreMember]
    internal bool Matches(string name, string guid)
    {
        // A list set to null in code is an empty one, as the Inspector would save it.
        if (!string.IsNullOrEmpty(guid) && Guids != null)
            foreach (var g in Guids)
                if (string.Equals(g, guid, System.StringComparison.OrdinalIgnoreCase)) return true;
        var lower = (name ?? string.Empty).ToLowerInvariant();
        foreach (var part in NameContains ?? System.Array.Empty<string>())
            if (!string.IsNullOrEmpty(part) && lower.Contains(part.ToLowerInvariant())) return true;
        return false;
    }

    /// <summary>Applies this profile's calibration and inversion to one axis reading.</summary>
    [IgnoreMember]
    internal float AdjustAxis(int axis, float value)
    {
        if (AxisCalibration != null && AxisCalibration.TryGetValue(axis, out var c)) value = CalibrationModifier.Map(value, c.X, c.Y, c.Z);
        if (InvertedAxes != null && System.Array.IndexOf(InvertedAxes, axis) >= 0) value = -value;
        return value;
    }

    /// <summary>The friendly name of a numbered button, or null.</summary>
    [IgnoreMember]
    public string ButtonName(int index) => ButtonNames != null && ButtonNames.TryGetValue(index, out var n) && !string.IsNullOrEmpty(n) ? n : null;

    /// <summary>The friendly name of a numbered axis, or null.</summary>
    [IgnoreMember]
    public string AxisName(int index) => AxisNames != null && AxisNames.TryGetValue(index, out var n) && !string.IsNullOrEmpty(n) ? n : null;
}
