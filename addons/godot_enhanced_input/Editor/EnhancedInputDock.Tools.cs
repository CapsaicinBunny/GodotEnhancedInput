#if TOOLS
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The dock's developer tools: the device inspector (each device's controls, measured per-control statistics,
/// output testing, a shareable report) on the Devices tab, the Calibration tab, and the Recordings tab
/// (inspect and replay captured sessions through chosen mapping contexts, with the pipeline profiled).
/// </summary>
public partial class EnhancedInputDock
{
    // Pseudo device ids for the device list (joypads use their index).
    private const int KeyboardMouseItem = -10, TouchItem = -11, PenItem = -12;

    // The tools keep their state in a plain C# object rather than in fields of the dock: the dock's
    // own fields are what the editor saves when it reloads the C# assembly, and keeping their number as
    // it was avoids a crash seen in Godot 4.8-beta4 on that path. After a reload the state is made again
    // and the tools' controls are found by name (a loaded recording has to be opened again).
    private sealed class ToolsState
    {
        public int Inspected = -1;
        public Tree ControlTree;
        public Label Findings;
        public CheckButton MonitorOn;
        public readonly InputChannelMonitor Monitor = new();
        public OutputTester Tester;
        public OptionButton Patterns;
        public HSlider Weak, Strong;
        public SpinBox Seconds;
        public CheckButton CycleLight;
        public double SinceInspectorRefresh;
        public CalibrationWizard Wizard;
        public ItemList Calibrations;
        public readonly List<CalibrationResult> Results = new();
        public InputRecording Recording;
        public InputPlayer ReplayPlayer;
        public RecordingPlayback Playback;
        public ItemList RecordingTicks, ReplayContexts;
        public Label RecordingInfo, ReplayPosition;
        public HSlider Seek;
        public Button PlayPause;
        public InputProfilerView ReplayView;
        public bool Seeking;
        public StickVisualizer LeftStick, RightStick;
        public AxisHistoryPlot Triggers;
        public Vector2 LeftValue, RightValue;
        public double RedrawTimer;
    }

    private ToolsState _toolsState;

    private ToolsState T => _toolsState ??= RecoverTools();

    private OutputTester Tester => T.Tester ??= new OutputTester();

    private TNode Named<TNode>(string name) where TNode : Node => FindChild(name, true, false) as TNode;

    /// <summary>A new state for controls built before the editor reloaded the assembly.</summary>
    private ToolsState RecoverTools()
    {
        var state = new ToolsState();
        _toolsState = state;
        if (GetChildCount() == 0) return state;   // being built: the builders fill it in
        state.ControlTree = Named<Tree>("ToolsControlTree");
        state.Findings = Named<Label>("ToolsFindings");
        state.MonitorOn = Named<CheckButton>("ToolsMonitorOn");
        state.Patterns = Named<OptionButton>("ToolsPatterns");
        state.Weak = Named<HSlider>("ToolsWeak");
        state.Strong = Named<HSlider>("ToolsStrong");
        state.Seconds = Named<SpinBox>("ToolsSeconds");
        state.CycleLight = Named<CheckButton>("ToolsCycleLight");
        state.Wizard = Named<CalibrationWizard>("ToolsWizard");
        state.Calibrations = Named<ItemList>("ToolsCalibrations");
        state.RecordingTicks = Named<ItemList>("ToolsRecordingTicks");
        state.ReplayContexts = Named<ItemList>("ToolsReplayContexts");
        state.RecordingInfo = Named<Label>("ToolsRecordingInfo");
        state.ReplayPosition = Named<Label>("ToolsReplayPosition");
        state.Seek = Named<HSlider>("ToolsSeek");
        state.PlayPause = Named<Button>("ToolsPlayPause");
        state.ReplayView = Named<InputProfilerView>("ToolsReplayView");
        state.LeftStick = Named<StickVisualizer>("ToolsLeftStick");
        state.RightStick = Named<StickVisualizer>("ToolsRightStick");
        state.Triggers = Named<AxisHistoryPlot>("ToolsTriggers");
        var orphan = Named<InputPlayer>("ToolsReplayPlayer");
        if (orphan != null)
        {
            RemoveChild(orphan);
            orphan.Free();
        }
        return state;
    }

    // ------------------------------------------------------------------
    //  Devices: inspector, diagnostics, output testing, report
    // ------------------------------------------------------------------

    private Control BuildDeviceTools()
    {
        var box = new VBoxContainer();

        box.AddChild(Heading("Sticks and triggers"));
        var sticks = new HBoxContainer();
        T.LeftStick = new StickVisualizer { Name = "ToolsLeftStick", Title = "Left Stick", CustomMinimumSize = new Vector2(300, 400), TrailColor = new Color(0.2f, 0.6f, 1f) };
        sticks.AddChild(T.LeftStick);
        T.RightStick = new StickVisualizer { Name = "ToolsRightStick", Title = "Right Stick", CustomMinimumSize = new Vector2(300, 400), TrailColor = new Color(0.95f, 0.55f, 0.15f) };
        sticks.AddChild(T.RightStick);
        T.Triggers = new AxisHistoryPlot { Name = "ToolsTriggers", Title = "Triggers", RangeMin = 0f, RangeMax = 1f, CustomMinimumSize = new Vector2(360, 200), SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkBegin };
        T.Triggers.SetChannels("Left", "Right");
        sticks.AddChild(T.Triggers);
        box.AddChild(sticks);
        box.AddChild(new Label
        {
            Text = "Move a stick slowly for its resolution, rotate it around its edge for circularity, let go for drift. Rates are how often changed values reached the editor (measured), not the pad's polling rate.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        });

        box.AddChild(Heading("Controls"));
        T.ControlTree = new Tree { Name = "ToolsControlTree", Columns = 6, ColumnTitlesVisible = true, HideRoot = true, CustomMinimumSize = new Vector2(0, 180), SelectMode = Tree.SelectModeEnum.Row };
        string[] titles = { "Control", "Path", "Value", "Range", "Measured rate", "Rest / noise / reached" };
        for (int i = 0; i < titles.Length; i++)
        {
            T.ControlTree.SetColumnTitle(i, titles[i]);
            T.ControlTree.SetColumnExpand(i, i < 2 || i == 5);
        }
        T.ControlTree.ItemActivated += () =>
        {
            var path = T.ControlTree.GetSelected()?.GetText(1);
            if (!string.IsNullOrEmpty(path) && SelectedBinding() != null) { _pathEdit.Text = path; ApplyPath(path); }
        };
        T.ControlTree.TooltipText = "Each control the device offers (double-click: use its path for the selected mapping). The measured rate is how often changed values arrived — a lower bound, not the hardware polling rate.";
        box.AddChild(T.ControlTree);

        var diag = new HBoxContainer();
        T.MonitorOn = new CheckButton { Name = "ToolsMonitorOn", Text = "Measure", ButtonPressed = true, TooltipText = "Measure drift, noise, range and arrival rate of every control while this tab is open" };
        diag.AddChild(T.MonitorOn);
        diag.AddChild(ToolButton("Clear", "Forget what was measured", ClearMeasurements, "Clear"));
        diag.AddChild(ToolButton("Save", "Save a diagnostics report (devices, controls, measurements, calibrations) as .json or .txt…", ExportReport, "Export report…"));
        diag.AddChild(ToolButton("ActionCopy", "Copy the diagnostics report as text", () =>
        {
            DisplayServer.ClipboardSet(BuildReport().ToText());
            SetStatus("Report copied.");
        }, "Copy report"));
        box.AddChild(diag);
        T.Findings = new Label { Name = "ToolsFindings", AutowrapMode = TextServer.AutowrapMode.WordSmart, Text = "" };
        T.Findings.AddThemeColorOverride("font_color", WarningColor);
        box.AddChild(T.Findings);

        box.AddChild(Heading("Output testing"));
        var motors = new HBoxContainer();
        motors.AddChild(new Label { Text = "Weak" });
        T.Weak = new HSlider { Name = "ToolsWeak", MinValue = 0, MaxValue = 1, Step = 0.05, Value = 0.5, CustomMinimumSize = new Vector2(80, 0) };
        motors.AddChild(T.Weak);
        motors.AddChild(new Label { Text = "Strong" });
        T.Strong = new HSlider { Name = "ToolsStrong", MinValue = 0, MaxValue = 1, Step = 0.05, Value = 0.8, CustomMinimumSize = new Vector2(80, 0) };
        motors.AddChild(T.Strong);
        T.Seconds = new SpinBox { Name = "ToolsSeconds", MinValue = 0.05, MaxValue = 5, Step = 0.05, Value = 0.4, TooltipText = "Seconds" };
        motors.AddChild(T.Seconds);
        motors.AddChild(new Label { Text = "s" });
        var rumble = new Button { Text = "Rumble", Icon = Icon("AudioStreamPlayer") };
        rumble.Pressed += () => { if (_selectedPad >= 0) { Tester.Rumble(_selectedPad, (float)T.Weak.Value, (float)T.Strong.Value, (float)T.Seconds.Value); ShowOutputLog(); } };
        motors.AddChild(rumble);
        box.AddChild(motors);

        var effects = new HBoxContainer();
        T.Patterns = new OptionButton { Name = "ToolsPatterns" };
        foreach (var (name, _) in OutputTester.Patterns) T.Patterns.AddItem(name);
        effects.AddChild(T.Patterns);
        var play = new Button { Text = "Play pattern" };
        play.Pressed += () =>
        {
            if (_selectedPad < 0) return;
            Tester.PlayDirect(OutputTester.Patterns[T.Patterns.Selected].Effect, _selectedPad);
            ShowOutputLog();
        };
        effects.AddChild(play);
        var stop = new Button { Text = "Stop" };
        stop.Pressed += () => { if (_selectedPad >= 0) { Tester.Stop(_selectedPad); T.CycleLight.ButtonPressed = false; ShowOutputLog(); } };
        effects.AddChild(stop);
        effects.AddChild(new Label { Text = "Light" });
        _lightColor = new ColorPickerButton { Color = Colors.Blue, CustomMinimumSize = new Vector2(48, 0), TooltipText = "Light colour (pads with a light)" };
        _lightColor.ColorChanged += c => { if (_selectedPad >= 0 && Input.HasJoyLight(_selectedPad)) { Tester.SetLight(_selectedPad, c); ShowOutputLog(); } };
        effects.AddChild(_lightColor);
        T.CycleLight = new CheckButton { Name = "ToolsCycleLight", Text = "Cycle" };
        T.CycleLight.Toggled += on => Tester.CycleLight(on && _selectedPad >= 0 && Input.HasJoyLight(_selectedPad) ? _selectedPad : -1);
        effects.AddChild(T.CycleLight);
        box.AddChild(effects);
        return box;
    }

    private void ShowOutputLog()
    {
        if (Tester.Log.Count > 0) SetStatus(Tester.Log[^1]);
    }

    /// <summary>Feeds every event to the hardware monitor while the Devices tab is shown.</summary>
    private void ObserveForDiagnostics(InputEvent @event)
    {
        if (_tabs == null || _tabs.CurrentTab != 3 || !IsVisibleInTree()) return;
        ulong now = Time.GetTicksUsec();
        if (@event is InputEventJoypadMotion motion && motion.Device == _selectedPad) ShowMotion(motion, now);
        if (T.MonitorOn == null || !T.MonitorOn.ButtonPressed) return;
        T.Monitor.Observe(@event, now);
    }

    /// <summary>Feeds the stick plots and the trigger graph from the selected pad's own events (real arrival times).</summary>
    private void ShowMotion(InputEventJoypadMotion motion, ulong usec)
    {
        var t = T;
        if (t.LeftStick == null) return;
        switch (motion.Axis)
        {
            case JoyAxis.LeftX: t.LeftValue.X = motion.AxisValue; t.LeftStick.Analyzer.Add(t.LeftValue, usec); break;
            case JoyAxis.LeftY: t.LeftValue.Y = motion.AxisValue; t.LeftStick.Analyzer.Add(t.LeftValue, usec); break;
            case JoyAxis.RightX: t.RightValue.X = motion.AxisValue; t.RightStick.Analyzer.Add(t.RightValue, usec); break;
            case JoyAxis.RightY: t.RightValue.Y = motion.AxisValue; t.RightStick.Analyzer.Add(t.RightValue, usec); break;
            case JoyAxis.TriggerLeft: t.Triggers.Add(0, motion.AxisValue, usec / 1_000_000.0); break;
            case JoyAxis.TriggerRight: t.Triggers.Add(1, motion.AxisValue, usec / 1_000_000.0); break;
        }
    }

    private void ClearMeasurements()
    {
        T.Monitor.Clear();
        T.LeftStick?.Analyzer.Clear();
        T.RightStick?.Analyzer.Clear();
        T.Triggers?.Clear();
        RefreshInspector();
    }

    private InputDeviceLayout InspectedLayout() => T.Inspected switch
    {
        KeyboardMouseItem => InputDeviceLayout.KeyboardMouse,
        TouchItem => InputDeviceLayout.Touch,
        PenItem => InputDeviceLayout.Pen,
        >= 0 => DiagnosticsReport.JoypadEntry(T.Inspected).Layout,
        _ => null,
    };

    private static string Range(InputControlDescriptor c)
    {
        static string N(float v) => Math.Abs(v) >= 1e30f ? "∞" : v.ToString("0.##", CultureInfo.InvariantCulture);
        return $"{N(c.Minimum)}…{N(c.Maximum)}{(c.Unit.Length > 0 ? " " + c.Unit : "")}";
    }

    private void RefreshInspector()
    {
        if (T.ControlTree == null) return;
        T.ControlTree.Clear();
        var root = T.ControlTree.CreateItem();
        var layout = InspectedLayout();
        if (layout == null) return;
        var keys = new List<SourceKey>();
        foreach (var c in layout.Controls)
        {
            // The keyboard has a row per key; only show keys that were measured, plus the mouse.
            var stats = StatsOf(c, keys);
            if (T.Inspected == KeyboardMouseItem && c.Path.StartsWith("key:", StringComparison.Ordinal) && stats.Count == 0) continue;
            var item = T.ControlTree.CreateItem(root);
            item.SetText(0, c.DisplayName);
            item.SetText(1, c.Path);
            item.SetText(2, $"{c.ValueKind}, {c.Nature}{(c.IsNoisy ? ", noisy" : "")}{(c.IsTracked ? ", tracked" : "")}{(c.IsRebindable ? "" : ", fixed")}");
            item.SetText(3, Range(c));
            if (stats.Count == 0) continue;
            double rate = 0;
            var parts = new List<string>();
            foreach (var s in stats)
            {
                rate = Math.Max(rate, s.SampleRate);
                parts.Add(s.IsAnalog
                    ? string.Create(CultureInfo.InvariantCulture, $"{s.RestMean.X:0.000} ±{s.Noise:0.000}  [{s.Min.X:0.00}…{s.Max.X:0.00}]")
                    : $"{s.Samples} presses/releases");
            }
            item.SetText(4, string.Create(CultureInfo.InvariantCulture, $"{rate:0.#}/s"));
            item.SetText(5, string.Join("   ", parts));
        }
        var findings = T.Monitor.Findings();
        T.Findings.Text = findings.Count == 0 ? "" : string.Join("\n", findings);
    }

    /// <summary>The measured statistics of the channels a control reads (on the inspected joypad).</summary>
    private List<ControlStatistics> StatsOf(InputControlDescriptor control, List<SourceKey> keys)
    {
        var result = new List<ControlStatistics>();
        InputSource source;
        try { source = control.CreateSource(); }
        catch (Exception) { return result; }
        if (source == null) return result;
        keys.Clear();
        source.CollectKeys(keys);
        foreach (var key in keys)
        {
            var exact = T.Inspected >= 0 && key.IsJoypad ? key with { Device = T.Inspected } : key;
            var stats = T.Monitor.Get(exact);
            if (stats != null) result.Add(stats);
        }
        return result;
    }

    private DiagnosticsReport BuildReport()
    {
        var report = DiagnosticsReport.Capture(null);
        report.Hardware = T.Monitor;
        report.Calibrations.AddRange(T.Results);
        return report;
    }

    private void ExportReport()
    {
        var dialog = new EditorFileDialog
        {
            FileMode = EditorFileDialog.FileModeEnum.SaveFile,
            Access = EditorFileDialog.AccessEnum.Filesystem,
            Title = "Save diagnostics report",
            CurrentFile = "input_report.json",
        };
        dialog.AddFilter("*.json", "JSON");
        dialog.AddFilter("*.txt", "Text");
        dialog.FileSelected += path =>
        {
            var error = BuildReport().Save(path);
            SetStatus(error == Error.Ok ? $"Saved {path}." : $"Could not save {path}: {error}.");
            dialog.QueueFree();
        };
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(800, 500));
    }

    // ------------------------------------------------------------------
    //  Calibration
    // ------------------------------------------------------------------

    private Control BuildCalibrationTab()
    {
        var split = new HSplitContainer { Name = "Calibration", SplitOffsets = new[] { 420 } };
        T.Wizard = new CalibrationWizard { Name = "ToolsWizard", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        T.Wizard.CalibrationFinished += OnWizardFinished;
        split.AddChild(T.Wizard);

        var right = new VBoxContainer();
        right.AddChild(Heading("Results"));
        T.Calibrations = new ItemList { Name = "ToolsCalibrations", SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 100) };
        right.AddChild(T.Calibrations);
        var buttons = new HBoxContainer();
        buttons.AddChild(ToolButton("Save", "Write the selected result into a DeviceProfile resource (new or existing) for this pad…", SaveCalibration, "Save to device profile…"));
        buttons.AddChild(ToolButton("ActionCopy", "Copy the selected result", () =>
        {
            var r = SelectedCalibration();
            if (r != null) DisplayServer.ClipboardSet(r.ToString());
        }, "Copy"));
        right.AddChild(buttons);
        right.AddChild(new Label
        {
            Text = "Results apply to a DeviceProfile (per-axis calibration, before anything else sees the input), a CalibrationModifier, a deadzone, an AdaptiveDeadzoneModifier or a GyroCalibrationModifier — see docs/recording-and-tools.md.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        });
        split.AddChild(right);
        return split;
    }

    private void OnWizardFinished(int target, int device)
    {
        var result = T.Wizard.Result;
        if (result == null) return;
        T.Results.Add(result);
        int i = T.Calibrations.AddItem(result.ToString());
        T.Calibrations.Select(i);
        SetStatus("Calibrated: " + result);
    }

    private CalibrationResult SelectedCalibration()
    {
        var selected = T.Calibrations.GetSelectedItems();
        return selected.Length == 0 || selected[0] >= T.Results.Count ? null : T.Results[selected[0]];
    }

    private void SaveCalibration()
    {
        var result = SelectedCalibration();
        if (result == null) { SetStatus("Select a calibration result first."); return; }
        var dialog = new EditorFileDialog
        {
            FileMode = EditorFileDialog.FileModeEnum.SaveFile,
            Access = EditorFileDialog.AccessEnum.Resources,
            Title = "Device profile to write the calibration into",
            CurrentFile = "device_profile.tres",
        };
        dialog.AddFilter("*.tres", "Device profile");
        dialog.FileSelected += path =>
        {
            var profile = ResourceLoader.Exists(path) ? ResourceLoader.Load<DeviceProfile>(path, cacheMode: ResourceLoader.CacheMode.Replace) : null;
            if (profile == null)
            {
                profile = new DeviceProfile();
                if (result.Device >= 0 && Input.GetConnectedJoypads().Contains(result.Device))
                {
                    profile.DisplayName = Input.GetJoyName(result.Device);
                    profile.Guids = new[] { Input.GetJoyGuid(result.Device) };
                    profile.Role = result.Target switch
                    {
                        CalibrationTarget.Wheel => DeviceRole.Wheel,
                        CalibrationTarget.Pedal => DeviceRole.Pedals,
                        _ => InputDeviceInfo.GuessJoypadRole(profile.DisplayName),
                    };
                }
            }
            result.ApplyTo(profile);
            var error = ResourceSaver.Save(profile, path);
            SetStatus(error == Error.Ok ? $"Calibration written to {path}." : $"Could not save {path}: {error}.");
            dialog.QueueFree();
        };
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(800, 500));
    }

    // ------------------------------------------------------------------
    //  Recordings
    // ------------------------------------------------------------------

    private Control BuildRecordingsTab()
    {
        var root = new VBoxContainer { Name = "Recordings" };
        var bar = new HBoxContainer();
        bar.AddChild(ToolButton("Load", "Open a recording saved with InputRecording.Save (JSON)…", OpenRecording, "Open recording…"));
        bar.AddChild(ToolButton("Back", "Replay from the start", () => { T.Playback?.Restart(); UpdateReplayUi(); }, "Restart"));
        bar.AddChild(ToolButton("Next", "Replay one tick", () => { T.Playback?.Step(); UpdateReplayUi(); }, "Step"));
        T.PlayPause = ToolButton("Play", "Play or pause the replay", () =>
        {
            if (T.Playback == null) return;
            if (T.Playback.IsPlaying) T.Playback.Pause();
            else T.Playback.Play();
            UpdateReplayUi();
        }, "Play");
        T.PlayPause.Name = "ToolsPlayPause";
        bar.AddChild(T.PlayPause);
        var speed = new OptionButton { TooltipText = "Replay speed" };
        foreach (var s in new[] { "0.25×", "0.5×", "1×", "2×", "4×" }) speed.AddItem(s);
        speed.Selected = 2;
        speed.ItemSelected += i => { if (T.Playback != null) T.Playback.Speed = new[] { 0.25, 0.5, 1.0, 2.0, 4.0 }[i]; };
        bar.AddChild(speed);
        T.Seek = new HSlider { Name = "ToolsSeek", MinValue = 0, MaxValue = 0, Step = 1, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter, TooltipText = "Seek (replays from the start when going back)" };
        T.Seek.ValueChanged += v =>
        {
            if (T.Seeking || T.Playback == null) return;
            T.Playback.Seek((int)v);
            UpdateReplayUi();
        };
        bar.AddChild(T.Seek);
        T.ReplayPosition = new Label { Name = "ToolsReplayPosition", Text = "", CustomMinimumSize = new Vector2(120, 0) };
        bar.AddChild(T.ReplayPosition);
        root.AddChild(bar);

        T.RecordingInfo = new Label { Name = "ToolsRecordingInfo", Text = "Open a recording to inspect it. Pick the mapping contexts it was recorded with, then replay it: the pipeline of every replayed tick is profiled.", AutowrapMode = TextServer.AutowrapMode.WordSmart };
        root.AddChild(T.RecordingInfo);

        var split = new HSplitContainer { SizeFlagsVertical = SizeFlags.ExpandFill, SplitOffsets = new[] { 320 } };
        var left = new VSplitContainer { CustomMinimumSize = new Vector2(240, 0) };
        T.ReplayContexts = new ItemList { Name = "ToolsReplayContexts", SelectMode = ItemList.SelectModeEnum.Multi, CustomMinimumSize = new Vector2(0, 80), TooltipText = "Mapping contexts the replay player holds (with their default priorities)" };
        T.ReplayContexts.MultiSelected += (_, _) => RebuildReplayPlayer();
        left.AddChild(T.ReplayContexts);
        T.RecordingTicks = new ItemList { Name = "ToolsRecordingTicks", SizeFlagsVertical = SizeFlags.ExpandFill, TooltipText = "Ticks that received input (double-click: replay up to it)" };
        T.RecordingTicks.ItemActivated += i =>
        {
            if (T.Playback == null) return;
            T.Playback.Seek(T.RecordingTicks.GetItemMetadata((int)i).AsInt32());
            UpdateReplayUi();
        };
        left.AddChild(T.RecordingTicks);
        split.AddChild(left);
        T.ReplayView = new InputProfilerView { Name = "ToolsReplayView" };
        split.AddChild(T.ReplayView);
        root.AddChild(split);
        return root;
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
        T.PlayPause.Icon = Icon(T.Playback.IsPlaying ? "Pause" : "Play");
        T.ReplayView.Refresh();
    }

    // ------------------------------------------------------------------
    //  Live input
    // ------------------------------------------------------------------

    private Control BuildLiveTab()
    {
        var view = new InputScopeView { Name = "Live input", SaveToUserFolder = false };
        view.SaveRequested += SaveCapture;
        return view;
    }

    private InputScopeView LiveView => Named<InputScopeView>("Live input");

    private void SaveCapture()
    {
        var dialog = new EditorFileDialog
        {
            FileMode = EditorFileDialog.FileModeEnum.SaveFile,
            Access = EditorFileDialog.AccessEnum.Filesystem,
            Title = "Save input capture",
            CurrentFile = "input_capture.csv",
        };
        dialog.AddFilter("*.csv", "CSV (one row per sample)");
        dialog.AddFilter("*.json", "JSON (statistics and samples)");
        dialog.FileSelected += path =>
        {
            var error = LiveView?.SaveTo(path) ?? Error.Unavailable;
            SetStatus(error == Error.Ok ? $"Saved {path}." : $"Could not save {path}: {error}.");
            dialog.QueueFree();
        };
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(800, 500));
    }

    // ------------------------------------------------------------------
    //  Per frame and teardown
    // ------------------------------------------------------------------

    private void ProcessTools(double delta)
    {
        T.Tester?.Update(delta);
        if (_tabs == null || !IsVisibleInTree()) return;
        if (_tabs.CurrentTab == 3)
        {
            T.RedrawTimer += delta;
            if (T.RedrawTimer >= 1.0 / 30.0 && T.LeftStick != null)
            {
                T.RedrawTimer = 0;
                T.LeftStick.QueueRedraw();
                T.RightStick.QueueRedraw();
                T.Triggers.QueueRedraw();
            }
            T.SinceInspectorRefresh += delta;
            if (T.SinceInspectorRefresh >= 0.5)
            {
                T.SinceInspectorRefresh = 0;
                RefreshInspector();
            }
        }
        if (T.Playback != null && T.Playback.IsPlaying)
        {
            T.Playback.Update(delta);
            UpdateReplayUi();
        }
    }

    private void ExitTools()
    {
        FreeReplayPlayer();
        if (T.Tester == null || (!T.Tester.IsPlaying && !T.Tester.IsCyclingLight)) return;
        foreach (int pad in Input.GetConnectedJoypads()) Tester.Stop(pad);
    }
}
#endif
