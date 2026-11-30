#if TOOLS
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The dock's Profiler tab: live input from the editor goes through the chosen mapping contexts in a player of
/// its own, profiled tick by tick, so you can see why an action reacted the way it did — raw source, device
/// profile, every modifier, triggers, context arbitration, the action — with each tick's processing time, events
/// and input-to-action delay. Off until switched on: profiling records every tick. A running game is profiled
/// from the Debugger panel's Enhanced Input tab instead.
/// </summary>
public partial class EnhancedInputDock
{
    private const string ProfilerTabName = "Profiler";

    private Control BuildProfilerTab()
    {
        var root = new VBoxContainer { Name = ProfilerTabName };
        var bar = new HBoxContainer();
        var run = new Button { Name = "ToolsLiveProfile", Text = "Profile live input", ToggleMode = true, Icon = Icon("Play"), TooltipText = "Run the chosen mapping contexts on the editor's input and record every tick (off by default: it records a lot)" };
        run.Toggled += on =>
        {
            if (on) RebuildLivePlayer();
            else FreeLivePlayer();
            run.Icon = Icon(on ? "Stop" : "Play");
        };
        bar.AddChild(run);
        T.LiveStats = new Label { Name = "ToolsLiveStats", SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true, Text = "Pick mapping contexts, then profile. A running game: Debugger → Enhanced Input." };
        bar.AddChild(T.LiveStats);
        root.AddChild(bar);

        var split = new HSplitContainer { SizeFlagsVertical = SizeFlags.ExpandFill, SplitOffsets = new[] { 260 } };
        var left = new VBoxContainer { CustomMinimumSize = new Vector2(220, 0) };
        left.AddChild(Heading("Mapping contexts"));
        T.LiveContexts = new ItemList { Name = "ToolsLiveContexts", SelectMode = ItemList.SelectModeEnum.Multi, SizeFlagsVertical = SizeFlags.ExpandFill, TooltipText = "The contexts the profiled player holds (with their default priorities)" };
        T.LiveContexts.MultiSelected += (_, _) => { if (T.LivePlayer != null) RebuildLivePlayer(); };
        left.AddChild(T.LiveContexts);
        split.AddChild(left);
        var scroll = new ScrollContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        T.LiveProfilerView = new InputProfilerView { Name = "ToolsLiveProfilerView", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(T.LiveProfilerView);
        split.AddChild(scroll);
        root.AddChild(split);
        return root;
    }

    private bool ProfilerShown => _tabs != null && IsVisibleInTree() && _tabs.GetCurrentTabControl()?.Name == ProfilerTabName;

    private void RefreshLiveContexts()
    {
        if (T.LiveContexts == null) return;
        var selected = new HashSet<string>();
        foreach (int i in T.LiveContexts.GetSelectedItems()) selected.Add(T.LiveContexts.GetItemMetadata(i).AsString());
        T.LiveContexts.Clear();
        foreach (var (path, context) in _contexts)
        {
            int i = T.LiveContexts.AddItem($"{context}  ({context.DefaultPriority})");
            T.LiveContexts.SetItemMetadata(i, path);
            if (selected.Contains(path)) T.LiveContexts.Select(i, false);
        }
    }

    private void RebuildLivePlayer()
    {
        FreeLivePlayer();
        var player = new InputPlayer { Name = "ToolsLivePlayer", PollInputMap = false, PollMotionSensors = false, EmitActionSignals = false };
        AddChild(player);   // a plain node under the dock: found again after a reload, freed with it
        int contexts = 0;
        foreach (int i in T.LiveContexts.GetSelectedItems())
        {
            var context = ContextAt(T.LiveContexts.GetItemMetadata(i).AsString());
            if (context == null) continue;
            player.AddContext(context, context.DefaultPriority);
            contexts++;
        }
        T.LivePlayer = player;
        T.LiveProfilerView.Profiler = player.StartProfiling(3000);
        T.LiveStats.Text = contexts == 0 ? "No mapping context picked: nothing to evaluate." : "Profiling — use any device.";
    }

    private void FreeLivePlayer()
    {
        var player = T.LivePlayer;
        T.LivePlayer = null;
        if (player == null || !IsInstanceValid(player)) return;
        player.StopProfiling();
        player.GetParent()?.RemoveChild(player);
        player.Free();
    }

    /// <summary>Feeds editor input to the profiled player while the Profiler tab is shown.</summary>
    private void FeedLiveProfiler(InputEvent @event)
    {
        if (T.LivePlayer != null && ProfilerShown) T.LivePlayer.FeedEvent(@event);
    }

    private double _liveStatsTimer;

    private void ProcessLiveProfiler(double delta)
    {
        var player = T.LivePlayer;
        if (player == null || !IsInstanceValid(player) || !ProfilerShown) return;
        player.Tick(delta);
        _liveStatsTimer += delta;
        if (_liveStatsTimer < 0.25) return;
        _liveStatsTimer = 0;
        var profiler = T.LiveProfilerView.Profiler;
        if (profiler == null) return;
        // Over the ticks kept: processing time, events per tick, input-to-action delay.
        double worstProcess = 0, sumProcess = 0, worstDelay = 0;
        int frames = 0, events = 0, maxEvents = 0;
        foreach (var frame in profiler.Frames)
        {
            frames++;
            sumProcess += frame.ProcessUsec;
            worstProcess = Math.Max(worstProcess, frame.ProcessUsec);
            events += frame.Events.Count;
            maxEvents = Math.Max(maxEvents, frame.Events.Count);
            worstDelay = Math.Max(worstDelay, frame.InputToActionUsec());
        }
        T.LiveStats.Text = frames == 0 ? "Profiling — use any device." : string.Create(CultureInfo.InvariantCulture,
            $"{frames} ticks recorded · processing {sumProcess / frames:0} µs average, {worstProcess:0} µs worst (with profiling on) · events per tick {(double)events / frames:0.##} average, {maxEvents} most · input-to-action up to {worstDelay / 1000.0:0.##} ms");
    }
}
#endif
