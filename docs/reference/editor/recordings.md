# Recordings

Use Recordings to inspect and replay accepted runtime input. Load a capture, check its timing and device events, select a portion, or replay it through the configured consumer. Use a text view or export to identify the exact press, release or injection near a problem.

Trim idle leading and trailing time when sharing a reproduction. Start a slice before any input that needs to be held for the reproduction, because a press before the slice is absent when you replay it. A live hardware capture is different from a runtime recording; it does not include an action's configured evaluation state.

See [recording and replay](../../recording-and-tools.md#recording-and-replay) and [inspecting captured sessions](../../recording-and-tools.md#inspecting-and-replaying-captured-sessions).

![Recordings workspace showing playback and file controls](../../assets/editor/workspace-recordings.png)

## API reference

- [InputRecording](xref:GodotEnhancedInput.InputRecording)
- [RecordingInspector](xref:GodotEnhancedInput.RecordingInspector)
- [RecordingPlayback](xref:GodotEnhancedInput.RecordingPlayback)
