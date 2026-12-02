#if TOOLS
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Godot's resource slot, with only the types that fit in its New menu — or, for modifiers, triggers and conditions,
/// one <c>New …</c> item that opens the searchable list (<see cref="TypeListPicker"/>) — and the value named by what it
/// is ("Action Held", "sprint triggered") instead of "Resource".
/// </summary>
[Tool]
[ExcludeFromCodeCoverage]
public partial class ResourceSlotPicker : EditorResourcePicker
{
    private const int ListId = 999;    // clear of the picker's own menu ids
    private const int FirstId = 1000;
    private readonly IReadOnlyList<Type> _types;
    private readonly Func<Type, string> _nameOf;

    /// <summary>For Godot (the editor recreates controls through their parameterless constructor).</summary>
    public ResourceSlotPicker() : this(Array.Empty<Type>(), t => t.Name) { }

    /// <summary>A slot offering <paramref name="types"/>, named by <paramref name="nameOf"/>.</summary>
    public ResourceSlotPicker(IReadOnlyList<Type> types, Func<Type, string> nameOf)
    {
        _types = types;
        _nameOf = nameOf;
    }

    /// <summary>When set, the New menu has one item, <see cref="ListLabel"/>, which calls this to open a list of types.</summary>
    public Action<Control, Action<Type>> OpenList { get; set; }

    /// <summary>The New item that opens the list ("New Condition…").</summary>
    public string ListLabel { get; set; } = "New…";

    /// <summary>How the value is named on the slot; by default its type's name.</summary>
    public Func<Resource, string> LabelOf { get; set; }

    /// <inheritdoc/>
    public override void _SetCreateOptions(GodotObject menuNode)
    {
        if (menuNode is not PopupMenu menu) return;
        if (OpenList != null)
        {
            var add = EditorInterface.Singleton?.GetEditorTheme()?.GetIcon("Add", "EditorIcons");
            if (add != null) menu.AddIconItem(add, ListLabel, ListId);
            else menu.AddItem(ListLabel, ListId);
            return;
        }
        for (int i = 0; i < _types.Count; i++)
        {
            var icon = IconOf(_types[i]);
            if (icon != null) menu.AddIconItem(icon, $"New {_nameOf(_types[i])}", FirstId + i);
            else menu.AddItem($"New {_nameOf(_types[i])}", FirstId + i);
        }
    }

    /// <inheritdoc/>
    public override bool _HandleMenuSelected(int id)
    {
        if (id == ListId)
        {
            OpenList?.Invoke(this, Create);
            return true;
        }
        int index = id - FirstId;
        if (index < 0 || index >= _types.Count) return false;
        Create(_types[index]);
        return true;
    }

    /// <summary>Puts a new resource of <paramref name="type"/> in the slot, as if picked from the menu.</summary>
    public void Create(Type type)
    {
        EditedResource = (Resource)Activator.CreateInstance(type);
        Relabel();
        EmitSignal(EditorResourcePicker.SignalName.ResourceChanged, EditedResource);
    }

    private string _label, _tooltip;

    /// <summary>
    /// Names the value on the slot: Godot names a resource of a script that is not a global class "Resource", and
    /// renames it whenever it refreshes the slot, so the name is put back each frame it differs.
    /// </summary>
    public void Relabel()
    {
        var value = EditedResource;
        _label = _tooltip = null;
        if (value != null && string.IsNullOrEmpty(value.ResourceName))
        {
            _label = LabelOf?.Invoke(value) ?? _nameOf(value.GetType());
            _tooltip = $"{_nameOf(value.GetType())}: {_label}";
        }
        Apply();
    }

    private void Apply()
    {
        if (string.IsNullOrEmpty(_label)) return;
        var button = GetChildren(true).OfType<Button>().FirstOrDefault();
        if (button == null) return;
        if (button.Text != _label) button.Text = _label;
        if (button.TooltipText != _tooltip) button.TooltipText = _tooltip;
    }

    /// <inheritdoc/>
    public override void _Ready() => SetProcess(true);

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (EditedResource == null) _label = null;
        else if (_label == null) Relabel();
        Apply();
    }

    /// <summary>The icon a type names with <c>[Icon]</c>, or null.</summary>
    public static Texture2D IconOf(Type type)
    {
        var path = type.GetCustomAttribute<IconAttribute>(inherit: true)?.Path;
        return string.IsNullOrEmpty(path) || !ResourceLoader.Exists(path) ? null : ResourceLoader.Load<Texture2D>(path);
    }
}
#endif
