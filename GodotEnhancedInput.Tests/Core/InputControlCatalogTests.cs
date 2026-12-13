using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>EDT-3: the list of inputs the editor's input picker offers.</summary>
[Collection("Godot")]
public class InputControlCatalogTests
{
    [Fact]
    public void EveryPathParses_AndIsWrittenTheSameWayBack()
    {
        var entries = InputControlCatalog.Entries;
        entries.Should().HaveCountGreaterThan(150);
        foreach (var entry in entries)
        {
            var source = InputSourcePath.ParseOrNull(entry.Path);
            source.Should().NotBeNull($"{entry} should parse");
            InputSourcePath.Format(source).Should().Be(entry.Path, $"{entry} should round-trip");
            entry.Label.Should().NotBeNullOrWhiteSpace();
            // An enum value with no name would show as its number (the digit keys are called "0" to "9").
            if (entry.Group != "Keyboard/Digits") long.TryParse(entry.Label, out _).Should().BeFalse($"{entry} needs a name, not a number");
            if (entry.Group.StartsWith("Keyboard"))
                entry.Keywords.Split(' ').Where(word => long.TryParse(word, out var _)).Should().BeEmpty($"{entry} should be a named key");
            entry.Group.Should().NotBeNullOrWhiteSpace();
        }
        // One input can sit in several sections (axis 0 is roll and steering), but only once in each.
        entries.Select(e => $"{e.Group}|{e.Path}").Should().OnlyHaveUniqueItems();
        // A part comes after the control it belongs to, in the same group.
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].Parent.Length == 0) continue;
            int whole = entries.ToList().FindIndex(e => e.Group == entries[i].Group && e.Path == entries[i].Parent);
            InputControlCatalog.ParentOf(entries[i]).Should().BeSameAs(whole >= 0 ? entries[whole] : null);
            whole.Should().BeInRange(0, i - 1, $"{entries[i]} belongs to {entries[i].Parent}, listed before it");
            entries[whole].Group.Should().Be(entries[i].Group);
            entries[whole].Parent.Should().BeEmpty("parts are one level deep");
        }
    }

    [Fact]
    public void SticksTheDpadAndTheWheelHoldTheirParts()
    {
        string[] PartsOf(string path) => InputControlCatalog.Entries.Where(e => e.Parent == path && !e.Group.StartsWith("Joysticks") && e.Controllers == ControllerFamilies.None).Select(e => e.Path).ToArray();
        PartsOf("pad:left_stick").Should().Equal("pad:left_y-", "pad:left_y+", "pad:left_x-", "pad:left_x+", "pad:left_x", "pad:left_y");
        PartsOf("pad:right_stick").Should().HaveCount(6);
        PartsOf("axis2d(pad:dpad_up, pad:dpad_down, pad:dpad_left, pad:dpad_right)").Should().Equal("pad:dpad_up", "pad:dpad_down", "pad:dpad_left", "pad:dpad_right");
        PartsOf("mouse:wheel").Should().Equal("mouse:wheel_up", "mouse:wheel_down", "mouse:wheel_left", "mouse:wheel_right");
        InputControlCatalog.Find("pad:left_y-").Label.Should().Be("Up");
        InputControlCatalog.Entries.Where(e => e.Matches("left stick up")).Select(e => e.Path).Should().Contain("pad:left_y-")
            .And.NotContain(p => p.Contains("dpad"), "the d-pad only shares a section with the sticks");
        InputControlCatalog.Entries.Where(e => e.Matches("numpad")).Should().Contain(e => e.Path == "key:kp1");
        InputControlCatalog.Entries.Where(e => e.Matches("d-pad left")).Select(e => e.Path).Should().Contain("pad:dpad_left");
        InputControlCatalog.Find("pad:left_stick_press").Group.Should().Be("Gamepad/Generic/Sticks and d-pad");
    }

    [Fact]
    public void JoysticksWheelsAndEyeTrackersAreListed()
    {
        InputControlEntry[] In(string group) => InputControlCatalog.Entries.Where(e => e.Group == group).ToArray();
        var flight = In("Joysticks and wheels/Flight stick");
        flight.Single(e => e.Parent.Length == 0 && e.Kind == ActionValueKind.Axis2D && e.Path.Contains("axis0")).Path
            .Should().Be("axis2d(pad:axis1-, pad:axis1+, pad:axis0-, pad:axis0+)");
        flight.Select(e => e.Path).Should().Contain(new[] { "pad:axis2", "pad:axis3", "pad:button0", "pad:dpad_up" });
        var wheel = In("Joysticks and wheels/Racing wheel and pedals");
        wheel.First().Path.Should().Be("pad:axis0");
        wheel.Where(e => e.Parent == "pad:axis0").Select(e => e.Path).Should().Equal("pad:axis0-", "pad:axis0+");
        In("Joysticks and wheels/Axes by number").Count(e => e.Parent.Length == 0).Should().Be((int)JoyAxis.Max);
        In("Joysticks and wheels/Buttons by number").Should().HaveCount(32);
        InputSourcePath.Parse("pad:axis3+").Should().Match<InputSource>(s => s.RawIndex == 3 && s.AxisRange == JoyAxisRange.Positive);
        InputControlCatalog.GroupNotes.Should().ContainKey("Joysticks and wheels");

        In("Eye tracker").Select(e => e.Path).Should().Contain("@eye:gaze").And.Contain("@eye:head/orientation");
        InputControlCatalog.Entries.Where(e => e.Matches("steering")).Should().Contain(e => e.Path == "pad:axis0");
        InputControlCatalog.Entries.Where(e => e.Matches("hat")).Should().Contain(e => e.Path == "pad:dpad_left");
        InputControlCatalog.Entries.Where(e => e.Matches("pedal")).Should().Contain(e => e.Path == "pad:axis2");
        // A word must start a word: "left stick" finds no joystick hat ("joystick"), "lt" no Alt.
        InputControlCatalog.Entries.Where(e => e.Matches("left stick")).Should().NotContain(e => e.Label.StartsWith("Hat"));
        InputControlCatalog.Entries.Where(e => e.Matches("lt")).Should().NotContain(e => e.Path == "key:alt");
        InputControlCatalog.Entries.Where(e => e.Matches("leftstick")).Should().Contain(e => e.Path == "pad:left_stick");
        InputControlCatalog.Find("ray(mouse:position)").Kind.Should().Be(ActionValueKind.Ray3D);
    }

    [Fact]
    public void StickPressesHaveAPathOfTheirOwn()
    {
        InputSourcePath.Format(InputSource.ForJoyButton(JoyButton.LeftStick)).Should().Be("pad:left_stick_press");
        InputSourcePath.Format(InputSource.ForJoyButton(JoyButton.RightStick, 1)).Should().Be("pad[1]:right_stick_press");
        InputSourcePath.Parse("pad:left_stick_press").JoyButton.Should().Be(JoyButton.LeftStick);
        InputSourcePath.Parse("pad:r3").JoyButton.Should().Be(JoyButton.RightStick);
        InputSourcePath.Parse("pad:L3").Kind.Should().Be(SourceKind.JoyButton);
        InputSourcePath.Parse("pad:left_stick").Kind.Should().Be(SourceKind.JoyStick);
        InputDeviceLayout.Gamepad().Controls.Select(c => c.Path).Should().OnlyHaveUniqueItems().And.Contain("pad:left_stick_press");
    }

    [Fact]
    public void FindsEntriesByPath_AndKnowsWhichCanBeCompoundParts()
    {
        InputControlCatalog.Find("key:w").Should().NotBeNull();
        InputControlCatalog.Find("key:w").CanBePart.Should().BeTrue();
        InputControlCatalog.Find("key:left_shift").Group.Should().Be("Keyboard/Modifiers");
        InputControlCatalog.Find("mouse:wheel_up").CanBePart.Should().BeTrue();
        InputControlCatalog.Find("pad:trigger_left").CanBePart.Should().BeTrue();
        InputControlCatalog.Find("pad:left_y-").CanBePart.Should().BeTrue();
        InputControlCatalog.Find("pad:left_stick").CanBePart.Should().BeFalse();
        InputControlCatalog.Find("keys:w/s/a/d").CanBePart.Should().BeFalse();
        InputControlCatalog.Find("keys:a/d").CanBePart.Should().BeFalse();
        InputControlCatalog.Find("axis2d(pad:dpad_up, pad:dpad_down, pad:dpad_left, pad:dpad_right)").Kind.Should().Be(ActionValueKind.Axis2D);
        InputControlCatalog.Find("none").CanBePart.Should().BeFalse();
        InputControlCatalog.Find("pad[2]:a").Should().BeNull();
    }

    [Fact]
    public void SearchFindsNamesFromEveryControllerFamily()
    {
        InputControlEntry[] Search(string text) => InputControlCatalog.Entries.Where(e => e.Matches(text)).ToArray();
        Search("cross").Select(e => e.Path).Should().Contain("pad:a");
        Search("lt").Select(e => e.Path).Should().Contain("pad:trigger_left");
        Search("zr").Select(e => e.Path).Should().Contain("pad:trigger_right");
        Search("wheel up").Select(e => e.Path).Should().Contain("mouse:wheel_up");
        Search("left shift").Select(e => e.Path).Should().Contain("key:left_shift");
        Search("pageup").Select(e => e.Path).Should().Contain("key:pageup");
        Search("wasd").Select(e => e.Path).Should().Contain("keys:w/s/a/d");
        Search("dpad_up").Select(e => e.Path).Should().Contain("pad:dpad_up");
        Search(string.Empty).Should().HaveCount(InputControlCatalog.Entries.Count);
    }

    [Fact]
    public void ControllerSections_UnderGamepadAndXR_OnePerMake()
    {
        var makes = new[] { "Gamepad/Xbox", "Gamepad/PlayStation", "Gamepad/Nintendo Switch", "Gamepad/Steam Deck",
            "XR/Meta Quest", "XR/Valve Index", "XR/Vive", "XR/Windows Mixed Reality" };
        var entries = InputControlCatalog.Entries;
        // Every entry under a make is limited to it, and only those are; generic inputs sit under Generic.
        foreach (var entry in entries)
            (entry.Controllers != ControllerFamilies.None).Should().Be(makes.Contains(entry.Group), entry.ToString());
        entries.Where(e => e.Group.StartsWith("Gamepad/") && !makes.Contains(e.Group)).Should().OnlyContain(e => e.Group.StartsWith("Gamepad/Generic/"));
        entries.Where(e => e.Group.StartsWith("XR/") && !makes.Contains(e.Group)).Should().OnlyContain(e => e.Group.StartsWith("XR/Generic/"));

        InputControlEntry In(string group, string path) => entries.Single(e => e.Group == group && e.Path == path);
        In("Gamepad/Xbox", "pad:a").Label.Should().Be("A");
        In("Gamepad/Xbox", "pad:a").Controllers.Should().Be(ControllerBrands.Xbox, "every Xbox pad");
        In("Gamepad/Xbox", "pad:paddle1").Label.Should().Be("P1 (Elite)");
        In("Gamepad/PlayStation", "pad:a").Label.Should().Be("Cross");
        In("Gamepad/PlayStation", "pad:a").Controllers.Should().Be(ControllerBrands.PlayStation, "the DualShock 4 and 3 too");
        In("Gamepad/PlayStation", "pad:back").Label.Should().Be("Create / Share");
        In("Gamepad/Nintendo Switch", "pad:a").Label.Should().Be("B", "the bottom face button is B on a Nintendo pad");
        In("Gamepad/Nintendo Switch", "pad:misc2").Label.Should().Be("C (Switch 2)");
        In("Gamepad/Steam Deck", "pad:paddle2").Label.Should().Be("L4");
        entries.Should().Contain(e => e.Group == "Gamepad/PlayStation" && e.Path == "pad:touchpad/position");
        entries.Should().NotContain(e => e.Group == "Gamepad/Xbox" && e.Path.StartsWith("pad:touchpad"));

        In("XR/Valve Index", "@xr:secondary").Label.Should().Be("Trackpad");
        In("XR/Valve Index", "@xr:ax_button").Controllers.Should().Be(ControllerFamilies.ValveIndex);
        In("XR/Vive", "@xr:primary").Label.Should().Be("Trackpad", "a Vive wand's primary input is its trackpad");
        In("XR/Meta Quest", "@xr:primary").Label.Should().Be("Thumbstick");
        entries.Where(e => e.Matches("dualsense cross")).Select(e => e.Group).Should().Equal("Gamepad/PlayStation");
        entries.Where(e => e.Matches("index trackpad")).Select(e => e.Group).Should().Contain("XR/Valve Index");
    }
}
