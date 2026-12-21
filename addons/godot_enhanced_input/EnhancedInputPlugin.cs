#if TOOLS
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Editor plugin: registers the <c>EnhancedInput</c> autoload while the plugin is enabled and adds the
/// Enhanced Input dock (contexts, bindings, problems, listen-to-assign, devices, calibration, recordings) to the
/// bottom panel, and the Enhanced Input tab of the Debugger panel (live pipeline profiling of the running game).
/// Only the three assets — <see cref="EnhancedInputAction"/>, <see cref="EnhancedInputMappingContext"/> and
/// <see cref="EnhancedInputConfig"/> — are offered in <i>Create New Resource</i>; the inspector plugin
/// (<see cref="EnhancedInputInspector"/>) creates everything that lives inside them.
/// </summary>
[Tool]
[ExcludeFromCodeCoverage]
public partial class EnhancedInputPlugin : EditorPlugin
{
    private const string AutoloadName = "EnhancedInput";
    private const string AutoloadPath = "res://addons/godot_enhanced_input/Runtime/EnhancedInput.cs";

    private EditorDock _dock;
    private EnhancedInputDock _content;
    private EnhancedInputInspector _inspector;
    private EnhancedInputDebuggerPlugin _debugger;

    // Static fields start empty in each newly loaded assembly, so a plugin that is not this one after a C# reload
    // knows its parts must be built again.
    private static EnhancedInputPlugin _built;

    /// <inheritdoc/>
    public override void _EnterTree() => Build();

    /// <summary>
    /// Called by the dock each frame. Rebuilds the dock, the inspector plugin and the debugger tab after the editor
    /// reloads the C# assembly (a rebuild): the reload keeps the plugin and its parts without entering the tree
    /// again, but the parts come back without their C# state, and their signal connections made with C# delegates
    /// come back broken. Taking them down and building them again is what disabling and enabling the plugin does.
    /// Returns whether it rebuilt them.
    /// </summary>
    internal bool EnsureBuilt()
    {
        if (_built == this)
        {
            EnsureInspector();
            return false;
        }
        TearDown();
        Build();
        return true;
    }

    private void Build()
    {
        _content = new EnhancedInputDock();
        _content.Setup(this);
        _dock = new EditorDock { Title = "Enhanced Input", DefaultSlot = EditorDock.DockSlot.Bottom };
        _dock.AddChild(_content);
        AddDock(_dock);
        _debugger = new EnhancedInputDebuggerPlugin();
        AddDebuggerPlugin(_debugger);
        EnsureInspector();
        EnhancedInputSettings.Register();
        _built = this;
    }

    /// <summary>
    /// Registers the inspector plugin if it is not registered yet. Also called by the dock each frame:
    /// when the editor reloads the C# assembly it keeps the plugin without entering the tree again, so
    /// parts added in a newer version of the plugin would otherwise stay unregistered until a restart.
    /// </summary>
    internal void EnsureInspector()
    {
        if (_inspector != null && IsInstanceValid(_inspector)) return;
        _inspector = new EnhancedInputInspector();
        _inspector.Setup(this);
        AddInspectorPlugin(_inspector);
    }

    // The dock's undo steps call the dock through this (EnhancedInputDock.Commit): the plugin outlives a C# rebuild, the
    // dock does not, and Godot's UndoRedo skips a method of an object that is gone. A rebuild the plugin has not caught
    // up with yet (its dock closed, so not processing) is caught up with first.
    private void RunOnDock(StringName method, Godot.Collections.Array args)
    {
        EnsureBuilt();
        if (_content != null && IsInstanceValid(_content)) _content.RunUndoStep(method, args);
    }

    // The same for the inspector plugin's undo steps, which every rebuild replaces too.
    private void NotifyResourceChanged(GodotObject target) => EnhancedInputInspector.NotifyChanged(target);

    /// <summary>Double-clicking an action, mapping context, config or mapping shows it in the dock.</summary>
    public override bool _Handles(GodotObject @object)
        => @object is EnhancedInputAction or EnhancedInputMappingContext or EnhancedInputConfig or ActionBinding;

    /// <inheritdoc/>
    public override void _Edit(GodotObject @object)
    {
        if (_content == null || !IsInstanceValid(_content))
            _content = _dock == null ? null : System.Linq.Enumerable.FirstOrDefault(System.Linq.Enumerable.OfType<EnhancedInputDock>(_dock.GetChildren()));
        if (@object == null || _content == null) return;
        if (_content.Reveal(@object)) _dock?.MakeVisible();
    }

    /// <inheritdoc/>
    public override void _ExitTree() => TearDown();

    private void TearDown()
    {
        if (_built == this) _built = null;
        if (_debugger != null)
        {
            if (IsInstanceValid(_debugger)) _debugger.RenameTabsForRemoval();
            RemoveDebuggerPlugin(_debugger);
            if (IsInstanceValid(_debugger))
            {
                // Released now that the editor has let go of it, like the inspector plugin below: left to the .NET
                // finalizer, a toggle's or a rebuild's old debugger plugin was finalized while the next C# reload was
                // releasing handles, and the editor aborted (#180). Its tabs, which Godot frees at the end of the
                // frame, check that the plugin is valid before using it.
                _debugger.Dispose();
            }
            _debugger = null;
        }
        if (_inspector != null)
        {
            RemoveInspectorPlugin(_inspector);
            // Once the editor has let go of it, nothing should keep it: left to the .NET collector it stayed alive
            // with this plugin in its field, and the next C# reload saved it, failing on the plugin a toggle had
            // disposed. Cleared, then released now.
            if (IsInstanceValid(_inspector))
            {
                _inspector.Setup(null);
                _inspector.Dispose();
            }
            _inspector = null;
            EnhancedInputInspector.FreeTypeList();
        }
        if (_dock == null) return;
        RemoveDock(_dock);
        _dock.QueueFree();
        _dock = null;
        _content = null;
    }

    /// <inheritdoc/>
    public override void _EnablePlugin()
    {
        if (!ProjectSettings.HasSetting($"autoload/{AutoloadName}"))
            AddAutoloadSingleton(AutoloadName, AutoloadPath);
    }

    /// <inheritdoc/>
    public override void _DisablePlugin()
    {
        if (ProjectSettings.HasSetting($"autoload/{AutoloadName}"))
            RemoveAutoloadSingleton(AutoloadName);
    }
}
#endif
