using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// The source path grammar (<see cref="InputSourcePath"/>) beyond <see cref="InputSourcePathCoverageTests"/> (which has
/// every enum value, and every spelling, spacing and lenient form as a path-to-canonical table): every device index form
/// of every kind (raw buttons and axes by number on each pad, sticks, sensors, touchpads, fingers, backend controls)
/// round-trips through format and parse with every field that names the source; composites keep their tree for every
/// part kind and nesting the parser can produce; the canonical form is a fixed point
/// (format(parse(format(parse(s)))) == format(parse(s))) for every documented form; junk and a seeded fuzz of thousands
/// of near-paths only ever get a <see cref="FormatException"/> (TryParse: null), so GDScript, which catches only that,
/// never sees an exception; GDScript's path arguments (the rebinding API) parse exactly as C# does and report a bad
/// path as an error naming the method. The forms that do not round-trip are in StagesSuspectedBugTests.
/// </summary>
[Collection("Godot")]
public sealed class InputSourcePathFuzzTests
{
    private static string Format(InputSource source) => InputSourcePath.Format(source);

    private static InputSource RoundTrip(InputSource source) => InputSourcePath.Parse(Format(source));

    /// <summary>The fields that name a source, recursively: two sources with equal identities read the same input.</summary>
    private static string Identity(InputSource s)
    {
        if (s == null) return "null";
        string own = s.Kind switch
        {
            SourceKind.Key => $"{s.Key}/{s.KeyMatch}/{s.KeySide}",
            SourceKind.KeyAxis1D => $"{s.NegativeKey}/{s.PositiveKey}/{s.KeyMatch}",
            SourceKind.KeyAxis2D => $"{s.UpKey}/{s.DownKey}/{s.NegativeKey}/{s.PositiveKey}/{s.KeyMatch}",
            SourceKind.MouseButton => s.MouseButton.ToString(),
            SourceKind.JoyButton => $"{s.JoyButton}/{s.RawIndex}/{s.Device}",
            SourceKind.JoyAxis => $"{s.JoyAxis}/{s.RawIndex}/{s.AxisRange}/{s.Device}",
            SourceKind.JoyStick => $"{s.JoyStick}/{s.Device}",
            SourceKind.Motion => $"{s.MotionSensor}/{s.MotionOfHandheld}/{(s.MotionOfHandheld ? 0 : s.Device)}",
            SourceKind.JoyTouchpad => $"{s.TouchpadChannel}/{s.TouchpadIndex}/{s.Device}",
            SourceKind.Touch => $"{s.TouchChannel}/{s.TouchIndex}",
            SourceKind.Pen => s.PenChannel.ToString(),
            SourceKind.Gesture => s.GestureChannel.ToString(),
            SourceKind.InputMapAction => s.InputMapAction,
            SourceKind.Virtual => s.VirtualName,
            SourceKind.DeviceControl => $"{s.DeviceType}/{s.ControlName}/{s.Device}",
            SourceKind.Composite => $"{s.CompositeMode}({string.Join(",", s.Parts.Select(Identity))})",
            _ => string.Empty,
        };
        return $"{s.Kind}:{own}";
    }

    private static void ShouldRoundTrip(InputSource source)
    {
        var back = RoundTrip(source);
        Identity(back).Should().Be(Identity(source), $"'{Format(source)}' names the source it was written from");
    }

    // ------------------------------------------------------------------
    //  Indices: pads, raw numbers, fingers, touchpads, backend devices
    // ------------------------------------------------------------------

    [Fact]
    public void RawButtonsAndAxes_ByNumber_RoundTrip_OnAnyPadAndEachPad()
    {
        foreach (int device in new[] { SourceKey.AnyDevice, 0, 1, 7, 15 })
        {
            foreach (int index in new[] { 0, 1, 20, 21, 64, 127 })
            {
                ShouldRoundTrip(InputSource.ForJoyButtonIndex(index, device));
                foreach (JoyAxisRange range in Enum.GetValues<JoyAxisRange>())
                    ShouldRoundTrip(InputSource.ForJoyAxisIndex(index, device, range));
            }
            foreach (JoyStickSide side in Enum.GetValues<JoyStickSide>()) ShouldRoundTrip(InputSource.ForJoyStick(side, device));
            foreach (var button in new[] { JoyButton.A, JoyButton.LeftStick, JoyButton.RightStick, JoyButton.Touchpad, JoyButton.Misc1 })
                ShouldRoundTrip(InputSource.ForJoyButton(button, device));
            foreach (var axis in new[] { JoyAxis.LeftX, JoyAxis.TriggerRight })
                foreach (JoyAxisRange range in Enum.GetValues<JoyAxisRange>())
                    ShouldRoundTrip(InputSource.ForJoyAxis(axis, device, range));
        }
    }

    [Fact]
    public void EveryChannel_OfTouchPenGestureMotionAndTouchpad_AndBackendControls_RoundTripsWithItsIndices()
    {
        foreach (PenChannel channel in Enum.GetValues<PenChannel>()) ShouldRoundTrip(InputSource.ForPen(channel));
        foreach (GestureChannel channel in Enum.GetValues<GestureChannel>()) ShouldRoundTrip(InputSource.ForGesture(channel));
        foreach (int finger in new[] { SourceKey.AnyDevice, 0, 1, 9 })
            foreach (TouchChannel channel in Enum.GetValues<TouchChannel>())
                ShouldRoundTrip(InputSource.ForTouch(channel, finger));
        foreach (int device in new[] { SourceKey.AnyDevice, 0, 3 })
            foreach (int touchpad in new[] { 0, 1, 3 })
                foreach (TouchpadChannel channel in Enum.GetValues<TouchpadChannel>())
                    ShouldRoundTrip(InputSource.ForJoyTouchpad(channel, device, touchpad));
        foreach (MotionSensor sensor in Enum.GetValues<MotionSensor>())
            foreach (int? pad in new int?[] { null, SourceKey.AnyDevice, 0, 2 })
                ShouldRoundTrip(InputSource.ForMotion(sensor, pad));
        foreach (int device in new[] { SourceKey.AnyDevice, 0, 1, 12 })
        {
            ShouldRoundTrip(InputSource.ForDeviceControl("wheel", "steering", device));
            ShouldRoundTrip(InputSource.ForDeviceControl("xr", "left_hand/trigger", device));
            ShouldRoundTrip(InputSource.Pose("xr", "aim", device));
            ShouldRoundTrip(InputSource.Ray("xr", "aim", device));
        }
    }

    [Fact]
    public void EveryMouseKind_AndEveryKeyAxis_RoundTrips()
    {
        ShouldRoundTrip(InputSource.ForMouseMotion());
        ShouldRoundTrip(InputSource.ForMouseScreenMotion());
        ShouldRoundTrip(InputSource.ForMousePosition());
        ShouldRoundTrip(InputSource.ForMouseWheel());
        ShouldRoundTrip(InputSource.ForKeyAxis1D(Key.D, Key.A));
        ShouldRoundTrip(InputSource.ForKeyAxis2D(Key.Up, Key.Down, Key.Left, Key.Right));
        ShouldRoundTrip(InputSource.ForKeyAxis2D(Key.I, Key.K, Key.J, Key.L));
        ShouldRoundTrip(InputSource.ForKeyAxis1D(Key.Kp6, Key.Kp4));
    }

    // ------------------------------------------------------------------
    //  Composites
    // ------------------------------------------------------------------

    [Fact]
    public void Composites_KeepTheirTree_ForEveryNestingTheParserCanProduce()
    {
        var key = InputSource.ForKey(Key.A);
        var half = InputSource.ForJoyAxis(JoyAxis.LeftX, 1, JoyAxisRange.Positive);
        var negHalf = InputSource.ForJoyAxisIndex(7, SourceKey.AnyDevice, JoyAxisRange.Negative);
        var held = InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.Ctrl, KeyLocation.Left), InputSource.ForKey(Key.Shift), half);
        var any = InputSource.Composite(CompositeMode.AnyOf, held, negHalf, InputSource.ForMouseButton(MouseButton.Left));
        ShouldRoundTrip(held);
        ShouldRoundTrip(any);
        ShouldRoundTrip(InputSource.Composite(CompositeMode.Axis1D, any, key));
        ShouldRoundTrip(InputSource.Composite(CompositeMode.Axis2D, held, InputSource.Nothing(), negHalf,
            InputSource.Composite(CompositeMode.Axis1D, InputSource.ForKey(Key.Q), InputSource.ForKey(Key.E))));
        ShouldRoundTrip(InputSource.Composite(CompositeMode.Axis3D, key, key, key, key, key, key));
        ShouldRoundTrip(InputSource.Composite(CompositeMode.Axis4D, key, key, key, key, key, key, key, any));
        ShouldRoundTrip(InputSource.Pose(InputSource.ForVirtual("p"), InputSource.ForVirtual("o")));
        ShouldRoundTrip(InputSource.Pose2D(InputSource.ForVirtual("p"), InputSource.ForVirtual("h"), InputSource.ForVirtual("v")));
        ShouldRoundTrip(InputSource.Ray(InputSource.ForMousePosition()));
        ShouldRoundTrip(InputSource.Ray(InputSource.ForTouch(TouchChannel.Position, 1)));
        ShouldRoundTrip(InputSource.Composite(CompositeMode.AnyOf, InputSource.Pose("xr", "aim", 0), InputSource.Pose("xr", "grip", 1)));
        // A held modifier on an axis composite, and an axis composite inside "the strongest of".
        ShouldRoundTrip(InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.Alt), InputSource.Composite(CompositeMode.Axis1D, key, InputSource.ForKey(Key.B))));
        ShouldRoundTrip(InputSource.Composite(CompositeMode.AnyOf, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D), InputSource.ForJoyStick(JoyStickSide.Left)));
    }



    // ------------------------------------------------------------------
    //  Canonical form and malformed input, fuzzed
    // ------------------------------------------------------------------

    private static readonly string[] Seeds =
    {
        "key:space", "keycode:a", "keylabel:z", "key:left_shift", "keys:a/d", "keys:w/s/a/d", "wasd", "arrows", "mouse:left",
        "mouse:wheel_up", "mouse:motion", "mouse:position", "mouse:wheel", "mouse:screen_motion", "pad:a", "pad[2]:b",
        "pad:button12", "pad:left_x", "pad:left_y-", "pad:axis7+", "pad:left_stick", "pad[1]:right_stick", "pad:l3", "pad:rt",
        "pad:gyroscope", "device:accelerometer", "pad:touchpad/position", "pad[3]:touchpad1/fingers", "touch:pressed",
        "touch[1]:drag", "touch:contact", "touch:count", "pen:pressure", "pen:sample", "gesture:pinch", "inputmap:jump",
        "virtual:touch_move", "@wheel:steering", "@xr1:trigger", "@xr:hand", "skeleton(@xr1:hand)", "pose(@xr:aim)",
        "pose(@xr:grip/position, @xr:grip/orientation)", "pose2d(virtual:p, virtual:h)", "ray(@xr:aim)", "ray(mouse:position)",
        "ray(virtual:origin, virtual:dir)", "key:ctrl + key:s", "mouse:left | pad:rt", "key:a | key:ctrl + key:b",
        "axis1d(pad:lt, pad:rt)", "axis2d(pad:dpad_up, pad:dpad_down, pad:dpad_left, pad:dpad_right)",
        "axis3d(key:a, key:d, key:q, key:e, key:w, key:s)", "axis2d(key:w, none, key:a, key:d)",
        "axis4d(key:a, key:b, key:c, key:d, key:e, key:f, key:g, key:h)", "axis1d(key:a | key:left, pad:rt)",
        "key:shift + pad:left_x+", "pad:left_x+ + key:a", "none",
    };

    private static readonly string[] Junk =
    {
        "+", "-", "|", ",", "(", ")", ":", "@", " ", "  ", "\t", "0", "9", "99999999999", "-1", "_", "/", "a", "Z", "é", "٣", "\0",
        "key", "pad", "none", "axis1d(", "pose(", "skeleton(", "@xr", "virtual:", "::", "++", "||", ",,", "()", ")(",
    };

    [Fact]
    public void TheCanonicalForm_IsAFixedPoint_ForEveryDocumentedForm()
    {
        foreach (var path in Seeds)
        {
            var canonical = Format(InputSourcePath.Parse(path));
            Format(InputSourcePath.Parse(canonical)).Should().Be(canonical, $"'{path}' formats to '{canonical}', which must parse back to itself");
            Identity(InputSourcePath.Parse(canonical)).Should().Be(Identity(InputSourcePath.Parse(path)));
        }
    }

    [Fact]
    public void FuzzedPaths_OnlyEverFailWithAFormatException_TryParseNeverThrows_AndWhatParsesIsCanonicalAgain()
    {
        var random = new Random(20261213);   // fixed: a failure names its input, and the run is the same everywhere
        var unexpected = new List<string>();
        var unstable = new List<string>();
        int parsed = 0, refused = 0;
        // Every pair of junk pieces first (systematic), then mutated documented paths (seeded).
        var inputs = Junk.SelectMany(x => Junk, (x, y) => x + y).Concat(Enumerable.Range(0, 6000).Select(_ => Mutate(random, Seeds[random.Next(Seeds.Length)])));
        foreach (string text in inputs)
        {
            InputSource source;
            try { source = InputSourcePath.Parse(text); }
            catch (FormatException)
            {
                refused++;
                InputSourcePath.ParseOrNull(text).Should().BeNull();
                continue;
            }
            catch (Exception e)
            {
                unexpected.Add($"{Escape(text)} -> {e.GetType().Name}: {e.Message}");
                continue;
            }
            parsed++;
            // A name holding a parenthesis is accepted (StagesSuspectedBugTests.ANameWithAParenthesis_IsRefused) and its
            // canonical form may not parse: kept out of the fixed-point check so the check still guards everything else.
            if (HasParenthesisInAName(source)) continue;
            string canonical;
            try
            {
                canonical = Format(source);
                if (Format(InputSourcePath.Parse(canonical)) != canonical) unstable.Add($"{Escape(text)} -> {canonical}");
            }
            catch (Exception e)
            {
                unstable.Add($"{Escape(text)} -> {Format(source)}: {e.GetType().Name}: {e.Message}");
            }
        }
        unexpected.Should().BeEmpty("a malformed path is a FormatException, never another exception (GDScript only catches that one)");
        unstable.Should().BeEmpty("what a path parses to formats to a path that parses to the same");
        parsed.Should().BeGreaterThan(250, "the fuzz must reach valid paths too");
        refused.Should().BeGreaterThan(500, "and malformed ones");
    }

    private static bool HasParenthesisInAName(InputSource s)
    {
        if (s == null) return false;
        if (s.Kind == SourceKind.Composite) return s.Parts.Any(HasParenthesisInAName);
        string names = s.DeviceType + s.ControlName + s.VirtualName + s.InputMapAction;
        return names.Contains('(') || names.Contains(')');
    }

    private static string Escape(string text) => "'" + text.Replace("\0", "\\0").Replace("\t", "\\t") + "'";

    private static string Mutate(Random random, string seed)
    {
        var text = new System.Text.StringBuilder(seed);
        int edits = 1 + random.Next(3);
        for (int e = 0; e < edits; e++)
        {
            int at = text.Length == 0 ? 0 : random.Next(text.Length + 1);
            switch (random.Next(5))
            {
                case 0: text.Insert(at, Junk[random.Next(Junk.Length)]); break;
                case 1:
                    if (text.Length > 0) text.Remove(Math.Min(at, text.Length - 1), 1 + random.Next(Math.Min(3, text.Length - Math.Min(at, text.Length - 1))));
                    break;
                case 2: text.Insert(at, " + " + Seeds[random.Next(Seeds.Length)]); break;
                case 3: text.Insert(at, " | " + Seeds[random.Next(Seeds.Length)]); break;
                default:
                    if (text.Length > 0) text[Math.Min(at, text.Length - 1)] = Junk[random.Next(Junk.Length)][0];
                    break;
            }
        }
        return text.ToString();
    }

    // ------------------------------------------------------------------
    //  GDScript: a source given as a path
    // ------------------------------------------------------------------

    private const string RebindSource = """
        extends RefCounted
        func rebind(user, id: String, path):
            var result = user.rebinding.rebind(id, path, 0, 0)
            var slot = user.rebinding.get_slot(id)
            return {"result": result, "source": slot["current_source"]}
        func conflicts(user, id: String, path):
            return user.rebinding.find_conflicts(id, path, 1)
        func rebind_part(user, id: String, part: int, path):
            return user.rebinding.rebind_part(id, part, path, 0, 0)
        """;

    [Fact]
    public void GDScript_GivesAPath_ThatParsesExactlyAsInCSharp_AndABadOneIsAnErrorNotAnException()
    {
        var jump = Make.Action("grammar_gd_jump");
        var other = Make.Action("grammar_gd_other");
        var binding = Make.Bind(jump, Key.Space);
        binding.RebindId = "grammar_jump";
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var script = new GDScript { SourceCode = RebindSource };
        Assert.Equal(Error.Ok, script.Reload());
        var runner = new RefCounted();
        runner.SetScript(script);
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var axis = Make.Bind(Make.Action("grammar_gd_axis", ActionValueKind.Axis1D), InputSourcePath.Parse("axis1d(key:a, key:d)"));
            axis.RebindId = "grammar_axis";
            user.PushContext(Make.Context("grammar_gd", binding, Make.Bind(other, Key.Q), axis));
            foreach (var path in new[] { "key:f", "KEYCODE : Left_Ctrl", "key:ctrl + key:s", "pad[2]:axis7-", "pad:l3 | mouse:left", "@wheel[1]:steering",
                                         "axis1d(pad:lt, pad:rt)" })
            {
                log.Clear();
                var answer = runner.Call("rebind", user, "grammar_jump", path).AsGodotDictionary();
                log.Entries.Should().BeEmpty($"'{path}' is a path");
                answer["result"].VariantType.Should().Be(Variant.Type.Dictionary, $"'{path}' is rebound");
                var given = answer["source"].As<InputSource>();
                Identity(given).Should().Be(Identity(InputSourcePath.Parse(path)), $"GDScript's '{path}' is C#'s");
                Format(given).Should().Be(Format(InputSourcePath.Parse(path)));
            }

            var before = Format(user.Rebinding.GetSlot("grammar_jump").CurrentSource);
            foreach (var bad in new[] { "key:nope", "", "   ", "pad[99999999999]:a", "axis1d(key:a)", "skeleton(key:a)" })
            {
                log.Clear();
                Variant answer = default;
                var call = () => answer = runner.Call("rebind", user, "grammar_jump", bad);
                call.Should().NotThrow($"'{bad}' is refused inside the call");
                answer.AsGodotDictionary()["result"].VariantType.Should().Be(Variant.Type.Nil, $"'{bad}' rebinds nothing");
                string why = Assert.Throws<FormatException>(() => InputSourcePath.Parse(bad)).Message;
                log.Entries.Should().Contain(e => e.Message.Contains($".rebind: {why}"), $"'{bad}' is reported with the parser's reason, naming the method");
                log.Entries.Should().NotContain(e => e.Message.Contains("Exception"), "no C# exception reaches the script");
                Format(user.Rebinding.GetSlot("grammar_jump").CurrentSource).Should().Be(before, "a refused path leaves the slot as it was");

                log.Clear();
                var conflicts = runner.Call("conflicts", user, "grammar_jump", bad).AsGodotArray();
                conflicts.Should().BeEmpty();
                log.Entries.Should().Contain(e => e.Message.Contains($".find_conflicts: {why}"));
                log.Entries.Should().NotContain(e => e.Message.Contains("Exception"));
            }

            log.Clear();
            runner.Call("conflicts", user, "grammar_jump", "key:q").AsGodotArray().Should().HaveCount(1, "a path finds the conflict a source does");
            log.Entries.Should().BeEmpty();

            // One part of a composite slot, by path.
            log.Clear();
            runner.Call("rebind_part", user, "grammar_axis", 1, "pad[2]:rt").AsGodotDictionary().Should().NotBeNull();
            log.Entries.Should().BeEmpty();
            Format(user.Rebinding.GetSlot("grammar_axis").CurrentSource).Should().Be("axis1d(key:a, pad[2]:trigger_right)");
            runner.Call("rebind_part", user, "grammar_axis", 0, "pad[2]:nope").VariantType.Should().Be(Variant.Type.Nil, "a bad path rebinds no part");
            log.Entries.Should().Contain(e => e.Message.Contains(".rebind_part: ") && e.Message.Contains("unknown pad control"));
            Format(user.Rebinding.GetSlot("grammar_axis").CurrentSource).Should().Be("axis1d(key:a, pad[2]:trigger_right)");
        }
        finally
        {
            OS.RemoveLogger(log);
            runner.Dispose();
            host.Free();
        }
    }
}
