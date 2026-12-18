using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Prompts;

/// <summary>
/// PRM-1, PRM-2, PRM-5, PRM-6, DEV-16: every joypad button and axis name in every style, names, device kinds and icon
/// keys of every source kind, event names, the icon set's lookup order, fallback and BBCode, XR controller glyphs per
/// controller, and the glyph helpers' edges.
/// </summary>
[Collection("Godot")]
public class PromptNameCoverageTests
{
    // ------------------------------------------------------------------
    //  Joypad names per style
    // ------------------------------------------------------------------

    [Theory]
    //                         button                     Generic               Xbox      PlayStation          Nintendo              SteamDeck
    [InlineData(JoyButton.A, "South", "A", "Cross", "B", "A")]
    [InlineData(JoyButton.B, "East", "B", "Circle", "A", "B")]
    [InlineData(JoyButton.X, "West", "X", "Square", "Y", "X")]
    [InlineData(JoyButton.Y, "North", "Y", "Triangle", "X", "Y")]
    [InlineData(JoyButton.LeftShoulder, "Left Shoulder", "LB", "L1", "L", "L1")]
    [InlineData(JoyButton.RightShoulder, "Right Shoulder", "RB", "R1", "R", "R1")]
    [InlineData(JoyButton.LeftStick, "Left Stick Press", "L3", "L3", "Left Stick Press", "L3")]
    [InlineData(JoyButton.RightStick, "Right Stick Press", "R3", "R3", "Right Stick Press", "R3")]
    [InlineData(JoyButton.Back, "Back", "View", "Create", "−", "View")]
    [InlineData(JoyButton.Start, "Start", "Menu", "Options", "+", "Menu")]
    [InlineData(JoyButton.Guide, "Guide", "Xbox", "PS", "Home", "Steam")]
    [InlineData(JoyButton.Misc1, "Misc", "Share", "Mic", "Capture", "Quick Access")]
    [InlineData(JoyButton.DpadUp, "D-Pad Up", "D-Pad Up", "D-Pad Up", "D-Pad Up", "D-Pad Up")]
    [InlineData(JoyButton.DpadDown, "D-Pad Down", "D-Pad Down", "D-Pad Down", "D-Pad Down", "D-Pad Down")]
    [InlineData(JoyButton.DpadLeft, "D-Pad Left", "D-Pad Left", "D-Pad Left", "D-Pad Left", "D-Pad Left")]
    [InlineData(JoyButton.DpadRight, "D-Pad Right", "D-Pad Right", "D-Pad Right", "D-Pad Right", "D-Pad Right")]
    [InlineData(JoyButton.Touchpad, "Touchpad", "Touchpad", "Touchpad Press", "Touchpad", "Touchpad")]
    [InlineData(JoyButton.Paddle1, "Paddle 1", "P1", "Right Back Button", "Paddle 1", "R4")]
    [InlineData(JoyButton.Paddle2, "Paddle 2", "P3", "Left Back Button", "Paddle 2", "L4")]
    [InlineData(JoyButton.Paddle3, "Paddle 3", "P2", "Paddle 3", "Paddle 3", "R5")]
    [InlineData(JoyButton.Paddle4, "Paddle 4", "P4", "Paddle 4", "Paddle 4", "L5")]
    [InlineData((JoyButton)40, "Button 40", "Button 40", "Button 40", "Button 40", "Button 40")]
    public void JoyButtonName_InEveryStyle(JoyButton button, string generic, string xbox, string playStation, string nintendo, string steamDeck)
    {
        InputPrompts.JoyButtonName(button).Should().Be(generic);
        InputPrompts.JoyButtonName(button, JoypadStyle.Xbox).Should().Be(xbox);
        InputPrompts.JoyButtonName(button, JoypadStyle.PlayStation).Should().Be(playStation);
        InputPrompts.JoyButtonName(button, JoypadStyle.Nintendo).Should().Be(nintendo);
        InputPrompts.JoyButtonName(button, JoypadStyle.SteamDeck).Should().Be(steamDeck);
    }

    [Theory]
    [InlineData(JoypadStyle.Generic, "Left Trigger", "Right Trigger")]
    [InlineData(JoypadStyle.Xbox, "LT", "RT")]
    [InlineData(JoypadStyle.PlayStation, "L2", "R2")]
    [InlineData(JoypadStyle.Nintendo, "ZL", "ZR")]
    [InlineData(JoypadStyle.SteamDeck, "L2", "R2")]
    public void JoyAxisName_TriggersFollowTheStyle_AndRangesDoNotChangeThem(JoypadStyle style, string left, string right)
    {
        foreach (var range in System.Enum.GetValues<JoyAxisRange>())
        {
            InputPrompts.JoyAxisName(JoyAxis.TriggerLeft, range, style).Should().Be(left);
            InputPrompts.JoyAxisName(JoyAxis.TriggerRight, range, style).Should().Be(right);
        }
        InputPrompts.JoyAxisName(JoyAxis.RightY, JoyAxisRange.Positive, style).Should().Be("Right Stick Down", "sticks are named alike in every style");
    }

    [Fact]
    public void GetName_RawIndicesPastTheStandardLayout_AreNumbered()
    {
        InputPrompts.GetName(InputSource.ForJoyButtonIndex((int)JoyButton.Touchpad)).Should().Be("Touchpad", "the last standard button");
        InputPrompts.GetName(InputSource.ForJoyButtonIndex((int)JoyButton.Touchpad + 1)).Should().Be("Button 21");
        InputPrompts.GetName(InputSource.ForJoyButtonIndex(0), JoypadStyle.PlayStation).Should().Be("Cross", "a standard index is named in the style");
        InputPrompts.GetName(InputSource.ForJoyAxisIndex((int)JoyAxis.TriggerRight), JoypadStyle.Xbox).Should().Be("RT");
        InputPrompts.GetName(InputSource.ForJoyAxisIndex(6)).Should().Be("Axis 6");
        InputPrompts.GetName(InputSource.ForJoyAxisIndex(1, range: JoyAxisRange.Negative)).Should().Be("Left Stick Up");
    }

    // ------------------------------------------------------------------
    //  Names, kinds and icon keys of every kind of source
    // ------------------------------------------------------------------

    // Built inside the test: Godot objects cannot be made while tests are discovered, before the engine runs.
    private static InputSource SourceFor(string what) => what switch
    {
        "pen pressure" => InputSource.ForPen(PenChannel.Pressure),
        "pen tilt" => InputSource.ForPen(PenChannel.Tilt),
        "eraser" => InputSource.ForPen(PenChannel.Eraser),
        "device gyro" => InputSource.ForMotion(MotionSensor.Gyroscope),
        "pad gyro" => InputSource.ForMotion(MotionSensor.Gyroscope, 0),
        "shake" => InputSource.ForMotion(MotionSensor.Accelerometer, -1),
        "device gravity" => InputSource.ForMotion(MotionSensor.Gravity),
        "pad gravity" => InputSource.ForMotion(MotionSensor.Gravity, 1),
        "device orientation" => InputSource.ForMotion(MotionSensor.Orientation),
        "pad orientation" => InputSource.ForMotion(MotionSensor.Orientation, 1),
        "compass" => InputSource.ForMotion(MotionSensor.Magnetometer),
        "touchpad" => InputSource.ForJoyTouchpad(TouchpadChannel.Position),
        "touchpad pressure" => InputSource.ForJoyTouchpad(TouchpadChannel.SecondPressure),
        "touchpad fingers" => InputSource.ForJoyTouchpad(TouchpadChannel.Fingers),
        "pinch" => InputSource.ForGesture(GestureChannel.Pinch),
        "twist" => InputSource.ForGesture(GestureChannel.Rotate),
        "two-finger drag" => InputSource.ForGesture(GestureChannel.TwoFingerDrag),
        "touch drag" => InputSource.ForTouch(TouchChannel.Drag),
        "mouse position" => InputSource.ForMousePosition(),
        "mouse motion" => InputSource.ForMouseMotion(),
        "mouse wheel" => InputSource.ForMouseWheel(),
        "device control" => InputSource.ForDeviceControl("wheel", "shift_up"),
        "midi control" => InputSource.ForDeviceControl(MidiInputBackend.DeviceType, "cc/64"),
        "virtual" => InputSource.ForVirtual("Jump Button"),
        "input map action" => InputSource.ForInputMapAction("gei_no_such_action"),
        "left key" => InputSource.ForKey(Key.Shift, KeyLocation.Left),
        "right key" => InputSource.ForKey(Key.Ctrl, KeyLocation.Right),
        "modifiers" => InputSource.WithModifiers(Key.S, Key.Ctrl, Key.Shift),
        "any of" => InputSource.Composite(CompositeMode.AnyOf, InputSource.ForKey(Key.E), InputSource.ForJoyButton(JoyButton.X)),
        "axis composite" => InputSource.Composite(CompositeMode.Axis1D, InputSource.ForJoyButton(JoyButton.DpadLeft), InputSource.ForJoyButton(JoyButton.DpadRight)),
        "empty composite" => InputSource.Composite(CompositeMode.AnyOf),
        "nothing" => new InputSource { Kind = SourceKind.None },
        _ => throw new System.ArgumentException(what),
    };

    [Theory]
    [InlineData("pen pressure", "Pen", InputDeviceKind.Pen, "pen_pressure")]
    [InlineData("pen tilt", "Pen Tilt", InputDeviceKind.Pen, "pen_tilt")]
    [InlineData("eraser", "Eraser", InputDeviceKind.Pen, "pen_eraser")]
    [InlineData("device gyro", "Tilt Device", InputDeviceKind.Touch, "device_gyroscope")]
    [InlineData("pad gyro", "Gyro", InputDeviceKind.Joypad, "joy_gyroscope")]
    [InlineData("shake", "Shake", InputDeviceKind.Joypad, "joy_accelerometer")]
    [InlineData("device gravity", "Tilt Device", InputDeviceKind.Touch, "device_gravity")]
    [InlineData("pad gravity", "Tilt Controller", InputDeviceKind.Joypad, "joy_gravity")]
    [InlineData("device orientation", "Turn Device", InputDeviceKind.Touch, "device_orientation")]
    [InlineData("pad orientation", "Turn Controller", InputDeviceKind.Joypad, "joy_orientation")]
    [InlineData("compass", "Compass", InputDeviceKind.Touch, "device_magnetometer")]
    [InlineData("touchpad", "Touchpad", InputDeviceKind.Joypad, "joy_touchpad")]
    [InlineData("touchpad pressure", "Touchpad Pressure", InputDeviceKind.Joypad, "joy_touchpad")]
    [InlineData("touchpad fingers", "Touchpad Fingers", InputDeviceKind.Joypad, "joy_touchpad")]
    [InlineData("pinch", "Pinch", InputDeviceKind.Touch, "gesture_pinch")]
    [InlineData("twist", "Twist", InputDeviceKind.Touch, "gesture_rotate")]
    [InlineData("two-finger drag", "Two-Finger Drag", InputDeviceKind.Touch, "gesture_two_finger_drag")]
    [InlineData("touch drag", "Swipe", InputDeviceKind.Touch, "touch_drag")]
    [InlineData("mouse position", "Pointer", InputDeviceKind.KeyboardMouse, "mouse_position")]
    [InlineData("mouse motion", "Mouse", InputDeviceKind.KeyboardMouse, "mouse_motion")]
    [InlineData("mouse wheel", "Mouse Wheel", InputDeviceKind.KeyboardMouse, "mouse_wheel")]
    [InlineData("device control", "shift up", InputDeviceKind.Custom, "wheel_shift_up")]
    [InlineData("midi control", "Sustain Pedal", InputDeviceKind.Custom, "midi_cc_64")]
    [InlineData("virtual", "Jump Button", InputDeviceKind.Touch, "virtual_jump_button")]
    [InlineData("input map action", "gei_no_such_action", InputDeviceKind.Other, "action_gei_no_such_action")]
    [InlineData("left key", "Left Shift", InputDeviceKind.KeyboardMouse, "key_left_shift")]
    [InlineData("right key", "Right Ctrl", InputDeviceKind.KeyboardMouse, "key_right_ctrl")]
    [InlineData("modifiers", "Ctrl + Shift + S", InputDeviceKind.KeyboardMouse, "key_ctrl+key_shift+key_s")]
    [InlineData("any of", "E / West", InputDeviceKind.Joypad, "key_e+joy_x")]
    [InlineData("axis composite", "D-Pad Left/D-Pad Right", InputDeviceKind.Joypad, "joy_dpad_left+joy_dpad_right")]
    [InlineData("empty composite", "", InputDeviceKind.Other, "")]
    [InlineData("nothing", "", InputDeviceKind.Other, "")]
    public void EverySourceKind_HasANameADeviceKindAndAnIconKey(string what, string name, InputDeviceKind kind, string iconKey)
    {
        var source = SourceFor(what);
        InputPrompts.GetName(source).Should().Be(name, what);
        InputPrompts.DeviceKindOf(source).Should().Be(kind, what);
        InputPrompts.GetIconKey(source).Should().Be(iconKey, what);
    }

    [Fact]
    public void NullSource_HasNoNameKindOrIcon()
    {
        InputPrompts.GetName(null).Should().BeEmpty();
        InputPrompts.DeviceKindOf(null).Should().Be(InputDeviceKind.Other);
        InputPrompts.GetIconKey(null).Should().BeEmpty();
    }

    [Fact]
    public void AnAxisComposite_LeavesOutPartsNotSetYet()
    {
        var composite = InputSource.Composite(CompositeMode.Axis2D, InputSource.ForKey(Key.W), new InputSource { Kind = SourceKind.None }, null, InputSource.ForKey(Key.D));
        InputPrompts.GetName(composite).Should().Be("W/D");
    }

    [Fact]
    public void KeyNames_WithASide_AndAKeyThatIsNone()
    {
        // Godot names the key per platform ("Alt", "Option" on macOS): the side goes before whatever the name is.
        InputPrompts.KeyName(Key.Alt, KeyMatch.Logical, KeyLocation.Right).Should().Be("Right " + OS.GetKeycodeString(Key.Alt));
        InputPrompts.KeyName(Key.Shift, KeyMatch.Logical, KeyLocation.Left).Should().Be("Left Shift");
        InputPrompts.KeyName(Key.None, KeyMatch.Logical, KeyLocation.Left).Should().BeEmpty("no key: no side either");
        InputPrompts.KeyName(Key.A, KeyMatch.Logical, KeyLocation.Unspecified).Should().Be("A");
    }

    [Theory]
    [InlineData(MouseButton.Right, "Right Mouse")]
    [InlineData(MouseButton.Middle, "Middle Mouse")]
    [InlineData(MouseButton.WheelDown, "Wheel Down")]
    [InlineData(MouseButton.WheelLeft, "Wheel Left")]
    [InlineData(MouseButton.WheelRight, "Wheel Right")]
    [InlineData(MouseButton.Xbutton1, "Mouse 4")]
    [InlineData(MouseButton.Xbutton2, "Mouse 5")]
    [InlineData((MouseButton)12, "Mouse 12")]
    public void MouseButtonNames(MouseButton button, string name) => InputPrompts.MouseButtonName(button).Should().Be(name);

    [Fact]
    public void EventNames_ForEachKindOfGodotEvent()
    {
        InputPrompts.EventName(null).Should().BeEmpty();
        InputPrompts.EventName(new InputEventKey { PhysicalKeycode = Key.Q }).Should().Be("Q");
        InputPrompts.EventName(new InputEventKey { Keycode = Key.Escape }).Should().Be("Escape", "a logical key when no physical one is set");
        InputPrompts.EventName(new InputEventKey { PhysicalKeycode = Key.Shift, Location = KeyLocation.Right }).Should().Be("Right Shift");
        InputPrompts.EventName(new InputEventMouseButton { ButtonIndex = MouseButton.Right }).Should().Be("Right Mouse");
        InputPrompts.EventName(new InputEventJoypadButton { ButtonIndex = JoyButton.Y }, JoypadStyle.PlayStation).Should().Be("Triangle");
        InputPrompts.EventName(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = 1f }).Should().Be("Left Stick Right");
        InputPrompts.EventName(new InputEventJoypadMotion { Axis = JoyAxis.LeftY, AxisValue = -0.5f }).Should().Be("Left Stick Up");
        InputPrompts.EventName(new InputEventJoypadMotion { Axis = JoyAxis.RightX, AxisValue = 0f }).Should().Be("Right Stick X");
        var action = new InputEventAction { Action = "jump" };
        InputPrompts.EventName(action).Should().Be(action.AsText(), "any other event: Godot's own text");
    }

    // ------------------------------------------------------------------
    //  Icon sets
    // ------------------------------------------------------------------

    [Fact]
    public void IconSet_TriesTheStyledKeyThenThePlainOne_ThenItsFallback()
    {
        var styled = new PlaceholderTexture2D();
        var plain = new PlaceholderTexture2D();
        var shared = new PlaceholderTexture2D();
        var fallback = new PromptIconSet();
        fallback.Icons["key_space"] = shared;
        fallback.Icons["joy_a"] = new PlaceholderTexture2D();
        var set = new PromptIconSet { Fallback = fallback };
        set.Icons["playstation/joy_a"] = styled;
        set.Icons["steamdeck/joy_a"] = styled;
        set.Icons["joy_a"] = plain;
        set.Icons["joy_b"] = null;

        set.GetIcon("joy_a", JoypadStyle.PlayStation).Should().BeSameAs(styled);
        set.GetIcon("joy_a", JoypadStyle.SteamDeck).Should().BeSameAs(styled, "the style's lower-case name");
        set.GetIcon("joy_a", JoypadStyle.Xbox).Should().BeSameAs(plain, "no Xbox entry: the plain key, before the fallback");
        set.GetIcon("joy_a").Should().BeSameAs(plain);
        set.GetIcon("key_space").Should().BeSameAs(shared, "missing here: the fallback set");
        set.GetIcon("joy_b").Should().BeNull("a key without a texture is no icon, and the fallback has none either");
        set.GetIcon("").Should().BeNull();
        set.GetIcon(null).Should().BeNull();
    }

    [Fact]
    public void IconSet_BBCode_ImagesWithAHeight_EscapedBoldText_AndAList()
    {
        var space = Make.Action("cov_jump");
        var source = InputSource.ForKey(Key.Space);
        var withFile = new PlaceholderTexture2D { ResourcePath = "res://cov_space.png" };
        var set = new PromptIconSet();
        set.Icons["key_space"] = withFile;
        set.Icons["key_e"] = new PlaceholderTexture2D();

        var prompt = new ActionPrompt(space, null, null, source, JoypadStyle.Generic);
        set.ToBBCode(prompt).Should().Be("[img]res://cov_space.png[/img]");
        set.ToBBCode(prompt, height: 24).Should().Be("[img height=24]res://cov_space.png[/img]");
        set.ToBBCode(prompt, height: -3).Should().Be("[img]res://cov_space.png[/img]", "no height below 1");

        var noFile = new ActionPrompt(space, null, null, InputSource.ForKey(Key.E), JoypadStyle.Generic);
        set.ToBBCode(noFile).Should().Be("[b]E[/b]", "an icon without a file cannot be an image");
        var bracket = new ActionPrompt(space, null, null, InputSource.ForVirtual("[x]"), JoypadStyle.Generic);
        set.ToBBCode(bracket).Should().Be("[b][lb]x][/b]");
        set.ToBBCode(new[] { prompt, noFile }, " or ").Should().Be("[img]res://cov_space.png[/img] or [b]E[/b]");
        set.ToBBCode(System.Array.Empty<ActionPrompt>()).Should().BeEmpty();
        PromptIconSet.Escape(null).Should().BeEmpty();
    }

    [Fact]
    public void ActionPrompt_ComposesItsTextFromTheChord()
    {
        var action = Make.Action("cov_prompt");
        var plain = new ActionPrompt(action, null, null, InputSource.ForKey(Key.F), JoypadStyle.Xbox);
        (plain.Text, plain.SourceText, plain.ChordText, plain.IconKey, plain.DeviceKind, plain.Controllers)
            .Should().Be(("F", "F", "", "key_f", InputDeviceKind.KeyboardMouse, ControllerFamilies.None));
        plain.ToString().Should().Be("F");
        var chorded = new ActionPrompt(action, null, null, InputSource.ForJoyButton(JoyButton.A), JoypadStyle.Xbox, chordText: "LB");
        chorded.Text.Should().Be("LB + A");
        var renamed = new ActionPrompt(action, null, null, InputSource.ForJoyButton(JoyButton.A), JoypadStyle.Xbox, sourceText: "Jump");
        renamed.Text.Should().Be("Jump");
        var binding = Make.Bind(action, InputSource.ForJoyButton(JoyButton.A));
        binding.Controllers = ControllerSets.PlayStation;
        var limited = new ActionPrompt(action, binding, null, binding.Source, JoypadStyle.PlayStation);
        limited.Controllers.Should().Be(ControllerSets.PlayStation, "a prompt built by hand starts with the binding's own limit");
    }

    // ------------------------------------------------------------------
    //  Glyphs
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("trigger", "valve_index/index_rt")]
    [InlineData("trigger_click", "valve_index/index_rt")]
    [InlineData("trigger_touch", "valve_index/index_rt")]
    [InlineData("primary", "valve_index/index_stick_r")]
    [InlineData("thumbstick", "valve_index/index_stick_r")]
    [InlineData("primary_click", "valve_index/index_stick_r_press")]
    [InlineData("primary_touch", "valve_index/index_stick_r_press")]
    [InlineData("secondary", "valve_index/index_track")]
    [InlineData("trackpad", "valve_index/index_track")]
    [InlineData("secondary_touch", "valve_index/index_track")]
    [InlineData("secondary_click", "valve_index/index_track_press")]
    [InlineData("ax_button", "valve_index/index_button_a")]
    [InlineData("ax_touch", "valve_index/index_button_a")]
    [InlineData("by_button", "valve_index/index_button_b")]
    [InlineData("by_touch", "valve_index/index_button_b")]
    [InlineData("menu_button", "valve_index/index_button")]
    [InlineData("select_button", "valve_index/index_button")]
    [InlineData("grip", "meta_quest/quest_grip_right")]
    [InlineData("aim/position", "meta_quest/controller_quest_right")]
    public void XRGlyphs_ForAnIndexMapping(string control, string glyph)
    {
        InputGlyphs.DeviceControlGlyph("xr", control, ControllerFamilies.ValveIndex).Should().Be(glyph);
        InputGlyphs.GlyphExists(InputGlyphs.PathOf(glyph)).Should().BeTrue(glyph);
    }

    [Fact]
    public void XRGlyphs_ViveAndMixedReality_BorrowTheIndexTrackpad_AndTheRestIsQuest()
    {
        InputGlyphs.DeviceControlGlyph("xr", "primary", ControllerFamilies.ViveController).Should().Be("valve_index/index_track", "a Vive's primary is its trackpad");
        InputGlyphs.DeviceControlGlyph("xr", "primary_touch", ControllerFamilies.ViveController).Should().Be("valve_index/index_track");
        InputGlyphs.DeviceControlGlyph("xr", "primary_click", ControllerFamilies.ViveController).Should().Be("valve_index/index_track_press");
        InputGlyphs.DeviceControlGlyph("xr", "trigger", ControllerFamilies.ViveController).Should().Be("meta_quest/quest_trigger_right");
        InputGlyphs.DeviceControlGlyph("xr", "secondary", ControllerFamilies.MixedReality).Should().Be("valve_index/index_track", "a WMR controller's secondary is its trackpad");
        InputGlyphs.DeviceControlGlyph("xr", "secondary_touch", ControllerFamilies.MixedReality).Should().Be("valve_index/index_track");
        InputGlyphs.DeviceControlGlyph("xr", "secondary_click", ControllerFamilies.MixedReality).Should().Be("valve_index/index_track_press");
        InputGlyphs.DeviceControlGlyph("xr", "primary", ControllerFamilies.MixedReality).Should().Be("meta_quest/quest_stick_r");
        InputGlyphs.DeviceControlGlyph("xr", "secondary", ControllerFamilies.None).Should().BeNull("Quest controllers have no trackpad");
        InputGlyphs.DeviceControlGlyph("xr", "trigger", ControllerFamilies.ValveIndex | ControllerFamilies.MetaTouch)
            .Should().Be("meta_quest/quest_trigger_right", "a mapping for several controllers uses the common set");
        InputGlyphs.DeviceControlGlyph("xr", "trigger", ControllerFamilies.ValveIndex | ControllerFamilies.PlayStation5)
            .Should().Be("valve_index/index_rt", "pads in the limit do not change an XR control's glyph");
    }

    [Theory]
    [InlineData("trigger_value", "meta_quest/quest_trigger_right")]
    [InlineData("grip_click", "meta_quest/quest_grip_right")]
    [InlineData("squeeze", "meta_quest/quest_grip_right")]
    [InlineData("thumbstick", "meta_quest/quest_stick_r")]
    [InlineData("thumbstick_click", "meta_quest/quest_stick_r_press")]
    [InlineData("a_button", "meta_quest/quest_button_a")]
    [InlineData("x_button", "meta_quest/quest_button_a")]
    [InlineData("b_button", "meta_quest/quest_button_b")]
    [InlineData("y_button", "meta_quest/quest_button_b")]
    [InlineData("menu", "meta_quest/quest_button_menu")]
    [InlineData("palm/linear_velocity", "meta_quest/controller_quest_right")]
    [InlineData("default/angular_velocity", "meta_quest/controller_quest_right")]
    [InlineData("grip/rotation", "meta_quest/controller_quest_right")]
    public void XRGlyphs_TheQuestSetByXRNames(string control, string glyph)
    {
        InputGlyphs.DeviceControlGlyph("xr", control).Should().Be(glyph);
        InputGlyphs.GlyphExists(InputGlyphs.PathOf(glyph)).Should().BeTrue(glyph);
    }

    [Fact]
    public void XRGlyphs_NoneForOtherDevicesOrUnknownControls()
    {
        InputGlyphs.DeviceControlGlyph("eye", "trigger").Should().BeNull();
        InputGlyphs.DeviceControlGlyph(null, "trigger").Should().BeNull();
        InputGlyphs.DeviceControlGlyph("xr", null).Should().BeNull();
        InputGlyphs.DeviceControlGlyph("xr", "").Should().BeNull();
        InputGlyphs.DeviceControlGlyph("xr", "jaw_open").Should().BeNull();
        InputGlyphs.DeviceControlGlyph("xr", "eyes/gaze/position").Should().BeNull("eyes are not a controller, even with a pose suffix");
        InputGlyphs.DeviceControlGlyph("xr", "hand/wrist/position").Should().BeNull();
        InputGlyphs.DeviceControlGlyph("xr", "aim/scale").Should().BeNull();
    }

    [Fact]
    public void KeyGlyphs_KeypadAndPunctuation_ShareTheMainKeysCaps()
    {
        InputGlyphs.KeyGlyph(Key.Kp7).Should().Be(InputGlyphs.KeyGlyph(Key.Key7)).And.Be("keyboard_mouse/keyboard_7");
        InputGlyphs.KeyGlyph(Key.KpAdd).Should().Be(InputGlyphs.KeyGlyph(Key.Plus));
        InputGlyphs.KeyGlyph(Key.KpSubtract).Should().Be(InputGlyphs.KeyGlyph(Key.Minus));
        InputGlyphs.KeyGlyph(Key.KpMultiply).Should().Be("keyboard_mouse/keyboard_asterisk");
        InputGlyphs.KeyGlyph(Key.KpDivide).Should().Be("keyboard_mouse/keyboard_slash_forward");
        InputGlyphs.KeyGlyph(Key.KpPeriod).Should().Be("keyboard_mouse/keyboard_period");
        InputGlyphs.KeyGlyph(Key.KpEnter).Should().Be("keyboard_mouse/keyboard_numpad_enter");
        InputGlyphs.KeyGlyph(Key.Backtab).Should().Be(InputGlyphs.KeyGlyph(Key.Tab));
        InputGlyphs.KeyGlyph(Key.Asciitilde).Should().Be(InputGlyphs.KeyGlyph(Key.Quoteleft));
        InputGlyphs.KeyGlyph(Key.F12).Should().Be("keyboard_mouse/keyboard_f12");
        InputGlyphs.KeyGlyph(Key.F13).Should().BeNull("the pack stops at F12");
        InputGlyphs.KeyGlyph(Key.None).Should().BeNull();
    }

    [Fact]
    public void GlyphHelpers_AtTheirEdges()
    {
        InputGlyphs.PathOf("xbox/xbox_lb").Should().Be(InputGlyphs.Folder + "/xbox/xbox_lb.svg");
        InputGlyphs.NameOf(null).Should().BeNull();
        InputGlyphs.NameOf(InputGlyphs.Folder + "/xbox/xbox_lb.png").Should().BeNull("not an SVG");
        InputGlyphs.NameOf(InputGlyphs.Folder + "xbox/xbox_lb.svg").Should().BeNull("not inside the folder");
        InputGlyphs.GlyphExists("").Should().BeFalse();
        InputGlyphs.GetGlyphsIn(null).Should().BeEmpty();
        InputGlyphs.GetGlyphsIn("no_such_family").Should().BeEmpty();
        InputGlyphs.LoadGlyph(null).Should().BeNull();
        InputGlyphs.LoadGlyph(InputGlyphs.PathOf("xbox/no_such_glyph")).Should().BeNull();

        foreach (var style in System.Enum.GetValues<JoypadStyle>())
            InputGlyphs.GetFamilies().Should().Contain(InputGlyphs.FamilyOf(style), $"{style}'s family ships");
        InputGlyphs.FamilyOf(JoypadStyle.Generic).Should().Be("xbox", "the generic set has no labelled face buttons");
        InputGlyphs.FamilyOf(JoypadStyle.SteamDeck).Should().Be("steam_deck");
        InputGlyphs.FamilyOf(InputSource.ForKey(Key.A), JoypadStyle.PlayStation).Should().Be("keyboard_mouse");
        InputGlyphs.FamilyOf(InputSource.ForVirtual("jump"), JoypadStyle.Nintendo).Should().Be("nintendo_switch", "no glyph: the style's family");
        InputGlyphs.FamilyOf((InputSource)null, JoypadStyle.PlayStation).Should().Be("playstation");
        InputGlyphs.FamilyOf(InputSource.ForDeviceControl("xr", "trigger"), JoypadStyle.Xbox, ControllerFamilies.ValveIndex).Should().Be("valve_index");
    }

    [Fact]
    public void RenderStrip_NothingToDraw_IsNull()
    {
        var paths = new List<string> { InputGlyphs.PathOf("xbox/xbox_button_a") };
        InputGlyphs.RenderStrip((IReadOnlyList<string>)null, 16).Should().BeNull();
        InputGlyphs.RenderStrip(new List<string>(), 16).Should().BeNull();
        InputGlyphs.RenderStrip(paths, 0).Should().BeNull();
        InputGlyphs.RenderStrip(paths, -8).Should().BeNull();
        InputGlyphs.RenderStrip(new List<string> { InputGlyphs.PathOf("xbox/no_such_glyph") }, 16).Should().BeNull("a glyph that cannot be read");
        InputGlyphs.RenderStrip(new List<string> { "#texture:notanumber" }, 16).Should().BeNull();
        InputGlyphs.RenderStrip((ActionBinding)null, JoypadStyle.Xbox, 16, GlyphTone.Light, Colors.White).Should().BeNull();
        InputGlyphs.GetGlyphPaths((ActionBinding)null).Should().BeEmpty();
    }

    [Fact]
    public void RenderStrip_MaxGlyphs_LimitsTheStrip_ButAtLeastOneIsDrawn()
    {
        var paths = InputGlyphs.GetGlyphPaths(InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D));
        var one = InputGlyphs.RenderStrip(paths.Take(1).ToList(), 16);
        var two = InputGlyphs.RenderStrip(paths, 16, maxGlyphs: 2);
        var zero = InputGlyphs.RenderStrip(paths, 16, maxGlyphs: 0);
        var all = InputGlyphs.RenderStrip(paths, 16);
        zero.GetWidth().Should().Be(one.GetWidth(), "at least one glyph");
        two.GetWidth().Should().Be(one.GetWidth() * 2);
        all.GetWidth().Should().Be(one.GetWidth() * 4);
        all.GetHeight().Should().Be(16);
    }
}
