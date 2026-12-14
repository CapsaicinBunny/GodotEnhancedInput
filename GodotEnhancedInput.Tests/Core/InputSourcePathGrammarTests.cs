using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// The source path grammar (docs/sources-and-devices.md, "Source paths"): for every valid source,
/// <c>Parse(Format(source))</c> reads the same inputs and <c>Format(Parse(text))</c> is stable — across every source
/// kind, every catalog control, device indices, key matches and sides, composite modes and nesting, and project names
/// holding every delimiter; sources that are no inputs are refused; every path the repository writes parses.
/// </summary>
[Collection("Godot")]
public class InputSourcePathGrammarTests
{
    private static void AssertRoundTrips(InputSource source)
    {
        InputSource.WhyInvalid(source).Should().BeNull("the source is a valid input");
        string text = InputSourcePath.Format(source);
        InputSource back;
        try { back = InputSourcePath.Parse(text); }
        catch (FormatException e) { throw new Xunit.Sdk.XunitException($"'{text}' does not parse back: {e.Message}"); }
        InputSourceJson.SameInput(source, back).Should().BeTrue(
            $"'{text}' reads back as {InputSourceJson.ToJson(back).ToJsonString()}, not {InputSourceJson.ToJson(source).ToJsonString()}");
        InputSourcePath.Format(back).Should().Be(text, "the canonical spelling is stable");
    }

    private static void AssertStable(string text)
    {
        string once = InputSourcePath.Format(InputSourcePath.Parse(text));
        InputSourcePath.Format(InputSourcePath.Parse(once)).Should().Be(once, $"'{text}' formats to '{once}', which must be a fixed point");
    }

    private static readonly int[] Devices = { SourceKey.AnyDevice, 0, 1, 2, 5, 15, 99 };

    // Names a project chooses, with every delimiter of the grammar (and quotes, backslashes, spaces, case, unicode).
    private static readonly string[] Names =
    {
        "jump", "Jump", "JUMP_2", "move-left", "ui.accept", "left_hand/trigger", "a/b/c", "x", "9", "_",
        "a|b", "a | b", "a + b", "a+b", "a+", "+", "a,b", "(a)", "a(", "a)", "[0]", "a[1]", "]", "a:b", ":", "@xr:aim",
        "\"quoted\"", "back\\slash", "\\\"", " leading", "trailing ", "two  spaces", "", " ", "tab\there", "new\nline",
        "none", "wasd", "pose(@xr:aim/*)", "aim/*", "*", "/", "a/", "/a", "é", "跳", "😀", "#hash", "100%", "a'b", "a;b",
    };

    // ------------------------------------------------------------------
    //  The failures the external review found
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("ps5", "trigger", -1)]
    [InlineData("ps5", "trigger", 0)]
    [InlineData("my_dev2", "axis", 3)]
    [InlineData("x_1", "a", -1)]
    [InlineData("x_1", "a", 12)]
    [InlineData("123", "b", 4)]
    public void BackendDeviceTypeEndingInADigit_KeepsItsTypeAndIndex(string type, string control, int device)
    {
        var source = InputSource.ForDeviceControl(type, control, device);
        AssertRoundTrips(source);
        var back = InputSourcePath.Parse(InputSourcePath.Format(source));
        (back.DeviceType, back.ControlName, back.Device).Should().Be((type, control, device));
    }

    [Fact]
    public void DeviceIndices_AreWrittenInBrackets()
    {
        InputSourcePath.Format(InputSource.ForDeviceControl("ps5", "trigger", 0)).Should().Be("@ps5[0]:trigger");
        InputSourcePath.Format(InputSource.ForDeviceControl("my_dev2", "axis", 3)).Should().Be("@my_dev2[3]:axis");
        InputSourcePath.Format(InputSource.ForDeviceControl("ps5", "trigger")).Should().Be("@ps5:trigger");
        InputSourcePath.Format(InputSource.ForJoyButton(JoyButton.A, 2)).Should().Be("pad[2]:a");
        InputSourcePath.Format(InputSource.ForTouch(TouchChannel.Drag, 1)).Should().Be("touch[1]:drag");
        InputSourcePath.Format(InputSource.ForMotion(MotionSensor.Gyroscope, 0)).Should().Be("pad[0]:gyroscope");
        InputSourcePath.Format(InputSource.ForJoyTouchpad(TouchpadChannel.Fingers, 1, 1)).Should().Be("pad[1]:touchpad1/fingers");
        InputSourcePath.Parse("@ps5:trigger").DeviceType.Should().Be("ps5");
        InputSourcePath.Parse("@ps5:trigger").Device.Should().Be(SourceKey.AnyDevice);
        InputSourcePath.Parse("pad [ 3 ] : a").Device.Should().Be(3, "spaces between the parts are allowed");
    }

    [Fact]
    public void OldIndexSpelling_AndMalformedIndices_AreRefused()
    {
        foreach (var text in new[] { "pad2:a", "touch1:drag", "pad:", "pad[]:a", "pad[-1]:a", "pad[1:a", "pad[x]:a", "key[1]:a",
                     "mouse[0]:left", "device[0]:gyroscope", "pad[99999999999]:a", "@:a", "@xr:", "@xr[1]", "virtual:", "inputmap:" })
            InputSourcePath.ParseOrNull(text).Should().BeNull($"'{text}' is not a path");
        FluentActions.Invoking(() => InputSourcePath.Parse("pad2:a")).Should().Throw<FormatException>().WithMessage("*pad[2]*");
    }

    [Fact]
    public void DeviceTypes_AreCaseSensitive_AndKeptAsWritten()
    {
        var upper = InputSource.ForDeviceControl("XR", "Trigger");
        InputSourcePath.Format(upper).Should().Be("@XR:Trigger");
        InputSourcePath.Parse("@XR:Trigger").DeviceType.Should().Be("XR", "a device type is kept exactly: runtime matching is case-sensitive");
        InputSourcePath.Parse("@XR:Trigger").ControlName.Should().Be("Trigger");
        InputSourcePath.Parse("@xr:trigger").Overlaps(InputSourcePath.Parse("@XR:trigger")).Should().BeFalse("\"XR\" and \"xr\" are different device types");
        AssertRoundTrips(upper);
        // Built-in words stay case-insensitive.
        InputSourceJson.SameInput(InputSourcePath.Parse("PAD[1]:Left_Shoulder"), InputSource.ForJoyButton(JoyButton.LeftShoulder, 1)).Should().BeTrue();
    }

    [Theory]
    [InlineData(KeyMatch.Physical, "keys:a/d", "keys:w/s/a/d")]
    [InlineData(KeyMatch.Logical, "keycodes:a/d", "keycodes:w/s/a/d")]
    [InlineData(KeyMatch.Label, "keylabels:a/d", "keylabels:w/s/a/d")]
    public void KeyAxes_KeepTheirKeyMatch(KeyMatch match, string oneAxis, string twoAxes)
    {
        var axis1 = InputSource.ForKeyAxis1D(Key.D, Key.A, match);
        var axis2 = InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D, match);
        InputSourcePath.Format(axis1).Should().Be(oneAxis);
        InputSourcePath.Format(axis2).Should().Be(twoAxes);
        InputSourcePath.Parse(oneAxis).KeyMatch.Should().Be(match);
        InputSourcePath.Parse(twoAxes).KeyMatch.Should().Be(match);
        AssertRoundTrips(axis1);
        AssertRoundTrips(axis2);
    }

    [Fact]
    public void NestedComposites_KeepTheirGrouping()
    {
        InputSource K(Key key) => InputSource.ForKey(key);
        InputSource Any(params InputSource[] p) => InputSource.Composite(CompositeMode.AnyOf, p);
        InputSource With(params InputSource[] p) => InputSource.Composite(CompositeMode.WithModifiers, p);

        var cases = new (InputSource Source, string Text)[]
        {
            (With(Any(K(Key.A), K(Key.B)), K(Key.C)), "(key:a | key:b) + key:c"),
            (With(K(Key.A), Any(K(Key.B), K(Key.C))), "key:a + (key:b | key:c)"),
            (Any(With(K(Key.A), K(Key.B)), K(Key.C)), "key:a + key:b | key:c"),
            (Any(K(Key.A), With(K(Key.B), K(Key.C))), "key:a | key:b + key:c"),
            (Any(Any(K(Key.A), K(Key.B)), K(Key.C)), "(key:a | key:b) | key:c"),
            (Any(K(Key.A), Any(K(Key.B), K(Key.C))), "key:a | (key:b | key:c)"),
            (With(With(K(Key.A), K(Key.B)), K(Key.C)), "(key:a + key:b) + key:c"),
            (With(K(Key.A), With(K(Key.B), K(Key.C))), "key:a + (key:b + key:c)"),
            (Any(K(Key.A), K(Key.B), K(Key.C)), "key:a | key:b | key:c"),
            (Any(K(Key.A)), "anyof(key:a)"),
            (Any(), "anyof()"),
            (With(K(Key.A)), "withmodifiers(key:a)"),
            (With(), "withmodifiers()"),
            (With(Any(K(Key.A)), K(Key.B)), "anyof(key:a) + key:b"),
            (InputSource.Composite(CompositeMode.Axis1D, Any(K(Key.A), K(Key.B)), With(K(Key.C), K(Key.D))), "axis1d(key:a | key:b, key:c + key:d)"),
        };
        foreach (var (source, text) in cases)
        {
            InputSourcePath.Format(source).Should().Be(text);
            AssertRoundTrips(source);
        }
        // What the review saw: WithModifiers(AnyOf(a, b), c) used to read back as a | (b + c).
        var parsed = InputSourcePath.Parse("(key:a | key:b) + key:c");
        parsed.CompositeMode.Should().Be(CompositeMode.WithModifiers);
        parsed.Parts[0].CompositeMode.Should().Be(CompositeMode.AnyOf);
    }

    [Fact]
    public void NamesWithEveryDelimiter_RoundTrip()
    {
        foreach (var name in Names)
        {
            AssertRoundTrips(InputSource.ForVirtual(name));
            AssertRoundTrips(InputSource.ForInputMapAction(name));
            AssertRoundTrips(InputSource.ForDeviceControl(name, name));
            AssertRoundTrips(InputSource.ForDeviceControl("dev", name, 2));
            AssertRoundTrips(InputSource.ForDeviceControl(name, "c", 0));
            InputSourcePath.Parse(InputSourcePath.Format(InputSource.ForVirtual(name))).VirtualName.Should().Be(name);
        }
        InputSourcePath.Format(InputSource.ForVirtual("a | b")).Should().Be("virtual:\"a | b\"");
        InputSourcePath.Format(InputSource.ForInputMapAction("say \"hi\"\\")).Should().Be("inputmap:\"say \\\"hi\\\"\\\\\"");
        InputSourcePath.Format(InputSource.ForVirtual("ui.accept")).Should().Be("virtual:ui.accept", "bare when it can be");
        InputSourcePath.Parse("virtual:\"a, b\" + inputmap:\"c | d\"").Parts.Select(p => p.Kind == SourceKind.Virtual ? p.VirtualName : p.InputMapAction)
            .Should().Equal("a, b", "c | d");
        foreach (var bad in new[] { "virtual:\"open", "virtual:\"a\\x\"", "virtual:a+", "inputmap:a b", "virtual:a\"b\"" })
            InputSourcePath.ParseOrNull(bad).Should().BeNull($"'{bad}' is not a path");
    }

    [Fact]
    public void ASideOnAKeyWithoutSides_IsNoInput()
    {
        // Only Shift, Ctrl, Alt and Meta come in a left and a right one. The factory does not throw (owner decision):
        // what it makes is no input, which WhyInvalid and the validator report.
        InputSource.WhyInvalid(InputSource.ForKey(Key.A, KeyLocation.Left)).Should().Contain("Key Side");
        InputSourcePath.ParseOrNull("key:left_a").Should().BeNull();
        FluentActions.Invoking(() => InputSourcePath.Parse("key:right_space")).Should().Throw<FormatException>().WithMessage("*Shift, Ctrl, Alt and Meta*");

        // Set field by field it is invalid: the validator reports it, and the Inspector keeps showing the stray side.
        var stray = new InputSource { Kind = SourceKind.Key, Key = Key.A, KeySide = KeyLocation.Left };
        InputSource.WhyInvalid(stray).Should().Contain("Key Side");
        var action = new EnhancedInputAction { Name = "act", ValueKind = ActionValueKind.Digital };
        var context = new EnhancedInputMappingContext { Name = "ctx" };
        context.Bindings.Add(new ActionBinding { Action = action, Source = stray });
        BindingValidator.Validate(new[] { context }).Should().Contain(i => i.Rule == IssueRules.InvalidSource && i.Severity == IssueSeverity.Error);
        var property = new Godot.Collections.Dictionary { ["name"] = nameof(InputSource.KeySide), ["usage"] = (long)PropertyUsageFlags.Default };
        stray._ValidateProperty(property);
        (property["usage"].AsInt64() & (long)PropertyUsageFlags.Editor).Should().NotBe(0, "a side set on a key without sides is shown, so it can be cleared");

        // Events never make one: a side is only taken for keys that have one.
        InputSource.FromEvent(new InputEventKey { PhysicalKeycode = Key.A, Location = KeyLocation.Left, Pressed = true }).KeySide.Should().Be(KeyLocation.Unspecified);
        InputSource.FromEvent(new InputEventKey { PhysicalKeycode = Key.Shift, Location = KeyLocation.Left, Pressed = true }).KeySide.Should().Be(KeyLocation.Left);
    }

    [Theory]
    [InlineData(JoyButton.Invalid)]
    [InlineData(JoyButton.SdlMax)]
    [InlineData(JoyButton.Max)]
    [InlineData((JoyButton)50)]
    public void JoyButtonSentinels_AreNoInputs(JoyButton button)
    {
        // The factory does not throw (owner decision): what it makes is no input, which WhyInvalid reports.
        InputSource.WhyInvalid(InputSource.ForJoyButton(button)).Should().NotBeNull();
        InputSource.WhyInvalid(new InputSource { Kind = SourceKind.JoyButton, JoyButton = button }).Should().NotBeNull();
        InputSourcePath.ParseOrNull(InputSourcePath.Format(new InputSource { Kind = SourceKind.JoyButton, JoyButton = button })).Should().BeNull();
    }

    [Theory]
    [InlineData(JoyAxis.Invalid)]
    [InlineData(JoyAxis.SdlMax)]
    [InlineData(JoyAxis.Max)]
    [InlineData((JoyAxis)7)]
    public void JoyAxisSentinels_AreNoInputs(JoyAxis axis)
    {
        // The factory does not throw (owner decision): what it makes is no input, which WhyInvalid reports.
        InputSource.WhyInvalid(InputSource.ForJoyAxis(axis)).Should().NotBeNull();
        InputSource.WhyInvalid(new InputSource { Kind = SourceKind.JoyAxis, JoyAxis = axis }).Should().NotBeNull();
    }

    [Fact]
    public void SentinelNames_DoNotParse()
    {
        foreach (var text in new[] { "pad:invalid", "pad:sdl_max", "pad:max", "pad:max+", "pad[1]:invalid", "pad:button-1", "pad:axis-1", "pad:axis+1" })
            InputSourcePath.ParseOrNull(text).Should().BeNull($"'{text}' names no input");
    }

    [Fact]
    public void EventsBeyondTheNamedButtonsAndAxes_BecomeNumbered()
    {
        var button = InputSource.FromEvent(new InputEventJoypadButton { ButtonIndex = (JoyButton)40, Pressed = true });
        (button.Kind, button.RawIndex).Should().Be((SourceKind.JoyButton, 40));
        var axis = InputSource.FromEvent(new InputEventJoypadMotion { Axis = (JoyAxis)8, AxisValue = 0.9f });
        (axis.Kind, axis.RawIndex, axis.AxisRange).Should().Be((SourceKind.JoyAxis, 8, JoyAxisRange.Positive));
        AssertRoundTrips(button);
        AssertRoundTrips(axis);
        InputMapImporter.ToSource(new InputEventJoypadButton { ButtonIndex = (JoyButton)40 }, out _).RawIndex.Should().Be(40);
    }

    [Fact]
    public void PartCounts_MustFitTheMode()
    {
        var key = InputSource.ForKey(Key.A);
        foreach (var (mode, bad) in new[] { (CompositeMode.Axis1D, 1), (CompositeMode.Axis2D, 3), (CompositeMode.Axis3D, 4), (CompositeMode.Axis4D, 6),
                     (CompositeMode.Pose, 0), (CompositeMode.Pose, 5), (CompositeMode.Pose2D, 0), (CompositeMode.Ray, 3) })
        {
            var source = InputSource.Composite(mode, Enumerable.Repeat(key, bad).ToArray());
            InputSource.WhyInvalid(source).Should().NotBeNull($"a {mode} of {bad} parts");
            InputSourcePath.ParseOrNull(InputSourcePath.Format(source)).Should().BeNull();
        }
    }

    [Fact]
    public void BackendPoses_HaveAShorthand_ThatNeverCatchesAOnePartPose()
    {
        InputSourcePath.Format(InputSource.Pose("xr", "aim")).Should().Be("pose(@xr:aim/*)");
        InputSourcePath.Format(InputSource.Ray("xr", "aim", 1)).Should().Be("ray(@xr[1]:aim/*)");
        InputSourceJson.SameInput(InputSourcePath.Parse("pose(@xr:aim/*)"), InputSource.Pose("xr", "aim")).Should().BeTrue();

        // A pose of one control is that one part, not the backend pose of that name.
        var onePart = InputSource.Pose(InputSource.ForDeviceControl("tracker", "position"));
        InputSourcePath.Format(onePart).Should().Be("pose(@tracker:position)");
        InputSourcePath.Parse("pose(@tracker:position)").Parts.Should().ContainSingle();
        AssertRoundTrips(onePart);
        AssertRoundTrips(InputSource.Ray(InputSource.ForDeviceControl("xr", "aim")));
        AssertRoundTrips(InputSource.Pose(InputSource.ForDeviceControl("xr", "aim/*")));
        AssertRoundTrips(InputSource.Pose("odd type", "my aim", 3));
        AssertRoundTrips(InputSource.Pose("xr", "", 0));
        AssertRoundTrips(InputSource.Pose("xr", "a/"));
        AssertRoundTrips(InputSource.Ray("XR", "Aim"));

        foreach (var bad in new[] { "@xr:aim/*", "pose(@xr:aim/*, @xr:grip/position)", "pose2d(@xr:aim/*)", "skeleton(@xr:hand/*)", "pose(@xr:aim/* + key:a)", "axis1d(@xr:a/*, @xr:b)" })
            InputSourcePath.ParseOrNull(bad).Should().BeNull($"'{bad}': '/*' only stands alone in pose() or ray()");
    }

    [Fact]
    public void KeysAndMouseButtonsWithoutNames_AreWrittenByNumber()
    {
        foreach (var match in Enum.GetValues<KeyMatch>())
        {
            var label = InputSource.ForKey((Key)0xE9, match);   // 'é' on a French layout has no Key name
            InputSourcePath.Format(label).Should().EndWith(":0xe9");
            AssertRoundTrips(label);
            AssertRoundTrips(InputSource.ForKeyAxis1D((Key)0x4E2D, (Key)0xE9, match));
        }
        InputSourcePath.Format(InputSource.ForMouseButton((MouseButton)12)).Should().Be("mouse:button12");
        AssertRoundTrips(InputSource.ForMouseButton((MouseButton)12));
        InputSourcePath.Parse("mouse:button1").MouseButton.Should().Be(MouseButton.Left);
    }

    // ------------------------------------------------------------------
    //  The systematic round trip
    // ------------------------------------------------------------------

    /// <summary>One source of every kind, with every value of its enums and the device index variants.</summary>
    private static IEnumerable<InputSource> EveryPlainSource()
    {
        yield return InputSource.Nothing();
        foreach (Key key in Enum.GetValues<Key>())
            foreach (KeyMatch match in Enum.GetValues<KeyMatch>())
                yield return InputSource.ForKey(key, match);
        foreach (var key in new[] { Key.Shift, Key.Ctrl, Key.Alt, Key.Meta })
            foreach (KeyLocation side in Enum.GetValues<KeyLocation>())
                foreach (KeyMatch match in Enum.GetValues<KeyMatch>())
                    yield return InputSource.ForKey(key, side, match);
        foreach (KeyMatch match in Enum.GetValues<KeyMatch>())
        {
            yield return InputSource.ForKey((Key)0xE9, match);
            yield return InputSource.ForKeyAxis1D(Key.D, Key.A, match);
            yield return InputSource.ForKeyAxis1D(Key.Right, Key.Left, match);
            yield return InputSource.ForKeyAxis1D(Key.None, Key.Shift, match);
            yield return InputSource.ForKeyAxis1D((Key)0xE9, Key.Key0, match);
            yield return InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D, match);
            yield return InputSource.ForKeyAxis2D(Key.Kp8, Key.Kp2, Key.Kp4, Key.Kp6, match);
            yield return InputSource.ForKeyAxis2D(Key.Slash, Key.Minus, Key.Bracketleft, Key.Bracketright, match);
        }
        foreach (MouseButton button in Enum.GetValues<MouseButton>()) yield return InputSource.ForMouseButton(button);
        yield return InputSource.ForMouseButton((MouseButton)12);
        yield return InputSource.ForMouseMotion();
        yield return InputSource.ForMouseScreenMotion();
        yield return InputSource.ForMousePosition();
        yield return InputSource.ForMouseWheel();
        foreach (int device in Devices)
        {
            foreach (JoyButton button in Enum.GetValues<JoyButton>())
                if (InputSource.IsNamedJoyButton(button)) yield return InputSource.ForJoyButton(button, device);
            foreach (int raw in new[] { 0, 1, 12, 21, 127, 300 }) yield return InputSource.ForJoyButtonIndex(raw, device);
            foreach (JoyAxisRange range in Enum.GetValues<JoyAxisRange>())
            {
                foreach (JoyAxis axis in Enum.GetValues<JoyAxis>())
                    if (InputSource.IsNamedJoyAxis(axis)) yield return InputSource.ForJoyAxis(axis, device, range);
                foreach (int raw in new[] { 0, 5, 6, 9, 10, 64 }) yield return InputSource.ForJoyAxisIndex(raw, device, range);
            }
            foreach (JoyStickSide side in Enum.GetValues<JoyStickSide>()) yield return InputSource.ForJoyStick(side, device);
            foreach (MotionSensor sensor in Enum.GetValues<MotionSensor>()) yield return InputSource.ForMotion(sensor, device);
            foreach (TouchpadChannel channel in Enum.GetValues<TouchpadChannel>())
                foreach (int touchpad in new[] { 0, 1, 3, 10 })
                    yield return InputSource.ForJoyTouchpad(channel, device, touchpad);
            foreach (TouchChannel channel in Enum.GetValues<TouchChannel>()) yield return InputSource.ForTouch(channel, device);
            yield return InputSource.ForDeviceControl("wheel", "steering", device);
            yield return InputSource.ForDeviceControl("xr", "left_hand/trigger", device);
            yield return InputSource.ForDeviceControl("ps5", "trigger", device);
            yield return InputSource.ForDeviceControl("my_dev2", "axis", device);
            yield return InputSource.ForDeviceControl("midi", "ch10/note/38", device);
            yield return InputSource.Pose("xr", "aim", device);
            yield return InputSource.Ray("xr", "aim", device);
        }
        foreach (MotionSensor sensor in Enum.GetValues<MotionSensor>()) yield return InputSource.ForMotion(sensor);
        foreach (PenChannel channel in Enum.GetValues<PenChannel>()) yield return InputSource.ForPen(channel);
        foreach (GestureChannel channel in Enum.GetValues<GestureChannel>()) yield return InputSource.ForGesture(channel);
        foreach (var name in Names)
        {
            yield return InputSource.ForInputMapAction(name);
            yield return InputSource.ForVirtual(name);
            yield return InputSource.ForDeviceControl(name, name);
            yield return InputSource.ForDeviceControl(name, name, 7);
        }
    }

    // A copy of a source on another device: every part of it that has a device index.
    private static InputSource OnDevice(InputSource source, int device)
    {
        var copy = (InputSource)source.Duplicate(true);
        void Set(InputSource s)
        {
            if (s == null) return;
            switch (s.Kind)
            {
                case SourceKind.JoyButton or SourceKind.JoyAxis or SourceKind.JoyStick or SourceKind.JoyTouchpad or SourceKind.DeviceControl:
                    s.Device = device;
                    break;
                case SourceKind.Motion when !s.MotionOfHandheld:
                    s.Device = device;
                    break;
                case SourceKind.Touch:
                    s.TouchIndex = device;
                    break;
                case SourceKind.Composite:
                    foreach (var part in s.Parts) Set(part);
                    break;
            }
        }
        Set(copy);
        return copy;
    }

    [Fact]
    public void EveryPlainSource_RoundTrips()
    {
        int count = 0;
        foreach (var source in EveryPlainSource()) { AssertRoundTrips(source); count++; }
        count.Should().BeGreaterThan(1500);
    }

    [Fact]
    public void EveryCatalogControl_RoundTrips_OnEveryDeviceIndex()
    {
        foreach (var entry in InputControlCatalog.Entries)
        {
            var source = entry.CreateSource();
            InputSourcePath.Format(source).Should().Be(entry.Path, "catalog paths are canonical");
            foreach (int device in Devices) AssertRoundTrips(OnDevice(source, device));
        }
    }

    [Fact]
    public void EveryCompositeMode_WithEveryPartCount_AndNesting_RoundTrips()
    {
        // Parts drawn from every kind, with names holding delimiters, on devices.
        var pool = new List<InputSource>
        {
            InputSource.ForKey(Key.Shift, KeyLocation.Left, KeyMatch.Label), InputSource.ForKeyAxis1D(Key.D, Key.A, KeyMatch.Logical),
            InputSource.ForJoyAxis(JoyAxis.LeftX, 2, JoyAxisRange.Positive), InputSource.ForJoyAxisIndex(7, 1, JoyAxisRange.Negative),
            InputSource.ForJoyButton(JoyButton.LeftStick, 3), InputSource.ForJoyStick(JoyStickSide.Right), InputSource.ForTouch(TouchChannel.Position, 4),
            InputSource.ForVirtual("a | b + c"), InputSource.ForInputMapAction("x,(y)"), InputSource.ForDeviceControl("ps5", "l2+", 0),
            InputSource.ForDeviceControl("A b", "aim/position"), InputSource.ForMousePosition(), InputSource.Nothing(), null,
        };
        int p = 0;
        InputSource Next() { var part = pool[p++ % pool.Count]; return part == null ? null : (InputSource)part.Duplicate(true); }
        InputSource Make(CompositeMode mode, int count) => InputSource.Composite(mode, Enumerable.Range(0, count).Select(_ => Next()).ToArray());

        var all = new List<InputSource>();
        foreach (CompositeMode mode in Enum.GetValues<CompositeMode>())
        {
            var (min, max) = InputSourcePath.PartCounts(mode).Value;
            for (int count = min; count <= Math.Min(max, 9); count++) all.Add(Make(mode, count));
        }
        // Nesting: each mode inside each other mode, then deep chains down to the depth players read.
        var singles = all.ToList();
        foreach (var outer in Enum.GetValues<CompositeMode>())
            foreach (var inner in singles)
            {
                var (min, _) = InputSourcePath.PartCounts(outer).Value;
                int count = Math.Max(min, 2);
                if (outer == CompositeMode.Ray) count = 2;
                var parts = Enumerable.Range(0, count).Select(i => i == count - 1 || i == 0 ? (InputSource)inner.Duplicate(true) : Next()).ToArray();
                all.Add(InputSource.Composite(outer, parts));
            }
        foreach (var mode in Enum.GetValues<CompositeMode>())
        {
            var deep = InputSource.ForVirtual("leaf (deep)");
            for (int level = 0; level < InputSource.MaxCompositeDepth; level++)
            {
                var (min, _) = InputSourcePath.PartCounts(mode).Value;
                var parts = Enumerable.Range(0, Math.Max(min, 2)).Select(i => i == 0 ? deep : Next()).ToArray();
                if (mode == CompositeMode.Ray) parts = parts.Take(2).ToArray();
                if (mode is CompositeMode.Pose or CompositeMode.Pose2D) parts = parts.Take(Math.Min(parts.Length, 4)).ToArray();
                deep = InputSource.Composite(mode, parts);
            }
            deep.CompositeDepth.Should().Be(InputSource.MaxCompositeDepth);
            all.Add(deep);
        }
        foreach (var source in all)
        {
            AssertRoundTrips(source);
            foreach (int device in new[] { SourceKey.AnyDevice, 0, 6 }) AssertRoundTrips(OnDevice(source, device));
        }
        all.Count.Should().BeGreaterThan(150);
    }

    [Fact]
    public void ACompositeDeeperThanPlayersRead_DoesNotParse()
    {
        string text = "key:a";
        for (int i = 0; i <= InputSource.MaxCompositeDepth; i++) text = $"anyof({text})";
        InputSourcePath.ParseOrNull(text).Should().BeNull();
        InputSourcePath.ParseOrNull(new string('(', 10000) + "key:a" + new string(')', 10000)).Should().BeNull("a hostile path is refused, not a stack overflow");
    }

    [Theory]
    [InlineData("wasd")]
    [InlineData("arrows")]
    [InlineData("WASD")]
    [InlineData("pad:south")]
    [InlineData("pad:lb")]
    [InlineData("pad:r3")]
    [InlineData("pad:LT")]
    [InlineData("pad:axis0")]
    [InlineData("pad:button012")]
    [InlineData("pad:touchpad0/position")]
    [InlineData("KEY:Space")]
    [InlineData("key:left_control")]
    [InlineData("key:0x41")]
    [InlineData("mouse:button1")]
    [InlineData("skeleton(@xr[1]:hand)")]
    [InlineData("key:ctrl+key:s")]
    [InlineData("key:ctrl +key:s")]
    [InlineData("key:ctrl+ key:s")]
    [InlineData("pad:lt++key:a")]
    [InlineData("pad:left_x+ + key:a")]
    [InlineData("pad:left_x+|pad:left_x-")]
    [InlineData("axis1d(pad:left_x-,pad:left_x+)")]
    [InlineData("(key:a)")]
    [InlineData("((key:a | key:b))")]
    [InlineData("  key:a  |  ( key:b + key:c )  ")]
    [InlineData("pose( @xr : aim/* )")]
    [InlineData("pose(@xr:aim/position, @xr:aim/orientation, @xr:aim/linear_velocity, @xr:aim/angular_velocity)")]
    [InlineData("virtual:\"plain\"")]
    [InlineData("axis2d(key:w, none, key:a, key:d)")]
    public void EverySpelling_FormatsToAFixedPoint(string text) => AssertStable(text);

    [Fact]
    public void Spellings_ReadAsTheirCanonicalForm()
    {
        InputSourcePath.Format(InputSourcePath.Parse("key:ctrl+key:s")).Should().Be("key:ctrl + key:s");
        InputSourcePath.Format(InputSourcePath.Parse("pad:lt++key:a")).Should().Be("pad:trigger_left+ + key:a");
        InputSourcePath.Format(InputSourcePath.Parse("((key:a | key:b))")).Should().Be("key:a | key:b");
        InputSourcePath.Format(InputSourcePath.Parse("pose(@xr:aim/position, @xr:aim/orientation, @xr:aim/linear_velocity, @xr:aim/angular_velocity)"))
            .Should().Be("pose(@xr:aim/*)");
        InputSourcePath.Format(InputSourcePath.Parse("virtual:\"plain\"")).Should().Be("virtual:plain");
    }

    [Fact]
    public void RetypingAPath_KeepsTheSettingsAPathDoesNotSpellOut()
    {
        var contact = InputSource.ForTouch(TouchChannel.Contact);
        contact.ContactSelection = ContactSelection.Latest;
        contact.ReleaseVelocityWindow = 0.3f;
        var retyped = BindingEditing.KeepSettings(InputSourcePath.Parse(InputSourcePath.Format(contact)), contact);
        InputSourceJson.SameInput(retyped, contact).Should().BeTrue("the contact's selection and release window are kept");

        var pose = InputSource.Pose(InputSource.ForDeviceControl("ctl", "aim/position", 0), InputSource.ForDeviceControl("ctl", "aim/orientation", 1));
        pose.AllowMixedDevices = true;
        retyped = BindingEditing.KeepSettings(InputSourcePath.Parse(InputSourcePath.Format(pose)), pose);
        InputSourceJson.SameInput(retyped, pose).Should().BeTrue("Allow Mixed Devices is kept");

        var axis = InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D, KeyMatch.Label);
        axis.Opposing = OpposingInputs.LastWins;
        axis.OpposingVertical = OpposingInputs.NegativeWins;
        retyped = BindingEditing.KeepSettings(InputSourcePath.Parse(InputSourcePath.Format(axis)), axis);
        InputSourceJson.SameInput(retyped, axis).Should().BeTrue("the opposing rules are kept");
    }

    // ------------------------------------------------------------------
    //  Every path the repository writes
    // ------------------------------------------------------------------

    private static string RepoRoot => Path.GetFullPath(Path.Combine(Api.PublicApiTests.SnapshotDirectory, "..", ".."));

    // A path, as written in docs, scripts, scenes and comments: a device word (with or without an index) and a colon, a
    // backend control, or a composite word and a parenthesis. Old spellings (pad2:, touch1:) are caught too.
    private static readonly Regex PathStart = new(
        @"^(?:(?:key|keycode|keylabel|keys|keycodes|keylabels|mouse|pad|device|touch|pen|gesture|inputmap|virtual)\d*(?:\[\d*\])?:|@(?:[\w.\-/]+|""[^""]*"")(?:\[\d*\])?:|(?:axis[1-4]d|pose|pose2d|ray|skeleton|anyof|withmodifiers)\()",
        RegexOptions.Compiled);

    private static IEnumerable<(string File, string Text)> PathsInRepository()
    {
        string root = RepoRoot;
        IEnumerable<string> Files(string dir, params string[] patterns)
            => Directory.Exists(Path.Combine(root, dir))
                ? patterns.SelectMany(p => Directory.EnumerateFiles(Path.Combine(root, dir), p, SearchOption.AllDirectories))
                    .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}.godot{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                : Enumerable.Empty<string>();

        // Code spans of the docs, READMEs and other pages (not the changelog: it quotes old spellings).
        var markdown = Files("docs", "*.md").Concat(Files("samples", "*.md")).Concat(Files("addons", "*.md"))
            .Concat(Directory.EnumerateFiles(root, "*.md").Where(f => !f.EndsWith("CHANGELOG.md")));
        foreach (var file in markdown)
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"`([^`\n]+)`"))
                yield return (file, m.Groups[1].Value.Replace("\\|", "|"));
        // Strings of scenes, resources and scripts (demo, samples, the plugin's own GDScript).
        foreach (var file in Files("addons", "*.tres", "*.tscn", "*.gd").Concat(Files("samples", "*.tres", "*.tscn", "*.gd", "*.cs")).Concat(Files(".github", "*.tscn", "*.gd")))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), "\"((?:[^\"\\\\\\n]|\\\\.)*)\""))
                yield return (file, m.Groups[1].Value.Replace("\\\"", "\""));
        // The plugin's C#: string literals and <c>…</c> spans of its comments.
        // InputSourcePath itself writes paths in pieces.
        foreach (var file in Files("addons", "*.cs").Where(f => !f.EndsWith("InputSourcePath.cs")))
        {
            string text = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(text, "(?<![\\w$@])\"((?:[^\"\\\\\\n]|\\\\.)*)\""))
                yield return (file, Regex.Unescape(m.Groups[1].Value));
            foreach (Match m in Regex.Matches(text, "<c>(.*?)</c>"))
                yield return (file, System.Net.WebUtility.HtmlDecode(m.Groups[1].Value));
        }
    }

    [Fact]
    public void EveryPathWrittenInTheRepository_Parses()
    {
        var failures = new List<string>();
        int checkedPaths = 0;
        foreach (var (file, raw) in PathsInRepository().SelectMany(p => p.Text.Split(" · ").Select(t => (p.File, t))))
        {
            string text = raw.Trim();
            if (!PathStart.IsMatch(text)) continue;
            // Placeholders and fragments: "pose(…)", "@<type>:<control>", "pad:" alone, an interpolation hole.
            if (text.Contains('…') || text.Contains("...") || text.Contains('<') || text.Contains('{') || text.EndsWith(':') || text.Contains("{0}")) continue;
            checkedPaths++;
            if (InputSourcePath.ParseOrNull(text) == null)
                failures.Add($"{Path.GetRelativePath(RepoRoot, file)}: {text}");
        }
        if (failures.Count > 0)
            throw new Xunit.Sdk.XunitException("Every source path the repository writes must parse (old spellings such as pad2:a are pad[2]:a now):\n" + string.Join("\n", failures));
        checkedPaths.Should().BeGreaterThan(200);
    }

    [Fact]
    public void EverySourceInTheRepositorysResources_IsAnInput_AndRoundTrips()
    {
        int sources = 0;
        var seen = new HashSet<ulong>();
        void Walk(GodotObject node)
        {
            if (node == null || !seen.Add(node.GetInstanceId())) return;
            if (node is InputSource source) { AssertRoundTrips(source); sources++; }
            foreach (var property in node.GetPropertyList())
            {
                if ((property["usage"].AsInt64() & (long)PropertyUsageFlags.Storage) == 0) continue;
                var value = node.Get(property["name"].AsStringName());
                if (value.VariantType == Variant.Type.Object && value.AsGodotObject() is Resource child) Walk(child);
                else if (value.VariantType == Variant.Type.Array)
                    foreach (var item in value.AsGodotArray())
                        if (item.VariantType == Variant.Type.Object && item.AsGodotObject() is Resource element) Walk(element);
            }
        }
        foreach (var file in Directory.EnumerateFiles(RepoRoot, "*.tres", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(RepoRoot, file).Replace(Path.DirectorySeparatorChar, '/');
            if (relative.StartsWith(".godot/") || relative.Contains("/bin/") || relative.Contains("/obj/")) continue;
            var resource = ResourceLoader.Load("res://" + relative, null, ResourceLoader.CacheMode.IgnoreDeep);
            resource.Should().NotBeNull($"{relative} loads");
            Walk(resource);
        }
        sources.Should().BeGreaterThan(20, "the demo and the samples bind inputs");
    }

    [Fact]
    public void BuiltInDeviceLayouts_WriteCanonicalPaths()
    {
        foreach (var layout in new[]
                 {
                     InputDeviceLayout.Gamepad((ControllerFeatures)~0, JoypadStyle.PlayStation), InputDeviceLayout.Gamepad(),
                     InputDeviceLayout.KeyboardMouse, InputDeviceLayout.Touch, InputDeviceLayout.Pen,
                 })
            foreach (var control in layout.Controls)
                InputSourcePath.Format(control.CreateSource()).Should().Be(control.Path, $"{control.Name} of {layout}");
    }

    [Fact]
    public void AnIndexBelowAny_StaysInvalid_InItsText()
    {
        // -1 is any device and has no index; 0 and up are written; anything below -1 is invalid and is written as it is,
        // so its text does not parse (it never turns into an any-device source).
        var sources = new[]
        {
            InputSource.ForJoyButton(JoyButton.A, -2), InputSource.ForJoyAxis(JoyAxis.LeftX, -3, JoyAxisRange.Positive),
            InputSource.ForJoyButtonIndex(12, -2), InputSource.ForJoyStick(JoyStickSide.Left, -2),
            InputSource.ForJoyTouchpad(TouchpadChannel.Position, -2), InputSource.ForMotion(MotionSensor.Gyroscope, -2),
            InputSource.ForTouch(TouchChannel.Drag, -2), InputSource.ForDeviceControl("xr", "trigger", -2),
            InputSource.Pose("xr", "aim", -2), InputSource.Composite(CompositeMode.AnyOf, InputSource.ForKey(Key.A), InputSource.ForJoyButton(JoyButton.B, -2)),
        };
        foreach (var source in sources)
        {
            InputSource.WhyInvalid(source).Should().NotBeNull();
            string text = InputSourcePath.Format(source);
            text.Should().Contain("[-", "the invalid index is written");
            InputSourcePath.ParseOrNull(text).Should().BeNull($"'{text}' names no input");
            FluentActions.Invoking(() => InputSourcePath.Parse(text)).Should().Throw<FormatException>();
        }
        InputSourcePath.Format(InputSource.ForJoyButton(JoyButton.A, SourceKey.AnyDevice)).Should().Be("pad:a");
        InputSourcePath.Format(InputSource.ForJoyButton(JoyButton.A, 0)).Should().Be("pad[0]:a");
        InputSourcePath.Format(InputSource.ForTouch(TouchChannel.Drag, -2)).Should().Be("touch[-2]:drag");
    }
}
