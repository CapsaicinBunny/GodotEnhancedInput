using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// An invisible area — say the right half of the screen — that turns a drag starting inside it into
/// per-tick movement on its virtual control (pixels × <see cref="Sensitivity"/>), for camera look.
/// Optionally writes 1 to <see cref="PressedControlName"/> while touched.
/// </summary>
[Tool]
[GlobalClass]
public partial class TouchZone : TouchControl
{
    [IgnoreMember]
    private int _pointer = int.MinValue;

    /// <summary>Multiplier from pixels dragged to the value added.</summary>
    [Export] public float Sensitivity { get; set; } = 1f;

    /// <summary>Optional virtual control set to 1 while the zone is touched.</summary>
    [Export] public string PressedControlName { get; set; } = string.Empty;

    /// <summary>Draw the zone's outline in game (for layout work).</summary>
    [Export] public bool ShowOutline { get; set; }

    /// <summary>Creates a touch zone.</summary>
    public TouchZone()
    {
        ControlName = "touch_look";
    }

    /// <inheritdoc/>
    protected override IEnumerable<string> WrittenControls
    {
        get
        {
            if (!string.IsNullOrEmpty(ControlName)) yield return ControlName;
            if (!string.IsNullOrEmpty(PressedControlName)) yield return PressedControlName;
        }
    }

    [IgnoreMember]
    private string _pressedHeld;
    [IgnoreMember]
    private string _moved;

    /// <inheritdoc/>
    [IgnoreMember]
    protected override bool OnPointerDown(int pointer, Vector2 localPosition)
    {
        if (_pointer != int.MinValue) return false;
        _pointer = pointer;
        _moved = ControlName;                // the drag writes the name it began with, the one a cut-off cancels
        _pressedHeld = PressedControlName;   // the press lets go of the name it began with
        HoldControl(_pressedHeld, new Vector4(1f, 0f, 0f, 0f));
        return true;
    }

    /// <inheritdoc/>
    [IgnoreMember]
    protected override void OnPointerMove(int pointer, Vector2 localPosition, Vector2 relative)
    {
        if (pointer == _pointer) Writer?.AddToVirtualControl(_moved, relative * Sensitivity);
    }

    /// <inheritdoc/>
    [IgnoreMember]
    protected override void OnPointerUp(int pointer)
    {
        if (pointer != _pointer) return;
        _pointer = int.MinValue;
        LetGoControl(_pressedHeld);
    }

    /// <inheritdoc/>
    public override void _Draw()
    {
        if (ShowOutline || Engine.IsEditorHint()) DrawRect(new Rect2(Vector2.Zero, Size), new Color(1f, 1f, 1f, 0.25f), filled: false, width: 2f);
    }
}
