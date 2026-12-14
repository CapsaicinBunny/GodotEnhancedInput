using System.Diagnostics;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Diagnostics;

/// <summary>TOOL-1 … TOOL-6: the opt-in pipeline profiler and its view.</summary>
[Collection("Godot")]
public class ProfilerTests
{
    private static (Rig rig, EnhancedInputAction move) StickRig()
    {
        var move = Make.Action("move", ActionValueKind.Axis1D);
        var context = Make.Context("gameplay");
        context.Add(move, InputSource.ForVirtual("stick"), new DeadzoneModifier { Lower = 0.2f }, new ScaleModifier { Scale = new Vector3(2f, 1f, 1f) });
        var rig = new Rig().Add(context, 5);
        return (rig, move);
    }

    [Fact]
    public void Profiling_IsOffByDefault_AndRecordsNothing()
    {
        var (rig, _) = StickRig();
        using (rig)
        {
            rig.Player.Profiler.Should().BeNull();
            rig.Player.IsProfiling.Should().BeFalse();
            rig.Player.SetVirtualControl("stick", new Vector3(0.6f, 0f, 0f));
            rig.Tick();
            rig.Player.Profiler.Should().BeNull("nothing is attached unless asked for");

            var profiler = rig.Player.StartProfiling();
            profiler.Enabled = false;
            rig.Tick(3);
            profiler.FrameCount.Should().Be(0, "a disabled profiler records nothing");
        }
    }

    [Fact]
    public void Profiler_RecordsRawValue_EveryModifierStage_ContextAndFinalValue()
    {
        var (rig, move) = StickRig();
        using (rig)
        {
            var profiler = rig.Player.StartProfiling();
            rig.Player.SetVirtualControl("stick", new Vector3(0.6f, 0f, 0f));
            rig.Tick();

            var frame = profiler.Latest;
            frame.Should().NotBeNull();
            var a = frame.Final("move");
            a.Should().NotBeNull();
            a.Step.Should().Be(ProfiledStepKind.Frame);
            a.Kind.Should().Be(ActionValueKind.Axis1D);
            a.ConsumesInput.Should().BeTrue();
            a.Bindings.Should().HaveCount(1);
            var b = a.Bindings[0];
            b.Status.Should().Be(BindingTraceStatus.Evaluated);
            b.Context.Should().Be("gameplay");
            b.ContextPriority.Should().Be(5);
            b.Source.Should().Be(InputSourcePath.Format(InputSource.ForVirtual("stick")));
            b.RawValue.X.Should().BeApproximately(0.6f, 1e-5f);
            b.Modifiers.Select(m => m.Modifier).Should().Equal("DeadzoneModifier", "ScaleModifier");
            b.Modifiers[0].Output.X.Should().BeApproximately(0.5f, 1e-4f, "(0.6 − 0.2) / 0.8");
            b.Modifiers[1].Output.X.Should().BeApproximately(1f, 1e-4f, "doubled");
            b.Fires.Should().BeTrue();
            b.Phase.Should().Be(TriggerPhase.Triggered);
            a.Value.X.Should().BeApproximately(rig.Player.GetValue(move).AsFloat(), 1e-6f, "the trace shows the action's real value");
            a.InputValue.X.Should().BeApproximately(0.6f, 1e-5f);
            a.Phase.Should().Be(TriggerPhase.Triggered);
            frame.Actions.Where(x => x.Action == "move").Should().Contain(x => x.Events.HasFlag(ActionEvents.Started), "it started at the change's event step");
            InputProfiler.Describe(a).Should().Contain("DeadzoneModifier").And.Contain("priority 5");
        }
    }

    [Fact]
    public void ProfilingKeepsPublishedStagesIndependentOfDiscardedTraces()
    {
        var (rig, _) = StickRig();
        using (rig)
        {
            var profiler = rig.Player.StartProfiling(1);
            rig.Tick(3);
            Assert.Null(profiler.Latest.Final("move"));

            rig.Player.SetVirtualControl("stick", new Vector3(0.6f, 0f, 0f));
            rig.Tick();
            var published = Assert.Single(profiler.Latest.Final("move").Bindings);
            Assert.True(published.Fires);
            Assert.Equal(2, published.Modifiers.Count);

            rig.Player.SetVirtualControl("stick", Vector3.Zero);
            rig.Tick(3);
            Assert.Null(profiler.Latest.Final("move"));
            rig.Player.SetVirtualControl("stick", new Vector3(0.9f, 0f, 0f));
            rig.Tick();

            var current = Assert.Single(profiler.Latest.Final("move").Bindings);
            Assert.NotSame(published, current);
            Assert.Equal(0.6f, published.RawValue.X);
            Assert.Equal(0.9f, current.RawValue.X);
            Assert.True(published.Fires);
            Assert.Equal(2, published.Modifiers.Count);
            Assert.NotSame(published.Modifiers[0], current.Modifiers[0]);
        }
    }

    [Fact]
    public void Profiler_RecordsEachTriggersPhase_OverTime()
    {
        var jump = Make.Action("jump");
        var context = Make.Context("gameplay", Make.Bind(jump, Key.Space, new HoldTrigger { HoldSeconds = 0.2f }));
        using var rig = new Rig().Add(context);
        var profiler = rig.Player.StartProfiling();

        rig.Press(Key.Space).Tick();
        var first = profiler.Latest.Final("jump");
        first.Bindings[0].Triggers.Should().ContainSingle().Which.Trigger.Should().Be("HoldTrigger");
        first.Bindings[0].Triggers[0].Phase.Should().Be(TriggerPhase.Ongoing);
        first.Phase.Should().Be(TriggerPhase.Ongoing);

        rig.TickFor(0.25);
        var held = profiler.Latest.Final("jump");
        held.Bindings[0].Triggers[0].Phase.Should().Be(TriggerPhase.Triggered);
        held.Phase.Should().Be(TriggerPhase.Triggered);

        var timeline = profiler.GetTimeline("jump");
        timeline.Should().NotBeEmpty();
        timeline.Select(s => s.Time).Should().BeInAscendingOrder();
        timeline.First().Phase.Should().Be(TriggerPhase.Ongoing);
        timeline.Last().Phase.Should().Be(TriggerPhase.Triggered);
    }

    [Fact]
    public void Profiler_ShowsConsumedAndBlockedBindings_AndWhoTookThem()
    {
        var menuAccept = Make.Action("menu_accept");
        var jump = Make.Action("jump");
        var dash = Make.Action("dash");
        var menu = Make.Context("menu", Make.Bind(menuAccept, Key.E));
        var gameplay = Make.Context("gameplay", Make.Bind(jump, Key.E), Make.Bind(dash, Key.Q));
        using var rig = new Rig().Add(gameplay, 0).Add(menu, 10);
        var profiler = rig.Player.StartProfiling();
        profiler.Actions = new HashSet<string> { "jump", "dash" };

        rig.Press(Key.E).Tick();
        var j = profiler.Latest.Final("jump");
        j.Bindings.Should().ContainSingle();
        j.Bindings[0].Status.Should().Be(BindingTraceStatus.Consumed);
        j.Bindings[0].SuppressedBy.Should().Be("menu");
        j.Phase.Should().Be(TriggerPhase.Idle);
        profiler.Latest.Final("menu_accept").Should().BeNull("only the chosen actions are recorded");

        menu.BlockLowerPriority = true;
        rig.Player.RefreshBindings();
        rig.Tick();
        var d = profiler.Latest.Final("dash");
        d.Bindings[0].Status.Should().Be(BindingTraceStatus.Blocked);
        d.Bindings[0].SuppressedBy.Should().Be("menu");

        profiler.IncludeSuppressedBindings = false;
        rig.Tick();
        profiler.Latest.Final("dash").Bindings.Should().BeEmpty();
    }

    [Fact]
    public void Profiler_PlacesEventsAtTheirArrival_AndCountsMeasuredArrivals()
    {
        var jump = Make.Action("jump");
        var context = Make.Context("gameplay", Make.Bind(jump, Key.Space, new PressedTrigger()));
        using var rig = new Rig().Add(context);
        ulong now = 1_000_000;
        rig.Player.Clock = () => now;
        rig.Player.UseEventTimes = true;
        var profiler = rig.Player.StartProfiling();
        rig.Tick();

        now += 4_000;
        rig.Press(Key.Space);
        now += 8_000;
        rig.Release(Key.Space);
        now += 4_667;
        rig.Tick(1, 1.0 / 60.0);

        var frame = profiler.Latest;
        frame.Events.Should().HaveCount(2, "a press and a release, evaluated one at a time");
        frame.Steps.Should().Be(3);
        frame.Events[0].ArrivalUsec.Should().Be(1_004_000UL);
        frame.Events[1].ArrivalUsec.Should().Be(1_012_000UL);
        frame.Events[0].Fraction.Should().BeApproximately(4.0 / 16.667, 0.01);
        frame.Events[1].TimeInTick.Should().BeGreaterThan(frame.Events[0].TimeInTick);
        frame.Events[0].Channels.Should().ContainSingle();
        frame.Actions.Where(a => a.Action == "jump").Select(a => a.Step).Should().Contain(ProfiledStepKind.Event);
        frame.Actions.Any(a => a.Action == "jump" && a.Events.HasFlag(ActionEvents.Triggered)).Should().BeTrue("the press fired at its event step");

        profiler.Arrivals.Should().ContainKey("keyboard");
        var stats = profiler.Arrivals["keyboard"];
        stats.Count.Should().Be(2);
        stats.MinIntervalUsec.Should().Be(8_000UL);
        stats.AverageRate.Should().BeApproximately(125.0, 0.01, "two arrivals 8 ms apart");
        stats.RecentRate(now).Should().Be(2);
        profiler.ToText().Should().Contain("not measured");
    }

    [Fact]
    public void Profiler_KeepsOnlyTheLastTicks_AndSurvivesAJsonRoundTrip()
    {
        var (rig, _) = StickRig();
        using (rig)
        {
            var profiler = rig.Player.StartProfiling(capacity: 5);
            rig.Player.SetVirtualControl("stick", new Vector3(0.6f, 0f, 0f));
            rig.Tick(10);
            profiler.FrameCount.Should().Be(5);
            profiler.Frames[0].Tick.Should().Be(rig.Player.TickCount - 4);
            profiler.Frames[^1].Tick.Should().Be(rig.Player.TickCount);

            var copy = InputProfiler.FromJson(profiler.ToJson());
            copy.Should().NotBeNull();
            copy.FrameCount.Should().Be(5);
            var original = profiler.Latest.Final("move");
            var read = copy.Latest.Final("move");
            read.Value.Should().Be(original.Value);
            read.Phase.Should().Be(original.Phase);
            read.Bindings[0].Modifiers.Select(m => (m.Modifier, m.Output)).Should().Equal(original.Bindings[0].Modifiers.Select(m => (m.Modifier, m.Output)));
            read.Bindings[0].ContextPriority.Should().Be(5);
            copy.Latest.Delta.Should().BeApproximately(Rig.Dt, 1e-9);
            InputProfiler.FromJson("not json").Should().BeNull();

            // A trace a script opened and saved again (Godot's JSON writes every number as 1.0) still loads.
            var viaGodot = InputProfiler.FromJson(Json.Stringify(Json.ParseString(profiler.ToJson())));
            viaGodot.Should().NotBeNull("Godot's JSON writes whole numbers as floats");
            viaGodot.FrameCount.Should().Be(5);
            viaGodot.Latest.Tick.Should().Be(profiler.Latest.Tick);
            viaGodot.Latest.Final("move").Bindings[0].ContextPriority.Should().Be(5);
            viaGodot.Latest.Final("move").Events.Should().Be(original.Events);

            var stopped = rig.Player.StopProfiling();
            stopped.Should().BeSameAs(profiler);
            rig.Player.Profiler.Should().BeNull();
        }
    }

    [Fact]
    public void Profiler_RetainsOldTraceListsAndShowsLiveKeyEdits()
    {
        var action = Make.Action("navigate");
        var source = InputSource.ForKey(Key.A);
        using var rig = new Rig().Add(Make.Context("navigation", Make.Bind(action, source)));
        var profiler = rig.Player.StartProfiling(capacity: 1);
        profiler.IncludeIdle = true;

        rig.Tick();
        var original = profiler.Latest.Final("navigate");
        var oldBinding = Assert.Single(original.Bindings);
        var oldStages = oldBinding.Modifiers;
        oldStages.Add(new ProfiledModifierStage { Modifier = "annotation" });
        original.Triggers.Add(new ProfiledTriggerResult { Trigger = "annotation" });

        source.Key = Key.Shift;
        source.KeyMatch = KeyMatch.Logical;
        source.KeySide = KeyLocation.Left;
        rig.Tick(4);

        var latest = profiler.Latest.Final("navigate");
        var newBinding = Assert.Single(latest.Bindings);
        Assert.Equal("keycode:left_shift", newBinding.Source);
        Assert.Empty(newBinding.Modifiers);
        Assert.Empty(latest.Triggers);
        Assert.Equal("key:a", oldBinding.Source);
        Assert.Same(oldStages, oldBinding.Modifiers);
        Assert.Equal("annotation", Assert.Single(oldBinding.Modifiers).Modifier);
        Assert.Equal("annotation", Assert.Single(original.Triggers).Trigger);
    }

    [Fact]
    public void Profiling_Disabled_AddsNoAllocationsToATick()
    {
        var actions = new EnhancedInputAction[50];
        for (int i = 0; i < actions.Length; i++) actions[i] = Make.Action($"a{i}");
        var context = EnhancedInputMappingContext.Create("c");
        for (int i = 0; i < 100; i++)
        {
            var binding = context.Add(actions[i % actions.Length], InputSource.ForKey(i % 2 == 0 ? Key.A : Key.B));
            if (i % 3 == 0) binding.Triggers.Add(new HoldTrigger { HoldSeconds = 0.2f });
            if (i % 4 == 0) binding.Modifiers.Add(new ScaleModifier());
        }
        using var rig = new Rig().Add(context);
        rig.Press(Key.A).Tick(30);

        // Attach and detach once: what is left behind must cost nothing.
        rig.Player.StartProfiling();
        rig.Tick(3);
        rig.Player.StopProfiling();
        rig.Tick(30);

        long before = GC.GetAllocatedBytesForCurrentThread();
        rig.Tick(200);
        long perTick = (GC.GetAllocatedBytesForCurrentThread() - before) / 200;
        perTick.Should().BeLessThan(256, "without a profiler the pipeline does no tracing work");
    }

    [Fact]
    public void ProfilerView_ShowsThePipelineAtTheCursor()
    {
        var (rig, _) = StickRig();
        using (rig)
        {
            var profiler = rig.Player.StartProfiling();
            rig.Player.SetVirtualControl("stick", new Vector3(0.3f, 0f, 0f));
            rig.Tick();
            rig.Player.SetVirtualControl("stick", new Vector3(0.6f, 0f, 0f));
            rig.Tick();

            var view = new InputProfilerView { Profiler = profiler };
            try
            {
                view.Refresh();
                view.Action.Should().Be("move");
                view.Selected.Should().NotBeNull();
                view.Selected.InputValue.X.Should().BeApproximately(0.6f, 1e-5f, "following the newest tick");
                view.BarLabels().Should().Equal("Raw X", "After deadzone", "After scale", "Final X");

                view.FollowLatest = false;
                view.Select(0);
                view.Selected.InputValue.X.Should().BeApproximately(0.3f, 1e-5f);
                view.SelectedFrame.Tick.Should().Be(rig.Player.TickCount - 1);
            }
            finally { view.Free(); }
        }
    }
    [Theory]
    [InlineData("{\"frames\":[],\"frames\":[]}")]
    [InlineData("{\"frames\":[{\"tick\":1,\"tick\":2}]}")]
    [InlineData("{\"frames\":[{\"actions\":[{\"a\":\"jump\",\"v\":[null,0,0,0]}]}]}")]
    [InlineData("{\"frames\":[{\"dt\":1e400}]}")]
    [InlineData("{\"frames\":[{\"actions\":[{\"a\":\"jump\",\"v\":[1e39,0,0,0]}]}]}")]
    public void ATraceWithARepeatedKeyOrANullComponent_IsRefused_NotThrown(string text)
    {
        var act = () => InputProfiler.FromJson(text);
        act.Should().NotThrow("a hand-edited trace is a damaged file, not a crash");
        InputProfiler.FromJson(text).Should().BeNull();
    }

    [Theory]
    [InlineData("{\"frames\":[],\"frames\":[]}")]
    [InlineData("{\"frames\":[{\"tick\":1,\"tick\":2}]}")]
    [InlineData("{\"frames\":[{\"actions\":[{\"a\":\"jump\",\"v\":[null,0,0,0]}]}]}")]
    [InlineData("{\"frames\":[],\"dropped\":\"many\"}")]
    [InlineData("{\"frames\":[],\"arrivals\":[{\"device\":5}]}")]
    public void TheDebuggerTab_ReportsAMessageItCannotRead_NotThrows(string text)
    {
        var tab = new EnhancedInputDebuggerTab();
        try
        {
            tab.Setup(null, 0);
            var act = () => tab.Receive(EnhancedInput.DebuggerCapture + ":frames", text);
            act.Should().NotThrow();
        }
        finally { tab.Free(); }
    }
    [Fact]
    public void TheDebuggerTab_SavingATraceOfANaN_SaysItCouldNot_NotThrows()
    {
        string path = $"user://gei_tests/trace_{System.Guid.NewGuid():N}.json";
        var tab = new EnhancedInputDebuggerTab();
        try
        {
            tab.Setup(null, 0);
            var frame = new ProfiledFrame { Tick = 1, Delta = double.NaN };
            tab.Profiler.AddFrame(frame);
            var write = typeof(EnhancedInputDebuggerTab).GetMethod("WriteTrace", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            write.Should().NotBeNull();
            var act = () => write.Invoke(tab, new object[] { path });
            act.Should().NotThrow();
            Godot.FileAccess.FileExists(path).Should().BeFalse();
        }
        finally { tab.Free(); }
    }
}
