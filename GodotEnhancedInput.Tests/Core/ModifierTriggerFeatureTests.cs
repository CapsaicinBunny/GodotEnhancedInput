using FluentAssertions;
using Godot;
using static GodotEnhancedInput.TriggerPhase;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>Features added after the review of the built-in modifiers and triggers (December 2026).</summary>
[Collection("Godot")]
public class ModifierTriggerFeatureTests
{
    private static Vector3 Run(InputModifier m, Vector3 v, ModifierMemory memory, InputPlayer player = null, double dt = 0.1, ActionValueKind kind = ActionValueKind.Axis2D)
        => m.Run(v, new ModifierContext(kind, dt, player, memory, ValueNature.State));

    private static TriggerPhase[] Phases(InputTrigger trigger, double dt, params float[] values)
    {
        var memory = new TriggerMemory();
        return values.Select(v => trigger.Evaluate(new TriggerContext(new Vector3(v, 0, 0), ActionValueKind.Axis1D, dt, memory))).ToArray();
    }

    // ------------------------------------------------------------------
    //  Sensitivity: separate horizontal and vertical settings
    // ------------------------------------------------------------------

    [Fact]
    public void Sensitivity_SettingXAndY_ScaleTheirAxisOnTopOfTheMainSetting()
    {
        using var rig = new Rig();
        rig.Player.Profile.SetSetting("look", 2);
        rig.Player.Profile.SetSetting("look_x", 1.5);
        rig.Player.Profile.SetSetting("look_y", 0.5);
        var sens = new SensitivityModifier { Setting = "look", SettingX = "look_x", SettingY = "look_y" };
        Run(sens, new Vector3(1f, 1f, 1f), new ModifierMemory(), rig.Player, kind: ActionValueKind.Axis3D).Should().Be(new Vector3(3f, 1f, 2f));
        Run(new SensitivityModifier { Setting = "look", SettingX = "missing" }, Vector3.One, new ModifierMemory(), rig.Player, kind: ActionValueKind.Axis3D)
            .Should().Be(new Vector3(2f, 2f, 2f), "a missing axis setting is 1");
    }

    // ------------------------------------------------------------------
    //  Quantize: sticky snapping
    // ------------------------------------------------------------------

    private static Vector3 At(float degrees) => new(Mathf.Cos(Mathf.DegToRad(degrees)), Mathf.Sin(Mathf.DegToRad(degrees)), 0f);

    private static float AngleOf(Vector3 v) => Mathf.RadToDeg(Mathf.Atan2(v.Y, v.X));

    [Fact]
    public void Quantize_StickyDegrees_KeepsTheLastDirectionPastTheBorder()
    {
        var sticky = new QuantizeModifier { Mode = QuantizeMode.Directions, Directions = 8, StickyDegrees = 5f };
        var memory = new ModifierMemory();
        AngleOf(Run(sticky, At(20f), memory)).Should().BeApproximately(0f, 1e-3f);
        AngleOf(Run(sticky, At(25f), memory)).Should().BeApproximately(0f, 1e-3f, "2.5° past the border, within the 5° stickiness");
        AngleOf(Run(sticky, At(21f), memory)).Should().BeApproximately(0f, 1e-3f);
        AngleOf(Run(sticky, At(28f), memory)).Should().BeApproximately(45f, 1e-3f, "5.5° past: it moves on");
        AngleOf(Run(sticky, At(20f), memory)).Should().BeApproximately(45f, 1e-3f, "and now 45° is the sticky one");
        AngleOf(Run(new QuantizeModifier { Mode = QuantizeMode.Directions, Directions = 8 }, At(25f), new ModifierMemory()))
            .Should().BeApproximately(45f, 1e-3f, "without stickiness, the nearest");
    }

    [Fact]
    public void Quantize_StickyDegrees_ForgetsAtRest()
    {
        var sticky = new QuantizeModifier { Mode = QuantizeMode.Directions, Directions = 8, StickyDegrees = 10f };
        var memory = new ModifierMemory();
        Run(sticky, At(20f), memory);
        Run(sticky, Vector3.Zero, memory).Should().Be(Vector3.Zero);
        AngleOf(Run(sticky, At(25f), memory)).Should().BeApproximately(45f, 1e-3f, "a new push takes the nearest");
    }

    [Fact]
    public void Quantize_AxisMargin_KeepsTheLastAxisUntilAnotherIsClearlyStronger()
    {
        var dominant = new QuantizeModifier { Mode = QuantizeMode.DominantAxis, AxisMargin = 0.1f };
        var memory = new ModifierMemory();
        Run(dominant, new Vector3(0.6f, 0.5f, 0f), memory).Should().Be(new Vector3(0.6f, 0f, 0f));
        Run(dominant, new Vector3(0.5f, 0.55f, 0f), memory).Should().Be(new Vector3(0.5f, 0f, 0f), "Y is stronger, but by less than the margin");
        Run(dominant, new Vector3(0.4f, 0.6f, 0f), memory).Should().Be(new Vector3(0f, 0.6f, 0f));
        Run(new QuantizeModifier { Mode = QuantizeMode.DominantAxis }, new Vector3(0.5f, 0.55f, 0f), new ModifierMemory())
            .Should().Be(new Vector3(0f, 0.55f, 0f), "without a margin, the strongest");
    }

    // ------------------------------------------------------------------
    //  Pulse: repeats that speed up
    // ------------------------------------------------------------------

    [Fact]
    public void Pulse_MinInterval_RepeatsFasterTheLongerItIsHeld()
    {
        var pulse = new PulseTrigger { IntervalSeconds = 0.4f, MinIntervalSeconds = 0.1f, SpeedUpSeconds = 1f };
        var phases = Phases(pulse, 0.01, Enumerable.Repeat(1f, 300).ToArray());
        var times = phases.Select((p, i) => (p, i)).Where(x => x.p == Triggered).Select(x => x.i * 0.01).ToArray();
        times[0].Should().Be(0, "the start pulse");
        (times[1] - times[0]).Should().BeGreaterThan(0.3, "the first repeat waits nearly the full interval");
        (times[^1] - times[^2]).Should().BeApproximately(0.1, 0.011, "held past the speed-up time: the shortest interval");
        Phases(new PulseTrigger { IntervalSeconds = 0.2f }, 0.01, Enumerable.Repeat(1f, 100).ToArray()).Count(p => p == Triggered)
            .Should().Be(5, "no speed-up by default");
    }

    // ------------------------------------------------------------------
    //  Idle
    // ------------------------------------------------------------------

    [Fact]
    public void Idle_FiresOncePerPause_AndInputStartsItOver()
        => Phases(new IdleTrigger { IdleSeconds = 1f }, 0.5, 0, 0, 0, 0, 1, 0, 0, 0)
            .Should().Equal(Idle, Triggered, Idle, Idle, Idle, Idle, Triggered, Idle);

    [Fact]
    public void Idle_WithoutOneShot_StaysTriggeredWhileThePauseLasts()
        => Phases(new IdleTrigger { IdleSeconds = 1f, OneShot = false }, 0.5, 0, 0, 0, 1)
            .Should().Equal(Idle, Triggered, Triggered, Idle);

    [Fact]
    public void Idle_ShowsItsCountAsProgress()
    {
        var idle = new IdleTrigger { IdleSeconds = 2f };
        var memory = new TriggerMemory();
        idle.Evaluate(new TriggerContext(Vector3.Zero, ActionValueKind.Axis1D, 0.5, memory));
        idle.TryGetProgress(new TriggerContext(Vector3.Zero, ActionValueKind.Axis1D, 0, memory), out var progress).Should().BeTrue();
        progress.Elapsed.Should().BeApproximately(0.5, 1e-9);
        progress.Duration.Should().BeApproximately(2.0, 1e-9);
    }

    [Fact]
    public void Idle_EndToEnd_FiresAfterNoInput()
    {
        var afk = Make.Action("afk", ActionValueKind.Digital);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(afk, Key.W, new IdleTrigger { IdleSeconds = 0.5f })));
        int fired = 0;
        rig.Tick();
        for (int i = 0; i < 20; i++)
        {
            rig.Tick(1, 0.05);
            if (rig.Player.GetState(afk).IsTriggered) fired++;
        }
        fired.Should().Be(1, "it fires once, even with nothing pressed (the action is not put to sleep)");
    }

    // ------------------------------------------------------------------
    //  Shake
    // ------------------------------------------------------------------

    [Fact]
    public void Shake_FiresAfterEnoughQuickSwings()
        => Phases(new ShakeTrigger { Swings = 4, WindowSeconds = 1f }, 0.1, 1, -1, 1, -1, -1, 1)
            .Should().Equal(Ongoing, Ongoing, Ongoing, Triggered, Ongoing, Ongoing);

    [Fact]
    public void Shake_SlowSwings_DropOutOfTheWindow()
        => Phases(new ShakeTrigger { Swings = 3, WindowSeconds = 0.25f }, 0.1, 1, 0, 0, -1, 0, 0, 1, 0, 0, -1)
            .Should().NotContain(Triggered);

    [Fact]
    public void Shake_PushingTheSameWayAgain_IsNoSwing()
        => Phases(new ShakeTrigger { Swings = 2, WindowSeconds = 1f }, 0.1, 1, 0, 1, 0, -1)
            .Should().Equal(Ongoing, Ongoing, Ongoing, Ongoing, Triggered);

    // ------------------------------------------------------------------
    //  Gyro space
    // ------------------------------------------------------------------

    [Fact]
    public void GyroSpace_Local_ReadsTheDevicesOwnAxes()
        => Run(new GyroSpaceModifier { Space = GyroAimSpace.Local }, new Vector3(0.1f, 0.2f, 0.3f), new ModifierMemory(), kind: ActionValueKind.Axis3D)
            .Should().Be(new Vector3(0.2f, 0.1f, -0.3f), "yaw about +Y, pitch about +X, roll about forward (−Z)");

    [Fact]
    public void GyroSpace_WithoutGravity_FallsBackToLocal()
        => Run(new GyroSpaceModifier { Space = GyroAimSpace.World }, new Vector3(0.1f, 0.2f, 0.3f), new ModifierMemory(), kind: ActionValueKind.Axis3D)
            .Should().Be(new Vector3(0.2f, 0.1f, -0.3f));

    private static Vector3 Aim(GyroAimSpace space, Vector3 gravity, Vector3 rate)
    {
        var gravityAction = Make.Action("gravity", ActionValueKind.Axis3D);
        var aim = Make.Action("aim", ActionValueKind.Axis3D);
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(gravityAction, InputSource.ForVirtual("grav")),
            Make.Bind(aim, InputSource.ForVirtual("gyro"), new GyroSpaceModifier { Space = space, Gravity = gravityAction })));
        rig.Player.SetVirtualControl("grav", new Vector4(gravity.X, gravity.Y, gravity.Z, 0f));
        rig.Player.SetVirtualControl("gyro", new Vector4(rate.X, rate.Y, rate.Z, 0f));
        rig.Tick();
        return rig.Player.GetValue(aim).AsVector3();
    }

    [Fact]
    public void GyroSpace_PadTiltedForward_TurningTheBodyStaysYaw()
    {
        // The pad pitched 90° forward (screen facing up): gravity runs along its −Z... its forward axis points down.
        // Turning the body about the world's up turns the pad about its own Z axis.
        var turn = new Vector3(0f, 0f, 1f);
        var gravity = new Vector3(0f, 0f, 9.8f);   // down is the pad's +Z (its back) when it lies face up
        Aim(GyroAimSpace.Local, gravity, turn).X.Should().BeApproximately(0f, 1e-4f, "locally it reads as roll");
        var player = Aim(GyroAimSpace.Player, gravity, turn);
        player.X.Should().BeApproximately(-1f, 1e-4f, "as yaw (about the world's up, which is −Z here)");
        player.Y.Should().BeApproximately(0f, 1e-4f);
        Aim(GyroAimSpace.World, gravity, turn).X.Should().BeApproximately(-1f, 1e-4f);
    }

    [Fact]
    public void GyroSpace_PadLeanedSideways_PlayerIgnoresTheLean_WorldFollowsGravity()
    {
        // Leaned 90° to the right: the world's up is the pad's −X. A turn of the body is a turn about the pad's X axis.
        var gravity = new Vector3(9.8f, 0f, 0f);
        var bodyTurn = new Vector3(-1f, 0f, 0f);
        Aim(GyroAimSpace.World, gravity, bodyTurn).X.Should().BeApproximately(1f, 1e-4f, "World: yaw about gravity's up");
        var player = Aim(GyroAimSpace.Player, gravity, new Vector3(0f, 1f, 0f));
        player.X.Should().BeApproximately(1f, 1e-4f, "Player: the sideways part of gravity is left out, the pad's up stays yaw");
    }
}
