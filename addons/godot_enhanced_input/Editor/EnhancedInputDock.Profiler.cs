#if TOOLS
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The dock's Profiler workspace (laid out by <see cref="TimelineWorkspace"/>): live input from the editor goes through the chosen mapping contexts in a player of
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
        var page = _ui.Column(0);
        page.Name = ProfilerTabName;
        T.LiveProfilerView = new InputProfilerView { Name = "ToolsLiveProfilerView", SizeFlagsHorizontal = SizeFlags.ExpandFill };

        var (bar, row) = _ui.Toolbar();
        var run = new Button { Name = "ToolsLiveProfile", Text = "Profile live input", ToggleMode = true, Icon = _ui.Icon("Play"), TooltipText = "Run the chosen mapping contexts on the editor's input and record every tick (off by default: it records a lot)" };
        run.Toggled += on =>
        {
            if (on) RebuildLivePlayer();
            else FreeLivePlayer();
            run.Icon = _ui.Icon(on ? "Stop" : "Play");
            run.Text = on ? "Stop profiling" : "Profile live input";
        };
        row.AddChild(run);
        T.LiveStats = _ui.MutedLabel("Editor sandbox · a running game: Debugger → Enhanced Input", small: true);
        T.LiveStats.Name = "ToolsLiveStats";
        T.LiveStats.ClipText = true;
        T.LiveStats.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(T.LiveStats);
        var follow = new CheckBox { Text = "Follow", ButtonPressed = true, TooltipText = "Keep the cursor on the newest tick" };
        follow.Toggled += on => T.LiveProfilerView.FollowLatest = on;
        row.AddChild(follow);
        row.AddChild(_ui.Button("Clear", () => { T.LiveProfilerView.Profiler?.Clear(); T.LiveProfilerView.Refresh(); RefreshTimeline(T.LiveParts, force: true); }, "Clear", "Forget the recorded ticks"));
        row.AddChild(_ui.Button("Copy trace", () =>
        {
            var profiler = T.LiveProfilerView.Profiler;
            if (profiler == null) return;
            DisplayServer.ClipboardSet(profiler.ToText(T.LiveProfilerView.Action));
            SetStatus("Trace copied.");
        }, "ActionCopy", "Copy the recorded ticks of the selected action as text"));
        page.AddChild(bar);

        var left = _ui.Column(6);
        left.AddChild(_ui.Subheading("Mapping contexts"));
        T.LiveContexts = new ItemList { Name = "ToolsLiveContexts", SelectMode = ItemList.SelectModeEnum.Multi, AutoHeight = true, TooltipText = "The contexts the profiled player holds (with their default priorities). Select several with Ctrl." };
        T.LiveContexts.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        T.LiveContexts.MultiSelected += (_, _) => { if (T.LivePlayer != null) RebuildLivePlayer(); };
        left.AddChild(T.LiveContexts);
        left.AddChild(_ui.Subheading("Layout"));
        var layoutPick = new OptionButton { Name = LiveLayoutName, ClipText = true, TooltipText = "The binding layout the profiled player uses: the one being edited, the base bindings, or any layout." };
        layoutPick.ItemSelected += _ => ApplyLiveLayout();
        left.AddChild(layoutPick);

        var cards = _ui.Row(10);
        T.LiveCards = new Label[4];
        string[] captions = { "Ticks recorded", "Events / tick", "Evaluation", "Input → action" };
        for (int i = 0; i < captions.Length; i++)
        {
            cards.AddChild(_ui.StatCard(captions[i], out var value, out var sub));
            value.Name = $"LiveCard{i}";
            T.LiveCards[i] = value;
            sub.Name = $"LiveCardSub{i}";
        }

        T.LiveParts = new TimelineParts();
        var body = TimelineWorkspace("Live", T.LiveProfilerView, left, cards, T.LiveParts);
        page.AddChild(body);
        body.SizeFlagsVertical = SizeFlags.ExpandFill;
        return page;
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
        RefreshLiveLayouts();
    }

    // The Profiler's layout picker: found by name (no state is kept on the dock).
    private const string LiveLayoutName = "ToolsLiveLayout";
    private const int LiveFollowsEditing = 0, LiveBase = 1;

    /// <summary>Fills the Profiler's layout picker: follow the editing layout, the base, then every config's layouts.</summary>
    private void RefreshLiveLayouts()
    {
        var picker = Named<OptionButton>(LiveLayoutName);
        if (picker == null) return;
        string kept = picker.Selected > LiveBase ? picker.GetItemMetadata(picker.Selected).AsString() : null;
        int keptIndex = Math.Max(0, picker.Selected);
        picker.Clear();
        picker.AddItem($"Editing layout ({LayoutName(EditingLayout)})");
        picker.AddItem("Base bindings");
        int select = keptIndex <= LiveBase ? keptIndex : 0;
        foreach (var (path, config) in _configs)
            foreach (var layout in config.Layouts)
            {
                if (layout == null) continue;
                picker.AddItem(_configs.Count > 1 ? $"{layout.Name}  ({config.Name})" : layout.Name);
                string key = path + "|" + layout.Id;
                picker.SetItemMetadata(picker.ItemCount - 1, key);
                if (key == kept) select = picker.ItemCount - 1;
            }
        picker.Select(select);
    }

    /// <summary>The layout the profiled player uses, as picked.</summary>
    private InputBindingLayout LiveLayout()
    {
        var picker = Named<OptionButton>(LiveLayoutName);
        if (picker == null || picker.Selected <= LiveFollowsEditing) return EditingLayout;
        if (picker.Selected == LiveBase) return null;
        var key = picker.GetItemMetadata(picker.Selected).AsString().Split('|');
        return key.Length == 2 ? _configs.FirstOrDefault(c => c.Path == key[0]).Config?.FindLayout(key[1]) : null;
    }

    /// <summary>Switches the profiled player to the picked layout (it keeps its contexts; changed bindings start afresh).</summary>
    private void ApplyLiveLayout()
    {
        var player = T.LivePlayer;
        if (player == null || !IsInstanceValid(player)) return;
        player.SetLayout(LiveLayout());
        T.LiveStats.Text = $"Profiling in {LayoutName(player.Layout)} — use any device.";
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
        player.SetLayout(LiveLayout());
        T.LivePlayer = player;
        T.LiveProfilerView.Profiler = player.StartProfiling(3000);
        T.LiveStats.Text = contexts == 0 ? "No mapping context picked: nothing to evaluate." : $"Profiling in {LayoutName(player.Layout)} — use any device.";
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

    private static void SetCardSub(Label value, string text)
    {
        if (value.GetParent()?.GetChildCount() > 2 && value.GetParent().GetChild(2) is Label sub)
        {
            sub.Text = text;
            sub.Visible = text.Length > 0;
        }
    }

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
        T.LiveStats.Text = frames == 0 ? $"Profiling in {LayoutName(player.Layout)} — use any device."
            : $"Profiling the editor's input in {LayoutName(player.Layout)} · a running game: Debugger → Enhanced Input";
        if (T.LiveCards != null && frames > 0)
        {
            T.LiveCards[0].Text = frames.ToString(CultureInfo.InvariantCulture);
            T.LiveCards[1].Text = ((double)events / frames).ToString("0.##", CultureInfo.InvariantCulture);
            T.LiveCards[2].Text = string.Create(CultureInfo.InvariantCulture, $"{sumProcess / frames:0} µs");
            T.LiveCards[3].Text = string.Create(CultureInfo.InvariantCulture, $"{worstDelay / 1000.0:0.##} ms");
            SetCardSub(T.LiveCards[1], $"{maxEvents} most");
            SetCardSub(T.LiveCards[2], string.Create(CultureInfo.InvariantCulture, $"{worstProcess:0} µs worst, with profiling on"));
            SetCardSub(T.LiveCards[3], "worst, over the ticks kept");
        }
        RefreshTimeline(T.LiveParts, force: true);
    }
}
#endif
