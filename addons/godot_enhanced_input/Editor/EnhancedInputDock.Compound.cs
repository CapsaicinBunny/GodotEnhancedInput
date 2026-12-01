#if TOOLS
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Compound key inputs in the mapping inspector: the <b>Compound</b> menu next to Listen sets a mapping to WASD, the
/// arrow keys, IJKL or a two-key axis in one click, or listens for the keys one after another — up, down, left, right
/// for a 2D axis (<c>keys:w/s/a/d</c>), negative then positive for one axis (<c>keys:a/d</c>). Listen alone records a
/// single key.
/// </summary>
public partial class EnhancedInputDock
{
    private MenuButton _compound;
    private int _compoundNeeded;
    private readonly List<Key> _compoundKeys = new();

    private const int ListenFourKeys = 100, ListenTwoKeys = 101;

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
            TooltipText = "Several keys as one input: a 2D axis from four keys (up, down, left, right) or one axis from two (negative, positive). Pick a preset, or listen for the keys one after another.",
        };
        var popup = _compound.GetPopup();
        popup.AddSeparator("Four keys: a 2D axis");
        foreach (var (id, label, path) in CompoundPresets)
        {
            if (id == 10) popup.AddSeparator("Two keys: one axis");
            popup.AddItem(label, id);
            popup.SetItemTooltip(popup.GetItemIndex(id), path);
        }
        popup.AddSeparator("Your own keys");
        popup.AddItem("Listen for 4 keys (up, down, left, right)…", ListenFourKeys);
        popup.AddItem("Listen for 2 keys (negative, positive)…", ListenTwoKeys);
        popup.IdPressed += OnCompoundPicked;
        return _compound;
    }

    private void OnCompoundPicked(long id)
    {
        if (SelectedBinding() == null) return;
        switch (id)
        {
            case ListenFourKeys: StartCompoundListening(4); return;
            case ListenTwoKeys: StartCompoundListening(2); return;
        }
        foreach (var (presetId, _, path) in CompoundPresets)
            if (presetId == id) ApplyPath(path);
    }

    private void StartCompoundListening(int keys)
    {
        StopListening(null);
        _compoundKeys.Clear();
        _compoundNeeded = keys;
        PromptCompound();
    }

    private string CompoundPart(int index) => _compoundNeeded == 4
        ? new[] { "up", "down", "left", "right" }[index]
        : new[] { "negative (left or down)", "positive (right or up)" }[index];

    private void PromptCompound()
    {
        int index = _compoundKeys.Count;
        string prompt = $"Press the key for {CompoundPart(index)} ({index + 1} of {_compoundNeeded}).";
        string sofar = index == 0 ? string.Empty : $" So far: {string.Join(", ", _compoundKeys.Select(k => OS.GetKeycodeString(k)))}.";
        SetStatus($"{prompt} Esc cancels.");
        _status.AddThemeColorOverride("font_color", Accent);
        ShowInputHint($"{prompt}{sofar} Esc cancels.");
        _compound.Text = $"{index + 1} / {_compoundNeeded}…";
    }

    private void StopCompound(string message)
    {
        _compoundNeeded = 0;
        _compoundKeys.Clear();
        if (_compound != null) _compound.Text = "Compound";
        _status?.AddThemeColorOverride("font_color", DimColor);
        ShowInputHint(null);
        if (message != null) SetStatus(message);
    }

    /// <summary>While listening for a compound input: each key press is the next part; Esc cancels. Other input is ignored.</summary>
    private void HandleCompoundKey(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Echo: false } key) return;
        GetViewport().SetInputAsHandled();
        if (key.Keycode == Key.Escape || key.PhysicalKeycode == Key.Escape)
        {
            StopCompound("Canceled.");
            return;
        }
        var source = InputSource.FromEvent(@event);
        if (source == null || source.Kind != SourceKind.Key) return;
        if (_compoundKeys.Contains(source.Key))
        {
            string again = $"{InputPrompts.GetName(source)} is already one of the keys: press another one for {CompoundPart(_compoundKeys.Count)}. Esc cancels.";
            SetStatus(again);
            ShowInputHint(again);
            return;
        }
        _compoundKeys.Add(source.Key);
        if (_compoundKeys.Count < _compoundNeeded)
        {
            PromptCompound();
            return;
        }
        var keys = _compoundKeys;
        var compound = _compoundNeeded == 4
            ? InputSource.ForKeyAxis2D(keys[0], keys[1], keys[2], keys[3])
            : InputSource.ForKeyAxis1D(positive: keys[1], negative: keys[0]);
        var binding = SelectedBinding();
        StopCompound(null);
        if (binding == null) { SetStatus("The mapping is gone."); return; }
        Change("Assign input", binding, ActionBinding.PropertyName.Source, compound);
        SetStatus($"{binding.Action?.Name ?? "binding"}  ←  {InputSourcePath.Format(compound)}");
    }
}
#endif
