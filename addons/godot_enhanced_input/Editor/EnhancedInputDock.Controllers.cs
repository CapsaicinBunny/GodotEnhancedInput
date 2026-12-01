#if TOOLS
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The kinds of controller a mapping works on (<see cref="ActionBinding.Controllers"/>), in the mapping inspector: a
/// <b>Controllers</b> menu (any controller, a whole family, or models one by one), a tag in the mapping tree, and the
/// mapping's glyphs drawn in its family's style. Choosing an input under a make in the input list sets it too.
/// </summary>
public partial class EnhancedInputDock
{
    private MenuButton _controllersMenu;

    private const int AnyControllerId = 0, OtherPadsId = 1, FamilyIdBase = 100, TypeIdBase = 200;

    private Control BuildControllersField()
    {
        _controllersMenu = new MenuButton
        {
            Text = "Any controller", Flat = false, Icon = Icon("JoyButton"), Alignment = HorizontalAlignment.Left,
            TooltipText = "Which controllers this mapping works on. Limited to a make (PlayStation, Xbox…), its pad input is read only from "
                          + "those pads and its prompts show only for them, so another make's mapping can put a different action on the same button. "
                          + "Keys, mouse and touch are not affected.",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        var popup = _controllersMenu.GetPopup();
        popup.HideOnCheckableItemSelection = false;
        popup.AboutToPopup += FillControllersMenu;
        popup.IdPressed += OnControllersPicked;
        return _ui.Field("Controllers", _controllersMenu);
    }

    /// <summary>Shows the selected mapping's controllers on the menu button.</summary>
    private void ShowControllers(ActionBinding binding)
    {
        if (_controllersMenu == null) return;
        var set = binding?.Controllers ?? ControllerTypes.None;
        _controllersMenu.Text = ControllerTypeSets.Describe(set);
        _controllersMenu.Disabled = binding == null;
        if (set == ControllerTypes.None) _controllersMenu.RemoveThemeColorOverride("font_color");
        else _controllersMenu.AddThemeColorOverride("font_color", _ui.Controller);
    }

    private void FillControllersMenu()
    {
        var popup = _controllersMenu.GetPopup();
        popup.Clear();
        var set = SelectedBinding()?.Controllers ?? ControllerTypes.None;
        popup.AddRadioCheckItem("Any controller", AnyControllerId);
        popup.SetItemChecked(popup.GetItemIndex(AnyControllerId), set == ControllerTypes.None);
        for (int f = 0; f < ControllerTypeSets.Families.Count; f++)
        {
            var (name, family, types) = ControllerTypeSets.Families[f];
            popup.AddSeparator(name);
            popup.AddCheckItem($"All {name}", FamilyIdBase + f);
            popup.SetItemChecked(popup.GetItemIndex(FamilyIdBase + f), (set & family) == family);
            foreach (var type in types)
            {
                int id = TypeIdBase + BitOf(type);
                popup.AddCheckItem("    " + ControllerTypeSets.NameOf(type), id);
                popup.SetItemChecked(popup.GetItemIndex(id), (set & type) != 0);
            }
        }
        popup.AddSeparator();
        popup.AddCheckItem("Other pads (not recognised)", OtherPadsId);
        popup.SetItemChecked(popup.GetItemIndex(OtherPadsId), (set & ControllerTypes.OtherPads) != 0);
    }

    private static int BitOf(ControllerTypes type)
    {
        int bit = 0;
        for (int value = (int)type; value > 1; value >>= 1) bit++;
        return bit;
    }

    private void OnControllersPicked(long id)
    {
        var binding = SelectedBinding();
        if (binding == null) return;
        var set = binding.Controllers;
        if (id == AnyControllerId) set = ControllerTypes.None;
        else if (id == OtherPadsId) set ^= ControllerTypes.OtherPads;
        else if (id >= TypeIdBase) set ^= (ControllerTypes)(1 << (int)(id - TypeIdBase));
        else
        {
            var family = ControllerTypeSets.Families[(int)(id - FamilyIdBase)].Set;
            set = (set & family) == family ? set & ~family : set | family;
        }
        if (set == binding.Controllers) return;
        Change("Set mapping controllers", binding, ActionBinding.PropertyName.Controllers, (int)set);
        SetStatus($"{binding.Action?.Name ?? "binding"}: {ControllerTypeSets.Describe(set)}");
        FillControllersMenu();   // the menu stays open: show the new checks
    }

    /// <summary>The style a mapping's glyphs are drawn in: its controllers' when they share one, else the preview's (null: glyphs off).</summary>
    private JoypadStyle? GlyphStyleFor(ActionBinding binding)
    {
        var preview = GlyphStyle();
        if (preview == null) return null;
        return ControllerTypeSets.StyleOf(binding?.Controllers ?? ControllerTypes.None) ?? preview;
    }

    /// <summary>The mapping tree's tag for a mapping limited to some controllers ("PlayStation", "DualSense"), or null.</summary>
    private static string ControllersTag(ActionBinding binding)
    {
        var set = binding?.Controllers ?? ControllerTypes.None;
        if (set == ControllerTypes.None) return null;
        string text = ControllerTypeSets.Describe(set);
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
        if (binding == null || binding.Controllers == ControllerTypes.None || @event is not (InputEventJoypadButton or InputEventJoypadMotion)) return string.Empty;
        var family = ControllerDetection.Detect(@event.Device);
        if (ControllerTypeSets.Allows(binding.Controllers, family)) return string.Empty;
        return $"  ·  pressed on a {ControllerDetection.DisplayName(family)}: taken by position for {ControllerTypeSets.Describe(binding.Controllers)}";
    }
}
#endif
