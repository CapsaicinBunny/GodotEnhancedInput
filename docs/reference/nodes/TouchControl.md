# TouchControl

Base for on-screen controls. Follows fingers that start inside the control (and, optionally, the left mouse button for testing on desktop), writes to a named virtual control of a user (the `InputUserNode` that `TouchControl.UserNode` points to, or `TouchControl.User` set in code), and marks the events it uses as handled so they do not also act as gameplay touches or clicks. Bind the control's name with an `InputSource` of kind `SourceKind.Virtual`.

[API reference for TouchControl](xref:GodotEnhancedInput.TouchControl).

## Inspector settings

- **UserNode**. The `InputUserNode` whose user this control writes to (when `TouchControl.User` is not set). Changed while pressed, what the control held is cut off on the old user (`InputEndReason.DeviceReassigned`).
- **ControlName**. The virtual control name this control writes, e.g. "touch_move".
- **AcceptMouse**. Also react to the left mouse button (real mouse only, not touch-emulated clicks).
- **Visibility**. When the control is shown.
- **KeepInSafeArea**. Keep the control inside the screen's safe area (notches, rounded corners, system bars). On by default.

## Related guide

[godot integration](../../godot-integration.md)
