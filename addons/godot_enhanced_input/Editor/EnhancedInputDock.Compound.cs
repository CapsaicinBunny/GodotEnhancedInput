#if TOOLS
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Compound inputs in the mapping inspector: the <b>Compound</b> menu next to Listen builds a mapping's input from
/// one input per part of its control type (<see cref="CompoundLayout"/>) — presets that fit it (WASD and the arrow
/// keys for two axes, A / D for one, WASD with Q / E for three, the arrows with Q / E for a rotation, an XR pose or
/// ray), or the parts one after another, by listening (keys, mouse buttons, pad buttons, stick directions) or from the
/// input list. Plain keys on one or two axes give <c>keys:a/d</c> or <c>keys:w/s/a/d</c>; anything else the composite
/// (<c>axis2d(…)</c>, <c>axis3d(…)</c>, <c>pose(…)</c>). Listen alone records a single input.
/// </summary>
public partial class EnhancedInputDock
{
    private MenuButton _compound;
    private ulong _compoundStartedMs;
    // Listening for the parts one after another: the parts so far and the layout they fill (null: not doing that).
    private readonly List<InputSource> _compoundParts = new();
    private CompoundLayout _compoundLayout;
    private int _compoundNeeded => _compoundLayout?.Slots.Count ?? 0;

    private const int ListenFourParts = 100, ListenTwoParts = 101, ChooseFourParts = 102, ChooseTwoParts = 103, ListenEachPart = 104, ChooseEachPart = 105;

    // Which presets fit which parts: the layout of an action's control type, or none (any action without one).
    private enum PresetFit { TwoAxes, OneAxis, ThreeAxes, Rotation, Pose, Ray }

    private static readonly (int Id, PresetFit Fit, string Label, string Path)[] CompoundPresets =
    {
        (0, PresetFit.TwoAxes, "WASD", "keys:w/s/a/d"),
        (1, PresetFit.TwoAxes, "Arrow keys", "keys:up/down/left/right"),
        (2, PresetFit.TwoAxes, "IJKL", "keys:i/k/j/l"),
        (10, PresetFit.OneAxis, "A / D", "keys:a/d"),
        (11, PresetFit.OneAxis, "Left / Right arrows", "keys:left/right"),
        (12, PresetFit.OneAxis, "Down / Up arrows", "keys:down/up"),
        (20, PresetFit.ThreeAxes, "WASD, Q / E down and up", "axis3d(key:a, key:d, key:q, key:e, key:w, key:s)"),
        (21, PresetFit.ThreeAxes, "WASD, Ctrl / Space down and up", "axis3d(key:a, key:d, key:ctrl, key:space, key:w, key:s)"),
        (30, PresetFit.Rotation, "Arrows to look, Q / E to lean", "axis3d(key:down, key:up, key:right, key:left, key:e, key:q)"),
        (31, PresetFit.Rotation, "IJKL to look, U / O to lean", "axis3d(key:k, key:i, key:l, key:j, key:o, key:u)"),
        (40, PresetFit.Pose, "XR aim pose", "pose(@xr:aim/*)"),
        (41, PresetFit.Pose, "XR grip pose", "pose(@xr:grip/*)"),
        (50, PresetFit.Ray, "XR aim ray", "ray(@xr:aim/*)"),
        (51, PresetFit.Ray, "Mouse pointer ray", "ray(mouse:position)"),
    };

    private static readonly Dictionary<PresetFit, string> PresetHeadings = new()
    {
        [PresetFit.TwoAxes] = "Four keys: a 2D axis",
        [PresetFit.OneAxis] = "Two keys: one axis",
        [PresetFit.ThreeAxes] = "Six keys: three axes",
        [PresetFit.Rotation] = "Six keys: pitch, yaw and roll",
        [PresetFit.Pose] = "A whole pose",
        [PresetFit.Ray] = "A whole ray",
    };

    private MenuButton BuildCompoundMenu()
    {
        _compound = new MenuButton
        {
            Text = string.Empty, Flat = false, Icon = _ui.Icon("KeyboardPhysical") ?? _ui.Icon("Keyboard"),
            TooltipText = "Compound: one input made of several, one per part of the control type (−X and +X for each axis; pitch, yaw and roll for a "
                          + "rotation; a pose's position and orientation): pick a preset, or take the parts one after another, by listening or from the input list.",
        };
        var popup = _compound.GetPopup();
        popup.AboutToPopup += FillCompoundMenu;
        popup.IdPressed += OnCompoundPicked;
        return _compound;
    }

    /// <summary>The menu for the selected mapping: the presets that fit its control type, then its own parts.</summary>
    private void FillCompoundMenu()
    {
        var popup = _compound.GetPopup();
        popup.Clear();
        var binding = SelectedBinding();
        var layout = binding == null ? null : CompoundLayout.For(binding.Action?.ValueKind ?? ActionValueKind.Digital);
        var fits = layout == null ? new[] { PresetFit.TwoAxes, PresetFit.OneAxis } : FitsOf(binding.Action.ValueKind);
        foreach (var fit in fits)
        {
            popup.AddSeparator(PresetHeadings[fit]);
            foreach (var (id, presetFit, label, path) in CompoundPresets)
            {
                if (presetFit != fit) continue;
                popup.AddItem(label, id);
                popup.SetItemTooltip(popup.GetItemIndex(id), path);
            }
        }
        popup.AddSeparator("Your own inputs");
        if (layout == null)
        {
            // No parts of its own (a button, an integer…): two axes or one, as keys or buttons.
            AddSequenceItems(popup, CompoundLayout.ForMode(CompositeMode.Axis2D), ListenFourParts, ChooseFourParts);
            AddSequenceItems(popup, CompoundLayout.ForMode(CompositeMode.Axis1D), ListenTwoParts, ChooseTwoParts);
        }
        else AddSequenceItems(popup, layout, ListenEachPart, ChooseEachPart);
    }

    private static PresetFit[] FitsOf(ActionValueKind kind) => kind switch
    {
        ActionValueKind.Axis1D => new[] { PresetFit.OneAxis },
        ActionValueKind.Axis2D => new[] { PresetFit.TwoAxes },
        ActionValueKind.Axis3D => new[] { PresetFit.ThreeAxes },
        ActionValueKind.Euler or ActionValueKind.Quaternion => new[] { PresetFit.Rotation },
        ActionValueKind.Pose3D => new[] { PresetFit.Pose },
        ActionValueKind.Ray3D => new[] { PresetFit.Ray },
        _ => new PresetFit[0],
    };

    private static void AddSequenceItems(PopupMenu popup, CompoundLayout layout, int listenId, int chooseId)
    {
        string names = string.Join(", ", layout.Slots.Select(s => s.Label));
        int count = layout.Slots.Count;
        if (!layout.IsAxes)
        {
            // A pose's or ray's later fields are optional: each is set on its own, under Parts.
            popup.AddItem($"Set {names} under Parts", chooseId);
            popup.SetItemDisabled(popup.GetItemIndex(chooseId), true);
            return;
        }
        popup.AddItem($"Listen for each part ({names})…", listenId);
        popup.SetItemTooltip(popup.GetItemIndex(listenId), $"Press {count} keys or buttons (or push a stick one way) one after another: {string.Join(", ", layout.Slots.Select(s => s.Name))}.");
        popup.AddItem($"Choose each part from the list ({names})…", chooseId);
        popup.SetItemTooltip(popup.GetItemIndex(chooseId), $"Choose the {count} parts from the input list, one after another.");
    }

    private void OnCompoundPicked(long id)
    {
        var binding = SelectedBinding();
        if (binding == null) return;
        var layout = CompoundLayout.For(binding.Action?.ValueKind ?? ActionValueKind.Digital);
        switch (id)
        {
            case ListenFourParts: StartCompoundListening(CompoundLayout.ForMode(CompositeMode.Axis2D)); return;
            case ListenTwoParts: StartCompoundListening(CompoundLayout.ForMode(CompositeMode.Axis1D)); return;
            case ChooseFourParts: StartPickingParts(CompoundLayout.ForMode(CompositeMode.Axis2D)); return;
            case ChooseTwoParts: StartPickingParts(CompoundLayout.ForMode(CompositeMode.Axis1D)); return;
            case ListenEachPart: StartCompoundListening(layout); return;
            case ChooseEachPart: if (layout?.IsAxes == true) StartPickingParts(layout); return;
        }
        foreach (var (presetId, _, _, path) in CompoundPresets)
        {
            if (presetId != id) continue;
            var source = BindingEditing.KeepSettings(InputSourcePath.ParseOrNull(path), binding.Source);
            if (source != null) AssignParts("Assign input", binding, layout, source);
        }
    }

    /// <summary>Listens for the parts of <paramref name="layout"/> one after another, after those <paramref name="already"/> chosen (from the list).</summary>
    private void StartCompoundListening(CompoundLayout layout, IEnumerable<InputSource> already = null)
    {
        if (layout == null || !layout.IsAxes) return;
        StopListening(null);
        _compoundParts.Clear();
        if (already != null) _compoundParts.AddRange(already);
        _compoundLayout = layout;
        _compoundStartedMs = Time.GetTicksMsec();
        PromptCompound();
    }

    private string CompoundPart(int index) => _compoundLayout.Slots[index].Name;

    private void PromptCompound()
    {
        int index = _compoundParts.Count;
        string prompt = $"Press the key or button (or push the stick) for {CompoundPart(index)} ({index + 1} of {_compoundNeeded}).";
        string sofar = index == 0 ? string.Empty : $" So far: {string.Join(", ", _compoundParts.Select(p => InputPrompts.GetName(p)))}.";
        SetStatus($"{prompt} Esc cancels.");
        _status.AddThemeColorOverride("font_color", _ui.Accent);
        ShowInputHint($"{prompt}{sofar} Esc cancels.");
        _compound.Text = $"{index + 1} / {_compoundNeeded}…";
    }

    private void StopCompound(string message)
    {
        _compoundLayout = null;
        _compoundParts.Clear();
        if (_compound != null) _compound.Text = string.Empty;   // icon only
        _status?.AddThemeColorOverride("font_color", DimColor);
        ShowInputHint(null);
        if (message != null) SetStatus(message);
    }

    /// <summary>
    /// While listening for a compound input: each key, mouse button or pad button press, or stick pushed one way, is the
    /// next part (the wheel counts, a notch at a time); Esc cancels. The click that picked the menu item is skipped, and
    /// other input is ignored.
    /// </summary>
    private void HandleCompoundKey(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventKey { Pressed: true, Echo: false } key:
                GetViewport().SetInputAsHandled();
                if (key.Keycode == Key.Escape || key.PhysicalKeycode == Key.Escape)
                {
                    StopCompound("Canceled.");
                    return;
                }
                break;
            case InputEventMouseButton { Pressed: true }:
                GetViewport().SetInputAsHandled();
                if (Time.GetTicksMsec() - _compoundStartedMs < ListenGraceSeconds * 1000) return;
                break;
            case InputEventJoypadButton { Pressed: true }:
            case InputEventJoypadMotion:
                GetViewport().SetInputAsHandled();
                break;
            default:
                return;
        }
        var source = InputSource.FromEvent(@event);
        if (source == null || source.Kind is not (SourceKind.Key or SourceKind.MouseButton or SourceKind.JoyButton or SourceKind.JoyAxis)) return;
        string path = InputSourcePath.Format(source);
        if (_compoundParts.Any(part => InputSourcePath.Format(part) == path))
        {
            // A stick held one way keeps sending: only a new press says something.
            if (@event is InputEventJoypadMotion) return;
            string again = $"{InputPrompts.GetName(source)} is already one of the parts: press another one for {CompoundPart(_compoundParts.Count)}. Esc cancels.";
            SetStatus(again);
            ShowInputHint(again);
            return;
        }
        _compoundParts.Add(source);
        if (_compoundParts.Count < _compoundNeeded)
        {
            PromptCompound();
            return;
        }
        var binding = SelectedBinding();
        var layout = _compoundLayout;
        var compound = layout.Build(_compoundParts, binding?.Source);
        StopCompound(null);
        if (binding == null) { SetStatus("The mapping is gone."); return; }
        AssignParts("Assign input", binding, layout, compound);
    }
}
#endif
