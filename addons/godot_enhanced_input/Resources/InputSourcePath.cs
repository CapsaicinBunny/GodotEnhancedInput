using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A short text form for sources, for configuration files, consoles, tests and tools — device-independent
/// where possible ("pad:a" is the bottom face button of whichever pad the user uses).
/// <code>
/// key:space          physical key        keycode:a / keylabel:a   by key code / printed label
/// key:left_shift  key:right_ctrl  key:left_alt  key:right_meta   one side only (key:shift: either)
/// keylabel:0xe9      a key with no name, by its code (hexadecimal)
/// wasd  arrows       the usual four-key movement (keys:w/s/a/d, keys:up/down/left/right)
/// keys:a/d           two keys, one axis  keys:w/s/a/d             four keys, up/down/left/right
/// keycodes:a/d  keylabels:w/s/a/d                                 the same by key code / printed label
/// mouse:left         mouse button        mouse:wheel_up           a wheel notch as a button
/// mouse:button12     a mouse button by number
/// mouse:motion  mouse:screen_motion  mouse:position  mouse:wheel
/// pad:a  pad[2]:a    button (any pad / pad 2)    pad:button12     button by number
/// pad:left_stick_press  pad:r3                     a stick pressed in (pad:left_stick is the stick itself)
/// pad:left_x  pad:left_y-  pad:axis7+            axis, half axis, axis by number
/// pad:left_stick  pad:right_stick                pad:gyroscope    a pad's motion sensor
/// pad:touchpad/position  pad[0]:touchpad1/fingers                 a channel of a pad's (first, second) touchpad
/// device:gyroscope   the handheld device's sensor
/// touch:pressed  touch[1]:drag  pen:pressure  gesture:pinch
/// touch:contact  touch[2]:contact  touch:count  pen:sample        structured samples (contacts, pens)
/// inputmap:jump  virtual:touch_move  virtual:"Move (left)"        names; quoted when they hold other characters
/// @wheel:steering  @xr[1]:trigger  @ps5:trigger  @"my rig"[0]:"knob 1"   control of a backend device (type, index)
/// pose(@xr:aim/*)  ray(@xr:aim/*)                                 every part of a backend pose (or ray)
/// pose(@xr:grip/position, @xr:grip/orientation)  pose2d(virtual:p, virtual:h)   poses, one device
/// ray(mouse:position)  ray(virtual:origin, virtual:dir)                         rays
/// @xr:hand  @xr:body  skeleton(@xr[1]:hand)                       skeletons (Skeleton actions)
/// key:ctrl + key:s   held modifiers then a value      mouse:left | pad:rt   the strongest of several
/// (key:a | key:b) + key:c                             parentheses group ('+' binds tighter than '|')
/// anyof(key:a)  withmodifiers(key:a)                  either composite with fewer than two parts
/// axis1d(pad:lt, pad:rt)   axis2d(pad:dpad_up, pad:dpad_down, pad:dpad_left, pad:dpad_right)
/// axis3d(key:a, key:d, key:q, key:e, key:w, key:s)       −X, +X, −Y, +Y, −Z, +Z (axis4d: then −W, +W)
/// axis2d(key:w, none, key:a, key:d)                      a part not set yet
/// none
/// </code>
/// <para>
/// One rule for indices: a device index (a pad, a finger, a backend device) is written in brackets after the device,
/// <c>pad[2]</c>, <c>touch[1]</c>, <c>@xr[1]</c>; none means any. Built-in words (devices, controls, composites) are
/// case- and underscore-insensitive versions of Godot's enum names. Names a project chooses — an InputMap action, a
/// virtual control, a backend's device type and control — are kept exactly, case included (a device type "XR" is not
/// "xr"); they are written bare when they hold only letters, digits and <c>_ - . /</c>, else in double quotes, with
/// <c>\"</c> and <c>\\</c> for a quote and a backslash.
/// </para>
/// <para>
/// A path names what a source reads. Its settings — the opposing-input rules, a contact's selection and release window,
/// a pose's Allow Mixed Devices — are not part of it. For every valid source (see <see cref="Format"/>),
/// <c>Parse(Format(source))</c> reads the same inputs (<see cref="InputSourceJson.SameInput"/>), and
/// <c>Format(Parse(text))</c> is the one canonical spelling of a path.
/// </para>
/// </summary>
public static class InputSourcePath
{
    /// <summary>Parses a path; throws <see cref="FormatException"/> when it is not one.</summary>
    public static InputSource Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new FormatException("empty source path");
        try
        {
            var parser = new Parser(text);
            var source = parser.ParseAll();
            if (source.Kind == SourceKind.Composite && source.CompositeDepth is int depth && depth > InputSource.MaxCompositeDepth)
            {
                ReleaseTemporary(source);   // refused: nobody gets it
                throw new FormatException($"'{text}' nests composites {depth} deep: players read {InputSource.MaxCompositeDepth}");
            }
            return source;
        }
        catch (ArgumentException e)
        {
            // A factory refusing what the text names (it is not an input).
            throw new FormatException($"'{text}': {e.Message}", e);
        }
    }

    /// <summary>Parses a path, or returns null when it is not one.</summary>
    public static InputSource ParseOrNull(string text)
    {
        try { return Parse(text); }
        catch (FormatException) { return null; }
    }

    // Here, not on InputSource: Godot registers every method of a script class for scripts to call, and this one is
    // for this assembly only.
    /// <summary>
    /// Releases a source that was made only to be read here (written as a path, parsed to compare or inspect) and was
    /// never handed to anyone, with its parts list and its parts, so none of it is left for the .NET finalizer. Never call
    /// it on a source a caller passed in, one returned to a caller, one held by a binding, a layout or a cache, or one
    /// whose parts came from elsewhere: it disposes every part too.
    /// </summary>
    internal static void ReleaseTemporary(InputSource source) => ReleaseTemporary(source, 0);

    private static void ReleaseTemporary(InputSource source, int depth)
    {
        if (source == null) return;
        var list = source.PartList;
        InputSource[] parts = null;
        // A temporary is a tree the parser or a factory just made; the depth limit only stops a malformed one.
        if (list != null && list.Count > 0 && depth < InputSource.MaxCompositeDepth + 1)
        {
            parts = new InputSource[list.Count];
            for (int i = 0; i < parts.Length; i++) parts[i] = list[i];
        }
        // The source first: nothing else holds it, so it is freed now. Then its list, which frees its hold on the
        // parts, so each part is freed by its own Dispose instead of being detached from its script while still held.
        source.Dispose();
        ((Godot.Collections.Array)list)?.Dispose();   // the typed list is a view of this one, which owns the native array
        if (parts == null) return;
        foreach (var part in parts) ReleaseTemporary(part, depth + 1);
    }

    /// <summary>
    /// The canonical spelling of a path (<c>Format(Parse(text))</c>), or null when it is not one. The source parsed to
    /// get it is released at once, not left for the .NET finalizer.
    /// </summary>
    internal static string Canonical(string text)
    {
        var source = ParseOrNull(text);
        if (source == null) return null;
        try { return Format(source); }
        finally { ReleaseTemporary(source); }
    }

    /// <summary>
    /// The path of a source made only to be written (<c>Format(InputSource.ForKey(key))</c>), which is then released
    /// with its parts, not left for the .NET finalizer. Only for a source made for this call: never one a caller keeps.
    /// </summary>
    internal static string FormatTemporary(InputSource temporary)
    {
        try { return Format(temporary); }
        finally { ReleaseTemporary(temporary); }
    }

    // ------------------------------------------------------------------
    //  Parsing
    // ------------------------------------------------------------------

    // Composites, by their text name (the CompositeMode's name, lower case); the part counts they take.
    private static readonly (string Name, CompositeMode Mode, int Min, int Max)[] Functions =
    {
        ("anyof", CompositeMode.AnyOf, 0, int.MaxValue), ("withmodifiers", CompositeMode.WithModifiers, 0, int.MaxValue),
        ("axis1d", CompositeMode.Axis1D, 2, 2), ("axis2d", CompositeMode.Axis2D, 4, 4), ("axis3d", CompositeMode.Axis3D, 6, 6), ("axis4d", CompositeMode.Axis4D, 8, 8),
        ("pose", CompositeMode.Pose, 1, 4), ("pose2d", CompositeMode.Pose2D, 1, 4), ("ray", CompositeMode.Ray, 1, 2),
    };

    /// <summary>The part counts a composite of <paramref name="mode"/> takes, or null for a mode that is not one.</summary>
    internal static (int Min, int Max)? PartCounts(CompositeMode mode)
    {
        foreach (var f in Functions)
            if (f.Mode == mode) return (f.Min, f.Max);
        return null;
    }

    private const int MaxNesting = 64;   // parentheses and composites, so a hostile path cannot overflow the stack

    private sealed class Parser
    {
        private readonly string _text;
        private int _pos;
        private int _nesting;
        // Backend controls written "@type:pose/*": stand-ins for every part of a pose, only allowed alone in pose() or ray().
        private readonly HashSet<InputSource> _wildcards = new(ReferenceEqualityComparer.Instance);

        public Parser(string text) => _text = text;

        // What a refused path parsed so far: made here, held by nobody else.
        private static void ReleaseAll(List<InputSource> parts)
        {
            foreach (var part in parts) ReleaseTemporary(part);
            parts.Clear();
        }

        // A message that quotes the part it is about stands alone; any other names the whole path.
        private FormatException Error(string message) => new(message.StartsWith('\'') ? message : $"'{_text}': {message}");

        private string Here => _pos >= _text.Length ? "at the end" : $"at '{_text.Substring(_pos, Math.Min(12, _text.Length - _pos))}'";

        public InputSource ParseAll()
        {
            var source = ParseExpression();
            try
            {
                SkipSpace();
                if (_pos < _text.Length) throw Error($"unexpected text {Here} (between sources: ' + ', ' | ' or ',')");
                if (_wildcards.Count > 0) throw Error("'/*' (every part of a pose) only stands alone in pose(…) or ray(…)");
                return source;
            }
            catch
            {
                ReleaseTemporary(source);   // refused: what was parsed so far goes nowhere
                throw;
            }
        }

        private void SkipSpace()
        {
            while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos])) _pos++;
        }

        private char Peek()
        {
            SkipSpace();
            return _pos < _text.Length ? _text[_pos] : '\0';
        }

        private void Expect(char c)
        {
            if (Peek() != c) throw Error($"expected '{c}' {Here}");
            _pos++;
        }

        private InputSource ParseExpression()
        {
            if (++_nesting > MaxNesting) throw Error($"nested more than {MaxNesting} deep");
            try
            {
                var parts = new List<InputSource> { ParseTerm() };
                try
                {
                    while (Peek() == '|') { _pos++; parts.Add(ParseTerm()); }
                }
                catch
                {
                    ReleaseAll(parts);
                    throw;
                }
                return parts.Count == 1 ? parts[0] : InputSource.Composite(CompositeMode.AnyOf, parts.ToArray());
            }
            finally { _nesting--; }
        }

        private InputSource ParseTerm()
        {
            var parts = new List<InputSource> { ParsePrimary() };
            try
            {
                while (Peek() == '+') { _pos++; parts.Add(ParsePrimary()); }
            }
            catch
            {
                ReleaseAll(parts);
                throw;
            }
            return parts.Count == 1 ? parts[0] : InputSource.Composite(CompositeMode.WithModifiers, parts.ToArray());
        }

        private InputSource ParsePrimary()
        {
            char c = Peek();
            if (c == '(')
            {
                _pos++;
                var inner = ParseExpression();
                try { Expect(')'); }
                catch
                {
                    ReleaseTemporary(inner);
                    throw;
                }
                return inner;
            }
            if (c == '@') { _pos++; return ParseDeviceControl(); }

            int start = _pos;
            while (_pos < _text.Length && (char.IsAsciiLetterOrDigit(_text[_pos]) || _text[_pos] == '_')) _pos++;
            if (_pos == start) throw Error($"expected a source {Here}");
            string word = _text.Substring(start, _pos - start).ToLowerInvariant();
            int afterWord = _pos;

            char next = Peek();
            if (next == '(') { _pos++; return ParseFunction(word); }
            if (next == '[' || next == ':') return ParseControl(word);
            _pos = afterWord;
            return word switch
            {
                "none" => InputSource.Nothing(),
                "wasd" => InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D),
                "arrows" => InputSource.ForKeyAxis2D(Key.Up, Key.Down, Key.Left, Key.Right),
                _ => throw Error($"'{word}' is not a source path (expected device:control, a composite such as axis1d(…), or none)"),
            };
        }

        private InputSource ParseFunction(string name)
        {
            if (name != "skeleton" && Array.FindIndex(Functions, f => f.Name == name) < 0)
                throw Error($"'{name}(' is not a source path: no composite is called {name} (anyof, withmodifiers, axis1d to axis4d, pose, pose2d, ray, skeleton)");
            if (++_nesting > MaxNesting) throw Error($"nested more than {MaxNesting} deep");
            var parts = new List<InputSource>();
            try
            {
                if (Peek() != ')')
                {
                    parts.Add(ParseExpression());
                    while (Peek() == ',') { _pos++; parts.Add(ParseExpression()); }
                }
                Expect(')');

                // skeleton(@xr:hand) is the backend control itself (the skeleton rides on it).
                if (name == "skeleton")
                {
                    if (parts.Count != 1 || parts[0].Kind != SourceKind.DeviceControl || _wildcards.Contains(parts[0]))
                        throw Error("skeleton(…) takes one backend control (skeleton(@xr:hand))");
                    return parts[0];
                }

                foreach (var (fn, mode, min, max) in Functions)
                {
                    if (fn != name) continue;
                    // pose(@xr:aim/*), ray(@xr:aim/*): every part of a backend pose.
                    if (parts.Count == 1 && _wildcards.Remove(parts[0]))
                    {
                        // The stand-in only names the backend pose: the composite made from it replaces it.
                        var pose = parts[0];
                        var made = mode == CompositeMode.Pose ? InputSource.Pose(pose.DeviceType, pose.ControlName, pose.Device)
                            : mode == CompositeMode.Ray ? InputSource.Ray(pose.DeviceType, pose.ControlName, pose.Device)
                            : throw Error("'/*' (every part of a pose) only stands alone in pose(…) or ray(…)");
                        parts.Clear();
                        ReleaseTemporary(pose);
                        return made;
                    }
                    if (parts.Count < min || parts.Count > max)
                        throw Error(min == max ? $"{fn}(…) takes {min} parts, not {parts.Count}"
                            : max == min + 1 ? $"{fn}(…) takes {min} or {max} parts, not {parts.Count}"
                            : $"{fn}(…) takes {min} to {max} parts, not {parts.Count}");
                    return InputSource.Composite(mode, parts.ToArray());
                }
                throw Error($"'{name}(' is not a source path");
            }
            catch
            {
                ReleaseAll(parts);   // refused: the parts parsed so far go nowhere
                throw;
            }
            finally { _nesting--; }
        }

        private int? ParseIndex()
        {
            if (Peek() != '[') return null;
            _pos++;
            SkipSpace();
            int start = _pos;
            while (_pos < _text.Length && char.IsAsciiDigit(_text[_pos])) _pos++;
            if (_pos == start) throw Error($"expected a device index (0, 1, …) {Here}");
            // A FormatException, not an OverflowException, for an index too big: ParseOrNull only catches the former.
            if (!int.TryParse(_text.AsSpan(start, _pos - start), NumberStyles.None, CultureInfo.InvariantCulture, out int index))
                throw Error("the device index is out of range");
            Expect(']');
            return index;
        }

        private static bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '-' or '.' or '/';

        /// <summary>A name: bare (letters, digits, _ - . /) or quoted. <paramref name="quoted"/> says which.</summary>
        private string ReadName(out bool quoted)
        {
            SkipSpace();
            quoted = _pos < _text.Length && _text[_pos] == '"';
            if (!quoted)
            {
                int start = _pos;
                while (_pos < _text.Length && IsNameChar(_text[_pos])) _pos++;
                return _text.Substring(start, _pos - start);
            }
            _pos++;
            var name = new StringBuilder();
            while (true)
            {
                if (_pos >= _text.Length) throw Error("a quoted name is not closed (missing '\"')");
                char c = _text[_pos++];
                if (c == '"') return name.ToString();
                if (c == '\\')
                {
                    if (_pos >= _text.Length || _text[_pos] is not ('\\' or '"')) throw Error("in a quoted name, '\\' goes before '\"' or '\\' only");
                    c = _text[_pos++];
                }
                name.Append(c);
            }
        }

        /// <summary>
        /// A '+' right after a bare control, with nothing but the end, ')', ',', '|' or another '+' after it, is a
        /// half-axis suffix ("pad:left_x+", "pad:lt+ + key:a"); otherwise it joins two sources ("key:ctrl+key:s").
        /// </summary>
        private bool TakePlusSuffix()
        {
            if (_pos >= _text.Length || _text[_pos] != '+') return false;
            int next = _pos + 1;
            while (next < _text.Length && char.IsWhiteSpace(_text[next])) next++;
            if (next < _text.Length && _text[next] is not (')' or ',' or '|' or '+')) return false;
            _pos++;
            return true;
        }

        private InputSource ParseDeviceControl()
        {
            string type = ReadName(out bool typeQuoted);
            if (type.Length == 0 && !typeQuoted) throw Error("'@' needs a device type (@wheel:steering)");
            int device = ParseIndex() ?? SourceKey.AnyDevice;
            Expect(':');
            string control = ReadName(out bool quoted);
            if (control.Length == 0 && !quoted) throw Error($"'@{type}' has no control");
            bool wildcard = false;
            if (_pos < _text.Length && _text[_pos] == '*' && !quoted && control.EndsWith('/'))
            {
                _pos++;
                control = control[..^1];
                wildcard = true;
            }
            else if (quoted && _pos + 1 < _text.Length && _text[_pos] == '/' && _text[_pos + 1] == '*')
            {
                _pos += 2;
                wildcard = true;
            }
            if (_pos < _text.Length && _text[_pos] == '+' && TakePlusSuffix())
                throw Error($"a backend control has no half axis: quote a name that ends with '+' (@{type}:\"{control}+\")");
            var source = InputSource.ForDeviceControl(type, control, device);
            if (wildcard) _wildcards.Add(source);
            return source;
        }

        private InputSource ParseControl(string device)
        {
            int? index = ParseIndex();
            Expect(':');
            if (index != null && device is not ("pad" or "touch"))
                throw Error($"'{device}' takes no device index (pad[2]:a, touch[1]:drag, @xr[1]:trigger do)");
            int number = index ?? SourceKey.AnyDevice;

            // Names a project chooses: kept as written, bare or quoted.
            if (device is "inputmap" or "virtual")
            {
                string name = ReadName(out bool quoted);
                if (name.Length == 0 && !quoted) throw Error($"'{device}:' has no name");
                if (TakePlusSuffix()) throw Error($"quote a name that ends with '+' ({device}:\"{name}+\")");
                return device == "inputmap" ? InputSource.ForInputMapAction(name) : InputSource.ForVirtual(name);
            }

            string control = ReadName(out bool isQuoted);
            if (isQuoted) throw Error($"'{device}:' takes a control name, not a quoted one");
            if (control.Length == 0) throw Error($"'{device}:' has no control");
            bool plus = TakePlusSuffix();
            if (plus && device != "pad") throw Error($"'{device}:{control}+': only a pad axis has a '+' half");
            string at = $"{device}:{control}{(plus ? "+" : "")}";

            switch (device)
            {
                case "key": return ParseKey(control, KeyMatch.Physical, at);
                case "keycode": return ParseKey(control, KeyMatch.Logical, at);
                case "keylabel": return ParseKey(control, KeyMatch.Label, at);
                case "keys": return ParseKeys(control, KeyMatch.Physical, at);
                case "keycodes": return ParseKeys(control, KeyMatch.Logical, at);
                case "keylabels": return ParseKeys(control, KeyMatch.Label, at);
                case "mouse":
                    return Normalize(control) switch
                    {
                        "motion" => InputSource.ForMouseMotion(),
                        "screenmotion" => InputSource.ForMouseScreenMotion(),
                        "position" => InputSource.ForMousePosition(),
                        "wheel" => InputSource.ForMouseWheel(),
                        var n when Numbered(n, "button") is int button => InputSource.ForMouseButton((MouseButton)button),
                        _ => InputSource.ForMouseButton(ParseEnum<MouseButton>(control, at)),
                    };
                case "pad": return ParsePad(plus ? control + "+" : control, number, at);
                case "device": return InputSource.ForMotion(ParseEnum<MotionSensor>(control, at));
                case "touch": return InputSource.ForTouch(ParseEnum<TouchChannel>(control, at), number);
                case "pen": return InputSource.ForPen(ParseEnum<PenChannel>(control, at));
                case "gesture": return InputSource.ForGesture(ParseEnum<GestureChannel>(control, at));
                default:
                    throw Error(device.StartsWith("pad", StringComparison.Ordinal) || device.StartsWith("touch", StringComparison.Ordinal)
                        ? $"unknown device '{device}' (a device index goes in brackets: pad[2]:a, touch[1]:drag)"
                        : $"unknown device '{device}' (key, keycode, keylabel, keys, keycodes, keylabels, mouse, pad, device, touch, pen, gesture, inputmap, virtual, or @type for a backend's)");
            }
        }

        /// <summary>A key, or one side of Shift / Ctrl / Alt / Meta: "left_shift", "right_ctrl" ("left" alone is the arrow key).</summary>
        private InputSource ParseKey(string control, KeyMatch match, string at)
        {
            var name = Normalize(control);
            foreach (var (prefix, side) in new[] { ("left", KeyLocation.Left), ("right", KeyLocation.Right) })
            {
                if (!name.StartsWith(prefix, StringComparison.Ordinal) || name.Length == prefix.Length) continue;
                var rest = name.Substring(prefix.Length);
                if (rest == "control") rest = "ctrl";
                if (!TryKey(rest, out var sided)) continue;
                if (!InputSource.IsSidedKey(sided)) throw Error($"'{at}': only Shift, Ctrl, Alt and Meta have a left and a right one");
                return InputSource.ForKey(sided, side, match);
            }
            return InputSource.ForKey(KeyOf(control, at), match);
        }

        private InputSource ParseKeys(string control, KeyMatch match, string at)
        {
            var keys = control.Split('/');
            if (keys.Length == 2) return InputSource.ForKeyAxis1D(KeyOf(keys[1], at), KeyOf(keys[0], at), match);
            if (keys.Length == 4) return InputSource.ForKeyAxis2D(KeyOf(keys[0], at), KeyOf(keys[1], at), KeyOf(keys[2], at), KeyOf(keys[3], at), match);
            throw Error($"'{at}' needs 2 keys (negative/positive) or 4 (up/down/left/right)");
        }

        private Key KeyOf(string text, string at) => TryKey(Normalize(text), out var key) ? key : throw Error($"'{at}': unknown key '{text}'");

        // A key by name, or by its code in hexadecimal ("0xe9": a key with no name of its own, like a label 'é').
        private static bool TryKey(string normalized, out Key key)
        {
            if (normalized.StartsWith("0x", StringComparison.Ordinal) && normalized.Length > 2
                && long.TryParse(normalized.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out long code) && code >= 0)
            {
                key = (Key)code;
                return true;
            }
            return TryParseEnum(normalized, out key);
        }

        private InputSource ParsePad(string control, int device, string at)
        {
            // "touchpad/position", "touchpad1/fingers": a channel of a touchpad (the click alone is "touchpad").
            int slash = control.IndexOf('/');
            if (slash > 0)
            {
                var pad = Normalize(control[..slash]);
                if (!pad.StartsWith("touchpad", StringComparison.Ordinal)) throw Error($"'{at}': unknown pad control");
                int touchpad = 0;
                if (pad.Length > 8 && !int.TryParse(pad.AsSpan(8), NumberStyles.None, CultureInfo.InvariantCulture, out touchpad))
                    throw Error($"'{at}': unknown touchpad '{control[..slash]}' (touchpad, touchpad1…)");
                return InputSource.ForJoyTouchpad(ParseEnum<TouchpadChannel>(control[(slash + 1)..], at), device, touchpad);
            }
            var range = JoyAxisRange.Full;
            var name = Normalize(control);
            if (control.EndsWith('+')) { range = JoyAxisRange.Positive; name = Normalize(control[..^1]); }
            else if (control.EndsWith('-')) { range = JoyAxisRange.Negative; name = Normalize(control[..^1]); }

            // Godot's sentinels (JoyButton and JoyAxis both have them) are not inputs.
            if (name is "invalid" or "sdlmax" or "max") throw Error($"'{at}' is not a pad control (Invalid, SdlMax and Max mark the ends of Godot's lists)");
            if (range == JoyAxisRange.Full)
            {
                if (name == "leftstick") return InputSource.ForJoyStick(JoyStickSide.Left, device);
                if (name == "rightstick") return InputSource.ForJoyStick(JoyStickSide.Right, device);
                if (TryParseEnum<MotionSensor>(name, out var sensor)) return InputSource.ForMotion(sensor, device);
                if (Numbered(name, "button") is int button) return InputSource.ForJoyButtonIndex(button, device);
            }
            if (Numbered(name, "axis") is int axisIndex) return InputSource.ForJoyAxisIndex(axisIndex, device, range);
            if (TryParseEnum<JoyAxis>(name, out var axis) || TryAxisAlias(name, out axis)) return InputSource.ForJoyAxis(axis, device, range);
            if (range == JoyAxisRange.Full && (TryParseEnum<JoyButton>(name, out var joyButton) || TryButtonAlias(name, out joyButton)))
                return InputSource.ForJoyButton(joyButton, device);
            throw Error(range == JoyAxisRange.Full ? $"'{at}': unknown pad control" : $"'{at}': only an axis has a half");
        }

        // "button12", "axis7": a number after a word (digits only).
        private int? Numbered(string normalized, string word)
        {
            if (!normalized.StartsWith(word, StringComparison.Ordinal) || normalized.Length == word.Length) return null;
            var digits = normalized.AsSpan(word.Length);
            foreach (char c in digits) if (!char.IsAsciiDigit(c)) return null;
            return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : throw Error($"'{word}{digits}': the number is out of range");
        }

        private T ParseEnum<T>(string text, string at) where T : struct, Enum
            => TryParseEnum<T>(Normalize(text), out var value) ? value : throw Error($"'{at}': unknown {typeof(T).Name} '{text}'");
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

    private static string Normalize(string text) => text.Replace("_", string.Empty).ToLowerInvariant();

    private static bool TryParseEnum<T>(string normalized, out T value) where T : struct, Enum
    {
        foreach (var name in Enum.GetNames<T>())
        {
            if (Normalize(name) != normalized) continue;
            value = Enum.Parse<T>(name);
            return true;
        }
        value = default;
        return false;
    }

    // ------------------------------------------------------------------
    //  Formatting
    // ------------------------------------------------------------------

    /// <summary>
    /// The path of a source: its canonical spelling, which <see cref="Parse"/> reads back to a source that reads the same
    /// inputs. A source that is not a valid input — a sentinel button or axis (Invalid, SdlMax, Max), a side on a key
    /// that has none, a device or finger index below −1 (written as it is, <c>pad[-2]:a</c>, never as "any"), a composite
    /// whose part count does not fit its mode, one that holds itself or nests too deep (the validator's
    /// <c>invalid-source</c>, <c>source-cycle</c> and <c>source-too-deep</c>) — still gets a text, for messages, but it
    /// does not parse back.
    /// </summary>
    public static string Format(InputSource source)
    {
        if (source == null) return "none";
        // −1 is any device and has no index; every other index is written, so an invalid one (below −1) stays invalid
        // in its text instead of turning into "any".
        string Index(int index) => index != SourceKey.AnyDevice ? $"[{index.ToString(CultureInfo.InvariantCulture)}]" : string.Empty;
        string Pad() => "pad" + Index(source.Device);
        string Name(object value) => InputPrompts.Snake(value.ToString());
        switch (source.Kind)
        {
            case SourceKind.None: return "none";
            case SourceKind.Key:
                return (source.KeyMatch switch { KeyMatch.Logical => "keycode", KeyMatch.Label => "keylabel", _ => "key" }) + ":"
                       + (source.KeySide switch { KeyLocation.Left => "left_", KeyLocation.Right => "right_", _ => string.Empty }) + KeyName(source.Key);
            case SourceKind.KeyAxis1D:
                return $"{KeysWord(source.KeyMatch)}:{KeyName(source.NegativeKey)}/{KeyName(source.PositiveKey)}";
            case SourceKind.KeyAxis2D:
                return $"{KeysWord(source.KeyMatch)}:{KeyName(source.UpKey)}/{KeyName(source.DownKey)}/{KeyName(source.NegativeKey)}/{KeyName(source.PositiveKey)}";
            case SourceKind.MouseButton:
                return Enum.IsDefined(source.MouseButton)
                    ? "mouse:" + Name(source.MouseButton)
                    : "mouse:button" + ((long)source.MouseButton).ToString(CultureInfo.InvariantCulture);
            case SourceKind.MouseMotion: return "mouse:motion";
            case SourceKind.MouseScreenMotion: return "mouse:screen_motion";
            case SourceKind.MousePosition: return "mouse:position";
            case SourceKind.MouseWheel: return "mouse:wheel";
            case SourceKind.JoyButton:
                if (source.RawIndex >= 0) return $"{Pad()}:button{source.RawIndex.ToString(CultureInfo.InvariantCulture)}";
                return source.JoyButton switch
                {
                    // Not "left_stick": that is the stick (see ParsePad).
                    JoyButton.LeftStick => $"{Pad()}:left_stick_press",
                    JoyButton.RightStick => $"{Pad()}:right_stick_press",
                    _ => $"{Pad()}:{Name(source.JoyButton)}",
                };
            case SourceKind.JoyAxis:
            {
                string axis = source.RawIndex >= 0 ? $"axis{source.RawIndex.ToString(CultureInfo.InvariantCulture)}" : Name(source.JoyAxis);
                string suffix = source.AxisRange switch { JoyAxisRange.Positive => "+", JoyAxisRange.Negative => "-", _ => string.Empty };
                return $"{Pad()}:{axis}{suffix}";
            }
            case SourceKind.JoyStick: return $"{Pad()}:{(source.JoyStick == JoyStickSide.Right ? "right_stick" : "left_stick")}";
            case SourceKind.Motion: return source.MotionOfHandheld ? $"device:{Name(source.MotionSensor)}" : $"{Pad()}:{Name(source.MotionSensor)}";
            case SourceKind.JoyTouchpad:
                return $"{Pad()}:touchpad{(source.TouchpadIndex > 0 ? source.TouchpadIndex.ToString(CultureInfo.InvariantCulture) : string.Empty)}/{Name(source.TouchpadChannel)}";
            case SourceKind.Touch: return $"touch{Index(source.TouchIndex)}:{Name(source.TouchChannel)}";
            case SourceKind.Pen: return "pen:" + Name(source.PenChannel);
            case SourceKind.Gesture: return "gesture:" + Name(source.GestureChannel);
            case SourceKind.InputMapAction: return "inputmap:" + Quote(source.InputMapAction);
            case SourceKind.Virtual: return "virtual:" + Quote(source.VirtualName);
            case SourceKind.DeviceControl: return $"@{Quote(source.DeviceType)}{Index(source.Device)}:{Quote(source.ControlName)}";
            case SourceKind.Composite: return FormatComposite(source);
            default: return "none";
        }
    }

    private static string KeysWord(KeyMatch match) => match switch { KeyMatch.Logical => "keycodes", KeyMatch.Label => "keylabels", _ => "keys" };

    // A key by its name, or by its code when it has none (a label or key code of a character with no Key name: 'é' is 0xe9).
    private static string KeyName(Key key)
        => Enum.IsDefined(key) ? InputPrompts.Snake(key.ToString()) : "0x" + ((long)key).ToString("x", CultureInfo.InvariantCulture);

    private static bool IsBare(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        foreach (char c in name)
            if (!(char.IsLetterOrDigit(c) || c is '_' or '-' or '.' or '/')) return false;
        return true;
    }

    /// <summary>A name as a path writes it: bare when it holds only letters, digits and _ - . /, else quoted.</summary>
    private static string Quote(string name)
    {
        name ??= string.Empty;
        return IsBare(name) ? name : "\"" + name.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    private static string FormatComposite(InputSource source)
    {
        // pose(@xr:aim/*), ray(@xr:aim/*): the parts InputSource.Pose / Ray make for a backend pose.
        if (source.CompositeMode is CompositeMode.Pose or CompositeMode.Ray && BackendPose(source) is { } pose)
            return $"{(source.CompositeMode == CompositeMode.Pose ? "pose" : "ray")}(@{Quote(pose.DeviceType)}{(pose.Device != SourceKey.AnyDevice ? $"[{pose.Device.ToString(CultureInfo.InvariantCulture)}]" : string.Empty)}:{PoseName(pose.Name)}/*)";

        var parts = new List<string>();
        bool infix = IsInfix(source);
        if (!InputSource.EnterParts()) return "none";   // a composite holding itself (see InputSource.FindPartCycle)
        try
        {
            foreach (var part in source.Parts)
            {
                string text = Format(part);
                // Grouping: '+' binds tighter than '|', so an AnyOf inside either, or a WithModifiers inside a
                // WithModifiers, is put in parentheses (else it would read back flattened or regrouped).
                if (infix && IsInfix(part) && (part.CompositeMode == CompositeMode.AnyOf || source.CompositeMode == CompositeMode.WithModifiers))
                    text = $"({text})";
                parts.Add(text);
            }
        }
        finally { InputSource.LeaveParts(); }

        if (infix)
            return string.Join(source.CompositeMode == CompositeMode.AnyOf ? " | " : " + ", parts);
        string name = source.CompositeMode switch
        {
            CompositeMode.AnyOf => "anyof",
            CompositeMode.WithModifiers => "withmodifiers",
            _ => source.CompositeMode.ToString().ToLowerInvariant(),
        };
        return $"{name}({string.Join(", ", parts)})";
    }

    // An AnyOf or WithModifiers of two parts or more, written with ' | ' or ' + ' (fewer parts: anyof(…), withmodifiers(…)).
    private static bool IsInfix(InputSource source)
        => source is { Kind: SourceKind.Composite, CompositeMode: CompositeMode.AnyOf or CompositeMode.WithModifiers } && source.Parts.Count >= 2;

    // A pose name as "@type:<name>/*" writes it: quoted when it is not bare (then "/*" follows the closing quote).
    private static string PoseName(string name) => Quote(name);

    private static readonly string[] PoseParts = { "/position", "/orientation", "/linear_velocity", "/angular_velocity" };

    // The backend pose a pose or ray composite is made of (InputSource.Pose(type, name) / Ray(type, name)), or null.
    private static (string DeviceType, string Name, int Device)? BackendPose(InputSource source)
    {
        int count = source.CompositeMode == CompositeMode.Pose ? 4 : 2;
        if (source.Parts.Count != count) return null;
        var first = source.Parts[0];
        if (first == null || first.Kind != SourceKind.DeviceControl || first.ControlName == null || !first.ControlName.EndsWith(PoseParts[0], StringComparison.Ordinal)) return null;
        string name = first.ControlName[..^PoseParts[0].Length];
        for (int i = 0; i < count; i++)
        {
            var part = source.Parts[i];
            if (part == null || part.Kind != SourceKind.DeviceControl || part.DeviceType != first.DeviceType || part.Device != first.Device
                || part.ControlName != name + PoseParts[i]) return null;
        }
        return (first.DeviceType ?? string.Empty, name, first.Device);
    }
}
