using System;
using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>DEV-16: mappings limited to some kinds of controller (ActionBinding.Controllers).</summary>
[Collection("Godot")]
public class ControllerLimitTests
{
    private static InputEventJoypadButton Pad(int device, JoyButton button, bool pressed) => new() { Device = device, ButtonIndex = button, Pressed = pressed };

    // A DualSense on index 0 and an Xbox Series pad on index 1, both the player's.
    private static (EnhancedInput System, InputPlayer Player) TwoPads()
    {
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        system.NotifyJoypadConnection(0, true, "ds", "", "DualSense Wireless Controller");
        system.NotifyJoypadConnection(1, true, "xs", "", "Xbox Series X Controller");
        var player = Hosted.Runtime(system, InputRoute.ForDevices(system.GetJoypadDevice(0), system.GetJoypadDevice(1)));
        return (system, player);
    }

    private static void Run(Action<EnhancedInput, InputPlayer> test)
    {
        var (system, player) = TwoPads();
        try { test(system, player); }
        finally { system.Free(); }
    }

    [Fact]
    public void Sets_MatchTheirFamilies()
    {
        ControllerBrands.TypeOf(ControllerFamily.PlayStation5).Should().Be(ControllerFamilies.PlayStation5);
        ControllerBrands.Allows(ControllerBrands.PlayStation, ControllerFamily.PlayStation4).Should().BeTrue();
        ControllerBrands.Allows(ControllerBrands.PlayStation, ControllerFamily.XboxSeries).Should().BeFalse();
        ControllerBrands.Allows(ControllerBrands.Xbox, ControllerFamily.SteamVirtual).Should().BeTrue("Steam Input's pad presents itself as an Xbox pad");
        ControllerBrands.Allows(ControllerFamilies.None, ControllerFamily.Generic).Should().BeTrue("no limit: any controller");
        ControllerBrands.Allows(ControllerBrands.Nintendo, ControllerFamily.Unknown).Should().BeFalse("a pad not identified yet is another pad");
        ControllerBrands.Describe(ControllerBrands.PlayStation).Should().Be("PlayStation");
        ControllerBrands.Describe(ControllerFamilies.PlayStation5 | ControllerFamilies.PlayStation4).Should().Be("DualSense, DualShock 4");
        ControllerBrands.Describe(ControllerBrands.Xbox | ControllerFamilies.JoyConLeft).Should().Be("Xbox, Joy-Con (L)");
        ControllerBrands.StyleOf(ControllerBrands.PlayStation).Should().Be(JoypadStyle.PlayStation);
        ControllerBrands.StyleOf(ControllerBrands.Xbox | ControllerBrands.PlayStation).Should().BeNull();
        ControllerBrands.BrandNameOf(ControllerFamilies.PlayStation5).Should().Be("PlayStation");
        ControllerBrands.Overlap(ControllerBrands.Xbox, ControllerBrands.PlayStation).Should().BeFalse();
        ControllerBrands.Overlap(ControllerFamilies.None, ControllerBrands.PlayStation).Should().BeTrue();
    }

    [Fact]
    public void AMappingForOneMake_ReadsOnlyItsPads() => Run((system, player) =>
    {
        var jump = Make.Action("jump");
        var attack = Make.Action("attack");
        var any = Make.Action("any");
        var playstation = Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A));
        playstation.Controllers = ControllerBrands.PlayStation;
        var xbox = Make.Bind(attack, InputSource.ForJoyButton(JoyButton.A));
        xbox.Controllers = ControllerBrands.Xbox;
        player.AddContext(Make.Context("C", playstation, xbox, Make.Bind(any, InputSource.ForJoyButton(JoyButton.A))));

        system.FeedEvent(Pad(0, JoyButton.A, true));
        system.Tick(Rig.Dt);
        player.ReadBool(jump).Should().BeTrue("Cross on the DualSense");
        player.ReadBool(attack).Should().BeFalse("the Xbox mapping does not read the DualSense");
        player.ReadBool(any).Should().BeTrue();

        system.FeedEvent(Pad(0, JoyButton.A, false));
        system.FeedEvent(Pad(1, JoyButton.A, true));
        system.Tick(Rig.Dt);
        player.ReadBool(jump).Should().BeFalse();
        player.ReadBool(attack).Should().BeTrue("A on the Xbox pad");
        player.ReadBool(any).Should().BeTrue();
    });

    [Fact]
    public void SticksCompositesAndOnePad_AreLimitedToo() => Run((system, player) =>
    {
        var move = Make.Action("move", ActionValueKind.Axis2D);
        var steer = Make.Action("steer", ActionValueKind.Axis1D);
        var second = Make.Action("second");
        var stick = Make.Bind(move, InputSource.ForJoyStick(JoyStickSide.Left));
        stick.Controllers = ControllerBrands.Xbox;
        var composite = Make.Bind(steer, InputSourcePath.Parse("axis1d(pad:dpad_left, pad:dpad_right)"));
        composite.Controllers = ControllerBrands.Xbox;
        var explicitPad = Make.Bind(second, InputSourcePath.Parse("pad[0]:b"));
        explicitPad.Controllers = ControllerBrands.Xbox;
        player.AddContext(Make.Context("C", stick, composite, explicitPad));

        system.FeedEvent(new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.LeftX, AxisValue = 1f });
        system.FeedEvent(Pad(0, JoyButton.DpadRight, true));
        system.FeedEvent(Pad(0, JoyButton.B, true));
        system.Tick(Rig.Dt);
        player.ReadVector2(move).Should().Be(Vector2.Zero, "the DualSense's stick");
        player.ReadFloat(steer).Should().Be(0f);
        player.ReadBool(second).Should().BeFalse("pad 0 is a DualSense");

        system.FeedEvent(new InputEventJoypadMotion { Device = 1, Axis = JoyAxis.LeftX, AxisValue = -1f });
        system.FeedEvent(Pad(1, JoyButton.DpadLeft, true));
        system.Tick(Rig.Dt);
        player.ReadVector2(move).X.Should().BeApproximately(-1f, 1e-4f);
        player.ReadFloat(steer).Should().BeApproximately(-1f, 1e-4f);
    });

    [Fact]
    public void Prompts_ListTheMappingThatFitsThePadInUse() => Run((system, player) =>
    {
        var jump = Make.Action("jump");
        var playstation = Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A));
        playstation.Controllers = ControllerBrands.PlayStation;
        var xbox = Make.Bind(jump, InputSource.ForJoyButton(JoyButton.B));
        xbox.Controllers = ControllerBrands.Xbox;
        player.AddContext(Make.Context("C", playstation, xbox));

        system.FeedEvent(Pad(0, JoyButton.Y, true));   // the DualSense is in use
        player.GetPrompts(jump, DeviceKind.Joypad).Select(p => p.Text).Should().Equal("Cross");
        system.FeedEvent(Pad(1, JoyButton.Y, true));   // now the Xbox pad
        player.GetPrompts(jump, DeviceKind.Joypad).Select(p => p.Text).Should().Equal("B");
        player.GetPrompts(jump, DeviceKind.Joypad, JoypadStyle.PlayStation).Select(p => p.Text).Should().ContainSingle().Which.Should().Be("Cross", "a style asked for");
    });

    [Fact]
    public void Prompts_WithNoPadKnown_ShowEachInItsOwnStyle()
    {
        var jump = Make.Action("jump");
        var playstation = Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A));
        playstation.Controllers = ControllerBrands.PlayStation;
        var xbox = Make.Bind(jump, InputSource.ForJoyButton(JoyButton.B));
        xbox.Controllers = ControllerBrands.Xbox;
        using var rig = new Rig().Add(Make.Context("C", playstation, xbox));
        rig.Player.GetPrompts(jump, DeviceKind.Joypad).Select(p => p.Text).Should().Equal("Cross", "B");
    }

    [Fact]
    public void Capture_ForOneMake_IgnoresOtherPads() => Run((system, player) =>
    {
        var jump = Make.Action("jump");
        var playstation = Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A));
        playstation.Controllers = ControllerBrands.PlayStation;
        playstation.Rebindable("jump_ps");
        player.AddContext(Make.Context("C", playstation));

        player.StartCapture("jump_ps").Should().BeTrue();
        system.FeedEvent(Pad(1, JoyButton.X, true));
        player.IsCapturing.Should().BeTrue("an Xbox pad's press is not for a PlayStation slot");
        system.FeedEvent(Pad(0, JoyButton.Y, true));
        player.IsCapturing.Should().BeFalse();
        player.GetRebindSlot("jump_ps").CurrentSource.JoyButton.Should().Be(JoyButton.Y);
    });

    [Fact]
    public void Validator_LetsMakesShareAButton_AndNotesALimitOnKeys()
    {
        var jump = Make.Action("jump");
        var attack = Make.Action("attack");
        var playstation = Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A));
        playstation.Controllers = ControllerBrands.PlayStation;
        var xbox = Make.Bind(attack, InputSource.ForJoyButton(JoyButton.A));
        xbox.Controllers = ControllerBrands.Xbox;
        var keys = Make.Bind(jump, Key.Space);
        keys.Controllers = ControllerBrands.Xbox;
        var issues = BindingValidator.Validate(new[] { Make.Context("C", playstation, xbox, keys) });
        issues.Should().NotContain(i => i.Rule == IssueRules.InputDrivesTwoActions);
        issues.Should().ContainSingle(i => i.Rule == IssueRules.ControllersWithoutPad).Which.Message.Should().Contain("key:space");

        xbox.Controllers = ControllerFamilies.None;   // any controller: it does meet the PlayStation one
        BindingValidator.Validate(new[] { Make.Context("C", playstation, xbox) }).Should().Contain(i => i.Rule == IssueRules.InputDrivesTwoActions);
    }

    [Fact]
    public void ARecording_KeepsEachPadsKind_ForItsReplay()
    {
        var jump = Make.Action("jump");
        var playstation = Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A));
        playstation.Controllers = ControllerBrands.PlayStation;
        InputRecording recording = null;
        Run((system, player) =>
        {
            player.AddContext(Make.Context("C", playstation));
            player.StartRecording();
            system.FeedEvent(Pad(1, JoyButton.A, true));
            system.Tick(Rig.Dt);
            system.FeedEvent(Pad(0, JoyButton.A, true));
            system.Tick(Rig.Dt);
            recording = player.StopRecording();
        });
        recording.Pads.Should().Contain(0, ControllerFamily.PlayStation5).And.Contain(1, ControllerFamily.XboxSeries);
        var copy = InputRecording.FromJson(recording.ToJson());
        copy.Pads.Should().BeEquivalentTo(recording.Pads);

        // Replayed with no pads connected: the Xbox press still does nothing, the DualSense's still jumps.
        using var rig = new Rig().Add(Make.Context("C", playstation));
        var fired = new System.Collections.Generic.List<bool>();
        rig.Player.StartReplay(copy);
        for (int i = 0; i < copy.Ticks.Count; i++)
        {
            rig.Player.Tick(0);
            fired.Add(rig.Player.ReadBool(jump));
        }
        fired.Should().Equal(false, true);
    }

    // Two XR controllers, as the XR backend registers them: a Valve Index (0) and a Quest Touch (1).
    private sealed class XRControllers : InputBackend
    {
        public override string Name => "xr test";
        public override void Attached()
        {
            AddDevice(XRInputBackend.DeviceType, 0, "Index", "index").Family = ControllerFamily.ValveIndex;
            AddDevice(XRInputBackend.DeviceType, 1, "Touch", "touch").Family = ControllerFamily.MetaTouch;
        }
        public void Press(int device, string control, float value) => SetControl(XRInputBackend.DeviceType, device, control, value);
    }

    [Fact]
    public void XRControllers_AreToldByTheirProfile()
    {
        ControllerDetection.FromXRProfile("/interaction_profiles/valve/index_controller").Should().Be(ControllerFamily.ValveIndex);
        ControllerDetection.FromXRProfile("/interaction_profiles/htc/vive_controller").Should().Be(ControllerFamily.ViveController);
        ControllerDetection.FromXRProfile("/interaction_profiles/oculus/touch_controller").Should().Be(ControllerFamily.MetaTouch);
        ControllerDetection.FromXRProfile("/interaction_profiles/meta/touch_controller_plus").Should().Be(ControllerFamily.MetaTouch);
        ControllerDetection.FromXRProfile("/interaction_profiles/microsoft/motion_controller").Should().Be(ControllerFamily.MixedReality);
        ControllerDetection.FromXRProfile("/interaction_profiles/khr/simple_controller").Should().Be(ControllerFamily.Generic);
        ControllerDetection.FromXRProfile("").Should().Be(ControllerFamily.Unknown);
        ControllerBrands.TypeOf(ControllerFamily.ValveIndex).Should().Be(ControllerFamilies.ValveIndex);
        ControllerBrands.Describe(ControllerFamilies.ViveController).Should().Be("Vive");
    }

    [Fact]
    public void AnXRMappingForOneController_ReadsOnlyIt()
    {
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new XRControllers();
        try
        {
            var player = Hosted.Backends(system);
            system.AddBackend(backend);
            var grab = Make.Action("grab");
            var teleport = Make.Action("teleport");
            var any = Make.Action("any");
            var index = Make.Bind(grab, InputSourcePath.Parse("@xr:ax_button"));
            index.Controllers = ControllerFamilies.ValveIndex;
            var quest = Make.Bind(teleport, InputSourcePath.Parse("@xr:ax_button"));
            quest.Controllers = ControllerFamilies.MetaTouch;
            player.AddContext(Make.Context("C", index, quest, Make.Bind(any, InputSourcePath.Parse("@xr:ax_button"))));

            backend.Press(0, "ax_button", 1f);
            system.Tick(Rig.Dt);
            player.ReadBool(grab).Should().BeTrue("A on the Index");
            player.ReadBool(teleport).Should().BeFalse("the Quest mapping does not read the Index");
            player.ReadBool(any).Should().BeTrue();

            backend.Press(0, "ax_button", 0f);
            backend.Press(1, "ax_button", 1f);
            system.Tick(Rig.Dt);
            player.ReadBool(grab).Should().BeFalse();
            player.ReadBool(teleport).Should().BeTrue("A on the Quest controller");

            BindingValidator.Validate(new[] { Make.Context("C", index, quest) }).Should().NotContain(i => i.Rule == IssueRules.ControllersWithoutPad || i.Rule == IssueRules.InputDrivesTwoActions);
        }
        finally { system.Free(); }
    }

    [Fact]
    public void XRGlyphs_FollowTheMappingsController()
    {
        var button = InputSourcePath.Parse("@xr:ax_button");
        InputGlyphs.GetGlyphNames(button, JoypadStyle.Generic).Should().Equal("meta_quest/quest_button_a");
        InputGlyphs.GetGlyphNames(button, JoypadStyle.Generic, ControllerFamilies.ValveIndex).Should().Equal("valve_index/index_button_a");
        InputGlyphs.GetGlyphNames(InputSourcePath.Parse("@xr:primary"), JoypadStyle.Generic, ControllerFamilies.ViveController)
            .Should().ContainSingle().Which.Should().Be("valve_index/index_track", "a Vive's trackpad");
        var mapping = Make.Bind(Make.Action("grab"), button);
        mapping.Controllers = ControllerFamilies.ValveIndex;
        InputGlyphs.GetGlyphPaths(mapping).Should().ContainSingle().Which.Should().EndWith("valve_index/index_button_a.svg");
        foreach (var name in new[] { "index_button_a", "index_button_b", "index_rt", "index_stick_r", "index_stick_r_press", "index_track", "index_track_press", "index_button" })
            InputGlyphs.GlyphExists(InputGlyphs.PathOf("valve_index/" + name)).Should().BeTrue(name);
    }
}
