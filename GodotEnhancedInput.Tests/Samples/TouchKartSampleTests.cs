using FluentAssertions;
using Godot;
using GodotEnhancedInput.Samples.TouchKart;

namespace GodotEnhancedInput.Tests.Samples;

/// <summary>The touch-and-haptics sample (samples/touch_kart): on-screen controls, rumble that follows speed.</summary>
[Collection("Godot")]
public sealed class TouchKartSampleTests(EngineFixture fixture)
{
    private const string Scene = "res://samples/touch_kart/touch_kart.tscn";

    // Events are in window pixels; the headless window is 64x64 and stretches the 1152x648 viewport, so a point in the
    // viewport goes through the window's stretch transform first (and comes back out of it in the control's _Input).
    private static Transform2D _toWindow;

    private static void Touch(int finger, Vector2 at, bool pressed)
        => Input.ParseInputEvent(new InputEventScreenTouch { Index = finger, Position = _toWindow * at, Pressed = pressed });

    private static void Drag(int finger, Vector2 at, Vector2 relative)
        => Input.ParseInputEvent(new InputEventScreenDrag { Index = finger, Position = _toWindow * at, Relative = _toWindow.BasisXform(relative) });

    private static Vector2 Center(Control c)
    {
        _toWindow = c.GetViewport().GetFinalTransform();
        return c.GetGlobalRect().GetCenter();
    }

    [Fact]
    public void HoldingTheGasButton_Accelerates_AndLettingGo_Coasts()
    {
        using var rig = new SampleRig(fixture, Scene);
        var kart = rig.Get<TouchKart>();
        Touch(0, Center(kart.GasButton), true);
        rig.For(1.0);
        kart.GasButton.IsPressed.Should().BeTrue();
        kart.Speed.Should().Be(TouchKart.MaxSpeed);
        Touch(0, Center(kart.GasButton), false);
        rig.For(1.0);
        kart.Speed.Should().Be(0);
    }

    [Fact]
    public void DraggingTheStick_Steers_WhileAnotherFingerHoldsGas()
    {
        using var rig = new SampleRig(fixture, Scene);
        var kart = rig.Get<TouchKart>();
        Touch(1, Center(kart.GasButton), true);
        var stick = Center(kart.Stick);
        Touch(0, stick, true);
        rig.Frame();
        Drag(0, stick + new Vector2(100, 0), new Vector2(100, 0));
        rig.For(0.5);
        kart.Stick.Value.X.Should().BeGreaterThan(0.5f);
        kart.Heading.Should().BeGreaterThan(0.1f);
        Touch(0, stick + new Vector2(100, 0), false);
        Touch(1, Center(kart.GasButton), false);
        rig.Frame(2);
        kart.Stick.Value.Should().Be(Vector2.Zero);
    }

    // Headless Godot has no pad that can vibrate (Input.HasJoyVibration is false for a pad told to the host), and the
    // host gives motor commands only to pads that can, so a swapped-in output hears nothing here. The test watches the
    // haptic handles instead.
    [Fact]
    public void TheEngineRumble_FollowsSpeed_AndTheCrashPlaysAJolt()
    {
        using var rig = new SampleRig(fixture, Scene);
        var kart = rig.Get<TouchKart>();
        var user = kart.Player.User;
        kart.EngineRumble.Should().NotBeNull();
        kart.EngineRumble.IsPlaying.Should().BeTrue();
        kart.EngineRumble.Strength.Should().Be(0);

        rig.Press(Key.Space).For(0.3);
        float partway = kart.EngineRumble.Strength;
        partway.Should().BeGreaterThan(0);
        rig.For(0.7);
        kart.EngineRumble.Strength.Should().BeGreaterThan(partway, "more speed, more rumble");

        while (kart.Crashes == 0) rig.Frame();
        user.Haptics.Playing.Should().Contain(h => h.Effect == kart.Crash);
    }

    [Fact]
    public void LeavingTheScene_StopsTheEngineLoop()
    {
        var rig = new SampleRig(fixture, Scene);
        var kart = rig.Get<TouchKart>();
        var handle = kart.EngineRumble;
        rig.Dispose();
        (handle?.IsPlaying ?? false).Should().BeFalse();
    }
}
