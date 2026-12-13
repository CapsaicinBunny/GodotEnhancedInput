# InputUserRebinding.RebindCaptureCanceled

Raised when a capture ended without a press, with its slot and a `RebindCaptureCancelReason`: `CancelInput` (a cancel key or button), `CanceledByCode` (`RebindCapture.Cancel` or `InputUserRebinding.ForceCancelCapture`), `TimedOut`, `Replaced` (another capture began), or `SessionEnded`. The capture is already over and its handle's `Status` reads how it ended. Not raised when the user closes (the handle's `Canceled(UserClosed)` still is).

Publisher: [InputUserRebinding](../customization/InputUserRebinding.md).

[Generated API reference](xref:GodotEnhancedInput.InputUserRebinding.RebindCaptureCanceledEventHandler).
