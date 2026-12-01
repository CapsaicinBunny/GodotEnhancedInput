using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// MOD-14, MOD-15, MOD-16: the modifier audit — new modes on Smoothing, Quantize, ViewRelative, Scale, Curve and
/// Deadzone; the superseded types as thin forms of them; the Combine, Branch, Latch and FieldMask modifiers; Branch's cases
/// and blend weights, Smoothing's prediction, and the radial curve, snap angle, stick gates and edge ramp.
/// </summary>
[Collection("Godot")]
public class ModifierModeTests(EngineFixture fixture)
{
    private const double Dt = 0.1;

    private static Vector3 Run(InputModifier modifier, ModifierMemory memory, Vector3 value, InputPlayer player = null, ValueNature nature = ValueNature.State)
        => modifier.Run(value, new ModifierContext(ActionValueKind.Axis3D, Dt, player, memory, nature));

    private static Vector4 RunRotation(InputModifier modifier, ModifierMemory memory, Quaternion q)
        => modifier.Run(ActionValue.FromQuaternion(q), new ModifierContext(ActionValueKind.Quaternion, Dt, null, memory));

    [Fact]
    public void Smoothing_Median_IgnoresASpike()
    {
        var median = new SmoothingModifier { Mode = SmoothingMode.Median, Samples = 3 };
        var memory = new ModifierMemory();
        Run(median, memory, Vector3.Zero);
        Run(median, memory, Vector3.Zero);
        Run(median, memory, new Vector3(10, 0, 0)).Should().Be(Vector3.Zero, "one spike among three is not the median");
        Run(median, memory, new Vector3(10, 0, 0)).X.Should().Be(10f, "two of three are");
    }

    [Fact]
    public void Smoothing_RateLimit_AndHighPass()
    {
        var limit = new SmoothingModifier { Mode = SmoothingMode.RateLimit, MaxRate = 2f };
        var memory = new ModifierMemory();
        Run(limit, memory, Vector3.Zero);
        Run(limit, memory, Vector3.Right).X.Should().BeApproximately(0.2f, 1e-5f, "2 per second for 0.1 s");
        Run(limit, memory, Vector3.Right).X.Should().BeApproximately(0.4f, 1e-5f);

        var highPass = new SmoothingModifier { Mode = SmoothingMode.HighPass, Rate = 5f };
        memory = new ModifierMemory();
        Run(highPass, memory, Vector3.Zero);
        float first = Run(highPass, memory, Vector3.Right).X;
        first.Should().BeGreaterThan(0.5f, "a sudden change passes");
        float later = 0f;
        for (int i = 0; i < 30; i++) later = Run(highPass, memory, Vector3.Right).X;
        later.Should().BeLessThan(0.01f, "a steady bias fades away");
    }

    [Fact]
    public void Smoothing_Adaptive_IsSteadyAtRest_AndQuickInAMove()
    {
        float AfterJump(float response)
        {
            var adaptive = new SmoothingModifier { Mode = SmoothingMode.Adaptive, MinCutoff = 0.5f, SpeedResponse = response };
            var memory = new ModifierMemory();
            for (int i = 0; i < 5; i++) Run(adaptive, memory, Vector3.Zero);
            Run(adaptive, memory, Vector3.Right);
            return Run(adaptive, memory, Vector3.Right).X;
        }
        AfterJump(2f).Should().BeGreaterThan(AfterJump(0f) + 0.2f, "speed raises the cutoff: less lag");

        var still = new SmoothingModifier { Mode = SmoothingMode.Adaptive, MinCutoff = 0.5f, SpeedResponse = 2f };
        var mem = new ModifierMemory();
        Run(still, mem, Vector3.Zero);
        Run(still, mem, new Vector3(0.01f, 0, 0)).X.Should().BeLessThan(0.005f, "a small jitter at rest is smoothed away");
    }

    [Fact]
    public void Smoothing_FollowsRotationsAlongTheShortestArc()
    {
        var smoothing = new SmoothingModifier { Mode = SmoothingMode.RateLimit, MaxRate = 1f };
        var memory = new ModifierMemory();
        RunRotation(smoothing, memory, Quaternion.Identity);
        var turned = ActionValue.ToQuaternion(RunRotation(smoothing, memory, new Quaternion(Vector3.Up, Mathf.Pi / 2f)));
        turned.GetAngle().Should().BeApproximately(0.1f, 1e-3f, "1 radian per second for 0.1 s");
        turned.Length().Should().BeApproximately(1f, 1e-4f);
    }

    [Fact]
    public void SupersededTypes_AreTheirNewForms()
    {
        new RotationSmoothingModifier().Should().BeAssignableTo<SmoothingModifier>().Which.Mode.Should().Be(SmoothingMode.Exponential);
        new RotationSmoothingModifier().Rate.Should().Be(20f);
        new AdaptiveDeadzoneModifier().Adaptive.Should().BeTrue();
        new DpiScaleModifier().ByScreenDpi.Should().BeTrue();
        new FovScaleModifier().ByFieldOfView.Should().BeTrue();
        new DeltaTimeScaleModifier().ByDeltaTime.Should().BeTrue();
        new ExponentCurveModifier().Shape.Should().Be(CurveShape.Exponent);

        // The same results as the new form.
        var old = new AdaptiveDeadzoneModifier { RestSeconds = 0f };
        var now = new DeadzoneModifier { Adaptive = true, RestSeconds = 0f };
        var m1 = new ModifierMemory();
        var m2 = new ModifierMemory();
        foreach (var v in new[] { new Vector3(0.1f, 0.05f, 0), new Vector3(0.12f, 0.04f, 0), new Vector3(0.6f, 0.2f, 0) })
            Run(old, m1, v).Should().Be(Run(now, m2, v));
        Run(new ExponentCurveModifier(), new ModifierMemory(), new Vector3(-0.5f, 0.5f, 1f)).Should().Be(new Vector3(-0.25f, 0.25f, 1f));
    }

    [Fact]
    public void Scale_ByScreenFieldOfViewAndDeltaTime()
    {
        var player = new InputPlayer { ScreenDpiOverride = 192f };
        try
        {
            Run(new ScaleModifier { ByScreenDpi = true }, new ModifierMemory(), Vector3.One, player).X.Should().BeApproximately(0.5f, 1e-5f, "96 / 192");
            var perTick = new ScaleModifier { ByDeltaTime = true };
            Run(perTick, new ModifierMemory(), Vector3.One).X.Should().BeApproximately(0.1f, 1e-5f);
            Run(perTick, new ModifierMemory(), Vector3.One, nature: ValueNature.Delta).X.Should().Be(1f, "already per tick");
            Run(new ScaleModifier { Scale = new Vector3(2, 2, 2), ByDeltaTime = true }, new ModifierMemory(), Vector3.One).X.Should().BeApproximately(0.2f, 1e-5f);
        }
        finally { player.Free(); }
    }

    [Fact]
    public void Quantize_DominantAxis_AndTurnedDirections()
    {
        Run(new QuantizeModifier { Mode = QuantizeMode.DominantAxis }, new ModifierMemory(), new Vector3(0.3f, -0.8f, 0.1f)).Should().Be(new Vector3(0, -0.8f, 0));
        var diagonals = new QuantizeModifier { Mode = QuantizeMode.Directions, Directions = 4, AngleOffset = 45f };
        var snapped = Run(diagonals, new ModifierMemory(), new Vector3(1f, 0.1f, 0f));
        snapped.X.Should().BeApproximately(snapped.Y, 1e-4f, "only the diagonals");
    }

    [Fact]
    public void ViewRelative_TurnsWithANodeInAGroup()
    {
        var ship = new Node3D();
        ship.AddToGroup("ship_under_test");
        fixture.Tree.Root.AddChild(ship);
        var player = new InputPlayer();
        fixture.Tree.Root.AddChild(player);
        try
        {
            ship.Rotation = new Vector3(0, Mathf.Pi / 2f, 0);   // facing −X
            var relative = new ViewRelativeModifier { RelativeTo = RelativeTo.NodeInGroup, Group = "ship_under_test" };
            var forward = Run(relative, new ModifierMemory(), new Vector3(0, 0, -1), player);
            forward.X.Should().BeApproximately(-1f, 1e-4f, "forward is where the ship points");
            Run(new ViewRelativeModifier { RelativeTo = RelativeTo.NodeInGroup, Group = "nobody" }, new ModifierMemory(), Vector3.Forward, player)
                .Should().Be(Vector3.Forward, "no such node: unchanged");
        }
        finally
        {
            ship.QueueFree();
            player.QueueFree();
        }
    }

    [Fact]
    public void Combine_ReadsAnotherAction()
    {
        var boost = Make.Action("boost", ActionValueKind.Axis1D);
        var aim = Make.Action("aim");
        var speed = Make.Action("speed", ActionValueKind.Axis1D);
        var fire = Make.Action("fire", ActionValueKind.Axis1D);
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(boost, Key.Shift),
            Make.Bind(aim, Key.Ctrl),
            Make.Bind(speed, Key.W, new CombineModifier { Action = boost, Operation = CombineOperation.Add }),
            Make.Bind(fire, Key.F, new CombineModifier { Action = aim, Operation = CombineOperation.Gate })));

        rig.Press(Key.W).Press(Key.F).Tick();
        rig.Player.ReadFloat(speed).Should().BeApproximately(1f, 1e-5f);
        rig.Player.ReadFloat(fire).Should().Be(0f, "gated until aim is held");
        rig.Press(Key.Shift).Press(Key.Ctrl).Tick();
        rig.Player.ReadFloat(speed).Should().BeApproximately(2f, 1e-5f, "plus the boost, the same tick");
        rig.Player.ReadFloat(fire).Should().BeApproximately(1f, 1e-5f);

        var multiply = new CombineModifier { Action = boost, Operation = CombineOperation.Multiply };
        multiply.Run(Vector3.One, new ModifierContext(ActionValueKind.Axis3D, Dt, rig.Player, new ModifierMemory())).Should().Be(Vector3.One);
        new CombineModifier { Operation = CombineOperation.Gate }.Run(Vector3.One, new ModifierContext(ActionValueKind.Axis3D, Dt, null, new ModifierMemory()))
            .Should().Be(Vector3.Zero, "no action: never triggered");
    }

    [Fact]
    public void Branch_ChoosesAChainBySettingOrAction_OrBlends()
    {
        var look = Make.Action("look", ActionValueKind.Axis1D);
        var slow = Make.Action("slow", ActionValueKind.Axis1D);
        var branch = new BranchModifier { Condition = BranchCondition.Setting, Setting = "invert_look" };
        branch.Then.Add(new NegateModifier());
        var blend = new BranchModifier { Mix = BranchMix.Blend, Action = slow };
        blend.Then.Add(new ScaleModifier { Scale = new Vector3(0.5f, 0.5f, 0.5f) });
        var lookBinding = Make.Bind(look, Key.L, branch);
        var lookBlend = Make.Bind(Make.Action("aim_look", ActionValueKind.Axis1D), Key.K, blend);
        using var rig = new Rig().Add(Make.Context("C", lookBinding, lookBlend, Make.Bind(slow, Key.S)));

        rig.Press(Key.L).Press(Key.K).Tick();
        rig.Player.ReadFloat(look).Should().BeApproximately(1f, 1e-5f, "the setting is off: Else (empty)");
        rig.Player.Profile.SetFlag("invert_look", true);
        rig.Tick();
        rig.Player.ReadFloat(look).Should().BeApproximately(-1f, 1e-5f, "Then: negated");
        rig.Player.ReadFloat(lookBlend.Action).Should().BeApproximately(1f, 1e-5f, "slow at 0: all Else");
        rig.Press(Key.S).Tick();
        rig.Player.ReadFloat(lookBlend.Action).Should().BeApproximately(0.5f, 1e-5f, "slow at 1: all Then");
        branch.ReadsOtherActions.Should().BeFalse("a setting is not an action");
        blend.ReadsOtherActions.Should().BeTrue();
    }

    [Fact]
    public void Branch_OptionCases_RunsTheCaseForTheOption()
    {
        var mode = EnhancedInputAction.Enum("fire_mode", "single", "burst", "auto");
        mode.Selection = EnumSelection.Latch;
        var recoil = Make.Action("recoil", ActionValueKind.Axis1D);
        var branch = new BranchModifier { Condition = BranchCondition.OptionCases, Action = mode };
        branch.Cases.Add(BranchCase.Create("burst", new ScaleModifier { Scale = new Vector3(2, 2, 2) }));
        branch.Cases.Add(BranchCase.Create("auto", new ScaleModifier { Scale = new Vector3(3, 3, 3) }));
        branch.Else.Add(new ScaleModifier { Scale = new Vector3(0.5f, 0.5f, 0.5f) });
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(mode, Key.Key1).Selects("single"),
            Make.Bind(mode, Key.Key2).Selects("burst"),
            Make.Bind(mode, Key.Key3).Selects("auto"),
            Make.Bind(recoil, Key.F, branch)));

        rig.Press(Key.F).Tick();
        rig.Player.ReadFloat(recoil).Should().BeApproximately(0.5f, 1e-5f, "single has no case: Else");
        rig.Press(Key.Key2).Tick().Release(Key.Key2).Tick();
        rig.Player.ReadFloat(recoil).Should().BeApproximately(2f, 1e-5f, "burst's case");
        rig.Press(Key.Key3).Tick().Release(Key.Key3).Tick();
        rig.Player.ReadFloat(recoil).Should().BeApproximately(3f, 1e-5f, "auto's case");
        branch.CaseIndex(rig.Player).Should().Be(1);
        branch.ReadsOtherActions.Should().BeTrue();
    }

    [Fact]
    public void Branch_Blend_ByAFixedWeightOrASetting()
    {
        var fixedBlend = new BranchModifier { Mix = BranchMix.Blend, WeightFrom = BranchWeight.Fixed, Weight = 0.25f };
        fixedBlend.Then.Add(new ScaleModifier { Scale = Vector3.Zero });
        Run(fixedBlend, new ModifierMemory(), Vector3.One).X.Should().BeApproximately(0.75f, 1e-5f, "a quarter of the way to Then's 0");
        fixedBlend.ReadsOtherActions.Should().BeFalse("no action is read");

        var player = new InputPlayer();
        try
        {
            var bySetting = new BranchModifier { Mix = BranchMix.Blend, WeightFrom = BranchWeight.Setting, Setting = "assist" };
            bySetting.Then.Add(new ScaleModifier { Scale = Vector3.Zero });
            Run(bySetting, new ModifierMemory(), Vector3.One, player).X.Should().Be(1f, "the setting is unset: all Else");
            player.Profile.SetSetting("assist", 0.6);
            Run(bySetting, new ModifierMemory(), Vector3.One, player).X.Should().BeApproximately(0.4f, 1e-5f);
            player.Profile.SetSetting("assist", 4);
            Run(bySetting, new ModifierMemory(), Vector3.One, player).X.Should().Be(0f, "clamped to 1");
        }
        finally { player.Free(); }
    }

    [Fact]
    public void Smoothing_Predict_LooksAheadByTheVelocity()
    {
        var plain = new SmoothingModifier { Mode = SmoothingMode.Average, Samples = 1 };
        var ahead = new SmoothingModifier { Mode = SmoothingMode.Average, Samples = 1, Predict = 0.1f };
        var m1 = new ModifierMemory();
        var m2 = new ModifierMemory();
        Vector3 input = Vector3.Zero, without = Vector3.Zero, with = Vector3.Zero;
        for (int i = 0; i < 20; i++)
        {
            input = new Vector3(0.1f * i, 0, 0);   // 1 unit per second
            without = Run(plain, m1, input);
            with = Run(ahead, m2, input);
        }
        without.Should().Be(input, "Samples 1 and no prediction: the input");
        (with.X - input.X).Should().BeApproximately(0.1f, 2e-3f, "0.1 s ahead at 1 unit per second");

        for (int i = 0; i < 30; i++) with = Run(ahead, m2, input);
        with.X.Should().BeApproximately(input.X, 1e-3f, "held still: nothing to predict");
    }

    [Fact]
    public void Curve_Radial_ShapesTheLength_AndKeepsTheDirection()
    {
        var radial = new CurveModifier { Shape = CurveShape.Exponent, Radial = true };
        var half = Run(radial, new ModifierMemory(), new Vector3(0.3f, 0.4f, 0f));
        half.Length().Should().BeApproximately(0.25f, 1e-5f, "0.5 squared");
        (half / half.Length()).X.Should().BeApproximately(0.6f, 1e-5f, "the same direction");
        Run(radial, new ModifierMemory(), new Vector3(0.6f, 0.8f, 0f)).Length().Should().BeApproximately(1f, 1e-5f);

        var perAxis = Run(new CurveModifier { Shape = CurveShape.Exponent }, new ModifierMemory(), new Vector3(0.3f, 0.4f, 0f));
        perAxis.X.Should().BeApproximately(0.09f, 1e-5f, "per component, the direction bends");
    }

    [Fact]
    public void Quantize_SnapAngle_SnapsOnlyNearADirection()
    {
        var near = new QuantizeModifier { Mode = QuantizeMode.Directions, Directions = 4, SnapAngle = 10f };
        var five = new Vector3(Mathf.Cos(Mathf.DegToRad(5f)), Mathf.Sin(Mathf.DegToRad(5f)), 0f);
        var snapped = Run(near, new ModifierMemory(), five);
        snapped.X.Should().BeApproximately(1f, 1e-5f);
        snapped.Y.Should().Be(0f, "5° from +X: snapped");
        var thirty = new Vector3(Mathf.Cos(Mathf.DegToRad(30f)), Mathf.Sin(Mathf.DegToRad(30f)), 0f);
        Run(near, new ModifierMemory(), thirty).Should().Be(thirty, "30° from any direction: free");
    }

    [Fact]
    public void Normalize_ChangesTheStickGate()
    {
        float d = Mathf.Sqrt(0.5f);
        var square = Run(new NormalizeModifier { Mode = NormalizeMode.CircleToSquare }, new ModifierMemory(), new Vector3(d, d, 0.3f));
        square.X.Should().BeApproximately(1f, 1e-5f, "a full diagonal reaches the corner");
        square.Y.Should().BeApproximately(1f, 1e-5f);
        square.Z.Should().Be(0.3f, "Z passes through");
        var circle = Run(new NormalizeModifier { Mode = NormalizeMode.SquareToCircle }, new ModifierMemory(), new Vector3(1f, 1f, 0f));
        circle.X.Should().BeApproximately(d, 1e-5f, "the corner comes onto the circle");
        Run(new NormalizeModifier { Mode = NormalizeMode.CircleToSquare }, new ModifierMemory(), new Vector3(0.5f, 0f, 0f))
            .Should().Be(new Vector3(0.5f, 0f, 0f), "straight lines are the same in both");
    }

    [Fact]
    public void Acceleration_EdgeRamp_SpeedsUpWhileHeldAtTheEdge()
    {
        var ramp = new AccelerationModifier { Mode = AccelerationMode.EdgeRamp, EdgeThreshold = 0.9f, RampDelay = 0.1f, RampTime = 0.2f, MaxGain = 3f };
        var memory = new ModifierMemory();
        Run(ramp, memory, new Vector3(0.5f, 0, 0)).X.Should().Be(0.5f, "not at the edge");
        Run(ramp, memory, Vector3.Right).X.Should().BeApproximately(1f, 1e-4f, "the delay first");
        Run(ramp, memory, Vector3.Right).X.Should().BeApproximately(2f, 1e-4f, "half way up the ramp");
        Run(ramp, memory, Vector3.Right).X.Should().BeApproximately(3f, 1e-4f, "the most");
        Run(ramp, memory, Vector3.Right).X.Should().BeApproximately(3f, 1e-4f);
        Run(ramp, memory, new Vector3(0.5f, 0, 0)).X.Should().Be(0.5f, "off the edge: back to 1:1");
        Run(ramp, memory, Vector3.Right).X.Should().BeApproximately(1f, 1e-4f, "the ramp starts again");
    }

    [Fact]
    public void Latch_KeepsTheLastValueThePeakOrASample()
    {
        var last = new LatchModifier { Mode = LatchMode.LastNonZero, ForgetAfter = 0.25f };
        var memory = new ModifierMemory();
        Run(last, memory, new Vector3(0.7f, 0, 0));
        Run(last, memory, Vector3.Zero).X.Should().Be(0.7f, "the stick let go: the direction stays");
        Run(last, memory, Vector3.Zero).X.Should().Be(0.7f);
        Run(last, memory, Vector3.Zero).X.Should().Be(0f, "forgotten after 0.25 s");

        var peak = new LatchModifier { Mode = LatchMode.Peak, HoldSeconds = 0.25f, DecayRate = 1f };
        memory = new ModifierMemory();
        Run(peak, memory, new Vector3(1, 0, 0));
        Run(peak, memory, Vector3.Zero).X.Should().Be(1f, "held");
        Run(peak, memory, Vector3.Zero).X.Should().Be(1f);
        Run(peak, memory, Vector3.Zero).X.Should().BeApproximately(0.9f, 1e-5f, "then falling at 1 per second");

        var lockAim = Make.Action("lock");
        var aim = Make.Action("aim", ActionValueKind.Axis1D);
        var latch = new LatchModifier { Mode = LatchMode.Sample, Action = lockAim };
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(lockAim, Key.Space), Make.Bind(aim, Key.D, latch), Make.Bind(aim, Key.A, new NegateModifier(), new LatchModifier { Mode = LatchMode.Sample, Action = lockAim })));
        rig.Press(Key.D).Press(Key.Space).Tick();
        rig.Player.ReadFloat(aim).Should().BeApproximately(1f, 1e-5f);
        rig.Release(Key.D).Tick();
        rig.Player.ReadFloat(aim).Should().BeApproximately(1f, 1e-5f, "held while lock is triggered");
        rig.Release(Key.Space).Tick();
        rig.Player.ReadFloat(aim).Should().Be(0f, "released: the input as it is");
    }

    [Fact]
    public void FieldMask_DropsFieldsAndTheirTracking()
    {
        var pose = ActionValue.FromPose(new InputPose
        {
            Position = new Vector3(1, 2, 3), Rotation = new Quaternion(Vector3.Up, 1f), Tracking = TrackingFlags.Position | TrackingFlags.Rotation,
        });
        var masked = new FieldMaskModifier { Fields = ValueField.Rotation }.ApplyTo(pose);
        masked.GetField(ValueField.Position).Should().Be(new Vector4(1, 2, 3, 0));
        masked.GetField(ValueField.Rotation).Should().Be(Vector4.Zero);
        masked.Has(ActionValueFlags.RotationTracked).Should().BeFalse();
        masked.Has(ActionValueFlags.PositionTracked).Should().BeTrue();
        new FieldMaskModifier().SupportsValueKind(ActionValueKind.Axis2D).Should().BeFalse("structured values only");
        BindingEditing.ModifierTypesFor(ActionValueKind.Pose3D).Should().Contain(typeof(FieldMaskModifier));
    }

    [Fact]
    public void Validator_NeedsTheActionsModifiersRead()
    {
        var move = Make.Action("move", ActionValueKind.Axis1D);
        var unbound = Make.Action("unbound");
        var branch = new BranchModifier { Condition = BranchCondition.Setting, Setting = "x" };
        branch.Else.Add(new CombineModifier());
        var issues = BindingValidator.Validate(new[]
        {
            Make.Context("C",
                Make.Bind(move, Key.W, new CombineModifier()),
                Make.Bind(move, Key.S, new LatchModifier { Mode = LatchMode.Sample, Action = unbound }),
                Make.Bind(move, Key.D, branch)),
        });
        issues.Where(i => i.Rule == IssueRules.MissingModifierAction).Select(i => i.Subject).Should().BeEquivalentTo("modifier 1", "modifier 1 else 1");
        issues.Should().ContainSingle(i => i.Rule == IssueRules.UnboundModifierAction).Which.Message.Should().Contain("unbound");
    }

    [Fact]
    public void Validator_WarnsOfDeltaTimeOnAnActionMixingMouseAndHeldInputs()
    {
        var look = Make.Action("look", ActionValueKind.Axis2D);
        look.Modifiers.Add(new ScaleModifier { ByDeltaTime = true });
        look.Modifiers.Add(new IntegrateModifier());
        look.Modifiers.Add(new ScaleModifier { ByDeltaTime = true, Enabled = false });
        var mouseOnly = Make.Action("mouse_look", ActionValueKind.Axis2D);
        mouseOnly.Modifiers.Add(new ScaleModifier { ByDeltaTime = true });
        var meant = Make.Action("meant", ActionValueKind.Axis2D);
        meant.Modifiers.Add(new ScaleModifier { ByDeltaTime = true, ScaleDeltaValues = true });
        var stickScaled = Make.Action("stick_scaled", ActionValueKind.Axis2D);
        var keys = Make.Bind(stickScaled, InputSourcePath.Parse("keys:up/down/left/right"), new ScaleModifier { ByDeltaTime = true });
        var issues = BindingValidator.Validate(new[]
        {
            Make.Context("C",
                Make.Bind(look, InputSourcePath.Parse("mouse:motion")),
                Make.Bind(look, InputSourcePath.Parse("keys:w/s/a/d")),
                Make.Bind(mouseOnly, InputSourcePath.Parse("mouse:motion")),
                Make.Bind(meant, InputSourcePath.Parse("mouse:motion")),
                Make.Bind(meant, InputSourcePath.Parse("keys:i/k/j/l")),
                Make.Bind(stickScaled, InputSourcePath.Parse("mouse:motion")),
                keys),
        }).Where(i => i.Rule == IssueRules.DeltaTimeOnMixedInputs).ToList();

        issues.Select(i => i.Subject).Should().BeEquivalentTo(new[] { "modifier 1", "modifier 2" }, "the action's own scale and integrate, not a disabled one");
        issues.Should().OnlyContain(i => i.Action == look && i.Severity == IssueSeverity.Warning);
        issues[0].Message.Should().Contain("mouse:motion").And.Contain("keys:w/s/a/d");
        issues[1].Message.Should().Contain("Per Second off");
    }

    [Fact]
    public void Validator_ChecksABranchsCases()
    {
        var mode = EnhancedInputAction.Enum("mode", "walk", "run");
        var move = Make.Action("move", ActionValueKind.Axis1D);
        var cases = new BranchModifier { Condition = BranchCondition.OptionCases, Action = mode };
        cases.Cases.Add(BranchCase.Create("walk", new CombineModifier()));
        cases.Cases.Add(BranchCase.Create("sprint"));
        var notEnum = new BranchModifier { Condition = BranchCondition.ActionOption, Action = move, Option = "x" };
        var issues = BindingValidator.Validate(new[]
        {
            Make.Context("C",
                Make.Bind(mode, Key.Key1).Selects("walk"),
                Make.Bind(move, Key.W, cases),
                Make.Bind(move, Key.S, notEnum)),
        });
        issues.Where(i => i.Rule == IssueRules.UnknownOption).Select(i => i.Subject).Should().BeEquivalentTo("modifier 1 case 2", "modifier 1");
        issues.Where(i => i.Rule == IssueRules.UnknownOption).Select(i => i.Message).Should().Contain(m => m.Contains("not an Enum action"));
        issues.Should().ContainSingle(i => i.Rule == IssueRules.MissingModifierAction).Which.Subject.Should().Be("modifier 1 case 1.1");
    }
}
