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

    // ------------------------------------------------------------------
    //  Pre-beta pass: the API cleanup's seams and the audit's open items
    // ------------------------------------------------------------------

    private static Vector4 RunRotation(InputModifier modifier, ModifierMemory memory, Quaternion q)
        => modifier.Run(ActionValue.FromQuaternion(q), new ModifierContext(ActionValueKind.Quaternion, 0.1, null, memory));

    [Fact]
    public void Smoothing_HighPass_OnARotation_GivesTheFastTurn_NotTheLowPass()
    {
        var highPass = new SmoothingModifier { Mode = SmoothingMode.HighPass, Rate = 2f };
        var memory = new ModifierMemory();
        var turn = new Quaternion(Vector3.Up, 1f);
        ActionValue.ToQuaternion(RunRotation(highPass, memory, turn)).GetAngle().Should().BeApproximately(0f, 1e-4f, "the first sample is all drift");

        var quarter = new Quaternion(Vector3.Up, 1f + Mathf.Pi / 2f);
        float follow = 1f - Mathf.Exp(-2f * 0.1f);
        var fast = ActionValue.ToQuaternion(RunRotation(highPass, memory, quarter));
        fast.GetAngle().Should().BeApproximately((1f - follow) * Mathf.Pi / 2f, 1e-3f, "what the slow follow has not caught up with yet");

        for (int i = 0; i < 200; i++) RunRotation(highPass, memory, quarter);
        ActionValue.ToQuaternion(RunRotation(highPass, memory, quarter)).GetAngle().Should().BeApproximately(0f, 1e-3f, "a rotation held still fades away");
    }

    [Fact]
    public void SkeletonLayout_Create_RefusesDuplicateOrEmptyJointNames_AndParentsOutOfRange()
    {
        FluentActions.Invoking(() => SkeletonLayout.Create("audit_dup", new[] { "a", "b", "a" })).Should().Throw<System.ArgumentException>().WithParameterName("joints");
        FluentActions.Invoking(() => SkeletonLayout.Create("audit_empty", new[] { "a", "" })).Should().Throw<System.ArgumentException>().WithParameterName("joints");
        FluentActions.Invoking(() => SkeletonLayout.Create("audit_high", new[] { "a", "b" }, new[] { -1, 2 })).Should().Throw<System.ArgumentOutOfRangeException>().WithParameterName("parents");
        FluentActions.Invoking(() => SkeletonLayout.Create("audit_low", new[] { "a", "b" }, new[] { -2, 0 })).Should().Throw<System.ArgumentOutOfRangeException>().WithParameterName("parents");
        FluentActions.Invoking(() => SkeletonLayout.Create("audit_self", new[] { "a", "b" }, new[] { -1, 1 })).Should().Throw<System.ArgumentOutOfRangeException>().WithParameterName("parents");
        SkeletonLayout.Find("audit_dup").Should().BeNull("a refused layout is not registered");
        SkeletonLayout.Create("audit_ok", new[] { "a", "b" }, new[] { -1, 0 }).Parents.Should().Equal(-1, 0);
    }

    private static System.Collections.Generic.List<BindingIssue> SettingIssues(Resource stage, ActionValueKind kind = ActionValueKind.Axis1D)
    {
        var action = Make.Action("a", kind);
        var binding = Make.Bind(action, InputSource.ForKey(Key.A));
        if (stage is InputModifier modifier) binding.Modifiers.Add(modifier);
        else binding.Triggers.Add((InputTrigger)stage);
        return BindingValidator.Validate(new[] { Make.Context("C", binding) }).Where(i => i.Rule == IssueRules.SettingOutOfRange).ToList();
    }

    [Fact]
    public void Validator_ReportsSettingsOutsideTheirRange()
    {
        SettingIssues(new DeadzoneModifier { Lower = 0.5f, Upper = 0.5f }).Should().ContainSingle();
        SettingIssues(new DeadzoneModifier { Lower = 0.6f, Upper = 0.4f }).Should().ContainSingle();
        SettingIssues(new SmoothingModifier { Mode = SmoothingMode.Average, Samples = 0 }).Should().ContainSingle();
        SettingIssues(new SmoothingModifier { Mode = SmoothingMode.Median, Samples = -3 }).Should().ContainSingle();
        SettingIssues(new TapTrigger { Taps = 0 }).Should().ContainSingle();
        SettingIssues(new QuantizeModifier { Mode = QuantizeMode.Directions, Directions = 1 }).Should().ContainSingle();
        SettingIssues(new QuantizeModifier { Mode = QuantizeMode.Steps, Step = 0f }).Should().ContainSingle();
        SettingIssues(new QuantizeModifier { Mode = QuantizeMode.Steps, Step = float.NaN }).Should().ContainSingle();
        SettingIssues(new RemapModifier { InputMin = new Vector3(0.5f, -1f, -1f), InputMax = new Vector3(0.5f, 1f, 1f) }).Should().ContainSingle();
        SettingIssues(new PulseTrigger { IntervalSeconds = 0f }).Should().ContainSingle();
    }

    [Fact]
    public void Validator_SettingsInRange_OrUnused_AreNotReported()
    {
        SettingIssues(new DeadzoneModifier()).Should().BeEmpty();
        SettingIssues(new SmoothingModifier { Mode = SmoothingMode.Exponential, Samples = 0 }).Should().BeEmpty("Samples is for Average and Median");
        SettingIssues(new TapTrigger()).Should().BeEmpty();
        SettingIssues(new QuantizeModifier { Mode = QuantizeMode.Steps, Directions = 0 }).Should().BeEmpty("Directions is for Directions mode");
        SettingIssues(new QuantizeModifier { Mode = QuantizeMode.Directions, Step = 0f }).Should().BeEmpty("Step is for Steps mode");
        SettingIssues(new RemapModifier { InputMin = new Vector3(0f, 0f, 0f), InputMax = new Vector3(1f, 0f, 0f) }).Should().BeEmpty("a 1D action maps X only");
        SettingIssues(new RemapModifier { InputMin = new Vector3(0f, 0f, 0f), InputMax = new Vector3(1f, 0f, 0f) }, ActionValueKind.Axis2D).Should().ContainSingle("a 2D action maps Y too");
        SettingIssues(new PulseTrigger()).Should().BeEmpty();
        SettingIssues(new PulseTrigger { IntervalSeconds = 0f, Enabled = false }).Should().BeEmpty("a disabled trigger is not checked");
    }

    [Fact]
    public void Validator_ReportsASetVariableEffect_WithANonFiniteValue()
    {
        var action = Make.Action("a");
        action.Events.Add(new ActionEvent { Kind = SequenceEventKind.SetVariable, Variable = "speed", Value = float.NaN, When = ActionEventMoment.Triggered });
        BindingValidator.Validate(new[] { Make.Context("C", Make.Bind(action, Key.A)) })
            .Should().Contain(i => i.Rule == IssueRules.SettingOutOfRange && i.Action == action);

        // At run time the effect sets nothing, reports it, and throws nowhere (SetSetting refuses NaN).
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(action, Key.A)));
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try { rig.Press(Key.A).Tick(); }
        finally { OS.RemoveLogger(log); }
        rig.Player.Profile.GetSetting("speed", -1.0).Should().Be(-1.0);
        log.Entries.Should().Contain(e => e.Message.Contains("\"speed\"") && e.Message.Contains("NaN"));
    }

    [Fact]
    public void ActionValue_EqualsItself_WhenANumberIsNaN()
    {
        var value = new ActionValue(ActionValueKind.Axis3D, new Vector3(float.NaN, 1f, 0f));
        value.Equals(value).Should().BeTrue();
        (value == new ActionValue(ActionValueKind.Axis3D, new Vector3(float.NaN, 1f, 0f))).Should().BeTrue();
        value.GetHashCode().Should().Be(new ActionValue(ActionValueKind.Axis3D, new Vector3(float.NaN, 1f, 0f)).GetHashCode());
        value.ContentEquals(value).Should().BeTrue();
        new ActionValue(ActionValueKind.Axis1D, new Vector4(0f, 0f, 0f, 0f)).Equals(new ActionValue(ActionValueKind.Axis1D, new Vector4(-0f, 0f, 0f, 0f))).Should().BeTrue("0 and −0 stay equal");
        value.Equals(new ActionValue(ActionValueKind.Axis3D, new Vector3(float.NaN, 2f, 0f))).Should().BeFalse();
    }

    [Fact]
    public void Rebind_RefusesUndefinedEnumValues()
    {
        var jump = Make.Action("jump");
        var context = Make.Context("C");
        context.Add(jump, InputSource.ForKey(Key.Space)).Rebindable("jump_key");
        using var rig = new UserRig().Add(context);
        var rebinding = rig.User.Rebinding;
        FluentActions.Invoking(() => rebinding.Rebind("jump_key", InputSource.ForKey(Key.J), (RebindConflictPolicy)42))
            .Should().Throw<System.ArgumentOutOfRangeException>().WithParameterName("policy");
        FluentActions.Invoking(() => rebinding.Rebind("jump_key", InputSource.ForKey(Key.J), scope: (ConflictScope)42))
            .Should().Throw<System.ArgumentOutOfRangeException>().WithParameterName("scope");
        FluentActions.Invoking(() => rebinding.RebindPart("jump_key", 0, InputSource.ForKey(Key.J), (RebindConflictPolicy)(-1)))
            .Should().Throw<System.ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => rebinding.FindConflicts("jump_key", InputSource.ForKey(Key.J), (ConflictScope)7))
            .Should().Throw<System.ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => rebinding.StartCapture("jump_key", new CaptureOptions { ConflictPolicy = (RebindConflictPolicy)9 }))
            .Should().Throw<System.ArgumentOutOfRangeException>();
        rebinding.IsCapturing.Should().BeFalse();
        rebinding.GetSlot("jump_key").CurrentSource.Key.Should().Be(Key.Space, "nothing was rebound");
    }

    private sealed class FreeingBackend : InputBackend
    {
        public System.Action OnPoll;
        public override string Name => "freeing";
        public override void Poll(double delta) => OnPoll?.Invoke();
    }

    [Fact]
    public void Tick_WhenABackendFreesTheHost_EndsWithoutThrowing()
    {
        var root = (Engine.GetMainLoop() as SceneTree)!.Root;
        foreach (var mode in new[] { TickMode.Manual, TickMode.Process, TickMode.Physics })
        {
            var host = new EnhancedInput { IsMainHost = false, TickMode = mode };
            root.AddChild(host);
            var user = host.CreateUser(InputRoute.Manual());
            host.AddBackend(new FreeingBackend { OnPoll = () => host.Free() });
            try
            {
                FluentActions.Invoking(() =>
                {
                    if (mode == TickMode.Manual) host.Tick(Rig.Dt);
                    else if (mode == TickMode.Process) host._Process(Rig.Dt);
                    else host._PhysicsProcess(Rig.Dt);
                }).Should().NotThrow(mode.ToString());
                GodotObject.IsInstanceValid(host).Should().BeFalse();
                user.IsOpen.Should().BeFalse("its users closed with it");
            }
            finally { if (GodotObject.IsInstanceValid(host)) host.Free(); }
        }
    }

    [Fact]
    public void HapticStrength_NaN_IsSilence()
    {
        using var rig = new UserRig();
        var handle = rig.User.Haptics.Play(HapticEffect.Constant(1f, 1f, 1f), float.NaN);
        handle.Strength.Should().Be(0f);
        handle.Strength = 0.5f;
        handle.set_strength(float.NaN);
        handle.get_strength().Should().Be(0f);
    }

    [Fact]
    public void HapticsPlaying_IsACopy_SoHandlesCanBeStoppedWhileWalkingIt()
    {
        using var rig = new UserRig();
        rig.User.Haptics.Play(HapticEffect.Constant(1f, 1f, 1f), loop: true);
        rig.User.Haptics.Play(HapticEffect.Constant(0.5f, 0.5f, 1f), loop: true);
        FluentActions.Invoking(() => { foreach (var handle in rig.User.Haptics.Playing) handle.Stop(); }).Should().NotThrow();
        rig.User.Haptics.Playing.Should().BeEmpty();
    }

    [Fact]
    public void Scope_DropsFinishedHapticHandles_InsteadOfKeepingEveryOneItPlayed()
    {
        using var rig = new UserRig();
        var scope = rig.User.CreateScope();
        var click = HapticEffect.Constant(1f, 1f, 0.05f);
        for (int i = 0; i < 20; i++)
        {
            scope.PlayHaptic(click);
            rig.Tick(6);   // 0.1 s: the click is over
        }
        scope.KeptCount.Should().Be(1, "only the latest one-shot, still playing when it was kept");
        var looping = scope.play_haptic(click, 1f, true);
        rig.Tick(6);
        scope.PlayHaptic(click);
        looping.IsPlaying.Should().BeTrue();
        scope.Release();
        looping.IsPlaying.Should().BeFalse("a handle still playing is kept until the scope ends");
    }

    private sealed class GloveBackend : InputBackend
    {
        public float Weak = -1f, Strong = -1f;
        public override string Name => "glove";
        public override void Attached() => AddDevice("glove", 0, "Glove", "audit-glove");
        public override void Rumble(InputDeviceInfo device, float weak, float strong, float seconds)
        {
            Weak = weak;
            Strong = strong;
        }
    }

    [Fact]
    public void Rumble_OnABackendDevice_IsClampedAsOnAPad()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var backend = new GloveBackend();
        try
        {
            host.AddBackend(backend);
            var glove = host.Devices.Single(d => d.Backend == backend);
            var user = host.CreateUser(InputRoute.ForDevices(glove));
            user.Haptics.Rumble(5f, float.NaN, 1f, glove).Should().NotBeNull();
            host.Tick(Rig.Dt);
            backend.Weak.Should().Be(1f);
            backend.Strong.Should().Be(0f);
        }
        finally { host.Free(); }
    }
}
