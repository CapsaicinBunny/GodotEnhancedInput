using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>Regression tests for bugs found by the codebase audit: one test per fix.</summary>
[Collection("Godot")]
public class AuditRegressionTests
{
    private static InputEventKey Side(Key key, KeyLocation side, bool pressed)
        => new() { PhysicalKeycode = key, Keycode = key, Location = side, Pressed = pressed };

    [Fact]
    public void EitherSideKey_StaysHeld_WhileTheOtherSideIsDown()
    {
        var either = Make.Action("either");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(either, InputSource.ForKey(Key.Shift))));

        rig.Player.FeedEvent(Side(Key.Shift, KeyLocation.Left, true));
        rig.Player.FeedEvent(Side(Key.Shift, KeyLocation.Right, true));
        rig.Tick();
        rig.Player.FeedEvent(Side(Key.Shift, KeyLocation.Left, false));
        rig.Tick();
        rig.Player.IsTriggered(either).Should().BeTrue("Right Shift is still held");
        rig.Player.WasCompleted(either).Should().BeFalse();

        rig.Player.FeedEvent(Side(Key.Shift, KeyLocation.Right, false));
        rig.Tick();
        rig.Player.IsTriggered(either).Should().BeFalse("both sides are up");
    }

    [Fact]
    public void Validator_DoesNotCompareABindingWithItself()
    {
        var move = Make.Action("move", ActionValueKind.Axis1D);
        // Both keys unset: two keys of one source on the same channel.
        var context = Make.Context("C", Make.Bind(move, InputSource.ForKeyAxis1D(Key.None, Key.None)));
        BindingValidator.Validate(new[] { context }).Should().NotContain(i => i.Rule == IssueRules.DuplicateInput);
    }

    [Fact]
    public void Validator_UnsetKeysOfTwoKeyAxes_DoNotOverlap()
    {
        var x = Make.Action("x", ActionValueKind.Axis1D);
        var y = Make.Action("y", ActionValueKind.Axis1D);
        var context = Make.Context("C",
            Make.Bind(x, InputSource.ForKeyAxis1D(Key.E, Key.None)),
            Make.Bind(y, InputSource.ForKeyAxis1D(Key.Q, Key.None)));
        BindingValidator.Validate(new[] { context }).Should().NotContain(i => i.Rule == IssueRules.InputDrivesTwoActions);
    }

    [Fact]
    public void IconKey_UsesTheRawIndex()
    {
        InputPrompts.GetIconKey(InputSource.ForJoyButtonIndex((int)JoyButton.Y)).Should().Be("joy_y");
        InputPrompts.GetIconKey(InputSource.ForJoyAxisIndex((int)JoyAxis.TriggerRight)).Should().Be("joy_trigger_right");
        InputPrompts.GetIconKey(InputSource.ForJoyButtonIndex(40)).Should().BeEmpty("no standard glyph for button 40");
    }

    [Fact]
    public void StartInjecting_DuringATick_IsSeenByTheNextTick_EvenWhenStoppedBeforeIt()
    {
        var a = Make.Action("a");
        var b = Make.Action("b");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(a, Key.A)));
        rig.Player.Bind(a, ActionEvents.Started, _ => rig.Player.StartInjecting(b, Vector3.Right));
        int triggered = 0;
        rig.Player.Bind(b, ActionEvents.Triggered, _ => triggered++);

        rig.Press(Key.A).Tick();
        rig.Player.StopInjecting(b);
        rig.Tick();
        triggered.Should().Be(1, "a press is seen once even when let go before the tick");
    }

    [Fact]
    public void CaptureTimeout_IsKnown_WhenTheCancelSignalFires()
    {
        var jump = Make.Action("jump");
        var context = Make.Context("C");
        context.Add(jump, InputSource.ForKey(Key.Space)).Rebindable("jump_key");
        using var rig = new Rig().Add(context);
        bool? timedOutInHandler = null;
        rig.Player.RebindCaptureCanceled += _ => timedOutInHandler = rig.Player.LastCaptureTimedOut;
        rig.Player.StartCapture("jump_key", new CaptureOptions { TimeoutSeconds = 0.05 });
        rig.Tick(6);
        timedOutInHandler.Should().BeTrue();
    }

    [Fact]
    public void TriggeredTime_DoesNotHold_WhileTheActionIsOnlyOngoing()
    {
        var charge = Make.Action("charge");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(charge, Key.C, new HoldTrigger { HoldSeconds = 1f })));
        var quick = new TimeCondition { Action = charge, Measure = TimeMeasure.Triggered, MinSeconds = 0f, MaxSeconds = 0.2f };
        rig.Press(Key.C).Tick(3);
        rig.Player.GetPhase(charge).Should().Be(TriggerPhase.Ongoing);
        quick.Evaluate(rig.Player).Should().BeFalse("it has not triggered yet");
    }

    [Fact]
    public void AllOfAndAnyOf_WithNullConditions_DoNotThrow()
    {
        using var rig = new Rig();
        new AllOfCondition { Conditions = null }.Evaluate(rig.Player).Should().BeFalse();
        new AnyOfCondition { Conditions = null }.Evaluate(rig.Player).Should().BeFalse();
    }

    [Fact]
    public void IconSet_FallbackCycle_ReturnsNull()
    {
        var a = new PromptIconSet();
        var b = new PromptIconSet { Fallback = a };
        a.Fallback = b;
        a.GetIcon("joy_a").Should().BeNull();
        a.Fallback = a;
        a.GetIcon("joy_a").Should().BeNull();
    }

    [Fact]
    public void SourcePath_DeviceIndexTooBig_IsAFormatError()
    {
        InputSourcePath.TryParse("pad99999999999:a").Should().BeNull();
        FluentActions.Invoking(() => InputSourcePath.Parse("pad99999999999:a")).Should().Throw<System.FormatException>();
        InputSourcePath.Parse("pad1:a").Device.Should().Be(1);
    }

    [Fact]
    public void TouchLayout_BadValues_AreSkippedOrClamped()
    {
        var layout = TouchLayout.FromJson("""{"scale":-4,"opacity":"x","rects":{"jump":[0.1,"a",0.2,0.2],"fire":[0.5,0.5,null,0.1],"ok":[0.1,0.2,0.3,0.4]}}""");
        layout.Should().NotBeNull();
        layout.Scale.Should().Be(0.5f);
        layout.Opacity.Should().Be(1f);
        layout.Rects.Keys.Should().Equal("ok");
        TouchLayout.FromJson("not json").Should().BeNull();
        TouchLayout.FromJson(null).Should().BeNull();
    }

    [Fact]
    public void EyeTracker_DescribesTheHeadRotation()
    {
        var backend = new EyeTrackerBackend(null);
        backend.DescribeDevice(null).Controls.Select(c => c.Name).Should().Contain("head/rotation");
    }

    [Fact]
    public void CanceledTouch_CancelsItsPressure()
    {
        var press = Make.Action("press", ActionValueKind.Axis1D);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(press, InputSource.ForTouch(TouchChannel.Pressure, 0))));
        InputEndReason? reason = null;
        rig.Player.Bind(press, ActionEvents.Completed | ActionEvents.Canceled, e => reason = e.EndReason);
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(5, 5) });
        rig.Player.FeedEvent(new InputEventScreenDrag { Index = 0, Position = new Vector2(6, 6), Pressure = 0.7f });
        rig.Tick();
        rig.Player.IsTriggered(press).Should().BeTrue();
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = false, Canceled = true, Position = new Vector2(6, 6) });
        rig.Tick();
        reason.Should().Be(InputEndReason.SystemCanceled);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void NonFiniteDelta_DoesNotPoisonInputTime(double delta)
    {
        using var rig = new Rig();
        rig.Tick();
        double before = rig.Player.InputTime;
        rig.Player.Tick(delta);
        rig.Player.InputTime.Should().Be(before);
        rig.Tick();
        double.IsFinite(rig.Player.InputTime).Should().BeTrue();
    }

    [Fact]
    public void ClearAllContexts_SurvivesAHandlerThatRemovesOtherContexts()
    {
        var a = Make.Context("a");
        var b = Make.Context("b");
        var c = Make.Context("c");
        using var rig = new Rig().Add(a).Add(b).Add(c);
        rig.Player.ContextRemoved += _ => { rig.Player.ForceRemoveContext(a); rig.Player.ForceRemoveContext(b); };
        FluentActions.Invoking(() => rig.Player.ClearAllContexts()).Should().NotThrow();
        rig.Player.GetContexts().Should().BeEmpty();
    }

    [Fact]
    public void Profile_FormatWrittenAsAFloat_Loads()
    {
        var profile = InputProfile.FromJson("""{"format": 1.0, "name": "p", "overrides": [], "settings": {"s": 2}}""");
        profile.Should().NotBeNull("GDScript's JSON writes every number as a float");
        profile.GetSetting("s").Should().Be(2);
        InputProfile.FromJson("""{"format": 1.5}""").Should().BeNull();
    }

    [Fact]
    public void JsonWholeNumbers_WrittenAsFloats_AreRead()
    {
        // GDScript's JSON writes every number as a float: a source's indices and a recording's format come back as 1.0.
        var button = InputSourceJson.FromJson(System.Text.Json.Nodes.JsonNode.Parse(
            """{"kind": "JoyButton", "joyButton": "A", "device": 2.0, "rawIndex": 7.0}"""), out var error);
        error.Should().BeNullOrEmpty();
        button.Device.Should().Be(2);
        button.RawIndex.Should().Be(7);
        var touchpad = InputSourceJson.FromJson(System.Text.Json.Nodes.JsonNode.Parse(
            """{"kind": "JoyTouchpad", "touchpadChannel": "Position", "touchpad": 1.0, "device": -1.0}"""), out _);
        touchpad.TouchpadIndex.Should().Be(1);
        touchpad.Device.Should().Be(-1);
        InputSourceJson.FromJson(System.Text.Json.Nodes.JsonNode.Parse(
            """{"kind": "JoyButton", "joyButton": "B", "device": 0, "rawIndex": 1.5}"""), out _).RawIndex.Should().Be(-1, "a fraction is no index");

        InputRecording.FromJson($$"""{"format": {{InputRecording.FormatVersion}}.0, "ticks": [{"dt": 0.1}]}""").Should().NotBeNull();
        InputRecording.FromJson($$"""{"format": {{InputRecording.FormatVersion}}.5, "ticks": []}""").Should().BeNull();
    }

    [Fact]
    public void Profile_BadPathsAndSettings_AreRefused()
    {
        var profile = new InputProfile();
        profile.Save(null).Should().Be(Error.InvalidParameter);
        profile.Save("").Should().Be(Error.InvalidParameter);
        profile.Save("user://folder/").Should().Be(Error.InvalidParameter);
        FluentActions.Invoking(() => profile.SetSetting("s", double.NaN)).Should().Throw<System.ArgumentOutOfRangeException>();
        profile.HasSetting("s").Should().BeFalse();
    }

    [Fact]
    public void Profile_TryGetOverride_GivesACopy()
    {
        var profile = new InputProfile();
        profile.SetOverride("jump", InputSource.ForKey(Key.Space));
        int changes = 0;
        profile.Changed += () => changes++;
        profile.TryGetOverride("jump", out var source).Should().BeTrue();
        source.Key = Key.Q;
        profile.TryGetOverride("jump", out var again);
        again.Key.Should().Be(Key.Space, "editing the copy does not change the profile behind its back");
        changes.Should().Be(0);
    }

    [Fact]
    public void Profile_SetOverride_DoesNotShareACompositesParts()
    {
        var profile = new InputProfile();
        var chord = InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.Ctrl), InputSource.ForKey(Key.S));
        profile.SetOverride("save", chord);
        chord.Parts[1].Key = Key.X;
        profile.TryGetOverride("save", out var stored);
        stored.Parts[1].Key.Should().Be(Key.S);
    }

    [Fact]
    public void ChordCapture_SkipsExcludedKeys()
    {
        var jump = Make.Action("jump");
        var context = Make.Context("C");
        context.Add(jump, InputSource.ForKey(Key.Space)).Rebindable("jump_key");
        using var rig = new Rig().Add(context);
        rig.Player.StartCapture("jump_key", new CaptureOptions { AllowChords = true, ExcludedKeys = new[] { Key.Tab } });
        rig.Player.FeedEvent(Rig.KeyEvent(Key.Ctrl, true));
        rig.Player.FeedEvent(Rig.KeyEvent(Key.Tab, true));
        rig.Player.IsCapturing.Should().BeTrue("Ctrl + Tab is excluded");
        rig.Player.FeedEvent(Rig.KeyEvent(Key.J, true));
        rig.Player.IsCapturing.Should().BeFalse();
        InputSourcePath.Format(rig.Player.GetRebindSlot("jump_key").CurrentSource).Should().Be("key:ctrl + key:j");
    }

    [Fact]
    public void StartCapture_RefusesABadPart_AndANaNTimeoutNeverEnds()
    {
        var jump = Make.Action("jump");
        var context = Make.Context("C");
        context.Add(jump, InputSource.ForKey(Key.Space)).Rebindable("jump_key");
        using var rig = new Rig().Add(context);
        rig.Player.StartCapture("jump_key", part: -5).Should().BeFalse();
        rig.Player.StartCapture("jump_key", new CaptureOptions { TimeoutSeconds = double.NaN }).Should().BeTrue();
        rig.Tick(3);
        rig.Player.IsCapturing.Should().BeTrue();
        rig.Player.LastCaptureTimedOut.Should().BeFalse();
    }

    [Fact]
    public void MacroType_FindsASequenceInsideATriggerGroup()
    {
        var a = Make.Action("a");
        var chord = InputSequence.Chain(Make.Step(a), Make.Step(a));
        var group = new TriggerGroup();
        group.Triggers.Add(new SequenceTrigger { Sequence = chord });
        var binding = Make.Bind(Make.Action("m"), (InputSource)null, group);
        BindingEditing.IsMacro(binding).Should().BeTrue();
        BindingEditing.MacroType(binding).Should().Be(BindingEditing.MacroType(Make.Bind(Make.Action("n"), (InputSource)null, new SequenceTrigger { Sequence = chord })));
        BindingEditing.ActionsIn(null).Should().BeEmpty();
    }

    [Theory]
    [InlineData("pad:left_x+ + pad:a")]
    [InlineData("pad:a + pad:left_x-")]
    [InlineData("pad:left_x- + pad:right_y+ + key:shift")]
    public void SourcePath_HalfAxisInsideAChord_RoundTrips(string path)
    {
        var source = InputSourcePath.Parse(path);
        source.Kind.Should().Be(SourceKind.Composite);
        InputSourcePath.Format(source).Should().Be(path);
    }

    [Fact]
    public void Clamp_WithMinAboveMax_DoesNotThrow()
    {
        var clamp = new ClampModifier { Min = new Vector3(1, -1, -1), Max = new Vector3(-1, 1, 1) };
        clamp.Run(new Vector3(5, 0, 0), new ModifierContext(ActionValueKind.Axis3D, Rig.Dt, null)).Should().Be(new Vector3(1, 0, 0));
    }

    [Fact]
    public void SourceJson_KeepsContactAndMixedDeviceSettings()
    {
        var contact = InputSource.ForTouch(TouchChannel.Contact);
        contact.ContactSelection = ContactSelection.First;
        contact.ReleaseVelocityWindow = 0.25f;
        var back = InputSourceJson.FromJson(InputSourceJson.ToJson(contact), out _);
        back.ContactSelection.Should().Be(contact.ContactSelection);
        back.ReleaseVelocityWindow.Should().Be(0.25f);
        InputSourceJson.SameInput(contact, InputSource.ForTouch(TouchChannel.Contact)).Should().BeFalse();
        // Defaults are not written: files saved before stay the same.
        InputSourceJson.ToJson(InputSource.ForTouch(TouchChannel.Contact)).ToJsonString().Should().NotContain("contactSelection");
    }

    [Fact]
    public void ClearTouch_CutsOffTheFingersDownCount_WithTheContacts()
    {
        var fingers = EnhancedInputAction.Integer("fingers");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(fingers, InputSourcePath.Parse("touch:count"))));
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = Vector2.Zero });
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 1, Pressed = true, Position = Vector2.One });
        rig.Tick();
        rig.Player.ReadInt(fingers).Should().Be(2);

        rig.Player.Raw.ClearTouch(InputEndReason.FocusLost);
        rig.Tick();
        rig.Player.ReadInt(fingers).Should().Be(0, "the count goes with the touches it counts");
        RawInputState.IsWindowChannel(new SourceKey { Kind = RawKind.TouchCount }).Should().BeTrue("the count is a window channel like the touches");
    }

    [Fact]
    public void GDScript_SetSetting_RefusesANonFiniteValue_AndNamesTheMethod()
    {
        using var rig = new UserRig();
        rig.User.Modes.SetSetting("sensitivity", 2.0);
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            rig.User.Modes.set_setting("sensitivity", double.NaN).Should().BeFalse();
            rig.User.Modes.set_setting("sensitivity", double.PositiveInfinity).Should().BeFalse();
        }
        finally { OS.RemoveLogger(log); }
        rig.User.Modes.GetSetting("sensitivity").Should().Be(2.0);
        log.Entries.Should().HaveCount(2).And.OnlyContain(e => e.Message.Contains("[GodotEnhancedInput] modes.set_setting:"));
    }
}
