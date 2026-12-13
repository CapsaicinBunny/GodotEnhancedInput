using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// REC-3, REC-4: the recording format keeps every event kind, and StopReplay returns to live input. The replay guarantee
/// itself (REC-1, REC-2) is <see cref="ReplayGuaranteeTests"/>.
/// </summary>
[Collection("Godot")]
public class ReplayTests
{
    [Fact]
    public void Recording_KeepsAllEventKinds()
    {
        var recording = new InputRecording();
        var tick = new RecordedTick { Delta = 0.016 };
        InputEvent[] events =
        {
            new InputEventKey { PhysicalKeycode = Key.A, Keycode = Key.Q, Pressed = true, ShiftPressed = true },
            new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = new Vector2(3, 4) },
            new InputEventMouseMotion { Relative = new Vector2(1, -2), Pressure = 0.5f },
            new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 2 },
            new InputEventJoypadMotion { Axis = JoyAxis.RightX, AxisValue = -0.5f, Device = 1 },
            new InputEventScreenTouch { Index = 1, Position = new Vector2(9, 9), Pressed = true },
            new InputEventScreenDrag { Index = 1, Relative = new Vector2(2, 2), Velocity = new Vector2(10, 0) },
            new InputEventMagnifyGesture { Factor = 1.5f },
            new InputEventPanGesture { Delta = new Vector2(0, 3) },
            new InputEventAction { Action = "ui_accept", Pressed = true, Strength = 0.8f },
        };
        foreach (var e in events) tick.Inputs.Add(new RecordedInput { Kind = RecordedInputKind.Event, Event = e, Stage = IntakeStage.Unhandled });
        tick.Inputs.Add(new RecordedInput { Kind = RecordedInputKind.InjectStart, Name = "x", Value = Vector4.One });
        recording.Ticks.Add(tick);

        var back = InputRecording.FromJson(recording.ToJson());
        back.Ticks[0].Inputs.Should().HaveCount(events.Length + 1);
        for (int i = 0; i < events.Length; i++)
        {
            var copy = back.Ticks[0].Inputs[i];
            copy.Stage.Should().Be(IntakeStage.Unhandled);
            copy.Event.GetType().Should().Be(events[i].GetType());
            copy.Event.Device.Should().Be(events[i].Device);
            copy.Event.AsText().Should().Be(events[i].AsText());
        }
        ((InputEventKey)back.Ticks[0].Inputs[0].Event).ShiftPressed.Should().BeTrue();
        ((InputEventJoypadMotion)back.Ticks[0].Inputs[4].Event).AxisValue.Should().Be(-0.5f);
        back.Ticks[0].Inputs[^1].Kind.Should().Be(RecordedInputKind.InjectStart);
        InputRecording.FromJson("not json").Should().BeNull();
    }

    [Fact]
    public void StopReplay_ReturnsToLiveInput()
    {
        var jump = Make.Action("jump");
        var recording = new InputRecording();
        for (int i = 0; i < 10; i++) recording.Ticks.Add(new RecordedTick { Delta = Rig.Dt });
        using var rig = new Rig().Add(Make.Context("Game", Make.Bind(jump, Key.Space, new PressedTrigger())));
        rig.Player.StartReplay(recording);
        rig.Tick(3);
        rig.Player.ReplayPosition.Should().Be(3);
        rig.Player.StopReplay();
        rig.Player.IsReplaying.Should().BeFalse();
        rig.Press(Key.Space).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue();
    }
}
