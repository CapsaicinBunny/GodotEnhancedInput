using System;
using System.Collections.Generic;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// SRC-2, SRC-3 (stage 2): the text path of every source kind and every enum value round-trips through parse and
/// format with the fields it names, aliases and spellings parse to the same source, composites split at the right
/// operators, malformed paths are refused with a <see cref="FormatException"/> (null from TryParse), and
/// <see cref="InputSource.Overlaps(InputSource)"/> follows devices and half axes.
/// </summary>
[Collection("Godot")]
public class InputSourcePathCoverageTests
{
    private static InputSource RoundTrip(InputSource source) => InputSourcePath.Parse(InputSourcePath.Format(source));

    // Sentinel values of Godot's enums (Invalid, SdlMax, Max) are not inputs: their names are shared between JoyAxis and
    // JoyButton, so "pad:max" names the axis.
    private static bool IsSentinel<T>(T value) where T : struct, Enum => value.ToString() is "Invalid" or "SdlMax" or "Max";

    // ------------------------------------------------------------------
    //  Every enum value of every kind
    // ------------------------------------------------------------------

    [Fact]
    public void EveryKey_RoundTrips_InEachMatchMode()
    {
        foreach (Key key in Enum.GetValues<Key>())
            foreach (KeyMatch match in Enum.GetValues<KeyMatch>())
            {
                var back = RoundTrip(InputSource.ForKey(key, match));
                back.Kind.Should().Be(SourceKind.Key);
                back.Key.Should().Be(key, $"{InputSourcePath.Format(InputSource.ForKey(key, match))} names {key}");
                back.KeyMatch.Should().Be(match);
                back.KeySide.Should().Be(KeyLocation.Unspecified);
            }
    }

    [Fact]
    public void EverySidedModifier_RoundTrips_OnEachSide()
    {
        foreach (var key in new[] { Key.Shift, Key.Ctrl, Key.Alt, Key.Meta })
            foreach (var side in new[] { KeyLocation.Left, KeyLocation.Right })
                foreach (KeyMatch match in Enum.GetValues<KeyMatch>())
                {
                    var back = RoundTrip(InputSource.ForKey(key, side, match));
                    (back.Key, back.KeySide, back.KeyMatch).Should().Be((key, side, match));
                }
    }

    [Fact]
    public void EveryMouseButton_JoyButton_AndJoyAxisHalf_RoundTrips()
    {
        foreach (MouseButton button in Enum.GetValues<MouseButton>())
            RoundTrip(InputSource.ForMouseButton(button)).MouseButton.Should().Be(button);

        foreach (JoyButton button in Enum.GetValues<JoyButton>())
        {
            if (IsSentinel(button)) continue;
            var back = RoundTrip(InputSource.ForJoyButton(button, 3));
            (back.Kind, back.JoyButton, back.Device, back.RawIndex).Should().Be((SourceKind.JoyButton, button, 3, -1));
        }

        foreach (JoyAxis axis in Enum.GetValues<JoyAxis>())
        {
            if (IsSentinel(axis)) continue;
            foreach (JoyAxisRange range in Enum.GetValues<JoyAxisRange>())
            {
                var back = RoundTrip(InputSource.ForJoyAxis(axis, SourceKey.AnyDevice, range));
                (back.Kind, back.JoyAxis, back.AxisRange, back.Device).Should().Be((SourceKind.JoyAxis, axis, range, SourceKey.AnyDevice));
            }
        }
    }

    [Fact]
    public void EveryChannel_OfTouchPenGestureMotionAndTouchpad_RoundTrips()
    {
        foreach (TouchChannel channel in Enum.GetValues<TouchChannel>())
        {
            (RoundTrip(InputSource.ForTouch(channel)).TouchChannel, RoundTrip(InputSource.ForTouch(channel)).TouchIndex).Should().Be((channel, SourceKey.AnyDevice));
            (RoundTrip(InputSource.ForTouch(channel, 2)).TouchChannel, RoundTrip(InputSource.ForTouch(channel, 2)).TouchIndex).Should().Be((channel, 2));
        }
        foreach (PenChannel channel in Enum.GetValues<PenChannel>())
            RoundTrip(InputSource.ForPen(channel)).PenChannel.Should().Be(channel);
        foreach (GestureChannel channel in Enum.GetValues<GestureChannel>())
            RoundTrip(InputSource.ForGesture(channel)).GestureChannel.Should().Be(channel);
        foreach (MotionSensor sensor in Enum.GetValues<MotionSensor>())
        {
            var handheld = RoundTrip(InputSource.ForMotion(sensor));
            (handheld.MotionSensor, handheld.MotionOfHandheld).Should().Be((sensor, true));
            var pad = RoundTrip(InputSource.ForMotion(sensor, 1));
            (pad.MotionSensor, pad.MotionOfHandheld, pad.Device).Should().Be((sensor, false, 1));
            var anyPad = RoundTrip(InputSource.ForMotion(sensor, SourceKey.AnyDevice));
            (anyPad.MotionOfHandheld, anyPad.Device).Should().Be((false, SourceKey.AnyDevice), "pad:<sensor> is any pad's, not the handheld's");
        }
        foreach (TouchpadChannel channel in Enum.GetValues<TouchpadChannel>())
            foreach (var (device, touchpad) in new[] { (SourceKey.AnyDevice, 0), (1, 2) })
            {
                var back = RoundTrip(InputSource.ForJoyTouchpad(channel, device, touchpad));
                (back.Kind, back.TouchpadChannel, back.Device, back.TouchpadIndex).Should().Be((SourceKind.JoyTouchpad, channel, device, touchpad));
            }
    }

    // ------------------------------------------------------------------
    //  Each path form: what it parses to, and its canonical spelling
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("key:space", "key:space")]
    [InlineData("KEY:SPACE", "key:space")]
    [InlineData("  key:a  ", "key:a")]
    [InlineData("key:left", "key:left")]                     // the arrow key, not a side
    [InlineData("key:leftshift", "key:left_shift")]
    [InlineData("key:left_control", "key:left_ctrl")]
    [InlineData("keycode:right_alt", "keycode:right_alt")]
    [InlineData("keylabel:a", "keylabel:a")]
    [InlineData("wasd", "keys:w/s/a/d")]
    [InlineData("WASD", "keys:w/s/a/d")]
    [InlineData("arrows", "keys:up/down/left/right")]
    [InlineData("keys:a/d", "keys:a/d")]
    [InlineData("mouse:wheel_up", "mouse:wheel_up")]
    [InlineData("mouse:screen_motion", "mouse:screen_motion")]
    [InlineData("mouse:Position", "mouse:position")]
    [InlineData("pad:south", "pad:a")]
    [InlineData("pad:east", "pad:b")]
    [InlineData("pad:west", "pad:x")]
    [InlineData("pad:north", "pad:y")]
    [InlineData("pad:lb", "pad:left_shoulder")]
    [InlineData("pad:rb", "pad:right_shoulder")]
    [InlineData("pad:l3", "pad:left_stick_press")]
    [InlineData("pad:R3", "pad:right_stick_press")]
    [InlineData("pad:lt", "pad:trigger_left")]
    [InlineData("pad:rt+", "pad:trigger_right+")]
    [InlineData("pad:left_stick", "pad:left_stick")]
    [InlineData("pad:Right_Stick", "pad:right_stick")]
    [InlineData("pad2:axis7+", "pad2:axis7+")]
    [InlineData("pad:button12", "pad:button12")]
    [InlineData("pad:touchpad_2/fingers", "pad:touchpad2/fingers")]
    [InlineData("pad:touchpad0/position", "pad:touchpad/position")]
    [InlineData("device:gyroscope", "device:gyroscope")]
    [InlineData("device2:gyroscope", "device:gyroscope")]   // the handheld has no index
    [InlineData("pad:gyroscope", "pad:gyroscope")]
    [InlineData("touch1:drag", "touch1:drag")]
    [InlineData("inputmap:jump", "inputmap:jump")]
    [InlineData("virtual:touch_move", "virtual:touch_move")]
    [InlineData("@wheel:steering", "@wheel:steering")]
    [InlineData("@xr1:trigger", "@xr1:trigger")]
    [InlineData("@XR:aim", "@xr:aim")]                       // the device type is lower case
    [InlineData("none", "none")]
    [InlineData("NONE", "none")]
    public void APath_ParsesTo_ItsCanonicalForm(string path, string canonical)
    {
        var source = InputSourcePath.Parse(path);
        InputSourcePath.Format(source).Should().Be(canonical);
        InputSourcePath.Format(InputSourcePath.Parse(canonical)).Should().Be(canonical, "the canonical form is a fixed point");
    }

    [Fact]
    public void Paths_SetExactlyTheFieldsTheyName()
    {
        var axis1d = InputSourcePath.Parse("keys:a/d");
        (axis1d.Kind, axis1d.NegativeKey, axis1d.PositiveKey).Should().Be((SourceKind.KeyAxis1D, Key.A, Key.D), "keys:negative/positive");

        var axis2d = InputSourcePath.Parse("keys:i/k/j/l");
        (axis2d.UpKey, axis2d.DownKey, axis2d.NegativeKey, axis2d.PositiveKey).Should().Be((Key.I, Key.K, Key.J, Key.L), "keys:up/down/left/right");

        var raw = InputSourcePath.Parse("pad2:axis7-");
        (raw.Kind, raw.RawIndex, raw.Device, raw.AxisRange, raw.EffectiveJoyAxis).Should().Be((SourceKind.JoyAxis, 7, 2, JoyAxisRange.Negative, (JoyAxis)7));

        var button = InputSourcePath.Parse("pad:button12");
        (button.Kind, button.RawIndex, button.Device, button.EffectiveJoyButton).Should().Be((SourceKind.JoyButton, 12, SourceKey.AnyDevice, (JoyButton)12));

        var stick = InputSourcePath.Parse("pad1:right_stick");
        (stick.Kind, stick.JoyStick, stick.Device).Should().Be((SourceKind.JoyStick, JoyStickSide.Right, 1));

        var stickPress = InputSourcePath.Parse("pad:left_stick_press");
        (stickPress.Kind, stickPress.JoyButton).Should().Be((SourceKind.JoyButton, JoyButton.LeftStick), "the stick pressed in is a button");

        var side = InputSourcePath.Parse("keycode:right_ctrl");
        (side.Key, side.KeySide, side.KeyMatch).Should().Be((Key.Ctrl, KeyLocation.Right, KeyMatch.Logical));

        var either = InputSourcePath.Parse("key:shift");
        (either.Key, either.KeySide).Should().Be((Key.Shift, KeyLocation.Unspecified), "no side: either side");

        var control = InputSourcePath.Parse("@glove3:left_hand/trigger");
        (control.Kind, control.DeviceType, control.Device, control.ControlName).Should().Be((SourceKind.DeviceControl, "glove", 3, "left_hand/trigger"));

        var inputMap = InputSourcePath.Parse("inputmap: move left ");
        (inputMap.Kind, inputMap.InputMapAction).Should().Be((SourceKind.InputMapAction, "move left"), "the control is trimmed, inner spaces kept");

        var virtualControl = InputSourcePath.Parse("virtual:Stick_L");
        virtualControl.VirtualName.Should().Be("Stick_L", "virtual names keep their case");

        var touchpad = InputSourcePath.Parse("pad0:touchpad1/second_position");
        (touchpad.Kind, touchpad.Device, touchpad.TouchpadIndex, touchpad.TouchpadChannel).Should().Be((SourceKind.JoyTouchpad, 0, 1, TouchpadChannel.SecondPosition));
    }

    // ------------------------------------------------------------------
    //  Composites
    // ------------------------------------------------------------------

    [Fact]
    public void HeldModifiers_AndTheStrongestOfSeveral_SplitAtSpacedOperators()
    {
        var save = InputSourcePath.Parse("key:ctrl + key:shift + key:s");
        save.CompositeMode.Should().Be(CompositeMode.WithModifiers);
        save.Parts.Should().HaveCount(3);
        save.Parts[2].Key.Should().Be(Key.S, "the value comes last");

        var any = InputSourcePath.Parse("mouse:left | pad:rt | key:space");
        any.CompositeMode.Should().Be(CompositeMode.AnyOf);
        any.Parts.Should().HaveCount(3);
        any.Parts[1].JoyAxis.Should().Be(JoyAxis.TriggerRight);

        var half = InputSourcePath.Parse("pad:left_x+");
        (half.Kind, half.AxisRange).Should().Be((SourceKind.JoyAxis, JoyAxisRange.Positive), "a trailing '+' is a half axis, not a composite");

        var modifiedHalf = InputSourcePath.Parse("key:shift + pad:left_x+");
        modifiedHalf.CompositeMode.Should().Be(CompositeMode.WithModifiers);
        modifiedHalf.Parts[1].AxisRange.Should().Be(JoyAxisRange.Positive);
    }

    [Fact]
    public void AnyOf_BindsLooserThanHeldModifiers()
    {
        var source = InputSourcePath.Parse("key:a | key:ctrl + key:b");
        source.CompositeMode.Should().Be(CompositeMode.AnyOf);
        source.Parts[0].Key.Should().Be(Key.A);
        source.Parts[1].CompositeMode.Should().Be(CompositeMode.WithModifiers, "'+' groups before '|'");
        InputSourcePath.Format(source).Should().Be("key:a | key:ctrl + key:b");
    }

    [Fact]
    public void AxisComposites_TakeAnyPart_IncludingCompositesAndUnsetParts()
    {
        var axis = InputSourcePath.Parse("axis1d(key:a | key:left, pad:rt)");
        axis.CompositeMode.Should().Be(CompositeMode.Axis1D);
        axis.Parts[0].CompositeMode.Should().Be(CompositeMode.AnyOf, "a comma inside the parentheses separates parts; '|' inside a part is its own");
        InputSourcePath.Format(axis).Should().Be("axis1d(key:a | key:left, pad:trigger_right)");

        var unset = InputSourcePath.Parse("axis2d(key:w, none, key:a, key:d)");
        unset.Parts[1].Kind.Should().Be(SourceKind.None);

        var nested = InputSourcePath.Parse("axis2d(axis1d(key:a, key:b), none, none, none)");
        nested.Parts[0].CompositeMode.Should().Be(CompositeMode.Axis1D, "commas nested in parentheses stay with their composite");
        nested.CompositeDepth.Should().Be(2);
    }

    [Fact]
    public void SampleComposites_OfOneBackendControl_ExpandToItsParts()
    {
        var pose = InputSourcePath.Parse("pose(@xr1:aim)");
        pose.CompositeMode.Should().Be(CompositeMode.Pose);
        pose.Parts.Should().OnlyContain(p => p.Kind == SourceKind.DeviceControl && p.DeviceType == "xr" && p.Device == 1);
        InputSourcePath.Format(pose).Should().StartWith("pose(@xr1:aim/position, @xr1:aim/orientation");

        var ray = InputSourcePath.Parse("ray(virtual:o, virtual:d)");
        (ray.CompositeMode, ray.Parts.Count).Should().Be((CompositeMode.Ray, 2));

        var pose2d = InputSourcePath.Parse("pose2d(virtual:p)");
        (pose2d.CompositeMode, pose2d.Parts.Count).Should().Be((CompositeMode.Pose2D, 1), "a 2D pose of one part stays a composite of that part");

        var skeleton = InputSourcePath.Parse("skeleton(@xr1:hand)");
        (skeleton.Kind, skeleton.DeviceType, skeleton.Device, skeleton.ControlName).Should().Be((SourceKind.DeviceControl, "xr", 1, "hand"), "a skeleton is its backend control");
    }

    // ------------------------------------------------------------------
    //  Malformed paths
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("", "empty")]
    [InlineData("   ", "empty")]
    [InlineData("banana", "not a source path")]
    [InlineData(":a", "not a source path")]
    [InlineData("(key:a)", "unknown device")]
    [InlineData("key:", "has no control")]
    [InlineData("inputmap:", "has no control")]
    [InlineData("joystick:a", "unknown device 'joystick'")]
    [InlineData("key:not_a_key", "unknown Key")]
    [InlineData("mouse:nope", "unknown MouseButton")]
    [InlineData("pad:nope", "unknown pad control")]
    [InlineData("pad:button", "unknown pad control")]
    [InlineData("pad:/position", "unknown pad control")]
    [InlineData("pad:stick/position", "unknown pad control")]
    [InlineData("pad:touchpadx/position", "unknown touchpad")]
    [InlineData("pad:touchpad/", "unknown TouchpadChannel")]
    [InlineData("touch:nope", "unknown TouchChannel")]
    [InlineData("pen:nope", "unknown PenChannel")]
    [InlineData("gesture:nope", "unknown GestureChannel")]
    [InlineData("device:nope", "unknown MotionSensor")]
    [InlineData("keys:a", "needs 2 or 4 keys")]
    [InlineData("keys:a/b/c", "needs 2 or 4 keys")]
    [InlineData("keys:a/nope", "unknown Key")]
    [InlineData("axis1d(key:a)", "needs 2 parts")]
    [InlineData("axis2d(key:a, key:b, key:c)", "needs 4 parts")]
    [InlineData("axis3d(key:a, key:d)", "needs 6 parts")]
    [InlineData("axis1d(key:a, key:b", "missing ')'")]
    [InlineData("pose()", "needs 1 to 4 parts")]
    [InlineData("pose(virtual:a, virtual:b, virtual:c, virtual:d, virtual:e)", "needs 1 to 4 parts")]
    [InlineData("ray(virtual:a, virtual:b, virtual:c)", "a ray has an origin and a direction")]
    [InlineData("pose(@xr:aim", "missing ')'")]
    [InlineData("skeleton(key:a)", "needs a backend control")]
    [InlineData("skeleton(@xr:hand", "missing ')'")]
    [InlineData("skeleton()", "not a source path")]
    [InlineData("key:a+key:b", "unknown Key")]   // '+' without spaces belongs to the control's name
    public void AMalformedPath_IsRefused_WithWhy(string path, string why)
    {
        var parse = () => InputSourcePath.Parse(path);
        parse.Should().Throw<FormatException>().Which.Message.Should().Contain(why);
        InputSourcePath.ParseOrNull(path).Should().BeNull();
    }

    [Fact]
    public void TryParse_OfNothing_IsNull_AndFormat_OfNothing_IsNone()
    {
        InputSourcePath.ParseOrNull(null).Should().BeNull();
        var parse = () => InputSourcePath.Parse(null);
        parse.Should().Throw<FormatException>().WithMessage("empty source path");
        InputSourcePath.Format(null).Should().Be("none");
        InputSourcePath.Format(InputSource.Nothing()).Should().Be("none");
    }

    [Fact]
    public void Format_OfACompositeHoldingItself_Stops()
    {
        var loop = InputSource.Composite(CompositeMode.AnyOf, InputSource.ForKey(Key.A));
        loop.Parts.Add(loop);
        var text = InputSourcePath.Format(loop);
        text.Should().StartWith("key:a | ").And.EndWith("none", "the walk stops at the depth limit and writes the rest as none");
        InputSourcePath.Format(InputSource.ForKey(Key.B)).Should().Be("key:b", "the depth counter is back to zero after the cut walk");
    }

    [Fact]
    public void EveryBuiltInLayoutControl_HasItsPathInCanonicalForm_AndIsFoundByAnySpelling()
    {
        var layouts = new List<InputDeviceLayout> { InputDeviceLayout.KeyboardMouse, InputDeviceLayout.Touch, InputDeviceLayout.Pen };
        foreach (JoypadStyle style in Enum.GetValues<JoypadStyle>())
            layouts.Add(InputDeviceLayout.Gamepad((ControllerFeatures)~0, style));
        var wrong = new List<string>();
        foreach (var layout in layouts)
            foreach (var control in layout.Controls)
            {
                string canonical = InputSourcePath.Format(control.CreateSource());
                if (canonical != control.Path) wrong.Add($"{layout.Name}: {control.Path} (written {canonical})");
            }
        wrong.Should().BeEmpty("a layout's paths are compared with formatted sources (DeviceVisualizer, tools)");

        var pad = InputDeviceLayout.Gamepad(ControllerFeatures.BackButtons);
        pad.FindControl(InputSourcePath.Format(InputSource.ForJoyButton(JoyButton.Paddle1))).Should().NotBeNull("the visualizer looks paddles up as pad:paddle1");
        pad.FindControl("pad:lt").Should().BeSameAs(pad.FindControl("pad:trigger_left"), "an alias finds the control too");
        InputDeviceLayout.KeyboardMouse.FindControl("key:f_1").Should().BeSameAs(InputDeviceLayout.KeyboardMouse.FindControl("key:f1"));
        InputDeviceLayout.KeyboardMouse.FindControl("key:f1").Should().NotBeNull();
        pad.FindControl("not a path").Should().BeNull();
    }

    // ------------------------------------------------------------------
    //  Overlaps
    // ------------------------------------------------------------------

    [Fact]
    public void Overlaps_FollowsDevices_HalfAxes_AndComposites()
    {
        InputSource P(string path) => InputSourcePath.Parse(path);

        P("pad:left_x+").Overlaps(P("pad:left_x-")).Should().BeFalse("opposite halves of one axis");
        P("pad:left_x+").Overlaps(P("pad:left_x+")).Should().BeTrue();
        P("pad:left_x+").Overlaps(P("pad:left_x")).Should().BeTrue("the full axis contains both halves");
        P("pad:left_x-").Overlaps(P("pad:left_stick")).Should().BeTrue("the stick reads its X axis");
        P("pad1:a").Overlaps(P("pad2:a")).Should().BeFalse("different pads");
        P("pad1:a").Overlaps(P("pad:a")).Should().BeTrue("any pad includes pad 1");
        P("pad:a").Overlaps(P("pad:b")).Should().BeFalse();
        P("keys:a/d").Overlaps(P("key:d")).Should().BeTrue("a key axis reads both of its keys");
        P("key:ctrl + key:s").Overlaps(P("key:s")).Should().BeTrue("a composite reads all of its parts");
        P("key:a").Overlaps(P("keycode:a")).Should().BeFalse("physical and logical keys are different channels");
        P("mouse:left").Overlaps(null).Should().BeFalse();
        P("touch1:pressed").Overlaps(P("touch:pressed")).Should().BeTrue("any finger includes finger 1");
        P("touch1:pressed").Overlaps(P("touch2:pressed")).Should().BeFalse();
    }
}
