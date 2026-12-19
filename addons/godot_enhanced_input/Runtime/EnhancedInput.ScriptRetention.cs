using Godot;

namespace GodotEnhancedInput;

// This host's hold on the plugin's scripts (ScriptRetention, a workaround for godotengine/godot#109711), kept apart
// so the host's lifecycle methods each carry one call. Taken when the host enters the tree or first creates a user,
// given back once, at the end of its deletion. Not when it leaves the tree: its users and their objects outlive that.
public partial class EnhancedInput
{
    [IgnoreMember]
    private ScriptRetention.Hold _scriptHold;

    [IgnoreMember]
    internal void HoldPluginScripts()
    {
        if (_scriptHold == null || _scriptHold.Released) _scriptHold = ScriptRetention.Shared.Acquire();
    }

    // On the thread deleting the host (the main thread), never a finalizer's; a second call does nothing.
    [IgnoreMember]
    private void ReleasePluginScripts() => ScriptRetention.Shared.Release(_scriptHold);
}
