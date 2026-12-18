using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// The extension contract as a project's code meets it in the pipeline: a modifier that overrides only
/// <see cref="InputModifier.Apply(Vector4, in ModifierContext)"/> on actions of one, two and three components, its
/// <see cref="InputModifier.Run(Vector3, in ModifierContext)"/>, a stage's typed memory kept per binding and dropped
/// with the binding, and the Combine and Branch modifiers' operations and chains at their edges.
/// </summary>
[Collection("Godot")]
public sealed class ExtensionContractCoverageTests
{
    /// <summary>Overrides only the four-component Apply: doubles X, adds 1 to Y, writes 7 into Z and W.</summary>
    public partial class MarkingModifier : InputModifier
    {
        public override Vector4 Apply(Vector4 value, in ModifierContext context) => new(value.X * 2f, value.Y + 1f, 7f, 7f);
    }

    private sealed class Count
    {
        public int Ticks;
    }

    /// <summary>Outputs how many times it ran for its binding, from its typed memory.</summary>
    public partial class TallyModifier : InputModifier
    {
        public override Vector4 Apply(Vector4 value, in ModifierContext context) => new(++context.Memory.GetCustom<Count>().Ticks, 0f, 0f, 0f);
    }

    /// <summary>Fires on the third evaluation in a row its input is down, counting in its typed memory.</summary>
    public partial class ThirdTickTrigger : InputTrigger
    {
        public override bool ReadsOtherActions => false;

        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
        {
            var count = context.Memory.GetCustom<Count>();
            if (!actuated) { count.Ticks = 0; return TriggerPhase.Idle; }
            return ++count.Ticks >= 3 ? TriggerPhase.Triggered : TriggerPhase.Ongoing;
        }
    }

    private sealed class Held
    {
        public double Seconds;
    }

    /// <summary>Fires once its input has been down for half a second, timing it in its typed memory.</summary>
    public partial class HalfSecondTrigger : InputTrigger
    {
        public override bool ReadsOtherActions => false;

        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
        {
            var held = context.Memory.GetCustom<Held>();
            if (!actuated) { held.Seconds = 0; return TriggerPhase.Idle; }
            held.Seconds += context.Delta;
            return held.Seconds >= 0.5 ? TriggerPhase.Triggered : TriggerPhase.Ongoing;
        }
    }

    // ------------------------------------------------------------------
    //  One Apply for every kind
    // ------------------------------------------------------------------

    [Fact]
    public void AnApplyOnlyModifier_ShapesItsResultToEachActionsKind()
    {
        var one = Make.Action("one", ActionValueKind.Axis1D);
        var two = Make.Action("two", ActionValueKind.Axis2D);
        var three = Make.Action("three", ActionValueKind.Axis3D);
        var modifier = new MarkingModifier();
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(one, InputSource.ForVirtual("v1"), modifier),
            Make.Bind(two, InputSource.ForVirtual("v2"), modifier),
            Make.Bind(three, InputSource.ForVirtual("v3"), modifier)));
        rig.Player.SetVirtualControl("v1", 0.25f);
        rig.Player.SetVirtualControl("v2", new Vector2(0.25f, 0.5f));
        rig.Player.SetVirtualControl("v3", new Vector3(0.25f, 0.5f, 0.75f));
        rig.Tick();

        rig.Player.ReadFloat(one).Should().Be(0.5f, "one component: X only");
        rig.Player.ReadVector2(two).Should().Be(new Vector2(0.5f, 1.5f), "two: X and Y");
        rig.Player.ReadVector3(three).Should().Be(new Vector3(0.5f, 1.5f, 7f), "three: Z as written");
        rig.Player.GetValue(one).Raw.Should().Be(new Vector4(0.5f, 0f, 0f, 0f), "what a kind lacks is not kept");
        rig.Player.GetValue(two).Raw.Should().Be(new Vector4(0.5f, 1.5f, 0f, 0f));
    }

    [Fact]
    public void Run_OfThreeComponents_IsTheFourComponentApplyWithWZero_AndSkipsADisabledModifier()
    {
        var context = new ModifierContext(ActionValueKind.Axis3D, Rig.Dt, new ModifierMemory());
        var modifier = new MarkingModifier();
        modifier.Run(new Vector3(1f, 2f, 3f), context).Should().Be(new Vector3(2f, 3f, 7f));
        modifier.Run(new Vector4(1f, 2f, 3f, 4f), context).Should().Be(new Vector4(2f, 3f, 7f, 7f));
        modifier.Enabled = false;
        modifier.Run(new Vector3(1f, 2f, 3f), context).Should().Be(new Vector3(1f, 2f, 3f));
        modifier.Apply(new Vector4(1f, 2f, 3f, 4f), context).Should().Be(new Vector4(2f, 3f, 7f, 7f), "Apply does the work whatever Enabled says");
    }

    // ------------------------------------------------------------------
    //  Typed memory in the pipeline
    // ------------------------------------------------------------------

    [Fact]
    public void OneModifierOnTwoBindings_KeepsAMemoryForEach()
    {
        var a = Make.Action("a", ActionValueKind.Axis1D);
        var b = Make.Action("b", ActionValueKind.Axis1D);
        var tally = new TallyModifier();
        var context = Make.Context("C", Make.Bind(a, InputSource.ForVirtual("va"), tally), Make.Bind(b, InputSource.ForVirtual("vb"), tally));
        using var rig = new Rig().Add(context);
        rig.Player.SetVirtualControl("va", 1f);
        rig.Tick(3);
        float countA = rig.Player.ReadFloat(a);
        float countB = rig.Player.ReadFloat(b);
        countA.Should().BeGreaterThanOrEqualTo(3f);
        countB.Should().Be(countA, "the same number of runs, counted in two memories, not one shared count of twice that");
    }

    [Fact]
    public void ACustomTriggersMemory_StartsOverWhenItsContextComesBack()
    {
        var charge = Make.Action("charge");
        var context = Make.Context("C", Make.Bind(charge, Key.C, new HalfSecondTrigger()));
        using var rig = new Rig().Add(context);
        rig.Press(Key.C).Tick(1, 0.25);
        rig.Player.GetPhase(charge).Should().Be(TriggerPhase.Ongoing, "0.25 s of 0.5 s");

        rig.Player.ForceRemoveContext(context);
        rig.Tick(1, 0.25);
        rig.Player.AddContext(context);
        rig.Tick(1, 0.25);
        rig.Player.GetPhase(charge).Should().Be(TriggerPhase.Ongoing, "a new binding: its time starts again, 0.25 s and not 0.5 s");
        rig.Tick(1, 0.25);
        rig.Player.GetPhase(charge).Should().Be(TriggerPhase.Triggered, "0.5 s of the new binding");
    }

    [Fact]
    public void TriggerMemory_Reset_ForgetsTheLastPhaseAndTheCustomState()
    {
        var memory = new TriggerMemory();
        var trigger = new ThirdTickTrigger();
        for (int i = 0; i < 3; i++) trigger.Evaluate(new TriggerContext(Vector3.One, ActionValueKind.Digital, Rig.Dt, memory));
        memory.LastPhase.Should().Be(TriggerPhase.Triggered);
        memory.TryGetCustom<Count>(out var count).Should().BeTrue();
        count.Ticks.Should().Be(3);

        memory.Reset();
        memory.LastPhase.Should().Be(TriggerPhase.Idle);
        memory.TryGetCustom<Count>(out _).Should().BeFalse();
        memory.TryGetCustom<object>(out var anything).Should().BeFalse("nothing at all is kept");
        anything.Should().BeNull();
    }

    [Fact]
    public void TryGetCustom_FindsTheStateByABaseType()
    {
        var memory = new ModifierMemory();
        var count = memory.GetCustom<Count>();
        memory.TryGetCustom<object>(out var asObject).Should().BeTrue("a Count is an object");
        asObject.Should().BeSameAs(count);
        memory.GetCustom<Count>().Should().BeSameAs(count);
    }

    // ------------------------------------------------------------------
    //  Combine
    // ------------------------------------------------------------------

    private static (Rig Rig, EnhancedInputAction Main) Combined(CombineModifier combine, ActionValueKind kind = ActionValueKind.Axis2D)
    {
        var other = Make.Action("other", kind);
        var main = Make.Action("main", kind);
        combine.Action = other;
        var rig = new Rig().Add(Make.Context("C",
            Make.Bind(other, InputSource.ForVirtual("other")),
            Make.Bind(main, InputSource.ForVirtual("main"), combine)));
        return (rig, main);
    }

    [Fact]
    public void Combine_Strongest_TakesEachComponentFurtherFromZero_AndATieKeepsThisValue()
    {
        var (rig, main) = Combined(new CombineModifier { Operation = CombineOperation.Strongest });
        using (rig)
        {
            rig.Player.SetVirtualControl("main", new Vector2(0.25f, -0.75f));
            rig.Player.SetVirtualControl("other", new Vector2(-0.5f, 0.5f));
            rig.Tick();
            rig.Player.ReadVector2(main).Should().Be(new Vector2(-0.5f, -0.75f));
            rig.Player.SetVirtualControl("other", new Vector2(-0.25f, 0f));
            rig.Tick();
            rig.Player.ReadVector2(main).Should().Be(new Vector2(0.25f, -0.75f), "as strong: this value's sign is kept");
        }
    }

    [Theory]
    [InlineData(0.25f, 0.25f)]
    [InlineData(1f, 1f)]
    [InlineData(3f, 1f)]
    [InlineData(-2f, 0f)]
    public void Combine_Blend_GoesTowardsTheOtherByItsWeight_ClampedToZeroToOne(float weight, float applied)
    {
        var (rig, main) = Combined(new CombineModifier { Operation = CombineOperation.Blend, Weight = weight }, ActionValueKind.Axis1D);
        using (rig)
        {
            rig.Player.SetVirtualControl("main", 1f);
            rig.Player.SetVirtualControl("other", -1f);
            rig.Tick();
            rig.Player.ReadFloat(main).Should().BeApproximately(1f - 2f * applied, 1e-5f);
        }
    }

    [Fact]
    public void Combine_Block_PassesOnlyWhileTheOtherIsNotTriggered_AndWithoutAnActionAlwaysPasses()
    {
        var (rig, main) = Combined(new CombineModifier { Operation = CombineOperation.Block }, ActionValueKind.Axis1D);
        using (rig)
        {
            rig.Player.SetVirtualControl("main", 0.5f);
            rig.Tick();
            rig.Player.ReadFloat(main).Should().Be(0.5f);
            rig.Player.SetVirtualControl("other", 1f);
            rig.Tick();
            rig.Player.ReadFloat(main).Should().Be(0f, "blocked while the other fires");
        }
        new CombineModifier { Operation = CombineOperation.Block }.Run(Vector3.One, new ModifierContext(ActionValueKind.Axis3D, Rig.Dt, new ModifierMemory()))
            .Should().Be(Vector3.One, "no action is never triggered");
        new CombineModifier { Operation = CombineOperation.Strongest }.Run(new Vector3(-0.5f, 0f, 0f), new ModifierContext(ActionValueKind.Axis3D, Rig.Dt, new ModifierMemory()))
            .Should().Be(new Vector3(-0.5f, 0f, 0f), "no action gives zero, never stronger");
    }

    // ------------------------------------------------------------------
    //  Branch
    // ------------------------------------------------------------------

    [Fact]
    public void Branch_StartsAChainChosenAgain_FromAFreshMemory()
    {
        var look = Make.Action("look", ActionValueKind.Axis1D);
        var branch = new BranchModifier { Condition = BranchCondition.Setting, Setting = "alt" };
        branch.Then.Add(new TallyModifier());
        branch.Else.Add(new TallyModifier());
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(look, InputSource.ForVirtual("v"), branch)));
        rig.Player.SetVirtualControl("v", 1f);
        rig.Tick();
        float elseFirst = rig.Player.ReadFloat(look);
        elseFirst.Should().BeGreaterThanOrEqualTo(1f);

        rig.Player.Profile.SetFlag("alt", true);
        rig.Tick();
        float thenFirst = rig.Player.ReadFloat(look);
        thenFirst.Should().BeLessThanOrEqualTo(elseFirst, "Then counts on its own, from its first run");

        rig.Player.Profile.SetFlag("alt", false);
        rig.Tick();
        float elseAgain = rig.Player.ReadFloat(look);
        elseAgain.Should().BeLessThanOrEqualTo(elseFirst, "Else chosen again starts from a fresh memory: its count from long ago is gone");
        rig.Tick();
        rig.Player.ReadFloat(look).Should().BeGreaterThan(elseAgain, "and counts on while it stays chosen");
    }

    [Fact]
    public void Branch_EmptyAndNullChains_PassTheValue_AndAFixedWeightIsClamped()
    {
        var context = new ModifierContext(ActionValueKind.Axis3D, Rig.Dt, new ModifierMemory());
        var holes = new BranchModifier { Condition = BranchCondition.Setting, Setting = "x", Then = null };
        holes.Else.Add(null);
        holes.Else.Add(new NegateModifier());
        holes.Run(new Vector3(1f, 2f, 3f), context).Should().Be(new Vector3(-1f, -2f, -3f), "a null entry is skipped, the rest of the chain runs");
        holes.Chains().Should().HaveCount(2, "Then and Else, even when Then is null");

        var noCondition = new BranchModifier { Condition = BranchCondition.Condition };
        noCondition.Then.Add(new NegateModifier());
        noCondition.Run(Vector3.One, new ModifierContext(ActionValueKind.Axis3D, Rig.Dt, new ModifierMemory())).Should().Be(Vector3.One, "no condition never holds: the empty Else passes");

        var over = new BranchModifier { Mix = BranchMix.Blend, WeightFrom = BranchWeight.Fixed, Weight = 1.5f };
        over.Then.Add(new ScaleModifier { Scale = Vector3.Zero });
        over.Run(Vector3.One, new ModifierContext(ActionValueKind.Axis3D, Rig.Dt, new ModifierMemory())).Should().Be(Vector3.Zero, "clamped to 1: all Then");
        var under = new BranchModifier { Mix = BranchMix.Blend, WeightFrom = BranchWeight.Fixed, Weight = -1f };
        under.Then.Add(new ScaleModifier { Scale = Vector3.Zero });
        under.Run(Vector3.One, new ModifierContext(ActionValueKind.Axis3D, Rig.Dt, new ModifierMemory())).Should().Be(Vector3.One, "clamped to 0: all Else");
    }

    [Fact]
    public void Branch_ByActionOptionAndControlScheme()
    {
        var stance = EnhancedInputAction.Enum("stance", "stand", "crouch");
        stance.Selection = EnumSelection.Latch;
        var speed = Make.Action("speed", ActionValueKind.Axis1D);
        var aim = Make.Action("aim", ActionValueKind.Axis1D);
        var crouched = new BranchModifier { Condition = BranchCondition.ActionOption, Action = stance, Option = "crouch" };
        crouched.Then.Add(new ScaleModifier { Scale = new Vector3(0.5f, 0.5f, 0.5f) });
        var onPad = new BranchModifier { Condition = BranchCondition.ControlScheme, ControlScheme = "pad" };
        onPad.Then.Add(new NegateModifier());
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(stance, Key.Key1).Selects("stand"),
            Make.Bind(stance, Key.Key2).Selects("crouch"),
            Make.Bind(speed, Key.W, crouched),
            Make.Bind(aim, Key.A, onPad)));

        rig.Press(Key.W).Press(Key.A).Tick();
        rig.Player.ReadFloat(speed).Should().Be(1f, "no option chosen: not crouching");
        rig.Player.ReadFloat(aim).Should().Be(1f, "no mode is active");
        rig.Press(Key.Key2).Tick().Release(Key.Key2).Tick();
        rig.Player.ReadFloat(speed).Should().Be(0.5f, "crouching: Then");
        crouched.ReadsOtherActions.Should().BeTrue();
        onPad.ReadsOtherActions.Should().BeFalse("a mode is not an action");

        rig.Player.ActiveMode = new InputControlScheme { Id = "pad" };
        rig.Tick();
        rig.Player.ReadFloat(aim).Should().Be(-1f, "the pad mode is active: Then");
        rig.Player.ActiveMode = new InputControlScheme { Id = "keys" };
        rig.Tick();
        rig.Player.ReadFloat(aim).Should().Be(1f);
    }
}
