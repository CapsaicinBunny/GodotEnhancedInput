#if TOOLS
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// <b>Add modifier</b> and <b>Add trigger</b>: a list like the input list, with a search (by name, by what it does:
/// "drift", "double tap") and a category filter, grouped by category (<see cref="StackEntryInfo"/>) with a line on
/// each (<see cref="TypeListPicker"/>). Modifiers are those that work on the action's control type. Click or Enter adds one.
/// </summary>
public partial class EnhancedInputDock
{
    private TypeListPicker _stackPicker;

    private Button BuildStackAddButton(bool modifiers)
    {
        Button button = null;
        button = _ui.Button(modifiers ? "Add modifier" : "Add trigger", () => OpenStackPicker(modifiers, button), "Add",
            modifiers ? "Add a modifier: search by name or by what it does, or filter by category." : "Add a trigger: search by name or by what it does, or filter by category.");
        button.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        return button;
    }

    private void OpenStackPicker(bool modifiers, Control anchor)
    {
        var binding = SelectedBinding();
        if (binding == null) return;
        if (_stackPicker == null)
        {
            _stackPicker = new TypeListPicker(_ui) { Name = "StackPicker" };
            AddChild(_stackPicker);
        }
        var kind = binding.Action?.ValueKind ?? ActionValueKind.Digital;
        var types = modifiers ? BindingEditing.ModifierTypesFor(kind) : BindingEditing.TriggerTypes.ToList();
        string action = binding.Action?.Name ?? "this mapping";
        string title = modifiers
            ? $"Add a modifier to {action}'s mapping: the ones that work on {kind}, in the order they run (it goes last)."
            : $"Add a trigger to {action}'s mapping: when it fires.";
        _stackPicker.Open(anchor, title, types,
            modifiers ? StackEntryInfo.ModifierCategories : StackEntryInfo.TriggerCategories,
            modifiers ? _ui.Modifier : _ui.Trigger,
            type => AddStackItem(modifiers, BindingEditing.ShortName(type)));
    }
}
#endif
