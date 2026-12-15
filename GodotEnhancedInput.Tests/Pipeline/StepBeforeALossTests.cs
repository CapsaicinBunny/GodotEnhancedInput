using FluentAssertions;
using Godot;
using GodotEnhancedInput.Tests.Harness;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// The step evaluated just before a loss (a focus loss, a clear) reads the input as it was before it: the loss has not
/// happened there. So nothing ends there for the loss's reason and nothing restarts there because of it. The actions the
/// loss cuts end canceled at the loss's own step, for its reason. Expected sequences are written from these rules, not
/// taken from a run (owner's Step 6 final closure, decision 2). The defect was on bb8cf022 too.
/// </summary>
[Collection("Godot")]
public class StepBeforeALossTests
{
    // Starts and ends of the tick, with the kind of step and the time (ms into the tick) they happened at; in step
    // order, and by name within a step (the rules say nothing of the order inside one step).
    private static List<string> StartsAndEnds(TraceLog log, int tick, int user = 0)
    {
        var lines = new List<string>();
        foreach (var step in log.Steps.Where(s => s.User == user && s.Tick == tick))
            lines.AddRange(step.Events
                .Where(e => e.Event is ActionEvents.Started or ActionEvents.Completed or ActionEvents.Canceled)
                .Select(e => $"{step.Kind}@{step.Time * 1000:0.#}: {e.Action}:{e.Event}{(e.Reason is { } r ? "/" + r : "")}")
                .OrderBy(line => line, StringComparer.Ordinal));
        return lines;
    }

    [Theory]
    [InlineData("loss")]
    [InlineData("release")]
    public void AnActionAMenuTookBeforeALoss_EndsBlocked_NotForTheLoss(string then)
    {
        // Space held for jump (and dash, which waits for shift); the menu (above, takes Space) comes at 5 ms: jump has lost Space to it, and the menu's
        // confirm starts on Space (held keys are not ignored unless the menu asks). At 9 ms the window loses focus or
        // Space is let go. The menu's coming has no step of its own: the step before the 9 ms event shows it.
        var b = new TraceBuilder("standard").At(4).Press(Key.Space).Tick().At(5).AddContext("menu", 10);
        b = then == "loss" ? b.At(9).ClearInput(InputEndReason.FocusLost) : b.At(9).Release(Key.Space);
        var log = TraceRunner.Run(b.Tick().Tick().Trace);

        StartsAndEnds(log, 0).Should().Equal("Event@4: dash:Started", "Event@4: jump:Started");
        StartsAndEnds(log, 1).Should().Equal(
            "BeforeEvent@9: confirm:Started",
            "BeforeEvent@9: dash:Canceled/Blocked",
            "BeforeEvent@9: jump:Canceled/Blocked",
            then == "loss" ? "Event@9: confirm:Canceled/FocusLost" : "Event@9: confirm:Completed/Released");
        StartsAndEnds(log, 2).Should().BeEmpty();
    }

    [Theory]
    [InlineData(InputEndReason.Cleared)]
    [InlineData(InputEndReason.FocusLost)]
    public void APadButtonHeldPastItsTap_IsNotStartedAgainByALoss(InputEndReason reason)
    {
        // Y held on the pad past tap's 0.2 s window: tap ended then (as it does for a hold too long), and stays at rest
        // while Y stays down. A loss at 5 ms
        // cuts Y: tap has nothing to end, and nothing starts it, neither before the loss nor at it.
        var b = new TraceBuilder("standard").At(1).JoyButton(JoyButton.Y, true, 0).Tick(0.25).Tick(0.25);
        var log = TraceRunner.Run(b.At(5).ClearInput(reason).Tick().Tick().Trace);

        StartsAndEnds(log, 0).Should().Equal("Event@1: tap:Started", "Frame@250: tap:Canceled/Released");
        StartsAndEnds(log, 1).Should().BeEmpty();
        StartsAndEnds(log, 2).Should().BeEmpty();
        StartsAndEnds(log, 3).Should().BeEmpty();
    }

    [Theory]
    [InlineData("key", 0.1)]
    [InlineData("pad", 0.1)]
    [InlineData("key", 0.3)]
    [InlineData("pad", 0.3)]
    public void AHold_IsCutAtTheLoss_AndNotRestartedJustBefore(string by, double heldSeconds)
    {
        // fire (0.2 s hold) held by F or the pad's X for 0.1 s (in progress) or 0.3 s (triggered). In the next tick the
        // mouse moves at 1 ms, then a clear at 5 ms ends fire canceled there, once: in the step before the clear fire
        // has no event (its hold is not started over, a triggered hold does not fall back to Ongoing).
        var b = new TraceBuilder("standard").At(1);
        b = by == "key" ? b.Press(Key.F) : b.JoyButton(JoyButton.X, true, 0);
        var log = TraceRunner.Run(b.Tick(heldSeconds).At(1).MouseMotion(3, 0).At(5).ClearInput(InputEndReason.Cleared).Tick().Tick().Trace);

        StartsAndEnds(log, 0).Should().Equal("Event@1: fire:Started");
        StartsAndEnds(log, 1).Should().Equal("Event@5: fire:Canceled/Cleared");
        log.Steps.Where(s => s.Tick == 1 && s.Kind == "BeforeEvent").SelectMany(s => s.Events)
            .Where(e => e.Action == "fire").Should().BeEmpty();
        StartsAndEnds(log, 2).Should().BeEmpty();
    }
}
