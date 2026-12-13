#if TOOLS
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Mappings for one make of controller (<see cref="ActionBinding.Controllers"/>): an input chosen under Xbox,
/// PlayStation, Nintendo Switch or Steam Deck in the input list limits the mapping to that make's pads. The mapping
/// inspector says so under the input, with <b>Any controller</b> to lift it; the tree tags the mapping, and its glyphs
/// and name follow the make.
/// </summary>
public partial class EnhancedInputDock
{
    private HBoxContainer _limitRow;
    private Label _limitText;

    /// <summary>The line under the input of a mapping limited to some controllers (hidden otherwise).</summary>
    private HBoxContainer BuildLimitRow()
    {
        _limitRow = _ui.Row(6);
        _limitText = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        _limitText.AddThemeColorOverride("font_color", _ui.Controller);
        _limitText.AddThemeFontSizeOverride("font_size", Mathf.RoundToInt(_ui.BaseFontSize * 0.9f));
        _limitRow.AddChild(_limitText);
        var any = _ui.Button("Any controller", ClearControllers, null,
            "Let this mapping work on every controller again (the pad input reads any pad). Ctrl+Z undoes it.");
        any.Flat = true;
        _limitRow.AddChild(any);
        _limitRow.Visible = false;
        return _limitRow;
    }

    /// <summary>Shows which controllers the selected mapping works on, when it is limited.</summary>
    private void ShowLimit(ActionBinding binding)
    {
        if (_limitRow == null) return;
        var set = binding?.Controllers ?? ControllerFamilies.None;
        _limitRow.Visible = set != ControllerFamilies.None;
        if (set == ControllerFamilies.None) return;
        _limitText.Text = $"{ControllerBrands.Describe(set)} controllers only";
        _limitText.TooltipText = $"This mapping reads only {ControllerBrands.Describe(set)} pads, and its prompts show only for them: another make's "
                                 + "mapping can put a different action on the same button. Set by choosing the input under that make in the input list.";
    }

    private void ClearControllers()
    {
        var binding = SelectedBinding();
        if (binding == null || binding.Controllers == ControllerFamilies.None) return;
        Change("Set mapping controllers", binding, ActionBinding.PropertyName.Controllers, (int)ControllerFamilies.None);
        SetStatus($"{binding.Action?.Name ?? "binding"}: any controller");
    }

    /// <summary>The style a mapping's glyphs are drawn in: its controllers' when they share one, else the preview's (null: glyphs off).</summary>
    private JoypadStyle? GlyphStyleFor(ActionBinding binding)
    {
        var preview = GlyphStyle();
        if (preview == null) return null;
        return ControllerBrands.StyleOf(binding?.Controllers ?? ControllerFamilies.None) ?? preview;
    }

    /// <summary>The mapping tree's tag for a mapping limited to some controllers ("PlayStation"), or null.</summary>
    private static string ControllersTag(ActionBinding binding)
    {
        var set = binding?.Controllers ?? ControllerFamilies.None;
        if (set == ControllerFamilies.None) return null;
        string text = ControllerBrands.Describe(set);
        if (text.Length <= 24) return text;
        var names = text.Split(", ");
        return $"{names[0]} +{names.Length - 1}";   // "Xbox +3": the full list is in the inspector
    }

    /// <summary>
    /// Listening on a mapping limited to other controllers: the button is still taken by position, and the status says
    /// which controller it came from.
    /// </summary>
    private string ListenNote(ActionBinding binding, InputEvent @event)
    {
        if (binding == null || binding.Controllers == ControllerFamilies.None || @event is not (InputEventJoypadButton or InputEventJoypadMotion)) return string.Empty;
        var family = ControllerDetection.Detect(@event.Device);
        if (ControllerBrands.Allows(binding.Controllers, family)) return string.Empty;
        return $"  ·  pressed on a {ControllerDetection.DisplayName(family)}: taken by position for {ControllerBrands.Describe(binding.Controllers)}";
    }
}
#endif
