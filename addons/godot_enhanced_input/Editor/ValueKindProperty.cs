#if TOOLS
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The editor of an action's value kind: one dropdown with the kinds grouped by what they are — discrete,
/// numerical, rotation, spatial, contact (see <see cref="ValueFields.Groups"/>) — instead of one long list.
/// </summary>
[Tool]
[ExcludeFromCodeCoverage]
public partial class ValueKindProperty : EditorProperty
{
    private readonly OptionButton _picker = new() { FitToLongestItem = false, SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private bool _updating;

    /// <summary>Builds the grouped dropdown.</summary>
    public ValueKindProperty()
    {
        Fill(_picker);
        AddChild(_picker);
        AddFocusable(_picker);
        _picker.ItemSelected += OnSelected;
    }

    /// <summary>Fills an option button with the value kinds under their group headings (ids are the kinds).</summary>
    public static void Fill(OptionButton picker)
    {
        picker.Clear();
        foreach (var (group, kinds) in ValueFields.Groups)
        {
            picker.AddSeparator(group);
            foreach (var kind in kinds) picker.AddItem(kind.ToString(), (int)kind);
        }
    }

    /// <inheritdoc/>
    public override void _UpdateProperty()
    {
        _updating = true;
        int kind = GetEditedObject()?.Get(GetEditedProperty()).AsInt32() ?? 0;
        int index = _picker.GetItemIndex(kind);
        if (index >= 0) _picker.Selected = index;
        _updating = false;
    }

    private void OnSelected(long index)
    {
        if (_updating) return;
        EmitChanged(GetEditedProperty(), _picker.GetItemId((int)index));
    }
}
#endif
