using FluentAssertions;
using Godot;
using static GodotEnhancedInput.Tests.Pipeline.ExtensionFaultRecoveryTests;

namespace GodotEnhancedInput.Tests.KnownDefects;

/// <summary>
/// The limitation Step 7 reproduced and left for Beta 1 (Step 7 final checks, section 1; owner decision to file it),
/// following the Step 7 probe (TmpScheduleProbe), made deterministic. See KnownDefects/README.md. The other one (#158,
/// the live profiler stream) was fixed and its reproduction promoted to <c>Diagnostics/DebuggerStreamFaultTests</c>.
/// </summary>
[Collection("Godot")]
public sealed class Step7ResidualKnownDefects
{
    // Step 7 owner decision 1 (consumption ownership): a binding whose evaluation is refused keeps only the claims it held
    // before the failure and takes no new ones, so a fresh press is the lower action's own
    // (ExtensionFaultRecoveryTests.APolledPressWhileTheBindingAboveFails_IsTheLowerActionsOwn_WhicheverIsEvaluatedFirst).
    // It is not when all three hold: the input is a polled InputMap action, the upper binding fails from that press
    // itself, and the lower action also has a binding in the upper context placed before the failing one in the plan.
    // The lower action is evaluated before the claimant refuses and sees the press as claimed for that step; from then on
    // it reads as held all along, so a Pressed trigger misses the press (a Down trigger starts one tick late).
    [Fact(Explicit = true)]
    [Trait("KnownDefect", "#157")]
    public void APolledPress_TheBindingAboveFailsFrom_IsTheLowerActionsOwn_WhenTheLowerActionIsEvaluatedFirst()
    {
        const string polled = "known_defect_polled";
        if (!InputMap.HasAction(polled)) InputMap.AddAction(polled);
        var fire = Make.Action("fire");
        var menu = Make.Action("menu");
        using var rig = new Rig()
            .Add(Make.Context("game", Make.Bind(fire, InputSource.ForInputMapAction(polled), new PressedTrigger())), 0)
            .Add(Make.Context("menu", Make.Bind(fire, Key.K), Make.Bind(menu, InputSource.ForInputMapAction(polled), new FailingOnInput())), 10);
        rig.Player.PollInputMap = true;
        try
        {
            rig.Tick(4);
            Input.ActionPress(polled);
            rig.Tick();
            rig.Player.WasPressed(fire).Should().BeTrue("the press is fresh and the binding above, failing from it, takes no claim");
            rig.Player.WasTriggered(fire).Should().BeTrue("a Pressed trigger fires on the press");
        }
        finally { Input.ActionRelease(polled); }
    }
}
