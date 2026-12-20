using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// MIDI keyboards, pads, drum kits and control surfaces as devices of type "midi" (one per MIDI input), from Godot's
/// <see cref="InputEventMidi"/>:
/// <list type="bullet">
/// <item>"note/&lt;0…127&gt;": the key's velocity (0…1) while it is held, 0 when released (middle C is note/60).</item>
/// <item>"note/&lt;n&gt;/pressure": a held key's own pressure (polyphonic aftertouch), 0…1.</item>
/// <item>"cc/&lt;0…127&gt;": a controller (knob, fader, pedal: cc/1 the mod wheel, cc/64 the sustain pedal), 0…1.</item>
/// <item>"pitch_bend": the pitch wheel, −1…1 (0 at rest). "pressure": the channel's pressure (aftertouch), 0…1.
/// "program": the last program (preset) chosen, 0…127.</item>
/// </list>
/// Each is set for any channel and for its own: "ch1/…" to "ch16/…" ("ch10/note/36" is a General MIDI kick drum).
/// Bind with <c>@midi:note/60</c>, <c>@midi:cc/64</c> or <c>@midi[1]:ch10/note/38</c> (MIDI input 1). Add it with
/// <c>EnhancedInput.Instance.AddBackend(new MidiInputBackend())</c>: it opens the MIDI inputs (<see cref="OS.OpenMidiInputs"/>).
/// </summary>
public sealed class MidiInputBackend : InputBackend
{
    /// <summary>Device type of MIDI inputs ("midi"), as in the source path <c>@midi:note/60</c>.</summary>
    public const string DeviceType = "midi";

    private readonly HashSet<int> _added = new();
    private double _sinceRefresh;

    /// <summary>
    /// Whether attaching opens the MIDI inputs (<see cref="OS.OpenMidiInputs"/>) and detaching closes them. Turn it off when
    /// the game opens them itself.
    /// </summary>
    public bool OpenInputs { get; set; } = true;

    /// <inheritdoc/>
    public override string Name => "MIDI";

    /// <inheritdoc/>
    public override void Attached()
    {
        if (OpenInputs) OS.OpenMidiInputs();
        RefreshDevices();
    }

    /// <inheritdoc/>
    public override void Detached()
    {
        if (OpenInputs) OS.CloseMidiInputs();
        foreach (int index in _added) RemoveDevice(DeviceType, index);
        _added.Clear();
    }

    /// <inheritdoc/>
    public override void Poll(double delta)
    {
        // MIDI inputs come and go (a keyboard plugged in): look again once a second.
        _sinceRefresh += delta;
        if (_sinceRefresh < 1.0) return;
        _sinceRefresh = 0;
        RefreshDevices();
    }

    private void RefreshDevices()
    {
        if (!OpenInputs) return;
        var names = OS.GetConnectedMidiInputs();
        for (int i = 0; i < names.Length; i++)
            if (_added.Add(i)) AddDevice(DeviceType, i, names[i], $"midi:{names[i]}");
    }

    /// <inheritdoc/>
    public override bool HandleEvent(InputEvent @event)
    {
        if (@event is not InputEventMidi midi) return false;
        int device = Math.Max(0, midi.Device);
        if (_added.Add(device)) AddDevice(DeviceType, device, $"MIDI input {device}", $"midi:{device}");
        string channel = $"ch{midi.Channel + 1}/";
        void Set(string control, float value)
        {
            SetControl(DeviceType, device, control, value);
            SetControl(DeviceType, device, channel + control, value);
        }

        switch (midi.Message)
        {
            case MidiMessage.NoteOn when midi.Velocity > 0:
                Set($"note/{midi.Pitch}", midi.Velocity / 127f);
                break;
            case MidiMessage.NoteOn:   // a note-on with velocity 0 is a note-off
            case MidiMessage.NoteOff:
                Set($"note/{midi.Pitch}", 0f);
                Set($"note/{midi.Pitch}/pressure", 0f);
                break;
            case MidiMessage.Aftertouch:
                Set($"note/{midi.Pitch}/pressure", midi.Pressure / 127f);
                break;
            case MidiMessage.ControlChange:
                Set($"cc/{midi.ControllerNumber}", midi.ControllerValue / 127f);
                break;
            case MidiMessage.PitchBend:
                Set("pitch_bend", PitchBend(midi.Pitch, midi.Velocity));
                break;
            case MidiMessage.ChannelPressure:
                Set("pressure", midi.Pressure / 127f);
                break;
            case MidiMessage.ProgramChange:
                Set("program", midi.Instrument);
                break;
            default:
                return true;   // clock, transport and system messages: nothing to bind
        }
        return true;
    }

    /// <summary>
    /// A pitch-bend message's position, −1…1 (0 at rest): its 14-bit value (8192 at rest) as one number when it is over 127,
    /// else from its two 7-bit halves (low in <paramref name="pitch"/>, high in <paramref name="velocity"/>).
    /// </summary>
    internal static float PitchBend(int pitch, int velocity)
    {
        int value = pitch > 127 ? pitch : (velocity << 7) | pitch;
        return Mathf.Clamp((value - 8192) / 8192f, -1f, 1f);
    }

    private static readonly string[] NoteNames = { "C", "C♯", "D", "D♯", "E", "F", "F♯", "G", "G♯", "A", "A♯", "B" };

    /// <summary>A note's name with its octave, middle C being C4: 60 → "C4", 61 → "C♯4", 21 → "A0".</summary>
    public static string NoteName(int note) => $"{NoteNames[((note % 12) + 12) % 12]}{note / 12 - 1}";

    /// <summary>The General MIDI names of the usual controllers (1 "Mod Wheel", 64 "Sustain Pedal"…), or null.</summary>
    public static string ControllerName(int number) => number switch
    {
        0 => "Bank Select",
        1 => "Mod Wheel",
        2 => "Breath",
        4 => "Foot Pedal",
        5 => "Portamento Time",
        6 => "Data Entry",
        7 => "Volume",
        8 => "Balance",
        10 => "Pan",
        11 => "Expression",
        64 => "Sustain Pedal",
        65 => "Portamento",
        66 => "Sostenuto Pedal",
        67 => "Soft Pedal",
        68 => "Legato",
        69 => "Hold 2",
        71 => "Resonance",
        72 => "Release Time",
        73 => "Attack Time",
        74 => "Cutoff",
        91 => "Reverb",
        93 => "Chorus",
        120 => "All Sound Off",
        121 => "Reset Controllers",
        123 => "All Notes Off",
        _ => null,
    };

    /// <summary>The General MIDI percussion names of channel 10's notes (36 "Bass Drum", 38 "Snare"…), or null.</summary>
    public static string DrumName(int note) => note switch
    {
        35 => "Acoustic Bass Drum",
        36 => "Bass Drum",
        37 => "Side Stick",
        38 => "Snare",
        39 => "Hand Clap",
        40 => "Electric Snare",
        41 => "Low Floor Tom",
        42 => "Closed Hi-Hat",
        43 => "High Floor Tom",
        44 => "Pedal Hi-Hat",
        45 => "Low Tom",
        46 => "Open Hi-Hat",
        47 => "Low-Mid Tom",
        48 => "Hi-Mid Tom",
        49 => "Crash Cymbal",
        50 => "High Tom",
        51 => "Ride Cymbal",
        52 => "Chinese Cymbal",
        53 => "Ride Bell",
        54 => "Tambourine",
        55 => "Splash Cymbal",
        56 => "Cowbell",
        57 => "Crash Cymbal 2",
        59 => "Ride Cymbal 2",
        _ => null,
    };

    /// <summary>
    /// A MIDI control's name for people: "note/60" → "C4", "ch10/note/38" → "Snare (ch 10)", "cc/64" → "Sustain Pedal",
    /// "cc/20" → "CC 20", "pitch_bend" → "Pitch Bend".
    /// </summary>
    public static string NameOf(string control)
    {
        if (string.IsNullOrEmpty(control)) return string.Empty;
        string suffix = string.Empty;
        int channel = 0;
        if (control.StartsWith("ch", StringComparison.Ordinal))
        {
            int slash = control.IndexOf('/');
            if (slash > 2 && int.TryParse(control[2..slash], out channel))
            {
                suffix = $" (ch {channel})";
                control = control[(slash + 1)..];
            }
        }
        string[] parts = control.Split('/');
        string name = parts[0] switch
        {
            "note" when parts.Length >= 2 && int.TryParse(parts[1], out int note)
                => ((channel == 10 ? DrumName(note) : null) ?? NoteName(note)) + (parts.Length > 2 && parts[2] == "pressure" ? " Pressure" : string.Empty),
            "cc" when parts.Length >= 2 && int.TryParse(parts[1], out int number) => ControllerName(number) ?? $"CC {number}",
            "pitch_bend" => "Pitch Bend",
            "pressure" => "Pressure",
            "program" => "Program",
            _ => control.Replace('_', ' '),
        };
        return name + suffix;
    }
}
