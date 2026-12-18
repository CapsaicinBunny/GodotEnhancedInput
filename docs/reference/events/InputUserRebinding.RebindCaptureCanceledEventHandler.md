# InputUserRebinding.RebindCaptureCanceled

Raised when a capture ended without a press, with its slot and the `RebindCaptureStatus` it ended with, the handle's `Status`: `Canceled` for a cancel key or button, `RebindCapture.Cancel`, `InputUserRebinding.ForceCancelCapture` or the session it ran in ending; `TimedOut` for its timeout; `Replaced` for another capture beginning. The capture is already over and its handle's status is final. Not raised when the user closes (the handle's `Canceled` still is, as `Canceled`).

Publisher: [InputUserRebinding](../customization/InputUserRebinding.md).

[Generated API reference](xref:GodotEnhancedInput.InputUserRebinding.RebindCaptureCanceledEventHandler).
