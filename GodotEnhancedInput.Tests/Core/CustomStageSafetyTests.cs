using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// Stages a project writes itself (an <see cref="InputTrigger"/>, <see cref="InputModifier"/> or
/// <see cref="InputCondition"/> subclass, or a <see cref="PredicateCondition"/> function) under the conditions the
/// extension docs promise or leave open: one resource instance in several slots and for several users (state is per
/// binding and per user, never in the resource), reads of other actions (this step's result, whatever the binding
/// order; a cycle sees the last evaluation and never recurses), the Canceled and Completed ends a custom phase leads to,
/// cut-offs (context removed, trigger or action disabled) dropping the custom state, a stage that throws, and a stage
/// that changes contexts or closes its own or another user from inside its callback. Where the docs say nothing (exceptions, a
/// cycle's lasting latch) the tests pin what happens, and docs/… is silent on it: see the audit findings.
/// </summary>
[Collection("Godot")]
public sealed class CustomStageSafetyTests
{
    private sealed class Count
    {
        public int Value;
    }

    /// <summary>
    /// Ongoing while actuated, Triggered from the <see cref="Fire"/>th evaluation in a row, counting in its typed memory;
    /// logs each call with the user it was asked for and whether its state was fresh.
    /// </summary>
    public partial class CountingTrigger : InputTrigger
    {
        public int Fire { get; set; } = 3;
        public readonly List<(InputUser User, bool Actuated, bool WasActuated, bool Fresh, TriggerPhase LastPhase, int Count)> Calls = new();
        public override bool ReadsOtherActions => false;

        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
        {
            bool fresh = !context.Memory.TryGetCustom<Count>(out _);
            var count = context.Memory.GetCustom<Count>();
            if (actuated) count.Value++;
            else count.Value = 0;
            Calls.Add((context.User, actuated, wasActuated, fresh, context.Memory.LastPhase, count.Value));
            if (!actuated) return TriggerPhase.Idle;
            return count.Value >= Fire ? TriggerPhase.Triggered : TriggerPhase.Ongoing;
        }
    }

    /// <summary>Outputs how many times it ran for its binding (X), from its typed memory.</summary>
    public partial class TallyModifier : InputModifier
    {
        public override bool ReadsOtherActions => false;

        public override Vector4 Apply(Vector4 value, in ModifierContext context)
            => value == Vector4.Zero ? value : new Vector4(++context.Memory.GetCustom<Count>().Value, 0f, 0f, 0f);
    }

    /// <summary>Runs <see cref="Hook"/> on every evaluation, then fires while actuated.</summary>
    public partial class HookTrigger : InputTrigger
    {
        public Action<bool> Hook { get; set; }
        public int Calls;
        public override bool ReadsOtherActions => false;

        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
        {
            Calls++;
            Hook?.Invoke(actuated);
            return actuated ? TriggerPhase.Triggered : TriggerPhase.Idle;
        }
    }

    /// <summary>Throws while <see cref="Armed"/> and its input is down; otherwise fires while actuated.</summary>
    public partial class ThrowingTrigger : InputTrigger
    {
        public bool Armed { get; set; }
        public override bool ReadsOtherActions => false;

        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
        {
            if (Armed && actuated) throw new InvalidOperationException("custom trigger failed");
            return actuated ? TriggerPhase.Triggered : TriggerPhase.Idle;
        }
    }

    /// <summary>Throws while <see cref="Armed"/> and its value is not zero; otherwise passes the value through.</summary>
    public partial class ThrowingModifier : InputModifier
    {
        public bool Armed { get; set; }
        public override bool ReadsOtherActions => false;

        public override Vector4 Apply(Vector4 value, in ModifierContext context)
            => Armed && value != Vector4.Zero ? throw new InvalidOperationException("custom modifier failed") : value;
    }

    private const ActionEvents Every = ActionEvents.Started | ActionEvents.Ongoing | ActionEvents.Triggered | ActionEvents.Completed | ActionEvents.Canceled;

    private static List<string> Record(InputUser user, EnhancedInputAction action)
    {
        var log = new List<string>();
        user.On(action, Every, e => log.Add(e.EndReason is { } reason ? $"{e.Event}:{reason}" : e.Event.ToString()));
        return log;
    }

    private static EnhancedInput Host() => new() { IsMainHost = false, TickMode = TickMode.Manual };

    // ------------------------------------------------------------------
    //  One resource, several slots
    // ------------------------------------------------------------------

    [Fact]
    public void OneTriggerInstance_OnTwoBindingsOfOneAction_CountsEachBindingApart()
    {
        // The count is of evaluations (a tick evaluates an action at its input's step and at the frame's), so the test
        // compares the two bindings' counts instead of ticks.
        var fire = Make.Action("css_shared_bindings");
        var trigger = new CountingTrigger { Fire = 100 };
        using var rig = new UserRig().Add(Make.Context("css_shared_bindings", Make.Bind(fire, Key.A, trigger), Make.Bind(fire, Key.B, trigger)));
        rig.Tick();
        rig.User.Feed(Rig.KeyEvent(Key.A, true));
        rig.Tick(3);
        int countedForA = trigger.Calls.Where(c => c.Actuated).Max(c => c.Count);
        countedForA.Should().BeGreaterThanOrEqualTo(3);
        trigger.Calls.Clear();
        rig.User.Feed(Rig.KeyEvent(Key.B, true));   // A stays down: its count goes on, B's starts
        rig.Tick();
        trigger.Calls.Where(c => c.Actuated).Select(c => c.Count).Should().Contain(1, "B's binding counts from a memory of its own")
            .And.Contain(c => c > countedForA, "A's binding goes on counting in its own");
    }

    [Fact]
    public void OneTriggerInstance_OnTwoUsers_CountsEachUserApart_AndIsAskedWithEachUser()
    {
        var host = Host();
        try
        {
            var fire = Make.Action("css_shared_users");
            var trigger = new CountingTrigger { Fire = 3 };
            var context = Make.Context("css_shared_users", Make.Bind(fire, Key.Space, trigger));
            var first = host.CreateUser(InputRoute.Manual());
            var second = host.CreateUser(InputRoute.Manual());
            first.PushContext(context);
            second.PushContext(context);
            host.Tick(Rig.Dt);
            first.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            second.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);

            first.GetPhase(fire).Should().Be(TriggerPhase.Triggered, "the first user has been evaluated at least three times");
            second.GetPhase(fire).Should().Be(TriggerPhase.Ongoing, "the second user's press tick evaluates it twice (event, frame): its count is its own");
            trigger.Calls.Where(c => c.Actuated && c.User == first).Select(c => c.Count).Should().StartWith(new[] { 1, 2, 3 });
            var secondCalls = trigger.Calls.Where(c => c.Actuated && c.User == second).ToList();
            secondCalls.Select(c => c.Count).Should().Equal(1, 2);
            trigger.Calls.First(c => c.User == second).Fresh.Should().BeTrue("the second user's state is made at its own first evaluation");
            trigger.Calls.Should().OnlyContain(c => c.User == first || c.User == second, "every call names the user it is evaluated for");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void OneModifierInstance_OnTwoUsers_KeepsAMemoryPerUser()
    {
        var host = Host();
        try
        {
            var aim = Make.Action("css_mod_users", ActionValueKind.Axis1D);
            var context = Make.Context("css_mod_users", Make.Bind(aim, InputSource.ForVirtual("css_mod_users"), new TallyModifier()));
            var first = host.CreateUser(InputRoute.Manual());
            var second = host.CreateUser(InputRoute.Manual());
            first.PushContext(context);
            second.PushContext(context);
            first.SetVirtualControl("css_mod_users", 1f);
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            second.SetVirtualControl("css_mod_users", 1f);
            host.Tick(Rig.Dt);
            first.Read<float>(aim).Should().BeGreaterThan(second.Read<float>(aim), "the first user's tally has run for more ticks");
            second.Read<float>(aim).Should().BeGreaterThan(0f);
            second.Read<float>(aim).Should().BeLessThan(first.Read<float>(aim) - 2f, "the second user's tally starts at its own first run");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void OnePredicate_OnTwoUsers_ReadsEachUsersOwnActions()
    {
        var host = Host();
        try
        {
            var aim = Make.Action("css_pred_aim");
            var fire = Make.Action("css_pred_fire");
            var askedFor = new List<InputUser>();
            var predicate = PredicateCondition.Of(c =>
            {
                askedFor.Add(c.User);
                return c.IsInputDown(aim);
            });
            var context = Make.Context("css_pred", Make.Bind(fire, Key.F, new ConditionTrigger { Condition = predicate }), Make.Bind(aim, Key.Q));
            var first = host.CreateUser(InputRoute.Manual());
            var second = host.CreateUser(InputRoute.Manual());
            first.PushContext(context);
            second.PushContext(context);
            host.Tick(Rig.Dt);
            first.Feed(Rig.KeyEvent(Key.F, true));
            first.Feed(Rig.KeyEvent(Key.Q, true));
            second.Feed(Rig.KeyEvent(Key.F, true));
            host.Tick(Rig.Dt);
            first.IsTriggered(fire).Should().BeTrue("the first user aims");
            second.IsTriggered(fire).Should().BeFalse("the second user's aim is not held: the shared predicate reads that user's state");
            askedFor.Should().Contain(first).And.Contain(second).And.OnlyContain(u => u == first || u == second);
        }
        finally { host.Free(); }
    }

    // ------------------------------------------------------------------
    //  Reading other actions
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStageReadingAnotherAction_SeesThisStepsResult_WhateverTheBindingOrder(bool readerFirst)
    {
        var gate = Make.Action("css_order_gate_" + readerFirst);
        var follow = Make.Action("css_order_follow_" + readerFirst);
        var reader = Make.Bind(follow, InputSource.Nothing(), new CodeTrigger { Rule = c => c.GetPhase(gate) == TriggerPhase.Triggered ? TriggerPhase.Triggered : TriggerPhase.Idle });
        var gated = Make.Bind(gate, Key.G);
        using var rig = new UserRig().Add(readerFirst ? Make.Context("css_order", reader, gated) : Make.Context("css_order", gated, reader));
        var log = Record(rig.User, follow);
        rig.Tick();
        rig.User.Feed(Rig.KeyEvent(Key.G, true));
        rig.Tick();
        rig.User.IsTriggered(follow).Should().BeTrue("the gate is evaluated first when asked about, so the reader follows in the same tick");
        log.Should().Equal("Started", "Triggered");
        rig.User.Feed(Rig.KeyEvent(Key.G, false));
        rig.Tick();
        rig.User.IsTriggered(follow).Should().BeFalse();
        log.Should().Equal("Started", "Triggered", "Completed:Released");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACycleOfCustomTriggers_NeverRecurses_AndEndsTheSameInEitherOrder(bool aFirst)
    {
        // A fires from its own key and also reads B; B fires while A is triggered. Each asks about the other, so one of
        // the two reads lands on an action still being evaluated and gets its last evaluation (docs/conditions.md).
        var a = Make.Action("css_cycle_a_" + aFirst);
        var b = Make.Action("css_cycle_b_" + aFirst);
        int callsA = 0, callsB = 0;
        var ta = new CodeTrigger
        {
            Rule = c =>
            {
                callsA++;
                _ = c.GetPhase(b);
                return c.Magnitude > 0 ? TriggerPhase.Triggered : TriggerPhase.Idle;
            },
        };
        var tb = new CodeTrigger
        {
            Rule = c =>
            {
                callsB++;
                return c.GetPhase(a) == TriggerPhase.Triggered ? TriggerPhase.Triggered : TriggerPhase.Idle;
            },
        };
        var ba = Make.Bind(a, Key.A, ta);
        var bb = Make.Bind(b, InputSource.Nothing(), tb);
        using var rig = new UserRig().Add(aFirst ? Make.Context("css_cycle", ba, bb) : Make.Context("css_cycle", bb, ba));
        rig.Tick();
        callsA = callsB = 0;
        rig.User.Feed(Rig.KeyEvent(Key.A, true));
        rig.Tick();
        (rig.User.GetPhase(a), rig.User.GetPhase(b)).Should().Be((TriggerPhase.Triggered, TriggerPhase.Triggered), "B follows A within the tick");
        // Two steps (the key event and the frame), each evaluating each action once: a recursion would call far more.
        callsA.Should().BeLessThanOrEqualTo(2);
        callsB.Should().BeLessThanOrEqualTo(2);
        rig.User.Feed(Rig.KeyEvent(Key.A, false));
        rig.Tick();
        rig.User.GetPhase(a).Should().Be(TriggerPhase.Idle);
        // At the release's step B is asked about A while A is still being evaluated: it gets A's last evaluation
        // (Triggered), fires, and a trigger at an input step is kept to the frame's end. So a cycle's reader ends one
        // frame late on release too (undocumented; the docs only say a cycle sees the previous step).
        rig.User.GetPhase(b).Should().Be(TriggerPhase.Triggered);
        rig.Tick();
        rig.User.GetPhase(b).Should().Be(TriggerPhase.Idle, "nothing holds B once A is let go, one frame on");
    }

    [Fact]
    public void AMutualCycle_SelfSustains_OnceEitherSideFired()
    {
        // Undocumented consequence of "a cycle sees the last evaluation": A = own key OR B, B = own key OR A. Once one
        // fired, each keeps the other firing from its last evaluation, with no input at all. Pinned so a change to the
        // cycle rule is noticed; the docs only say a cycle "never loops".
        var a = Make.Action("css_latch_a");
        var b = Make.Action("css_latch_b");
        var ta = new CodeTrigger { Rule = c => c.Magnitude > 0 || c.GetPhase(b) == TriggerPhase.Triggered ? TriggerPhase.Triggered : TriggerPhase.Idle };
        var tb = new CodeTrigger { Rule = c => c.Magnitude > 0 || c.GetPhase(a) == TriggerPhase.Triggered ? TriggerPhase.Triggered : TriggerPhase.Idle };
        using var rig = new UserRig().Add(Make.Context("css_latch", Make.Bind(a, Key.A, ta), Make.Bind(b, Key.B, tb)));
        rig.Tick();
        rig.User.Feed(Rig.KeyEvent(Key.A, true));
        rig.Tick();
        rig.User.Feed(Rig.KeyEvent(Key.A, false));
        rig.Tick(5);
        (rig.User.GetPhase(a), rig.User.GetPhase(b)).Should().Be((TriggerPhase.Triggered, TriggerPhase.Triggered));
        rig.User.IsInputDown(a).Should().BeFalse("no key is held: the cycle alone keeps both firing");
    }

    // ------------------------------------------------------------------
    //  Ends: canceled, completed, cut off
    // ------------------------------------------------------------------

    [Fact]
    public void ACustomOngoing_LetGo_EndsCanceled_AndTheTriggerSeesTheRelease()
    {
        var charge = Make.Action("css_cancel");
        var trigger = new CountingTrigger { Fire = 100 };
        using var rig = new UserRig().Add(Make.Context("css_cancel", Make.Bind(charge, Key.C, trigger)));
        var log = Record(rig.User, charge);
        rig.Tick();
        rig.User.Feed(Rig.KeyEvent(Key.C, true));
        rig.Tick(3);
        trigger.Calls.Clear();
        rig.User.Feed(Rig.KeyEvent(Key.C, false));
        rig.Tick();
        log.Should().StartWith(new[] { "Started", "Ongoing" }).And.EndWith("Canceled:Released").And.NotContain("Triggered").And.NotContain("Completed");
        var release = trigger.Calls.First();
        (release.Actuated, release.WasActuated, release.LastPhase).Should().Be((false, true, TriggerPhase.Ongoing),
            "the release step tells the trigger its input was down and its last phase was Ongoing");
        rig.User.GetPhase(charge).Should().Be(TriggerPhase.Idle);
    }

    [Fact]
    public void ACustomTriggered_LetGo_EndsCompleted()
    {
        var charge = Make.Action("css_complete");
        var trigger = new CountingTrigger { Fire = 2 };
        using var rig = new UserRig().Add(Make.Context("css_complete", Make.Bind(charge, Key.C, trigger)));
        var log = Record(rig.User, charge);
        rig.Tick();
        rig.User.Feed(Rig.KeyEvent(Key.C, true));
        rig.Tick(3);
        rig.User.Feed(Rig.KeyEvent(Key.C, false));
        rig.Tick();
        log.Should().Contain("Triggered").And.EndWith("Completed:Released").And.NotContain(e => e.StartsWith("Canceled"));
    }

    [Fact]
    public void RemovingTheContext_MidOngoing_CutsTheActionOff_AndTheCustomStateStartsFresh()
    {
        var charge = Make.Action("css_cut_context");
        var trigger = new CountingTrigger { Fire = 100 };
        var context = Make.Context("css_cut_context", Make.Bind(charge, Key.C, trigger));
        using var rig = new UserRig();
        var hold = rig.User.PushContext(context);
        var log = Record(rig.User, charge);
        rig.Tick();
        rig.User.Feed(Rig.KeyEvent(Key.C, true));
        rig.Tick(3);
        trigger.Calls.Clear();
        hold.Release();
        rig.Tick();
        log.Should().EndWith("Canceled:ContextRemoved");
        trigger.Calls.Should().BeEmpty("a cut-off is not a release: the trigger is not asked about the end");
        rig.Tick(2);

        rig.User.PushContext(context);
        rig.Tick();
        trigger.Calls.Should().NotBeEmpty();
        trigger.Calls[0].Fresh.Should().BeTrue("the binding's memory went with its context: the custom state is new");
        trigger.Calls[0].Count.Should().Be(1, "the count restarts with the still-held key");
    }

    [Fact]
    public void DisablingTheCustomTrigger_MidOngoing_LeavesTheBindingTriggerless_AndReEnablingStartsFresh()
    {
        var charge = Make.Action("css_disable_trigger");
        var trigger = new CountingTrigger { Fire = 100 };
        using var rig = new UserRig().Add(Make.Context("css_disable_trigger", Make.Bind(charge, Key.C, trigger)));
        rig.Tick();
        rig.User.Feed(Rig.KeyEvent(Key.C, true));
        rig.Tick(3);
        rig.User.GetPhase(charge).Should().Be(TriggerPhase.Ongoing);
        trigger.Enabled = false;
        trigger.Calls.Clear();
        rig.Tick();
        trigger.Calls.Should().BeEmpty("a disabled trigger is not run");
        rig.User.GetPhase(charge).Should().Be(TriggerPhase.Triggered, "a binding whose triggers are all disabled is one without triggers: held is triggered");
        trigger.Enabled = true;
        rig.Tick();
        trigger.Calls.Should().ContainSingle();
        (trigger.Calls[0].Fresh, trigger.Calls[0].Count).Should().Be((true, 1), "its memory was cleared while it was disabled");
    }

    [Fact]
    public void DisablingTheAction_MidOngoing_CancelsItBlocked_AndReEnablingWhileHeldStartsFresh()
    {
        var charge = Make.Action("css_disable_action");
        var trigger = new CountingTrigger { Fire = 100 };
        using var rig = new UserRig().Add(Make.Context("css_disable_action", Make.Bind(charge, Key.C, trigger)));
        var log = Record(rig.User, charge);
        rig.Tick();
        rig.User.Feed(Rig.KeyEvent(Key.C, true));
        rig.Tick(3);
        rig.User.SetActionEnabled(charge, false);
        rig.Tick();
        log.Should().EndWith("Canceled:Blocked");
        rig.User.GetPhase(charge).Should().Be(TriggerPhase.Idle);
        trigger.Calls.Clear();
        log.Clear();
        rig.User.SetActionEnabled(charge, true);
        rig.Tick();
        trigger.Calls.Should().NotBeEmpty();
        (trigger.Calls[0].Fresh, trigger.Calls[0].Count).Should().Be((true, 1), "a disabled action's bindings are hidden: the memory reset");
        rig.User.GetPhase(charge).Should().Be(TriggerPhase.Ongoing, "the key is still down");
    }

    [Fact]
    public void DisablingACustomModifier_MidHold_PassesTheValueThrough_AndReEnablingResumesItsMemory()
    {
        // Pinned as it is (undocumented asymmetry): a disabled trigger's memory is cleared (the test above), a disabled
        // modifier's is kept. ModifierMemory's remarks list when it is reset, and a disabled modifier is not among them,
        // so a stateful modifier switched back on resumes from the state it had when it was switched off.
        var aim = Make.Action("css_disable_modifier", ActionValueKind.Axis1D);
        var modifier = new TallyModifier();
        using var rig = new UserRig().Add(Make.Context("css_disable_modifier", Make.Bind(aim, InputSource.ForVirtual("css_disable_modifier"), modifier)));
        rig.User.SetVirtualControl("css_disable_modifier", 1f);
        rig.Tick(3);
        float before = rig.User.Read<float>(aim);
        before.Should().BeGreaterThan(1f, "the tally has run more than once");
        modifier.Enabled = false;
        rig.Tick();
        rig.User.Read<float>(aim).Should().BeApproximately(1f, 1e-6f, "a disabled modifier passes the value through");
        modifier.Enabled = true;
        rig.Tick();
        rig.User.Read<float>(aim).Should().BeApproximately(before + 1f, 1e-6f, "its memory was kept while it was disabled");
    }

    // ------------------------------------------------------------------
    //  A stage that throws (undocumented: the exception escapes the tick to its caller)
    // ------------------------------------------------------------------

    [Fact]
    public void AThrowingCustomTrigger_EscapesTheTick_AndTheNextTickEvaluatesAgain()
    {
        var fire = Make.Action("css_throw_trigger");
        var bystander = Make.Action("css_throw_bystander");
        var trigger = new ThrowingTrigger();
        using var rig = new UserRig().Add(Make.Context("css_throw_trigger", Make.Bind(bystander, Key.B), Make.Bind(fire, Key.F, trigger)));
        rig.Tick();
        rig.User.Feed(Rig.KeyEvent(Key.B, true));
        rig.User.Feed(Rig.KeyEvent(Key.F, true));
        trigger.Armed = true;
        var tick = () => rig.Tick();
        tick.Should().Throw<InvalidOperationException>().WithMessage("custom trigger failed", "the plug-in does not swallow a stage's exception");
        rig.User.IsTriggered(fire).Should().BeFalse();

        trigger.Armed = false;
        rig.Tick();
        rig.User.IsTriggered(fire).Should().BeTrue("the next tick evaluates the action again with the key still down");
        rig.User.IsTriggered(bystander).Should().BeTrue();
        rig.User.Feed(Rig.KeyEvent(Key.F, false));
        rig.Tick();
        rig.User.WasCompleted(fire).Should().BeTrue("the action ends normally after the failed tick");
    }

    [Fact]
    public void AThrowingCustomModifier_EscapesTheTick_AndTheNextTickEvaluatesAgain()
    {
        var aim = Make.Action("css_throw_modifier", ActionValueKind.Axis1D);
        var modifier = new ThrowingModifier();
        using var rig = new UserRig().Add(Make.Context("css_throw_modifier", Make.Bind(aim, InputSource.ForVirtual("css_throw_modifier"), modifier)));
        rig.Tick();
        rig.User.SetVirtualControl("css_throw_modifier", 0.75f);
        modifier.Armed = true;
        var tick = () => rig.Tick();
        tick.Should().Throw<InvalidOperationException>().WithMessage("custom modifier failed");
        modifier.Armed = false;
        rig.Tick();
        rig.User.Read<float>(aim).Should().BeApproximately(0.75f, 1e-6f);
    }

    [Fact]
    public void AThrowingPredicate_EscapesTheTick_AndTheNextTickEvaluatesAgain()
    {
        var fire = Make.Action("css_throw_predicate");
        bool armed = true;
        var predicate = PredicateCondition.Of(_ => armed ? throw new InvalidOperationException("predicate failed") : true);
        using var rig = new UserRig().Add(Make.Context("css_throw_predicate", Make.Bind(fire, Key.F, new ConditionTrigger { Condition = predicate })));
        rig.User.Feed(Rig.KeyEvent(Key.F, true));
        var tick = () => rig.Tick();
        tick.Should().Throw<InvalidOperationException>().WithMessage("predicate failed");
        armed = false;
        rig.Tick();
        rig.User.IsTriggered(fire).Should().BeTrue();
    }

    [Fact]
    public void AThrowingStage_AbortsTheHostsTick_ForUsersTickedAfterIt()
    {
        // Pins what happens (undocumented): the host's loop is not guarded, so the exception leaves Host.Tick and a user
        // after the failing one is not ticked in that frame. The better contract is in
        // StagesSuspectedBugTests.AThrowingStage_OfOneUser_StillLetsTheOtherUsersTick.
        var host = Host();
        try
        {
            var fire = Make.Action("css_throw_users");
            var trigger = new ThrowingTrigger();
            var context = Make.Context("css_throw_users", Make.Bind(fire, Key.F, trigger));
            var failing = host.CreateUser(InputRoute.Manual());
            var other = host.CreateUser(InputRoute.Manual());
            failing.PushContext(context);
            other.PushContext(Make.Context("css_throw_users_other", Make.Bind(fire, Key.F)));
            host.Tick(Rig.Dt);
            ulong ticksBefore = other.Diagnostics.TickCount;
            failing.Feed(Rig.KeyEvent(Key.F, true));
            other.Feed(Rig.KeyEvent(Key.F, true));
            trigger.Armed = true;
            var tick = () => host.Tick(Rig.Dt);
            tick.Should().Throw<InvalidOperationException>();
            other.Diagnostics.TickCount.Should().Be(ticksBefore, "the user after the failing one was not ticked");
            other.IsTriggered(fire).Should().BeFalse();
            trigger.Armed = false;
            host.Tick(Rig.Dt);
            other.IsTriggered(fire).Should().BeTrue("it catches up on the next tick");
        }
        finally { host.Free(); }
    }

    // ------------------------------------------------------------------
    //  Changing contexts and users from inside a stage
    // ------------------------------------------------------------------

    [Fact]
    public void ReleasingItsOwnContext_FromInsideAStage_CutsTheActionOffWithinTheTick()
    {
        var fire = Make.Action("css_inside_release");
        var trigger = new HookTrigger();
        using var rig = new UserRig();
        var hold = rig.User.PushContext(Make.Context("css_inside_release", Make.Bind(fire, Key.F, trigger)));
        var log = Record(rig.User, fire);
        rig.Tick();
        trigger.Hook = actuated =>
        {
            if (actuated && hold.IsActive) hold.Release();
        };
        rig.User.Feed(Rig.KeyEvent(Key.F, true));
        var tick = () => rig.Tick();
        tick.Should().NotThrow();
        hold.IsActive.Should().BeFalse();
        log.Should().Equal("Started", "Triggered", "Canceled:ContextRemoved");
        int calls = trigger.Calls;
        rig.Tick(3);
        trigger.Calls.Should().Be(calls, "the removed binding is not evaluated again");
        log.Should().HaveCount(3, "nothing more is raised for the cut-off action");
    }

    [Fact]
    public void PushingAContext_FromInsideAStage_TakesEffectAtTheNextStepOfTheSameTick()
    {
        var fire = Make.Action("css_inside_push");
        var extra = Make.Action("css_inside_push_extra");
        var added = Make.Context("css_inside_push_extra", Make.Bind(extra, Key.E));
        var trigger = new HookTrigger();
        ContextHandle pushed = null;
        using var rig = new UserRig().Add(Make.Context("css_inside_push", Make.Bind(fire, Key.F, trigger)));
        trigger.Hook = actuated =>
        {
            if (actuated && pushed == null) pushed = rig.User.PushContext(added);
        };
        rig.User.Feed(Rig.KeyEvent(Key.E, true));   // held before the context exists
        rig.Tick();
        rig.User.Feed(Rig.KeyEvent(Key.F, true));
        rig.Tick();
        pushed.Should().NotBeNull();
        pushed.IsActive.Should().BeTrue();
        rig.User.Contexts.Should().Contain(added);
        rig.User.IsTriggered(extra).Should().BeTrue("the pushed context's binding reads the held key at the frame's step, in the same tick");
        rig.User.IsTriggered(fire).Should().BeTrue();
    }

    [Fact]
    public void ReleasingOrClosingAnotherUser_FromInsideAStage_CutsItOff_AndTheHostsLoopGoesOn()
    {
        // The other user is ticked after the one whose stage runs, so the host's loop meets the change in the same frame.
        var host = Host();
        try
        {
            var fire = Make.Action("css_inside_other");
            var trigger = new HookTrigger();
            var acting = host.CreateUser(InputRoute.Manual());
            var other = host.CreateUser(InputRoute.Manual());
            acting.PushContext(Make.Context("css_inside_other", Make.Bind(fire, Key.F, trigger)));
            var otherHold = other.PushContext(Make.Context("css_inside_other_b", Make.Bind(fire, Key.F)));
            var log = Record(other, fire);
            host.Tick(Rig.Dt);
            other.Feed(Rig.KeyEvent(Key.F, true));
            host.Tick(Rig.Dt);
            other.IsTriggered(fire).Should().BeTrue();

            trigger.Hook = actuated =>
            {
                if (actuated && otherHold.IsActive) otherHold.Release();
            };
            acting.Feed(Rig.KeyEvent(Key.F, true));
            var tick = () => host.Tick(Rig.Dt);
            tick.Should().NotThrow();
            log.Should().Equal("Started", "Triggered", "Canceled:ContextRemoved");
            other.GetPhase(fire).Should().Be(TriggerPhase.Idle);

            trigger.Hook = actuated =>
            {
                if (actuated && other.IsOpen) other.Close();
            };
            tick.Should().NotThrow("closing a user the loop has not reached yet in this frame");
            other.IsOpen.Should().BeFalse();
            host.Users.Should().ContainSingle().Which.Should().Be(acting);
            tick.Should().NotThrow();
            acting.IsTriggered(fire).Should().BeTrue();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ClosingItsOwnUser_FromInsideAStage_ClosesItAfterTheTick_AndOtherUsersGoOn()
    {
        var host = Host();
        try
        {
            var fire = Make.Action("css_inside_close");
            var trigger = new HookTrigger();
            var closing = host.CreateUser(InputRoute.Manual());
            var other = host.CreateUser(InputRoute.Manual());
            closing.PushContext(Make.Context("css_inside_close", Make.Bind(fire, Key.F, trigger)));
            other.PushContext(Make.Context("css_inside_close_other", Make.Bind(fire, Key.F)));
            host.Tick(Rig.Dt);
            trigger.Hook = actuated =>
            {
                if (actuated && closing.IsOpen) closing.Close();
            };
            closing.Feed(Rig.KeyEvent(Key.F, true));
            other.Feed(Rig.KeyEvent(Key.F, true));
            var tick = () => host.Tick(Rig.Dt);
            tick.Should().NotThrow();
            closing.IsOpen.Should().BeFalse();
            other.IsTriggered(fire).Should().BeTrue("the user after the closed one is still ticked in that frame");
            int calls = trigger.Calls;
            host.Tick(Rig.Dt);
            trigger.Calls.Should().Be(calls, "a closed user's stages are not run again");
        }
        finally { host.Free(); }
    }
}
