using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A short text form for sources, for configuration files, consoles, tests and tools — device-independent
/// where possible ("pad:a" is the bottom face button of whichever pad the user uses).
/// <code>
/// key:space          physical key        keycode:a / keylabel:a   by key code / printed label
/// key:left_shift  key:right_ctrl  key:left_alt  key:right_meta   one side only (key:shift: either)
/// wasd  arrows       the usual four-key movement (keys:w/s/a/d, keys:up/down/left/right)
/// keys:a/d           two keys, one axis  keys:w/s/a/d             four keys, up/down/left/right
/// mouse:left         mouse button        mouse:wheel_up           a wheel notch as a button
/// mouse:motion  mouse:position  mouse:wheel
/// pad:a  pad2:a      button (any pad / pad 2)    pad:button12     button by number
/// pad:left_stick_press  pad:r3                     a stick pressed in (pad:left_stick is the stick itself)
/// pad:left_x  pad:left_y-  pad:axis7+            axis, half axis, axis by number
/// pad:left_stick  pad:right_stick                pad:gyroscope    a pad's motion sensor
/// device:gyroscope   the handheld device's sensor
/// touch:pressed  touch1:drag  pen:pressure  inputmap:jump  virtual:touch_move
/// touch:contact  touch2:contact  touch:count  pen:sample           structured samples (contacts, pens)
/// pose(@xr:aim)  pose(@xr:grip/position, @xr:grip/orientation)  pose2d(virtual:p, virtual:h)   poses, one device
/// ray(@xr:aim)  ray(mouse:position)  ray(virtual:origin, virtual:dir)                         rays
/// @xr:hand  @xr:body  skeleton(@xr1:hand)                                               skeletons (Skeleton actions)
/// @wheel:steering  @xr1:trigger                  control of a backend device (type, index)
/// key:ctrl + key:s   held modifiers then a value      mouse:left | pad:rt   the strongest of several
/// axis1d(pad:lt, pad:rt)   axis2d(pad:dpad_up, pad:dpad_down, pad:dpad_left, pad:dpad_right)
/// axis3d(key:a, key:d, key:q, key:e, key:w, key:s)       −X, +X, −Y, +Y, −Z, +Z (axis4d: then −W, +W)
/// axis2d(key:w, none, key:a, key:d)                      a part not set yet
/// none
/// </code>
/// Names are case- and underscore-insensitive versions of Godot's enum names.
/// </summary>
public static class InputSourcePath
{
    /// <summary>Parses a path; throws <see cref="FormatException"/> when it is not one.</summary>
    public static InputSource Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new FormatException("empty source path");
        return ParseExpression(text.Trim());
    }

    /// <summary>Parses a path, or returns null when it is not one.</summary>
    public static InputSource ParseOrNull(string text)
    {
        try { return Parse(text); }
        catch (FormatException) { return null; }
    }

    /// <summary>
    /// How deep a path may nest before it is refused (a <see cref="FormatException"/>): far past what users read
    /// (<see cref="InputSource.MaxCompositeDepth"/>, which the validator reports), so only a hostile or broken path is
    /// refused, and never by overflowing the stack.
    /// </summary>
    internal const int MaxParseDepth = 64;

    [ThreadStatic] private static int _depth;

    private static InputSource ParseExpression(string text)
    {
        if (_depth >= MaxParseDepth) throw new FormatException($"the path nests deeper than {MaxParseDepth} levels");
        _depth++;
        try { return ParseExpressionCore(text); }
        finally { _depth--; }
    }

    private static InputSource ParseExpressionCore(string text)
    {
        var anyOf = SplitTopLevel(text, '|');
        if (anyOf.Count > 1) return InputSource.Composite(CompositeMode.AnyOf, anyOf.ConvertAll(ParseExpression).ToArray());
        var withModifiers = SplitTopLevel(text, '+');
        if (withModifiers.Count > 1 && !LooksLikeHalfAxis(text)) return InputSource.Composite(CompositeMode.WithModifiers, withModifiers.ConvertAll(ParseExpression).ToArray());
        return ParseSingle(text.Trim());
    }

    // "pad:left_x+" ends with '+', which is a half axis, not a composite.
    private static bool LooksLikeHalfAxis(string text) => SplitTopLevel(text.TrimEnd('+'), '+').Count == 1;

    private static List<string> SplitTopLevel(string text, char separator)
    {
        var parts = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (c == separator && depth == 0)
            {
                // A '+' directly after an axis name (no space before it) is a half-axis suffix when nothing but the
                // end, another '+' (Format's " + " after a half axis: "pad:left_x+ + key:a") or a name follows at once.
                if (separator == '+' && i > 0 && text[i - 1] != ' ')
                {
                    int next = i + 1;
                    while (next < text.Length && text[next] == ' ') next++;
                    if (next >= text.Length || next == i + 1 || text[next] == '+') continue;
                }
                parts.Add(text.Substring(start, i - start).Trim());
                start = i + 1;
            }
        }
        parts.Add(text.Substring(start).Trim());
        parts.RemoveAll(string.IsNullOrEmpty);
        return parts;
    }

    private static readonly (string Name, CompositeMode Mode, int Parts)[] AxisComposites =
    {
        ("axis1d", CompositeMode.Axis1D, 2), ("axis2d", CompositeMode.Axis2D, 4), ("axis3d", CompositeMode.Axis3D, 6), ("axis4d", CompositeMode.Axis4D, 8),
    };

    private static readonly (string Name, CompositeMode Mode)[] SampleComposites =
    {
        ("pose2d", CompositeMode.Pose2D), ("pose", CompositeMode.Pose), ("ray", CompositeMode.Ray),
    };

    private static InputSource ParseSingle(string text)
    {
        // skeleton(@xr:hand) is the backend control itself (the skeleton rides on it).
        if (text.StartsWith("skeleton(", StringComparison.OrdinalIgnoreCase))
        {
            if (!text.EndsWith(")")) throw new FormatException($"missing ')' in '{text}'");
            var inner = ParseExpression(text.Substring(9, text.Length - 10).Trim());
            if (inner.Kind != SourceKind.DeviceControl) throw new FormatException($"'{text}' needs a backend control (skeleton(@xr:hand))");
            return inner;
        }
        if (text.Equals("none", StringComparison.OrdinalIgnoreCase)) return InputSource.Nothing();
        if (text.Equals("wasd", StringComparison.OrdinalIgnoreCase)) return InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D);
        if (text.Equals("arrows", StringComparison.OrdinalIgnoreCase)) return InputSource.ForKeyAxis2D(Key.Up, Key.Down, Key.Left, Key.Right);

        foreach (var (name, mode, count) in AxisComposites)
        {
            if (!text.StartsWith(name + "(", StringComparison.OrdinalIgnoreCase)) continue;
            if (!text.EndsWith(")")) throw new FormatException($"missing ')' in '{text}'");
            var inner = text.Substring(name.Length + 1, text.Length - name.Length - 2);
            var parts = SplitTopLevel(inner, ',').ConvertAll(ParseExpression);
            if (parts.Count != count) throw new FormatException($"'{text}' needs {count} parts");
            return InputSource.Composite(mode, parts.ToArray());
        }

        foreach (var (name, mode) in SampleComposites)
        {
            if (!text.StartsWith(name + "(", StringComparison.OrdinalIgnoreCase)) continue;
            if (!text.EndsWith(")")) throw new FormatException($"missing ')' in '{text}'");
            var inner = text.Substring(name.Length + 1, text.Length - name.Length - 2);
            var parts = SplitTopLevel(inner, ',').ConvertAll(ParseExpression);
            if (parts.Count == 0 || parts.Count > 4) throw new FormatException($"'{text}' needs 1 to 4 parts");
            if (mode == CompositeMode.Ray && parts.Count > 2) throw new FormatException($"'{text}': a ray has an origin and a direction (1 or 2 parts)");
            // pose(@xr:aim), ray(@xr:aim): the parts of a backend pose.
            if (parts.Count == 1 && parts[0].Kind == SourceKind.DeviceControl && mode != CompositeMode.Pose2D)
                return mode == CompositeMode.Ray
                    ? InputSource.Ray(parts[0].DeviceType, parts[0].ControlName, parts[0].Device)
                    : InputSource.Pose(parts[0].DeviceType, parts[0].ControlName, parts[0].Device);
            return InputSource.Composite(mode, parts.ToArray());
        }

        int colon = text.IndexOf(':');
        if (colon <= 0) throw new FormatException($"'{text}' is not a source path (expected device:control)");
        string head = text.Substring(0, colon).Trim().ToLowerInvariant();
        string control = text.Substring(colon + 1).Trim();
        if (control.Length == 0) throw new FormatException($"'{text}' has no control");

        if (head.StartsWith("@"))
        {
            var (type, index) = SplitIndex(head.Substring(1));
            return InputSource.ForDeviceControl(type, control, index);
        }

        var (device, number) = SplitIndex(head);
        switch (device)
        {
            case "key": return ParseKey(control, KeyMatch.Physical);
            case "keycode": return ParseKey(control, KeyMatch.Logical);
            case "keylabel": return ParseKey(control, KeyMatch.Label);
            case "keys":
            {
                var keys = control.Split('/');
                if (keys.Length == 2) return InputSource.ForKeyAxis1D(ParseEnum<Key>(keys[1]), ParseEnum<Key>(keys[0]));
                if (keys.Length == 4) return InputSource.ForKeyAxis2D(ParseEnum<Key>(keys[0]), ParseEnum<Key>(keys[1]), ParseEnum<Key>(keys[2]), ParseEnum<Key>(keys[3]));
                throw new FormatException($"'{text}' needs 2 or 4 keys");
            }
            case "mouse":
                return Normalize(control) switch
                {
                    "motion" => InputSource.ForMouseMotion(),
                    "screenmotion" => InputSource.ForMouseScreenMotion(),
                    "position" => InputSource.ForMousePosition(),
                    "wheel" => InputSource.ForMouseWheel(),
                    _ => InputSource.ForMouseButton(ParseEnum<MouseButton>(control)),
                };
            case "pad": return ParsePad(control, number);
            case "device": return InputSource.ForMotion(ParseEnum<MotionSensor>(control));
            case "touch": return InputSource.ForTouch(ParseEnum<TouchChannel>(control), number);
            case "pen": return InputSource.ForPen(ParseEnum<PenChannel>(control));
            case "gesture": return InputSource.ForGesture(ParseEnum<GestureChannel>(control));
            case "inputmap": return InputSource.ForInputMapAction(control);
            case "virtual": return InputSource.ForVirtual(control);
            default: throw new FormatException($"unknown device '{device}' in '{text}'");
        }
    }

    /// <summary>A key, or one side of Shift / Ctrl / Alt / Meta: "left_shift", "right_ctrl" ("left" alone is the arrow key).</summary>
    private static InputSource ParseKey(string control, KeyMatch match)
    {
        var name = Normalize(control);
        foreach (var (prefix, side) in new[] { ("left", KeyLocation.Left), ("right", KeyLocation.Right) })
        {
            if (!name.StartsWith(prefix) || name.Length == prefix.Length) continue;
            var rest = name.Substring(prefix.Length);
            if (rest == "control") rest = "ctrl";
            if (TryParseEnum<Key>(rest, out var sided) && InputSource.IsSidedKey(sided)) return InputSource.ForKey(sided, side, match);
        }
        return InputSource.ForKey(ParseEnum<Key>(control), match);
    }

    private static InputSource ParsePad(string control, int device)
    {
        // "touchpad/position", "touchpad1/fingers": a channel of a touchpad (the click alone is "touchpad").
        int slash = control.IndexOf('/');
        if (slash > 0)
        {
            var pad = Normalize(control[..slash]);
            if (!pad.StartsWith("touchpad")) throw new FormatException($"unknown pad control '{control}'");
            int touchpad = 0;
            if (pad.Length > 8 && !int.TryParse(pad.AsSpan(8), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out touchpad))
                throw new FormatException($"unknown touchpad '{control[..slash]}' (touchpad, touchpad1…)");
            return InputSource.ForJoyTouchpad(ParseEnum<TouchpadChannel>(control[(slash + 1)..]), device, touchpad);
        }
        var name = Normalize(control);
        var range = JoyAxisRange.Full;
        if (control.EndsWith("+")) { range = JoyAxisRange.Positive; name = Normalize(control[..^1]); }
        else if (control.EndsWith("-")) { range = JoyAxisRange.Negative; name = Normalize(control[..^1]); }

        if (name == "leftstick") return InputSource.ForJoyStick(JoyStickSide.Left, device);
        if (name == "rightstick") return InputSource.ForJoyStick(JoyStickSide.Right, device);
        if (TryParseEnum<MotionSensor>(name, out var sensor)) return InputSource.ForMotion(sensor, device);
        if (name.StartsWith("button") && int.TryParse(name.Substring(6), out var button)) return InputSource.ForJoyButtonIndex(button, device);
        if (name.StartsWith("axis") && int.TryParse(name.Substring(4), out var axisIndex)) return InputSource.ForJoyAxisIndex(axisIndex, device, range);
        if (TryParseEnum<JoyAxis>(name, out var axis) || TryAxisAlias(name, out axis)) return InputSource.ForJoyAxis(axis, device, range);
        if (TryParseEnum<JoyButton>(name, out var joyButton) || TryButtonAlias(name, out joyButton)) return InputSource.ForJoyButton(joyButton, device);
        throw new FormatException($"unknown pad control '{control}'");
    }

    private static bool TryAxisAlias(string name, out JoyAxis axis)
    {
        switch (name)
        {
            case "lt": axis = JoyAxis.TriggerLeft; return true;
            case "rt": axis = JoyAxis.TriggerRight; return true;
            default: axis = default; return false;
        }
    }

    private static bool TryButtonAlias(string name, out JoyButton button)
    {
        switch (name)
        {
            case "south": button = JoyButton.A; return true;
            case "east": button = JoyButton.B; return true;
            case "west": button = JoyButton.X; return true;
            case "north": button = JoyButton.Y; return true;
            case "lb": button = JoyButton.LeftShoulder; return true;
            case "rb": button = JoyButton.RightShoulder; return true;
            // "left_stick" is the stick: its press needs a name of its own.
            case "leftstickpress" or "l3": button = JoyButton.LeftStick; return true;
            case "rightstickpress" or "r3": button = JoyButton.RightStick; return true;
            default: button = default; return false;
        }
    }

    private static (string Name, int Index) SplitIndex(string head)
    {
        int i = head.Length;
        while (i > 0 && char.IsAsciiDigit(head[i - 1])) i--;
        if (i == head.Length) return (head, SourceKey.AnyDevice);
        // A FormatException, not an OverflowException, for an index too big: TryParse only catches the former.
        if (!int.TryParse(head.AsSpan(i), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int index))
            throw new FormatException($"'{head}' has a device index out of range");
        return (head.Substring(0, i), index);
    }

    private static string Normalize(string text) => text.Replace("_", string.Empty).Replace(" ", string.Empty).ToLowerInvariant();

    private static bool TryParseEnum<T>(string text, out T value) where T : struct, Enum
    {
        var wanted = Normalize(text);
        foreach (var name in Enum.GetNames<T>())
        {
            if (Normalize(name) != wanted) continue;
            value = Enum.Parse<T>(name);
            return true;
        }
        value = default;
        return false;
    }

    private static T ParseEnum<T>(string text) where T : struct, Enum
        => TryParseEnum<T>(text, out var value) ? value : throw new FormatException($"unknown {typeof(T).Name} '{text}'");

    // ------------------------------------------------------------------
    //  Formatting
    // ------------------------------------------------------------------

    /// <summary>The path of a source (round-trips through <see cref="Parse"/>).</summary>
    public static string Format(InputSource source)
    {
        if (source == null) return "none";
        string Pad() => source.Device >= 0 ? $"pad{source.Device}" : "pad";
        string Name(object value) => InputPrompts.Snake(value.ToString());
        switch (source.Kind)
        {
            case SourceKind.None: return "none";
            case SourceKind.Key:
                return (source.KeyMatch switch { KeyMatch.Logical => "keycode", KeyMatch.Label => "keylabel", _ => "key" }) + ":"
                       + (source.KeySide switch { KeyLocation.Left => "left_", KeyLocation.Right => "right_", _ => string.Empty }) + Name(source.Key);
            case SourceKind.KeyAxis1D: return $"keys:{Name(source.NegativeKey)}/{Name(source.PositiveKey)}";
            case SourceKind.KeyAxis2D: return $"keys:{Name(source.UpKey)}/{Name(source.DownKey)}/{Name(source.NegativeKey)}/{Name(source.PositiveKey)}";
            case SourceKind.MouseButton: return "mouse:" + Name(source.MouseButton);
            case SourceKind.MouseMotion: return "mouse:motion";
            case SourceKind.MouseScreenMotion: return "mouse:screen_motion";
            case SourceKind.MousePosition: return "mouse:position";
            case SourceKind.MouseWheel: return "mouse:wheel";
            case SourceKind.JoyButton:
                if (source.RawIndex >= 0) return $"{Pad()}:button{source.RawIndex}";
                return source.JoyButton switch
                {
                    // Not "left_stick": that is the stick (see ParsePad).
                    JoyButton.LeftStick => $"{Pad()}:left_stick_press",
                    JoyButton.RightStick => $"{Pad()}:right_stick_press",
                    _ => $"{Pad()}:{Name(source.JoyButton)}",
                };
            case SourceKind.JoyAxis:
            {
                string axis = source.RawIndex >= 0 ? $"axis{source.RawIndex}" : Name(source.JoyAxis);
                string suffix = source.AxisRange switch { JoyAxisRange.Positive => "+", JoyAxisRange.Negative => "-", _ => string.Empty };
                return $"{Pad()}:{axis}{suffix}";
            }
            case SourceKind.JoyStick: return $"{Pad()}:{(source.JoyStick == JoyStickSide.Right ? "right_stick" : "left_stick")}";
            case SourceKind.Motion: return source.MotionOfHandheld ? $"device:{Name(source.MotionSensor)}" : $"{Pad()}:{Name(source.MotionSensor)}";
            case SourceKind.JoyTouchpad: return $"{Pad()}:touchpad{(source.TouchpadIndex > 0 ? source.TouchpadIndex.ToString() : string.Empty)}/{Name(source.TouchpadChannel)}";
            case SourceKind.Touch: return $"touch{(source.TouchIndex >= 0 ? source.TouchIndex.ToString() : string.Empty)}:{Name(source.TouchChannel)}";
            case SourceKind.Pen: return "pen:" + Name(source.PenChannel);
            case SourceKind.Gesture: return "gesture:" + Name(source.GestureChannel);
            case SourceKind.InputMapAction: return "inputmap:" + source.InputMapAction;
            case SourceKind.Virtual: return "virtual:" + source.VirtualName;
            case SourceKind.DeviceControl: return $"@{source.DeviceType}{(source.Device >= 0 ? source.Device.ToString() : string.Empty)}:{source.ControlName}";
            case SourceKind.Composite:
            {
                var parts = new List<string>();
                if (!InputSource.EnterParts()) return "none";   // a composite holding itself (see InputSource.FindPartCycle)
                try { foreach (var part in source.Parts) parts.Add(Format(part)); }
                finally { InputSource.LeaveParts(); }
                return source.CompositeMode switch
                {
                    CompositeMode.AnyOf => string.Join(" | ", parts),
                    CompositeMode.Axis1D => $"axis1d({string.Join(", ", parts)})",
                    CompositeMode.Axis2D => $"axis2d({string.Join(", ", parts)})",
                    CompositeMode.Axis3D => $"axis3d({string.Join(", ", parts)})",
                    CompositeMode.Axis4D => $"axis4d({string.Join(", ", parts)})",
                    CompositeMode.Pose => $"pose({string.Join(", ", parts)})",
                    CompositeMode.Pose2D => $"pose2d({string.Join(", ", parts)})",
                    CompositeMode.Ray => $"ray({string.Join(", ", parts)})",
                    _ => string.Join(" + ", parts),
                };
            }
            default: return "none";
        }
    }
}
