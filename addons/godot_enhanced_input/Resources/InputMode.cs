using Godot;

namespace GodotEnhancedInput;

// The script file a control scheme had before 1.0.0-alpha.6 (InputMode.cs). A file that names that path without the
// script's uid (written at run time with no uid cache, or by hand) finds this script, so it still loads, as a control
// scheme; EnhancedInputConfig turns these into plain InputControlScheme resources, so a configuration saved again
// names InputControlScheme.cs. Not meant for new code: internal, and with no public constructor so the inspector does
// not offer it.
[Tool]
internal sealed partial class InputMode : InputControlScheme
{
    private InputMode() { }

    // A plain control scheme with the same stored values.
    [IgnoreMember]
    internal InputControlScheme ToControlScheme()
    {
        var scheme = new InputControlScheme();
        foreach (var property in GetPropertyList())
        {
            var name = property["name"].AsStringName();
            var usage = (PropertyUsageFlags)property["usage"].AsInt64();
            if ((usage & PropertyUsageFlags.Storage) == 0 || name == "script" || name == "resource_path") continue;
            scheme.Set(name, Get(name));
        }
        return scheme;
    }
}
