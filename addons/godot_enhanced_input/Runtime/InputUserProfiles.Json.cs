using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

// GDScript's form of Current: the profile crosses as the JSON text Save writes (InputProfile is a plain C# object).
public sealed partial class InputUserProfiles
{
    /// <summary>
    /// GDScript: the current profile (<see cref="Current"/>) as JSON text, what <see cref="Save"/> writes: rebinds,
    /// settings and the layout chosen. Keep it anywhere (a cloud save, a network message) and give it back with
    /// <see cref="set_current_json"/>. "" on a closed user.
    /// </summary>
    [UserRead]
    public string get_current_json() => Current?.ToJson() ?? string.Empty;

    /// <summary>
    /// GDScript: makes a profile read from JSON text (as <see cref="get_current_json"/> gives it) the current one, as
    /// setting <see cref="Current"/> does: it applies at once. A <see cref="ProfileLoadStatus"/>: 1 loaded; 4 not a
    /// profile or 5 a format this version does not read, and then the current profile is kept (what was skipped is
    /// warned about). 0, with an error, on a closed user.
    /// </summary>
    [UserChange]
    public int set_current_json(string json)
    {
        if (!_a.Open("set_current_json")) return (int)ProfileLoadStatus.None;
        var warnings = new List<string>();
        var profile = InputProfile.FromJson(json ?? string.Empty, warnings, out var status);
        foreach (var warning in warnings) GD.PushWarning($"[GodotEnhancedInput] profiles.set_current_json: {warning}");
        if (profile == null) return (int)status;
        return _a.Change("set_current_json", () => Current = profile) ? (int)status : (int)ProfileLoadStatus.None;
    }
}
