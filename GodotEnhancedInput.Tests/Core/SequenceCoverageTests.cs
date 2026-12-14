using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// SEQ-1 … SEQ-6, edges: a step's window and a wait at their exact ends, a chord's window at its end and parts held when
/// it is reached, what a run reports (started, frontier, completions, why it broke and where), editing the graph during a
/// run, one sequence shared by two actions and macros that overlap, a sequence asked without a user or without a start,
/// the graph helpers, nesting, stages, recordings and every node's words.
/// </summary>
[Collection("Godot")]
public class SequenceCoverageTests
{
    private const double Q = 0.25;   // a step length that adds up exactly in binary

    private static InputSource Key(Key key) => InputSource.ForKey(key);

    private sealed class Macro : IDisposable
    {
        public Rig Rig { get; }
        public EnhancedInputAction Special { get; } = Make.Action("special");
        public InputSequence Sequence { get; }
        public SequenceRun Run { get; private set; }
        public List<(string Name, ActionEventMoment Moment, SequenceBreak Reason)> Events { get; } = new();

        public Macro(InputSequence sequence, params ActionBinding[] more)
        {
            Sequence = sequence;
            sequence.Stepped += (_, run) => Run = run;
            var bindings = new List<ActionBinding> { Make.Bind(Special, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence }) };
            bindings.AddRange(more);
            Special.Events.Add(ActionEventEffect.Named("step", ActionEventMoment.MacroStep));
            Special.Events.Add(ActionEventEffect.Named("done", ActionEventMoment.MacroDone));
            Special.Events.Add(ActionEventEffect.Named("failed", ActionEventMoment.MacroFailed));
            Rig = new Rig().Add(Make.Context("C", bindings.ToArray()));
            Rig.Player.SequenceEventRaised += e => Events.Add((e.Name, e.Moment, e.Reason));
        }

        public Macro Press(Key key) { Rig.Press(key); return this; }
        public Macro Release(Key key) { Rig.Release(key); return this; }
        public Macro Step(int steps = 1) { Rig.Tick(steps, Q); return this; }
        public TriggerPhase Phase => Rig.Player.GetPhase(Special);
        public bool Fired => Rig.Player.WasTriggered(Special);

        public void Dispose() => Rig.Dispose();
    }

    // ------------------------------------------------------------------
    //  A custom node on the public Extension API
    // ------------------------------------------------------------------

    private sealed class Presses
    {
        public bool WasDown;
        public int Count;
    }

    /// <summary>Done at the second press of an action: its state is its own, in <see cref="NodeRun.GetCustom{T}"/>.</summary>
    public partial class SecondPressNode : SequenceNode
    {
        public EnhancedInputAction Action { get; set; }
        public override bool ReadsOtherActions => true;
        public override void CollectActions(List<EnhancedInputAction> into) { base.CollectActions(into); into.Add(Action); }
        public override string Describe() => "second press of " + NameOf(Action);

        public override NodeResult Update(in SequenceContext context, NodeRun run)
        {
            var presses = run.GetCustom<Presses>();
            bool down = context.IsInputDown(Action);
            if (down && !presses.WasDown) presses.Count++;
            presses.WasDown = down;
            return presses.Count >= 2 ? NodeResult.Done : NodeResult.Waiting;
        }
    }

    [Fact]
    public void ACustomNode_KeepsItsOwnStateInItsRun_AndCompletesTheSequence()
    {
        var jump = Make.Action("jump");
        var node = new SecondPressNode { Action = jump };
        using var macro = new Macro(InputSequence.Chain(node), Make.Bind(jump, Key(Godot.Key.J)));
        macro.Press(Godot.Key.J).Step().Release(Godot.Key.J).Step();
        macro.Fired.Should().BeFalse("one press");
        macro.Run.Nodes[macro.Sequence.Nodes.IndexOf(node)].TryGetCustom<Presses>(out var state).Should().BeTrue();
        state.Count.Should().Be(1);
        macro.Press(Godot.Key.J).Step();
        macro.Fired.Should().BeTrue("the second press");
    }

    /// <summary>
    /// Done once its action's value, after the modifier nodes wired into it, reaches 1.5: a custom step that declares
    /// <see cref="SequenceNode.TakesValue"/> and <see cref="SequenceNode.StepValueKind"/> and runs <c>Modify</c>.
    /// </summary>
    public partial class ValueStepNode : SequenceNode
    {
        public EnhancedInputAction Action { get; set; }
        public ActionValueKind? Kind { get; set; } = ActionValueKind.Axis1D;
        public float LastSeen = float.NaN;   // for the test: the value after Modify, last update
        public override bool TakesValue => true;
        public override ActionValueKind? StepValueKind => Kind;
        public override bool ReadsOtherActions => true;
        public override void CollectActions(List<EnhancedInputAction> into) { base.CollectActions(into); into.Add(Action); }
        public override string Describe() => "value of " + NameOf(Action);

        public override NodeResult Update(in SequenceContext context, NodeRun run)
        {
            var value = Modify(context, run, context.Read(Action).Raw, ActionValueKind.Axis1D);
            LastSeen = value.X;
            return value.X >= 1.5f ? NodeResult.Done : NodeResult.Waiting;
        }
    }

    [Theory]
    [InlineData(false, 1f, false)]
    [InlineData(true, 2f, true)]
    public void ACustomValueStep_RunsTheModifierNodesWiredIntoIt(bool wired, float seen, bool fires)
    {
        var throttle = Make.Action("throttle", ActionValueKind.Axis1D);
        var node = new ValueStepNode { Action = throttle };
        var sequence = InputSequence.Chain(node);
        var scale = sequence.Add(ModifierNode.Of(new ScaleModifier { Scale = new Vector3(2f, 2f, 2f) }));
        if (wired) sequence.LinkValue(scale.Id, node.Id);
        sequence.ModifiersOf(node.Id).Should().HaveCount(wired ? 1 : 0);
        using var macro = new Macro(sequence, Make.Bind(throttle, Key(Godot.Key.T)));
        macro.Press(Godot.Key.T).Step();
        node.LastSeen.Should().Be(seen, wired ? "Modify ran the wired Scale" : "nothing wired: the value as read");
        macro.Fired.Should().Be(fires);
    }

    [Fact]
    public void TheValidator_ChecksTheModifiersWiredIntoACustomStep_AgainstItsValueKind()
    {
        List<BindingIssue> Check(ActionValueKind? kind, InputModifier modifier)
        {
            var throttle = Make.Action("throttle", ActionValueKind.Axis1D);
            var node = new ValueStepNode { Action = throttle, Kind = kind };
            var sequence = InputSequence.Chain(node);
            sequence.LinkValue(sequence.Add(ModifierNode.Of(modifier)).Id, node.Id);
            var special = Make.Action("special");
            return BindingValidator.Validate(new[] { Make.Context("C", Make.Bind(special, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence }),
                Make.Bind(throttle, Key(Godot.Key.T))) }).ToList();
        }

        Check(ActionValueKind.Axis1D, new ScaleModifier()).Should().NotContain(i => i.Rule == IssueRules.SequenceModifierKind
            || i.Rule == IssueRules.SequenceDanglingLink, "Scale applies to a 1D value, and a custom value step takes the wire");
        Check(ActionValueKind.Axis1D, new FieldMaskModifier()).Should().Contain(i => i.Rule == IssueRules.SequenceModifierKind,
            "a field mask has nothing to do on a plain number");
        Check(null, new ScaleModifier()).Should().Contain(i => i.Rule == IssueRules.SequenceModifierKind, "a step with no value kind runs no modifiers");
    }

    // ------------------------------------------------------------------
    //  Windows at their ends
    // ------------------------------------------------------------------

    [Fact]
    public void MaxSeconds_APressAtExactlyTheLimit_Counts()
    {
        var b = new PressNode { Input = Key(Godot.Key.B), MaxSeconds = 0.5f };
        using var macro = new Macro(InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), b));
        // A tick runs a step for each event (no time passes), then one for the tick's time.
        macro.Press(Godot.Key.A).Step();         // B is reached at A's step; 0.25 s pass
        macro.Release(Godot.Key.A).Step();       // 0.5 s
        macro.Press(Godot.Key.B).Step();         // B's step at 0.5 s: the last moment that counts
        macro.Fired.Should().BeTrue();
        macro.Run.Completions.Should().Be(1);
        macro.Run.LastBreak.Should().Be(SequenceBreak.None);
    }

    [Fact]
    public void MaxSeconds_OneStepPastTheLimit_BreaksTheRun_AtThatNode()
    {
        var b = new PressNode { Input = Key(Godot.Key.B), MaxSeconds = 0.5f };
        using var macro = new Macro(InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), b));
        macro.Press(Godot.Key.A).Step().Release(Godot.Key.A).Step();    // 0.5 s: still waiting
        macro.Phase.Should().Be(TriggerPhase.Ongoing);
        macro.Events.Should().NotContain(e => e.Name == "failed");

        macro.Step();                                                    // 0.75 s: too late
        macro.Phase.Should().Be(TriggerPhase.Idle);
        macro.Run.LastBreak.Should().Be(SequenceBreak.TimedOut);
        macro.Run.LastBreakNode.Should().Be(b.Id);
        macro.Run.Started.Should().BeFalse("the run starts over");
        macro.Events.Should().ContainSingle(e => e.Name == "failed").Which.Reason.Should().Be(SequenceBreak.TimedOut);

        macro.Press(Godot.Key.B).Step();
        macro.Fired.Should().BeFalse("B alone, with the run back at A");
    }

    [Fact]
    public void MinSeconds_APressAtExactlyTheMinimum_Counts_AnEarlierOneIsIgnored()
    {
        using (var exact = new Macro(InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), new PressNode { Input = Key(Godot.Key.B), MinSeconds = 0.5f })))
        {
            exact.Press(Godot.Key.A).Step().Release(Godot.Key.A).Step();   // 0.5 s pass after B is reached
            exact.Press(Godot.Key.B).Step();                                // B's step at 0.5 s
            exact.Fired.Should().BeTrue("the minimum itself counts");
        }

        using var early = new Macro(InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), new PressNode { Input = Key(Godot.Key.B), MinSeconds = 0.5f }));
        early.Press(Godot.Key.A).Step();
        early.Press(Godot.Key.B).Step();   // B's step at 0.25 s: too early; then 0.5 s, B still held
        early.Fired.Should().BeFalse();
        early.Step();                      // 0.75 s, B still held: no fresh press
        early.Fired.Should().BeFalse("a press held since before the window is not a press inside it");
        early.Phase.Should().Be(TriggerPhase.Ongoing, "an early press does not break the run");
        early.Release(Godot.Key.B).Step().Press(Godot.Key.B).Step();
        early.Fired.Should().BeTrue();
    }

    [Fact]
    public void Wait_EndsAtExactlyItsTime_AndAPressAtThatStepIsNotFresh()
    {
        var sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), WaitNode.For(0.5f), PressNode.Of(Key(Godot.Key.B)));
        using var macro = new Macro(sequence);
        macro.Press(Godot.Key.A).Step();   // waiting: 0.25 s
        macro.Press(Godot.Key.B).Step();   // B's step comes during the wait; then 0.5 s: the wait ends, B is reached with B down
        macro.Fired.Should().BeFalse("B was down when its step was reached");
        macro.Step();
        macro.Fired.Should().BeFalse("still the same press");
        macro.Run.Frontier.Should().ContainSingle().Which.Should().Be(sequence.Nodes.IndexOf(sequence.Nodes[3]), "the run waits for B now");
        macro.Release(Godot.Key.B).Step().Press(Godot.Key.B).Step();
        macro.Fired.Should().BeTrue();
    }

    [Fact]
    public void MaxSeconds_DoesNotRunBeforeTheFirstStep()
    {
        // A first step with a window: nothing times out before the run has begun.
        using var macro = new Macro(InputSequence.Chain(new PressNode { Input = Key(Godot.Key.A), MinSeconds = 0.5f, MaxSeconds = 0.5f }, PressNode.Of(Key(Godot.Key.B))));
        macro.Step(8);
        macro.Events.Should().BeEmpty();
        macro.Press(Godot.Key.A).Step();
        macro.Phase.Should().Be(TriggerPhase.Ongoing, "the first step's window does not apply before the run begins");
    }

    // ------------------------------------------------------------------
    //  Chords
    // ------------------------------------------------------------------

    private static InputSequence ChordOf(float window, params Key[] keys)
    {
        var chord = new ChordNode { WindowSeconds = window };
        foreach (var key in keys) chord.Inputs.Add(Key(key));
        return InputSequence.Chain(chord);
    }

    [Fact]
    public void Chord_PartsExactlyTheWindowApart_Count()
    {
        using var macro = new Macro(ChordOf(0.25f, Godot.Key.J, Godot.Key.K));
        macro.Press(Godot.Key.J).Step().Press(Godot.Key.K).Step();
        macro.Fired.Should().BeTrue("0.25 s apart, with a 0.25 s window");
    }

    [Fact]
    public void Chord_PartsFurtherApart_DoNotCount_UntilTheFirstIsPressedAgain()
    {
        using var macro = new Macro(ChordOf(0.25f, Godot.Key.J, Godot.Key.K));
        macro.Press(Godot.Key.J).Step(2).Press(Godot.Key.K).Step();
        macro.Fired.Should().BeFalse("0.5 s apart");
        macro.Step(2);
        macro.Fired.Should().BeFalse("holding both longer does not make a chord");
        macro.Release(Godot.Key.J).Step().Press(Godot.Key.J).Step();
        macro.Fired.Should().BeFalse("K was pressed 1 s before J came again: too long ago, it must be pressed again too");
        macro.Release(Godot.Key.J).Release(Godot.Key.K).Step();
        macro.Press(Godot.Key.K).Step().Press(Godot.Key.J).Step();
        macro.Fired.Should().BeTrue("both fresh, a window apart, in the other order");
    }

    [Fact]
    public void Chord_APartHeldWhenTheStepIsReached_MustBePressedAgain()
    {
        var chord = new ChordNode { WindowSeconds = 1f, Inputs = new() { Key(Godot.Key.J), Key(Godot.Key.K) } };
        using var macro = new Macro(InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), chord));
        macro.Press(Godot.Key.J).Step();
        macro.Press(Godot.Key.A).Step();           // the chord is reached with J down
        macro.Press(Godot.Key.K).Step();
        macro.Fired.Should().BeFalse("J was down before the chord was reached");
        macro.Release(Godot.Key.J).Step().Press(Godot.Key.J).Step();
        macro.Fired.Should().BeTrue("J pressed again within the window of K");
    }

    [Fact]
    public void Chord_WithNoParts_IsNeverDone_AndSaysSo()
    {
        var empty = new ChordNode();
        using var macro = new Macro(InputSequence.Chain(empty));
        macro.Press(Godot.Key.A).Step(4);
        macro.Phase.Should().Be(TriggerPhase.Idle);
        empty.Parts.Should().Be(0);
        empty.Describe().Should().Be("Chord (empty)");
        new ChordNode { Inputs = new() { Key(Godot.Key.J) }, Actions = new() { Make.Action("aim") } }.Describe().Should().Be("key:j + aim");
        new ChordNode { Inputs = null, Actions = null }.Parts.Should().Be(0);
    }

    // ------------------------------------------------------------------
    //  What a run reports
    // ------------------------------------------------------------------

    [Fact]
    public void Run_ReportsItsProgress_AndCountsCompletions()
    {
        var a = PressNode.Of(Key(Godot.Key.A));
        var b = PressNode.Of(Key(Godot.Key.B));
        using var macro = new Macro(InputSequence.Chain(a, b));
        int IndexOf(SequenceNode node) => macro.Sequence.Nodes.IndexOf(node);

        macro.Step();
        macro.Run.Started.Should().BeFalse();
        macro.Run.Frontier.Should().Equal(IndexOf(a));
        macro.Phase.Should().Be(TriggerPhase.Idle, "before the first input");

        macro.Press(Godot.Key.A).Step();
        macro.Run.Started.Should().BeTrue();
        macro.Run.Frontier.Should().Equal(IndexOf(b));
        macro.Phase.Should().Be(TriggerPhase.Ongoing);
        macro.Events.Should().Equal(("step", ActionEventMoment.MacroStep, SequenceBreak.None));

        macro.Press(Godot.Key.B).Step();
        macro.Phase.Should().Be(TriggerPhase.Triggered);
        macro.Run.Completions.Should().Be(1);
        macro.Run.Started.Should().BeFalse("a completed run starts over");
        macro.Run.Frontier.Should().Equal(IndexOf(a));
        macro.Events.Select(e => e.Name).Should().Equal("step", "step", "done");

        macro.Release(Godot.Key.A).Release(Godot.Key.B).Step();
        macro.Press(Godot.Key.A).Step().Press(Godot.Key.B).Step();
        macro.Run.Completions.Should().Be(2);
    }

    [Fact]
    public void Run_CanceledMidway_SaysWhy_AndCompletingClearsTheReason()
    {
        var sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), PressNode.Of(Key(Godot.Key.B)));
        sequence.CancelWhen = new SettingCondition { Setting = "hit" };
        using var macro = new Macro(sequence);
        macro.Press(Godot.Key.A).Step();
        macro.Rig.Player.Profile.SetFlag("hit", true);
        macro.Step();
        macro.Run.LastBreak.Should().Be(SequenceBreak.Canceled);
        macro.Run.LastBreakNode.Should().Be(-1, "no node broke it");
        macro.Events.Should().ContainSingle(e => e.Name == "failed").Which.Reason.Should().Be(SequenceBreak.Canceled);

        macro.Rig.Player.Profile.SetFlag("hit", false);
        macro.Release(Godot.Key.A).Step().Press(Godot.Key.A).Step().Press(Godot.Key.B).Step();
        macro.Fired.Should().BeTrue();
        macro.Run.LastBreak.Should().Be(SequenceBreak.None, "a completion clears the last break");
    }

    [Fact]
    public void Run_NotStarted_IsNotCanceled_WhileCancelWhenHolds()
    {
        var sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), PressNode.Of(Key(Godot.Key.B)));
        sequence.CancelWhen = PredicateCondition.Of(_ => true);
        using var macro = new Macro(sequence);
        macro.Step(3);
        macro.Events.Should().BeEmpty("nothing under way to break");
        macro.Run.LastBreak.Should().Be(SequenceBreak.None);
    }

    [Fact]
    public void EditingTheGraphDuringARun_StartsItOver()
    {
        var b = PressNode.Of(Key(Godot.Key.B));
        var sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), b);
        using var macro = new Macro(sequence);
        macro.Press(Godot.Key.A).Step();
        macro.Phase.Should().Be(TriggerPhase.Ongoing);

        sequence.Invalidate();   // as after editing ids or links in place
        macro.Press(Godot.Key.B).Step();
        macro.Fired.Should().BeFalse("the new shape began a new run, at A");
        macro.Phase.Should().Be(TriggerPhase.Ongoing, "A, held, counts as fresh for the run the new shape began");
        macro.Release(Godot.Key.B).Step().Press(Godot.Key.B).Step();
        macro.Fired.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    //  Sharing and overlapping
    // ------------------------------------------------------------------

    [Fact]
    public void OneSequence_OnTwoActions_RunsForEach()
    {
        var sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), PressNode.Of(Key(Godot.Key.B)));
        var first = Make.Action("first");
        var second = Make.Action("second");
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(first, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence }),
            Make.Bind(second, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence })));
        rig.Press(Godot.Key.A).Tick().Press(Godot.Key.B).Tick();
        rig.Player.IsTriggered(first).Should().BeTrue();
        rig.Player.IsTriggered(second).Should().BeTrue("each binding keeps its own run of the shared sequence");
    }

    [Fact]
    public void OverlappingMacros_EachFireAtTheirOwnEnd()
    {
        var shortOne = Make.Action("short");
        var longOne = Make.Action("long");
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(shortOne, InputSource.Nothing(), new SequenceTrigger { Sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), PressNode.Of(Key(Godot.Key.B))) }),
            Make.Bind(longOne, InputSource.Nothing(), new SequenceTrigger { Sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), PressNode.Of(Key(Godot.Key.B)), PressNode.Of(Key(Godot.Key.C))) })));
        rig.Press(Godot.Key.A).Tick().Press(Godot.Key.B).Tick();
        rig.Player.IsTriggered(shortOne).Should().BeTrue();
        rig.Player.GetPhase(longOne).Should().Be(TriggerPhase.Ongoing);
        rig.Press(Godot.Key.C).Tick();
        rig.Player.IsTriggered(longOne).Should().BeTrue();
        rig.Player.IsTriggered(shortOne).Should().BeFalse("it fired once, and started over");
    }

    [Fact]
    public void Alternatives_DoneInTheSameStep_TheFirstLinkedWins()
    {
        var sequence = new InputSequence();
        var start = sequence.Add(new StartNode());
        // Two ways on the same key: both are done by the same press.
        var a = sequence.Add(PressNode.Of(Key(Godot.Key.A)));
        var b = sequence.Add(TriggerNode.Of(Key(Godot.Key.A), new PressedTrigger()));
        var onA = sequence.Add(EventNode.Named("way_a"));
        var onB = sequence.Add(EventNode.Named("way_b"));
        var end = sequence.Add(new EndNode());
        sequence.Link(start.Id, a.Id);
        sequence.Link(start.Id, b.Id);
        sequence.Link(a.Id, onA.Id);
        sequence.Link(b.Id, onB.Id);
        sequence.Link(onA.Id, end.Id);
        sequence.Link(onB.Id, end.Id);
        using var macro = new Macro(sequence);
        macro.Press(Godot.Key.A).Step();
        macro.Fired.Should().BeTrue();
        macro.Run.Completions.Should().Be(1);
        macro.Events.Select(e => e.Name).Should().Equal(new[] { "step", "way_a", "done" }, "only the way taken runs its markers");
    }

    // ------------------------------------------------------------------
    //  Asked without a user, without a start
    // ------------------------------------------------------------------

    [Fact]
    public void Step_WithoutAUser_IsIdle_AndStillReportsTheStep()
    {
        var sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)));
        var run = new SequenceRun();
        int stepped = 0;
        InputUser seen = null;
        sequence.Stepped += (user, r) => { stepped++; seen = user; r.Should().BeSameAs(run); };
        sequence.Step(run, new SequenceContext(Make.Action("x"), Q)).Should().Be(TriggerPhase.Idle);
        stepped.Should().Be(1);
        seen.Should().BeNull();
        run.Started.Should().BeFalse();
    }

    [Fact]
    public void ASequenceWithoutAStart_NeverRuns()
    {
        var sequence = new InputSequence();
        var a = sequence.Add(PressNode.Of(Key(Godot.Key.A)));
        var end = sequence.Add(new EndNode());
        sequence.Link(a.Id, end.Id);
        using var macro = new Macro(sequence);
        macro.Press(Godot.Key.A).Step(2);
        macro.Phase.Should().Be(TriggerPhase.Idle);
        sequence.Start.Should().BeNull();
    }

    [Fact]
    public void ASequenceTrigger_WithoutASequence_IsIdle()
    {
        var special = Make.Action("special");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(special, Godot.Key.A, new SequenceTrigger())));
        rig.Press(Godot.Key.A).Tick(3);
        rig.Player.GetPhase(special).Should().Be(TriggerPhase.Idle);
    }

    // ------------------------------------------------------------------
    //  Markers
    // ------------------------------------------------------------------

    [Fact]
    public void Markers_SetVariables_AndEmptyOnesDoNothing()
    {
        var sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)),
            new EventNode { Kind = SequenceEventKind.SetVariable, Variable = "combo", Value = 3f },
            new EventNode { Kind = SequenceEventKind.SetVariable, Variable = string.Empty, Value = 9f },
            new EventNode { Kind = SequenceEventKind.FireAction },
            new EventNode { Kind = SequenceEventKind.Haptic },
            PressNode.Of(Key(Godot.Key.B)));
        using var macro = new Macro(sequence);
        macro.Press(Godot.Key.A).Step();
        macro.Rig.Player.GetSetting("combo").Should().Be(3);
        macro.Rig.Player.GetSetting(string.Empty).Should().Be(0, "a marker naming no variable sets nothing");
        macro.Phase.Should().Be(TriggerPhase.Ongoing, "markers with nothing to do are passed");
        macro.Press(Godot.Key.B).Step();
        macro.Fired.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    //  The graph helpers
    // ------------------------------------------------------------------

    [Fact]
    public void Graph_IdsLinksAndValueWires()
    {
        var sequence = new InputSequence();
        sequence.NextId().Should().Be(1);
        sequence.Start.Should().BeNull();
        sequence.Find(1).Should().BeNull();

        var start = sequence.Add(new StartNode());
        var a = sequence.Add(PressNode.Of(Key(Godot.Key.A)));
        start.Id.Should().Be(1);
        a.Id.Should().Be(2);
        sequence.Link(start.Id, a.Id);
        sequence.Link(start.Id, a.Id);
        sequence.Links.Should().ContainSingle("a link is made once");
        sequence.NextIds(start.Id).Should().Equal(a.Id);
        sequence.NextIds(a.Id).Should().BeEmpty();

        var first = sequence.Add(ModifierNode.Of(new NegateModifier()));
        var second = sequence.Add(ModifierNode.Of(new ScaleModifier()));
        sequence.LinkValue(first.Id, a.Id);
        sequence.LinkValue(second.Id, a.Id);
        sequence.ValueLinks.Should().ContainSingle("one wire into each node: the new one replaces the old");
        sequence.ModifiersOf(a.Id).Should().Equal(second);
        sequence.LinkValue(first.Id, second.Id);
        sequence.ModifiersOf(a.Id).Should().Equal(new[] { first, second }, "the furthest runs first");

        // A loop of wires ends the chain where it repeats.
        sequence.LinkValue(second.Id, first.Id);
        sequence.ModifiersOf(a.Id).Should().Equal(new[] { first, second });

        sequence.Nodes = null;
        sequence.Nodes.Should().NotBeNull().And.BeEmpty("null is kept as empty");
        sequence.Links = null;
        sequence.Links.Should().NotBeNull();
        sequence.ValueLinks = null;
        sequence.ValueLinks.Should().NotBeNull();
    }

    [Fact]
    public void NestedCycle_IsFound_AndTheInputsOfANestedMacroAreWalkedOnce()
    {
        var outer = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)));
        var inner = InputSequence.Chain(PressNode.Of(Key(Godot.Key.B)));
        var step = TriggerNode.Of(Key(Godot.Key.C), new SequenceTrigger { Sequence = inner });
        outer.Add(step);
        outer.FindNestedCycle().Should().BeNull("outer holds inner, which does not hold outer");

        var back = TriggerNode.Of(Key(Godot.Key.D), new SequenceTrigger { Sequence = outer });
        inner.Add(back);
        var cycle = outer.FindNestedCycle();
        cycle.Should().NotBeNull();
        cycle.First().Should().BeSameAs(cycle.Last());

        var inputs = new List<InputSource>();
        outer.CollectInputs(inputs);
        inputs.Select(InputSourcePath.Format).Should().BeEquivalentTo(new[] { "key:a", "key:c", "key:b", "key:d" }, "each macro once");
    }

    [Fact]
    public void CollectActions_IncludesCancelWhen_AndEveryStep()
    {
        var a = Make.Action("a");
        var stop = Make.Action("stop");
        var gate = Make.Action("gate");
        var sequence = InputSequence.Chain(PressNode.Of(a), new ConditionNode { Condition = ActionHeldCondition.Of(gate) });
        sequence.CancelWhen = ActionTriggeredCondition.Of(stop);
        var actions = new List<EnhancedInputAction>();
        sequence.CollectActions(actions);
        actions.Should().Equal(stop, a, gate);
        sequence.ReadsOtherActions.Should().BeTrue();
        InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), WaitNode.For(1)).ReadsOtherActions.Should().BeFalse("only raw input");
    }

    // ------------------------------------------------------------------
    //  Stages and recordings
    // ------------------------------------------------------------------

    [Fact]
    public void Stages_HaveNoneForLoopsDeadEndsAndNoStart()
    {
        SequenceStages.Of(null).Should().BeNull();
        SequenceStages.Of(new InputSequence()).Should().BeNull("no start");

        var deadEnd = new InputSequence();
        var start = deadEnd.Add(new StartNode());
        var a = deadEnd.Add(PressNode.Of(Key(Godot.Key.A)));
        deadEnd.Link(start.Id, a.Id);
        SequenceStages.Of(deadEnd).Should().BeNull("A leads nowhere");

        var loop = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), PressNode.Of(Key(Godot.Key.B)));
        loop.Link(loop.Nodes[2].Id, loop.Nodes[1].Id);   // B back to A, as well as to the end
        SequenceStages.Of(loop).Should().BeNull();

        var unreached = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)));
        unreached.Add(PressNode.Of(Key(Godot.Key.Z)));
        SequenceStages.Of(unreached).Should().BeNull("a step outside every stage");
    }

    [Fact]
    public void Recording_EmptyAndLooseSlack()
    {
        var none = SequenceBuilder.FromRecording(null);
        none.Nodes.Should().HaveCount(2, "start and end");
        SequenceStages.Of(none).Should().BeEmpty();

        var loose = SequenceBuilder.FromRecording(new[] { new RecordedPress(Key(Godot.Key.A), 0), new RecordedPress(Key(Godot.Key.B), 0.5) }, slack: 2f);
        var b = loose.Nodes.OfType<PressNode>().Last();
        b.MinSeconds.Should().Be(0f, "a slack beyond 1 never makes the minimum negative");
        b.MaxSeconds.Should().BeApproximately(1.65f, 1e-5f);
        loose.Nodes.OfType<PressNode>().First().MaxSeconds.Should().Be(0f, "the first press has no window");

        var stick = InputSource.ForJoyStick(JoyStickSide.Left);
        var pushed = SequenceBuilder.FromRecording(new[] { new RecordedPress(stick, 0, new Vector2(3, 4)) });
        pushed.Nodes.OfType<MotionNode>().Single().Direction.Should().Be(new Vector2(0.6f, 0.8f), "the direction, normalized");
    }

    // ------------------------------------------------------------------
    //  Words
    // ------------------------------------------------------------------

    [Fact]
    public void Nodes_DescribeThemselves()
    {
        var jump = Make.Action("jump");
        var a = Key(Godot.Key.A);
        PressNode.Of(a, PressMoment.Release).Describe().Should().Be("Release key:a");
        new PressNode { Input = a, Moment = PressMoment.Hold, HoldSeconds = 1.5f }.Describe().Should().Be("Hold key:a 1.5 s");
        new PressNode().Describe().Should().Be("Press (no input)");
        PressNode.Of(jump, ActionStepMoment.InputPressed).Describe().Should().Be("Press jump");
        PressNode.Of(jump, ActionStepMoment.InputReleased).Describe().Should().Be("Release jump");
        new PressNode { Source = StepSource.Action, Action = jump, ActionMoment = ActionStepMoment.InputHeld, HoldSeconds = 2f }.Describe().Should().Be("Hold jump 2 s");
        PressNode.Of(jump, ActionStepMoment.Started).Describe().Should().Be("jump started");
        PressNode.Of(jump).Describe().Should().Be("jump triggered");
        PressNode.Of(jump, ActionStepMoment.Completed).Describe().Should().Be("jump completed");
        PressNode.Of(jump, ActionStepMoment.Canceled).Describe().Should().Be("jump canceled");
        PressNode.Of((EnhancedInputAction)null).Describe().Should().Be("(no action) triggered");

        WaitNode.For(0.25f).Describe().Should().Be("Wait 0.25 s");
        new ConditionNode().Describe().Should().Be("Until (no condition)");
        new ConditionNode { Condition = ActionHeldCondition.Of(jump) }.Describe().Should().Be("Until jump held");
        new EventNode { Kind = SequenceEventKind.FireAction, Action = jump }.Describe().Should().Be("⚡ Fire jump");
        new EventNode { Kind = SequenceEventKind.FireAction }.Describe().Should().Be("⚡ Fire (no action)");
        new EventNode { Kind = SequenceEventKind.SetVariable, Variable = "combo", Value = 2.5f }.Describe().Should().Be("⚡ combo = 2.5");
        new EventNode { Kind = SequenceEventKind.SetVariable }.Describe().Should().Be("⚡ (no variable) = 1");
        new EventNode { Kind = SequenceEventKind.Haptic }.Describe().Should().Be("⚡ Haptic (none)");
        new EventNode { Kind = SequenceEventKind.Haptic, Haptic = new HapticEffect() }.Describe().Should().Be("⚡ Haptic effect");
        new ModifierNode().Describe().Should().Be("(no modifier)");
        ModifierNode.Of(new NegateModifier()).Describe().Should().Be("Negate");
        new TriggerNode { Input = a }.Describe().Should().Be("(no trigger) key:a");
        TriggerNode.Of(a, new HoldTrigger(), new TapTrigger()).Describe().Should().Be("Hold + Tap key:a");
    }

    [Fact]
    public void Motions_DescribeThemselves_AndNameEveryDirection()
    {
        var stick = InputSource.ForJoyStick(JoyStickSide.Left);
        string name = InputSourcePath.Format(stick);
        MotionNode.Of(stick, MotionKind.Direction, Vector2.Up).Describe().Should().Be($"{name} up");
        MotionNode.Of(stick, MotionKind.QuarterCircle, Vector2.Right, TurnSense.CounterClockwise).Describe().Should().Be($"{name} ⟲ quarter to right");
        MotionNode.Of(stick, MotionKind.HalfCircle, Vector2.Left, TurnSense.Clockwise).Describe().Should().Be($"{name} ⟳ half to left");
        MotionNode.Of(stick, MotionKind.Flick, Vector2.Right).Describe().Should().Be($"{name} flick");
        new MotionNode { Input = stick, Kind = MotionKind.Charge, Direction = Vector2.Down, ChargeSeconds = 0.75f }.Describe().Should().Be($"{name} charge down 0.75 s");
        MotionNode.Rotate(stick, 360, TurnSense.Clockwise).Describe().Should().Be($"{name} ⟳ 360°");
        new MotionNode { Source = StepSource.Action, Kind = MotionKind.Flick }.Describe().Should().Be("(no action) flick");

        var names = new[] { "right", "down-right", "down", "down-left", "left", "up-left", "up", "up-right" };
        for (int i = 0; i < 8; i++)
            MotionNode.DirectionName(Vector2.Right.Rotated(Mathf.Pi / 4 * i) * 3f).Should().Be(names[i], $"{i * 45}°");
        MotionNode.DirectionName(Vector2.Zero).Should().Be("(none)");
        MotionNode.DirectionName(new Vector2(1f, 0.3f)).Should().Be("right", "closest of the eight");
    }

    [Fact]
    public void ActionEvents_DescribeWhenAndWhat()
    {
        var jump = Make.Action("jump");
        ActionEventEffect.Named("e").Describe().Should().Be("raised by a step · event");
        ActionEventEffect.Named("e", ActionEventMoment.MacroStep).Describe().Should().Be("each macro step · event");
        ActionEventEffect.Named("e", ActionEventMoment.MacroDone).Describe().Should().Be("macro done · event");
        ActionEventEffect.Named("e", ActionEventMoment.Completed).Describe().Should().Be("on completed · event");
        new ActionEventEffect { When = ActionEventMoment.Started, Kind = SequenceEventKind.FireAction, Action = jump }.Describe().Should().Be("on started · fires jump");
        new ActionEventEffect { Kind = SequenceEventKind.FireAction }.Describe().Should().Be("raised by a step · fires (no action)");
        new ActionEventEffect { Kind = SequenceEventKind.Haptic }.Describe().Should().Be("raised by a step · rumble");
        new ActionEventEffect { Kind = SequenceEventKind.SetVariable, Variable = "v", Value = 0f }.Describe().Should().Be("raised by a step · v = 0");
        new ActionEventEffect { Kind = SequenceEventKind.SetVariable }.Describe().Should().Be("raised by a step · (no variable) = 1");
    }
}
