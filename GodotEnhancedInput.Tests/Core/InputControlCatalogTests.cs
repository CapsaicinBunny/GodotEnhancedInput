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
            var source = InputSourcePath.TryParse(entry.Path);
            source.Should().NotBeNull($"{entry} should parse");
            InputSourcePath.Format(source).Should().Be(entry.Path, $"{entry} should round-trip");
            entry.Label.Should().NotBeNullOrWhiteSpace();
            // An enum value with no name would show as its number (the digit keys are called "0" to "9").
            if (entry.Group != "Keyboard/Digits") long.TryParse(entry.Label, out _).Should().BeFalse($"{entry} needs a name, not a number");
            entry.Keywords.Split(' ').Where(word => long.TryParse(word, out var _)).Should().BeEmpty($"{entry} should be a named key");
            entry.Group.Should().NotBeNullOrWhiteSpace();
        }
        entries.Select(e => e.Path).Should().OnlyHaveUniqueItems();
        // A part comes after the control it belongs to, in the same group.
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].Parent.Length == 0) continue;
            int whole = entries.ToList().FindIndex(e => e.Path == entries[i].Parent);
            whole.Should().BeInRange(0, i - 1, $"{entries[i]} belongs to {entries[i].Parent}, listed before it");
            entries[whole].Group.Should().Be(entries[i].Group);
            entries[whole].Parent.Should().BeEmpty("parts are one level deep");
        }
    }

    [Fact]
    public void SticksTheDpadAndTheWheelHoldTheirParts()
    {
        string[] PartsOf(string path) => InputControlCatalog.Entries.Where(e => e.Parent == path).Select(e => e.Path).ToArray();
        PartsOf("pad:left_stick").Should().Equal("pad:left_y-", "pad:left_y+", "pad:left_x-", "pad:left_x+", "pad:left_x", "pad:left_y");
        PartsOf("pad:right_stick").Should().HaveCount(6);
        PartsOf("axis2d(pad:dpad_up, pad:dpad_down, pad:dpad_left, pad:dpad_right)").Should().Equal("pad:dpad_up", "pad:dpad_down", "pad:dpad_left", "pad:dpad_right");
        PartsOf("mouse:wheel").Should().Equal("mouse:wheel_up", "mouse:wheel_down", "mouse:wheel_left", "mouse:wheel_right");
        InputControlCatalog.Find("pad:left_y-").Label.Should().Be("Up");
        InputControlCatalog.Entries.Where(e => e.Matches("left stick up")).Select(e => e.Path).Should().Contain("pad:left_y-")
            .And.NotContain(p => p.Contains("dpad"), "the d-pad only shares a section with the sticks");
        InputControlCatalog.Entries.Where(e => e.Matches("numpad")).Should().Contain(e => e.Path == "key:kp1");
        InputControlCatalog.Entries.Where(e => e.Matches("d-pad left")).Select(e => e.Path).Should().Contain("pad:dpad_left");
        InputControlCatalog.Find("pad:left_stick_press").Group.Should().Be("Gamepad/Sticks and d-pad");
    }

    [Fact]
    public void StickPressesHaveAPathOfTheirOwn()
    {
        InputSourcePath.Format(InputSource.ForJoyButton(JoyButton.LeftStick)).Should().Be("pad:left_stick_press");
        InputSourcePath.Format(InputSource.ForJoyButton(JoyButton.RightStick, 1)).Should().Be("pad1:right_stick_press");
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
        InputControlCatalog.Find("pad2:a").Should().BeNull();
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
}
