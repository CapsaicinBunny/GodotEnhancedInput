#if TOOLS
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Compound inputs in the mapping inspector: the <b>Compound</b> menu next to Listen sets a mapping to WASD, the arrow
/// keys, IJKL or a two-key axis in one click, or takes the parts one after another — up, down, left, right for a 2D
/// axis, negative then positive for one axis — by listening (keys, mouse buttons, pad buttons, stick directions) or
/// from the input list. Keys alone give <c>keys:w/s/a/d</c> or <c>keys:a/d</c>; with anything else (or a key on one
/// side, like Left Shift) the parts become <c>axis2d(…)</c> or <c>axis1d(…)</c>. Listen alone records a single input.
/// </summary>
public partial class EnhancedInputDock
{
    private MenuButton _compound;
    private int _compoundNeeded;
    private ulong _compoundStartedMs;
    private readonly List<InputSource> _compoundParts = new();

    private const int ListenFourParts = 100, ListenTwoParts = 101, ChooseFourParts = 102, ChooseTwoParts = 103;

    private static readonly (int Id, string Label, string Path)[] CompoundPresets =
    {
        (0, "WASD", "keys:w/s/a/d"),
        (1, "Arrow keys", "keys:up/down/left/right"),
        (2, "IJKL", "keys:i/k/j/l"),
        (10, "A / D", "keys:a/d"),
        (11, "Left / Right arrows", "keys:left/right"),
        (12, "Down / Up arrows", "keys:down/up"),
    };

    private MenuButton BuildCompoundMenu()
    {
        _compound = new MenuButton
        {
            Text = "Compound", Flat = false, Icon = Icon("KeyboardPhysical") ?? Icon("Keyboard"),
            TooltipText = "Several keys or buttons as one input: a 2D axis from four (up, down, left, right) or one axis from two (negative, positive). Pick a preset, or take them one after another: by listening or from the input list.",
        };
        var popup = _compound.GetPopup();
        popup.AddSeparator("Four keys: a 2D axis");
        foreach (var (id, label, path) in CompoundPresets)
        {
            if (id == 10) popup.AddSeparator("Two keys: one axis");
            popup.AddItem(label, id);
            popup.SetItemTooltip(popup.GetItemIndex(id), path);
        }
        popup.AddSeparator("Your own inputs");
        popup.AddItem("Listen for 4 (up, down, left, right)…", ListenFourParts);
        popup.SetItemTooltip(popup.GetItemIndex(ListenFourParts), "Press four keys or buttons (or push a stick four ways) one after another: a 2D axis.");
        popup.AddItem("Listen for 2 (negative, positive)…", ListenTwoParts);
        popup.SetItemTooltip(popup.GetItemIndex(ListenTwoParts), "Press two keys or buttons one after another: one axis.");
        popup.AddItem("Choose 4 from the list…", ChooseFourParts);
        popup.SetItemTooltip(popup.GetItemIndex(ChooseFourParts), "Choose up, down, left and right from the input list, one after another: a 2D axis.");
        popup.AddItem("Choose 2 from the list…", ChooseTwoParts);
        popup.SetItemTooltip(popup.GetItemIndex(ChooseTwoParts), "Choose negative then positive from the input list: one axis.");
        popup.IdPressed += OnCompoundPicked;
        return _compound;
    }

    private void OnCompoundPicked(long id)
    {
        if (SelectedBinding() == null) return;
        switch (id)
        {
            case ListenFourParts: StartCompoundListening(4); return;
            case ListenTwoParts: StartCompoundListening(2); return;
            case ChooseFourParts: StartPickingParts(4); return;
            case ChooseTwoParts: StartPickingParts(2); return;
        }
        foreach (var (presetId, _, path) in CompoundPresets)
            if (presetId == id) ApplyPath(path);
    }

    /// <summary>Listens for the parts one after another, after those <paramref name="already"/> chosen (from the list).</summary>
    private void StartCompoundListening(int parts, IEnumerable<InputSource> already = null)
    {
        StopListening(null);
        _compoundParts.Clear();
        if (already != null) _compoundParts.AddRange(already);
        _compoundNeeded = parts;
        _compoundStartedMs = Time.GetTicksMsec();
        PromptCompound();
    }

    /// <summary>A part of a compound input of <paramref name="count"/> parts, for sentences ("up", "negative (left or down)").</summary>
    private static string PartName(int index, int count) => count == 4
        ? new[] { "up", "down", "left", "right" }[index]
        : new[] { "negative (left or down)", "positive (right or up)" }[index];

    /// <summary>A part of a compound input, as a label ("Up", "Negative").</summary>
    private static string ShortPartName(int index, int count) => count == 4
        ? new[] { "Up", "Down", "Left", "Right" }[index]
        : new[] { "Negative", "Positive" }[index];

    private string CompoundPart(int index) => PartName(index, _compoundNeeded);

    private void PromptCompound()
    {
        int index = _compoundParts.Count;
        string prompt = $"Press the key or button (or push the stick) for {CompoundPart(index)} ({index + 1} of {_compoundNeeded}).";
        string sofar = index == 0 ? string.Empty : $" So far: {string.Join(", ", _compoundParts.Select(p => InputPrompts.GetName(p)))}.";
        SetStatus($"{prompt} Esc cancels.");
        _status.AddThemeColorOverride("font_color", Accent);
        ShowInputHint($"{prompt}{sofar} Esc cancels.");
        _compound.Text = $"{index + 1} / {_compoundNeeded}…";
    }

    private void StopCompound(string message)
    {
        _compoundNeeded = 0;
        _compoundParts.Clear();
        if (_compound != null) _compound.Text = "Compound";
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
        var compound = CompoundOf(_compoundParts);
        var binding = SelectedBinding();
        StopCompound(null);
        if (binding == null) { SetStatus("The mapping is gone."); return; }
        Change("Assign input", binding, ActionBinding.PropertyName.Source, compound);
        SetStatus($"{binding.Action?.Name ?? "binding"}  ←  {InputSourcePath.Format(compound)}");
    }

    /// <summary>
    /// Plain physical keys make a key axis (<c>keys:a/d</c>, <c>keys:w/s/a/d</c>); anything else, a composite of the
    /// parts in the same order (<c>axis1d(negative, positive)</c>, <c>axis2d(up, down, left, right)</c>).
    /// </summary>
    private static InputSource CompoundOf(IReadOnlyList<InputSource> parts)
    {
        bool plainKeys = parts.All(p => p.Kind == SourceKind.Key && p.KeyMatch == KeyMatch.Physical && p.KeySide == KeyLocation.Unspecified);
        if (plainKeys)
            return parts.Count == 4
                ? InputSource.ForKeyAxis2D(parts[0].Key, parts[1].Key, parts[2].Key, parts[3].Key)
                : InputSource.ForKeyAxis1D(positive: parts[1].Key, negative: parts[0].Key);
        return InputSource.Composite(parts.Count == 4 ? CompositeMode.Axis2D : CompositeMode.Axis1D, parts.ToArray());
    }
}
#endif
