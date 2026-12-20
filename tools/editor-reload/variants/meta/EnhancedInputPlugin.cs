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

    // SCRATCH VARIANT (issue 180 investigation, not proposed code yet): the ids of the parts this plugin added, kept as
    // metadata on the plugin's native object. A C# reload that falls back to placeholders loses the C# fields, but not this.
    private static readonly StringName DockMeta = "_gei_dock_id";
    private static readonly StringName InspectorMeta = "_gei_inspector_id";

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
        RemoveForgottenDock();
        _content = new EnhancedInputDock();
        _content.Setup(this);
        _dock = new EditorDock { Title = "Enhanced Input", DefaultSlot = EditorDock.DockSlot.Bottom };
        _dock.AddChild(_content);
        AddDock(_dock);
        SetMeta(DockMeta, (ulong)_dock.GetInstanceId());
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
        RemoveForgottenInspector();
        _inspector = new EnhancedInputInspector();
        _inspector.Setup(this);
        AddInspectorPlugin(_inspector);
        SetMeta(InspectorMeta, (ulong)_inspector.GetInstanceId());
    }

    // A part this plugin added that its fields no longer name (lost in a reload): taken out before a new one is added.
    private void RemoveForgottenInspector()
    {
        if (!HasMeta(InspectorMeta)) return;
        var old = InstanceFromId(GetMeta(InspectorMeta).AsUInt64()) as EditorInspectorPlugin;
        RemoveMeta(InspectorMeta);
        if (old == null || old == _inspector) return;
        RemoveInspectorPlugin(old);
        if (old is EnhancedInputInspector ours) ours.Setup(null);
    }

    private void RemoveForgottenDock()
    {
        if (!HasMeta(DockMeta)) return;
        var old = InstanceFromId(GetMeta(DockMeta).AsUInt64()) as EditorDock;
        RemoveMeta(DockMeta);
        if (old == null || old == _dock) return;
        RemoveDock(old);
        old.QueueFree();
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
            _debugger = null;
        }
        RemoveForgottenInspector();
        if (_inspector != null)
        {
            RemoveMeta(InspectorMeta);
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
        RemoveForgottenDock();
        if (_dock == null) return;
        RemoveMeta(DockMeta);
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
