#if TOOLS
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The editor of a list of conditions (All of, Any of): each a named slot (<see cref="ResourceSlotParts"/>) that opens
/// in place, with buttons to move it up or down or remove it, and an Add button that opens the searchable list. Godot's
/// own list would name each "Resource" and offer every resource type in the engine.
/// </summary>
[Tool]
[ExcludeFromCodeCoverage]
public partial class ResourceListProperty : EditorProperty
{
    private readonly SlotOptions _options;
    private readonly Label _count;
    private readonly VBoxContainer _rows;
    private readonly List<Resource> _shown = new();
    private readonly List<ResourceSlotParts> _slots = new();
    private readonly HashSet<ulong> _closed = new();

    /// <summary>For Godot (the editor recreates editors through their parameterless constructor).</summary>
    public ResourceListProperty() : this(new SlotOptions(), "Add") { }

    internal ResourceListProperty(SlotOptions options, string addLabel)
    {
        _options = options;
        _count = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        AddChild(_count);

        var box = new VBoxContainer();
        _rows = new VBoxContainer();
        box.AddChild(_rows);
        var add = new Button { Text = addLabel + "…", Icon = Icon("Add"), SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        add.Pressed += () => _options.OpenList?.Invoke(add, type => Edit(list => list.Add((Resource)Activator.CreateInstance(type))));
        box.AddChild(add);
        AddChild(box);
        SetBottomEditor(box);
    }

    private Godot.Collections.Array Current => GetEditedObject()?.Get(GetEditedProperty()).AsGodotArray();

    /// <inheritdoc/>
    public override void _UpdateProperty()
    {
        var list = Current ?? new Godot.Collections.Array();
        string noun = _options.NameOf(_options.BaseType).ToLowerInvariant();
        _count.Text = list.Count == 1 ? $"1 {noun}" : $"{list.Count} {noun}s";
        if (Same(list))
        {
            foreach (var slot in _slots) slot.Picker.Relabel();
            return;
        }
        Rebuild(list);
    }

    private bool Same(Godot.Collections.Array list)
    {
        if (list.Count != _shown.Count) return false;
        for (int i = 0; i < list.Count; i++)
            if (list[i].AsGodotObject() != _shown[i]) return false;
        return true;
    }

    private void Rebuild(Godot.Collections.Array list)
    {
        foreach (var child in _rows.GetChildren()) child.QueueFree();
        _shown.Clear();
        _slots.Clear();
        for (int i = 0; i < list.Count; i++)
        {
            int index = i;
            var value = list[i].AsGodotObject() as Resource;
            var slot = new ResourceSlotParts(_options) { Open = value == null || !_closed.Contains(value.GetInstanceId()), Owner = GetEditedObject() };
            slot.Picked += picked => Edit(items => items[index] = picked);
            slot.Picker.ResourceSelected += (selected, _) =>
            {
                if (selected == null) return;
                if (slot.Open) _closed.Remove(selected.GetInstanceId());
                else _closed.Add(selected.GetInstanceId());
            };

            var row = new VBoxContainer();
            var head = new HBoxContainer();
            head.AddChild(new Label { Text = $"{i + 1}", CustomMinimumSize = new Vector2(18, 0) });
            head.AddChild(slot.Picker);
            head.AddChild(IconButton("ArrowUp", "Move up", index > 0, () => Edit(items => Swap(items, index, index - 1))));
            head.AddChild(IconButton("ArrowDown", "Move down", index < list.Count - 1, () => Edit(items => Swap(items, index, index + 1))));
            head.AddChild(IconButton("Remove", "Remove", true, () => Edit(items => items.RemoveAt(index))));
            row.AddChild(head);
            row.AddChild(slot.InsideBox);
            _rows.AddChild(row);
            slot.Set(value);
            _shown.Add(value);
            _slots.Add(slot);
        }
    }

    // Changes a copy (which keeps the list's element type) and sets it, with undo.
    private void Edit(Action<Godot.Collections.Array> change)
    {
        var copy = (Current ?? new Godot.Collections.Array()).Duplicate();
        change(copy);
        EmitChanged(GetEditedProperty(), copy);
    }

    private static void Swap(Godot.Collections.Array items, int a, int b) => (items[a], items[b]) = (items[b], items[a]);

    private static Button IconButton(string icon, string tip, bool enabled, Action pressed)
    {
        var button = new Button { Icon = Icon(icon), Flat = true, TooltipText = tip, Disabled = !enabled };
        button.Pressed += pressed;
        return button;
    }

    private static Texture2D Icon(string name)
    {
        var theme = EditorInterface.Singleton?.GetEditorTheme();
        return theme != null && theme.HasIcon(name, "EditorIcons") ? theme.GetIcon(name, "EditorIcons") : null;
    }
}
#endif
