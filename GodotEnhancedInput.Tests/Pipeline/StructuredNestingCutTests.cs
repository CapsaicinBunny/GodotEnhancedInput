using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// A structured binding (pose, ray, touch contact, option) whose stages nest deeper than <c>ReentryGuard.MaxDepth</c> or
/// enter more than <c>ReentryGuard.MaxEntries</c> stages is cut as a numeric one is (owner decision 1 of the Step 6
/// closure): it gives nothing, never the value or phase the part of its graph that ran made; what that part changed in
/// its memories is dropped; and an activation it owned is taken away, never let go (Canceled with
/// <see cref="InputEndReason.BindingChanged"/>, a contact with its Canceled sample), the way a hidden owner is
/// (<see cref="StructuredCutTests"/>). The graphs are cut at run time by editing a nested group in place, which the
/// player does not see as an edit of the binding (nested group lists keep explicit refresh).
/// </summary>
[Collection("Godot")]
public sealed class StructuredNestingCutTests
{
    private sealed class PoseRig : InputBackend
    {
        public override string Name => "poses";
        public override void Attached()
        {
            AddDevice("ctl", 0, "Left", "left-guid");
            AddDevice("ctl", 1, "Right", "right-guid");
        }
        public void Pose(int device, InputPose value) => SetPose("ctl", device, "aim", value);
    }

    private sealed class Setup : System.IDisposable
    {
        public readonly EnhancedInput System = new() { TickMode = TickMode.Manual };
        public readonly InputPlayer Player;
        public readonly PoseRig Poses = new();
        public readonly List<string> Events = new();

        public Setup(params EnhancedInputMappingContext[] contexts)
        {
            Player = Hosted.Backends(System);
            foreach (var context in contexts) Player.AddContext(context);
            System.AddBackend(Poses);
        }

        public void Watch(EnhancedInputAction action)
            => Player.Bind(action, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled,
                e => Events.Add(e.Event == ActionEvents.Started ? "Started" : $"{e.Event} {e.EndReason}"));

        // Both controllers tracked, then one tick.
        public void Tick(int ticks = 1)
        {
            for (int i = 0; i < ticks; i++)
            {
                Poses.Pose(0, Tracked(new Vector3(1, 0, 0)));
                Poses.Pose(1, Tracked(new Vector3(2, 0, 0)));
                System.Tick(Rig.Dt);
            }
        }

        public void Dispose() => System.Free();
    }

    private static InputPose Tracked(Vector3 position)
        => new() { Position = position, Rotation = Quaternion.Identity, Tracking = TrackingFlags.Position | TrackingFlags.Rotation };

    private static InputSource Aim(int device) => InputSourcePath.Parse($"pose(@ctl[{device}]:aim/*)");

    // Groups in groups, depth levels, the innermost a Down trigger.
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

    // A group holding the next group twice at every level: 2^depth - 1 groups entered at each evaluation.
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

    // A group that triggers as its first trigger does (a Down trigger by default), with an inner group beside it that is
    // required (implicit) and holds while the input is down. Cut() puts a graph too deep in the inner group, Mend() takes
    // it out again, so the outer group's own list, and the first trigger's memory with it, is never edited.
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

    // Distinct groups, nothing shared: (fan^(depth+1) - 1) / (fan - 1) of them, 11,111 for 4 and 10, within the budget.
    private static TriggerGroup Tree(int depth, int fan)
    {
        var group = new TriggerGroup { Mode = TriggerGroupMode.Any };
        if (depth == 0) group.Triggers.Add(new DownTrigger());
        else for (int i = 0; i < fan; i++) group.Triggers.Add(Tree(depth - 1, fan));
        return group;
    }

    public static TheoryData<int, bool> TooMuch => new() { { 70, false }, { 15, true } };

    // Too deep (groups 70 deep) or past the work budget (a diamond of 15 levels, 32,767 groups).
    private static TriggerGroup TooMuchFor(bool budget) => budget ? Diamond(15) : Nested(70);

    [Theory]
    [MemberData(nameof(TooMuch))]
    public void APoseBindingCutPartWay_GivesNothing_NotWhatTheRestOfItsTriggersMade(int size, bool diamond)
    {
        // A Down trigger beside the graph would trigger the binding on its own: the part that ran is not a result.
        var head = EnhancedInputAction.Pose("head");
        using var s = new Setup(Make.Context("game", Make.Bind(head, Aim(1), new DownTrigger(), diamond ? Diamond(size) : Nested(size))));
        s.Tick(3);
        Assert.False(s.Player.IsTriggered(head));
        Assert.Equal(TriggerPhase.Idle, s.Player.GetPhase(head));
        Assert.False(s.Player.GetValue(head).IsPresent, "no sample from a binding cut part-way");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APoseItOwned_IsTakenAway_NotLetGo_AndComesBackHeldAllAlongWhenTheGraphIsMended(bool budget)
    {
        var head = EnhancedInputAction.Pose("head");
        var holder = new Holder();
        var binding = Make.Bind(head, Aim(1), holder.Group);
        using var s = new Setup(Make.Context("game", binding));
        s.Watch(head);
        s.Tick(2);
        Assert.True(s.Player.IsTriggered(head));
        s.Events.Clear();

        holder.Cut(TooMuchFor(budget));
        s.Tick();
        Assert.Equal(new[] { "Canceled BindingChanged" }, s.Events);
        Assert.Equal(InputEndReason.BindingChanged, s.Player.GetState(head).InputCut);
        Assert.False(s.Player.WasReleased(head));
        Assert.False(s.Player.GetValue(head).IsPresent);
        s.Events.Clear();
        s.Tick(2);
        Assert.Empty(s.Events);
        Assert.False(s.Player.IsTriggered(head));

        holder.Mend();
        s.Tick();
        Assert.Equal(new[] { "Started" }, s.Events);
        Assert.True(s.Player.IsTriggered(head));
        Assert.False(s.Player.WasPressed(head), "tracked all along: mending the graph is not a press");
        Assert.Equal(new Vector3(2, 0, 0), s.Player.ReadPose(head).Position);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void APressTriggerHeldThroughTheCut_DoesNotFireWhenTheGraphIsMended(bool budget, bool actionsOwn)
    {
        // Pressed fires once, when the input goes down. Held through the cut, it was held all along.
        var head = EnhancedInputAction.Pose("head");
        var holder = new Holder(new PressedTrigger());
        var binding = actionsOwn ? Make.Bind(head, Aim(1)) : Make.Bind(head, Aim(1), holder.Group);
        if (actionsOwn) head.Triggers.Add(holder.Group);
        using var s = new Setup(Make.Context("game", binding));
        s.Watch(head);
        s.Tick();
        Assert.True(s.Player.IsTriggered(head));
        s.Tick();
        Assert.False(s.Player.IsTriggered(head));
        holder.Cut(TooMuchFor(budget));
        s.Tick(2);
        holder.Mend();
        s.Events.Clear();
        s.Tick(2);
        Assert.False(s.Player.IsTriggered(head), "the pose was tracked through the cut: no new press");
        Assert.False(s.Player.WasPressed(head));
        Assert.DoesNotContain("Started", s.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACutOfAnActionAtRest_GivesNoEvents(bool budget)
    {
        // Nothing tracked: the pose action is idle when its binding is cut, and stays so without a cancellation.
        var head = EnhancedInputAction.Pose("head");
        var holder = new Holder();
        var context = Make.Context("game", Make.Bind(head, Aim(1), holder.Group));
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var player = Hosted.Backends(system);
            player.AddContext(context);
            system.AddBackend(new PoseRig());
            var events = new List<string>();
            player.Bind(head, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled, e => events.Add(e.Event.ToString()));
            system.Tick(Rig.Dt);
            holder.Cut(TooMuchFor(budget));
            system.Tick(Rig.Dt);
            system.Tick(Rig.Dt);
            Assert.Empty(events);
            Assert.Null(player.GetState(head).InputCut);
        }
        finally { system.Free(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACutOfAnIdleActionWhoseBindingGivesASample_IsNoCancellation(bool budget)
    {
        // The pose is tracked and its binding owns it, but its Pressed trigger fired at the first tick and is idle since:
        // the action is at rest when the binding is cut, so nothing is canceled.
        var head = EnhancedInputAction.Pose("head");
        var holder = new Holder(new PressedTrigger());
        using var s = new Setup(Make.Context("game", Make.Bind(head, Aim(1), holder.Group)));
        s.Watch(head);
        s.Tick(3);
        Assert.Equal(TriggerPhase.Idle, s.Player.GetPhase(head));
        s.Events.Clear();
        holder.Cut(TooMuchFor(budget));
        s.Tick();
        Assert.Empty(s.Events);
        Assert.Null(s.Player.GetState(head).InputCut);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALargeLegitimateGraph_GivenBackHeld_IsPrimedWithABudgetOfItsOwn_AndStillRuns(bool actionsOwn)
    {
        // 11,111 groups primed and 11,111 evaluated in the same step: each within the budget, together over it.
        var head = EnhancedInputAction.Pose("head");
        var binding = actionsOwn ? Make.Bind(head, Aim(1)) : Make.Bind(head, Aim(1), Tree(4, 10));
        if (actionsOwn) head.Triggers.Add(Tree(4, 10));
        var menu = Make.Context("menu", Make.Bind(Make.Action("menu_aim", ActionValueKind.Pose3D), Aim(1)));
        menu.DefaultPriority = 10;
        using var s = new Setup(Make.Context("game", binding));
        s.Tick();
        Assert.True(s.Player.IsTriggered(head));
        s.Player.AddContext(menu);
        s.Tick();
        Assert.False(s.Player.IsTriggered(head));
        s.Player.ForceRemoveContext(menu);
        s.Tick();
        Assert.True(s.Player.IsTriggered(head), "given back held all along, and not cut");
    }

    [Fact]
    public void ALargeLegitimateGraphBesideACutOne_RunsAgainWhenTheCutOneIsMended()
    {
        // The action's own triggers: 11,111 groups, and a group that is cut and mended. Priming after the mend has a
        // budget of its own, so the mended action is not cut again.
        var head = EnhancedInputAction.Pose("head");
        var holder = new Holder();
        var both = new TriggerGroup { Mode = TriggerGroupMode.All };
        both.Triggers.Add(Tree(4, 10));
        both.Triggers.Add(holder.Group);
        head.Triggers.Add(both);
        using var s = new Setup(Make.Context("game", Make.Bind(head, Aim(1))));
        s.Tick();
        Assert.True(s.Player.IsTriggered(head));
        holder.Cut(Nested(70));
        s.Tick();
        Assert.False(s.Player.IsTriggered(head));
        holder.Mend();
        s.Tick(2);
        Assert.True(s.Player.IsTriggered(head));
    }

    [Fact]
    public void APoseItOwned_HandsOverWithoutABreak_WhenAnotherBindingGivesOne()
    {
        // As when a hidden owner hands over (StructuredCutTests): one activation, now from the other controller.
        var head = EnhancedInputAction.Pose("head");
        var holder = new Holder();
        var left = Make.Bind(head, Aim(0), holder.Group);
        var right = Make.Bind(head, Aim(1));
        using var s = new Setup(Make.Context("game", left, right));
        s.Watch(head);
        s.Tick(2);
        Assert.Same(left, s.Player.GetState(head).SourceBinding);
        s.Events.Clear();

        holder.Cut(Diamond(15));
        s.Tick();
        Assert.Empty(s.Events);
        Assert.True(s.Player.IsTriggered(head));
        Assert.Same(right, s.Player.GetState(head).SourceBinding);
        Assert.Equal(new Vector3(2, 0, 0), s.Player.ReadPose(head).Position);
    }

    [Fact]
    public void OnlyTheCutBindingsMemoriesStartOver_NotTheOtherBindingsOfTheAction()
    {
        // The right controller's hold goes on timing through the left binding's cut, and the pose hands over to it
        // when it is held long enough: 0.3 s after both came in, not 0.25 s after the cut.
        var head = EnhancedInputAction.Pose("head");
        var holder = new Holder();
        var left = Make.Bind(head, Aim(0), holder.Group);
        var right = Make.Bind(head, Aim(1), new HoldTrigger { HoldSeconds = 0.25f });
        using var s = new Setup(Make.Context("game", left, right));
        s.Tick((int)(0.15 / Rig.Dt));
        Assert.Same(left, s.Player.GetState(head).SourceBinding);
        holder.Cut(Diamond(15));
        s.Tick((int)(0.12 / Rig.Dt));
        Assert.True(s.Player.IsTriggered(head), "the right binding's hold kept its time");
        Assert.Same(right, s.Player.GetState(head).SourceBinding);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATouchContactItOwned_GivesItsCanceledSample_NotARelease_AndANewContactAfterwards(bool budget)
    {
        var finger = EnhancedInputAction.Contact("finger");
        var holder = new Holder();
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(finger, InputSource.ForTouch(TouchChannel.Contact), holder.Group)));
        var events = new List<string>();
        rig.Player.Bind(finger, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled,
            e => events.Add(e.Event == ActionEvents.Started ? "Started" : $"{e.Event} {e.EndReason}"));
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(10, 10) });
        rig.Tick(2);
        Assert.Equal(ContactPhase.Stationary, rig.Player.ReadTouch(finger).Phase);
        events.Clear();

        holder.Cut(TooMuchFor(budget));
        rig.Tick();
        Assert.Equal(new[] { "Canceled BindingChanged" }, events);
        Assert.Equal(ContactPhase.Canceled, rig.Player.ReadTouch(finger).Phase);
        Assert.False(rig.Player.WasReleased(finger));
        Assert.NotEqual(ContactPhase.Ended, rig.Player.ReadTouch(finger).Phase);
        events.Clear();
        rig.Tick();
        Assert.False(rig.Player.GetValue(finger).IsPresent);
        Assert.Empty(events);

        // The finger still down when the graph is mended is a new contact, as after a hidden one is shown again.
        holder.Mend();
        rig.Tick();
        Assert.Equal(new[] { "Started" }, events);
        Assert.Equal(ContactPhase.Began, rig.Player.ReadTouch(finger).Phase);
        Assert.False(rig.Player.WasPressed(finger), "down all along: not a press");
    }

    [Fact]
    public void WhatTheCutEvaluationsCounted_IsDropped_SoAHoldStartsOver()
    {
        // The Hold trigger runs before the graph that is cut: without dropping its memory it would go on timing through
        // the cut and fire the moment the graph is mended.
        var head = EnhancedInputAction.Pose("head");
        var holder = new Holder(new HoldTrigger { HoldSeconds = 0.25f });
        using var s = new Setup(Make.Context("game", Make.Bind(head, Aim(1), holder.Group)));
        s.Tick((int)(0.15 / Rig.Dt));
        Assert.False(s.Player.IsTriggered(head));
        holder.Cut(Nested(70));
        s.Tick((int)(0.4 / Rig.Dt));   // longer than the hold: had its time gone on, it would fire at the mend
        Assert.False(s.Player.IsTriggered(head));
        holder.Mend();
        s.Tick();
        Assert.False(s.Player.IsTriggered(head), "the hold starts over when the graph is mended");
        s.Tick((int)(0.3 / Rig.Dt));
        Assert.True(s.Player.IsTriggered(head));
    }

    private sealed class GloveRig : InputBackend
    {
        public override string Name => "gloves";
        public override void Attached() => AddDevice("glove", 0, "Left glove", "glove-left");
        public void Reading(float strength) => SetCustom("glove", 0, "bends", ActionValue.FromCustom(new Bend(),
            ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Coherent | ActionValueFlags.Actuated, new Vector4(strength, 0, 0, 0)));
    }

    private sealed class Bend : ICustomInputPayload
    {
        public string TypeId => "test.structured-nesting-cut/v1";
        public System.Text.Json.Nodes.JsonNode ToJson() => new System.Text.Json.Nodes.JsonObject();
        public Variant ToVariant() => default;
    }

    [Theory]
    [InlineData(70, BranchMix.Switch)]   // too deep
    [InlineData(15, BranchMix.Blend)]    // 32,767 branches entered: past the budget
    public void ABindingCutInItsModifiers_GivesNothing_NotTheValueTheBranchesItReachedMade(int depth, BranchMix mix)
    {
        // Branches in branches (a device's own numbers), each chain negating on the way: the part that ran would give a
        // value, with some of the negations.
        var grip = EnhancedInputAction.Custom("grip");
        var binding = Make.Bind(grip, InputSourcePath.Parse("@glove[0]:bends"));
        BranchModifier New() => mix == BranchMix.Blend ? new BranchModifier { Mix = BranchMix.Blend, WeightFrom = BranchWeight.Fixed, Weight = 0.5f } : new BranchModifier();
        var branch = New();
        branch.Then.Add(new NegateModifier());
        branch.Else.Add(new NegateModifier());
        for (int i = 1; i < depth; i++)
        {
            var outer = New();
            outer.Then.Add(branch);
            outer.Else.Add(branch);
            branch = outer;
        }
        binding.Modifiers.Add(branch);
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var player = Hosted.Backends(system);
            player.AddContext(Make.Context("game", binding));
            var gloves = new GloveRig();
            system.AddBackend(gloves);
            for (int i = 0; i < 2; i++)
            {
                gloves.Reading(0.5f);
                system.Tick(Rig.Dt);
            }
            Assert.False(player.GetValue(grip).IsPresent);
            Assert.False(player.IsTriggered(grip));
        }
        finally { system.Free(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TriggersAfterACutModifierChain_AreNotRun_SoNoProjectCodeSeesAPartMadeValue(bool actionsOwn)
    {
        var grip = EnhancedInputAction.Custom("grip");
        var binding = Make.Bind(grip, InputSourcePath.Parse("@glove[0]:bends"));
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
            grip.Modifiers.Add(branch);
            grip.Triggers.Add(rule);
        }
        else
        {
            binding.Modifiers.Add(branch);
            binding.Triggers.Add(rule);
        }
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var player = Hosted.Backends(system);
            player.AddContext(Make.Context("game", binding));
            var gloves = new GloveRig();
            system.AddBackend(gloves);
            for (int i = 0; i < 2; i++)
            {
                gloves.Reading(0.5f);
                system.Tick(Rig.Dt);
            }
            Assert.Equal(0, seen);
            Assert.False(player.IsTriggered(grip));
        }
        finally { system.Free(); }
    }

    private sealed class Seen { public int Count; }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AProjectTriggersStateFromTheCutEvaluation_IsDropped(bool budget, bool actionsOwn)
    {
        // A trigger of the project's own counts its evaluations in its custom state. It runs before the part of the
        // graph that is cut, so the evaluation that is cut counts once more; that count is dropped with the rest, and
        // the trigger counts from one again when the graph is mended.
        var counts = new List<int>();
        var counter = new CodeTrigger { Rule = c => { counts.Add(++c.Memory.GetCustom<Seen>().Count); return TriggerPhase.Ongoing; } };
        var holder = new Holder(counter);
        var head = EnhancedInputAction.Pose("head");
        var binding = actionsOwn ? Make.Bind(head, Aim(1)) : Make.Bind(head, Aim(1), holder.Group);
        if (actionsOwn) head.Triggers.Add(holder.Group);
        using var s = new Setup(Make.Context("game", binding));
        s.Tick(3);
        Assert.Equal(Enumerable.Range(1, counts.Count), counts);
        holder.Cut(TooMuchFor(budget));
        s.Tick(3);
        holder.Mend();
        counts.Clear();
        s.Tick(2);
        Assert.Equal(new[] { 1, 2 }, counts);
    }

    [Fact]
    public void WhatTheActionsOwnCutStagesCounted_IsDropped_SoItsHoldStartsOver()
    {
        var head = EnhancedInputAction.Pose("head");
        var holder = new Holder(new HoldTrigger { HoldSeconds = 0.25f });
        head.Triggers.Add(holder.Group);
        using var s = new Setup(Make.Context("game", Make.Bind(head, Aim(1))));
        s.Tick((int)(0.15 / Rig.Dt));
        Assert.False(s.Player.IsTriggered(head));
        holder.Cut(Nested(70));
        s.Tick((int)(0.4 / Rig.Dt));   // longer than the hold
        holder.Mend();
        s.Tick();
        Assert.False(s.Player.IsTriggered(head), "the action's hold starts over when the graph is mended");
        s.Tick((int)(0.3 / Rig.Dt));
        Assert.True(s.Player.IsTriggered(head));
    }

    [Fact]
    public void AnActionsOwnStagesCut_TakeAwayItsContact_AndStartTheirMemoriesOver()
    {
        var finger = EnhancedInputAction.Contact("finger");
        var holder = new Holder();
        finger.Triggers.Add(holder.Group);
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(finger, InputSource.ForTouch(TouchChannel.Contact))));
        var events = new List<string>();
        rig.Player.Bind(finger, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled,
            e => events.Add(e.Event == ActionEvents.Started ? "Started" : $"{e.Event} {e.EndReason}"));
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(10, 10) });
        rig.Tick(2);
        Assert.True(rig.Player.IsTriggered(finger));
        events.Clear();

        holder.Cut(Diamond(15));
        rig.Tick();
        Assert.Equal(new[] { "Canceled BindingChanged" }, events);
        Assert.Equal(ContactPhase.Canceled, rig.Player.ReadTouch(finger).Phase);
        Assert.False(rig.Player.IsTriggered(finger));
        events.Clear();
        rig.Tick(2);
        Assert.Empty(events);
        Assert.False(rig.Player.IsTriggered(finger));
    }

    [Fact]
    public void APoseActionsOwnStagesCut_GiveNoSample_AndNoRelease()
    {
        var head = EnhancedInputAction.Pose("head");
        var holder = new Holder();
        head.Triggers.Add(holder.Group);
        using var s = new Setup(Make.Context("game", Make.Bind(head, Aim(1))));
        s.Watch(head);
        s.Tick(2);
        Assert.True(s.Player.IsTriggered(head));
        s.Events.Clear();

        holder.Cut(Nested(70));
        s.Tick();
        Assert.Equal(new[] { "Canceled BindingChanged" }, s.Events);
        Assert.False(s.Player.GetValue(head).IsPresent);
        Assert.False(s.Player.WasReleased(head));
        holder.Mend();
        s.Events.Clear();
        s.Tick();
        Assert.Equal(new[] { "Started" }, s.Events);
    }

    [Fact]
    public void ATrackedActionWhoseOwnStagesAreCut_IsNotTriggeredJustForBeingTracked()
    {
        // A tracked action is triggered exactly while tracked, whatever its triggers say; not when its stages were cut.
        var head = EnhancedInputAction.Pose("head");
        head.Evaluation = ActionEvaluation.Tracked;
        var holder = new Holder();
        head.Triggers.Add(holder.Group);
        using var s = new Setup(Make.Context("game", Make.Bind(head, Aim(1))));
        s.Watch(head);
        s.Tick(2);
        Assert.True(s.Player.IsTriggered(head));
        s.Events.Clear();
        holder.Cut(Nested(70));
        s.Tick(2);
        Assert.False(s.Player.IsTriggered(head));
        Assert.Equal(new[] { "Canceled BindingChanged" }, s.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PrimingAGraphReachedManyWays_StaysWithinTheBudget_WhenItsBindingIsShownAgain(bool actionsOwn)
    {
        // Giving input back held all along primes the triggers, which walks the graph as an evaluation does. A diamond
        // of 40 levels (about 10^12 ways) used to be walked in full there, outside any budget.
        var head = EnhancedInputAction.Pose("head");
        var binding = actionsOwn ? Make.Bind(head, Aim(1)) : Make.Bind(head, Aim(1), Diamond(40));
        if (actionsOwn) head.Triggers.Add(Diamond(40));
        var menu = Make.Context("menu", Make.Bind(Make.Action("menu_aim", ActionValueKind.Pose3D), Aim(1)));
        menu.DefaultPriority = 10;
        using var s = new Setup(Make.Context("game", binding));
        s.Tick();
        s.Player.AddContext(menu);
        s.Tick();
        s.Player.ForceRemoveContext(menu);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        s.Tick(3);
        Assert.True(watch.Elapsed.TotalMilliseconds < 3_000, $"each priming stops at the budget ({watch.Elapsed.TotalMilliseconds:0} ms)");
        Assert.False(s.Player.IsTriggered(head));
    }

    [Fact]
    public void AnOptionsBindingCut_SelectsNothing()
    {
        var gait = EnhancedInputAction.Enum("gait", "walk", "run");
        var run = Make.Bind(gait, Key.R, new DownTrigger(), Nested(70));
        run.OptionId = "run";
        using var rig = new Rig().Add(Make.Context("game", run));
        rig.Tick();
        var before = rig.Player.GetValue(gait);
        rig.Press(Key.R).Tick(2);
        Assert.Equal(before, rig.Player.GetValue(gait));
        Assert.False(rig.Player.IsTriggered(gait));
    }
}
