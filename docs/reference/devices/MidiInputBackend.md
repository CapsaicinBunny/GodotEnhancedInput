# MidiInputBackend

MIDI keyboards, pads, drum kits and control surfaces as devices of type "midi" (one per MIDI input), from Godot's `InputEventMidi`: "note/<0…127>": the key's velocity (0…1) while it is held, 0 when released (middle C is note/60)."note/<n>/pressure": a held key's own pressure (polyphonic aftertouch), 0…1."cc/<0…127>": a controller (knob, fader, pedal: cc/1 the mod wheel, cc/64 the sustain pedal), 0…1."pitch_bend": the pitch wheel, −1…1 (0 at rest). "pressure": the channel's pressure (aftertouch), 0…1. "program": the last program (preset) chosen, 0…127. Each is set for any channel and for its own: "ch1/…" to "ch16/…" ("ch10/note/36" is a General MIDI kick drum). Bind with `@midi:note/60`, `@midi:cc/64` or `@midi[1]:ch10/note/38` (MIDI input 1). Add it with `EnhancedInput.Instance.AddBackend(new MidiInputBackend())`: it opens the MIDI inputs (`OS.OpenMidiInputs`).

[API reference for MidiInputBackend](xref:GodotEnhancedInput.MidiInputBackend).

## Related guide

[sources and devices](../../sources-and-devices.md) · [devices workspace](../editor/devices.md)
