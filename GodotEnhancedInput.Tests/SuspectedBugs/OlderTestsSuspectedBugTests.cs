using Godot;

namespace GodotEnhancedInput.Tests.SuspectedBugs;

/// <summary>
/// Suspected production bugs found while auditing the older tests. Each test asserts the behavior the docs describe and
/// is opt-in (Explicit) until the production code is fixed or the behavior is documented as intended; run with
/// <c>-- --explicit only --filter-class "*OlderTestsSuspectedBugTests"</c>.
/// </summary>
[Collection("Godot")]
public sealed class OlderTestsSuspectedBugTests
{
    // IntegrateModifier with PerSecond off adds a state value "as it is" (docs/modifiers.md: "adds the value up"). It is
    // applied at every evaluation step of its action, not once per tick: the tick in which the value changes adds it
    // twice (the change step and the frame step), and every event on another binding of the same action adds it again.
    // The total then depends on how many events arrived, which the sampling modifiers (Average, Median) were fixed not to
    // do (design.md RTV-3, ModifierTimingTests.SmoothingCountsExactlyOneSamplePerTick).
    // Expected: 0.25 per tick (0.75 after three ticks, 1.0 after a fourth with two taps of A).
    // Actual (1.0.0-alpha.6): 1.0 after three ticks, 2.25 after the fourth.
    [Theory(Explicit = true)]
    [InlineData(false)]
    [InlineData(true)]
    public void IntegrateWithoutPerSecond_AddsAHeldStateOncePerTick_HoweverManyStepsTheTickHas(bool onAction)
    {
        var level = Make.Action("level", ActionValueKind.Axis1D);
        var integrate = new IntegrateModifier { PerSecond = false, Max = new Vector3(100f, 100f, 100f) };
        var held = Make.Bind(level, InputSource.ForVirtual("v"));
        if (onAction) level.Modifiers.Add(integrate);
        else held.Modifiers.Add(integrate);
        // A second binding of the same action, weaker than the held value: its key events are evaluation steps of the action.
        using var rig = new Rig().Add(Make.Context("C", held, Make.Bind(level, Key.A, new ScaleModifier { Scale = new Vector3(0.1f, 1f, 1f) })));

        rig.Player.SetVirtualControl("v", 0.25f);
        rig.Tick(3);
        Assert.InRange(rig.Player.GetValue(level).AsFloat(), 0.75f - 1e-5f, 0.75f + 1e-5f);

        rig.Press(Key.A).Release(Key.A).Press(Key.A).Release(Key.A).Tick();
        Assert.InRange(rig.Player.GetValue(level).AsFloat(), 1f - 1e-5f, 1f + 1e-5f);
    }
}
