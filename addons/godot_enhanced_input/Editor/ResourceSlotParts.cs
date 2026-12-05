#if TOOLS
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>What a resource slot offers: the types that fit, how they and the value are named, and the searchable list.</summary>
[ExcludeFromCodeCoverage]
internal sealed class SlotOptions
{
    public Type BaseType = typeof(Resource);
    public IReadOnlyList<Type> Types = Array.Empty<Type>();
    public Func<Type, string> NameOf = t => t.Name;
    public Func<Resource, string> LabelOf;
    public Action<Control, Action<Type>> OpenList;
    public string ListLabel = "New…";
}

/// <summary>
/// A resource slot's two parts: the picker (<see cref="ResourceSlotPicker"/>) and, below it, what it holds edited in place
/// (as Godot's own slot does, with its own slots handled the same way). Clicking the picker folds or opens it.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class ResourceSlotParts
{
    private readonly SlotOptions _options;
    private readonly EditorInspector _inside;
    private Resource _value;

    public ResourceSlotParts(SlotOptions options)
    {
        _options = options;
        Picker = new ResourceSlotPicker(options.Types, options.NameOf)
        {
            BaseType = "Resource",
            Editable = true,
            ToggleMode = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            OpenList = options.OpenList,
            ListLabel = options.ListLabel,
            LabelOf = options.LabelOf,
        };
        Picker.ResourceChanged += OnPicked;
        Picker.ResourceSelected += OnSelected;

        _inside = new EditorInspector { VerticalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _inside.PropertyEdited += _ => Picker.Relabel();   // "sprint triggered" follows its action
        InsideBox = new MarginContainer { Visible = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        InsideBox.AddThemeConstantOverride("margin_left", 12);
        InsideBox.AddChild(_inside);
    }

    /// <summary>The slot itself.</summary>
    public ResourceSlotPicker Picker { get; }

    /// <summary>What the slot holds, edited in place; shown while open.</summary>
    public MarginContainer InsideBox { get; }

    /// <summary>The object whose property the slot is (a cycle check: a condition can't take one that holds it).</summary>
    public GodotObject Owner { get; set; }

    /// <summary>Whether what it holds is shown.</summary>
    public bool Open { get; set; } = true;

    /// <summary>A value of the right type was put in the slot (or it was cleared: null).</summary>
    public event Action<Resource> Picked;

    /// <summary>Shows a value.</summary>
    public void Set(Resource value)
    {
        _value = value;
        Picker.EditedResource = value;
        Picker.Relabel();
        Show();
    }

    private void Show()
    {
        bool show = _value != null && Open;
        Picker.SetTogglePressed(show);
        if (show && _inside.GetEditedObject() != _value) _inside.Edit(_value);
        if (!show && _inside.GetEditedObject() != null) _inside.Edit(null);
        InsideBox.Visible = show;
    }

    private void OnPicked(Resource value)
    {
        if (value != null && !_options.BaseType.IsInstanceOfType(value))
        {
            GD.PushWarning($"[GodotEnhancedInput] This slot takes a {_options.NameOf(_options.BaseType)}, not a {value.GetType().Name}.");
            Picker.EditedResource = _value;
            Picker.Relabel();
            return;
        }
        if (CycleWarning(Owner, value) is { } warning)
        {
            // Dropped, pasted or loaded: a resource inside itself (directly or through others) would never finish.
            GD.PushWarning(warning);
            Picker.EditedResource = _value;
            Picker.Relabel();
            return;
        }
        Open = true;
        Picked?.Invoke(value);
    }

    // Why putting a value into its owner would make a cycle (a condition, a Branch modifier or a composite input that
    // would hold itself), or null when it would not.
    private static string CycleWarning(GodotObject owner, Resource value) => (owner, value) switch
    {
        (InputCondition parent, InputCondition child) when ConditionGraph.WouldCycle(parent, child) => ReferenceEquals(parent, child)
            ? "[GodotEnhancedInput] A condition can't hold itself."
            : $"[GodotEnhancedInput] {child.Describe()} holds this condition already: putting it inside would make a cycle.",
        (InputModifier parent, InputModifier child) when BranchModifier.WouldCycle(parent, child)
            => "[GodotEnhancedInput] That modifier holds this Branch already: putting it inside would make a cycle.",
        (InputSource parent, InputSource child) when InputSource.WouldCycle(parent, child)
            => "[GodotEnhancedInput] That input holds this composite already: putting it inside would make a cycle.",
        _ => null,
    };

    private void OnSelected(Resource value, bool inspect)
    {
        if (inspect)
        {
            EditorInterface.Singleton.EditResource(value);   // "Edit" from the menu: open it in the whole Inspector
            return;
        }
        Open = !Open;
        Show();
    }
}
#endif
