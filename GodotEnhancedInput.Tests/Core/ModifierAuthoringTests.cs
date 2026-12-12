using System;
using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>Writing a modifier: Apply vs Run, typed custom memory and its reset, four-component values.</summary>
[Collection("Godot")]
public class ModifierAuthoringTests
{
    private sealed class Counter
    {
        public int Ticks;
    }

    /// <summary>Counts the ticks it has seen in its memory and outputs the count.</summary>
    public partial class CountingModifier : InputModifier
    {
        public override Vector4 Apply(Vector4 value, in ModifierContext context)
        {
            var counter = context.Memory.GetCustom<Counter>();
            counter.Ticks++;
            return new Vector4(counter.Ticks, 0f, 0f, 0f);
        }
    }

    /// <summary>A modifier that changes X, Y and Z through the one extension signature and leaves W.</summary>
    public partial class DoubleXyzModifier : InputModifier
    {
        public override Vector4 Apply(Vector4 value, in ModifierContext context) => new(value.X * 2f, value.Y * 2f, value.Z * 2f, value.W);
    }

    private sealed class Cloneable : ICloneable
    {
        public int Value;
        public object Clone() => new Cloneable { Value = Value };
    }

    [Fact]
    public void GetCustom_CreatesOnce_TryGetCustom_SeesIt_ResetDropsIt()
    {
        var memory = new ModifierMemory();
        memory.TryGetCustom<Counter>(out _).Should().BeFalse("nothing is there before the first GetCustom");
        var first = memory.GetCustom<Counter>();
        first.Ticks = 3;
        memory.GetCustom<Counter>().Should().BeSameAs(first);
        memory.TryGetCustom<Counter>(out var seen).Should().BeTrue();
        seen.Should().BeSameAs(first);
        memory.TryGetCustom<Cloneable>(out _).Should().BeFalse("another type is not there");

        memory.Reset();
        memory.TryGetCustom<Counter>(out _).Should().BeFalse("a reset drops the custom state");
        memory.GetCustom<Counter>().Ticks.Should().Be(0, "and the next use starts fresh");
    }

    /// <summary>Fires on the third tick in a row its input is down, counting in its typed memory.</summary>
    public partial class ThirdTickTrigger : InputTrigger
    {
        public override bool ReadsOtherActions => false;

        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
        {
            var counter = context.Memory.GetCustom<Counter>();
            if (!actuated) { counter.Ticks = 0; return TriggerPhase.Idle; }
            return ++counter.Ticks >= 3 ? TriggerPhase.Triggered : TriggerPhase.Ongoing;
        }
    }

    [Fact]
    public void TriggerMemory_HasTheSameTypedCustomState()
    {
        var memory = new TriggerMemory();
        memory.TryGetCustom<Counter>(out _).Should().BeFalse();
        var trigger = new ThirdTickTrigger();
        TriggerPhase Step() => trigger.Evaluate(new TriggerContext(Vector3.One, ActionValueKind.Axis1D, 1.0 / 60, memory));
        Step().Should().Be(TriggerPhase.Ongoing);
        Step().Should().Be(TriggerPhase.Ongoing);
        Step().Should().Be(TriggerPhase.Triggered);
        memory.TryGetCustom<Counter>(out var counter).Should().BeTrue();
        counter.Ticks.Should().Be(3);

        memory.Reset();
        memory.TryGetCustom<Counter>(out _).Should().BeFalse("a reset drops it");
        Step().Should().Be(TriggerPhase.Ongoing, "and counting starts over");

        memory.Custom = "something else";
        memory.GetCustom<Counter>().Ticks.Should().Be(0, "another type is replaced");
    }

    [Fact]
    public void GetCustom_ReplacesStateOfAnotherType()
    {
        var memory = new ModifierMemory { Custom = "something else" };
        memory.GetCustom<Counter>().Should().NotBeNull();
        memory.Custom.Should().BeOfType<Counter>();
    }

    [Fact]
    public void Copy_ClonesACloneableCustomState_AndSharesAnyOther()
    {
        var memory = new ModifierMemory { Custom = new Cloneable { Value = 1 } };
        var copy = memory.Copy();
        copy.Custom.Should().NotBeSameAs(memory.Custom);
        ((Cloneable)copy.Custom).Value = 2;
        ((Cloneable)memory.Custom).Value.Should().Be(1, "the copy's state is its own");

        var shared = new Counter();
        new ModifierMemory { Custom = shared }.Copy().Custom.Should().BeSameAs(shared, "a state that cannot be cloned is shared, as before");
    }

    [Fact]
    public void CustomMemory_IsKeptAcrossTicks_AndStartsOverWhenTheBindingIsHidden()
    {
        var count = Make.Action("count", ActionValueKind.Axis1D);
        var gate = Make.Action("gate");
        var modifier = new CountingModifier();
        var gameplay = Make.Context("Gameplay", Make.Bind(count, InputSource.ForVirtual("v"), modifier));
        var menu = Make.Context("Menu", Make.Bind(gate, Key.M));
        menu.BlockLowerPriority = true;
        using var rig = new Rig().Add(gameplay);
        rig.Player.SetVirtualControl("v", 1f);
        rig.Tick(5);
        float before = rig.Player.ReadFloat(count);
        before.Should().BeGreaterThanOrEqualTo(5f, "one memory kept across ticks (a tick may evaluate more than once)");

        rig.Player.AddContext(menu, 10);
        rig.Tick();
        rig.Player.ForceRemoveContext(menu);
        rig.Tick();
        rig.Player.ReadFloat(count).Should().BeInRange(1f, before - 1f, "hidden by a blocking context: the memory was reset, so counting starts over");
    }

    [Fact]
    public void Run_SkipsADisabledModifier_ApplyDoesNot()
    {
        var modifier = new DoubleXyzModifier { Enabled = false };
        var context = new ModifierContext(ActionValueKind.Axis4D, 1.0 / 60, new ModifierMemory());
        var value = new Vector4(1, 2, 3, 4);
        modifier.Run(value, context).Should().Be(value);
        modifier.Apply(value, context).Should().Be(new Vector4(2, 4, 6, 4), "Apply is the modifier's work, whatever Enabled says");
    }

    [Fact]
    public void TheThreeComponentApply_LeavesW()
    {
        var context = new ModifierContext(ActionValueKind.Axis4D, 1.0 / 60, new ModifierMemory());
        new DoubleXyzModifier().Run(new Vector4(1, 2, 3, 4), context).Should().Be(new Vector4(2, 4, 6, 4));
        new DoubleXyzModifier().Run(new Vector3(1, 2, 3), context).Should().Be(new Vector3(2, 4, 6));
    }

    [Fact]
    public void Swizzle_CustomOrder_PicksAllFourComponents()
    {
        var context = new ModifierContext(ActionValueKind.Axis4D, 1.0 / 60, new ModifierMemory());
        var value = new Vector4(1, 2, 3, 4);
        new SwizzleModifier { Order = SwizzleOrder.Custom, Components = new Vector4I(3, 0, 1, 2) }.Run(value, context)
            .Should().Be(new Vector4(4, 1, 2, 3));
        new SwizzleModifier { Order = SwizzleOrder.Custom, Components = new Vector4I(0, 1, -1, 9) }.Run(value, context)
            .Should().Be(new Vector4(1, 2, 0, 0), "any other index gives zero");
        new SwizzleModifier { Order = SwizzleOrder.Custom }.Run(value, context).Should().Be(value, "the default picks each component in place");
        new SwizzleModifier { Order = SwizzleOrder.YXZ }.Run(value, context).Should().Be(new Vector4(2, 1, 3, 4), "the named orders leave W");
    }

    [Fact]
    public void Swizzle_EveryOrder_AgreesAcrossTheOverloads()
    {
        var context = new ModifierContext(ActionValueKind.Axis3D, 1.0 / 60, new ModifierMemory());
        var three = new Vector3(1, 2, 3);
        foreach (var order in Enum.GetValues<SwizzleOrder>())
            foreach (var picks in new[] { new Vector4I(2, 0, 1, 3), new Vector4I(3, 1, -1, 0) })
            {
                var swizzle = new SwizzleModifier { Order = order, Components = picks };
                var four = swizzle.Apply(new Vector4(1, 2, 3, 0), context);
                var expected = new Vector3(four.X, four.Y, four.Z);
                swizzle.Run(three, context).Should().Be(expected, $"{order} {picks}: the three-component form is the four-component one with W zero");
                swizzle.Run(three, context).Should().Be(expected);
                swizzle.Run(new Vector4(1, 2, 3, 0), context).Should().Be(four);
                swizzle.Enabled = false;
                swizzle.Run(three, context).Should().Be(three);
                swizzle.Run(new Vector4(1, 2, 3, 4), context).Should().Be(new Vector4(1, 2, 3, 4));
            }
        new SwizzleModifier { Order = SwizzleOrder.Custom, Components = new Vector4I(2, 0, 1, 3) }.Run(three, context)
            .Should().Be(new Vector3(3, 1, 2));
        new SwizzleModifier { Order = SwizzleOrder.Custom, Components = new Vector4I(3, 0, 1, 2) }.Run(three, context)
            .Should().Be(new Vector3(0, 1, 2), "W reads as zero in the three-component form");
    }

    [Fact]
    public void Swizzle_ShowsComponentsOnlyForTheCustomOrder()
    {
        static bool Shown(SwizzleModifier modifier)
        {
            var property = new Godot.Collections.Dictionary { ["name"] = nameof(SwizzleModifier.Components), ["usage"] = (int)PropertyUsageFlags.Default };
            modifier._ValidateProperty(property);
            return (int)property["usage"] != (int)PropertyUsageFlags.NoEditor;
        }
        Shown(new SwizzleModifier()).Should().BeFalse();
        Shown(new SwizzleModifier { Order = SwizzleOrder.Custom }).Should().BeTrue();
    }

    /// <summary>The modifiers documented (modifiers.md, "Four components") as leaving W of a 4D value as it is.</summary>
    private static readonly Type[] LeaveW =
    {
        typeof(AccelerationModifier), typeof(CalibrationModifier), typeof(ClampModifier),
        typeof(GyroCalibrationModifier), typeof(GyroSpaceModifier), typeof(HysteresisModifier), typeof(IntegrateModifier), typeof(PointerSpaceModifier),
        typeof(QuantizeModifier), typeof(RemapModifier), typeof(SensitivityModifier), typeof(SmoothingModifier),
        typeof(ViewRelativeModifier), typeof(WorldAxesModifier),
    };

    /// <summary>The modifiers documented as able to change W.</summary>
    private static readonly Type[] ChangeW =
    {
        typeof(ScaleModifier), typeof(NegateModifier), typeof(CurveModifier), typeof(NormalizeModifier), typeof(RotationOffsetModifier),
        typeof(DeadzoneModifier), typeof(AntiDeadzoneModifier), typeof(DifferentiateModifier), typeof(SpringDamperModifier), typeof(LatchModifier),
        typeof(CombineModifier), typeof(BranchModifier), typeof(RotationConvertModifier), typeof(SwizzleModifier),
    };

    [Fact]
    public void EveryBuiltInNumericModifier_IsInExactlyOneWList()
    {
        var numeric = BindingEditing.ModifierTypes
            .Where(t => t.Assembly == typeof(InputModifier).Assembly && BindingEditing.ModifierSupports(t, ActionValueKind.Axis4D));
        numeric.Should().BeEquivalentTo(LeaveW.Concat(ChangeW), "modifiers.md lists every built-in modifier that works on 4D values once");
        LeaveW.Intersect(ChangeW).Should().BeEmpty();
    }

    [Fact]
    public void TheModifiersDocumentedAsLeavingW_LeaveW()
    {
        var inputs = new[] { new Vector4(0.3f, 0.4f, 0.5f, 0.6f), new Vector4(0.9f, -0.2f, 0.1f, 0.8f), new Vector4(0.05f, 0.02f, 0.01f, -0.7f) };
        foreach (var type in LeaveW)
        {
            var modifier = (InputModifier)Activator.CreateInstance(type);
            var memory = new ModifierMemory();
            foreach (var value in inputs)
                modifier.Run(value, new ModifierContext(ActionValueKind.Axis4D, 1.0 / 60, memory)).W.Should().Be(value.W, $"{type.Name} leaves W");
        }
    }
}
