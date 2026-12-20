using FluentAssertions;
using Godot;
using GodotEnhancedInput.Tests.Pipeline;
using static GodotEnhancedInput.ActionEvents;

namespace GodotEnhancedInput.Tests.Mutation;

/// <summary>
/// Phase state machine (EVT-1, EVT-2): cases that no other test pinned, found by mutation testing (each test names the
/// source change it kills).
/// </summary>
[Collection("Godot")]
public class PhaseMachineMutationTests
{
    private sealed class Scripted : IDisposable
    {
        public readonly Rig Rig = new();
        public readonly EnhancedInputAction Action = Make.Action("Scripted");
        private readonly ScriptedTrigger _trigger = new();

        public Scripted() => Rig.Add(Make.Context("C", Make.Bind(Action, InputSource.ForVirtual("v"), _trigger)));

        public ActionState State => Rig.Player.GetState(Action);

        public ActionEvents Step(TriggerPhase phase)
        {
            _trigger.Next = phase;
            Rig.Player.SetVirtualControl("v", 1f);
            Rig.Tick();
            return Rig.Player.GetEvents(Action);
        }

        public void Dispose() => Rig.Dispose();
    }

    // Kills: ActionState.AdvancePhase without the ElapsedSeconds reset on a start (the reset of an idle tick hid it).
    [Fact]
    public void AStartRightAfterACompletion_CountsItsTimeFromZero()
    {
        using var s = new Scripted();
        s.Step(TriggerPhase.Triggered);
        s.Step(TriggerPhase.Triggered);
        s.Step(TriggerPhase.Idle).Should().Be(Completed);
        s.State.ElapsedSeconds.Should().BeApproximately(2 * Rig.Dt, 1e-9);

        s.Step(TriggerPhase.Ongoing).Should().Be(Started | Ongoing, "the next tick starts again, with no idle tick between");
        s.State.ElapsedSeconds.Should().BeApproximately(Rig.Dt, 1e-9, "a new start counts from zero, not from the last activation");
        s.State.TriggeredSeconds.Should().Be(0);
    }
}
