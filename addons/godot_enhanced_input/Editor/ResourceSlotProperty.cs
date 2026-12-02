#if TOOLS
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The editor of a property that holds one of the plugin's resources that are not in the Create New Resource dialog
/// (a condition, a control scheme, a haptic effect…). Godot's own slot sees only "a Resource" there, so its menu lists
/// every resource type in the engine; this one offers the types that fit — conditions from the searchable list — keeps
/// offering them after the value is cleared or to change it, names the value, and opens what it holds right below it.
/// </summary>
[Tool]
[ExcludeFromCodeCoverage]
public partial class ResourceSlotProperty : EditorProperty
{
    private readonly ResourceSlotParts _slot;

    /// <summary>For Godot (the editor recreates editors through their parameterless constructor).</summary>
    public ResourceSlotProperty() : this(new SlotOptions()) { }

    internal ResourceSlotProperty(SlotOptions options)
    {
        _slot = new ResourceSlotParts(options);
        AddChild(_slot.Picker);
        AddFocusable(_slot.Picker);
        AddChild(_slot.InsideBox);
        SetBottomEditor(_slot.InsideBox);
        _slot.Picked += value => EmitChanged(GetEditedProperty(), value);
    }

    /// <inheritdoc/>
    public override void _UpdateProperty()
    {
        _slot.Owner = GetEditedObject();
        _slot.Set(GetEditedObject()?.Get(GetEditedProperty()).AsGodotObject() as Resource);
    }
}
#endif
