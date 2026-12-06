using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

[Collection("Godot")]
public sealed class ModifierTimingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MouseAccelerationUsesTheFullTickEvenWhenAnotherBindingChanges(bool screenSpace)
    {
        float ReadLook(bool pressKey, ulong tickUsec)
        {
            ulong now = 1_000_000;
            var look = Make.Action("look", ActionValueKind.Axis2D);
            var source = screenSpace ? InputSource.ForMouseScreenMotion() : InputSource.ForMouseMotion();
            using var rig = new Rig().Add(Make.Context("game",
                Make.Bind(look, source, new AccelerationModifier { Acceleration = 0.01f, MaxGain = 20f }),
                Make.Bind(look, Key.A)));
            rig.Player.Clock = () => now;
            rig.Player.UseEventTimes = true;
            rig.Tick();

            now += tickUsec * 3 / 4;
            if (pressKey) rig.Press(Key.A).Release(Key.A);
            now = 1_000_000 + tickUsec;
            // 100 pixels/s at either tick rate, with deliberately different viewport and screen amounts.
            float motion = tickUsec / 10_000f;
            rig.Player.FeedEvent(new InputEventMouseMotion
            {
                Relative = new Vector2(motion * (screenSpace ? 3f : 1f), 0f),
                ScreenRelative = new Vector2(motion * (screenSpace ? 1f : 3f), 0f),
            });
            rig.Tick(1, tickUsec / 1_000_000.0);
            return rig.Player.GetValue(look).AsVector2().X;
        }

        foreach (ulong tickUsec in new[] { 10_000ul, 20_000ul, 40_000ul })
        {
            float expected = 2f * tickUsec / 10_000f;
            Assert.InRange(ReadLook(false, tickUsec), expected - 0.0001f, expected + 0.0001f);
            Assert.InRange(ReadLook(true, tickUsec), expected - 0.0001f, expected + 0.0001f);
        }
    }

    [Theory]
    [InlineData(SmoothingMode.Average, false, 1f / 3f, 2f / 3f)]
    [InlineData(SmoothingMode.Average, true, 1f / 3f, 2f / 3f)]
    [InlineData(SmoothingMode.Median, false, 0f, 1f)]
    [InlineData(SmoothingMode.Median, true, 0f, 1f)]
    public void SmoothingCountsExactlyOneSamplePerTick(SmoothingMode mode, bool nested, float first, float second)
    {
        var action = Make.Action("position", ActionValueKind.Axis1D);
        var smooth = new SmoothingModifier { Mode = mode, Samples = 3 };
        var branch = new BranchModifier { Condition = BranchCondition.Setting, Setting = "smooth" };
        branch.Then.Add(smooth);
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(action, InputSource.ForVirtual("position"), nested ? branch : smooth),
            Make.Bind(action, Key.A)));
        rig.Player.Profile.SetFlag("smooth", true);
        rig.Tick(3);

        rig.Player.SetVirtualControl("position", 1f);
        rig.Press(Key.A).Release(Key.A).Tick();
        Assert.InRange(rig.Player.GetValue(action).AsFloat(), first - 0.0001f, first + 0.0001f);

        rig.Press(Key.A).Release(Key.A).Tick();
        Assert.InRange(rig.Player.GetValue(action).AsFloat(), second - 0.0001f, second + 0.0001f);

        rig.Tick();
        Assert.Equal(1f, rig.Player.GetValue(action).AsFloat());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PredictedAverageUsesTheSameCadenceAsTheSampleWindow(bool onAction)
    {
        float Read(bool pressKey)
        {
            ulong now = 1_000_000;
            var action = Make.Action("position", ActionValueKind.Axis1D);
            var modifier = new SmoothingModifier { Mode = SmoothingMode.Average, Samples = 2, Predict = 0.1f };
            var binding = Make.Bind(action, InputSource.ForVirtual("position"));
            if (onAction) action.Modifiers.Add(modifier);
            else binding.Modifiers.Add(modifier);
            using var rig = new Rig().Add(Make.Context("game", binding, Make.Bind(action, Key.A)));
            rig.Player.Clock = () => now;
            rig.Player.UseEventTimes = true;
            rig.Tick(2, 0.02);
            rig.Player.SetVirtualControl("position", 1f);
            now += 15_000;
            if (pressKey) rig.Press(Key.A).Release(Key.A);
            now += 5_000;
            rig.Tick(1, 0.02);
            return rig.Player.GetValue(action).AsFloat();
        }

        float alpha = 1f / (1f + 1f / (Mathf.Tau * 2f * 0.02f));
        float expected = 0.5f + 0.1f * alpha * (0.5f / 0.02f);
        Assert.InRange(Read(false), expected - 0.0001f, expected + 0.0001f);
        Assert.InRange(Read(true), expected - 0.0001f, expected + 0.0001f);
    }

    [Fact]
    public void ScreenMotionKeepsItsUnitsThroughSourcePathsAndReplay()
    {
        var source = InputSourcePath.Parse("mouse:screen_motion");
        Assert.Equal("mouse:screen_motion", InputSourcePath.Format(source));
        Assert.Equal(source.Kind, InputDeviceLayout.KeyboardMouse.FindControl("mouse_screen_motion").CreateSource().Kind);
        Assert.True(source.Overlaps(InputSource.ForMouseMotion()));
        Assert.Equal(SourceKind.MouseScreenMotion, InputSourceJson.FromJson(InputSourceJson.ToJson(source), out var error)?.Kind);
        Assert.Null(error);

        var screen = Make.Action("screen_motion", ActionValueKind.Axis2D);
        var viewport = Make.Action("viewport_motion", ActionValueKind.Axis2D);
        EnhancedInputMappingContext Context() => Make.Context("game",
            Make.Bind(screen, source), Make.Bind(viewport, InputSource.ForMouseMotion()));
        void Check(InputPlayer player, Vector2 expectedScreen, Vector2 expectedViewport)
        {
            Assert.Equal(expectedScreen, player.GetValue(screen).AsVector2());
            Assert.Equal(expectedViewport, player.GetValue(viewport).AsVector2());
        }

        using var rig = new Rig().Add(Context());
        rig.Player.StartRecording();
        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(1, 2), ScreenRelative = new Vector2(3, 6) });
        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(-2, 3), ScreenRelative = new Vector2(-6, 9) });
        rig.Tick();
        Check(rig.Player, new Vector2(-3, 15), new Vector2(-1, 5));
        rig.Tick();
        Check(rig.Player, Vector2.Zero, Vector2.Zero);

        var recording = InputRecording.FromJson(rig.Player.StopRecording().ToJson());
        using var replay = new Rig().Add(Context());
        replay.Player.StartReplay(recording);
        replay.Tick();
        Check(replay.Player, new Vector2(-3, 15), new Vector2(-1, 5));
        replay.Tick();
        Check(replay.Player, Vector2.Zero, Vector2.Zero);
    }

    [Fact]
    public void UnscaledAndViewportMotionReferToTheSamePhysicalInput()
    {
        var aim = Make.Action("aim", ActionValueKind.Axis2D);
        var camera = Make.Action("camera", ActionValueKind.Axis2D);
        using var rig = new Rig().Add(Make.Context("low", Make.Bind(camera, InputSource.ForMouseMotion())))
            .Add(Make.Context("high", Make.Bind(aim, InputSource.ForMouseScreenMotion())), priority: 10);
        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(2, 1), ScreenRelative = new Vector2(4, 2) });
        rig.Tick();
        Assert.Equal(new Vector2(4, 2), rig.Player.GetValue(aim).AsVector2());
        Assert.Equal(Vector2.Zero, rig.Player.GetValue(camera).AsVector2());
    }

    [Theory]
    [InlineData(0.19f, 0f, 0f)]
    [InlineData(0.20f, 0.20f, 0f)]
    [InlineData(0.40f, 0.40f, 1f / 3f)]
    [InlineData(0.90f, 0.80f, 1f)]
    public void UnscaledRadialDeadzoneKeepsDirectionAndCapsMagnitude(float input, float unscaled, float scaled)
    {
        var rawUnits = Make.Action("unscaled", ActionValueKind.Axis2D);
        var fullRange = Make.Action("scaled", ActionValueKind.Axis2D);
        var source = InputSource.ForVirtual("stick");
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(rawUnits, source, new DeadzoneModifier { Lower = 0.2f, Upper = 0.8f, RescaleRadial = false }),
            Make.Bind(fullRange, source, new DeadzoneModifier { Lower = 0.2f, Upper = 0.8f })));
        var direction = input == 0.20f ? Vector2.Left : new Vector2(-0.6f, 0.8f);
        rig.Player.SetVirtualControl("stick", direction * input);
        rig.Tick();

        Assert.InRange((rig.Player.GetValue(rawUnits).AsVector2() - direction * unscaled).Length(), 0f, 0.0001f);
        Assert.InRange((rig.Player.GetValue(fullRange).AsVector2() - direction * scaled).Length(), 0f, 0.0001f);
    }
}
