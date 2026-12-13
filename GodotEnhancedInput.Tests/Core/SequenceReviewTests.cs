using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// SEQ-7 … SEQ-11: sequences behave as defined where the first version was loose. A turn is the net angle (back and forth
/// never adds up, a jump between steps does not count); Cancel When keeps a run from starting; steps on an action read
/// its input or its events explicitly, and a cut-off input is not a release; markers on alternatives run only for the
/// way taken, and markers after the start run with the first step; steps refuse structured values; the validator
/// reports malformed graphs.
/// </summary>
[Collection("Godot")]
public class SequenceReviewTests
{
    private static InputSource Key(Key key) => InputSource.ForKey(key);
    private static readonly InputSource LeftStick = InputSource.ForJoyStick(JoyStickSide.Left);

    private static (Rig Rig, EnhancedInputAction Special) Macro(InputSequence sequence, params ActionBinding[] more)
    {
        var special = Make.Action("special");
        var bindings = new List<ActionBinding> { Make.Bind(special, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence }) };
        bindings.AddRange(more);
        return (new Rig().Add(Make.Context("C", bindings.ToArray())), special);
    }

    private static bool Stick(Rig rig, EnhancedInputAction special, float degrees, float radius = 1f)
    {
        float r = Mathf.DegToRad(degrees);
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = Mathf.Cos(r) * radius, Device = 0 });
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftY, AxisValue = Mathf.Sin(r) * radius, Device = 0 });
        rig.Tick();
        return rig.Player.WasTriggered(special);
    }

    private static void Tap(Rig rig, Key key) => rig.Press(key).Tick().Release(key).Tick();

    [Fact]
    public void Rotation_BackAndForth_NeverAddsUp()
    {
        var (rig, special) = Macro(InputSequence.Chain(MotionNode.Rotate(LeftStick, 90, TurnSense.CounterClockwise)));
        using var _ = rig;
        bool fired = false;
        for (int i = 0; i < 20; i++)
        {
            fired |= Stick(rig, special, -15);
            fired |= Stick(rig, special, 0);
        }
        fired.Should().BeFalse("15° forward and back, twenty times, is no turn at all");
        for (int degrees = -15; degrees >= -90; degrees -= 15) fired |= Stick(rig, special, degrees);
        fired.Should().BeTrue("a real quarter turn");
    }

    [Fact]
    public void Rotation_GoingBackPastTheTolerance_StartsOver()
    {
        var (rig, special) = Macro(InputSequence.Chain(MotionNode.Rotate(LeftStick, 90, TurnSense.CounterClockwise)));
        using var _ = rig;
        bool fired = false;
        foreach (int degrees in new[] { 0, -20, -40, -60, -80, -40, -60, -80 }) fired |= Stick(rig, special, degrees);
        fired.Should().BeFalse("80° turned, then 40° back (more than 30): the turn started over at -40");
        foreach (int degrees in new[] { -100, -120, -140 }) fired |= Stick(rig, special, degrees);
        fired.Should().BeTrue("from -40 on, 100° turned");
    }

    [Fact]
    public void HalfCircle_AJumpDoesNotCount_ItMustPassThrough()
    {
        var node = MotionNode.Of(LeftStick, MotionKind.HalfCircle, Vector2.Left, TurnSense.CounterClockwise);
        var (rig, special) = Macro(InputSequence.Chain(node));
        using var _ = rig;
        bool fired = Stick(rig, special, 0);
        fired |= Stick(rig, special, -179.9f);
        fired.Should().BeFalse("right to left in one step skips everything in between");
        foreach (int degrees in new[] { 0, -45, -90, -135, -180 }) fired |= Stick(rig, special, degrees);
        fired.Should().BeTrue("right, up-right, up, up-left, left");
    }

    [Fact]
    public void CancelWhen_KeepsARunFromStarting()
    {
        var sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)));
        sequence.CancelWhen = new SettingCondition { Setting = "stunned" };
        var (rig, special) = Macro(sequence);
        using var _ = rig;
        rig.Player.Profile.SetFlag("stunned", true);
        rig.Press(Godot.Key.A).Tick();
        rig.Player.WasTriggered(special).Should().BeFalse("stunned: the run cannot start");
        rig.Player.Profile.SetFlag("stunned", false);
        rig.Tick();
        rig.Player.WasTriggered(special).Should().BeFalse("A was pressed while stunned: it is not a fresh press now");
        rig.Release(Godot.Key.A).Tick();
        rig.Press(Godot.Key.A).Tick();
        rig.Player.WasTriggered(special).Should().BeTrue();
    }

    [Fact]
    public void ActionStep_InputReleased_IsTheInput_NotAOneShotTrigger()
    {
        var jump = Make.Action("jump");
        var (rig, special) = Macro(InputSequence.Chain(PressNode.Of(jump, ActionStepMoment.InputReleased)),
            Make.Bind(jump, Godot.Key.Space, new PressedTrigger()));
        using var _ = rig;
        rig.Press(Godot.Key.Space).Tick().Tick().Tick();
        rig.Player.WasTriggered(special).Should().BeFalse("the Pressed trigger stopped firing, but Space is still held");
        rig.Release(Godot.Key.Space).Tick();
        rig.Player.WasTriggered(special).Should().BeTrue("Space let go");
    }

    [Fact]
    public void ActionStep_InputTakenAway_IsNotARelease()
    {
        var jump = Make.Action("jump");
        var special = Make.Action("special");
        var macro = Make.Context("Macro", Make.Bind(special, InputSource.Nothing(), new SequenceTrigger
        {
            Sequence = InputSequence.Chain(PressNode.Of(jump, ActionStepMoment.InputReleased)),
        }));
        var moves = Make.Context("Moves", Make.Bind(jump, Godot.Key.Space));
        using var rig = new Rig().Add(macro).Add(moves);
        rig.Press(Godot.Key.Space).Tick().Tick();
        rig.Player.ForceRemoveContext(moves);
        rig.Tick();
        rig.Player.WasTriggered(special).Should().BeFalse("its context was removed: the input was taken away, not let go");
        rig.Tick(3);
        rig.Player.WasTriggered(special).Should().BeFalse("nor later");

        // The same step does count a genuine release, so the refusal above is about the cut, not a step that never counts.
        rig.Player.AddContext(moves);
        rig.Release(Godot.Key.Space).Tick();
        rig.Press(Godot.Key.Space).Tick().Tick();
        rig.Release(Godot.Key.Space).Tick();
        rig.Player.WasTriggered(special).Should().BeTrue("Space let go");
    }

    [Fact]
    public void ActionStep_Events_CountOnTheirOwnStep()
    {
        var jump = Make.Action("jump");
        var (rig, special) = Macro(InputSequence.Chain(PressNode.Of(jump, ActionStepMoment.Started), PressNode.Of(jump, ActionStepMoment.Completed)),
            Make.Bind(jump, Godot.Key.Space));
        using var _ = rig;
        rig.Press(Godot.Key.Space).Tick();
        rig.Player.GetPhase(special).Should().Be(TriggerPhase.Ongoing, "started");
        rig.Release(Godot.Key.Space).Tick();
        rig.Player.WasTriggered(special).Should().BeTrue("then completed");
        PressNode.Of(jump, ActionStepMoment.Completed).Describe().Should().Be("jump completed");
    }

    [Fact]
    public void Chord_OfActions_ReadsTheirInputs()
    {
        var a = Make.Action("a");
        var b = Make.Action("b");
        var chord = new ChordNode { WindowSeconds = 0.2f };
        chord.Actions.Add(a);
        chord.Actions.Add(b);
        var (rig, special) = Macro(InputSequence.Chain(chord),
            Make.Bind(a, Godot.Key.A, new PressedTrigger()), Make.Bind(b, Godot.Key.B, new PressedTrigger()));
        using var _ = rig;
        rig.Press(Godot.Key.A).Tick().Tick();
        rig.Press(Godot.Key.B).Tick();
        rig.Player.WasTriggered(special).Should().BeTrue("both held together, though each one-shot trigger fired once");
    }

    // A then (Red, X) or (Blue, Y).
    private static InputSequence RedOrBlue()
    {
        var sequence = new InputSequence();
        var start = sequence.Add(new StartNode());
        var a = sequence.Add(PressNode.Of(Key(Godot.Key.A)));
        var red = sequence.Add(EventNode.Named("red"));
        var blue = sequence.Add(EventNode.Named("blue"));
        var x = sequence.Add(PressNode.Of(Key(Godot.Key.X)));
        var y = sequence.Add(PressNode.Of(Key(Godot.Key.Y)));
        var end = sequence.Add(new EndNode());
        sequence.Link(start.Id, a.Id);
        sequence.Link(a.Id, red.Id);
        sequence.Link(a.Id, blue.Id);
        sequence.Link(red.Id, x.Id);
        sequence.Link(blue.Id, y.Id);
        sequence.Link(x.Id, end.Id);
        sequence.Link(y.Id, end.Id);
        return sequence;
    }

    [Fact]
    public void Markers_OnAlternatives_RunOnlyForTheWayTaken()
    {
        var (rig, special) = Macro(RedOrBlue());
        using var _ = rig;
        var events = new List<string>();
        rig.Player.SequenceEventRaised += e => events.Add(e.Name);

        Tap(rig, Godot.Key.A);
        events.Should().BeEmpty("neither way is taken yet");
        rig.Press(Godot.Key.X).Tick();
        events.Should().Equal("red");
        rig.Player.IsTriggered(special).Should().BeTrue();
        rig.Release(Godot.Key.X).Tick();

        Tap(rig, Godot.Key.A);
        rig.Press(Godot.Key.Y).Tick();
        events.Should().Equal("red", "blue");
    }

    [Fact]
    public void Markers_AfterTheStart_RunWithTheFirstStep()
    {
        var (rig, _) = Macro(InputSequence.Chain(EventNode.Named("go"), PressNode.Of(Key(Godot.Key.A)), PressNode.Of(Key(Godot.Key.B))));
        using var __ = rig;
        var events = new List<string>();
        rig.Player.SequenceEventRaised += e => events.Add(e.Name);
        rig.Tick().Tick();
        events.Should().BeEmpty("nothing started");
        Tap(rig, Godot.Key.A);
        events.Should().Equal("go");
        Tap(rig, Godot.Key.C);
        events.Should().Equal("go");
    }

    [Fact]
    public void Steps_RefuseStructuredValues()
    {
        var hand = Make.Action("hand", ActionValueKind.Pose3D);
        var onPose = new TriggerNode { Source = StepSource.Action, Action = hand };
        onPose.Triggers.Add(new PressedTrigger());
        onPose.ReadsUnsupportedValue.Should().BeTrue();
        PressNode.Of(hand, ActionStepMoment.InputPressed).ReadsUnsupportedValue.Should().BeFalse("a press step reads actuation, which every kind has");
        new MotionNode { Source = StepSource.Action, Action = hand }.ReadsUnsupportedValue.Should().BeTrue();
        new TriggerNode { Source = StepSource.Action, Action = Make.Action("brake", ActionValueKind.Axis1D) }.ReadsUnsupportedValue.Should().BeFalse();
    }

    private static List<BindingIssue> Check(InputSequence sequence, params ActionBinding[] more)
    {
        var special = Make.Action("special");
        var bindings = new List<ActionBinding> { Make.Bind(special, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence }) };
        bindings.AddRange(more);
        return BindingValidator.Validate(new[] { Make.Context("C", bindings.ToArray()) }).ToList();
    }

    [Fact]
    public void Validator_ReportsMalformedGraphs()
    {
        // Duplicate ids and a dangling link.
        var dup = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), PressNode.Of(Key(Godot.Key.B)));
        dup.Nodes[2].Id = dup.Nodes[1].Id;
        dup.Link(dup.Nodes[1].Id, 999);
        var issues = Check(dup);
        issues.Should().Contain(i => i.Rule == IssueRules.SequenceDuplicateId && i.Severity == IssueSeverity.Error);
        issues.Should().Contain(i => i.Rule == IssueRules.SequenceDanglingLink && i.Severity == IssueSeverity.Error);

        // Markers in a loop.
        var loop = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), EventNode.Named("one"), EventNode.Named("two"));
        loop.Link(loop.Nodes[3].Id, loop.Nodes[2].Id);
        Check(loop).Should().Contain(i => i.Rule == IssueRules.SequenceInstantCycle);

        // Modifier nodes wired in a loop, and one that cannot apply.
        var wires = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)));
        var m1 = wires.Add(new ModifierNode { Modifier = new NegateModifier() });
        var m2 = wires.Add(new ModifierNode { Modifier = new NegateModifier() });
        wires.ValueLinks.Add(SequenceLink.Create(m1.Id, m2.Id));
        wires.ValueLinks.Add(SequenceLink.Create(m2.Id, m1.Id));
        Check(wires).Should().Contain(i => i.Rule == IssueRules.SequenceValueCycle);

        var jump = Make.Action("jump");
        var mismatch = InputSequence.Chain(PressNode.Of(jump));
        var wired = mismatch.Add(new ModifierNode { Modifier = new NegateModifier() });
        mismatch.LinkValue(wired.Id, mismatch.Nodes[1].Id);
        Check(mismatch, Make.Bind(jump, Godot.Key.Space)).Should().Contain(i => i.Rule == IssueRules.SequenceModifierKind, "a step on an action's events runs no modifiers");
        ((ModifierNode)wired).Modifier.Enabled = false;
        Check(mismatch, Make.Bind(jump, Godot.Key.Space)).Should().NotContain(i => i.Rule == IssueRules.SequenceModifierKind, "a disabled modifier never runs");

        // A branch that never reaches the end, and alternatives that wait for the same thing.
        var branches = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), PressNode.Of(Key(Godot.Key.B)));
        var stray = branches.Add(PressNode.Of(Key(Godot.Key.B)));
        branches.Link(branches.Nodes[1].Id, stray.Id);
        var branchIssues = Check(branches);
        branchIssues.Should().Contain(i => i.Rule == IssueRules.SequenceDeadEnd && i.Severity == IssueSeverity.Warning);
        branchIssues.Should().Contain(i => i.Rule == IssueRules.SequenceAmbiguousAlternatives);
        Check(RedOrBlue()).Should().NotContain(i => i.Rule == IssueRules.SequenceAmbiguousAlternatives);

        // A chord pressing one key twice; a sequence with only markers; a structured step.
        var chord = new ChordNode();
        chord.Inputs.Add(Key(Godot.Key.A));
        chord.Inputs.Add(Key(Godot.Key.A));
        Check(InputSequence.Chain(chord)).Should().Contain(i => i.Rule == IssueRules.SequenceChordDuplicate);
        Check(InputSequence.Chain(EventNode.Named("only"))).Should().Contain(i => i.Rule == IssueRules.SequenceNoSteps);
        var hand = Make.Action("hand", ActionValueKind.Pose3D);
        var onPose = new TriggerNode { Source = StepSource.Action, Action = hand };
        onPose.Triggers.Add(new PressedTrigger());
        Check(InputSequence.Chain(onPose), Make.Bind(hand, InputSource.ForVirtual("hand")))
            .Should().Contain(i => i.Rule == IssueRules.SequenceStructuredValue && i.Severity == IssueSeverity.Error);

        // A well-formed graph has none of these.
        var clean = Check(InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), EventNode.Named("hit"), PressNode.Of(Key(Godot.Key.B))));
        clean.Where(i => i.Rule.StartsWith("sequence-")).Should().BeEmpty();
    }

    [Fact]
    public void Validator_ReportsActionEventsThatFireTheirActionAgain()
    {
        var a = Make.Action("a");
        var b = Make.Action("b");
        a.Events.Add(new ActionEventEffect { When = ActionEventMoment.Triggered, Kind = SequenceEventKind.FireAction, Action = b });
        b.Events.Add(new ActionEventEffect { When = ActionEventMoment.Completed, Kind = SequenceEventKind.FireAction, Action = a });
        var fine = Make.Action("fine");
        fine.Events.Add(new ActionEventEffect { When = ActionEventMoment.Raised, Kind = SequenceEventKind.FireAction, Action = fine });
        var issues = BindingValidator.Validate(new[] { Make.Context("C", Make.Bind(a, Godot.Key.A), Make.Bind(b, Godot.Key.B), Make.Bind(fine, Godot.Key.F)) }).ToList();
        issues.Should().Contain(i => i.Rule == IssueRules.ActionEventLoop && i.Action == a && i.Severity == IssueSeverity.Error)
            .Which.Message.Should().Contain("a → b → a");
        issues.Should().NotContain(i => i.Rule == IssueRules.ActionEventLoop && i.Action == fine, "an event raised by a macro step runs once");
        foreach (var rule in new[] { IssueRules.SequenceDuplicateId, IssueRules.SequenceDanglingLink, IssueRules.SequenceInstantCycle, IssueRules.SequenceValueCycle,
                     IssueRules.SequenceStructuredValue, IssueRules.ActionEventLoop, IssueRules.SequenceDeadEnd, IssueRules.SequenceModifierKind,
                     IssueRules.SequenceChordDuplicate, IssueRules.SequenceAmbiguousAlternatives, IssueRules.SequenceNoSteps })
            IssueRules.All.Should().Contain(rule);
    }
}
