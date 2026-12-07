#if TOOLS
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The editor of an action, mapping context or config property on the plugin's own resources (a condition's action, a
/// macro step's action…): one dropdown of the project's files of that kind, in place of Godot's resource slot, so the
/// property has a single editor under its own name.
/// </summary>
[Tool]
[ExcludeFromCodeCoverage]
public partial class AssetProperty : EditorProperty
{
    private readonly OptionButton _picker = new() { FitToLongestItem = false, SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true };
    private readonly string _className;
    private bool _updating;

    /// <summary>For Godot (the editor recreates editors through their parameterless constructor).</summary>
    public AssetProperty() : this(nameof(EnhancedInputAction)) { }

    /// <summary>An editor listing the project's files of one asset class.</summary>
    public AssetProperty(string className)
    {
        _className = className;
        AddChild(_picker);
        AddFocusable(_picker);
        _picker.ItemSelected += OnSelected;
    }

    /// <inheritdoc/>
    public override void _UpdateProperty()
    {
        _updating = true;
        var current = GetEditedObject()?.Get(GetEditedProperty()).AsGodotObject() as Resource;
        _picker.Clear();
        _picker.AddItem("(none)");
        _picker.SetItemMetadata(0, string.Empty);
        _picker.Selected = 0;
        bool found = current == null;
        foreach (var path in EnhancedInputAssets.Paths(_className))
        {
            int index = _picker.ItemCount;
            _picker.AddItem(path.GetFile().GetBaseName());
            _picker.SetItemTooltip(index, path);
            _picker.SetItemMetadata(index, path);
            if (current != null && path == current.ResourcePath) { _picker.Selected = index; found = true; }
        }
        if (!found)
        {
            // Made in code or inside another file: shown, but only files can be picked.
            int index = _picker.ItemCount;
            _picker.AddItem($"{NameOf(current)} (not a file)");
            _picker.SetItemMetadata(index, current.ResourcePath ?? string.Empty);
            _picker.SetItemDisabled(index, true);
            _picker.Selected = index;
        }
        _picker.TooltipText = current == null ? "Pick one of the project's files." : current.ResourcePath;
        _updating = false;
    }

    private static string NameOf(Resource resource) => resource switch
    {
        EnhancedInputAction action => action.GetDisplayName(),
        EnhancedInputMappingContext context => context.Name,
        _ => resource.ResourceName,
    };

    private void OnSelected(long index)
    {
        if (_updating) return;
        string path = _picker.GetItemMetadata((int)index).AsString();
        var value = string.IsNullOrEmpty(path) ? null : ResourceLoader.Load(path);
        EmitChanged(GetEditedProperty(), value);
    }
}
#endif
