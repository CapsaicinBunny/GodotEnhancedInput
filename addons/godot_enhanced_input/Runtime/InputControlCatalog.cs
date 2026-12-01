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
    public InputControlEntry(string group, string label, string path, ActionValueKind kind, string keywords = "", string parent = "",
        ControllerTypes controllers = ControllerTypes.None)
    {
        Controllers = controllers;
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

    /// <summary>
    /// The controllers a mapping chosen from it works on (<see cref="ActionBinding.Controllers"/>): a family's pads for the
    /// entries under a make ("PlayStation/DualSense"), none (any controller) for the rest.
    /// </summary>
    public ControllerTypes Controllers { get; }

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
    public bool CanBePart => Kind is ActionValueKind.Digital or ActionValueKind.Axis1D && IsSingle;

    /// <summary>Whether it is one control: not a set of keys, a composite (<c>pose(…)</c>, <c>ray(…)</c>) or "none".</summary>
    public bool IsSingle => !Path.StartsWith("keys:", StringComparison.Ordinal) && Path.IndexOf('(') < 0 && Path != "none"
                            && !Path.Contains(" + ", StringComparison.Ordinal) && !Path.Contains(" | ", StringComparison.Ordinal);

    /// <summary>
    /// Whether a search text finds it: every word of the text in its label, path or keywords, or the whole text in its
    /// group ("numpad", "face buttons"). A plain word must start a word there ("stick" does not find "joystick", nor
    /// "lt" "Alt"); a word with punctuation (a path, "d-pad", "dpad_up") is found anywhere. Words of a group do not
    /// count alone: "left stick up" should not find the d-pad because it sits under "Sticks and d-pad".
    /// </summary>
    public bool Matches(string search)
    {
        if (string.IsNullOrWhiteSpace(search)) return true;
        string text = search.Trim().ToLowerInvariant();
        string haystack = $"{Label} {Path} {Keywords}".ToLowerInvariant();
        bool everyWord = true;
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            // A long word typed without its spaces or underscores ("leftstick") is also looked for in the path.
            if (!HasWord(haystack, word) && !(word.Length >= 5 && Squash(Path.ToLowerInvariant()).Contains(Squash(word)))) { everyWord = false; break; }
        return everyWord || Group.ToLowerInvariant().Contains(text);
    }

    private static bool HasWord(string haystack, string word)
    {
        foreach (char c in word)
            if (!char.IsLetterOrDigit(c))
                return haystack.Contains(word) || Squash(haystack).Contains(Squash(word));
        for (int i = haystack.IndexOf(word, StringComparison.Ordinal); i >= 0; i = haystack.IndexOf(word, i + 1, StringComparison.Ordinal))
            if (i == 0 || !char.IsLetterOrDigit(haystack[i - 1])) return true;
        return false;
    }

    private static string Squash(string text) => text.Replace("_", string.Empty).Replace(" ", string.Empty).Replace("-", string.Empty);

    /// <summary>A source that reads it.</summary>
    public InputSource CreateSource() => InputSourcePath.Parse(Path);

    /// <inheritdoc/>
    public override string ToString() => $"{Group} › {Label} ({Path})";
}

/// <summary>
/// Every input a path can name that is worth offering in a list — the keyboard key by key, the mouse, any gamepad,
/// joysticks, wheels and pedals, touch, pens, motion sensors, XR and eye trackers — grouped by device and section, in
/// the order a picker shows them. The editor's input picker uses it; a game's own rebinding screen can too. Paths of a
/// given pad, finger or backend device (<c>pad2:a</c>, <c>@wheel:steering</c>) are left out: type those.
/// <para>
/// One input can sit in several sections under the names it has there (axis 0 is a flight stick's roll and a wheel's
/// steering): a path is unique within its section, not across the list.
/// </para>
/// </summary>
public static class InputControlCatalog
{
    private static List<InputControlEntry> _entries;

    /// <summary>The entries, grouped and in display order.</summary>
    public static IReadOnlyList<InputControlEntry> Entries => _entries ??= Build();

    /// <summary>
    /// A note for a group, by group name: <c>Short</c> fits on one line of a list, <c>Detail</c> says the rest (a tooltip).
    /// </summary>
    public static IReadOnlyDictionary<string, (string Short, string Detail)> GroupNotes { get; } = new Dictionary<string, (string, string)>
    {
        ["Joysticks and wheels"] = ("Numbers vary by device: Listen finds the one you move.",
            "Godot reads joysticks, wheels and pedals as joypads with numbered axes and buttons, and which control is which "
            + "depends on the hardware. The names here are the usual layout. Listen finds the one you move, the Devices "
            + "workspace shows them all, and a device profile can name them for prompts."),
        ["Xbox"] = ("A mapping chosen here works on Xbox pads only.",
            "Each model lists its controls by their Xbox names. A mapping chosen here is limited to Xbox controllers (and Steam Input's pad, "
            + "which presents itself as one), so another make can put a different action on the same button. Change it under Controllers."),
        ["PlayStation"] = ("A mapping chosen here works on PlayStation pads only.",
            "Each model lists its controls by their PlayStation names. A mapping chosen here is limited to PlayStation controllers, so another "
            + "make can put a different action on the same button. Change it under Controllers."),
        ["Nintendo Switch"] = ("A mapping chosen here works on Nintendo pads only.",
            "Each model lists its controls by their Nintendo names (B is the bottom face button). A mapping chosen here is limited to Nintendo "
            + "controllers; one chosen from a single Joy-Con, to that Joy-Con. Change it under Controllers."),
        ["Steam"] = ("A mapping chosen here works on that Steam device only.",
            "The Steam Deck's and the Steam Controller's own controls; a mapping chosen here is limited to that device. Through Steam Input, "
            + "other pads show up as Steam Input pads (under Xbox)."),
        ["Nintendo Switch/Joy-Con (L)"] = ("Held sideways: buttons by where they sit.",
            "A single Joy-Con held sideways: its four face buttons are named by position, SL and SR are its shoulders. Check the buttons "
            + "with your Joy-Con in the Devices workspace."),
        ["Nintendo Switch/Joy-Con (R)"] = ("Held sideways: buttons by where they sit.",
            "A single Joy-Con held sideways: its four face buttons are named by position, SL and SR are its shoulders. Check the buttons "
            + "with your Joy-Con in the Devices workspace."),
        ["Eye tracker"] = ("Needs EyeTrackerBackend (MouseGazeSimulator to try it).",
            "Godot has no eye-tracker API: an EyeTrackerBackend with an adapter for your tracker's SDK provides these, and "
            + "MouseGazeSimulator follows the mouse to try them without the hardware."),
    };

    /// <summary>The control <paramref name="part"/> belongs to (its <see cref="InputControlEntry.Parent"/>, in its group), or null.</summary>
    public static InputControlEntry ParentOf(InputControlEntry part)
    {
        if (part == null || part.Parent.Length == 0) return null;
        foreach (var entry in Entries)
            if (entry.Group == part.Group && entry.Path == part.Parent) return entry;
        return null;
    }

    /// <summary>The first entry with this path (compared as written by <see cref="InputSourcePath.Format"/>), or null.</summary>
    public static InputControlEntry Find(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        foreach (var entry in Entries)
            if (string.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase)) return entry;
        return null;
    }

    private static readonly Key[] ArrowKeys = { Key.Up, Key.Down, Key.Left, Key.Right };

    // The makes listed after Gamepad, each with its models (those the plugin recognises, so a mapping can be limited to them).
    private static readonly (string Top, ControllerTypes Family, ControllerFamily[] Models)[] ControllerSections =
    {
        ("Xbox", ControllerTypeSets.Xbox, new[] { ControllerFamily.XboxSeries, ControllerFamily.XboxElite, ControllerFamily.XboxOne, ControllerFamily.Xbox360 }),
        ("PlayStation", ControllerTypeSets.PlayStation, new[] { ControllerFamily.PlayStation5, ControllerFamily.PlayStation5Edge, ControllerFamily.PlayStation4, ControllerFamily.PlayStation3 }),
        ("Nintendo Switch", ControllerTypeSets.Nintendo, new[] { ControllerFamily.SwitchPro, ControllerFamily.JoyConPair, ControllerFamily.JoyConLeft, ControllerFamily.JoyConRight }),
        ("Steam", ControllerTypeSets.Steam, new[] { ControllerFamily.SteamDeck, ControllerFamily.SteamController }),
    };

    // Models whose controls are not their family's: a mapping chosen from them is limited to the model itself.
    private static bool OwnLayout(ControllerFamily model)
        => model is ControllerFamily.JoyConLeft or ControllerFamily.JoyConRight or ControllerFamily.SteamDeck or ControllerFamily.SteamController;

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
            var whole = list[^1].Parent.Length == 0 ? list[^1] : list.FindLast(e => e.Group == list[^1].Group && e.Path == list[^1].Parent);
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
        AddPath("Mouse/Movement and wheel", "Pointer ray (through the mouse)", "ray(mouse:position)", ActionValueKind.Ray3D, "pointer aim pick 3d");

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
        AddPath("Gamepad/Sticks and d-pad", "D-Pad (2D axis)", "axis2d(pad:dpad_up, pad:dpad_down, pad:dpad_left, pad:dpad_right)", ActionValueKind.Axis2D, "dpad movement arcade lever");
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

        // Joysticks, wheels and pedals: joypads to Godot, read by axis and button number (pad:axis0 is pad:left_x).
        // Which control is which depends on the hardware; these are the usual layouts, then every axis and button.
        const string Flight = "Joysticks and wheels/Flight stick";
        AddPath(Flight, "Stick (2D: axes 0 and 1)", "axis2d(pad:axis1-, pad:axis1+, pad:axis0-, pad:axis0+)", ActionValueKind.Axis2D, "joystick hotas pitch roll");
        AddPart("Forward", "Stick forward (axis 1 −)", InputSource.ForJoyAxisIndex(1, range: JoyAxisRange.Negative), ActionValueKind.Axis1D, "pitch push");
        AddPart("Back", "Stick back (axis 1 +)", InputSource.ForJoyAxisIndex(1, range: JoyAxisRange.Positive), ActionValueKind.Axis1D, "pitch pull");
        AddPart("Left", "Stick left (axis 0 −)", InputSource.ForJoyAxisIndex(0, range: JoyAxisRange.Negative), ActionValueKind.Axis1D, "roll bank");
        AddPart("Right", "Stick right (axis 0 +)", InputSource.ForJoyAxisIndex(0, range: JoyAxisRange.Positive), ActionValueKind.Axis1D, "roll bank");
        AddPart("X, roll (axis 0)", "Stick X axis 0", InputSource.ForJoyAxisIndex(0), ActionValueKind.Axis1D, "roll");
        AddPart("Y, pitch (axis 1)", "Stick Y axis 1", InputSource.ForJoyAxisIndex(1), ActionValueKind.Axis1D, "pitch");
        Add(Flight, "Twist, rudder (axis 2)", InputSource.ForJoyAxisIndex(2), ActionValueKind.Axis1D, "joystick yaw rudder twist z");
        AddPart("Left", "Twist left (axis 2 −)", InputSource.ForJoyAxisIndex(2, range: JoyAxisRange.Negative), ActionValueKind.Axis1D, "yaw rudder");
        AddPart("Right", "Twist right (axis 2 +)", InputSource.ForJoyAxisIndex(2, range: JoyAxisRange.Positive), ActionValueKind.Axis1D, "yaw rudder");
        Add(Flight, "Throttle (axis 3)", InputSource.ForJoyAxisIndex(3), ActionValueKind.Axis1D, "joystick throttle thrust slider hotas");
        AddPath(Flight, "Hat switch (2D)", "axis2d(pad:dpad_up, pad:dpad_down, pad:dpad_left, pad:dpad_right)", ActionValueKind.Axis2D, "joystick hat pov coolie");
        foreach (var (button, name) in new[] { (JoyButton.DpadUp, "Up"), (JoyButton.DpadDown, "Down"), (JoyButton.DpadLeft, "Left"), (JoyButton.DpadRight, "Right") })
            AddPart(name, $"Hat {name}", InputSource.ForJoyButton(button), ActionValueKind.Digital, "hat pov");
        Add(Flight, "Trigger (button 0)", InputSource.ForJoyButtonIndex(0), ActionValueKind.Digital, "joystick fire trigger");

        const string Wheel = "Joysticks and wheels/Racing wheel and pedals";
        Add(Wheel, "Steering (axis 0)", InputSource.ForJoyAxisIndex(0), ActionValueKind.Axis1D, "steer wheel racing driving");
        AddPart("Left", "Steer left (axis 0 −)", InputSource.ForJoyAxisIndex(0, range: JoyAxisRange.Negative), ActionValueKind.Axis1D, "steer wheel");
        AddPart("Right", "Steer right (axis 0 +)", InputSource.ForJoyAxisIndex(0, range: JoyAxisRange.Positive), ActionValueKind.Axis1D, "steer wheel");
        for (int axis = 1; axis <= 5; axis++)
        {
            Add(Wheel, $"Pedal on axis {axis}", InputSource.ForJoyAxisIndex(axis), ActionValueKind.Axis1D, "pedal accelerator gas throttle brake clutch wheel");
            AddPart("− half", $"Pedal axis {axis} −", InputSource.ForJoyAxisIndex(axis, range: JoyAxisRange.Negative), ActionValueKind.Axis1D, "pedal");
            AddPart("+ half", $"Pedal axis {axis} +", InputSource.ForJoyAxisIndex(axis, range: JoyAxisRange.Positive), ActionValueKind.Axis1D, "pedal");
        }

        // Every axis and button by number, for whatever the device has (sliders, dials, shifters, paddles).
        for (int axis = 0; axis < (int)JoyAxis.Max; axis++)
        {
            Add("Joysticks and wheels/Axes by number", $"Axis {axis}", InputSource.ForJoyAxisIndex(axis), ActionValueKind.Axis1D, "joystick wheel raw slider dial");
            AddPart("− half", $"Axis {axis} −", InputSource.ForJoyAxisIndex(axis, range: JoyAxisRange.Negative), ActionValueKind.Axis1D, "joystick wheel raw");
            AddPart("+ half", $"Axis {axis} +", InputSource.ForJoyAxisIndex(axis, range: JoyAxisRange.Positive), ActionValueKind.Axis1D, "joystick wheel raw");
        }
        for (int button = 0; button < 32; button++)
            Add("Joysticks and wheels/Buttons by number", $"Button {button}", InputSource.ForJoyButtonIndex(button), ActionValueKind.Digital, "joystick wheel raw paddle shifter gear");

        // Controllers by make and model: the same pad inputs under the names that controller gives them. A mapping chosen
        // here works on that family's pads only (a single Joy-Con, the Steam Deck and the Steam Controller: that model).
        foreach (var (top, family, models) in ControllerSections)
            foreach (var model in models)
            {
                DeviceModel info = null;
                foreach (var m in DeviceCatalog.Models)
                    if (m.Family == model) { info = m; break; }
                if (info == null) continue;
                var type = ControllerTypeSets.TypeOf(model);
                var set = ControllerTypeSets.FamilySetOf(type) == family && !OwnLayout(model) ? family : type;
                AddController($"{top}/{info.Name}", info, set);
            }

        void AddController(string group, DeviceModel model, ControllerTypes set)
        {
            var style = model.Style;
            var features = model.Features;
            string words = $"{model.Name} {group[..group.IndexOf('/')]} controller";
            void Control(string label, InputSource source, ActionValueKind kind, string keywords = "")
                => list.Add(new InputControlEntry(group, label, InputSourcePath.Format(source), kind, $"{words} {keywords}".Trim(), controllers: set));
            void Part(string label, string fullName, InputSource source, ActionValueKind kind)
            {
                var whole = list[^1].Parent.Length == 0 ? list[^1] : list.FindLast(e => e.Group == group && e.Path == list[^1].Parent);
                list.Add(new InputControlEntry(group, label, InputSourcePath.Format(source), kind, $"{fullName} {words}", whole.Path, set));
            }
            void Press(JoyButton button, string name = null)
                => Control(name ?? InputPrompts.JoyButtonName(button, style), InputSource.ForJoyButton(button), ActionValueKind.Digital,
                    $"{InputPrompts.JoyButtonName(button)} {button}");

            if (model.Family is ControllerFamily.JoyConLeft or ControllerFamily.JoyConRight)
            {
                // Held sideways: one stick, four face buttons by where they sit, SL and SR on top.
                Control("Stick", InputSource.ForJoyStick(JoyStickSide.Left), ActionValueKind.Axis2D, "thumbstick move");
                foreach (var (axis, range, name) in new[]
                {
                    (JoyAxis.LeftY, JoyAxisRange.Negative, "Up"), (JoyAxis.LeftY, JoyAxisRange.Positive, "Down"),
                    (JoyAxis.LeftX, JoyAxisRange.Negative, "Left"), (JoyAxis.LeftX, JoyAxisRange.Positive, "Right"),
                })
                    Part(name, $"Stick {name}", InputSource.ForJoyAxis(axis, range: range), ActionValueKind.Axis1D);
                Press(JoyButton.A, "Bottom button");
                Press(JoyButton.B, "Right button");
                Press(JoyButton.X, "Left button");
                Press(JoyButton.Y, "Top button");
                Press(JoyButton.LeftShoulder, "SL");
                Press(JoyButton.RightShoulder, "SR");
                Press(JoyButton.LeftStick, "Stick press");
                Press(JoyButton.Start, model.Family == ControllerFamily.JoyConLeft ? "− (menu)" : "+ (menu)");
                if (model.Family == ControllerFamily.JoyConLeft) Press(JoyButton.Misc1, "Capture");
                else Press(JoyButton.Guide, "Home");
                return;
            }

            foreach (var (side, x, y) in new[] { (JoyStickSide.Left, JoyAxis.LeftX, JoyAxis.LeftY), (JoyStickSide.Right, JoyAxis.RightX, JoyAxis.RightY) })
            {
                Control(side == JoyStickSide.Left ? "Left Stick" : "Right Stick", InputSource.ForJoyStick(side), ActionValueKind.Axis2D, "thumbstick");
                foreach (var (axis, range, name) in new[]
                {
                    (y, JoyAxisRange.Negative, "Up"), (y, JoyAxisRange.Positive, "Down"),
                    (x, JoyAxisRange.Negative, "Left"), (x, JoyAxisRange.Positive, "Right"),
                })
                    Part(name, InputPrompts.JoyAxisName(axis, range, style), InputSource.ForJoyAxis(axis, range: range), ActionValueKind.Axis1D);
                Part("X (left − / right +)", InputPrompts.JoyAxisName(x, style: style), InputSource.ForJoyAxis(x), ActionValueKind.Axis1D);
                Part("Y (up − / down +)", InputPrompts.JoyAxisName(y, style: style), InputSource.ForJoyAxis(y), ActionValueKind.Axis1D);
            }
            list.Add(new InputControlEntry(group, "D-Pad (2D axis)", InputSourcePath.Format(InputSourcePath.Parse("axis2d(pad:dpad_up, pad:dpad_down, pad:dpad_left, pad:dpad_right)")),
                ActionValueKind.Axis2D, $"{words} dpad", controllers: set));
            foreach (var (button, name) in new[] { (JoyButton.DpadUp, "Up"), (JoyButton.DpadDown, "Down"), (JoyButton.DpadLeft, "Left"), (JoyButton.DpadRight, "Right") })
                Part(name, InputPrompts.JoyButtonName(button, style), InputSource.ForJoyButton(button), ActionValueKind.Digital);
            foreach (var button in new[] { JoyButton.A, JoyButton.B, JoyButton.X, JoyButton.Y, JoyButton.LeftShoulder, JoyButton.RightShoulder })
                Press(button);
            foreach (var axis in new[] { JoyAxis.TriggerLeft, JoyAxis.TriggerRight })
                Control(InputPrompts.JoyAxisName(axis, style: style), InputSource.ForJoyAxis(axis), ActionValueKind.Axis1D, $"{InputPrompts.JoyAxisName(axis)} trigger");
            Press(JoyButton.LeftStick);
            Press(JoyButton.RightStick);
            // The menu buttons are called differently on older models.
            var (back, start) = model.Family switch
            {
                ControllerFamily.PlayStation4 => ("Share", "Options"),
                ControllerFamily.PlayStation3 => ("Select", "Start"),
                ControllerFamily.Xbox360 => ("Back", "Start"),
                _ => ((string)null, (string)null),
            };
            Press(JoyButton.Back, back);
            Press(JoyButton.Start, start);
            Press(JoyButton.Guide);
            bool misc = (features & (ControllerFeatures.ShareButton | ControllerFeatures.Microphone)) != 0 || model.Family == ControllerFamily.JoyConPair;
            if (misc) Press(JoyButton.Misc1, model.Family == ControllerFamily.PlayStation5 || model.Family == ControllerFamily.PlayStation5Edge ? "Mute" : null);
            if ((features & ControllerFeatures.BackButtons) != 0)
            {
                // Two back buttons on the DualSense Edge and the Steam Controller, four on the others.
                int paddles = model.Family is ControllerFamily.PlayStation5Edge or ControllerFamily.SteamController ? 2 : 4;
                foreach (var paddle in new[] { JoyButton.Paddle1, JoyButton.Paddle2, JoyButton.Paddle3, JoyButton.Paddle4 }[..paddles])
                    Press(paddle);
            }
            if ((features & ControllerFeatures.Touchpad) != 0)
            {
                Press(JoyButton.Touchpad);
                Control("Touchpad Finger", InputSource.ForJoyTouchpad(TouchpadChannel.Position), ActionValueKind.Axis2D, "touchpad position");
                Control("Touchpad Second Finger", InputSource.ForJoyTouchpad(TouchpadChannel.SecondPosition), ActionValueKind.Axis2D, "touchpad position");
                Control("Touchpad Fingers Down", InputSource.ForJoyTouchpad(TouchpadChannel.Fingers), ActionValueKind.Axis1D, "touchpad count");
            }
            if ((features & ControllerFeatures.MotionSensors) != 0)
                foreach (var sensor in new[] { MotionSensor.Gyroscope, MotionSensor.Accelerometer, MotionSensor.Gravity, MotionSensor.Orientation })
                    Control(Spaced(sensor.ToString()), InputSource.ForMotion(sensor, SourceKey.AnyDevice), SensorKind(sensor), "gyro tilt motion");
        }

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

        // An eye tracker through EyeTrackerBackend (device type "eye").
        string eye = EyeTrackerBackend.DeviceType;
        AddPath("Eye tracker", "Gaze (0…1 on the screen)", $"@{eye}:gaze", ActionValueKind.Axis2D, "eye look dwell");
        AddPath("Eye tracker", "Gaze, centred (−1…1)", $"@{eye}:gaze_centered", ActionValueKind.Axis2D, "eye look");
        AddPath("Eye tracker", "Gaze in pixels", $"@{eye}:gaze_pixels", ActionValueKind.Axis2D, "eye look viewport");
        AddPath("Eye tracker", "Gaze known", $"@{eye}:gaze_valid", ActionValueKind.Digital, "eye valid");
        AddPath("Eye tracker", "User present", $"@{eye}:present", ActionValueKind.Digital, "eye presence");
        AddPath("Eye tracker", "Head position", $"@{eye}:head/position", ActionValueKind.Axis3D, "head tracking");
        AddPath("Eye tracker", "Head orientation", $"@{eye}:head/orientation", ActionValueKind.Quaternion, "head tracking");
        AddPath("Eye tracker", "Head rotation", $"@{eye}:head/rotation", ActionValueKind.Euler, "head tracking");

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
