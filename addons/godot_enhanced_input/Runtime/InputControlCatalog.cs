using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// One input a picker can offer: where it sits (<see cref="Group"/>, "Gamepad/Triggers"), what people call it,
/// its source path, the kind of value it gives, and the control it is part of (<see cref="Parent"/>: the
/// directions and axes of a stick, the buttons of the d-pad, the notches of the wheel).
/// </summary>
public sealed class InputControlEntry
{
    /// <summary>Describes an entry.</summary>
    public InputControlEntry(string group, string label, string path, ActionValueKind kind, string keywords = "", string parent = "")
    {
        Group = group;
        Label = label;
        Path = path;
        Kind = kind;
        Keywords = keywords ?? string.Empty;
        Parent = parent ?? string.Empty;
    }

    /// <summary>
    /// The path of the control this one is part of ("pad:left_stick" for "Up", <c>pad:left_y-</c>), listed before it
    /// in the same group; empty for a control of its own.
    /// </summary>
    public string Parent { get; }

    /// <summary>Where it sits: a device, then a slash and a section ("Keyboard/Letters").</summary>
    public string Group { get; }

    /// <summary>Text for people ("W", "Left Trigger — LT · L2 · ZL"; a part says only its own name: "Up").</summary>
    public string Label { get; }

    /// <summary>Its source path (see <see cref="InputSourcePath"/>).</summary>
    public string Path { get; }

    /// <summary>The kind of value it gives.</summary>
    public ActionValueKind Kind { get; }

    /// <summary>Other words a search should find it by (enum names, names in other controller families).</summary>
    public string Keywords { get; }

    /// <summary>
    /// Whether it can be one part of a compound input (<c>axis1d(…)</c>, <c>axis2d(…)</c>): a single button,
    /// key or one-dimensional control, not a set of keys or a composite of its own.
    /// </summary>
    public bool CanBePart => Kind is ActionValueKind.Digital or ActionValueKind.Axis1D
                             && !Path.StartsWith("keys:", StringComparison.Ordinal) && Path.IndexOf('(') < 0 && Path != "none";

    /// <summary>
    /// Whether a search text finds it: every word of the text in its label, path or keywords, or the whole text in its
    /// group ("numpad", "face buttons"). Words of a group do not count alone: "left stick up" should not find the
    /// d-pad because it sits under "Sticks and d-pad".
    /// </summary>
    public bool Matches(string search)
    {
        if (string.IsNullOrWhiteSpace(search)) return true;
        string text = search.Trim().ToLowerInvariant();
        string haystack = $"{Label} {Path} {Keywords}".ToLowerInvariant();
        string squashed = haystack.Replace("_", string.Empty).Replace(" ", string.Empty);
        bool everyWord = true;
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (!haystack.Contains(word) && !squashed.Contains(word.Replace("_", string.Empty))) { everyWord = false; break; }
        return everyWord || Group.ToLowerInvariant().Contains(text);
    }

    /// <summary>A source that reads it.</summary>
    public InputSource CreateSource() => InputSourcePath.Parse(Path);

    /// <inheritdoc/>
    public override string ToString() => $"{Group} › {Label} ({Path})";
}

/// <summary>
/// Every input a path can name that is worth offering in a list — the keyboard key by key, the mouse, any gamepad,
/// touch, pens, motion sensors and XR — grouped by device and section, in the order a picker shows them. The editor's
/// input picker uses it; a game's own rebinding screen can too. Paths of a given pad, finger or backend device
/// (<c>pad2:a</c>, <c>@wheel:steering</c>) are left out: type those.
/// </summary>
public static class InputControlCatalog
{
    private static List<InputControlEntry> _entries;

    /// <summary>The entries, grouped and in display order.</summary>
    public static IReadOnlyList<InputControlEntry> Entries => _entries ??= Build();

    /// <summary>The entry with this path (compared as written by <see cref="InputSourcePath.Format"/>), or null.</summary>
    public static InputControlEntry Find(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        foreach (var entry in Entries)
            if (string.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase)) return entry;
        return null;
    }

    private static readonly Key[] ArrowKeys = { Key.Up, Key.Down, Key.Left, Key.Right };

    private static readonly Key[] EditingKeys =
    {
        Key.Space, Key.Enter, Key.Tab, Key.Backspace, Key.Escape, Key.Insert, Key.Delete, Key.Home, Key.End,
        Key.Pageup, Key.Pagedown, Key.Capslock, Key.Numlock, Key.Scrolllock, Key.Print, Key.Pause, Key.Menu,
    };

    private static readonly Key[] SymbolKeys =
    {
        Key.Quoteleft, Key.Minus, Key.Equal, Key.Bracketleft, Key.Bracketright, Key.Backslash, Key.Semicolon,
        Key.Apostrophe, Key.Comma, Key.Period, Key.Slash, Key.Section, Key.Yen,
    };

    private static List<InputControlEntry> Build()
    {
        var list = new List<InputControlEntry>();
        var listedKeys = new HashSet<Key>();
        void Add(string group, string label, InputSource source, ActionValueKind kind, string keywords = "")
            => list.Add(new InputControlEntry(group, label, InputSourcePath.Format(source), kind, keywords));
        // A part of the control added last ("Up" of the left stick), found by its full name too.
        void AddPart(string label, string fullName, InputSource source, ActionValueKind kind, string keywords = "")
        {
            var whole = list[^1].Parent.Length == 0 ? list[^1] : list.Find(e => e.Path == list[^1].Parent);
            list.Add(new InputControlEntry(whole.Group, label, InputSourcePath.Format(source), kind, $"{fullName} {keywords}".Trim(), whole.Path));
        }
        // Written back the way a mapping stores it (pose(@xr:aim) spells out its four parts), so the current input is found.
        void AddPath(string group, string label, string path, ActionValueKind kind, string keywords = "")
            => Add(group, label, InputSourcePath.Parse(path), kind, keywords);
        void AddKey(string group, Key key)
        {
            if (!listedKeys.Add(key)) return;
            string name = OS.GetKeycodeString(key);
            Add(group, string.IsNullOrEmpty(name) ? key.ToString() : name, InputSource.ForKey(key), ActionValueKind.Digital, key.ToString());
        }

        // Keyboard, by physical position.
        for (var key = Key.A; key <= Key.Z; key++) AddKey("Keyboard/Letters", key);
        for (var key = Key.Key0; key <= Key.Key9; key++) AddKey("Keyboard/Digits", key);
        foreach (var key in ArrowKeys) AddKey("Keyboard/Arrows", key);
        foreach (var key in new[] { Key.Shift, Key.Ctrl, Key.Alt, Key.Meta })
        {
            listedKeys.Add(key);
            string name = OS.GetKeycodeString(key);
            Add("Keyboard/Modifiers", $"{name} (either side)", InputSource.ForKey(key), ActionValueKind.Digital, key.ToString());
            Add("Keyboard/Modifiers", $"Left {name}", InputSource.ForKey(key, KeyLocation.Left), ActionValueKind.Digital, key.ToString());
            Add("Keyboard/Modifiers", $"Right {name}", InputSource.ForKey(key, KeyLocation.Right), ActionValueKind.Digital, key.ToString());
        }
        foreach (var key in EditingKeys) AddKey("Keyboard/Editing and navigation", key);
        for (var key = Key.F1; key <= Key.F35; key++) AddKey("Keyboard/Function keys", key);
        foreach (Key key in Enum.GetValues(typeof(Key)))
            if (key.ToString().StartsWith("Kp", StringComparison.Ordinal)) AddKey("Keyboard/Numpad", key);
        foreach (var key in SymbolKeys) AddKey("Keyboard/Symbols", key);
        foreach (Key key in Enum.GetValues(typeof(Key)))
        {
            if (key is Key.None or Key.Unknown or Key.Special || listedKeys.Contains(key)) continue;
            // Shifted symbols ('!', '(' …) are not keys of their own on most layouts.
            if ((long)key is > 0x20 and < 0x7F && !char.IsLetterOrDigit((char)(long)key)) continue;
            AddKey("Keyboard/Other keys", key);
        }
        AddPath("Keyboard/Key sets", "W A S D (2D axis)", "keys:w/s/a/d", ActionValueKind.Axis2D, "wasd movement");
        AddPath("Keyboard/Key sets", "Arrow keys (2D axis)", "keys:up/down/left/right", ActionValueKind.Axis2D, "arrows movement");
        AddPath("Keyboard/Key sets", "I J K L (2D axis)", "keys:i/k/j/l", ActionValueKind.Axis2D, "ijkl");
        AddPath("Keyboard/Key sets", "A / D (one axis)", "keys:a/d", ActionValueKind.Axis1D, "ad horizontal");
        AddPath("Keyboard/Key sets", "Left / Right arrows (one axis)", "keys:left/right", ActionValueKind.Axis1D, "horizontal");
        AddPath("Keyboard/Key sets", "Down / Up arrows (one axis)", "keys:down/up", ActionValueKind.Axis1D, "vertical");

        // Mouse.
        foreach (var button in new[] { MouseButton.Left, MouseButton.Right, MouseButton.Middle, MouseButton.Xbutton1, MouseButton.Xbutton2 })
            Add("Mouse/Buttons", InputPrompts.MouseButtonName(button), InputSource.ForMouseButton(button), ActionValueKind.Digital,
                button switch { MouseButton.Xbutton1 => "back thumb", MouseButton.Xbutton2 => "forward thumb", _ => "click" });
        Add("Mouse/Movement and wheel", "Mouse Movement", InputSource.ForMouseMotion(), ActionValueKind.Axis2D, "motion delta look");
        Add("Mouse/Movement and wheel", "Mouse Position", InputSource.ForMousePosition(), ActionValueKind.Axis2D, "pointer cursor");
        Add("Mouse/Movement and wheel", "Wheel (2D, per frame)", InputSource.ForMouseWheel(), ActionValueKind.Axis2D, "scroll");
        foreach (var (notch, name) in new[] { (MouseButton.WheelUp, "Up"), (MouseButton.WheelDown, "Down"), (MouseButton.WheelLeft, "Left"), (MouseButton.WheelRight, "Right") })
            AddPart($"{name} (a notch)", InputPrompts.MouseButtonName(notch), InputSource.ForMouseButton(notch), ActionValueKind.Digital, "scroll");

        // Any gamepad.
        // Each stick, then its parts: the four directions (half axes, for compound inputs) and its two axes.
        foreach (var (side, x, y, keywords) in new[]
        {
            (JoyStickSide.Left, JoyAxis.LeftX, JoyAxis.LeftY, "thumbstick move"),
            (JoyStickSide.Right, JoyAxis.RightX, JoyAxis.RightY, "thumbstick look camera"),
        })
        {
            Add("Gamepad/Sticks and d-pad", side == JoyStickSide.Left ? "Left Stick" : "Right Stick", InputSource.ForJoyStick(side), ActionValueKind.Axis2D, keywords);
            foreach (var (axis, range, name) in new[]
            {
                (y, JoyAxisRange.Negative, "Up"), (y, JoyAxisRange.Positive, "Down"),
                (x, JoyAxisRange.Negative, "Left"), (x, JoyAxisRange.Positive, "Right"),
            })
                AddPart(name, InputPrompts.JoyAxisName(axis, range), InputSource.ForJoyAxis(axis, range: range), ActionValueKind.Axis1D, "direction half axis");
            AddPart("X (left − / right +)", InputPrompts.JoyAxisName(x), InputSource.ForJoyAxis(x), ActionValueKind.Axis1D, "horizontal axis");
            AddPart("Y (up − / down +)", InputPrompts.JoyAxisName(y), InputSource.ForJoyAxis(y), ActionValueKind.Axis1D, "vertical axis");
        }
        AddPath("Gamepad/Sticks and d-pad", "D-Pad (2D axis)", "axis2d(pad:dpad_up, pad:dpad_down, pad:dpad_left, pad:dpad_right)", ActionValueKind.Axis2D, "dpad movement");
        foreach (var (button, name) in new[] { (JoyButton.DpadUp, "Up"), (JoyButton.DpadDown, "Down"), (JoyButton.DpadLeft, "Left"), (JoyButton.DpadRight, "Right") })
            AddPart(name, InputPrompts.JoyButtonName(button), InputSource.ForJoyButton(button), ActionValueKind.Digital, $"{button} dpad button");
        AddButton("Gamepad/Sticks and d-pad", JoyButton.LeftStick);
        AddButton("Gamepad/Sticks and d-pad", JoyButton.RightStick);
        foreach (var axis in new[] { JoyAxis.TriggerLeft, JoyAxis.TriggerRight })
            Add("Gamepad/Triggers", WithFamilies(InputPrompts.JoyAxisName(axis), s => InputPrompts.JoyAxisName(axis, style: s)), InputSource.ForJoyAxis(axis), ActionValueKind.Axis1D, axis == JoyAxis.TriggerLeft ? "lt" : "rt");
        foreach (var button in new[] { JoyButton.A, JoyButton.B, JoyButton.X, JoyButton.Y })
            AddButton("Gamepad/Face buttons", button);
        foreach (var button in new[] { JoyButton.LeftShoulder, JoyButton.RightShoulder })
            AddButton("Gamepad/Shoulders", button);
        foreach (var button in new[] { JoyButton.Start, JoyButton.Back, JoyButton.Guide, JoyButton.Misc1 })
            AddButton("Gamepad/Menu buttons", button);
        foreach (var button in new[] { JoyButton.Paddle1, JoyButton.Paddle2, JoyButton.Paddle3, JoyButton.Paddle4 })
            AddButton("Gamepad/Back paddles", button);
        AddButton("Gamepad/Touchpad", JoyButton.Touchpad);
        Add("Gamepad/Touchpad", "Finger Position", InputSource.ForJoyTouchpad(TouchpadChannel.Position), ActionValueKind.Axis2D);
        Add("Gamepad/Touchpad", "Second Finger Position", InputSource.ForJoyTouchpad(TouchpadChannel.SecondPosition), ActionValueKind.Axis2D);
        Add("Gamepad/Touchpad", "Pressure", InputSource.ForJoyTouchpad(TouchpadChannel.Pressure), ActionValueKind.Axis1D);
        Add("Gamepad/Touchpad", "Second Finger Pressure", InputSource.ForJoyTouchpad(TouchpadChannel.SecondPressure), ActionValueKind.Axis1D);
        Add("Gamepad/Touchpad", "Fingers Down", InputSource.ForJoyTouchpad(TouchpadChannel.Fingers), ActionValueKind.Axis1D, "count");
        foreach (var sensor in Enum.GetValues<MotionSensor>())
            Add("Gamepad/Motion sensors", Spaced(sensor.ToString()), InputSource.ForMotion(sensor, SourceKey.AnyDevice), SensorKind(sensor), "gyro tilt imu");

        // Touchscreen and pen.
        Add("Touchscreen/Fingers", "Touch", InputSource.ForTouch(TouchChannel.Pressed), ActionValueKind.Digital, "tap press");
        Add("Touchscreen/Fingers", "Touch Position", InputSource.ForTouch(TouchChannel.Position), ActionValueKind.Axis2D);
        Add("Touchscreen/Fingers", "Touch Drag", InputSource.ForTouch(TouchChannel.Drag), ActionValueKind.Axis2D, "swipe move");
        Add("Touchscreen/Fingers", "Touch Pressure", InputSource.ForTouch(TouchChannel.Pressure), ActionValueKind.Axis1D);
        Add("Touchscreen/Fingers", "Touch Velocity", InputSource.ForTouch(TouchChannel.Velocity), ActionValueKind.Axis2D);
        Add("Touchscreen/Fingers", "Fingers Down", InputSource.ForTouch(TouchChannel.Count), ActionValueKind.Integer, "count");
        Add("Touchscreen/Fingers", "Touch Contact (whole sample)", InputSource.ForTouch(TouchChannel.Contact), ActionValueKind.TouchContact);
        Add("Touchscreen/Gestures", "Pinch", InputSource.ForGesture(GestureChannel.Pinch), ActionValueKind.Axis1D, "zoom");
        Add("Touchscreen/Gestures", "Twist", InputSource.ForGesture(GestureChannel.Rotate), ActionValueKind.Axis1D, "rotate");
        Add("Touchscreen/Gestures", "Two-finger Drag", InputSource.ForGesture(GestureChannel.TwoFingerDrag), ActionValueKind.Axis2D, "pan");
        Add("Touchscreen/Gestures", "Swipe", InputSource.ForGesture(GestureChannel.Swipe), ActionValueKind.Axis2D, "fling");
        Add("Pen", "Pen Pressure", InputSource.ForPen(PenChannel.Pressure), ActionValueKind.Axis1D, "stylus");
        Add("Pen", "Pen Tilt", InputSource.ForPen(PenChannel.Tilt), ActionValueKind.Axis2D, "stylus");
        Add("Pen", "Eraser", InputSource.ForPen(PenChannel.Eraser), ActionValueKind.Digital, "stylus");
        Add("Pen", "Pen Sample (whole sample)", InputSource.ForPen(PenChannel.Sample), ActionValueKind.PenSample, "stylus");

        // The handheld device's own sensors (phones, tablets, handheld PCs).
        foreach (var sensor in Enum.GetValues<MotionSensor>())
            Add("Device sensors", Spaced(sensor.ToString()), InputSource.ForMotion(sensor), SensorKind(sensor), "phone tablet handheld tilt");

        // XR, by the names XR runtimes use.
        foreach (var (control, label, kind) in new[]
        {
            ("trigger", "Trigger", ActionValueKind.Axis1D), ("grip", "Grip", ActionValueKind.Axis1D),
            ("primary", "Thumbstick", ActionValueKind.Axis2D), ("primary_click", "Thumbstick Press", ActionValueKind.Digital),
            ("secondary_click", "Secondary Press", ActionValueKind.Digital), ("ax_button", "A / X Button", ActionValueKind.Digital),
            ("by_button", "B / Y Button", ActionValueKind.Digital), ("menu_button", "Menu Button", ActionValueKind.Digital),
        })
            Add("XR/Controllers", label, InputSource.ForDeviceControl(XRInputBackend.DeviceType, control), kind, "vr ar controller");
        foreach (var pose in new[] { "aim", "grip", "palm" })
        {
            AddPath("XR/Poses", $"{Spaced(pose)} pose", $"pose(@{XRInputBackend.DeviceType}:{pose})", ActionValueKind.Pose3D, "vr ar tracking");
            AddPath("XR/Poses", $"{Spaced(pose)} orientation", $"@{XRInputBackend.DeviceType}:{pose}/orientation", ActionValueKind.Quaternion, "vr ar rotation");
            AddPath("XR/Poses", $"{Spaced(pose)} position", $"@{XRInputBackend.DeviceType}:{pose}/position", ActionValueKind.Axis3D, "vr ar");
        }
        AddPath("XR/Poses", "Aim ray", $"ray(@{XRInputBackend.DeviceType}:aim)", ActionValueKind.Ray3D, "vr ar pointer laser");
        AddPath("XR/Hands and body", "Hand (skeleton)", $"@{XRInputBackend.DeviceType}:hand", ActionValueKind.Skeleton, "vr ar hand tracking");
        AddPath("XR/Hands and body", "Pinch", $"@{XRInputBackend.DeviceType}:hand/pinch", ActionValueKind.Axis1D, "vr ar hand tracking");
        AddPath("XR/Hands and body", "Grab", $"@{XRInputBackend.DeviceType}:hand/grab", ActionValueKind.Axis1D, "vr ar hand tracking fist");
        AddPath("XR/Hands and body", "Body (skeleton)", $"@{XRInputBackend.DeviceType}:body", ActionValueKind.Skeleton, "vr ar body tracking");
        AddPath("XR/Hands and body", "Eye Gaze", $"@{XRInputBackend.DeviceType}:eyes/gaze", ActionValueKind.Axis2D, "vr ar eye tracking");

        AddPath("Other", "Nothing (none)", "none", ActionValueKind.Digital, "clear empty unbound");
        return list;

        void AddButton(string group, JoyButton button)
            => Add(group, WithFamilies(InputPrompts.JoyButtonName(button), s => InputPrompts.JoyButtonName(button, s)),
                InputSource.ForJoyButton(button), ActionValueKind.Digital, button.ToString());
    }

    /// <summary>"Left Trigger — LT · L2 · ZL": the generic name, then what the main families print, when they differ.</summary>
    private static string WithFamilies(string generic, Func<JoypadStyle, string> name)
    {
        var others = new List<string>();
        foreach (var style in new[] { JoypadStyle.Xbox, JoypadStyle.PlayStation, JoypadStyle.Nintendo })
        {
            string text = name(style);
            if (text != generic && !others.Contains(text)) others.Add(text);
        }
        return others.Count == 0 ? generic : $"{generic} — {string.Join(" · ", others)}";
    }

    private static ActionValueKind SensorKind(MotionSensor sensor)
        => sensor == MotionSensor.Orientation ? ActionValueKind.Quaternion : ActionValueKind.Axis3D;

    /// <summary>"TwoFingerDrag" → "Two Finger Drag", "aim" → "Aim".</summary>
    private static string Spaced(string name)
    {
        var text = new System.Text.StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (i == 0) { text.Append(char.ToUpperInvariant(c)); continue; }
            if (char.IsUpper(c) && !char.IsUpper(name[i - 1])) text.Append(' ');
            text.Append(c);
        }
        return text.ToString();
    }
}
