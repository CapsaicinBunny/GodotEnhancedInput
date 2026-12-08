using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>DEV-17: MIDI inputs as devices (MidiInputBackend).</summary>
[Collection("Godot")]
public class MidiTests
{
    private static InputEventMidi Note(int pitch, int velocity, int channel = 0)
        => new() { Message = velocity > 0 ? MidiMessage.NoteOn : MidiMessage.NoteOff, Pitch = pitch, Velocity = velocity, Channel = channel };

    [Fact]
    public void NotesControllersAndChannels_BecomeControls()
    {
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            system.AddBackend(new MidiInputBackend { OpenInputs = false });
            var player = Hosted.Backends(system);
            var play = Make.Action("play", ActionValueKind.Axis1D);
            var kick = Make.Action("kick");
            var sustain = Make.Action("sustain", ActionValueKind.Axis1D);
            var bend = Make.Action("bend", ActionValueKind.Axis1D);
            player.AddContext(Make.Context("C",
                Make.Bind(play, InputSourcePath.Parse("@midi:note/60")),
                Make.Bind(kick, InputSourcePath.Parse("@midi:ch10/note/36")),
                Make.Bind(sustain, InputSourcePath.Parse("@midi:cc/64")),
                Make.Bind(bend, InputSourcePath.Parse("@midi:pitch_bend"))));

            system.FeedEvent(Note(60, 127)).Should().BeFalse("MIDI is the backend's, not a capture");
            system.FeedEvent(Note(36, 100, channel: 0));   // channel 1: not the drums
            system.FeedEvent(new InputEventMidi { Message = MidiMessage.ControlChange, ControllerNumber = 64, ControllerValue = 127 });
            system.Tick(Rig.Dt);
            player.ReadFloat(play).Should().BeApproximately(1f, 1e-4f, "full velocity");
            player.ReadBool(kick).Should().BeFalse("ch10/ reads channel 10 only");
            player.ReadFloat(sustain).Should().BeApproximately(1f, 1e-4f);

            system.FeedEvent(new InputEventMidi { Message = MidiMessage.NoteOn, Pitch = 60, Velocity = 0 });
            system.FeedEvent(Note(36, 100, channel: 9));
            system.FeedEvent(new InputEventMidi { Message = MidiMessage.PitchBend, Pitch = 0, Velocity = 96 });
            system.Tick(Rig.Dt);
            player.ReadFloat(play).Should().Be(0f);
            player.ReadBool(kick).Should().BeTrue("the kick on channel 10");
            player.ReadFloat(bend).Should().BeApproximately(0.5f, 1e-3f);
            system.GetCustomDevice(MidiInputBackend.DeviceType, 0).Should().NotBeNull("the input is a device once it speaks");

            system.FeedEvent(Note(60, 127));
            system.Tick(Rig.Dt);
            player.ReadFloat(play).Should().Be(1f);
            system.FeedEvent(new InputEventMidi { Message = MidiMessage.NoteOff, Pitch = 60 });
            system.Tick(Rig.Dt);
            player.ReadFloat(play).Should().Be(0f);
        }
        finally { system.Free(); }
    }

    [Fact]
    public void PitchBend_ReadsEitherLayout_AndNamesReadLikeMusic()
    {
        MidiInputBackend.PitchBend(pitch: 8192, velocity: 0).Should().Be(0f, "the 14-bit value in one number, at rest");
        MidiInputBackend.PitchBend(pitch: 16383, velocity: 0).Should().BeApproximately(1f, 1e-3f);
        MidiInputBackend.PitchBend(pitch: 0, velocity: 64).Should().Be(0f, "two 7-bit halves, at rest");
        MidiInputBackend.PitchBend(pitch: 0, velocity: 0).Should().Be(-1f);

        MidiInputBackend.NoteName(60).Should().Be("C4");
        MidiInputBackend.NoteName(61).Should().Be("C♯4");
        MidiInputBackend.NoteName(21).Should().Be("A0");
        MidiInputBackend.NoteName(0).Should().Be("C-1");
        InputPrompts.GetName(InputSourcePath.Parse("@midi:note/60")).Should().Be("C4");
        InputPrompts.GetName(InputSourcePath.Parse("@midi:ch10/note/38")).Should().Be("Snare (ch 10)");
        InputPrompts.GetName(InputSourcePath.Parse("@midi:cc/64")).Should().Be("Sustain Pedal");
        InputPrompts.GetName(InputSourcePath.Parse("@midi:cc/20")).Should().Be("CC 20");
        InputPrompts.GetName(InputSourcePath.Parse("@midi:pitch_bend")).Should().Be("Pitch Bend");
    }

    [Fact]
    public void TheInputList_HasMidi()
    {
        var entries = InputControlCatalog.Entries;
        entries.Single(e => e.Path == "@midi:note/60").Should().Match<InputControlEntry>(e => e.Group == "MIDI/Notes/Octave 4" && e.Label == "C4 (60)");
        entries.Where(e => e.Group.StartsWith("MIDI/Notes/")).Should().HaveCount(128);
        entries.Single(e => e.Path == "@midi:cc/64").Label.Should().Be("Sustain Pedal (CC 64)");
        entries.Single(e => e.Path == "@midi:ch10/note/36").Label.Should().Be("Bass Drum (36)");
        entries.Should().Contain(e => e.Path == "@midi:pitch_bend" && e.Group == "MIDI/Other");
        entries.Where(e => e.Matches("sustain")).Select(e => e.Path).Should().Contain("@midi:cc/64");
        entries.Where(e => e.Matches("midi c4")).Select(e => e.Path).Should().Contain("@midi:note/60");
    }
}
