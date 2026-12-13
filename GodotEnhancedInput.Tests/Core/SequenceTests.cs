using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// SEQ-1 … SEQ-6: input sequences (macros) — chains, alternatives, waits and windows, chords, stick motions, guards,
/// cancelling, event markers, per-player runs and allocations.
/// </summary>
[Collection("Godot")]
public class SequenceTests
{
    private static InputSource Key(Key key) => InputSource.ForKey(key);

    private static (Rig Rig, EnhancedInputAction Special) Macro(InputSequence sequence, params ActionBinding[] more)
    {
        var special = Make.Action("special");
        var bindings = new List<ActionBinding> { Make.Bind(special, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence }) };
        bindings.AddRange(more);
        var rig = new Rig().Add(Make.Context("C", bindings.ToArray()));
        return (rig, special);
    }

    private static void Stick(Rig rig, float degrees, float radius = 1f)
    {
        float r = Mathf.DegToRad(degrees);
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = Mathf.Cos(r) * radius, Device = 0 });
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftY, AxisValue = Mathf.Sin(r) * radius, Device = 0 });
        rig.Tick();
    }

    private sealed class SilentHaptics : IHapticsOutput
    {
        public void StartJoypad(int device, float weak, float strong, float seconds) { }
        public void StopJoypad(int device) { }
        public void SetJoypadLight(int device, Color color) { }
        public void VibrateHandheld(int milliseconds, float amplitude) { }
    }

    private static void Tap(Rig rig, Key key) => rig.Press(key).Tick().Release(key).Tick();

    [Fact]
    public void Chain_PressEventWaitPress_FiresAtTheEnd()
    {
        var sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), EventNode.Named("play_flares"), WaitNode.For(0.5f),
            new PressNode { Input = Key(Godot.Key.X), MaxSeconds = 0.5f });
        var (rig, special) = Macro(sequence);
        using var _ = rig;
        var events = new List<string>();
        rig.Player.SequenceEventRaised += e => events.Add(e.Name);

        rig.Tick();
        rig.Player.GetPhase(special).Should().Be(TriggerPhase.Idle);
        Tap(rig, Godot.Key.A);
        events.Should().Equal("play_flares");
        rig.Player.GetPhase(special).Should().Be(TriggerPhase.Ongoing, "partway");
        Tap(rig, Godot.Key.X);
        rig.Player.WasTriggered(special).Should().BeFalse("X during the wait does not count");
        rig.TickFor(0.5);
        rig.Press(Godot.Key.X).Tick();
        rig.Player.IsTriggered(special).Should().BeTrue();
        rig.Release(Godot.Key.X).Tick();
        rig.Player.GetPhase(special).Should().Be(TriggerPhase.Idle, "it starts over");
    }

    [Fact]
    public void Window_TooLate_StartsOver()
    {
        var sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), new PressNode { Input = Key(Godot.Key.B), MaxSeconds = 0.3f });
        var (rig, special) = Macro(sequence);
        using var _ = rig;
        Tap(rig, Godot.Key.A);
        rig.TickFor(0.5);
        rig.Player.GetPhase(special).Should().Be(TriggerPhase.Idle, "B came too late: the run broke");
        rig.Press(Godot.Key.B).Tick();
        rig.Player.IsTriggered(special).Should().BeFalse();
        rig.Release(Godot.Key.B).Tick();
        Tap(rig, Godot.Key.A);
        rig.Press(Godot.Key.B).Tick();
        rig.Player.IsTriggered(special).Should().BeTrue("in time");
    }

    [Fact]
    public void Window_TooEarly_DoesNotCount()
    {
        var sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), new PressNode { Input = Key(Godot.Key.B), MinSeconds = 0.3f, MaxSeconds = 1f });
        var (rig, special) = Macro(sequence);
        using var _ = rig;
        Tap(rig, Godot.Key.A);
        rig.Press(Godot.Key.B).Tick();
        rig.Player.IsTriggered(special).Should().BeFalse("before the window opens");
        rig.Release(Godot.Key.B).TickFor(0.3);
        rig.Press(Godot.Key.B).Tick();
        rig.Player.IsTriggered(special).Should().BeTrue();
    }

    [Fact]
    public void Alternatives_ButtonOrStickRotation()
    {
        var sequence = new InputSequence();
        var start = sequence.Add(new StartNode());
        var a = sequence.Add(PressNode.Of(Key(Godot.Key.A)));
        var x = sequence.Add(PressNode.Of(Key(Godot.Key.X)));
        var turn = sequence.Add(MotionNode.Rotate(InputSource.ForJoyStick(JoyStickSide.Left), 270, TurnSense.CounterClockwise));
        var end = sequence.Add(new EndNode());
        sequence.Link(start.Id, a.Id);
        sequence.Link(a.Id, x.Id);
        sequence.Link(a.Id, turn.Id);
        sequence.Link(x.Id, end.Id);
        sequence.Link(turn.Id, end.Id);
        var (rig, special) = Macro(sequence);
        using var _ = rig;

        Tap(rig, Godot.Key.A);
        rig.Press(Godot.Key.X).Tick();
        rig.Player.IsTriggered(special).Should().BeTrue("the button branch");
        rig.Release(Godot.Key.X).Tick();

        Tap(rig, Godot.Key.A);
        bool fired = false;
        for (int degrees = 0; degrees >= -300; degrees -= 30) { Stick(rig, degrees); fired |= rig.Player.WasTriggered(special); }
        fired.Should().BeTrue("the rotation branch: counter-clockwise on screen");
    }

    [Fact]
    public void Rotation_TheOtherWay_DoesNotCount_AndLettingGoStartsOver()
    {
        var sequence = InputSequence.Chain(MotionNode.Rotate(InputSource.ForJoyStick(JoyStickSide.Left), 270, TurnSense.CounterClockwise));
        var (rig, special) = Macro(sequence);
        using var _ = rig;
        bool fired = false;
        for (int degrees = 0; degrees <= 360; degrees += 30) { Stick(rig, degrees); fired |= rig.Player.WasTriggered(special); }
        fired.Should().BeFalse("clockwise");
        for (int degrees = 0; degrees >= -180; degrees -= 30) Stick(rig, degrees);
        Stick(rig, 0, radius: 0f);
        for (int degrees = -180; degrees >= -270; degrees -= 30) { Stick(rig, degrees); fired |= rig.Player.WasTriggered(special); }
        fired.Should().BeFalse("letting go in the middle started the turn over");
    }

    [Fact]
    public void QuarterCircle_EndsInItsDirection()
    {
        var stick = InputSource.ForJoyStick(JoyStickSide.Left);
        var sequence = InputSequence.Chain(MotionNode.Of(stick, MotionKind.QuarterCircle, Vector2.Right, TurnSense.CounterClockwise), PressNode.Of(Key(Godot.Key.P)));
        var (rig, special) = Macro(sequence);
        using var _ = rig;
        Stick(rig, 90);   // down
        Stick(rig, 45);   // down-right
        Stick(rig, 0);    // right
        rig.Press(Godot.Key.P).Tick();
        rig.Player.IsTriggered(special).Should().BeTrue("down, down-right, right, punch");
        MotionNode.DirectionName(new Vector2(0, -1)).Should().Be("up");
    }

    [Fact]
    public void Chord_WithinItsWindow_InEitherOrder()
    {
        var sequence = InputSequence.Chain(new ChordNode { Inputs = new() { Key(Godot.Key.Q), Key(Godot.Key.E) }, WindowSeconds = 0.1f });
        var (rig, special) = Macro(sequence);
        using var _ = rig;
        rig.Press(Godot.Key.E).Tick().Press(Godot.Key.Q).Tick();
        rig.Player.IsTriggered(special).Should().BeTrue();
        rig.Release(Godot.Key.E).Release(Godot.Key.Q).Tick();

        rig.Press(Godot.Key.Q).TickFor(0.25).Press(Godot.Key.E).Tick();
        rig.Player.IsTriggered(special).Should().BeFalse("too far apart");
        rig.Release(Godot.Key.Q).Tick().Press(Godot.Key.Q).Tick();
        rig.Player.IsTriggered(special).Should().BeTrue("Q again, with E still held");
    }

    [Fact]
    public void Charge_AndFlick()
    {
        var stick = InputSource.ForJoyStick(JoyStickSide.Left);
        var (rig, special) = Macro(InputSequence.Chain(new MotionNode { Input = stick, Kind = MotionKind.Charge, Direction = Vector2.Left, ChargeSeconds = 0.5f }));
        using (rig)
        {
            Stick(rig, 180);
            bool early = false, fired = false;
            for (int i = 0; i < 18; i++) { rig.Tick(); early |= rig.Player.WasTriggered(special); }
            for (int i = 0; i < 18; i++) { rig.Tick(); fired |= rig.Player.WasTriggered(special); }
            early.Should().BeFalse("not held long enough yet");
            fired.Should().BeTrue("held left long enough");
        }

        var (flickRig, flick) = Macro(InputSequence.Chain(new MotionNode { Input = stick, Kind = MotionKind.Flick }));
        using (flickRig)
        {
            Stick(flickRig, 0, radius: 0f);
            Stick(flickRig, 0, radius: 1f);
            flickRig.Player.IsTriggered(flick).Should().BeTrue();
        }
    }

    [Fact]
    public void Only_AndCancelWhen()
    {
        var precise = new SettingCondition { Setting = "precision" };
        var sequence = InputSequence.Chain(new PressNode { Input = Key(Godot.Key.A), Only = precise }, PressNode.Of(Key(Godot.Key.B)));
        sequence.CancelWhen = new SettingCondition { Setting = "hit" };
        var (rig, special) = Macro(sequence);
        using var _ = rig;

        Tap(rig, Godot.Key.A);
        rig.Player.GetPhase(special).Should().Be(TriggerPhase.Idle, "A only counts in precision mode");
        rig.Player.Profile.SetFlag("precision", true);
        Tap(rig, Godot.Key.A);
        rig.Player.GetPhase(special).Should().Be(TriggerPhase.Ongoing);
        rig.Player.Profile.SetFlag("hit", true);
        rig.Tick();
        rig.Player.GetPhase(special).Should().Be(TriggerPhase.Idle, "hit: it starts over");
        rig.Player.Profile.SetFlag("hit", false);
        rig.Press(Godot.Key.B).Tick();
        rig.Player.IsTriggered(special).Should().BeFalse("the run was cancelled before B");
    }

    [Fact]
    public void Markers_FireAnActionAndPlayHaptics()
    {
        var other = Make.Action("other");
        var sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)),
            new EventNode { Kind = SequenceEventKind.FireAction, Action = other },
            new EventNode { Kind = SequenceEventKind.Haptic, Haptic = HapticEffect.Bump() },
            PressNode.Of(Key(Godot.Key.B)));
        var (rig, _) = Macro(sequence, Make.Bind(other, Key(Godot.Key.O)));
        using var __ = rig;
        rig.Player.HapticsOutput = new SilentHaptics();
        rig.Press(Godot.Key.A).Tick();
        rig.Player.PlayingHaptics.Should().NotBeEmpty("the haptic marker");
        rig.Tick();
        rig.Player.WasTriggered(other).Should().BeTrue("the fire-action marker, seen on the next frame");
    }

    [Fact]
    public void Steps_ByAction_AndEachPlayerHasItsOwnRun()
    {
        var jump = Make.Action("jump");
        var sequence = InputSequence.Chain(PressNode.Of(jump), PressNode.Of(jump));
        var special = Make.Action("special");
        var context = Make.Context("C", Make.Bind(special, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence }),
            Make.Bind(jump, Godot.Key.Space, new PressedTrigger()));
        using var one = new Rig().Add(context);
        using var two = new Rig().Add(context);
        Tap(one, Godot.Key.Space);
        Tap(two, Godot.Key.Space);
        one.Press(Godot.Key.Space).Tick();
        one.Player.IsTriggered(special).Should().BeTrue("double jump, by action");
        two.Player.GetPhase(special).Should().Be(TriggerPhase.Ongoing, "the other player is still partway");
    }

    [Fact]
    public void Ticks_AllocateNothing()
    {
        var sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), new ChordNode { Inputs = new() { Key(Godot.Key.Q), Key(Godot.Key.E) } },
            MotionNode.Rotate(InputSource.ForJoyStick(JoyStickSide.Left), 360, TurnSense.Clockwise));
        var (rig, special) = Macro(sequence);
        using var _ = rig;
        Tap(rig, Godot.Key.A);
        rig.Tick(30);
        rig.Player.GetPhase(special).Should().Be(TriggerPhase.Ongoing);
        long before = GC.GetAllocatedBytesForCurrentThread();
        rig.Tick(200);
        long perTick = (GC.GetAllocatedBytesForCurrentThread() - before) / 200;
        perTick.Should().BeLessThan(64);
    }

    [Fact]
    public void Graph_HelpersAndSummaries()
    {
        var sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), WaitNode.For(3), EventNode.Named("play_flares"));
        sequence.Nodes.Should().HaveCount(5);
        sequence.Start.Should().NotBeNull();
        sequence.NextIds(sequence.Start.Id).Should().ContainSingle();
        sequence.Nodes[1].Describe().Should().Be("Press key:a");
        sequence.Nodes[2].Describe().Should().Be("Wait 3 s");
        sequence.Nodes[3].Describe().Should().Be("⚡ play_flares");
        sequence.Nodes[1].GraphPosition.X.Should().BeLessThan(sequence.Nodes[2].GraphPosition.X, "laid out left to right");
        new SequenceTrigger().ReadsOtherActions.Should().BeTrue();
    }

    [Fact]
    public void AMacroOfActions_StepsInTime_AndItsCancelActionBreaksIt()
    {
        var a = Make.Action("a");
        var b = Make.Action("b");
        var stop = Make.Action("stop");
        var macro = Make.Macro(new[] { Make.Step(a), Make.Step(b, within: 0.3f) }, cancel: new[] { stop });

        var special = Make.Action("special");
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(special, InputSource.Nothing(), macro),
            Make.Bind(a, Godot.Key.J, new PressedTrigger()), Make.Bind(b, Godot.Key.K, new PressedTrigger()), Make.Bind(stop, Godot.Key.L, new PressedTrigger())));
        rig.Tick();
        Tap(rig, Godot.Key.J);
        rig.Press(Godot.Key.K).Tick();
        rig.Player.IsTriggered(special).Should().BeTrue();
        rig.Release(Godot.Key.K).Tick();
        Tap(rig, Godot.Key.J);
        Tap(rig, Godot.Key.L);
        rig.Press(Godot.Key.K).Tick();
        rig.Player.IsTriggered(special).Should().BeFalse("the cancel action broke it");
    }

    [Fact]
    public void FromRecording_WindowsAroundTheGaps()
    {
        var stick = InputSource.ForJoyStick(JoyStickSide.Left);
        var sequence = SequenceBuilder.FromRecording(new[]
        {
            new RecordedPress(Key(Godot.Key.A), 0),
            new RecordedPress(Key(Godot.Key.X), 1.0),
            new RecordedPress(stick, 1.2, Vector2.Left),
        });
        var steps = sequence.Nodes.Where(n => !n.IsInstant).ToList();
        steps.Should().HaveCount(3);
        steps[0].Should().BeOfType<PressNode>();
        steps[1].MinSeconds.Should().BeApproximately(0.5f, 1e-4f);
        steps[1].MaxSeconds.Should().BeApproximately(1.65f, 1e-4f);
        steps[2].Should().BeOfType<MotionNode>().Which.Kind.Should().Be(MotionKind.Direction);
    }

    [Fact]
    public void Validator_ChecksSequences()
    {
        var broken = new InputSequence();
        var start = broken.Add(new StartNode());
        var press = broken.Add(new PressNode());
        var marker = broken.Add(new EventNode { EventName = new StringName() });
        var lonely = broken.Add(new WaitNode());
        var swapped = broken.Add(new PressNode { Input = Key(Godot.Key.Q), MinSeconds = 2, MaxSeconds = 1 });
        broken.Link(start.Id, press.Id);
        broken.Link(press.Id, marker.Id);
        broken.Link(marker.Id, swapped.Id);
        var special = Make.Action("special");
        var context = Make.Context("C",
            Make.Bind(special, InputSource.Nothing(), new SequenceTrigger { Sequence = broken }),
            Make.Bind(special, Godot.Key.F1, new SequenceTrigger()));
        var issues = BindingValidator.Validate(new[] { context }).Select(i => i.Rule).ToList();
        issues.Should().Contain(new[]
        {
            IssueRules.SequenceMissingInput, IssueRules.SequenceEmptyEvent, IssueRules.SequenceUnreachableNode,
            IssueRules.SequenceWindowSwapped, IssueRules.SequenceNoEnd, IssueRules.MissingSequence,
        });

        var fine = Make.Context("D", Make.Bind(special, InputSource.Nothing(), new SequenceTrigger { Sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A))) }));
        BindingValidator.Validate(new[] { fine }).Where(i => i.Rule.StartsWith("sequence") || i.Rule == IssueRules.MissingSequence).Should().BeEmpty();
    }

    [Fact]
    public void TriggerSteps_HoldAndDoubleTap()
    {
        var sequence = InputSequence.Chain(
            TriggerNode.Of(Key(Godot.Key.A), new HoldTrigger { HoldSeconds = 0.3f, OneShot = true }),
            TriggerNode.Of(Key(Godot.Key.X), new TapTrigger { Taps = 2 }));
        var (rig, special) = Macro(sequence);
        using var _ = rig;
        rig.Press(Godot.Key.A).Tick();
        rig.Player.GetPhase(special).Should().Be(TriggerPhase.Idle, "not held long enough yet");
        rig.TickFor(0.35);
        rig.Player.GetPhase(special).Should().Be(TriggerPhase.Ongoing, "held: the hold step is done");
        rig.Release(Godot.Key.A).Tick();
        Tap(rig, Godot.Key.X);
        rig.Player.GetPhase(special).Should().Be(TriggerPhase.Ongoing, "one tap of two");
        bool fired = false;
        rig.Press(Godot.Key.X).Tick(); fired |= rig.Player.WasTriggered(special);
        rig.Release(Godot.Key.X).Tick(); fired |= rig.Player.WasTriggered(special);
        fired.Should().BeTrue("the double tap completes on its second release");
    }

    [Fact]
    public void TriggerStep_IgnoresAPressAlreadyHeld()
    {
        var sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), TriggerNode.Of(Key(Godot.Key.A), new PressedTrigger()));
        var (rig, special) = Macro(sequence);
        using var _ = rig;
        rig.Press(Godot.Key.A).Tick(5);
        rig.Player.GetPhase(special).Should().Be(TriggerPhase.Ongoing, "A is still the first press");
        rig.Release(Godot.Key.A).Tick().Press(Godot.Key.A).Tick();
        rig.Player.IsTriggered(special).Should().BeTrue("a second, fresh press");
    }

    [Fact]
    public void ModifierWires_ChangeWhatTheStepReads()
    {
        // The stick turns clockwise; an inverted Y makes the step see it counter-clockwise.
        var stick = InputSource.ForJoyStick(JoyStickSide.Left);
        var sequence = new InputSequence();
        var start = sequence.Add(new StartNode());
        var turn = sequence.Add(MotionNode.Rotate(stick, 270, TurnSense.CounterClockwise));
        var invert = sequence.Add(ModifierNode.Of(new NegateModifier { X = false, Y = true, Z = false, W = false }));
        var scale = sequence.Add(ModifierNode.Of(new ScaleModifier { Scale = new Vector3(2, 2, 2) }));
        var end = sequence.Add(new EndNode());
        sequence.Link(start.Id, turn.Id);
        sequence.Link(turn.Id, end.Id);
        sequence.LinkValue(scale.Id, invert.Id);
        sequence.LinkValue(invert.Id, turn.Id);
        sequence.ModifiersOf(turn.Id).Should().Equal(scale, invert);
        var (rig, special) = Macro(sequence);
        using var _ = rig;
        bool fired = false;
        for (int degrees = 0; degrees <= 300; degrees += 30) { Stick(rig, degrees, radius: 0.4f); fired |= rig.Player.WasTriggered(special); }
        fired.Should().BeTrue("clockwise on the stick, counter-clockwise after Invert Y; the scale lifts 0.4 past the 0.5 radius");
        sequence.LayOut();
        invert.GraphPosition.Y.Should().BeGreaterThan(turn.GraphPosition.Y, "modifier nodes sit under their step");
    }

    [Fact]
    public void Validator_ChecksTriggerStepsAndModifierNodes()
    {
        var sequence = InputSequence.Chain(new TriggerNode { Input = Key(Godot.Key.A) });
        var loose = sequence.Add(ModifierNode.Of(new ScaleModifier()));
        var special = Make.Action("special");
        var context = Make.Context("C", Make.Bind(special, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence }));
        var issues = BindingValidator.Validate(new[] { context }).ToList();
        issues.Should().Contain(i => i.Rule == IssueRules.SequenceMissingInput && i.Message.Contains("trigger step"));
        issues.Should().Contain(i => i.Rule == IssueRules.SequenceUnreachableNode && i.Message.Contains("not wired"));
        issues.Should().NotContain(i => i.Rule == IssueRules.SequenceUnreachableNode && i.Message.Contains("Nothing leads"), "a modifier node is not a step");
        loose.IsStep.Should().BeFalse();
    }

    // A disabled trigger is not there (InputTrigger.Enabled): a step left with only disabled triggers has none, and a
    // binding whose only macro trigger is disabled has no input that fires it.
    [Fact]
    public void Validator_TreatsDisabledTriggersAsAbsent()
    {
        var step = TriggerNode.Of(Key(Godot.Key.A), new PressedTrigger { Enabled = false });
        var sequence = InputSequence.Chain(step);
        var special = Make.Action("special");
        var macro = new SequenceTrigger { Sequence = sequence };
        var context = Make.Context("C", Make.Bind(special, InputSource.Nothing(), macro));
        var issues = BindingValidator.Validate(new[] { context }).ToList();
        issues.Should().Contain(i => i.Rule == IssueRules.SequenceMissingInput && i.Message.Contains("no enabled trigger"));
        issues.Should().NotContain(i => i.Rule == IssueRules.NoInput, "the enabled macro fires the binding");

        macro.Enabled = false;
        BindingValidator.Validate(new[] { context }).Should().Contain(i => i.Rule == IssueRules.NoInput, "a disabled macro fires nothing");
    }

    [Fact]
    public void TriggerStep_WithOnlyDisabledTriggers_IsNeverDone()
    {
        var step = TriggerNode.Of(Key(Godot.Key.A), new DownTrigger { Enabled = false });
        var action = Make.Action("special");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(action, InputSource.Nothing(), new SequenceTrigger { Sequence = InputSequence.Chain(step) })));
        rig.Press(Godot.Key.A).Tick(3);
        rig.Player.WasTriggered(action).Should().BeFalse("an all-disabled step is not an empty set that fires on its value");
        ((DownTrigger)step.Triggers[0]).Enabled = true;
        rig.Release(Godot.Key.A).Tick().Press(Godot.Key.A).Tick();
        rig.Player.WasTriggered(action).Should().BeTrue();
    }

    [Fact]
    public void Stages_ReadAndWriteALayeredSequence()
    {
        var sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), WaitNode.For(1));
        var stages = SequenceStages.Of(sequence);
        stages.Should().HaveCount(2);
        stages[0].Single().Should().BeOfType<PressNode>();

        // An alternative in the second stage, a new third stage.
        stages[1].Add(PressNode.Of(Key(Godot.Key.X)));
        stages.Add(new List<SequenceNode> { EventNode.Named("flares") });
        var (nodes, links) = SequenceStages.Write(sequence, stages);
        sequence.Nodes = nodes;
        sequence.Links = links;
        var again = SequenceStages.Of(sequence);
        again.Should().HaveCount(3);
        again[1].Should().HaveCount(2, "the wait or X");
        nodes.Select(n => n.Id).Should().OnlyHaveUniqueItems();

        // Not layered: a step skipped by a link straight to the end.
        sequence.Link(stages[0][0].Id, sequence.Nodes.OfType<EndNode>().Single().Id);
        SequenceStages.Of(sequence).Should().BeNull();
        SequenceStages.Of(InputSequence.Chain()).Should().BeEmpty("start straight to end: no stages");
    }

    [Fact]
    public void TriggerStep_CombinesItsTriggers_AndEventsSetVariables()
    {
        var blocked = new ConditionTrigger { Mode = ConditionTriggerMode.Block, Condition = new SettingCondition { Setting = "stunned" } };
        var sequence = InputSequence.Chain(
            TriggerNode.Of(Key(Godot.Key.A), new PressedTrigger(), blocked),
            new EventNode { Kind = SequenceEventKind.SetVariable, Variable = "combo_ready", Value = 1 });
        var (rig, special) = Macro(sequence);
        using var _ = rig;
        rig.Player.Profile.SetFlag("stunned", true);
        Tap(rig, Godot.Key.A);
        rig.Player.GetFlag("combo_ready").Should().BeFalse("the blocker held");
        rig.Player.Profile.SetFlag("stunned", false);
        rig.Press(Godot.Key.A).Tick();
        rig.Player.IsTriggered(special).Should().BeTrue();
        rig.Player.GetFlag("combo_ready").Should().BeTrue("the marker set the variable");
        ((TriggerNode)sequence.Nodes[1]).Describe().Should().Be("Pressed + Condition key:a");
        BindingEditing.ShortName(typeof(PressNode)).Should().Be("Press");
    }

    [Fact]
    public void ActionEvents_RunAtMoments_AndMacroStepsRaiseThemByName()
    {
        var sequence = InputSequence.Chain(PressNode.Of(Key(Godot.Key.A)), EventNode.Named("move_left"),
            new PressNode { Input = Key(Godot.Key.B), MaxSeconds = 0.3f });
        var (rig, special) = Macro(sequence);
        using var _ = rig;
        special.Events.Add(new ActionEventEffect { Name = new StringName("move_left"), Kind = SequenceEventKind.SetVariable, Variable = "leaning", Value = 1 });
        special.Events.Add(ActionEventEffect.Named("failed", ActionEventMoment.MacroFailed));
        special.Events.Add(ActionEventEffect.Named("done", ActionEventMoment.MacroDone));
        special.Events.Add(ActionEventEffect.Named("started", ActionEventMoment.Started));
        var seen = new List<(string Name, ActionEventMoment Moment, SequenceBreak Reason)>();
        rig.Player.SequenceEventRaised += e => seen.Add((e.Name, e.Moment, e.Reason));

        Tap(rig, Godot.Key.A);
        rig.Player.GetFlag("leaning").Should().BeTrue("the step named the action's event, which sets the variable");
        rig.TickFor(0.5);
        seen.Should().Contain(("failed", ActionEventMoment.MacroFailed, SequenceBreak.TimedOut), "B came too late");

        Tap(rig, Godot.Key.A);
        rig.Press(Godot.Key.B).Tick();
        seen.Should().Contain(("done", ActionEventMoment.MacroDone, SequenceBreak.None));
        seen.Should().Contain(("started", ActionEventMoment.Started, SequenceBreak.None), "the action's own moment");
        special.Events[1].Describe().Should().Be("macro failed · event");
    }

    [Fact]
    public void LayOut_PlacesNodesWithoutOverlap_ModifierChainsUnderTheSteps()
    {
        var sequence = new InputSequence();
        var start = sequence.Add(new StartNode());
        var chord = sequence.Add(new TriggerNode { Input = Key(Godot.Key.C) });
        var press = sequence.Add(new TriggerNode { Input = Key(Godot.Key.F) });
        var hold = sequence.Add(new TriggerNode { Input = Key(Godot.Key.Y) });
        var cooldown = sequence.Add(new TriggerNode { Input = Key(Godot.Key.G) });
        var end = sequence.Add(new EndNode());
        sequence.Link(start.Id, chord.Id);
        sequence.Link(chord.Id, press.Id);
        sequence.Link(press.Id, hold.Id);
        sequence.Link(chord.Id, cooldown.Id);
        sequence.Link(cooldown.Id, hold.Id);
        sequence.Link(hold.Id, end.Id);
        var hysteresis = sequence.Add(ModifierNode.Of(new ScaleModifier()));
        var quantize = sequence.Add(ModifierNode.Of(new NegateModifier()));
        var swizzle = sequence.Add(ModifierNode.Of(new ScaleModifier()));
        var loose = sequence.Add(ModifierNode.Of(new NegateModifier()));
        sequence.LinkValue(hysteresis.Id, quantize.Id);
        sequence.LinkValue(quantize.Id, press.Id);
        sequence.LinkValue(swizzle.Id, hold.Id);

        // Sizes as drawn: a wide step, the others as the estimate.
        Vector2 SizeOf(SequenceNode node) => node == press ? new Vector2(320, 120) : Vector2.Zero;
        Rect2 Box(SequenceNode node) { var size = SizeOf(node); return new Rect2(node.GraphPosition, size == Vector2.Zero ? new Vector2(220, 90) : size); }
        sequence.LayOut(SizeOf);

        var nodes = sequence.Nodes.Where(n => n != null).ToList();
        for (int a = 0; a < nodes.Count; a++)
            for (int b = a + 1; b < nodes.Count; b++)
                Box(nodes[a]).Intersects(Box(nodes[b])).Should().BeFalse($"{nodes[a].Describe()} and {nodes[b].Describe()} must not overlap");
        chord.GraphPosition.X.Should().BeGreaterThan(start.GraphPosition.X);
        press.GraphPosition.X.Should().Be(cooldown.GraphPosition.X, "both follow the chord");
        hold.GraphPosition.X.Should().BeGreaterThanOrEqualTo(press.GraphPosition.X + 320, "a column is as wide as its widest step");
        float stepsBottom = new SequenceNode[] { start, chord, press, hold, cooldown, end }.Max(n => Box(n).End.Y);
        foreach (var modifier in new SequenceNode[] { hysteresis, quantize, swizzle, loose })
            modifier.GraphPosition.Y.Should().BeGreaterThan(stepsBottom, "modifiers sit under the steps");
        quantize.GraphPosition.X.Should().BeGreaterThan(hysteresis.GraphPosition.X, "a chain runs left to right, in its order");
        Box(quantize).End.X.Should().BeLessThanOrEqualTo(press.GraphPosition.X, "and ends left of the step it feeds");
    }
}
