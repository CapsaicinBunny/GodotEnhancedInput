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

    // The debug and validator text formats numbers with the current culture, though the project formats numbers in
    // invariant culture in one place (Diagnostics/Fmt.cs; docs/project-health-audit.md) and CA1305 is a phase-in rule
    // (docs/ci-cd-audit.md). Under de-DE the same state reads "0,5" and "0,017s"; logs and bug reports then differ by
    // the machine's locale, and the plugin's own tests fail on such a machine (29 tests at 1.0.0-alpha.6, run with
    // LANG=de_DE.UTF-8; after the test-side fixes in the same audit, the rest are production text like these).
    // Expected: "True (0.5)", "... only up to 0.5 s ...", "0.017s". Actual: "True (0,5)", "0,5 s", "0,017s".
    // Production: Runtime/ActionValue.cs:729 (ToString), Runtime/BindingValidator.cs:403 (and the other messages that
    // interpolate numbers), Runtime/ActionState.cs:424 (ActionState.ToString, used by InputPlayer.DescribeState).
    [Fact(Explicit = true)]
    public void DebugAndValidatorText_IsTheSameWhateverTheCurrentCulture()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("True (0.5)", ActionValue.From(ActionValueKind.Digital, new Vector3(0.5f, 0f, 0f)).ToString());

            var jump = Make.Action("jump");
            var context = Make.Context("C", Make.Bind(jump, Key.Space, new HoldTrigger { HoldSeconds = 1f, MaxSeconds = 0.5f, FireOnRelease = true }));
            var issue = Assert.Single(BindingValidator.Validate(new[] { context }), i => i.Rule == IssueRules.ReleaseWindowTooShort);
            Assert.Contains("only up to 0.5 s", issue.Message);

            using var rig = new Rig().Add(Make.Context("G", Make.Bind(jump, Key.Space)));
            rig.Press(Key.Space).Tick();
            Assert.Contains("0.017s", rig.Player.DescribeState());
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }
}
