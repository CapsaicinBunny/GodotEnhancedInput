# Recordings

Use **Open recording…** to load a JSON file saved by `InputRecording`.
In **Mapping contexts**, select the contexts used for the recording. The dock
replays them at their default priorities.

1. Use **Step** for one tick, **Play** for continuous playback, or **Restart**
   to start again. The speed picker ranges from 0.25× to 4×.
2. Seek with the slider, or double-click a row in **Ticks with input** to replay
   up to that tick. Seeking backwards replays from the start.
3. Select an action and inspect its evaluation. **Copy trace** copies the
   replayed ticks of the selected action as text.

Use the C# `RecordingInspector.Slice` or `Trim` API to make a shorter recording.
Start the slice before the press for any control that needs to be held. The
hardware logs from Live Input contain raw samples and use a different format.

See [recording and replay](../../recording-and-tools.md#recording-and-replay) and [inspecting captured sessions](../../recording-and-tools.md#inspecting-and-replaying-captured-sessions).

![Recordings workspace showing playback and file controls](../../assets/editor/workspace-recordings.png)

## API reference

- [InputRecording](xref:GodotEnhancedInput.InputRecording)
- [RecordingInspector](xref:GodotEnhancedInput.RecordingInspector)
- [RecordingPlayback](xref:GodotEnhancedInput.RecordingPlayback)
