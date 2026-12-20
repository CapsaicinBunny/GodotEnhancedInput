# RebindCapture.Completed

Raised once after the capture accepts a press and attempts to assign it.
The captured `InputSource` is the signal argument. The capture status and result
are available before the signal fires. Check `Result.Applied` in C# or
`is_applied()` in GDScript to tell whether the conflict policy accepted the change.

Publisher: [RebindCapture](../customization/RebindCapture.md).

[Generated API reference](xref:GodotEnhancedInput.RebindCapture.CompletedEventHandler).
