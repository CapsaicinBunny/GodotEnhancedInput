using System.Linq;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// REC-1, REC-2: the recording's JSON format field by field — every event kind and every non-event entry survive a
/// round trip with all their fields, an entry's moment in its tick is kept to six places and limited to the tick, and
/// what a file may get wrong (not JSON, no ticks, a format that is not a number, malformed or unknown entries, unknown
/// names) is refused or skipped as documented; files save into folders that do not exist yet and load back.
/// </summary>
[Collection("Godot")]
public class RecordingFormatCoverageTests
{
    private static InputRecording One(params RecordedInput[] inputs)
    {
        var recording = new InputRecording();
        var tick = new RecordedTick { Delta = 0.02 };
        tick.Inputs.AddRange(inputs);
        recording.Ticks.Add(tick);
        return recording;
    }

    private static RecordedInput Back(RecordedInput input)
    {
        var loaded = InputRecording.FromJson(One(input).ToJson());
        loaded.Should().NotBeNull();
        loaded.Ticks.Should().ContainSingle();
        return loaded.Ticks[0].Inputs.Should().ContainSingle().Subject;
    }

    private static T BackEvent<T>(InputEvent e, IntakeStage stage = IntakeStage.Direct) where T : InputEvent
    {
        var back = Back(new RecordedInput { Kind = RecordedInputKind.Event, Event = e, Stage = stage });
        back.Kind.Should().Be(RecordedInputKind.Event);
        back.Stage.Should().Be(stage);
        return back.Event.Should().BeOfType<T>().Subject;
    }

    private static string Json(string inputs, string extra = "")
        => $"{{\"format\":{InputRecording.FormatVersion},{extra}\"ticks\":[{{\"dt\":0.5,\"in\":[{inputs}]}}]}}";

    // ------------------------------------------------------------------
    //  Events, field by field
    // ------------------------------------------------------------------

    [Fact]
    public void KeyEvents_KeepEveryCode_TheirSide_Modifiers_AndDevice()
    {
        var key = BackEvent<InputEventKey>(new InputEventKey
        {
            Keycode = Key.Q, PhysicalKeycode = Key.A, KeyLabel = Key.Q, Unicode = 'q', Pressed = true, Echo = true,
            Location = KeyLocation.Right, ShiftPressed = true, AltPressed = true, MetaPressed = true, Device = 3,
        }, IntakeStage.Unhandled);
        (key.Keycode, key.PhysicalKeycode, key.KeyLabel, key.Unicode).Should().Be((Key.Q, Key.A, Key.Q, (long)'q'));
        (key.Pressed, key.Echo, key.Location, key.Device).Should().Be((true, true, KeyLocation.Right, 3));
        (key.ShiftPressed, key.CtrlPressed, key.AltPressed, key.MetaPressed).Should().Be((true, false, true, true));
    }

    [Fact]
    public void PointerEvents_KeepPositions_Buttons_PenAndMasks()
    {
        var button = BackEvent<InputEventMouseButton>(new InputEventMouseButton
        {
            ButtonIndex = MouseButton.WheelUp, Pressed = true, DoubleClick = true, Position = new Vector2(10.5f, -3f), Factor = 0.25f,
            ButtonMask = MouseButtonMask.Right, CtrlPressed = true,
        }, IntakeStage.Early);
        (button.ButtonIndex, button.Pressed, button.DoubleClick, button.Position, button.Factor).Should().Be((MouseButton.WheelUp, true, true, new Vector2(10.5f, -3f), 0.25f));
        (button.ButtonMask, button.Canceled, button.CtrlPressed, button.ShiftPressed).Should().Be((MouseButtonMask.Right, false, true, false));
        BackEvent<InputEventMouseButton>(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Canceled = true }).Canceled.Should().BeTrue("a canceled press (which reads as released) stays canceled");

        var motion = BackEvent<InputEventMouseMotion>(new InputEventMouseMotion
        {
            Position = new Vector2(1, 2), Relative = new Vector2(3, 4), Velocity = new Vector2(5, 6), ScreenRelative = new Vector2(7, 8),
            Pressure = 0.5f, Tilt = new Vector2(0.1f, -0.2f), PenInverted = true, ButtonMask = MouseButtonMask.Left,
        });
        (motion.Position, motion.Relative, motion.Velocity, motion.ScreenRelative).Should().Be((new Vector2(1, 2), new Vector2(3, 4), new Vector2(5, 6), new Vector2(7, 8)));
        (motion.Pressure, motion.Tilt, motion.PenInverted, motion.ButtonMask).Should().Be((0.5f, new Vector2(0.1f, -0.2f), true, MouseButtonMask.Left));
    }

    [Fact]
    public void PadTouchGestureAndActionEvents_KeepTheirFields()
    {
        var button = BackEvent<InputEventJoypadButton>(new InputEventJoypadButton { ButtonIndex = JoyButton.Start, Pressed = true, Device = 2 });
        (button.ButtonIndex, button.Pressed, button.Device).Should().Be((JoyButton.Start, true, 2));

        var axis = BackEvent<InputEventJoypadMotion>(new InputEventJoypadMotion { Axis = JoyAxis.TriggerRight, AxisValue = -0.75f, Device = 1 });
        (axis.Axis, axis.AxisValue, axis.Device).Should().Be((JoyAxis.TriggerRight, -0.75f, 1));

        var touch = BackEvent<InputEventScreenTouch>(new InputEventScreenTouch { Index = 4, Position = new Vector2(9, 8), Pressed = true, DoubleTap = true });
        (touch.Index, touch.Position, touch.Pressed, touch.Canceled, touch.DoubleTap).Should().Be((4, new Vector2(9, 8), true, false, true));
        BackEvent<InputEventScreenTouch>(new InputEventScreenTouch { Index = 1, Canceled = true }).Canceled.Should().BeTrue();

        var drag = BackEvent<InputEventScreenDrag>(new InputEventScreenDrag
        {
            Index = 1, Position = new Vector2(1, 1), Relative = new Vector2(2, 2), Velocity = new Vector2(3, 3), Pressure = 0.4f, Tilt = new Vector2(0.5f, 0.5f), PenInverted = true,
        });
        (drag.Index, drag.Relative, drag.Velocity, drag.Pressure, drag.Tilt, drag.PenInverted).Should().Be((1, new Vector2(2, 2), new Vector2(3, 3), 0.4f, new Vector2(0.5f, 0.5f), true));

        var magnify = BackEvent<InputEventMagnifyGesture>(new InputEventMagnifyGesture { Position = new Vector2(4, 4), Factor = 1.5f });
        (magnify.Position, magnify.Factor).Should().Be((new Vector2(4, 4), 1.5f));

        var pan = BackEvent<InputEventPanGesture>(new InputEventPanGesture { Position = new Vector2(1, 0), Delta = new Vector2(0, -2) });
        (pan.Position, pan.Delta).Should().Be((new Vector2(1, 0), new Vector2(0, -2)));

        var action = BackEvent<InputEventAction>(new InputEventAction { Action = "jump", Pressed = true, Strength = 0.3f });
        (action.Action.ToString(), action.Pressed, action.Strength).Should().Be(("jump", true, 0.3f));
    }

    [Fact]
    public void AnEventKindTheFormatDoesNotHave_IsLeftOut()
    {
        var json = One(new RecordedInput { Kind = RecordedInputKind.Event, Event = new InputEventMidi() }).ToJson();
        json.Should().NotContain("\"in\"", "a tick with nothing to write has no input list");
        InputRecording.FromJson(json).Ticks.Should().ContainSingle().Which.Inputs.Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    //  Other entries, field by field
    // ------------------------------------------------------------------

    [Fact]
    public void VirtualSensorChannelAndDeviceEntries_KeepTheirFields()
    {
        var v = new Vector4(0.1f, -0.2f, 0.3f, 0f);
        var w = new Vector4(1f, 2f, 3f, 4f);

        var virtualSet = Back(new RecordedInput { Kind = RecordedInputKind.Virtual, Name = "stick", Value = w });
        (virtualSet.Kind, virtualSet.Name, virtualSet.Value).Should().Be((RecordedInputKind.Virtual, "stick", w), "a fourth component is kept when it is set");
        var delta = Back(new RecordedInput { Kind = RecordedInputKind.VirtualDelta, Name = "wheel", Value = v });
        (delta.Kind, delta.Name, delta.Value).Should().Be((RecordedInputKind.VirtualDelta, "wheel", v));

        var control = Back(new RecordedInput { Kind = RecordedInputKind.DeviceControl, Name = "steering", Device = 2, Value = v, Tracked = true });
        (control.Kind, control.Name, control.Device, control.Value, control.Tracked).Should().Be((RecordedInputKind.DeviceControl, "steering", 2, v, true));
        Back(new RecordedInput { Kind = RecordedInputKind.DeviceControl, Name = "x", Device = 0 }).Tracked.Should().BeFalse();

        var sensor = Back(new RecordedInput { Kind = RecordedInputKind.Sensor, Sensor = MotionSensor.Accelerometer, Device = 1, Value = v });
        (sensor.Kind, sensor.Sensor, sensor.Device, sensor.Value).Should().Be((RecordedInputKind.Sensor, MotionSensor.Accelerometer, 1, v));

        var cancel = Back(new RecordedInput { Kind = RecordedInputKind.Cancel, ChannelKind = RawKind.JoyAxis, Code = 5, Device = 3, Name = "n", Reason = InputEndReason.DeviceDisconnected });
        (cancel.Kind, cancel.ChannelKind, cancel.Code, cancel.Device, cancel.Name, cancel.Reason).Should().Be((RecordedInputKind.Cancel, RawKind.JoyAxis, 5L, 3, "n", InputEndReason.DeviceDisconnected));

        var clear = Back(new RecordedInput { Kind = RecordedInputKind.ClearAll, Reason = InputEndReason.FocusLost });
        (clear.Kind, clear.Reason).Should().Be((RecordedInputKind.ClearAll, InputEndReason.FocusLost));

        var channel = Back(new RecordedInput { Kind = RecordedInputKind.Channel, ChannelKind = RawKind.MouseWheel, Code = 0, Device = -1, Name = "", Value = v });
        (channel.Kind, channel.ChannelKind, channel.Device, channel.Value).Should().Be((RecordedInputKind.Channel, RawKind.MouseWheel, -1, v));

        var pose = Back(new RecordedInput
        {
            Kind = RecordedInputKind.Pose, Name = "aim", Device = 1, Value = v, Lane1 = w, Lane2 = new Vector4(5, 6, 7, 0), Lane3 = new Vector4(8, 9, 10, 0), Flags = 3, Sequence = 42,
        });
        (pose.Kind, pose.Name, pose.Device, pose.Value, pose.Lane1, pose.Lane2, pose.Lane3, pose.Flags, pose.Sequence)
            .Should().Be((RecordedInputKind.Pose, "aim", 1, v, w, new Vector4(5, 6, 7, 0), new Vector4(8, 9, 10, 0), 3, 42u));

        var enumInitial = Back(new RecordedInput { Kind = RecordedInputKind.EnumInitial, Name = "gear", ValueKind = 2 });
        (enumInitial.Kind, enumInitial.Name, enumInitial.ValueKind).Should().Be((RecordedInputKind.EnumInitial, "gear", 2));
    }

    [Fact]
    public void Injections_KeepTheirKindLanesFlagsPhaseAndIdentity()
    {
        var plain = Back(new RecordedInput { Kind = RecordedInputKind.Inject, Name = "jump", Value = new Vector4(1, 0, 0, 0) });
        (plain.Kind, plain.Name, plain.Value, plain.ValueKind).Should().Be((RecordedInputKind.Inject, "jump", new Vector4(1, 0, 0, 0), -1), "an unstructured injection has no kind");

        var structured = Back(new RecordedInput
        {
            Kind = RecordedInputKind.InjectHold, Name = "touch", Value = new Vector4(1, 2, 0, 0), ValueKind = (int)ActionValueKind.TouchContact,
            Lane1 = new Vector4(0, 1, 0, 0), Lane2 = new Vector4(0.5f, 0, 0, 0), Flags = 7, Phase = ContactPhase.Moved, Sequence = 9, SourceId = 11,
        });
        (structured.Kind, structured.ValueKind, structured.Lane1, structured.Lane2, structured.Lane3).Should().Be(
            (RecordedInputKind.InjectHold, (int)ActionValueKind.TouchContact, new Vector4(0, 1, 0, 0), new Vector4(0.5f, 0, 0, 0), Vector4.Zero));
        (structured.Flags, structured.Phase, structured.Sequence, structured.SourceId).Should().Be((7, ContactPhase.Moved, 9u, 11));

        Back(new RecordedInput { Kind = RecordedInputKind.InjectStart, Name = "a" }).Kind.Should().Be(RecordedInputKind.InjectStart);
        var stop = Back(new RecordedInput { Kind = RecordedInputKind.InjectStop, Name = "a" });
        (stop.Kind, stop.Name).Should().Be((RecordedInputKind.InjectStop, "a"));
        var cut = Back(new RecordedInput { Kind = RecordedInputKind.InjectCut, Name = "a", Reason = InputEndReason.TakenOver });
        (cut.Kind, cut.Reason).Should().Be((RecordedInputKind.InjectCut, InputEndReason.TakenOver));
    }

    [Fact]
    public void AnInputsMoment_IsKeptToSixPlaces_AndLimitedToItsTick()
    {
        var moment = Back(new RecordedInput { Kind = RecordedInputKind.Virtual, Name = "a", At = 0.123456789 });
        moment.At.Should().Be(0.123457);
        One(new RecordedInput { Kind = RecordedInputKind.Virtual, Name = "a", At = 0 }).ToJson().Should().NotContain("\"at\"", "the start of the tick is the default");

        var loaded = InputRecording.FromJson(Json("{\"t\":\"virtual\",\"name\":\"a\",\"at\":-2},{\"t\":\"virtual\",\"name\":\"b\",\"at\":7.5}"));
        loaded.Ticks[0].Inputs.Select(i => i.At).Should().Equal(0.0, 1.0);
    }

    [Fact]
    public void Ticks_KeepTheirTimeStep_AndDurationAddsThemUp()
    {
        var recording = new InputRecording { Notes = "level 3, seed 7" };
        recording.Ticks.Add(new RecordedTick { Delta = 0.25 });
        recording.Ticks.Add(new RecordedTick { Delta = 0.5 });
        recording.Ticks.Add(new RecordedTick());
        recording.Duration.Should().Be(0.75);
        var back = InputRecording.FromJson(recording.ToJson());
        back.Notes.Should().Be("level 3, seed 7");
        back.Ticks.Select(t => t.Delta).Should().Equal(0.25, 0.5, 0.0);
        back.Duration.Should().Be(0.75);
        new InputRecording().Duration.Should().Be(0.0);
    }

    [Fact]
    public void PadsAndXRControllers_RoundTrip_AndBadEntriesAreLeftOut()
    {
        var recording = new InputRecording();
        recording.Pads[0] = ControllerFamily.PlayStation5;
        recording.Pads[3] = ControllerFamily.SwitchPro;
        recording.XRControllers[1] = ControllerFamily.Generic;
        var back = InputRecording.FromJson(recording.ToJson());
        back.Pads.Should().BeEquivalentTo(recording.Pads);
        back.XRControllers.Should().BeEquivalentTo(recording.XRControllers);
        recording.Pads.Clear();
        recording.XRControllers.Clear();
        recording.ToJson().Should().NotContain("pads").And.NotContain("\"xr\"");

        var loaded = InputRecording.FromJson($"{{\"format\":{InputRecording.FormatVersion},\"ticks\":[],\"pads\":{{\"x\":\"XboxOne\",\"1\":\"NoSuchPad\",\"2\":null,\"4\":\"XboxOne\"}},\"xr\":{{\"one\":\"Generic\"}}}}");
        loaded.Pads.Should().BeEquivalentTo(new System.Collections.Generic.Dictionary<int, ControllerFamily> { [4] = ControllerFamily.XboxOne });
        loaded.XRControllers.Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    //  What a file may get wrong
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("42")]
    [InlineData("{}")]
    [InlineData("{\"format\":3}")]
    [InlineData("{\"format\":3,\"ticks\":{}}")]
    [InlineData("{\"format\":\"3\",\"ticks\":[]}")]
    [InlineData("{\"format\":3.5,\"ticks\":[]}")]
    [InlineData("{\"format\":3,\"notes\":5,\"ticks\":[]}")]
    [InlineData("{\"format\":3,\"ticks\":[{\"dt\":\"fast\"}]}")]
    public void AFileThatIsNotARecording_IsRefused(string text)
        => InputRecording.FromJson(text).Should().BeNull();

    [Fact]
    public void MissingFields_TakeTheirDefaults()
    {
        var loaded = InputRecording.FromJson($"{{\"format\":{InputRecording.FormatVersion},\"ticks\":[{{}},{{\"in\":[{{\"t\":\"key\"}},{{\"t\":\"virtual\"}},{{\"t\":\"sensor\",\"sensor\":\"Nope\"}},{{\"t\":\"clear\",\"why\":\"Nope\"}},{{\"t\":\"key\",\"stage\":\"Nope\"}}]}}]}}");
        loaded.Notes.Should().BeEmpty();
        loaded.Ticks.Should().HaveCount(2);
        loaded.Ticks[0].Delta.Should().Be(0.0);
        var inputs = loaded.Ticks[1].Inputs;
        inputs.Should().HaveCount(5);
        var key = inputs[0].Event.Should().BeOfType<InputEventKey>().Subject;
        (key.Keycode, key.Pressed, key.Device).Should().Be((Key.None, false, 0));
        inputs[0].Stage.Should().Be(IntakeStage.Direct);
        (inputs[1].Name, inputs[1].Value).Should().Be((string.Empty, Vector4.Zero));
        inputs[2].Sensor.Should().Be(MotionSensor.Gyroscope, "an unknown sensor name reads as the gyroscope");
        inputs[3].Reason.Should().Be(InputEndReason.Cleared, "an unknown reason reads as Cleared");
        inputs[4].Stage.Should().Be(IntakeStage.Direct, "an unknown stage reads as Direct");
    }

    [Fact]
    public void UnknownAndMalformedEntries_AreSkipped_AndTheRestLoads()
    {
        var loaded = InputRecording.FromJson(Json(string.Join(",",
            "{\"t\":\"teleport\"}",                                         // an unknown type
            "5", "null", "[1]",                                            // not entries
            "{\"t\":\"cancel\",\"kind\":\"NoSuchChannel\"}",               // an unknown channel
            "{\"t\":\"channel\",\"kind\":\"NoSuchChannel\"}",
            "{\"t\":\"inject\",\"name\":\"a\",\"kind\":\"NoSuchKind\"}",   // an unknown value kind
            "{\"t\":\"key\",\"code\":\"x\"}",                              // malformed fields
            "{\"t\":\"virtual\",\"name\":5}",
            "{\"t\":\"virtual\",\"name\":\"a\",\"v\":[\"x\",0,0]}",
            "{\"t\":\"inject\",\"name\":\"a\",\"seq\":-1}",
            "{\"t\":\"virtual\",\"name\":\"kept\",\"v\":[1,2,3]}")));
        loaded.Should().NotBeNull();
        loaded.Ticks[0].Delta.Should().Be(0.5);
        var kept = loaded.Ticks[0].Inputs.Should().ContainSingle().Subject;
        (kept.Name, kept.Value).Should().Be(("kept", new Vector4(1, 2, 3, 0)));
    }

    [Fact]
    public void ARecordingPassedThroughGodotsJson_LoadsTheSameEntries()
    {
        // Godot's JSON (GDScript's JSON.parse_string and JSON.stringify) reads every number as a float and writes it back
        // as 1.0: a recording a script opened and saved again must still load every entry, not only its format.
        var recording = One(
            new RecordedInput { Kind = RecordedInputKind.Event, Event = new InputEventKey { PhysicalKeycode = Key.A, Keycode = Key.A, Pressed = true, Device = 2 } },
            new RecordedInput { Kind = RecordedInputKind.Event, Event = new InputEventJoypadButton { ButtonIndex = JoyButton.B, Pressed = true, Device = 1 } },
            new RecordedInput { Kind = RecordedInputKind.DeviceControl, Name = "trigger", Device = 3, Value = new Vector4(0.5f, 0, 0, 0) },
            new RecordedInput { Kind = RecordedInputKind.Cancel, ChannelKind = RawKind.PhysicalKey, Code = (long)Key.A, Device = 0, Reason = InputEndReason.FocusLost },
            new RecordedInput { Kind = RecordedInputKind.EnumInitial, Name = "mode", ValueKind = 2 },
            new RecordedInput
            {
                Kind = RecordedInputKind.Pose, Name = "grip", Device = 1, Value = new Vector4(1, 2, 3, 0), Lane1 = new Vector4(0, 0, 0, 1),
                Flags = (int)(TrackingFlags.Position | TrackingFlags.Rotation), Sequence = 7,
            },
            RecordedInput.Injection(RecordedInputKind.Inject, "touch", ActionValue.FromTouch(new TouchContact { FingerId = 1, Position = new Vector2(4, 5), Phase = ContactPhase.Moved })));
        string text = recording.ToJson();
        var direct = InputRecording.FromJson(text);
        string viaGodot = Godot.Json.Stringify(Godot.Json.ParseString(text));
        viaGodot.Should().Contain("\"dev\":2.0", "Godot's JSON writes a whole number as a float");

        var loaded = InputRecording.FromJson(viaGodot);
        loaded.Should().NotBeNull();
        var inputs = loaded.Ticks.Should().ContainSingle().Subject.Inputs;
        inputs.Should().HaveCount(direct.Ticks[0].Inputs.Count, "no entry is skipped");
        for (int i = 0; i < inputs.Count; i++)
        {
            var (a, b) = (direct.Ticks[0].Inputs[i], inputs[i]);
            (b.Kind, b.Name, b.Device, b.Code, b.Reason, b.ValueKind, b.Flags, b.Sequence, b.SourceId, b.Value, b.Lane1)
                .Should().Be((a.Kind, a.Name, a.Device, a.Code, a.Reason, a.ValueKind, a.Flags, a.Sequence, a.SourceId, a.Value, a.Lane1), $"entry {i}");
        }
        var key = (InputEventKey)inputs[0].Event;
        (key.PhysicalKeycode, key.Keycode, key.Pressed, key.Device).Should().Be((Key.A, Key.A, true, 2));
        ((InputEventJoypadButton)inputs[1].Event).ButtonIndex.Should().Be(JoyButton.B);
    }

    [Fact]
    public void ShortVectors_ReadAsZero()
    {
        var loaded = InputRecording.FromJson(Json("{\"t\":\"virtual\",\"name\":\"a\",\"v\":[1,2]},{\"t\":\"mouse_motion\",\"pos\":[3]}"));
        loaded.Ticks[0].Inputs[0].Value.Should().Be(Vector4.Zero, "a value needs at least three components");
        ((InputEventMouseMotion)loaded.Ticks[0].Inputs[1].Event).Position.Should().Be(Vector2.Zero, "a position needs two");
    }

    [Theory]
    [InlineData("{\"format\":3,\"format\":3,\"ticks\":[]}")]
    [InlineData("{\"format\":3,\"ticks\":[{\"dt\":0.1,\"dt\":0.2}]}")]
    [InlineData("{\"format\":3,\"ticks\":[],\"pads\":{\"0\":\"Xbox\",\"0\":\"Xbox\"}}")]
    public void ARepeatedKey_OutsideAnEntry_IsReported_NotThrown(string text)
    {
        var act = () => InputRecording.FromJson(text);
        act.Should().NotThrow("a hand-edited file with a repeated key is a damaged file, not a crash");
    }

    [Fact]
    public void AnEntryWithARepeatedKeyOrANullComponent_IsSkipped_AndTheRestLoads()
    {
        var loaded = InputRecording.FromJson(Json(string.Join(",",
            "{\"t\":\"virtual\",\"name\":\"a\",\"name\":\"b\"}",
            "{\"t\":\"virtual\",\"name\":\"a\",\"v\":[null,0,0]}",
            "{\"t\":\"virtual\",\"name\":\"kept\",\"v\":[1,2,3]}")));
        loaded.Should().NotBeNull();
        loaded.Ticks[0].Inputs.Should().ContainSingle().Which.Name.Should().Be("kept");
    }

    [Fact]
    public void ANumberTooLargeForItsType_SkipsItsEntry_SoTheRecordingStillSaves()
    {
        var loaded = InputRecording.FromJson(Json(string.Join(",",
            "{\"t\":\"virtual\",\"name\":\"a\",\"v\":[1e400,0,0]}",
            "{\"t\":\"pad_axis\",\"axis\":0,\"value\":1e39}",
            "{\"t\":\"virtual\",\"name\":\"kept\",\"v\":[1,2,3]}")));
        loaded.Should().NotBeNull();
        loaded.Ticks[0].Inputs.Should().ContainSingle().Which.Name.Should().Be("kept");
        loaded.Invoking(r => r.ToJson()).Should().NotThrow("JSON has no infinity: an infinite value could never be saved again");
    }

    [Fact]
    public void ATickTimeTooLargeForADouble_IsReported_NotLoaded()
    {
        var act = () => InputRecording.FromJson($"{{\"format\":{InputRecording.FormatVersion},\"ticks\":[{{\"dt\":1e400}}]}}");
        act.Should().NotThrow();
        act().Should().BeNull("an infinite time step could never be saved again");
    }

    [Fact]
    public void TicksThatAreNotObjects_AreLeftOut()
    {
        var loaded = InputRecording.FromJson($"{{\"format\":{InputRecording.FormatVersion},\"ticks\":[1,{{\"dt\":0.1}},\"x\",null]}}");
        loaded.Ticks.Should().ContainSingle().Which.Delta.Should().Be(0.1);
    }

    // ------------------------------------------------------------------
    //  Files
    // ------------------------------------------------------------------

    [Fact]
    public void ARecordingOfANaN_IsNotSaved_AndSaveSaysSo_InsteadOfThrowing()
    {
        // Values given from code must be finite (an injection or virtual control of NaN throws, nothing is recorded); a
        // device event can still carry a NaN, and a recording or trace that keeps it is refused by Save.
        string path = $"user://gei_tests/recording_{System.Guid.NewGuid():N}.json";
        var steer = Make.Action("steer", ActionValueKind.Axis1D);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(steer, InputSource.ForJoyAxis(JoyAxis.LeftX))));
        InputEventJoypadMotion Broken(float value) => new() { Axis = JoyAxis.LeftX, AxisValue = value };
        rig.User.Recording.Start();
        rig.User.Invoking(u => u.SetVirtualControl("stick", float.NaN)).Should().Throw<System.ArgumentException>();
        rig.User.Feed(Broken(float.NaN));
        rig.Tick();
        var recording = rig.User.Recording.Stop();
        recording.Invoking(r => r.Save(path)).Should().NotThrow();
        recording.Save(path).Should().Be(Error.InvalidData);
        Godot.FileAccess.FileExists(path).Should().BeFalse();

        rig.User.Recording.Start();
        rig.User.Feed(Broken(float.PositiveInfinity));
        rig.Tick();
        rig.User.Recording.Call("stop", path).AsInt32().Should().Be((int)Error.InvalidData, "GDScript's stop gives the error code");
        Godot.FileAccess.FileExists(path).Should().BeFalse();

        rig.User.Diagnostics.StartProfiling(4);
        rig.User.Invoking(u => u.Inject(steer, float.NaN)).Should().Throw<System.ArgumentException>();
        rig.User.Feed(Broken(float.NaN));
        rig.Tick();
        var answer = rig.User.Diagnostics.Call("stop_profiling", path);
        answer.VariantType.Should().Be(Variant.Type.Int, "nothing throws into GDScript");
        answer.AsInt32().Should().Be((int)Error.Ok, "the device's NaN reached the action as no input: the trace holds no NaN");
        if (Godot.FileAccess.FileExists(path)) DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path));
    }

    [Fact]
    public void Save_MakesItsFolder_AndLoad_ReadsItBack()
    {
        string folder = $"user://gei_tests/recording_{System.Guid.NewGuid():N}";
        string path = folder + "/deep/one.json";
        try
        {
            var recording = One(new RecordedInput { Kind = RecordedInputKind.Virtual, Name = "a", Value = new Vector4(1, 0, 0, 0) });
            recording.Notes = "saved";
            recording.Save(path).Should().Be(Error.Ok);
            var loaded = InputRecording.Load(path);
            loaded.Notes.Should().Be("saved");
            loaded.Ticks[0].Inputs.Should().ContainSingle().Which.Name.Should().Be("a");

            InputRecording.Load(folder + "/missing.json").Should().BeNull();
            using (var file = Godot.FileAccess.Open(folder + "/corrupt.json", Godot.FileAccess.ModeFlags.Write)) file.StoreString("{\"format\":");
            InputRecording.Load(folder + "/corrupt.json").Should().BeNull();
        }
        finally
        {
            foreach (var file in new[] { "/deep/one.json", "/corrupt.json" })
                DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(folder + file));
            DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(folder + "/deep"));
            DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(folder));
        }
    }
}
