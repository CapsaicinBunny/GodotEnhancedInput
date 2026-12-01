using System.Linq;
using FluentAssertions;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>TOOL-40: the device catalogue the editor's Devices workspace previews without the hardware.</summary>
[Collection("Godot")]
public class DeviceCatalogTests
{
    [Fact]
    public void EveryModel_IsComplete_AndNamedOnce()
    {
        var models = DeviceCatalog.Models;
        models.Should().HaveCountGreaterThan(30);
        models.Select(m => m.Name).Should().OnlyHaveUniqueItems();
        foreach (var group in System.Enum.GetValues<DeviceGroup>())
            models.Should().Contain(m => m.Group == group, $"the {DeviceCatalog.TitleOf(group)} group has models");

        foreach (var model in models)
        {
            model.Description.Should().NotBeNullOrWhiteSpace(model.Name);
            if (model.GlyphFamily != null)
                InputGlyphs.GetFamilies().Should().Contain(model.GlyphFamily, $"{model.Name}'s glyphs ship");
            if (model.View is DeviceView.Gamepad or DeviceView.JoyCon or DeviceView.Handheld or DeviceView.Remote or DeviceView.Playdate or DeviceView.Arcade)
                model.Layout.Should().NotBeNull($"{model.Name} has a pad layout");
        }
    }

    [Fact]
    public void RecognisedFamilies_FindTheirModel_WithTheSameStyleAndFeatures()
    {
        foreach (var family in System.Enum.GetValues<ControllerFamily>())
        {
            var model = DeviceCatalog.For(family);
            if (model == null) continue;
            model.Family.Should().Be(family);
            model.Style.Should().Be(ControllerDetection.StyleOf(family));
            model.Features.Should().Be(ControllerDetection.HardwareFeatures(family));
        }
        DeviceCatalog.For(ControllerFamily.PlayStation4).Name.Should().Be("DualShock 4");
        DeviceCatalog.For(ControllerFamily.JoyConLeft).View.Should().Be(DeviceView.JoyCon);
        DeviceCatalog.For(ControllerFamily.Unknown).Should().BeNull();

        // A gamepad's layout follows its features: the DualShock 4 has a touchpad and motion sensors, the 360 pad neither.
        DeviceCatalog.Find("DualShock 4").Layout.FindControl("pad:touchpad").Should().NotBeNull();
        DeviceCatalog.Find("DualShock 4").Layout.FindControl("pad:gyroscope").Should().NotBeNull();
        DeviceCatalog.Find("Xbox 360 Controller").Layout.FindControl("pad:touchpad").Should().BeNull();
        DeviceCatalog.Find("Keyboard & Mouse").Layout.Should().BeSameAs(InputDeviceLayout.KeyboardMouse);
    }

    [Fact]
    public void TheVisualizer_PreviewsAModel_WithoutTheHardware()
    {
        var visualizer = new DeviceVisualizer { Joypad = -1 };
        try
        {
            visualizer.EffectiveView().Should().Be(DeviceView.KeyboardMouse, "no model: the keyboard and mouse");
            foreach (var model in DeviceCatalog.Models)
            {
                visualizer.Model = model;
                visualizer.EffectiveView().Should().Be(model.View, model.Name);
            }
            visualizer.View = DeviceView.Generic;
            visualizer.EffectiveView().Should().Be(DeviceView.Generic, "a chosen view wins");
        }
        finally { visualizer.Free(); }
    }
}
