# VirtualJoystick

![Godot Inspector showing the VirtualJoystick settings](../../assets/editor/VirtualJoystick.png)

An on-screen stick. One finger that starts inside the control moves the knob; the control writes a 2D value (length up to 1, up is −Y like a real stick) to its virtual control, and zero on release. With `VirtualJoystick.Floating`, the stick centres where the finger lands.

[API reference for VirtualJoystick](xref:GodotEnhancedInput.VirtualJoystick).

## Inspector settings

- **Radius**. How far the knob travels, in pixels, for a full value.
- **Floating**. Centre the stick where the finger touches down instead of in the middle of the control.
- **BaseColor**. Colour of the base.
- **KnobColor**. Colour of the knob.

## Example

Bind Move to the joystick's virtual control. Drag left and up, then release. Verify the action returns to its neutral value.

## Related guide

[Shared touch control configuration](TouchControl.md) · [On-screen controls](../../players-and-touch.md#on-screen-controls)
