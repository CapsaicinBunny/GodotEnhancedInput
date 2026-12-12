using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// An on-screen button. Holds its virtual control at 1 while any finger that started on it is down, and lets go when the
/// last one lifts (buttons sharing a name each hold it: the control is 0 once all are up). Triggers on the bound action decide what a press means.
/// </summary>
[Tool]
[GlobalClass]
public partial class VirtualButton : TouchControl
{
    /// <summary>Label drawn on the button.</summary>
    [Export] public string Text { get; set; } = string.Empty;

    /// <summary>Colour when not pressed.</summary>
    [Export] public Color IdleColor { get; set; } = new(1f, 1f, 1f, 0.2f);
    /// <summary>Colour while pressed.</summary>
    [Export] public Color PressedColor { get; set; } = new(1f, 1f, 1f, 0.55f);

    /// <summary>Whether a finger is on the button.</summary>
    public bool IsPressed => Pointers.Count > 0;

    /// <summary>GDScript: whether a pointer holds the button now (<see cref="IsPressed"/>).</summary>
    public bool is_pressed() => IsPressed;

    /// <summary>Creates a button.</summary>
    public VirtualButton()
    {
        ControlName = "touch_button";
        CustomMinimumSize = new Vector2(72, 72);
    }

    private string _held;

    /// <inheritdoc/>
    protected override bool OnPointerDown(int pointer, Vector2 localPosition)
    {
        if (Pointers.Count == 0) _held = ControlName;   // the press holds the name it began with until its last finger lifts
        HoldControl(_held, new Vector4(1f, 0f, 0f, 0f));
        return true;
    }

    /// <inheritdoc/>
    protected override void OnPointerUp(int pointer)
    {
        if (Pointers.Count == 0) LetGoControl(_held);
    }

    /// <inheritdoc/>
    public override void _Draw()
    {
        float radius = Mathf.Min(Size.X, Size.Y) / 2f;
        DrawCircle(Size / 2f, radius, IsPressed ? PressedColor : IdleColor);
        if (!string.IsNullOrEmpty(Text))
        {
            var font = GetThemeDefaultFont();
            int fontSize = GetThemeDefaultFontSize();
            var textSize = font.GetStringSize(Text, HorizontalAlignment.Left, -1, fontSize);
            DrawString(font, Size / 2f - new Vector2(textSize.X / 2f, -textSize.Y / 4f), Text, HorizontalAlignment.Left, -1, fontSize);
        }
    }
}
