#if TOOLS
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The <b>Enhanced Input</b> tab of the editor's Debugger panel: profiles the running game's players on
/// request (see <see cref="InputProfiler"/>) and shows the pipeline of every tick on a timeline; asks the game
/// for a diagnostics report; saves the received trace as JSON. Profiling only runs while started here.
/// </summary>
[Tool]
[ExcludeFromCodeCoverage]
public partial class EnhancedInputDebuggerPlugin : EditorDebuggerPlugin
{
    // A Godot dictionary of Godot objects survives the editor reloading the C# assembly.
    private Godot.Collections.Dictionary<int, EnhancedInputDebuggerTab> _tabs = new();

    /// <inheritdoc/>
    public override bool _HasCapture(string capture) => capture == EnhancedInput.DebuggerCapture;

    /// <inheritdoc/>
    public override bool _Capture(string message, Godot.Collections.Array data, int sessionId)
    {
        if (!_tabs.TryGetValue(sessionId, out var tab) || !IsInstanceValid(tab) || data.Count == 0) return false;
        return tab.Receive(message, data[0].AsString());
    }

    /// <inheritdoc/>
    public override void _SetupSession(int sessionId)
    {
        var tab = new EnhancedInputDebuggerTab();
        tab.Setup(this, sessionId);
        _tabs[sessionId] = tab;
        var session = GetSession(sessionId);
        // Connected by method name, not with C# delegates: a delegate connection comes back broken after the editor
        // reloads the C# assembly (a rebuild), failing when the game starts or stops and when the tab is freed (#172).
        session.Connect(EditorDebuggerSession.SignalName.Started, new Callable(tab, EnhancedInputDebuggerTab.MethodName.OnSessionStarted));
        session.Connect(EditorDebuggerSession.SignalName.Stopped, new Callable(tab, EnhancedInputDebuggerTab.MethodName.OnSessionStopped));
        session.AddSessionTab(tab);
    }

    /// <summary>
    /// Gives the tabs another name before the plugin is removed. Godot frees a removed tab at the end of the frame,
    /// and the tab of a plugin added in the same frame (after a C# rebuild, #172) would otherwise find its name
    /// taken and get a generated one.
    /// </summary>
    internal void RenameTabsForRemoval()
    {
        foreach (var tab in _tabs.Values)
            if (IsInstanceValid(tab)) tab.Name = "Enhanced Input (closing)";
    }
}
#endif
