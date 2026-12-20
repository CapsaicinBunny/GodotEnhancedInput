using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// One input a picker can offer: where it sits (<see cref="Group"/>, "Gamepad/Generic/Triggers"), what people call it,
/// its source path, the kind of value it gives, and the control it is part of (<see cref="Parent"/>: the
/// directions and axes of a stick, the buttons of the d-pad, the notches of the wheel).
/// </summary>
public sealed class InputControlEntry
{
    /// <summary>Describes an entry.</summary>
    public InputControlEntry(string group, string label, string path, ActionValueKind kind, string keywords = "", string parent = "",
        ControllerFamilies controllers = ControllerFamilies.None)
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
    public ControllerFamilies Controllers { get; }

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
    public bool IsSingle => _isSingle ??= ReadIsSingle(Path);

    // Parsed only to read its kind, then released (not left for the .NET finalizer).
    private static bool ReadIsSingle(string path)
    {
        var source = InputSourcePath.ParseOrNull(path);
        if (source == null) return false;
        try { return source.Kind is not (SourceKind.None or SourceKind.Composite or SourceKind.KeyAxis1D or SourceKind.KeyAxis2D); }
        finally { InputSourcePath.ReleaseTemporary(source); }
    }

    private bool? _isSingle;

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
/// given pad, finger or backend device (<c>pad[2]:a</c>, <c>@wheel[0]:steering</c>) are left out: type those.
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

    private const string XRNoteDetail = "The controller is told by its OpenXR interaction profile. Its controls are named as in Godot's "
        + "default OpenXR action map (trigger, grip, primary…); with an action map of your own, use its action names from XR > Generic. "
        + "A mapping chosen here works on this controller only, so each controller can put a different action on the same control.";

    /// <summary>
    /// A note for a group, by group name: <c>Short</c> fits on one line of a list, <c>Detail</c> says the rest (a tooltip).
    /// </summary>
    public static IReadOnlyDictionary<string, (string Short, string Detail)> GroupNotes { get; } = new Dictionary<string, (string, string)>
    {
        ["Joysticks and wheels"] = ("Numbers vary by device: Listen finds the one you move.",
            "Godot reads joysticks, wheels and pedals as joypads with numbered axes and buttons, and which control is which "
            + "depends on the hardware. The names here are the usual layout. Listen finds the one you move, the Devices "
            + "workspace shows them all, and a device profile can name them for prompts."),
        ["Gamepad/Xbox"] = ("Works on every Xbox pad: Series X|S, One, 360, Elite.",
            "The Xbox Series X|S controller's buttons; older Xbox pads have the same ones (Share is the Series X|S's, P1 to P4 the "
            + "Elite's). A mapping chosen here works on Xbox pads only (and Steam Input's pad, which presents itself as one), so "
            + "PlayStation or Nintendo mappings can put other actions on the same buttons. Choose from Gamepad > Generic for any controller."),
        ["Gamepad/PlayStation"] = ("Works on every PlayStation pad: DualSense, DualShock 4 and 3.",
            "The DualSense's buttons; the DualShock 4 and 3 have the same ones (Create is the DualShock 4's Share and the 3's "
            + "Select). A mapping chosen here works on PlayStation pads only, so Xbox or Nintendo mappings can put other actions on "
            + "the same buttons. Choose from Gamepad > Generic for any controller."),
        ["Gamepad/Nintendo Switch"] = ("Works on Switch 2 and Switch pads: Pro Controllers, Joy-Cons.",
            "The Switch 2 Pro Controller's buttons; Switch pads and Joy-Cons have the same ones, without C, GL and GR (B is the "
            + "bottom face button). A mapping chosen here works on Nintendo pads only. Choose from Gamepad > Generic for any controller."),
        ["Gamepad/Steam Deck"] = ("Works on the Steam Deck only.",
            "The Steam Deck's own controls, with L4, L5, R4 and R5 on the back. A mapping chosen here works on the Steam Deck only."),
        ["XR/Meta Quest"] = ("Works on Meta Quest Touch controllers only.", XRNoteDetail),
        ["XR/Valve Index"] = ("Works on Valve Index controllers only.", XRNoteDetail),
        ["XR/Vive"] = ("Works on Vive controllers only.", XRNoteDetail),
        ["XR/Windows Mixed Reality"] = ("Works on Mixed Reality controllers only.", XRNoteDetail),
        ["MIDI"] = ("Needs MidiInputBackend (it opens the MIDI inputs).",
            "Add EnhancedInput.Instance.AddBackend(new MidiInputBackend()). Notes give their velocity (0…1) while held, controllers "
            + "0…1, pitch bend −1…1. These read any channel; ch1/ to ch16/ in a path read one (the drums are channel 10's)."),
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

    /// <summary>
    /// The first entry with this path, in any spelling of it (compared as <see cref="InputSourcePath.Format"/> writes it:
    /// "pad:lt" finds "pad:trigger_left"; names a project chooses keep their case), or null.
    /// </summary>
    public static InputControlEntry Find(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        string canonical = InputSourcePath.Canonical(path) ?? path;
        foreach (var entry in Entries)
            if (string.Equals(entry.Path, canonical, StringComparison.Ordinal)) return entry;
        return null;
    }

    private static readonly Key[] ArrowKeys = { Key.Up, Key.Down, Key.Left, Key.Right };

    // The makes listed after Gamepad: each its newest controller's controls, named its way, for every controller of the make.
    // Back and Start keep their older names in the label where they differ; the extras say which model has them.
    private static readonly (string Top, ControllerFamilies Set, JoypadStyle Style, string Older, string Back, string Start, bool Touchpad,
        (JoyButton Button, string Name)[] Extras)[] ControllerSections =
    {
        ("Gamepad/Xbox", ControllerSets.Xbox, JoypadStyle.Xbox, "xbox series x s one 360 elite", "View / Back", "Menu / Start", false,
            new[] { (JoyButton.Misc1, "Share (Series X|S)"), (JoyButton.Paddle1, "P1 (Elite)"), (JoyButton.Paddle3, "P2 (Elite)"),
                (JoyButton.Paddle2, "P3 (Elite)"), (JoyButton.Paddle4, "P4 (Elite)") }),
        ("Gamepad/PlayStation", ControllerSets.PlayStation, JoypadStyle.PlayStation, "dualsense dualshock ps5 ps4 ps3 edge sony", "Create / Share", "Options", true,
            new[] { (JoyButton.Misc1, "Mute"), (JoyButton.Paddle1, "Right Back Button (Edge)"), (JoyButton.Paddle2, "Left Back Button (Edge)") }),
        ("Gamepad/Nintendo Switch", ControllerSets.Nintendo, JoypadStyle.Nintendo, "switch 2 pro joy-con joycon nintendo", null, null, false,
            new[] { (JoyButton.Misc1, "Capture"), (JoyButton.Misc2, "C (Switch 2)"), (JoyButton.Paddle1, "GR (Switch 2 Pro)"), (JoyButton.Paddle2, "GL (Switch 2 Pro)") }),
        ("Gamepad/Steam Deck", ControllerFamilies.SteamDeck, JoypadStyle.SteamDeck, "steam deck valve handheld", null, null, false,
            new[] { (JoyButton.Misc1, "Quick Access"), (JoyButton.Paddle2, "L4"), (JoyButton.Paddle4, "L5"), (JoyButton.Paddle1, "R4"), (JoyButton.Paddle3, "R5") }),
    };

    // The VR controllers listed under XR, each with its controls by the names of Godot's default OpenXR action map.
    private const ActionValueKind Button = ActionValueKind.Digital, Analog = ActionValueKind.Axis1D, Vector = ActionValueKind.Axis2D;

    private static readonly (string Group, ControllerFamilies Set, string Words, (string Control, string Label, ActionValueKind Kind)[] Controls)[] XRSections =
    {
        ("XR/Meta Quest", ControllerFamilies.MetaTouch, "meta quest oculus touch", new[]
        {
            ("trigger", "Trigger", Analog), ("trigger_touch", "Trigger Touch", Button), ("grip", "Grip", Analog),
            ("primary", "Thumbstick", Vector), ("primary_click", "Thumbstick Press", Button), ("primary_touch", "Thumbstick Touch", Button),
            ("ax_button", "A / X", Button), ("ax_touch", "A / X Touch", Button), ("by_button", "B / Y", Button), ("by_touch", "B / Y Touch", Button),
            ("menu_button", "Menu", Button),
        }),
        ("XR/Valve Index", ControllerFamilies.ValveIndex, "valve index knuckles", new[]
        {
            ("trigger", "Trigger", Analog), ("trigger_click", "Trigger Click", Button), ("trigger_touch", "Trigger Touch", Button),
            ("grip", "Grip", Analog), ("grip_force", "Grip Force", Analog),
            ("primary", "Thumbstick", Vector), ("primary_click", "Thumbstick Press", Button), ("primary_touch", "Thumbstick Touch", Button),
            ("secondary", "Trackpad", Vector), ("secondary_click", "Trackpad Press", Button), ("secondary_touch", "Trackpad Touch", Button),
            ("ax_button", "A", Button), ("ax_touch", "A Touch", Button), ("by_button", "B", Button), ("by_touch", "B Touch", Button),
        }),
        ("XR/Vive", ControllerFamilies.ViveController, "htc vive wand", new[]
        {
            ("trigger", "Trigger", Analog), ("trigger_click", "Trigger Click", Button), ("grip_click", "Grip", Button),
            ("primary", "Trackpad", Vector), ("primary_click", "Trackpad Press", Button), ("primary_touch", "Trackpad Touch", Button),
            ("menu_button", "Menu", Button),
        }),
        ("XR/Windows Mixed Reality", ControllerFamilies.MixedReality, "wmr windows mixed reality motion", new[]
        {
            ("trigger", "Trigger", Analog), ("grip_click", "Grip", Button),
            ("primary", "Thumbstick", Vector), ("primary_click", "Thumbstick Press", Button),
            ("secondary", "Trackpad", Vector), ("secondary_click", "Trackpad Press", Button), ("secondary_touch", "Trackpad Touch", Button),
            ("menu_button", "Menu", Button),
        }),
    };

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

    // Every source made here exists only to be written as its entry's path: each is released right after (through
    // FormatTemporary), so building the catalog leaves none of them for the .NET finalizer.
    private static List<InputControlEntry> Build()
    {
        var list = new List<InputControlEntry>();
        var listedKeys = new HashSet<Key>();
        void Add(string group, string label, InputSource source, ActionValueKind kind, string keywords = "")
            => list.Add(new InputControlEntry(group, label, InputSourcePath.FormatTemporary(source), kind, keywords));
        // A part of the control added last ("Up" of the left stick), found by its full name too.
        void AddPart(string label, string fullName, InputSource source, ActionValueKind kind, string keywords = "")
        {
            var whole = list[^1].Parent.Length == 0 ? list[^1] : list.FindLast(e => e.Group == list[^1].Group && e.Path == list[^1].Parent);
            list.Add(new InputControlEntry(whole.Group, label, InputSourcePath.FormatTemporary(source), kind, $"{fullName} {keywords}".Trim(), whole.Path));
        }
        // Written back the way Format writes it (canonical: "pad:lt" is "pad:trigger_left"), so the current input is found.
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
        Add("Mouse/Movement and wheel", "Mouse Movement", InputSource.ForMouseMotion(), ActionValueKind.Axis2D, "viewport motion delta");
        Add("Mouse/Movement and wheel", "Mouse Movement (Screen)", InputSource.ForMouseScreenMotion(), ActionValueKind.Axis2D, "unscaled motion delta aim look");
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
            Add("Gamepad/Generic/Sticks and d-pad", side == JoyStickSide.Left ? "Left Stick" : "Right Stick", InputSource.ForJoyStick(side), ActionValueKind.Axis2D, keywords);
            foreach (var (axis, range, name) in new[]
            {
                (y, JoyAxisRange.Negative, "Up"), (y, JoyAxisRange.Positive, "Down"),
                (x, JoyAxisRange.Negative, "Left"), (x, JoyAxisRange.Positive, "Right"),
            })
                AddPart(name, InputPrompts.JoyAxisName(axis, range), InputSource.ForJoyAxis(axis, range: range), ActionValueKind.Axis1D, "direction half axis");
            AddPart("X (left − / right +)", InputPrompts.JoyAxisName(x), InputSource.ForJoyAxis(x), ActionValueKind.Axis1D, "horizontal axis");
            AddPart("Y (up − / down +)", InputPrompts.JoyAxisName(y), InputSource.ForJoyAxis(y), ActionValueKind.Axis1D, "vertical axis");
        }
        AddPath("Gamepad/Generic/Sticks and d-pad", "D-Pad (2D axis)", "axis2d(pad:dpad_up, pad:dpad_down, pad:dpad_left, pad:dpad_right)", ActionValueKind.Axis2D, "dpad movement arcade lever");
        foreach (var (button, name) in new[] { (JoyButton.DpadUp, "Up"), (JoyButton.DpadDown, "Down"), (JoyButton.DpadLeft, "Left"), (JoyButton.DpadRight, "Right") })
            AddPart(name, InputPrompts.JoyButtonName(button), InputSource.ForJoyButton(button), ActionValueKind.Digital, $"{button} dpad button");
        AddButton("Gamepad/Generic/Sticks and d-pad", JoyButton.LeftStick);
        AddButton("Gamepad/Generic/Sticks and d-pad", JoyButton.RightStick);
        foreach (var axis in new[] { JoyAxis.TriggerLeft, JoyAxis.TriggerRight })
            Add("Gamepad/Generic/Triggers", WithFamilies(InputPrompts.JoyAxisName(axis), s => InputPrompts.JoyAxisName(axis, style: s)), InputSource.ForJoyAxis(axis), ActionValueKind.Axis1D, axis == JoyAxis.TriggerLeft ? "lt" : "rt");
        foreach (var button in new[] { JoyButton.A, JoyButton.B, JoyButton.X, JoyButton.Y })
            AddButton("Gamepad/Generic/Face buttons", button);
        foreach (var button in new[] { JoyButton.LeftShoulder, JoyButton.RightShoulder })
            AddButton("Gamepad/Generic/Shoulders", button);
        foreach (var button in new[] { JoyButton.Start, JoyButton.Back, JoyButton.Guide, JoyButton.Misc1 })
            AddButton("Gamepad/Generic/Menu buttons", button);
        foreach (var button in new[] { JoyButton.Paddle1, JoyButton.Paddle2, JoyButton.Paddle3, JoyButton.Paddle4 })
            AddButton("Gamepad/Generic/Back paddles", button);
        AddButton("Gamepad/Generic/Touchpad", JoyButton.Touchpad);
        Add("Gamepad/Generic/Touchpad", "Finger Position", InputSource.ForJoyTouchpad(TouchpadChannel.Position), ActionValueKind.Axis2D);
        Add("Gamepad/Generic/Touchpad", "Second Finger Position", InputSource.ForJoyTouchpad(TouchpadChannel.SecondPosition), ActionValueKind.Axis2D);
        Add("Gamepad/Generic/Touchpad", "Pressure", InputSource.ForJoyTouchpad(TouchpadChannel.Pressure), ActionValueKind.Axis1D);
        Add("Gamepad/Generic/Touchpad", "Second Finger Pressure", InputSource.ForJoyTouchpad(TouchpadChannel.SecondPressure), ActionValueKind.Axis1D);
        Add("Gamepad/Generic/Touchpad", "Fingers Down", InputSource.ForJoyTouchpad(TouchpadChannel.Fingers), ActionValueKind.Axis1D, "count");
        foreach (var sensor in Enum.GetValues<MotionSensor>())
            Add("Gamepad/Generic/Motion sensors", NameStyle.TitleWords(sensor.ToString()), InputSource.ForMotion(sensor, SourceKey.AnyDevice), SensorKind(sensor), "gyro tilt imu");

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

        // One section per make: every control of its newest controller, under that controller's names. Older controllers of
        // the make have the same buttons (minus the newest extras), so the mapping works on all of them; it is limited to
        // that make's pads, so another make can put a different action on the same button.
        foreach (var section in ControllerSections) AddController(section);

        void AddController((string Top, ControllerFamilies Set, JoypadStyle Style, string Older, string Back, string Start, bool Touchpad,
            (JoyButton Button, string Name)[] Extras) section)
        {
            var (group, set, style, older, _, _, _, _) = section;
            string words = $"{group} {older} controller";
            void Control(string label, InputSource source, ActionValueKind kind, string keywords = "")
                => list.Add(new InputControlEntry(group, label, InputSourcePath.FormatTemporary(source), kind, $"{words} {keywords}".Trim(), controllers: set));
            void Part(string label, string fullName, InputSource source, ActionValueKind kind)
            {
                var whole = list[^1].Parent.Length == 0 ? list[^1] : list.FindLast(e => e.Group == group && e.Path == list[^1].Parent);
                list.Add(new InputControlEntry(group, label, InputSourcePath.FormatTemporary(source), kind, $"{fullName} {words}", whole.Path, set));
            }
            void Press(JoyButton button, string name = null)
                => Control(name ?? InputPrompts.JoyButtonName(button, style), InputSource.ForJoyButton(button), ActionValueKind.Digital,
                    $"{InputPrompts.JoyButtonName(button)} {button}");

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
            list.Add(new InputControlEntry(group, "D-Pad (2D axis)", InputSourcePath.FormatTemporary(InputSourcePath.Parse("axis2d(pad:dpad_up, pad:dpad_down, pad:dpad_left, pad:dpad_right)")),
                ActionValueKind.Axis2D, $"{words} dpad", controllers: set));
            foreach (var (button, name) in new[] { (JoyButton.DpadUp, "Up"), (JoyButton.DpadDown, "Down"), (JoyButton.DpadLeft, "Left"), (JoyButton.DpadRight, "Right") })
                Part(name, InputPrompts.JoyButtonName(button, style), InputSource.ForJoyButton(button), ActionValueKind.Digital);
            foreach (var button in new[] { JoyButton.A, JoyButton.B, JoyButton.X, JoyButton.Y, JoyButton.LeftShoulder, JoyButton.RightShoulder })
                Press(button);
            foreach (var axis in new[] { JoyAxis.TriggerLeft, JoyAxis.TriggerRight })
                Control(InputPrompts.JoyAxisName(axis, style: style), InputSource.ForJoyAxis(axis), ActionValueKind.Axis1D, $"{InputPrompts.JoyAxisName(axis)} trigger");
            Press(JoyButton.LeftStick);
            Press(JoyButton.RightStick);
            Press(JoyButton.Back, section.Back);
            Press(JoyButton.Start, section.Start);
            Press(JoyButton.Guide);
            foreach (var (button, name) in section.Extras) Press(button, name);
            if (section.Touchpad)
            {
                Press(JoyButton.Touchpad);
                Control("Touchpad Finger", InputSource.ForJoyTouchpad(TouchpadChannel.Position), ActionValueKind.Axis2D, "touchpad position");
                Control("Touchpad Second Finger", InputSource.ForJoyTouchpad(TouchpadChannel.SecondPosition), ActionValueKind.Axis2D, "touchpad position");
                Control("Touchpad Fingers Down", InputSource.ForJoyTouchpad(TouchpadChannel.Fingers), ActionValueKind.Axis1D, "touchpad count");
            }
            // Every make's newest controller has motion sensors, except Xbox's.
            if (style != JoypadStyle.Xbox)
                foreach (var sensor in new[] { MotionSensor.Gyroscope, MotionSensor.Accelerometer, MotionSensor.Gravity, MotionSensor.Orientation })
                    Control(NameStyle.TitleWords(sensor.ToString()), InputSource.ForMotion(sensor, SourceKey.AnyDevice), SensorKind(sensor), "gyro tilt motion");
        }

        // MIDI, through MidiInputBackend: notes by octave (middle C is C4), controllers, drums on channel 10, the rest.
        DeviceControlEntries();
        void DeviceControlEntries()
        {
            string midi = MidiInputBackend.DeviceType;
            InputSource Midi(string control) => InputSource.ForDeviceControl(midi, control);
            for (int note = 0; note < 128; note++)
                Add($"MIDI/Notes/Octave {note / 12 - 1}", $"{MidiInputBackend.NoteName(note)} ({note})", Midi($"note/{note}"), ActionValueKind.Axis1D,
                    $"midi key note piano velocity {note}");
            for (int number = 0; number < 128; number++)
            {
                string name = MidiInputBackend.ControllerName(number);
                Add("MIDI/Controllers", name == null ? $"CC {number}" : $"{name} (CC {number})", Midi($"cc/{number}"), ActionValueKind.Axis1D,
                    $"midi cc control change knob fader slider {number}");
            }
            for (int note = 35; note <= 59; note++)
                if (MidiInputBackend.DrumName(note) is { } drum)
                    Add("MIDI/Drums (channel 10)", $"{drum} ({note})", Midi($"ch10/note/{note}"), ActionValueKind.Axis1D, "midi drum pad percussion kit");
            Add("MIDI/Other", "Pitch Bend", Midi("pitch_bend"), ActionValueKind.Axis1D, "midi pitch wheel bend");
            Add("MIDI/Other", "Pressure (aftertouch)", Midi("pressure"), ActionValueKind.Axis1D, "midi channel pressure aftertouch");
            Add("MIDI/Other", "Program", Midi("program"), ActionValueKind.Integer, "midi program change preset instrument patch");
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
            Add("Device sensors", NameStyle.TitleWords(sensor.ToString()), InputSource.ForMotion(sensor), SensorKind(sensor), "phone tablet handheld tilt");

        // XR, by the names XR runtimes use.
        foreach (var (control, label, kind) in new[]
        {
            ("trigger", "Trigger", ActionValueKind.Axis1D), ("grip", "Grip", ActionValueKind.Axis1D),
            ("primary", "Thumbstick", ActionValueKind.Axis2D), ("primary_click", "Thumbstick Press", ActionValueKind.Digital),
            ("secondary_click", "Secondary Press", ActionValueKind.Digital), ("ax_button", "A / X Button", ActionValueKind.Digital),
            ("by_button", "B / Y Button", ActionValueKind.Digital), ("menu_button", "Menu Button", ActionValueKind.Digital),
        })
            Add("XR/Generic/Controllers", label, InputSource.ForDeviceControl(XRInputBackend.DeviceType, control), kind, "vr ar controller");
        foreach (var pose in new[] { "aim", "grip", "palm" })
        {
            AddPath("XR/Generic/Poses", $"{NameStyle.TitleWords(pose)} pose", $"pose(@{XRInputBackend.DeviceType}:{pose}/*)", ActionValueKind.Pose3D, "vr ar tracking");
            AddPath("XR/Generic/Poses", $"{NameStyle.TitleWords(pose)} orientation", $"@{XRInputBackend.DeviceType}:{pose}/orientation", ActionValueKind.Quaternion, "vr ar rotation");
            AddPath("XR/Generic/Poses", $"{NameStyle.TitleWords(pose)} position", $"@{XRInputBackend.DeviceType}:{pose}/position", ActionValueKind.Axis3D, "vr ar");
        }
        AddPath("XR/Generic/Poses", "Aim ray", $"ray(@{XRInputBackend.DeviceType}:aim/*)", ActionValueKind.Ray3D, "vr ar pointer laser");
        AddPath("XR/Generic/Hands and body", "Hand (skeleton)", $"@{XRInputBackend.DeviceType}:hand", ActionValueKind.Skeleton, "vr ar hand tracking");
        AddPath("XR/Generic/Hands and body", "Pinch", $"@{XRInputBackend.DeviceType}:hand/pinch", ActionValueKind.Axis1D, "vr ar hand tracking");
        AddPath("XR/Generic/Hands and body", "Grab", $"@{XRInputBackend.DeviceType}:hand/grab", ActionValueKind.Axis1D, "vr ar hand tracking fist");
        AddPath("XR/Generic/Hands and body", "Body (skeleton)", $"@{XRInputBackend.DeviceType}:body", ActionValueKind.Skeleton, "vr ar body tracking");
        AddPath("XR/Generic/Hands and body", "Eye Gaze", $"@{XRInputBackend.DeviceType}:eyes/gaze", ActionValueKind.Axis2D, "vr ar eye tracking");

        // VR controllers by make: their controls under their own names (Godot's default OpenXR action map). A mapping chosen
        // there works on that controller only.
        foreach (var (group, set, words, controls) in XRSections)
            foreach (var (control, label, kind) in controls)
                list.Add(new InputControlEntry(group, label, InputSourcePath.FormatTemporary(InputSource.ForDeviceControl(XRInputBackend.DeviceType, control)), kind,
                    $"{words} vr controller {control}", controllers: set));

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
}
