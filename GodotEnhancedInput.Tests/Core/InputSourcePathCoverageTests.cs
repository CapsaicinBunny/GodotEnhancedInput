using System;
using System.Collections.Generic;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// SRC-2, SRC-3 (stage 2): the text path of every source kind and every enum value round-trips through parse and
/// format with the fields it names, aliases, spellings, spacing and the undocumented lenient forms parse to their
/// canonical form (one table), composites split at the right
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
    [InlineData("pad[2]:axis7+", "pad[2]:axis7+")]
    [InlineData("pad:button12", "pad:button12")]
    [InlineData("pad:touchpad_2/fingers", "pad:touchpad2/fingers")]
    [InlineData("pad:touchpad0/position", "pad:touchpad/position")]
    [InlineData("device:gyroscope", "device:gyroscope")]
    [InlineData("pad:gyroscope", "pad:gyroscope")]
    [InlineData("touch[1]:drag", "touch[1]:drag")]
    [InlineData("inputmap:jump", "inputmap:jump")]
    [InlineData("virtual:touch_move", "virtual:touch_move")]
    [InlineData("@wheel:steering", "@wheel:steering")]
    [InlineData("@xr[1]:trigger", "@xr[1]:trigger")]
    [InlineData("@XR:aim", "@XR:aim")]                       // a device type keeps its case (matching is case-sensitive)
    [InlineData("(key:a)", "key:a")]                         // parentheses group
    [InlineData("key:a+key:b", "key:a + key:b")]             // '+' before a name joins two sources
    [InlineData("inputmap:\"jump\"", "inputmap:jump")]       // quotes only where a name needs them
    [InlineData("none", "none")]
    [InlineData("NONE", "none")]
    // Spacing and case (operators, commas, around the colon, inside names)
    [InlineData("key:ctrl   +   key:s", "key:ctrl + key:s")]
    [InlineData("key:ctrl\t+ key:s", "key:ctrl + key:s")]
    [InlineData("mouse:left|pad:a", "mouse:left | pad:a")]           // '|' needs no spaces
    [InlineData("mouse:left   |   pad:a", "mouse:left | pad:a")]
    [InlineData("axis1d( key:a ,key:b )", "axis1d(key:a, key:b)")]
    [InlineData("AXIS2D(key:w,key:s,key:a,key:d)", "axis2d(key:w, key:s, key:a, key:d)")]
    [InlineData("Pose( @XR1:aim )", "pose(@xr1:aim/position, @xr1:aim/orientation, @xr1:aim/linear_velocity, @xr1:aim/angular_velocity)")]
    [InlineData("pad:left_x+ + pad:left_y-", "pad:left_x+ + pad:left_y-")]
    [InlineData("pad:left_x+ | pad:left_x-", "pad:left_x+ | pad:left_x-")]
    [InlineData("key:shift + pad:axis3+", "key:shift + pad:axis3+")]
    [InlineData("axis1d(pad:lt+, pad:rt+)", "axis1d(pad:trigger_left+, pad:trigger_right+)")]
    [InlineData(" pad1 : a ", "pad1:a")]
    [InlineData("key:Key_1", "key:key1")]
    [InlineData("keycode:Left_Ctrl", "keycode:left_ctrl")]
    [InlineData("mouse:wheel up", "mouse:wheel_up")]                // spaces inside a name are dropped like underscores
    [InlineData("pad:left__shoulder", "pad:left_shoulder")]
    [InlineData("virtual:Case_Kept", "virtual:Case_Kept")]          // a virtual control's name is the game's: kept as written
    [InlineData("inputmap:ui_Accept", "inputmap:ui_Accept")]
    [InlineData("@wheel:Steering/Left", "@wheel:Steering/Left")]  // a control name too; only the device type is lower-cased
    // Lenient forms (undocumented, pinned as they are): an index or a half-axis sign where the kind has none is dropped
    [InlineData("key2:a", "key:a")]                 // a device index where the kind has none is dropped
    [InlineData("keys3:a/d", "keys:a/d")]
    [InlineData("mouse3:left", "mouse:left")]
    [InlineData("pen1:pressure", "pen:pressure")]
    [InlineData("gesture2:pinch", "gesture:pinch")]
    [InlineData("inputmap7:jump", "inputmap:jump")]
    [InlineData("virtual3:x", "virtual:x")]
    [InlineData("pad:a+", "pad:a")]                 // a half-axis sign where the control is no axis is dropped
    [InlineData("pad:left_stick-", "pad:left_stick")]
    [InlineData("pad:gyroscope+", "pad:gyroscope")]
    [InlineData("pad:button3+", "pad:button3")]
    [InlineData("pad:button+3", "pad:button3")]     // a sign on the number is read as one
    [InlineData("pad:left_x +", "pad:left_x+")]          // a spaced trailing '+' is still the half axis (an empty part is dropped)
    [InlineData("axis1d(key:a,,key:b)", "axis1d(key:a, key:b)")]   // an empty part is skipped
    [InlineData("skeleton(@xr:hand) + key:a", "@xr:hand + key:a")]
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

        var raw = InputSourcePath.Parse("pad[2]:axis7-");
        (raw.Kind, raw.RawIndex, raw.Device, raw.AxisRange, raw.EffectiveJoyAxis).Should().Be((SourceKind.JoyAxis, 7, 2, JoyAxisRange.Negative, (JoyAxis)7));

        var button = InputSourcePath.Parse("pad:button12");
        (button.Kind, button.RawIndex, button.Device, button.EffectiveJoyButton).Should().Be((SourceKind.JoyButton, 12, SourceKey.AnyDevice, (JoyButton)12));

        var stick = InputSourcePath.Parse("pad[1]:right_stick");
        (stick.Kind, stick.JoyStick, stick.Device).Should().Be((SourceKind.JoyStick, JoyStickSide.Right, 1));

        var stickPress = InputSourcePath.Parse("pad:left_stick_press");
        (stickPress.Kind, stickPress.JoyButton).Should().Be((SourceKind.JoyButton, JoyButton.LeftStick), "the stick pressed in is a button");

        var side = InputSourcePath.Parse("keycode:right_ctrl");
        (side.Key, side.KeySide, side.KeyMatch).Should().Be((Key.Ctrl, KeyLocation.Right, KeyMatch.Logical));

        var either = InputSourcePath.Parse("key:shift");
        (either.Key, either.KeySide).Should().Be((Key.Shift, KeyLocation.Unspecified), "no side: either side");

        var control = InputSourcePath.Parse("@glove[3]:left_hand/trigger");
        (control.Kind, control.DeviceType, control.Device, control.ControlName).Should().Be((SourceKind.DeviceControl, "glove", 3, "left_hand/trigger"));

        var inputMap = InputSourcePath.Parse("inputmap: \"move left\" ");
        (inputMap.Kind, inputMap.InputMapAction).Should().Be((SourceKind.InputMapAction, "move left"), "spaces around a path are skipped; a name with one inside is quoted");

        var virtualControl = InputSourcePath.Parse("virtual:Stick_L");
        virtualControl.VirtualName.Should().Be("Stick_L", "virtual names keep their case");

        var touchpad = InputSourcePath.Parse("pad[0]:touchpad1/second_position");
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
        var pose = InputSourcePath.Parse("pose(@xr[1]:aim/*)");
        pose.CompositeMode.Should().Be(CompositeMode.Pose);
        pose.Parts.Should().OnlyContain(p => p.Kind == SourceKind.DeviceControl && p.DeviceType == "xr" && p.Device == 1);
        InputSourcePath.Format(pose).Should().Be("pose(@xr[1]:aim/*)", "written back in its short form");

        var ray = InputSourcePath.Parse("ray(virtual:o, virtual:d)");
        (ray.CompositeMode, ray.Parts.Count).Should().Be((CompositeMode.Ray, 2));

        var pose2d = InputSourcePath.Parse("pose2d(virtual:p)");
        (pose2d.CompositeMode, pose2d.Parts.Count).Should().Be((CompositeMode.Pose2D, 1), "a 2D pose of one part stays a composite of that part");

        var skeleton = InputSourcePath.Parse("skeleton(@xr[1]:hand)");
        (skeleton.Kind, skeleton.DeviceType, skeleton.Device, skeleton.ControlName).Should().Be((SourceKind.DeviceControl, "xr", 1, "hand"), "a skeleton is its backend control");
    }

    // ------------------------------------------------------------------
    //  Malformed paths
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("", "empty")]
    [InlineData("   ", "empty")]
    [InlineData("banana", "not a source path")]
    [InlineData(":a", "expected a source")]
    [InlineData("(key:a", "expected ')'")]
    [InlineData("key:", "has no control")]
    [InlineData("inputmap:", "has no name")]
    [InlineData("pad2:a", "pad[2]:a")]
    [InlineData("device[2]:gyroscope", "takes no device index")]
    [InlineData("joystick:a", "unknown device 'joystick'")]
    [InlineData("key:not_a_key", "unknown key")]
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
    [InlineData("keys:a", "needs 2 keys")]
    [InlineData("keys:a/b/c", "needs 2 keys")]
    [InlineData("keys:a/nope", "unknown key")]
    [InlineData("axis1d(key:a)", "takes 2 parts")]
    [InlineData("axis2d(key:a, key:b, key:c)", "takes 4 parts")]
    [InlineData("axis3d(key:a, key:d)", "takes 6 parts")]
    [InlineData("axis1d(key:a, key:b", "expected ')'")]
    [InlineData("pose()", "takes 1 to 4 parts")]
    [InlineData("pose(virtual:a, virtual:b, virtual:c, virtual:d, virtual:e)", "takes 1 to 4 parts")]
    [InlineData("ray(virtual:a, virtual:b, virtual:c)", "takes 1 or 2 parts")]
    [InlineData("pose(@xr:aim", "expected ')'")]
    [InlineData("skeleton(key:a)", "takes one backend control")]
    [InlineData("skeleton(@xr:hand", "expected ')'")]
    [InlineData("skeleton()", "takes one backend control")]
    [InlineData("key:a b", "unexpected text")]
    [InlineData("virtual:a b", "unexpected text")]   // a name with a space is quoted: virtual:"a b"
    [InlineData("pad:invalid", "not a pad control")]
    [InlineData("key:left_a", "only Shift, Ctrl, Alt and Meta")]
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
        text.Should().StartWith("key:a | ").And.Contain("none", "the walk stops at the depth limit and writes the rest as none");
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
        P("pad[1]:a").Overlaps(P("pad[2]:a")).Should().BeFalse("different pads");
        P("pad[1]:a").Overlaps(P("pad:a")).Should().BeTrue("any pad includes pad 1");
        P("pad:a").Overlaps(P("pad:b")).Should().BeFalse();
        P("keys:a/d").Overlaps(P("key:d")).Should().BeTrue("a key axis reads both of its keys");
        P("key:ctrl + key:s").Overlaps(P("key:s")).Should().BeTrue("a composite reads all of its parts");
        P("key:a").Overlaps(P("keycode:a")).Should().BeFalse("physical and logical keys are different channels");
        P("mouse:left").Overlaps(null).Should().BeFalse();
        P("touch[1]:pressed").Overlaps(P("touch:pressed")).Should().BeTrue("any finger includes finger 1");
        P("touch[1]:pressed").Overlaps(P("touch[2]:pressed")).Should().BeFalse();
    }
}
