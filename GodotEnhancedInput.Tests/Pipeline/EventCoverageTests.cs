using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// EVT-1, EVT-3, EVT-5, EVT-7, ACT-3: subscriptions at their edges (null arguments, empty masks, subscribing and
/// unsubscribing while a dispatch runs, releasing twice, disposed handles, a freed player), what a callback is given,
/// polling with null or unknown actions, injected input (null actions, injecting from a callback, disabled actions,
/// combining with bindings) and value accumulation across bindings.
/// </summary>
[Collection("Godot")]
public class EventCoverageTests
{
    [Fact]
    public void Bind_RejectsANullActionOrCallback()
    {
        using var rig = new Rig();
        var jump = Make.Action("Jump");

        rig.Invoking(r => r.Player.Bind(null, ActionEvents.All, _ => { }))
            .Should().Throw<ArgumentNullException>().WithParameterName("action");
        rig.Invoking(r => r.Player.Bind(jump, ActionEvents.All, null))
            .Should().Throw<ArgumentNullException>().WithParameterName("callback");
    }

    [Fact]
    public void Bind_WithNoEvents_IsNeverCalled()
    {
        var jump = Make.Action("Jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        int calls = 0;
        var subscription = rig.Player.Bind(jump, ActionEvents.None, _ => calls++);

        rig.Press(Key.Space).Tick().Release(Key.Space).Tick();

        calls.Should().Be(0);
        subscription.IsActive.Should().BeTrue("an empty mask is still a subscription");
        subscription.Events.Should().Be(ActionEvents.None);
        subscription.Action.Should().BeSameAs(jump);
    }

    [Fact]
    public void TheCallbackIsGivenTheEvent_TheActionsStateAndItsBinding()
    {
        var jump = Make.Action("Jump");
        var context = Make.Context("C", Make.Bind(jump, Key.Space));
        using var rig = new Rig().Add(context);
        var seen = new List<ActionEventArgs>();
        rig.Player.Bind(jump, ActionEvents.All, seen.Add);

        rig.Press(Key.Space).Tick().Release(Key.Space).Tick();

        seen.Select(e => e.Event).Should().Equal(ActionEvents.Started, ActionEvents.Triggered, ActionEvents.Completed);
        seen.Should().OnlyContain(e => ReferenceEquals(e.Action, jump));
        seen[0].Phase.Should().Be(TriggerPhase.Triggered);
        seen[0].Value.AsBool().Should().BeTrue();
        seen[0].Binding.Should().BeSameAs(context.Bindings[0]);
        seen[0].EndReason.Should().BeNull("only an end has a reason");
        seen[1].EndReason.Should().BeNull();
        seen[2].Phase.Should().Be(TriggerPhase.Idle);
        seen[2].Value.AsBool().Should().BeFalse();
        seen[2].EndReason.Should().Be(InputEndReason.Released);
        seen[2].Binding.Should().BeSameAs(context.Bindings[0], "an end names the input that was let go");
    }

    [Fact]
    public void InjectedInput_HasNoBindingInItsEvents()
    {
        var jump = Make.Action("Jump");
        using var rig = new Rig();
        var seen = new List<ActionEventArgs>();
        rig.Player.Bind(jump, ActionEvents.Triggered, seen.Add);

        rig.Player.InjectInput(jump, true);
        rig.Tick();

        seen.Should().ContainSingle();
        seen[0].Binding.Should().BeNull();
        seen[0].BindingAddress.IsValid.Should().BeFalse();
    }

    [Fact]
    public void ASubscriptionMadeDuringADispatch_MissesTheEventBeingRaised_ButGetsTheNextOnes()
    {
        var jump = Make.Action("Jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        var late = new List<ActionEvents>();
        rig.Player.Bind(jump, ActionEvents.Started, _ => rig.Player.Bind(jump, ActionEvents.All, e => late.Add(e.Event)));

        rig.Press(Key.Space).Tick().Release(Key.Space).Tick();

        late.Should().Equal(new[] { ActionEvents.Triggered, ActionEvents.Completed },
            "the subscription made at Started is not called for that Started, but is for the events after it");
    }

    [Fact]
    public void ReleasingALaterSubscriptionDuringADispatch_KeepsItFromBeingCalled()
    {
        var jump = Make.Action("Jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        int second = 0;
        ActionSubscription later = null;
        rig.Player.Bind(jump, ActionEvents.Triggered, _ => later.Release());
        later = rig.Player.Bind(jump, ActionEvents.Triggered, _ => second++);

        rig.Press(Key.Space).Tick(3);

        second.Should().Be(0, "it was released before its turn in the first dispatch");
        later.IsActive.Should().BeFalse();
    }

    [Fact]
    public void UnbindAllDuringADispatch_StopsTheRestOfThatActionsCallbacks_AndLeavesOtherActions()
    {
        var jump = Make.Action("Jump");
        var fire = Make.Action("Fire");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space), Make.Bind(fire, Key.F)));
        var log = new List<string>();
        var first = rig.Player.Bind(jump, ActionEvents.All, e => { log.Add($"first {e.Event}"); rig.Player.UnbindAll(jump); });
        var second = rig.Player.Bind(jump, ActionEvents.All, e => log.Add($"second {e.Event}"));
        var other = rig.Player.Bind(fire, ActionEvents.Triggered, e => log.Add("fire"));

        rig.Press(Key.Space).Press(Key.F).Tick().Tick();

        log.Should().Equal("first Started", "fire", "fire");
        first.IsActive.Should().BeFalse();
        second.IsActive.Should().BeFalse();
        other.IsActive.Should().BeTrue();
    }

    [Fact]
    public void ReleasingTwice_UnbindingNull_AndUnbindAllOfAnUnknownAction_DoNothing()
    {
        var jump = Make.Action("Jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        int calls = 0;
        var subscription = rig.Player.Bind(jump, ActionEvents.Triggered, _ => calls++);
        var kept = rig.Player.Bind(jump, ActionEvents.Triggered, _ => calls += 10);

        subscription.Release();
        subscription.Release();
        rig.Player.Unbind(subscription);
        rig.Player.Unbind(null);
        rig.Player.UnbindAll(null);
        rig.Player.UnbindAll(Make.Action("Unknown"));
        rig.Press(Key.Space).Tick();

        calls.Should().Be(10, "only the subscription still active is called");
        kept.IsActive.Should().BeTrue();
    }

    [Fact]
    public void UnbindThroughThePlayer_DeactivatesTheHandle()
    {
        var jump = Make.Action("Jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        int calls = 0;
        var subscription = rig.Player.Bind(jump, ActionEvents.Triggered, _ => calls++);

        rig.Player.Unbind(subscription);
        rig.Press(Key.Space).Tick();

        calls.Should().Be(0);
        subscription.IsActive.Should().BeFalse();
        subscription.ToString().Should().EndWith("(released)");
    }

    [Fact]
    public void ADisposedHandle_ThrowsOnEveryMember_ButASecondDisposeIsHarmless()
    {
        var jump = Make.Action("Jump");
        using var rig = new Rig();
        var subscription = rig.Player.Bind(jump, ActionEvents.Triggered, _ => { });

        subscription.Dispose();
        subscription.Dispose();

        subscription.Invoking(s => s.Release()).Should().Throw<ObjectDisposedException>();
        subscription.Invoking(s => s.Action).Should().Throw<ObjectDisposedException>();
        subscription.Invoking(s => s.Events).Should().Throw<ObjectDisposedException>();
        subscription.ToString().Should().EndWith("(disposed handle)");
    }

    [Fact]
    public void ReleasingASubscriptionAfterItsPlayerWasFreed_DoesNotThrow()
    {
        var jump = Make.Action("Jump");
        var rig = new Rig();
        var subscription = rig.Player.Bind(jump, ActionEvents.Triggered, _ => { });
        rig.Dispose();

        subscription.Invoking(s => s.Release()).Should().NotThrow();
        subscription.IsActive.Should().BeFalse();
        subscription.Dispose();
    }

    [Fact]
    public void ADefaultConstructedSubscription_IsInactive_AndReleasesToNothing()
    {
        using var subscription = new ActionSubscription();
        subscription.IsActive.Should().BeFalse();
        subscription.Invoking(s => s.Release()).Should().NotThrow();
        subscription.User.Should().BeNull();
    }

    [Fact]
    public void PollingANullAction_AnswersIdleAndZero()
    {
        using var rig = new Rig();

        rig.Player.GetState(null).Should().BeNull();
        rig.Player.GetStateThisTick(null).Should().BeNull();
        rig.Player.GetValue(null).Should().Be(ActionValue.Zero(ActionValueKind.Digital));
        rig.Player.GetPhase(null).Should().Be(TriggerPhase.Idle);
        rig.Player.GetPhaseThisTick(null).Should().Be(TriggerPhase.Idle);
        rig.Player.GetEvents(null).Should().Be(ActionEvents.None);
        rig.Player.GetEventsThisTick(null).Should().Be(ActionEvents.None);
        rig.Player.GetInputEdges(null).Should().Be(InputEdges.None);
        rig.Player.IsInputDown(null).Should().BeFalse();
        rig.Player.IsTriggered(null).Should().BeFalse();
        rig.Player.WasStarted(null).Should().BeFalse();
        rig.Player.WasCompleted(null).Should().BeFalse();
        rig.Player.WasCanceled(null).Should().BeFalse();
        rig.Player.WasOngoing(null).Should().BeFalse();
        var sample = rig.Player.GetSample(null);
        sample.IsTracked.Should().BeFalse();
        sample.IsValid.Should().BeFalse();
    }

    [Fact]
    public void PollingAnUnknownAction_AnswersIdleZero_AndDoesNotGiveThePlayerAState()
    {
        using var rig = new Rig();
        var unknown = Make.Action("Unknown", ActionValueKind.Axis2D);

        rig.Player.GetValue(unknown).Should().Be(ActionValue.Zero(ActionValueKind.Axis2D), "an idle zero of the action's own kind");
        rig.Player.GetPhase(unknown).Should().Be(TriggerPhase.Idle);
        rig.Player.GetEvents(unknown).Should().Be(ActionEvents.None);
        rig.Player.WasTriggered(unknown).Should().BeFalse();
        rig.Player.GetSample(unknown);
        rig.Player.IsInputDown(unknown).Should().BeFalse();

        rig.Player.GetAllStates().Should().BeEmpty("reading never creates state; GetState does");
        rig.Player.GetState(unknown).Should().NotBeNull();
        rig.Player.GetAllStates().Should().ContainSingle();
    }

    [Fact]
    public void LastTicksEvents_AreForgottenOnTheNextTick_EvenForAnActionThatIsNotEvaluatedAgain()
    {
        var jump = Make.Action("Jump");
        using var rig = new Rig();
        rig.Player.InjectInput(jump, true);
        rig.Tick();
        rig.Player.GetEvents(jump).Should().Be(ActionEvents.Started | ActionEvents.Triggered);

        rig.Tick();
        rig.Player.GetEvents(jump).Should().Be(ActionEvents.Completed);
        rig.Tick();
        rig.Player.GetEvents(jump).Should().Be(ActionEvents.None);
        rig.Player.GetPhase(jump).Should().Be(TriggerPhase.Idle);
    }

    [Fact]
    public void InjectingIntoANullAction_DoesNothing()
    {
        using var rig = new Rig();
        rig.Player.InjectInput(null, true);
        rig.Player.InjectInput(null, 1f);
        rig.Player.InjectInput(null, Vector2.One);
        rig.Player.InjectInput(null, new ActionValue(ActionValueKind.Axis1D, Vector3.Right));
        rig.Player.StartInjecting(null, Vector3.One);
        rig.Player.StartInjecting(null, new ActionValue(ActionValueKind.Axis1D, Vector3.Right));
        rig.Player.StopInjecting(null);
        rig.Tick();
        rig.Player.GetAllStates().Should().BeEmpty();
    }

    [Fact]
    public void InputInjectedFromACallback_IsForTheNextTick()
    {
        var jump = Make.Action("Jump");
        var echo = Make.Action("Echo");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        rig.Player.Bind(jump, ActionEvents.Started, _ => rig.Player.InjectInput(echo, true));

        rig.Press(Key.Space).Tick();
        rig.Player.WasTriggered(echo).Should().BeFalse("injected while the tick ran");

        rig.Tick();
        rig.Player.WasTriggered(echo).Should().BeTrue();
        rig.Tick();
        rig.Player.WasCompleted(echo).Should().BeTrue("it was injected once");
    }

    [Fact]
    public void StopInjectingWithoutStarting_AndStoppingTwice_ChangeNothing()
    {
        var move = Make.Action("Move", ActionValueKind.Axis1D);
        using var rig = new Rig();
        rig.Player.StopInjecting(move);
        rig.Tick();
        rig.Player.GetPhase(move).Should().Be(TriggerPhase.Idle);

        rig.Player.StartInjecting(move, Vector3.Right);
        rig.Tick();
        rig.Player.StopInjecting(move);
        rig.Player.StopInjecting(move);
        rig.Tick();
        rig.Player.WasCompleted(move).Should().BeTrue();
        rig.Player.GetValue(move).AsFloat().Should().Be(0f);
    }

    [Fact]
    public void StartInjectingAgain_ReplacesTheValue()
    {
        var move = Make.Action("Move", ActionValueKind.Axis1D);
        using var rig = new Rig();
        rig.Player.StartInjecting(move, new Vector3(0.25f, 0, 0));
        rig.Tick();
        rig.Player.StartInjecting(move, new Vector3(-0.75f, 0, 0));
        rig.Tick(2);
        rig.Player.GetValue(move).AsFloat().Should().Be(-0.75f);
    }

    [Fact]
    public void InjectingIntoADisabledAction_GivesNothing()
    {
        var jump = Make.Action("Jump");
        using var rig = new Rig();
        rig.Player.SetActionEnabled(jump, false);

        rig.Player.StartInjecting(jump, Vector3.Right);
        rig.Tick(2);
        rig.Player.GetPhase(jump).Should().Be(TriggerPhase.Idle);

        rig.Player.SetActionEnabled(jump, true);
        rig.Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue("the injection goes on and is read once the action is enabled again");
    }

    [Fact]
    public void InjectedInput_CombinesWithBindings_StrongestPerComponent()
    {
        var move = Make.Action("Move", ActionValueKind.Axis2D);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(move, InputSource.ForVirtual("stick"))));

        rig.Player.SetVirtualControl("stick", new Vector2(0.5f, -0.25f));
        rig.Player.StartInjecting(move, new Vector3(-0.75f, 0.1f, 0f));
        rig.Tick();

        rig.Player.GetValue(move).AsVector2().Should().Be(new Vector2(-0.75f, -0.25f));
    }

    [Fact]
    public void InjectedInput_CombinesWithBindings_ByTheSum()
    {
        var move = Make.Action("Move", ActionValueKind.Axis2D);
        move.Accumulation = ValueAccumulation.Sum;
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(move, InputSource.ForVirtual("stick"))));

        rig.Player.SetVirtualControl("stick", new Vector2(0.5f, -0.25f));
        rig.Player.StartInjecting(move, new Vector3(-0.75f, 0.25f, 0f));
        rig.Tick();

        rig.Player.GetValue(move).AsVector2().Should().Be(new Vector2(-0.25f, 0f));
        rig.Player.GetPhase(move).Should().Be(TriggerPhase.Triggered, "the injection gave input even though the sum on Y is zero");
    }

    [Fact]
    public void Accumulation_IgnoresBindingsInBlockedContexts()
    {
        var move = Make.Action("Move", ActionValueKind.Axis1D);
        move.Accumulation = ValueAccumulation.Sum;
        var blocker = Make.Context("Blocker");
        blocker.BlockLowerPriority = true;
        using var rig = new Rig()
            .Add(Make.Context("Low", Make.Bind(move, InputSource.ForVirtual("low"))), 0)
            .Add(blocker, 5)
            .Add(Make.Context("High", Make.Bind(move, InputSource.ForVirtual("high"))), 10);

        rig.Player.SetVirtualControl("low", 0.5f);
        rig.Player.SetVirtualControl("high", 0.25f);
        rig.Tick();

        rig.Player.GetValue(move).AsFloat().Should().Be(0.25f, "the blocked binding adds nothing to the sum");
    }

    [Fact]
    public void Accumulation_OfThreeBindings_SumsAndCancels()
    {
        var move = Make.Action("Move", ActionValueKind.Axis1D);
        move.Accumulation = ValueAccumulation.Sum;
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(move, InputSource.ForVirtual("a")),
            Make.Bind(move, InputSource.ForVirtual("b")),
            Make.Bind(move, InputSource.ForVirtual("c"))));

        rig.Player.SetVirtualControl("a", 0.5f);
        rig.Player.SetVirtualControl("b", 0.75f);
        rig.Player.SetVirtualControl("c", -0.25f);
        rig.Tick();
        rig.Player.GetValue(move).AsFloat().Should().Be(1f);

        rig.Player.SetVirtualControl("a", -0.5f);
        rig.Tick();
        rig.Player.GetValue(move).AsFloat().Should().Be(0f);
        rig.Player.GetPhase(move).Should().Be(TriggerPhase.Triggered,
            "bindings without triggers that give input fire the action even when their values cancel");
    }

    [Fact]
    public void Accumulation_OnlyCountsBindingsWhoseTriggersFire()
    {
        var move = Make.Action("Move", ActionValueKind.Axis1D);
        move.Accumulation = ValueAccumulation.Sum;
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(move, InputSource.ForVirtual("plain")),
            Make.Bind(move, InputSource.ForVirtual("held"), new HoldTrigger { HoldSeconds = 1f })));

        rig.Player.SetVirtualControl("plain", 0.25f);
        rig.Player.SetVirtualControl("held", 0.5f);
        rig.Tick();

        rig.Player.GetValue(move).AsFloat().Should().Be(0.25f, "the hold has not fired yet");
        rig.Player.GetState(move).RawValue.AsFloat().Should().Be(0.75f, "the raw value counts every binding read");
    }
}
