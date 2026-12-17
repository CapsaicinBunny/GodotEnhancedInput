# RebindCapture

Hold the capture returned by `user.Rebinding.BeginCapture(slotId)` or
`user.rebinding.begin_capture(slot_id, null, -1)`. The capture represents one
attempt to assign a new input to a rebind slot. Pass a part index to capture one
component of a composite binding, or use `-1` for the whole slot.

- `Completed` fires after a press is captured and the assignment is attempted.
  Check `Result.Applied` in C# or `is_applied()` in GDScript to show success.
- `Canceled` fires for cancellation, timeout, or replacement. Read `Status`
  or `get_status()` to choose the message.
- Call `Cancel()` or `cancel()` if the player backs out while it is waiting.
  Starting another capture on the same user replaces the previous attempt.

A capture inside a rebinding session participates in Undo like a direct
assignment. Ending the session cancels any capture still waiting.

See [capturing the next press](../../rebinding.md) and the
[API reference for RebindCapture](xref:GodotEnhancedInput.RebindCapture).
