# VirtualButton

![Godot Inspector showing the VirtualButton settings](../../assets/editor/VirtualButton.png)

An on-screen button. Writes 1 to its virtual control while any finger that started on it is down, and 0 when the last one lifts. Triggers on the bound action decide what a press means.

[API reference for VirtualButton](xref:GodotEnhancedInput.VirtualButton).

## Inspector settings

- **Text**. Label drawn on the button.
- **IdleColor**. Colour when not pressed.
- **PressedColor**. Colour while pressed.

## Example

Bind Jump to the button's virtual control with a Pressed trigger. Touch and hold the button, then release and touch again. Each press should fire once.

## Related guide

[Shared touch control configuration](TouchControl.md) · [On-screen controls](../../players-and-touch.md#on-screen-controls)
