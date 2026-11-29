#if TOOLS
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The dock's developer tools: the Calibration tab, the Recordings tab (inspect and replay captured sessions
/// through chosen mapping contexts, with the pipeline profiled), and the Live input tab — every channel graphed
/// and logged, with the device inspector under it (each device's identity and controls, measured per-control
/// statistics, output testing, a shareable report).
/// </summary>
public partial class EnhancedInputDock
{
    // Pseudo device ids for the device list (joypads use their index).
    private const int KeyboardMouseItem = -10, TouchItem = -11, PenItem = -12, NoDeviceItem = int.MinValue;
    private const string LiveTabName = "Live input";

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
        public OptionButton DevicePicker;
        public Label DeviceInfo;
        public Control Output;
        public Button OutputToggle;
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
        state.DevicePicker = Named<OptionButton>("ToolsDevicePicker");
        state.OutputToggle = Named<Button>("ToolsOutputToggle");
        state.DeviceInfo = Named<Label>("ToolsDeviceInfo");
        state.Output = Named<Control>("ToolsOutput");
        var orphan = Named<InputPlayer>("ToolsReplayPlayer");
        if (orphan != null)
        {
            RemoveChild(orphan);
            orphan.Free();
        }
        return state;
    }

    // ------------------------------------------------------------------
    //  Devices (under the live view): inspector, diagnostics, output testing, report
    // ------------------------------------------------------------------

    private const string SettingsSection = "enhanced_input";

    /// <summary>A view toggle remembered for this project (editor settings, not the project files).</summary>
    private static bool ViewSetting(string key, bool fallback)
        => EditorInterface.Singleton.GetEditorSettings()?.GetProjectMetadata(SettingsSection, key, fallback).AsBool() ?? fallback;

    private static void SaveViewSetting(string key, bool on) => EditorInterface.Singleton.GetEditorSettings()?.SetProjectMetadata(SettingsSection, key, on);

    /// <summary>
    /// The device inspector under the live view: one row with the device, a summary of it, measuring, the report and
    /// the output testing toggle; the output testing rows when switched on; the findings; the device's controls.
    /// </summary>
    private Control BuildDevicePanel()
    {
        var box = new VBoxContainer { Name = "ToolsDevicePanel", CustomMinimumSize = new Vector2(0, 190) };
        var header = new HBoxContainer();
        header.AddChild(Heading("Device"));
        T.DevicePicker = new OptionButton { Name = "ToolsDevicePicker", CustomMinimumSize = new Vector2(260, 0), TooltipText = "The device to inspect" };
        T.DevicePicker.ItemSelected += i => SelectPad(T.DevicePicker.GetItemMetadata((int)i).AsInt32());
        header.AddChild(T.DevicePicker);
        T.DeviceInfo = new Label { Name = "ToolsDeviceInfo", ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass, VerticalAlignment = VerticalAlignment.Center };
        header.AddChild(T.DeviceInfo);

        T.MonitorOn = new CheckButton { Name = "ToolsMonitorOn", Text = "Measure", ButtonPressed = true, TooltipText = "Measure drift, noise, range and arrival rate of every control while this tab is open" };
        header.AddChild(T.MonitorOn);
        header.AddChild(ToolButton("Clear", "Forget what was measured", ClearMeasurements));
        var report = new MenuButton { Text = "Report", Icon = Icon("Save"), TooltipText = "The diagnostics report: devices, controls, measurements, calibrations" };
        report.GetPopup().AddItem("Export report…", 0);
        report.GetPopup().AddItem("Copy report", 1);
        report.GetPopup().IdPressed += OnReportMenu;
        header.AddChild(report);
        T.OutputToggle = new Button { Name = "ToolsOutputToggle", Text = "Output testing", ToggleMode = true, ButtonPressed = ViewSetting("live_outputs", false), Icon = Icon("AudioStreamPlayer"), TooltipText = "Rumble, patterns and light of the selected pad" };
        T.OutputToggle.Toggled += OnOutputToggled;
        header.AddChild(T.OutputToggle);
        box.AddChild(header);

        box.AddChild(BuildOutputTesting());
        T.Findings = new Label { Name = "ToolsFindings", AutowrapMode = TextServer.AutowrapMode.WordSmart, Text = "", Visible = false };
        T.Findings.AddThemeColorOverride("font_color", WarningColor);
        box.AddChild(T.Findings);

        T.ControlTree = new Tree { Name = "ToolsControlTree", Columns = 6, ColumnTitlesVisible = true, HideRoot = true, SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 110), SelectMode = Tree.SelectModeEnum.Row };
        string[] titles = { "Control", "Path", "Kind", "Range", "Rate", "Rest ± noise  [reached]" };
        int[] widths = { 140, 150, 72, 80, 70, 200 };
        for (int i = 0; i < titles.Length; i++)
        {
            T.ControlTree.SetColumnTitle(i, titles[i]);
            T.ControlTree.SetColumnExpand(i, i is 0 or 1 or 5);
            T.ControlTree.SetColumnCustomMinimumWidth(i, widths[i]);
        }
        T.ControlTree.SetColumnExpandRatio(5, 2);
        T.ControlTree.ItemActivated += () =>
        {
            var path = T.ControlTree.GetSelected()?.GetText(1);
            if (!string.IsNullOrEmpty(path) && SelectedBinding() != null) { _pathEdit.Text = path; ApplyPath(path); }
        };
        T.ControlTree.TooltipText = "Each control the device offers (double-click: use its path for the selected mapping). The rate is how often changed values arrived — a lower bound, not the hardware polling rate.";
        box.AddChild(T.ControlTree);
        return box;
    }

    private void OnReportMenu(long id)
    {
        if (id == 0)
        {
            ExportReport();
            return;
        }
        DisplayServer.ClipboardSet(BuildReport().ToText());
        SetStatus("Report copied.");
    }

    private void OnOutputToggled(bool on)
    {
        SaveViewSetting("live_outputs", on);
        UpdateOutputTesting();
    }

    /// <summary>Output testing shows for a pad when its toggle is on.</summary>
    private void UpdateOutputTesting()
    {
        if (T.OutputToggle != null) T.OutputToggle.Disabled = _selectedPad < 0;
        if (T.Output != null) T.Output.Visible = _selectedPad >= 0 && T.OutputToggle != null && T.OutputToggle.ButtonPressed;
    }

    private Control BuildOutputTesting()
    {
        var output = new HFlowContainer { Name = "ToolsOutput" };
        T.Output = output;
        output.AddChild(new Label { Text = "Weak" });
        T.Weak = new HSlider { Name = "ToolsWeak", MinValue = 0, MaxValue = 1, Step = 0.05, Value = 0.5, CustomMinimumSize = new Vector2(80, 0), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        output.AddChild(T.Weak);
        output.AddChild(new Label { Text = "Strong" });
        T.Strong = new HSlider { Name = "ToolsStrong", MinValue = 0, MaxValue = 1, Step = 0.05, Value = 0.8, CustomMinimumSize = new Vector2(80, 0), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        output.AddChild(T.Strong);
        T.Seconds = new SpinBox { Name = "ToolsSeconds", MinValue = 0.05, MaxValue = 5, Step = 0.05, Value = 0.4, TooltipText = "How long to rumble" };
        output.AddChild(T.Seconds);
        output.AddChild(new Label { Text = "s" });
        var rumble = new Button { Text = "Rumble", Icon = Icon("AudioStreamPlayer") };
        rumble.Pressed += () => { if (_selectedPad >= 0) { Tester.Rumble(_selectedPad, (float)T.Weak.Value, (float)T.Strong.Value, (float)T.Seconds.Value); ShowOutputLog(); } };
        output.AddChild(rumble);
        output.AddChild(new VSeparator());

        T.Patterns = new OptionButton { Name = "ToolsPatterns" };
        foreach (var (name, _) in OutputTester.Patterns) T.Patterns.AddItem(name);
        output.AddChild(T.Patterns);
        var play = new Button { Text = "Play" };
        play.Pressed += () =>
        {
            if (_selectedPad < 0) return;
            Tester.PlayDirect(OutputTester.Patterns[T.Patterns.Selected].Effect, _selectedPad);
            ShowOutputLog();
        };
        output.AddChild(play);
        var stop = new Button { Text = "Stop" };
        stop.Pressed += () => { if (_selectedPad >= 0) { Tester.Stop(_selectedPad); T.CycleLight.ButtonPressed = false; ShowOutputLog(); } };
        output.AddChild(stop);
        output.AddChild(new VSeparator());

        output.AddChild(new Label { Text = "Light" });
        _lightColor = new ColorPickerButton { Color = Colors.Blue, CustomMinimumSize = new Vector2(48, 0), TooltipText = "Light colour (pads with a light)" };
        _lightColor.ColorChanged += c => { if (_selectedPad >= 0 && Input.HasJoyLight(_selectedPad)) { Tester.SetLight(_selectedPad, c); ShowOutputLog(); } };
        output.AddChild(_lightColor);
        T.CycleLight = new CheckButton { Name = "ToolsCycleLight", Text = "Cycle" };
        T.CycleLight.Toggled += on => Tester.CycleLight(on && _selectedPad >= 0 && Input.HasJoyLight(_selectedPad) ? _selectedPad : -1);
        output.AddChild(T.CycleLight);
        return output;
    }

    private void ShowOutputLog()
    {
        if (Tester.Log.Count > 0) SetStatus(Tester.Log[^1]);
    }

    /// <summary>Whether the Live input tab (with the device inspector) is the one shown.</summary>
    private bool LiveShown => _tabs != null && IsVisibleInTree() && _tabs.GetCurrentTabControl()?.Name == LiveTabName;

    /// <summary>Feeds every event to the hardware monitor while the Live input tab is shown.</summary>
    private void ObserveForDiagnostics(InputEvent @event)
    {
        if (!LiveShown || T.MonitorOn == null || !T.MonitorOn.ButtonPressed) return;
        T.Monitor.Observe(@event, Time.GetTicksUsec());
    }

    private void ClearMeasurements()
    {
        T.Monitor.Clear();
        RefreshInspector();
    }

    /// <summary>Lists the connected pads by name, then the keyboard and mouse, touch and pen.</summary>
    private void RefreshPads()
    {
        var picker = T.DevicePicker;
        if (picker == null) return;
        picker.Clear();
        var pads = Input.GetConnectedJoypads();
        foreach (int device in pads) AddDevice(picker, Icon("JoyButton") ?? Icon("InputEventJoypadButton"), CalibrationWizard.DeviceLabel(device), device);
        if (pads.Count == 0)
        {
            AddDevice(picker, null, "No controllers connected", NoDeviceItem);
            picker.SetItemDisabled(0, true);
        }
        foreach (var (item, name, icon) in new[] { (KeyboardMouseItem, "Keyboard and mouse", "Keyboard"), (TouchItem, "Touchscreen", "InputEventScreenTouch"), (PenItem, "Pen", "Edit") })
            AddDevice(picker, Icon(icon), name, item);
        // Keep the device inspected; when it is gone (or nothing was picked yet), the first pad, else the keyboard and mouse.
        int pick = T.Inspected;
        if (pick >= 0 ? !pads.Contains(pick) : pick == -1) pick = pads.Count > 0 ? pads[0] : KeyboardMouseItem;
        SelectPad(pick);
    }

    private static void AddDevice(OptionButton picker, Texture2D icon, string label, int device)
    {
        int index = picker.ItemCount;
        if (icon != null) picker.AddIconItem(icon, label);
        else picker.AddItem(label);
        picker.SetItemMetadata(index, device);
    }

    private void SelectPad(int device)
    {
        if (device == NoDeviceItem) return;
        T.Inspected = device;
        _selectedPad = device >= 0 ? device : -1;
        if (T.Wizard != null && device >= 0) T.Wizard.Device = device;
        var picker = T.DevicePicker;
        for (int i = 0; i < (picker?.ItemCount ?? 0); i++)
            if (picker.GetItemMetadata(i).AsInt32() == device && picker.Selected != i) picker.Selected = i;
        UpdateOutputTesting();
        RefreshInspector();
        if (T.DeviceInfo == null) return;
        if (device < 0)
        {
            T.DeviceInfo.Text = device switch
            {
                KeyboardMouseItem => "The mouse, and the keys measured so far",
                TouchItem => "Fingers and gestures",
                PenItem => "Pressure, tilt and eraser",
                _ => "",
            };
            T.DeviceInfo.TooltipText = T.DeviceInfo.Text;
            return;
        }
        var family = ControllerDetection.Detect(device);
        var (vendor, product) = ControllerDetection.ReadIds(device);
        T.DeviceInfo.Text = $"{ControllerDetection.StyleOf(family)} prompts · USB {vendor:X4}:{product:X4} · {ControllerDetection.AvailableFeatures(device, family)}";
        T.DeviceInfo.TooltipText = $"{ControllerDetection.DisplayName(family)}   ({family}, prompts: {ControllerDetection.StyleOf(family)})\n"
            + $"Name: {Input.GetJoyName(device)}\nGUID: {Input.GetJoyGuid(device)}\nUSB: {vendor:X4}:{product:X4}\n"
            + $"Usable: {ControllerDetection.AvailableFeatures(device, family)}\nHardware: {ControllerDetection.HardwareFeatures(family)}";
        if (_lightColor != null) _lightColor.Disabled = !Input.HasJoyLight(device);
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
            item.SetText(2, c.ValueKind.ToString());
            item.SetTooltipText(2, $"{c.ValueKind}, {c.Nature}{(c.IsNoisy ? ", noisy" : "")}{(c.IsTracked ? ", tracked" : "")}{(c.IsRebindable ? "" : ", fixed")}");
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
        T.Findings.Visible = findings.Count > 0;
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

    /// <summary>The live view of every channel, with the device inspector under it.</summary>
    private Control BuildLiveTab()
    {
        var split = new VSplitContainer { Name = LiveTabName };
        var view = new InputScopeView
        {
            Name = "LiveScope",
            SaveToUserFolder = false,
            ShowChannels = ViewSetting("live_channels", true),
            ShowGraphs = ViewSetting("live_graphs", true),
            ShowLog = ViewSetting("live_log", false),
        };
        view.SaveRequested += SaveCapture;
        view.ViewChanged += OnLiveViewChanged;
        split.AddChild(view);
        var panel = BuildDevicePanel();
        panel.Visible = ViewSetting("live_devices", true);
        split.AddChild(panel);
        var devices = new Button { Name = "ToolsDevicesToggle", Text = "Devices", ToggleMode = true, ButtonPressed = panel.Visible, TooltipText = "Show the device inspector: each device's controls, measurements, output testing and the report" };
        devices.Toggled += OnDevicesToggled;
        view.AddToolbarItem(devices);
        return split;
    }

    private void OnLiveViewChanged()
    {
        var view = LiveView;
        if (view == null) return;
        SaveViewSetting("live_channels", view.ShowChannels);
        SaveViewSetting("live_graphs", view.ShowGraphs);
        SaveViewSetting("live_log", view.ShowLog);
    }

    private void OnDevicesToggled(bool on)
    {
        var panel = Named<Control>("ToolsDevicePanel");
        if (panel != null) panel.Visible = on;
        SaveViewSetting("live_devices", on);
    }

    private InputScopeView LiveView => Named<InputScopeView>("LiveScope");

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
        if (LiveShown)
        {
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
