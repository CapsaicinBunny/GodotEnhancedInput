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
    private EnhancedInputDebuggerPlugin _debugger;

    // PROTOTYPE (#180 item 4, not integrated): the parts this plugin added are named by instance id in metadata on the
    // plugin's own native object, and each part is marked with this plugin's id. A C# reload that falls back to
    // placeholders (Godot's failed-unload path) loses every C# field but keeps native metadata, so the parts can still
    // be found and taken out before new ones are added. The inspector plugin has no C# field at all: it is looked up
    // by its id each time, so no field or restored Variant keeps an old one alive.
    private static readonly StringName DockId = "_gei_dock_id";
    private static readonly StringName InspectorId = "_gei_inspector_id";
    private static readonly StringName DebuggerId = "_gei_debugger_id";
    private static readonly StringName OwnerId = "_gei_owner_id";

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
        RemoveForgotten(DockId, null);
        RemoveForgotten(DebuggerId, null);
        _content = new EnhancedInputDock();
        _content.Setup(this);
        _dock = new EditorDock { Title = "Enhanced Input", DefaultSlot = EditorDock.DockSlot.Bottom };
        _dock.AddChild(_content);
        AddDock(_dock);
        Record(DockId, _dock);
        _debugger = new EnhancedInputDebuggerPlugin();
        AddDebuggerPlugin(_debugger);
        Record(DebuggerId, _debugger);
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
        // One that is ours and still has its script is kept; anything else the id names (a scriptless one left by a
        // reload, or one a failed unload made this plugin forget) is taken out first.
        if (Part(InspectorId) is EnhancedInputInspector) return;
        RemoveForgotten(InspectorId, null);
        var inspector = new EnhancedInputInspector();
        inspector.Setup(this);
        AddInspectorPlugin(inspector);
        Record(InspectorId, inspector);
    }

    // Names a part in this plugin's metadata, and marks the part as this plugin's.
    private void Record(StringName key, GodotObject part)
    {
        part.SetMeta(OwnerId, GetInstanceId());
        SetMeta(key, part.GetInstanceId());
    }

    // The part the metadata names, only if it still exists and is marked as this plugin's. Godot's instance ids carry
    // a validator, so the id of a freed object never names a newer one.
    private GodotObject Part(StringName key)
    {
        if (!HasMeta(key)) return null;
        var part = InstanceFromId(GetMeta(key).AsUInt64());
        if (part == null || !IsInstanceValid(part)) return null;
        return part.HasMeta(OwnerId) && part.GetMeta(OwnerId).AsUInt64() == GetInstanceId() ? part : null;
    }

    // Takes out the part the metadata names unless it is `keep`, then forgets the id. Never touches an object that
    // is not marked as this plugin's.
    private void RemoveForgotten(StringName key, GodotObject keep)
    {
        var part = Part(key);
        if (HasMeta(key)) RemoveMeta(key);
        if (part == null || part == keep) return;
        switch (part)
        {
            case EditorDock dock:
                RemoveDock(dock);
                dock.QueueFree();
                break;
            case EditorDebuggerPlugin debugger:
                if (debugger is EnhancedInputDebuggerPlugin ours) ours.RenameTabsForRemoval();
                RemoveDebuggerPlugin(debugger);
                debugger.Dispose();
                break;
            case EditorInspectorPlugin inspector:
                RemoveInspectorPlugin(inspector);
                if (inspector is EnhancedInputInspector ours2) ours2.Setup(null);
                inspector.Dispose();
                break;
        }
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
            if (Part(DebuggerId) == _debugger) RemoveMeta(DebuggerId);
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
        RemoveForgotten(DebuggerId, null);
        if (HasMeta(InspectorId))
        {
            RemoveForgotten(InspectorId, null);
            EnhancedInputInspector.FreeTypeList();
        }
        RemoveForgotten(DockId, _dock);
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
