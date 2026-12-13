using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// A stateful modifier switched off and on again, a Branch switching chains, and a binding, an action or a context taken
/// away and given back: each starts again from a fresh memory instead of resuming history from long ago.
/// </summary>
[Collection("Godot")]
public sealed class StaleModifierMemoryTests(EngineFixture fixture)
{
    private static InputModifier Create(string name) => name switch
    {
        "exponential" => new SmoothingModifier { Mode = SmoothingMode.Exponential, Rate = 12f },
        "average" => new SmoothingModifier { Mode = SmoothingMode.Average, Samples = 8 },
        "median" => new SmoothingModifier { Mode = SmoothingMode.Median, Samples = 8 },
        "ratelimit" => new SmoothingModifier { Mode = SmoothingMode.RateLimit, MaxRate = 2f },
        "highpass" => new SmoothingModifier { Mode = SmoothingMode.HighPass, Rate = 2f },
        "adaptive" => new SmoothingModifier { Mode = SmoothingMode.Adaptive },
        "spring" => new SpringDamperModifier(),
        "integrate" => new IntegrateModifier(),
        "differentiate" => new DifferentiateModifier(),
        "hysteresis" => new HysteresisModifier { Band = 0.2f },
        "quantize" => new QuantizeModifier { StickyDegrees = 20f },
        "acceleration" => new AccelerationModifier(),
        "gyro" => new GyroCalibrationModifier(),
        "deadzone" => new DeadzoneModifier { Adaptive = true },
        _ => throw new System.ArgumentException(name),
    };

    // What a fresh copy of the modifier gives for its first sample of a value.
    private static Vector2 Fresh(string name, Vector2 value)
    {
        var fresh = Create(name);
        var result = fresh.Run(new Vector4(value.X, value.Y, 0f, 0f), new ModifierContext(ActionValueKind.Axis2D, Rig.Dt, new ModifierMemory()));
        return new Vector2(result.X, result.Y);
    }

    [Theory]
    [InlineData("exponential", false)]
    [InlineData("exponential", true)]
    [InlineData("average", false)]
    [InlineData("median", false)]
    [InlineData("ratelimit", false)]
    [InlineData("highpass", false)]
    [InlineData("adaptive", false)]
    [InlineData("spring", false)]
    [InlineData("spring", true)]
    [InlineData("integrate", false)]
    [InlineData("differentiate", false)]
    [InlineData("hysteresis", false)]
    [InlineData("quantize", false)]
    [InlineData("acceleration", false)]
    [InlineData("gyro", false)]
    [InlineData("deadzone", false)]
    public void AModifierSwitchedOffAndOnAgainStartsAfresh(string name, bool onAction)
    {
        var stick = Make.Action("stick", ActionValueKind.Axis2D);
        var modifier = Create(name);
        var binding = Make.Bind(stick, InputSource.ForVirtual("stick"));
        if (onAction) stick.Modifiers.Add(modifier);
        else binding.Modifiers.Add(modifier);
        using var rig = new Rig().Add(Make.Context("game", binding));

        // A long history: pushed one way for a second.
        rig.Player.SetVirtualControl("stick", new Vector2(1f, 0.2f));
        rig.Tick(60);
        modifier.Enabled = false;
        var later = new Vector2(-0.1f, 0.6f);
        rig.Player.SetVirtualControl("stick", later);
        rig.Tick(30);
        rig.Player.GetValue(stick).AsVector2().Should().Be(later, "a disabled modifier passes the value through");

        modifier.Enabled = true;
        rig.Tick();
        var expected = Fresh(name, later);
        var actual = rig.Player.GetValue(stick).AsVector2();
        actual.X.Should().BeApproximately(expected.X, 1e-4f, "re-enabled, it starts from a fresh memory, as a new one would");
        actual.Y.Should().BeApproximately(expected.Y, 1e-4f);
    }

    [Fact]
    public void AnInnerModifierOfABranchSwitchedOffAndOnStartsAfresh()
    {
        var stick = Make.Action("stick", ActionValueKind.Axis1D);
        var smooth = new SmoothingModifier { Mode = SmoothingMode.Exponential, Rate = 12f };
        var branch = new BranchModifier { Condition = BranchCondition.Setting, Setting = "smooth" };
        branch.Then.Add(smooth);
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(stick, InputSource.ForVirtual("stick"), branch)));
        rig.Player.Profile.SetFlag("smooth", true);
        rig.Player.SetVirtualControl("stick", 1f);
        rig.Tick(60);
        smooth.Enabled = false;
        rig.Player.SetVirtualControl("stick", 0f);
        rig.Tick(10);
        smooth.Enabled = true;
        rig.Tick();
        rig.Player.GetValue(stick).AsFloat().Should().Be(0f, "a centred stick reads centred: the old history is gone");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABranchSwitchingBackToAChainStartsItAfresh(bool optionCases)
    {
        var stick = Make.Action("stick", ActionValueKind.Axis1D);
        var mode = Make.Action("mode", ActionValueKind.Digital);
        var smooth = new SmoothingModifier { Mode = SmoothingMode.Exponential, Rate = 12f };
        var branch = new BranchModifier { Condition = BranchCondition.Setting, Setting = "smooth" };
        if (optionCases)
        {
            branch.Condition = BranchCondition.ActionTriggered;
            branch.Action = mode;
        }
        branch.Then.Add(smooth);
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(stick, InputSource.ForVirtual("stick"), branch),
            Make.Bind(mode, Key.M)));
        void Choose(bool then)
        {
            if (optionCases)
            {
                if (then) rig.Press(Key.M);
                else rig.Release(Key.M);
            }
            else rig.Player.Profile.SetFlag("smooth", then);
        }

        Choose(true);
        rig.Player.SetVirtualControl("stick", 1f);
        rig.Tick(60);
        Choose(false);
        rig.Player.SetVirtualControl("stick", 0f);
        rig.Tick(10);
        rig.Player.GetValue(stick).AsFloat().Should().Be(0f);
        Choose(true);
        rig.Tick();
        rig.Player.GetValue(stick).AsFloat().Should().Be(0f,
            "the chain chosen again starts from a fresh memory, not from where it was left a while ago");
        rig.Player.SetVirtualControl("stick", 1f);
        rig.Tick();
        rig.Player.GetValue(stick).AsFloat().Should().BeLessThan(0.5f, "and smooths from there");
    }

    [Fact]
    public void ABranchCaseChosenAgainStartsAfresh()
    {
        var stick = Make.Action("stick", ActionValueKind.Axis1D);
        var gear = EnhancedInputAction.Enum("gear", "low", "high");
        gear.Selection = EnumSelection.Latch;
        var smooth = new SmoothingModifier { Mode = SmoothingMode.Exponential, Rate = 12f };
        var branch = new BranchModifier { Condition = BranchCondition.OptionCases, Action = gear };
        branch.Cases.Add(BranchCase.Create("low", smooth));
        branch.Cases.Add(BranchCase.Create("high"));
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(stick, InputSource.ForVirtual("stick"), branch),
            Make.Bind(gear, Key.L).Selects("low"),
            Make.Bind(gear, Key.H).Selects("high")));

        rig.Press(Key.L).Tick().Release(Key.L);
        rig.Player.SetVirtualControl("stick", 1f);
        rig.Tick(60);
        rig.Press(Key.H).Tick().Release(Key.H);
        rig.Player.SetVirtualControl("stick", 0f);
        rig.Tick(10);
        rig.Press(Key.L).Tick();
        rig.Player.GetValue(stick).AsFloat().Should().Be(0f, "the case chosen again starts afresh");
    }

    [Fact]
    public void ABranchSwitchedOffAndOnStartsItsChainsAfresh()
    {
        var stick = Make.Action("stick", ActionValueKind.Axis1D);
        var smooth = new SmoothingModifier { Mode = SmoothingMode.Exponential, Rate = 12f };
        var branch = new BranchModifier { Condition = BranchCondition.Setting, Setting = "smooth" };
        branch.Then.Add(smooth);
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(stick, InputSource.ForVirtual("stick"), branch)));
        rig.Player.Profile.SetFlag("smooth", true);
        rig.Player.SetVirtualControl("stick", 1f);
        rig.Tick(60);
        branch.Enabled = false;
        rig.Player.SetVirtualControl("stick", 0f);
        rig.Tick(10);
        branch.Enabled = true;
        rig.Tick();
        rig.Player.GetValue(stick).AsFloat().Should().Be(0f);
    }

    [Theory]
    [InlineData("action", false)]
    [InlineData("action", true)]
    [InlineData("context", false)]
    [InlineData("context", true)]
    [InlineData("layout", false)]
    [InlineData("pause", false)]
    public void ABindingTakenAwayAndGivenBackStartsAfresh(string how, bool onAction)
    {
        var stick = Make.Action("stick", ActionValueKind.Axis1D);
        var smooth = new SmoothingModifier { Mode = SmoothingMode.Exponential, Rate = 12f };
        var binding = Make.Bind(stick, InputSource.ForVirtual("stick"));
        if (onAction) stick.Modifiers.Add(smooth);
        else binding.Modifiers.Add(smooth);
        var game = Make.Context("game", binding);
        var config = new EnhancedInputConfig();
        config.Actions.Add(stick);
        config.Contexts.Add(game);
        config.StartupContexts.Add(game);
        var off = new InputBindingLayout { Id = "off" };
        off.SetEnabled(game, binding, false);
        config.Layouts.Add(off);
        config.Layouts.Add(new InputBindingLayout { Id = "on" });
        using var rig = new Rig();
        rig.Player.LoadConfiguration(config);
        rig.Player.SetVirtualControl("stick", 1f);
        rig.Tick(60);

        switch (how)
        {
            case "action": rig.Player.SetActionEnabled(stick, false); break;
            case "context": rig.Player.ForceRemoveContext(game); break;
            case "layout": rig.Player.SetLayout("off"); break;
            case "pause": fixture.Tree.Root.AddChild(rig.Player); fixture.Tree.Paused = true; break;
        }
        rig.Tick(10);
        rig.Player.SetVirtualControl("stick", 0f);
        rig.Tick(10);
        switch (how)
        {
            case "action": rig.Player.SetActionEnabled(stick, true); break;
            case "context": rig.Player.AddContext(game); break;
            case "layout": rig.Player.SetLayout("on"); break;
            case "pause": fixture.Tree.Paused = false; break;
        }
        rig.Tick();
        rig.Player.GetValue(stick).AsFloat().Should().Be(0f, "given back, the binding's modifiers start afresh");
    }
}
