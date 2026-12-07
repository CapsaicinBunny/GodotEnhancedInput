#if TOOLS
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The dock's Recordings workspace (laid out by <see cref="TimelineWorkspace"/>): open an <see cref="InputRecording"/>,
/// pick the mapping contexts it was recorded with, and replay it step by step or in real time, with every replayed
/// tick profiled — its timeline, evaluation events and the pipeline of the selected evaluation.
/// </summary>
public partial class EnhancedInputDock
{
    // ------------------------------------------------------------------
    //  Recordings
    // ------------------------------------------------------------------

    private Control BuildRecordingsTab()
    {
        var page = _ui.Column(0);
        page.Name = "Recordings";
        T.ReplayView = new InputProfilerView { Name = "ToolsReplayView" };

        var (bar, row) = _ui.Toolbar();
        row.AddChild(_ui.Button("Open recording…", OpenRecording, "Load", "Open a recording saved with InputRecording.Save (JSON)…"));
        row.AddChild(new VSeparator());
        row.AddChild(_ui.Button("Restart", () => { T.Playback?.Restart(); UpdateReplayUi(); }, "Back", "Replay from the start"));
        row.AddChild(_ui.Button("Step", () => { T.Playback?.Step(); UpdateReplayUi(); }, "Next", "Replay one tick"));
        T.PlayPause = _ui.PrimaryButton("Play", () =>
        {
            if (T.Playback == null) return;
            if (T.Playback.IsPlaying) T.Playback.Pause();
            else T.Playback.Play();
            UpdateReplayUi();
        }, "Play", "Play or pause the replay");
        T.PlayPause.Name = "ToolsPlayPause";
        row.AddChild(T.PlayPause);
        var speed = new OptionButton { TooltipText = "Replay speed" };
        foreach (var s in new[] { "0.25×", "0.5×", "1×", "2×", "4×" }) speed.AddItem(s);
        speed.Selected = 2;
        speed.ItemSelected += i => { if (T.Playback != null) T.Playback.Speed = new[] { 0.25, 0.5, 1.0, 2.0, 4.0 }[i]; };
        row.AddChild(speed);
        T.Seek = new HSlider { Name = "ToolsSeek", MinValue = 0, MaxValue = 0, Step = 1, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter, TooltipText = "Seek (replays from the start when going back)" };
        T.Seek.ValueChanged += v =>
        {
            if (T.Seeking || T.Playback == null) return;
            T.Playback.Seek((int)v);
            UpdateReplayUi();
        };
        row.AddChild(T.Seek);
        T.ReplayPosition = _ui.MutedLabel(string.Empty, small: true);
        T.ReplayPosition.Name = "ToolsReplayPosition";
        T.ReplayPosition.CustomMinimumSize = new Vector2(_ui.Px(110), 0);
        row.AddChild(T.ReplayPosition);
        row.AddChild(_ui.Button("Copy trace", () =>
        {
            var profiler = T.ReplayView.Profiler;
            if (profiler == null) return;
            DisplayServer.ClipboardSet(profiler.ToText(T.ReplayView.Action));
            SetStatus("Trace copied.");
        }, "ActionCopy", "Copy the replayed ticks of the selected action as text"));
        page.AddChild(bar);

        var left = _ui.Column(6);
        left.AddChild(_ui.Subheading("Recording"));
        T.RecordingInfo = _ui.MutedLabel("Open a recording, pick the mapping contexts it was recorded with, then replay it: every replayed tick is profiled.", small: true, wrap: true);
        T.RecordingInfo.Name = "ToolsRecordingInfo";
        left.AddChild(T.RecordingInfo);
        left.AddChild(_ui.Subheading("Mapping contexts"));
        T.ReplayContexts = new ItemList { Name = "ToolsReplayContexts", SelectMode = ItemList.SelectModeEnum.Multi, AutoHeight = true, TooltipText = "Mapping contexts the replay player holds (with their default priorities). Select several with Ctrl." };
        T.ReplayContexts.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        T.ReplayContexts.MultiSelected += (_, _) => RebuildReplayPlayer();
        left.AddChild(T.ReplayContexts);
        left.AddChild(_ui.Subheading("Ticks with input"));
        T.RecordingTicks = new ItemList { Name = "ToolsRecordingTicks", CustomMinimumSize = new Vector2(0, _ui.Px(140)), TooltipText = "Ticks that received input (double-click: replay up to it)" };
        T.RecordingTicks.ItemActivated += i =>
        {
            if (T.Playback == null) return;
            T.Playback.Seek(T.RecordingTicks.GetItemMetadata((int)i).AsInt32());
            UpdateReplayUi();
        };
        left.AddChild(T.RecordingTicks);

        var cards = _ui.Row(10);
        T.ReplayCards = new Label[4];
        string[] captions = { "Tick", "Duration", "Ticks with input", "Speed" };
        for (int i = 0; i < captions.Length; i++)
        {
            cards.AddChild(_ui.StatCard(captions[i], out var value, out _));
            value.Name = $"ReplayCard{i}";
            T.ReplayCards[i] = value;
        }

        T.ReplayParts = new TimelineParts();
        var body = TimelineWorkspace("Replay", T.ReplayView, left, cards, T.ReplayParts);
        page.AddChild(body);
        body.SizeFlagsVertical = SizeFlags.ExpandFill;
        return page;
    }

    private void RefreshReplayContexts()
    {
        if (T.ReplayContexts == null) return;
        var selected = new HashSet<string>();
        foreach (int i in T.ReplayContexts.GetSelectedItems()) selected.Add(T.ReplayContexts.GetItemMetadata(i).AsString());
        T.ReplayContexts.Clear();
        foreach (var (path, context) in _contexts)
        {
            int i = T.ReplayContexts.AddItem($"{context}  ({context.DefaultPriority})");
            T.ReplayContexts.SetItemMetadata(i, path);
            if (selected.Contains(path)) T.ReplayContexts.Select(i, false);
        }
    }

    private void OpenRecording()
    {
        var dialog = new EditorFileDialog
        {
            FileMode = EditorFileDialog.FileModeEnum.OpenFile,
            Access = EditorFileDialog.AccessEnum.Filesystem,
            Title = "Open input recording",
        };
        dialog.AddFilter("*.json", "Input recording");
        dialog.FileSelected += path =>
        {
            LoadRecording(path);
            dialog.QueueFree();
        };
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(800, 500));
    }

    private void LoadRecording(string path)
    {
        var recording = InputRecording.Load(path);
        if (recording == null)
        {
            SetStatus($"{path} is not an input recording.");
            return;
        }
        T.Recording = recording;
        var summary = RecordingInspector.Summarize(recording);
        T.RecordingInfo.Text = $"{path.GetFile()}: {summary.ToString().Replace("\n", "   ")}";
        T.RecordingTicks.Clear();
        var times = RecordingInspector.TickTimes(recording);
        for (int t = 0; t < recording.Ticks.Count; t++)
        {
            var tick = recording.Ticks[t];
            if (tick.Inputs.Count == 0) continue;
            var parts = new List<string>();
            foreach (var input in tick.Inputs) parts.Add(RecordingInspector.Describe(input));
            int i = T.RecordingTicks.AddItem(string.Create(CultureInfo.InvariantCulture, $"{t}  {times[t]:0.000}s  {string.Join(", ", parts)}"));
            T.RecordingTicks.SetItemMetadata(i, t);
            T.RecordingTicks.SetItemTooltip(i, string.Join("\n", parts));
        }
        RefreshReplayContexts();
        RebuildReplayPlayer();
    }

    private void RebuildReplayPlayer()
    {
        FreeReplayPlayer();
        if (T.Recording == null) return;
        T.ReplayPlayer = new InputPlayer { Name = "ToolsReplayPlayer", PollInputMap = false, PollMotionSensors = false, EmitActionSignals = false };
        AddChild(T.ReplayPlayer);   // a plain node under the dock: found again after a reload, freed with it
        foreach (int i in T.ReplayContexts.GetSelectedItems())
        {
            var context = ContextAt(T.ReplayContexts.GetItemMetadata(i).AsString());
            if (context != null) T.ReplayPlayer.AddContext(context, context.DefaultPriority);
        }
        T.ReplayView.Profiler = T.ReplayPlayer.StartProfiling(Math.Clamp(T.Recording.Ticks.Count, 1, 20000));
        T.Playback = new RecordingPlayback(T.ReplayPlayer, T.Recording);
        T.Playback.Restart();
        T.Seeking = true;
        T.Seek.MaxValue = Math.Max(0, T.Recording.Ticks.Count - 1);
        T.Seek.Value = 0;
        T.Seeking = false;
        UpdateReplayUi();
    }

    private void FreeReplayPlayer()
    {
        T.Playback = null;
        if (T.ReplayPlayer != null && IsInstanceValid(T.ReplayPlayer))
        {
            T.ReplayPlayer.GetParent()?.RemoveChild(T.ReplayPlayer);
            T.ReplayPlayer.Free();
        }
        T.ReplayPlayer = null;
    }

    private void UpdateReplayUi()
    {
        if (T.Playback == null) return;
        T.Seeking = true;
        T.Seek.Value = Math.Max(0, T.Playback.Position - 1);
        T.Seeking = false;
        T.ReplayPosition.Text = $"tick {T.Playback.Position} / {T.Playback.Length}";
        T.PlayPause.Text = T.Playback.IsPlaying ? "Pause" : "Play";
        T.PlayPause.Icon = _ui.Icon(T.Playback.IsPlaying ? "Pause" : "Play");
        T.ReplayView.Refresh();
        if (T.ReplayCards != null && T.Recording != null)
        {
            double duration = 0;
            int withInput = 0;
            foreach (var tick in T.Recording.Ticks)
            {
                duration += tick.Delta;
                if (tick.Inputs.Count > 0) withInput++;
            }
            T.ReplayCards[0].Text = $"{T.Playback.Position} / {T.Playback.Length}";
            T.ReplayCards[1].Text = duration.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s";
            T.ReplayCards[2].Text = withInput.ToString(System.Globalization.CultureInfo.InvariantCulture);
            T.ReplayCards[3].Text = T.Playback.Speed.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "×";
        }
        RefreshTimeline(T.ReplayParts, force: !T.Playback.IsPlaying);
    }
}
#endif
