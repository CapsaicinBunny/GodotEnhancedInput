using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// A numeric binding whose stages nest deeper than <c>ReentryGuard.MaxDepth</c> or enter more than
/// <c>ReentryGuard.MaxEntries</c> stages, cut as a structured one is (owner decision on the Step 6 closure card, option
/// A): it gives nothing (no value, no input edge, no phase from the part of its graph that ran); what that part changed
/// in its memories is dropped; input it gave is taken away, never let go: a held action ends Canceled with
/// <see cref="InputEndReason.BindingChanged"/> unless another binding still gives it input; an action at rest gets no
/// event; and input held through the cut counts as held all along when the graph is mended. The graphs are cut at run
/// time by editing a nested group in place (nested group lists keep explicit refresh).
/// </summary>
[Collection("Godot")]
public sealed class NumericNestingCutTests
{
    private static TriggerGroup Nested(int depth)
    {
        var group = new TriggerGroup();
        group.Triggers.Add(new DownTrigger());
        for (int i = 1; i < depth; i++)
        {
            var outer = new TriggerGroup();
            outer.Triggers.Add(group);
            group = outer;
        }
        return group;
    }

    private static TriggerGroup Diamond(int depth)
    {
        var group = new TriggerGroup();
        group.Triggers.Add(new DownTrigger());
        for (int i = 1; i < depth; i++)
        {
            var outer = new TriggerGroup();
            outer.Triggers.Add(group);
            outer.Triggers.Add(group);
            group = outer;
        }
        return group;
    }

    private static TriggerGroup Tree(int depth, int fan)
    {
        var group = new TriggerGroup { Mode = TriggerGroupMode.Any };
        if (depth == 0) group.Triggers.Add(new DownTrigger());
        else for (int i = 0; i < fan; i++) group.Triggers.Add(Tree(depth - 1, fan));
        return group;
    }

    // Too deep (groups 70 deep) or past the work budget (a diamond of 15 levels, 32,767 groups).
    private static TriggerGroup TooMuchFor(bool budget) => budget ? Diamond(15) : Nested(70);

    // A group that triggers as its first trigger does (a Down trigger by default), with a required inner group beside it
    // that holds while the input is down. Cut() puts a graph too deep in the inner group, Mend() takes it out again.
    private sealed class Holder
    {
        public readonly TriggerGroup Group = new() { Mode = TriggerGroupMode.Any };
        private readonly TriggerGroup _inner = new() { Mode = TriggerGroupMode.Any, GroupRole = TriggerRole.Implicit };

        public Holder(InputTrigger first = null)
        {
            _inner.Triggers.Add(new DownTrigger());
            Group.Triggers.Add(first ?? new DownTrigger());
            Group.Triggers.Add(_inner);
        }

        public void Cut(TriggerGroup deep) => _inner.Triggers.Add(deep);
        public void Mend() => _inner.Triggers.RemoveAt(_inner.Triggers.Count - 1);
    }

    private static List<string> Watch(Rig rig, EnhancedInputAction action)
    {
        var events = new List<string>();
        rig.Player.Bind(action, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled,
            e => events.Add(e.Event == ActionEvents.Started ? "Started" : $"{e.Event} {e.EndReason}"));
        return events;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABindingCutPartWay_GivesNothing_NotEvenAnInputEdge(bool budget)
    {
        // A Down trigger beside the cut graph would trigger it, and its modifiers ran: neither is a result.
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space, new DownTrigger(), TooMuchFor(budget))));
        rig.Press(Key.Space).Tick();
        Assert.False(rig.Player.IsTriggered(jump));
        Assert.False(rig.Player.WasPressed(jump), "the binding gave nothing, so nothing was pressed");
        Assert.Equal(0f, rig.Player.GetValue(jump).Raw.X);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHeldActionCut_IsCanceledAsBindingChanged_NotReleased_AndComesBackHeldAllAlong(bool budget)
    {
        var jump = Make.Action("jump");
        var holder = new Holder();
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space, holder.Group)));
        var events = Watch(rig, jump);
        rig.Press(Key.Space).Tick(2);
        Assert.True(rig.Player.IsTriggered(jump));
        events.Clear();

        holder.Cut(TooMuchFor(budget));
        rig.Tick();
        Assert.Equal(new[] { "Canceled BindingChanged" }, events);
        Assert.Equal(InputEndReason.BindingChanged, rig.Player.GetState(jump).InputCut);
        Assert.False(rig.Player.WasReleased(jump), "taken away, not let go");
        events.Clear();
        rig.Tick(2);
        Assert.Empty(events);

        holder.Mend();
        rig.Tick();
        Assert.Equal(new[] { "Started" }, events);
        Assert.True(rig.Player.IsTriggered(jump));
        Assert.False(rig.Player.WasPressed(jump), "held all along: mending the graph is not a press");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void APressTriggerHeldThroughTheCut_DoesNotFireWhenTheGraphIsMended(bool budget, bool actionsOwn)
    {
        var jump = Make.Action("jump");
        var holder = new Holder(new PressedTrigger());
        var binding = actionsOwn ? Make.Bind(jump, Key.Space) : Make.Bind(jump, Key.Space, holder.Group);
        if (actionsOwn) jump.Triggers.Add(holder.Group);
        using var rig = new Rig().Add(Make.Context("game", binding));
        var events = Watch(rig, jump);
        rig.Press(Key.Space).Tick();
        Assert.True(rig.Player.IsTriggered(jump));
        rig.Tick();
        holder.Cut(TooMuchFor(budget));
        rig.Tick(2);
        holder.Mend();
        events.Clear();
        rig.Tick(2);
        Assert.False(rig.Player.IsTriggered(jump), "Space was held through the cut: no new press");
        Assert.False(rig.Player.WasPressed(jump));
        Assert.DoesNotContain("Started", events);

        rig.Release(Key.Space).Tick();
        rig.Press(Key.Space).Tick();
        Assert.True(rig.Player.IsTriggered(jump), "a real press after the mend fires");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnotherBindingStillHeld_KeepsTheActionGoing_WithoutAnEvent(bool budget)
    {
        var jump = Make.Action("jump");
        var holder = new Holder();
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space, holder.Group), Make.Bind(jump, Key.Enter)));
        var events = Watch(rig, jump);
        rig.Press(Key.Space).Press(Key.Enter).Tick(2);
        events.Clear();
        holder.Cut(TooMuchFor(budget));
        rig.Tick(2);
        Assert.Empty(events);
        Assert.True(rig.Player.IsTriggered(jump));
        Assert.Null(rig.Player.GetState(jump).InputCut);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACutOfABindingNotGivingInput_DoesNotCancelAnotherBindingsOngoingHold(bool budget)
    {
        // Enter's hold is under way (the action ongoing, nothing firing yet); Space is not held when its binding is cut.
        var jump = Make.Action("jump");
        var holder = new Holder();
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space, holder.Group), Make.Bind(jump, Key.Enter, new HoldTrigger { HoldSeconds = 0.5f })));
        var events = Watch(rig, jump);
        rig.Press(Key.Enter).TickFor(0.1);
        Assert.Equal(TriggerPhase.Ongoing, rig.Player.GetPhase(jump));
        events.Clear();
        holder.Cut(TooMuchFor(budget));
        rig.Tick();
        Assert.Empty(events);
        Assert.Equal(TriggerPhase.Ongoing, rig.Player.GetPhase(jump));
        Assert.Null(rig.Player.GetState(jump).InputCut);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TriggersAfterACutModifierChain_AreNotRun_SoNoProjectCodeSeesAPartMadeValue(bool actionsOwn)
    {
        var steer = Make.Action("steer", ActionValueKind.Axis1D);
        var binding = Make.Bind(steer, Key.D);
        var branch = new BranchModifier();
        branch.Then.Add(new NegateModifier());
        branch.Else.Add(new NegateModifier());
        for (int i = 1; i < 70; i++)   // a Switch runs one of its chains: 70 deep either way
        {
            var outer = new BranchModifier();
            outer.Then.Add(branch);
            outer.Else.Add(branch);
            branch = outer;
        }
        int seen = 0;
        var rule = new CodeTrigger { Rule = _ => { seen++; return TriggerPhase.Triggered; } };
        if (actionsOwn)
        {
            steer.Modifiers.Add(branch);
            steer.Triggers.Add(rule);
        }
        else
        {
            binding.Modifiers.Add(branch);
            binding.Triggers.Add(rule);
        }
        using var rig = new Rig().Add(Make.Context("game", binding));
        rig.Press(Key.D).Tick(2);
        Assert.Equal(0, seen);
        Assert.False(rig.Player.IsTriggered(steer));
        Assert.Equal(0f, rig.Player.GetValue(steer).Raw.X);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACutOfAnActionAtRest_GivesNoEvents(bool budget)
    {
        var jump = Make.Action("jump");
        var holder = new Holder();
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space, holder.Group)));
        var events = Watch(rig, jump);
        rig.Tick();
        holder.Cut(TooMuchFor(budget));
        rig.Tick(2);
        Assert.Empty(events);
        Assert.Null(rig.Player.GetState(jump).InputCut);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACutOfAnIdleActionWhoseKeyIsHeld_IsNoCancellation(bool budget)
    {
        // Space is held but its Pressed trigger fired at the press and is idle since: the action is at rest.
        var jump = Make.Action("jump");
        var holder = new Holder(new PressedTrigger());
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space, holder.Group)));
        var events = Watch(rig, jump);
        rig.Press(Key.Space).Tick(3);
        Assert.Equal(TriggerPhase.Idle, rig.Player.GetPhase(jump));
        events.Clear();
        holder.Cut(TooMuchFor(budget));
        rig.Tick();
        Assert.Empty(events);
        Assert.Null(rig.Player.GetState(jump).InputCut);
    }

    private sealed class Seen { public int Count; }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AProjectTriggersStateFromTheCutEvaluation_IsDropped(bool budget, bool actionsOwn)
    {
        var counts = new List<int>();
        var counter = new CodeTrigger { Rule = c => { counts.Add(++c.Memory.GetCustom<Seen>().Count); return TriggerPhase.Ongoing; } };
        var holder = new Holder(counter);
        var jump = Make.Action("jump");
        var binding = actionsOwn ? Make.Bind(jump, Key.Space) : Make.Bind(jump, Key.Space, holder.Group);
        if (actionsOwn) jump.Triggers.Add(holder.Group);
        using var rig = new Rig().Add(Make.Context("game", binding));
        rig.Press(Key.Space).Tick(3);
        Assert.Equal(Enumerable.Range(1, counts.Count), counts);
        holder.Cut(TooMuchFor(budget));
        rig.Tick(3);
        holder.Mend();
        counts.Clear();
        rig.Tick(2);
        Assert.Equal(new[] { 1, 2 }, counts);
    }

    [Fact]
    public void OnlyTheCutBindingsMemoriesStartOver_NotAnotherBindingsOfTheAction()
    {
        // Enter's hold goes on timing through Space's cut: the action triggers 0.3 s after both went down.
        var jump = Make.Action("jump");
        var holder = new Holder();
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space, holder.Group), Make.Bind(jump, Key.Enter, new HoldTrigger { HoldSeconds = 0.25f })));
        rig.Press(Key.Space).Press(Key.Enter).TickFor(0.15);
        holder.Cut(Diamond(15));
        rig.TickFor(0.12);
        Assert.True(rig.Player.IsTriggered(jump), "Enter's hold kept its time");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnActionsOwnStagesCut_AreCanceledAsBindingChanged_AndComeBackHeldAllAlong(bool budget)
    {
        var jump = Make.Action("jump");
        var holder = new Holder();
        jump.Triggers.Add(holder.Group);
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space)));
        var events = Watch(rig, jump);
        rig.Press(Key.Space).Tick(2);
        events.Clear();
        holder.Cut(TooMuchFor(budget));
        rig.Tick();
        Assert.Equal(new[] { "Canceled BindingChanged" }, events);
        Assert.False(rig.Player.IsTriggered(jump));
        Assert.False(rig.Player.WasReleased(jump));
        holder.Mend();
        events.Clear();
        rig.Tick();
        Assert.Equal(new[] { "Started" }, events);
        Assert.False(rig.Player.WasPressed(jump));
    }

    [Fact]
    public void ATrackedActionWhoseOwnStagesAreCut_IsNotTriggeredJustForBeingTracked()
    {
        var head = Make.Action("head", ActionValueKind.Axis3D);
        head.Evaluation = ActionEvaluation.Tracked;
        var holder = new Holder();
        head.Triggers.Add(holder.Group);
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var player = Hosted.Backends(system);
            player.AddContext(Make.Context("game", Make.Bind(head, InputSourcePath.Parse("@ctl[0]:aim/position"))));
            var poses = new PoseRig();
            system.AddBackend(poses);
            void Tick() { poses.Pose(0); system.Tick(Rig.Dt); }
            Tick(); Tick();
            Assert.True(player.IsTriggered(head));
            holder.Cut(Nested(70));
            Tick(); Tick();
            Assert.False(player.IsTriggered(head));
        }
        finally { system.Free(); }
    }

    private sealed class PoseRig : InputBackend
    {
        public override string Name => "poses";
        public override void Attached() => AddDevice("ctl", 0, "Left", "left-guid");
        public void Pose(int device) => SetPose("ctl", device, "aim",
            new InputPose { Position = new Vector3(1, 2, 3), Rotation = Quaternion.Identity, Tracking = TrackingFlags.Position | TrackingFlags.Rotation });
    }

    [Fact]
    public void AHoldToToggleActionWhoseOwnStagesAreCut_IsSwitchedOff()
    {
        var jump = Make.Action("jump");
        var holder = new Holder();
        jump.Triggers.Add(holder.Group);
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space)));
        rig.Player.Profile.SetSetting("toggle:jump", 1);
        rig.Press(Key.Space).Tick().Release(Key.Space).Tick();
        Assert.True(rig.Player.IsTriggered(jump), "toggled on");
        holder.Cut(Nested(70));
        rig.Tick();
        Assert.False(rig.Player.IsTriggered(jump));
        holder.Mend();
        rig.Tick();
        Assert.False(rig.Player.IsTriggered(jump), "the cut ended the toggled activation");
    }

    [Fact]
    public void AHoldToToggleActionHeldThroughTheCut_DoesNotToggleAgainWhenTheGraphIsMended()
    {
        // Toggled on by a press still held: the cut switches it off, and the same press, held all along, is no new flip.
        var jump = Make.Action("jump");
        var holder = new Holder();
        jump.Triggers.Add(holder.Group);
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space)));
        rig.Player.Profile.SetSetting("toggle:jump", 1);
        rig.Press(Key.Space).Tick(2);
        Assert.True(rig.Player.IsTriggered(jump));
        holder.Cut(Nested(70));
        rig.Tick();
        Assert.False(rig.Player.IsTriggered(jump));
        holder.Mend();
        rig.Tick(2);
        Assert.False(rig.Player.IsTriggered(jump), "Space held through the cut is not a new press");
        rig.Release(Key.Space).Tick().Press(Key.Space).Tick();
        Assert.True(rig.Player.IsTriggered(jump), "a new press toggles it on");
    }

    [Fact]
    public void ALargeLegitimateGraphBesideACutOne_RunsAgainWhenTheCutOneIsMended()
    {
        // The action's own triggers: 11,111 groups and a group that is cut and mended. Priming after the mend has a
        // budget of its own, so the mended action is not cut again.
        var jump = Make.Action("jump");
        var holder = new Holder();
        var both = new TriggerGroup { Mode = TriggerGroupMode.All };
        both.Triggers.Add(Tree(4, 10));
        both.Triggers.Add(holder.Group);
        jump.Triggers.Add(both);
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space)));
        rig.Press(Key.Space).Tick();
        Assert.True(rig.Player.IsTriggered(jump));
        holder.Cut(Nested(70));
        rig.Tick();
        Assert.False(rig.Player.IsTriggered(jump));
        holder.Mend();
        rig.Tick(2);
        Assert.True(rig.Player.IsTriggered(jump));
    }

    [Fact]
    public void PrimingTheActionsOwnLargeGraph_IsNotCountedInItsEvaluation()
    {
        // The action's own triggers: a press, and 11,111 groups (each part within the budget). Space is held, the press
        // has fired and the action is at rest when a menu hides the binding, so the triggers keep their memories; shown
        // again held all along, they are primed (11,111 groups) and evaluated (11,111) in the same step, and the action
        // is not cut: it still gives Space's value.
        var jump = Make.Action("jump", ActionValueKind.Axis1D);
        var tree = Tree(4, 10);
        tree.GroupRole = TriggerRole.Implicit;
        var both = new TriggerGroup { Mode = TriggerGroupMode.Any };
        both.Triggers.Add(new PressedTrigger());
        both.Triggers.Add(tree);
        jump.Triggers.Add(both);
        var menu = Make.Context("menu", Make.Bind(Make.Action("confirm"), Key.Space));
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space)));
        rig.Press(Key.Space).Tick(3);
        Assert.Equal(TriggerPhase.Idle, rig.Player.GetPhase(jump));
        Assert.Equal(1f, rig.Player.GetValue(jump).Raw.X);
        rig.Add(menu, 10).Tick();
        rig.Player.ForceRemoveContext(menu);
        int refusals = ReentryGuard.DepthRefusals;
        rig.Tick();
        Assert.Equal(refusals, ReentryGuard.DepthRefusals);
        Assert.Equal(1f, rig.Player.GetValue(jump).Raw.X);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void PrimingWhenABindingIsShownAgain_HasABudgetOfItsOwn(bool legitimate, bool actionsOwn)
    {
        // Given back held all along, the triggers are primed: 11,111 groups primed and evaluated in one step run (each
        // within the budget), and a 40-level diamond is cut rather than walked about 10^12 ways.
        var jump = Make.Action("jump");
        var graph = legitimate ? Tree(4, 10) : Diamond(40);
        var binding = actionsOwn ? Make.Bind(jump, Key.Space) : Make.Bind(jump, Key.Space, graph);
        if (actionsOwn) jump.Triggers.Add(graph);
        var menu = Make.Context("menu", Make.Bind(Make.Action("confirm"), Key.Space));
        using var rig = new Rig().Add(Make.Context("game", binding));
        rig.Press(Key.Space).Tick();
        rig.Add(menu, 10).Tick();
        Assert.False(rig.Player.IsTriggered(jump));
        rig.Player.ForceRemoveContext(menu);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        rig.Tick(2);
        Assert.True(watch.Elapsed.TotalMilliseconds < 3_000, $"priming stops at the budget ({watch.Elapsed.TotalMilliseconds:0} ms)");
        Assert.Equal(legitimate, rig.Player.IsTriggered(jump));
    }
}
