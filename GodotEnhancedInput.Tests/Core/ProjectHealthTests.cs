using System.IO;
using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>HLT-1 … HLT-6: the project health audit's fixes — settings that did nothing, a property clash, one device-kind rule, public API now tested.</summary>
[Collection("Godot")]
public class ProjectHealthTests
{
    [Fact]
    public void AConfigsPromptIcons_DrawThePlayersPrompts()
    {
        var jump = Make.Action("jump");
        var gameplay = Make.Context("gameplay", Make.Bind(jump, Key.Space));
        var space = new PlaceholderTexture2D();
        var icons = new PromptIconSet();
        icons.Icons[InputPrompts.GetIconKey(InputSource.ForKey(Key.Space))] = space;
        var config = new EnhancedInputConfig { Name = "game", PromptIcons = icons };
        config.Contexts.Add(gameplay);
        config.StartupContexts.Add(gameplay);
        using var rig = new Rig().Add(gameplay);
        rig.Player.GetPromptIcon(jump).Should().BeNull("no configuration yet");
        rig.Player.GetPromptBBCode(jump).Should().Contain("[b]", "text without icons");

        rig.Player.LoadConfiguration(config);
        rig.Player.PromptIcons.Should().BeSameAs(icons);
        rig.Player.GetPromptIcon(jump).Should().BeSameAs(space);
        var own = new PromptIconSet();
        rig.Player.PromptIcons = own;
        rig.Player.PromptIcons.Should().BeSameAs(own, "one set on the player wins over the configuration's");
    }

    [Fact]
    public void AConfigsPresets_AreListed_AndAppliedByName()
    {
        var jump = Make.Action("jump");
        var dir = Path.Combine(Path.GetTempPath(), "gei-presets-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "left-handed.json").Replace('\\', '/');
            var preset = new InputProfile();
            preset.SetSetting("look_sensitivity", 2.5);
            preset.Save(path).Should().Be(Error.Ok);
            var config = new EnhancedInputConfig { Name = "game", ProfilePresets = new[] { path } };
            config.Actions.Add(jump);
            using var rig = new Rig();
            rig.Player.LoadConfiguration(config);
            rig.Player.GetPresets().Should().Equal("left-handed");
            rig.Player.ApplyPreset("left-handed").Should().Be(ProfileLoadStatus.Loaded);
            rig.Player.GetSetting("look_sensitivity").Should().Be(2.5);
            rig.Player.ApplyPreset("no such preset").Should().NotBe(ProfileLoadStatus.Loaded);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void AModesOptionalDevices_KeepIt_InsteadOfSwitchingAway()
    {
        var keyboard = InputControlScheme.Create("keyboard", DeviceKinds.None, new[] { "kbm" }, switchOn: DeviceKinds.KeyboardMouse);
        var pad = InputControlScheme.Create("gamepad", DeviceKinds.None, new[] { "pad" }, switchOn: DeviceKinds.Joypad);
        using var rig = new Rig();
        rig.Player.ControlSchemes = new Godot.Collections.Array<InputControlScheme> { keyboard, pad };
        rig.Player.ActiveMode = keyboard;
        rig.Player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 0 });
        rig.Tick();
        rig.Player.ActiveMode.Should().BeSameAs(pad, "a pad switches to the gamepad mode");

        keyboard.OptionalDevices = DeviceKinds.Joypad;
        rig.Press(Key.A).Tick();
        rig.Player.ActiveMode.Should().BeSameAs(keyboard);
        rig.Player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.B, Pressed = true, Device = 0 });
        rig.Tick();
        rig.Player.ActiveMode.Should().BeSameAs(keyboard, "the keyboard mode can also use a pad, so it stays");
    }

    [Fact]
    public void TheDockAndThePrompts_AgreeOnEverySourcesDeviceKind()
    {
        var sources = new[]
        {
            InputSource.ForKey(Key.A), InputSource.ForMouseButton(MouseButton.Left), InputSource.ForMouseMotion(),
            InputSource.ForJoyButton(JoyButton.A), InputSource.ForJoyStick(JoyStickSide.Left), InputSource.ForTouch(TouchChannel.Pressed),
            InputSource.ForPen(PenChannel.Pressure), InputSource.ForVirtual("v"), InputSource.ForInputMapAction("ui_accept"),
            InputSource.ForGesture(GestureChannel.Pinch), InputSource.ForMouseWheel(), InputSource.Nothing(),
            InputSource.Composite(CompositeMode.Axis1D, InputSource.ForKey(Key.A), InputSource.ForJoyButton(JoyButton.B)),
        };
        foreach (var source in sources)
            BindingEditing.DeviceKindOf(source).Should().Be(InputPrompts.DeviceKindOf(source), source.Describe());
        BindingEditing.DeviceKindOf(InputSource.ForInputMapAction("ui_accept")).Should().Be(InputDeviceKind.Other, "an InputMap action is no device of its own");
    }

    [Fact]
    public void ConfigFinders_NeverMatchABlankName()
    {
        var config = new EnhancedInputConfig { Name = "game" };
        config.ControlSchemes.Add(new InputControlScheme());
        config.HapticEffects.Add(new HapticEffect());
        config.TouchLayouts.Add(new TouchLayout());
        config.Actions.Add(new EnhancedInputAction());
        config.FindAction("").Should().BeNull();
        config.FindControlScheme("").Should().BeNull("as for actions and contexts, a blank name names nothing");
        config.FindControlScheme(null).Should().BeNull();
        config.FindHapticEffect("").Should().BeNull();
        config.FindTouchLayout("").Should().BeNull();
    }

    [Fact]
    public void PublicHelpers_NothingInThePluginCalls_StillWork()
    {
        var keyboard = InputControlScheme.Create("keyboard", DeviceKinds.KeyboardMouse, new[] { "kbm" });
        var touch = new TouchLayout { ResourceName = "lefty" };
        var config = new EnhancedInputConfig { Name = "game" };
        config.ControlSchemes.Add(keyboard);
        config.TouchLayouts.Add(touch);
        config.FindControlScheme("keyboard").Should().BeSameAs(keyboard);
        config.FindTouchLayout("lefty").Should().BeSameAs(touch);
        config.FindControlScheme("nope").Should().BeNull();

        var dir = Path.Combine(Path.GetTempPath(), "gei-touch-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "layout.json").Replace('\\', '/');
            touch.SaveJson(path).Should().Be(Error.Ok);
            TouchLayout.LoadJson(path).Should().NotBeNull("a saved layout loads back");
        }
        finally { Directory.Delete(dir, true); }

        var profile = new InputProfile();
        profile.SetSetting("a", 1);
        profile.SettingNames.Should().Contain("a");

        var jump = Make.Action("jump", ActionValueKind.Digital);
        jump.Triggers.Add(new HoldTrigger { HoldSeconds = 1f });
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        int canceled = 0;
        rig.Player.Bind(jump, ActionEvents.Canceled, _ => canceled++);
        rig.Press(Key.Space).Tick().Release(Key.Space).Tick();
        canceled.Should().Be(1, "let go before the hold");
        rig.Player.LastDelta.Should().BeApproximately(Rig.Dt, 1e-9);
        rig.Player.GetOrientation(0).Should().Be(Quaternion.Identity, "no fused orientation yet");
    }
}
