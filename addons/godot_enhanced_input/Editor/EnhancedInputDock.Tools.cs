#if TOOLS
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The dock's developer tools: the Live input tab (every channel graphed, inspected and logged), the Calibration
/// tab, the Recordings tab (inspect and replay captured sessions through chosen mapping contexts, with the pipeline
/// profiled) and what the Devices and Profiler tabs share (the control table, the report).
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
        public readonly List<CalibrationResult> Results = new();
        public InputRecording Recording;
        public InputUser ReplayUser;
        public RecordingPlayback Playback;
        public ItemList RecordingTicks, ReplayContexts;
        public Label RecordingInfo, ReplayPosition;
        public HSlider Seek;
        public Button PlayPause;
        public InputProfilerView ReplayView;
        public bool Seeking;
        public Tree DeviceList;
        public LineEdit DeviceSearch;
        public OptionButton DeviceGroupFilter, PromptFamily;
        public HFlowContainer PromptGlyphs;
        public DeviceModel InspectedModel;
        public readonly Dictionary<TreeItem, DeviceModel> RowModels = new();
        public Label DeviceName, DeviceInfo, DeviceChip;
        public Control Output, Capabilities;
        public HBoxContainer MeasuredCards;
        public DeviceVisualizer Visualizer;
        public InputUser LiveUser;
        public double SincePersist;
        public string LastLiveState = string.Empty;
        public CalibrationResult LastApplied;
        public InputProfilerView LiveProfilerView;
        public ItemList LiveContexts;
        public Label LiveStats;
        public Label[] LiveCards, ReplayCards;
        public TimelineParts LiveParts, ReplayParts;
    }

    private ToolsState _toolsState;

    private ToolsState T => _toolsState ??= RecoverTools();

    private OutputTester Tester => T.Tester ??= new OutputTester();

    private TNode Named<TNode>(string name) where TNode : Node => FindChild(name, true, false) as TNode;

    /// <summary>A new state for controls built before the editor reloaded the assembly.</summary>
    private TimelineParts RecoverTimeline(string key, InputProfilerView view)
        => view == null ? null : new TimelineParts
        {
            View = view,
            Actions = Named<ItemList>(key + "Actions"),
            Events = Named<Tree>(key + "Events"),
            Title = Named<Label>(key + "Title"),
            Tick = Named<Label>(key + "Tick"),
        };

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
        if (state.Wizard != null && _ui != null) state.Wizard.Palette = ToolPalette();   // a palette is plain C# state, gone after a reload
        if (_ui != null && LiveView is { } live) StyleScope(live);
        state.RecordingTicks = Named<ItemList>("ToolsRecordingTicks");
        state.ReplayContexts = Named<ItemList>("ToolsReplayContexts");
        state.RecordingInfo = Named<Label>("ToolsRecordingInfo");
        state.ReplayPosition = Named<Label>("ToolsReplayPosition");
        state.Seek = Named<HSlider>("ToolsSeek");
        state.PlayPause = Named<Button>("ToolsPlayPause");
        state.ReplayView = Named<InputProfilerView>("ToolsReplayView");
        state.DeviceList = Named<Tree>("ToolsDeviceList");
        state.DeviceSearch = Named<LineEdit>("ToolsDeviceSearch");
        state.DeviceGroupFilter = Named<OptionButton>("ToolsDeviceGroup");
        state.PromptFamily = Named<OptionButton>("ToolsPromptFamily");
        state.PromptGlyphs = Named<HFlowContainer>("ToolsPromptGlyphs");
        state.DeviceName = Named<Label>("ToolsDeviceName");
        state.DeviceInfo = Named<Label>("ToolsDeviceInfo");
        state.DeviceChip = Named<Label>("ToolsDeviceChip");
        state.Output = Named<Control>("ToolsOutput");
        state.Capabilities = Named<Control>("ToolsCapabilities");
        state.MeasuredCards = Named<HBoxContainer>("ToolsMeasuredCards");
        state.Visualizer = Named<DeviceVisualizer>("ToolsVisualizer");
        if (state.Visualizer != null && _ui != null) state.Visualizer.Palette = ToolPalette();
        state.LiveProfilerView = Named<InputProfilerView>("ToolsLiveProfilerView");
        state.LiveContexts = Named<ItemList>("ToolsLiveContexts");
        state.LiveStats = Named<Label>("ToolsLiveStats");
        state.LiveCards = new Label[4];
        state.ReplayCards = new Label[4];
        for (int i = 0; i < 4; i++)
        {
            state.LiveCards[i] = Named<Label>($"LiveCard{i}");
            state.ReplayCards[i] = Named<Label>($"ReplayCard{i}");
        }
        state.LiveParts = RecoverTimeline("Live", state.LiveProfilerView);
        state.ReplayParts = RecoverTimeline("Replay", state.ReplayView);
        // The tools' host after a reload: its users went with the old assembly, so it is made again when needed.
        if (Named<EnhancedInput>(ToolsHostName) is { } orphan)
        {
            RemoveChild(orphan);
            orphan.Free();
        }
        return state;
    }

    // ------------------------------------------------------------------
    //  Shared by the Devices tab: settings, the control table, the report
    // ------------------------------------------------------------------

    private const string SettingsSection = "enhanced_input";

    /// <summary>A view toggle remembered for this project (editor settings, not the project files).</summary>
    private static bool ViewSetting(string key, bool fallback)
        => EditorInterface.Singleton.GetEditorSettings()?.GetProjectMetadata(SettingsSection, key, fallback).AsBool() ?? fallback;

    private static void SaveViewSetting(string key, bool on) => EditorInterface.Singleton.GetEditorSettings()?.SetProjectMetadata(SettingsSection, key, on);

    private InputDeviceLayout InspectedLayout() => T.Inspected switch
    {
        KeyboardMouseItem => InputDeviceLayout.KeyboardMouse,
        TouchItem => InputDeviceLayout.Touch,
        PenItem => InputDeviceLayout.Pen,
        ModelItem => T.InspectedModel?.Layout,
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
        var findings = InspectedFindings();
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
        // Made only to list the channels it reads: released now, not left for the .NET finalizer.
        try { source.CollectKeys(keys); }
        finally { InputSourcePath.ReleaseTemporary(source); }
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
        => SaveDialog("Save diagnostics report", "input_report.json", EditorFileDialog.AccessEnum.Filesystem,
            new[] { ("*.json", "JSON"), ("*.txt", "Text") }, path =>
            {
                var error = BuildReport().Save(path);
                SetStatus(error == Error.Ok ? $"Saved {path}." : $"Could not save {path}: {error}.");
            });

    // ------------------------------------------------------------------
    //  Calibration
    // ------------------------------------------------------------------

    private Control BuildCalibrationTab()
    {
        var tab = DockUi.Margins(new MarginContainer { Name = "Calibration" }, _ui.Px(12));
        T.Wizard = new CalibrationWizard { Name = "ToolsWizard", SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, AutoApply = false, Palette = ToolPalette() };
        T.Wizard.CalibrationFinished += OnWizardFinished;
        T.Wizard.SaveRequested += SaveCalibration;
        tab.AddChild(T.Wizard);
        return tab;
    }

    /// <summary>The diagnostics screens (calibration, live input) drawn in the dock's colours, fonts and scale.</summary>
    private DiagnosticsPalette ToolPalette() => new()
    {
        Accent = _ui.Accent, Success = _ui.Success, Warning = _ui.Warning, Text = _ui.Text, Muted = _ui.Muted,
        Offset = _ui.Macro,   // the dock's orange (darker on light themes)
        Pink = _ui.Modifier, Purple = _ui.Condition,
        Card = _ui.Surface, Panel = _ui.Pane, Raised = _ui.Raised,
        BoldFont = _ui.BoldFont, FontSize = _ui.BaseFontSize, Scale = _ui.Scale,
        Wrap = text => DockUi.Wrap(text),
    };

    private void OnWizardFinished(int target, int device)
    {
        var result = T.Wizard.Result;
        if (result == null) return;
        T.Results.Add(result);   // kept for the diagnostics report
        SetStatus("Calibrated: " + result);
    }

    /// <summary>
    /// Bindings that would calibrate the same axes a second time: a <see cref="CalibrationModifier"/> on a binding
    /// that reads one of the calibrated joypad axes, while the device profile calibrates it too.
    /// </summary>
    private List<string> DoubleCalibrations(CalibrationResult result)
    {
        var found = new List<string>();
        var axes = new HashSet<int>(result.Axes);
        var keys = new List<SourceKey>();
        foreach (var (_, context) in _contexts)
        {
            if (context?.Bindings == null) continue;
            foreach (var binding in context.Bindings)
            {
                if (binding?.Source == null || binding.Modifiers == null) continue;
                bool calibrates = false;
                foreach (var m in binding.Modifiers) calibrates |= m is CalibrationModifier;
                if (!calibrates) continue;
                keys.Clear();
                binding.Source.CollectKeys(keys);
                foreach (var key in keys)
                    if (key.Kind == RawKind.JoyAxis && axes.Contains((int)key.Code))
                    {
                        found.Add($"{context} / {binding.Action?.Name ?? "?"} ({InputSourcePath.Format(binding.Source)})");
                        break;
                    }
            }
        }
        return found;
    }

    private void SaveCalibration()
    {
        var result = T.Wizard?.Result;
        if (result == null || result.Rejected) { SetStatus("Nothing to save yet."); return; }
        // Which devices the profile matches: this unit (its serial number, when it reports one), this model (its
        // GUID) or every device with this name.
        string serial = result.Device >= 0 ? DeviceProfile.SerialOf(result.Device) : string.Empty;
        var scope = new OptionButton { TooltipText = "A unit profile wins over a model profile. Many drivers report no serial number: then only the model or the name can be matched." };
        scope.AddItem(serial.Length > 0 ? $"This controller only (serial {serial})" : "This controller only (it reports no serial number)", 0);
        scope.SetItemDisabled(0, serial.Length == 0);
        scope.AddItem("This model (its GUID)", 1);
        scope.AddItem("Every device with this name (model-wide default)", 2);
        scope.Selected = serial.Length > 0 ? 0 : 1;
        SaveDialog("Device profile to write the calibration into", "device_profile.tres", EditorFileDialog.AccessEnum.Resources,
            new[] { ("*.tres", "Device profile") }, WriteProfile, dialog =>
            {
                dialog.GetVBox().AddChild(new Label { Text = "The profile matches:" });
                dialog.GetVBox().AddChild(scope);
            });

        void WriteProfile(string path)
        {
            var profile = ResourceLoader.Exists(path) ? ResourceLoader.Load<DeviceProfile>(path, cacheMode: ResourceLoader.CacheMode.Replace) : null;
            bool replaced = false;
            if (profile == null)
            {
                profile = new DeviceProfile();
                if (result.Device >= 0 && Input.GetConnectedJoypads().Contains(result.Device))
                {
                    profile.DisplayName = Input.GetJoyName(result.Device);
                    switch (scope.GetSelectedId())
                    {
                        case 0:
                            profile.Serials = new[] { serial };
                            profile.Guids = new[] { Input.GetJoyGuid(result.Device) };
                            break;
                        case 1: profile.Guids = new[] { Input.GetJoyGuid(result.Device) }; break;
                        default: profile.NameContains = new[] { Input.GetJoyName(result.Device) }; break;
                    }
                    profile.Role = result.Target switch
                    {
                        CalibrationTarget.Wheel => DeviceRole.Wheel,
                        CalibrationTarget.Pedal => DeviceRole.Pedals,
                        _ => InputDeviceInfo.GuessJoypadRole(profile.DisplayName),
                    };
                }
            }
            else
                foreach (int axis in result.Axes) replaced |= profile.AxisCalibration.ContainsKey(axis);
            result.ApplyTo(profile);   // replaces the axes' earlier calibration: never stacked
            var error = SafeResourceSave.Save(profile, path);
            if (error == Error.Ok) T.Wizard.MarkSaved();
            var twice = DoubleCalibrations(result);
            string note = (replaced ? " It replaced the axes' earlier calibration." : "")
                + (twice.Count > 0 ? $" Warning: {twice.Count} mapping(s) also calibrate these axes with a CalibrationModifier ({string.Join("; ", twice)}) — the calibration would apply twice; remove one." : "");
            SetStatus(error == Error.Ok ? $"Calibration written to {path}.{note}" : SafeResourceSave.Failure(path, error, edit: true));
        }
    }

    // ------------------------------------------------------------------
    //  Live input
    // ------------------------------------------------------------------

    /// <summary>The live view of every channel: channels, graphs, statistics, the event log.</summary>
    private Control BuildLiveTab()
    {
        var view = new InputScopeView
        {
            Name = "LiveScope",
            SaveToUserFolder = false,
            ShowChannels = ViewSetting("live_channels", true),
            ShowStatistics = ViewSetting("live_statistics", true),
            ShowLog = ViewSetting("live_log", false),
        };
        view.SaveRequested += SaveCapture;
        view.ViewChanged += OnLiveViewChanged;
        view.DeviceProfiles = ProjectDeviceProfiles();
        view.RestoreState(StateSetting("live_state"));
        var tab = DockUi.Margins(new MarginContainer { Name = LiveTabName }, _ui.Px(12), "margin_left", "margin_right", "margin_bottom");
        tab.AddChild(view);
        StyleScope(view);
        return tab;
    }

    /// <summary>
    /// Gives the live view the dock's look (it is a runtime control games use too, so it does not depend on the dock):
    /// the dock's colours, fonts and scale, and editor icons on its quiet toolbar buttons.
    /// </summary>
    private void StyleScope(InputScopeView view)
    {
        view.Palette = ToolPalette();
        foreach (var (name, icon) in new[] { ("Freeze", "Pause"), ("Clear", "Clear"), ("Export", "Save") })
            if (view.GetNodeOrNull<Button>("BarPanel/Row/Tools/" + name) is { } button && _ui.Icon(icon) is { } texture)
            {
                // The icon says it; the tooltip names it.
                button.Icon = texture;
                button.Text = string.Empty;
                button.TooltipText = DockUi.Wrap(name + ": " + button.TooltipText);
            }
    }

    private static Godot.Collections.Dictionary StateSetting(string key)
    {
        var value = EditorInterface.Singleton.GetEditorSettings()?.GetProjectMetadata(SettingsSection, key, new Godot.Collections.Dictionary());
        return value.HasValue && value.Value.VariantType == Variant.Type.Dictionary ? value.Value.AsGodotDictionary() : new Godot.Collections.Dictionary();
    }

    /// <summary>
    /// The device profiles the live view calibrates pads with: what the Calibration tab applied (first), then every
    /// <see cref="DeviceProfile"/> resource in the project.
    /// </summary>
    private Godot.Collections.Array<DeviceProfile> ProjectDeviceProfiles()
    {
        var list = new Godot.Collections.Array<DeviceProfile>();
        var applied = T.Wizard?.Applied;
        if (applied != null && applied.Device >= 0 && Input.GetConnectedJoypads().Contains(applied.Device))
        {
            var profile = new DeviceProfile { DisplayName = "Calibration tab (applied)", Guids = new[] { Input.GetJoyGuid(applied.Device) } };
            applied.ApplyTo(profile);
            list.Add(profile);
        }
        foreach (var path in DeviceProfilePaths("res://"))
            if (ResourceLoader.Load(path) is DeviceProfile profile) list.Add(profile);
        return list;
    }

    private static IEnumerable<string> DeviceProfilePaths(string folder)
    {
        using var dir = DirAccess.Open(folder);
        if (dir == null) yield break;
        foreach (var name in dir.GetDirectories())
        {
            if (name.StartsWith('.')) continue;
            // PathJoin, not TrimEnd('/') + "/": "res://" would become "res:/".
            foreach (var path in DeviceProfilePaths(folder.PathJoin(name))) yield return path;
        }
        foreach (var name in dir.GetFiles())
        {
            if (!name.EndsWith(".tres", StringComparison.Ordinal)) continue;
            string path = folder.PathJoin(name);
            // Only the header line: cheap, and it names the script class.
            using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            if (file != null && file.GetLine().Contains("script_class=\"DeviceProfile\"", StringComparison.Ordinal)) yield return path;
        }
    }

    /// <summary>Keeps the live view's state, the Devices tab's width and the calibration in step with the editor settings.</summary>
    private void PersistViews(double delta)
    {
        T.SincePersist += delta;
        if (T.SincePersist < 2.0) return;
        T.SincePersist = 0;
        var view = LiveView;
        if (view != null)
        {
            var state = view.SaveState();
            string json = Json.Stringify(state);
            if (json != T.LastLiveState)
            {
                T.LastLiveState = json;
                EditorInterface.Singleton.GetEditorSettings()?.SetProjectMetadata(SettingsSection, "live_state", state);
            }
            // What the Calibration tab applies calibrates the live view too.
            var applied = T.Wizard?.Applied;
            if (applied != T.LastApplied)
            {
                T.LastApplied = applied;
                view.DeviceProfiles = ProjectDeviceProfiles();
            }
        }
    }

    private void OnLiveViewChanged()
    {
        var view = LiveView;
        if (view == null) return;
        SaveViewSetting("live_channels", view.ShowChannels);
        SaveViewSetting("live_statistics", view.ShowStatistics);
        SaveViewSetting("live_log", view.ShowLog);
    }

    private InputScopeView LiveView => Named<InputScopeView>("LiveScope");

    private void SaveCapture()
        => SaveDialog("Save input capture", "input_capture.csv", EditorFileDialog.AccessEnum.Filesystem,
            new[] { ("*.csv", "CSV (one row per sample)"), ("*.json", "JSON (statistics and samples)") }, path =>
            {
                var error = LiveView?.SaveTo(path) ?? Error.Unavailable;
                SetStatus(error == Error.Ok ? $"Saved {path}." : $"Could not save {path}: {error}.");
            });

    // ------------------------------------------------------------------
    //  Per frame and teardown
    // ------------------------------------------------------------------

    private void ProcessTools(double delta)
    {
        T.Tester?.Update(delta);
        if (DevicesShown)
        {
            T.SinceInspectorRefresh += delta;
            if (T.SinceInspectorRefresh >= 0.5)
            {
                T.SinceInspectorRefresh = 0;
                if (T.ControlTree != null && T.ControlTree.Visible) RefreshInspector();
                UpdateMeasured();
            }
        }
        ProcessLiveProfiler(delta);
        PersistViews(delta);
        if (T.Playback != null && T.Playback.IsPlaying)
        {
            T.Playback.Update(delta);
            UpdateReplayUi();
        }
    }

    private const string ToolsHostName = "ToolsHost";
    private EnhancedInput _toolsHost;

    /// <summary>
    /// The host the dock's live profiler and recording replay run on: not the main host (it neither becomes
    /// <see cref="EnhancedInput.Instance"/> nor touches the InputMap), ticked and fed by the dock. A plain node under the
    /// dock, freed with it.
    /// </summary>
    private EnhancedInput ToolsHost
    {
        get
        {
            if (_toolsHost != null && IsInstanceValid(_toolsHost)) return _toolsHost;
            _toolsHost = new EnhancedInput
            {
                Name = ToolsHostName,
                IsMainHost = false,
                TickMode = TickMode.Manual,
                ProcessMode = ProcessModeEnum.Disabled,
            };
            AddChild(_toolsHost);
            return _toolsHost;
        }
    }

    /// <summary>A user of the tools' host holding the given contexts (a manual route: it gets only what the dock feeds).</summary>
    private InputUser ToolsUser(string name, IEnumerable<EnhancedInputMappingContext> contexts)
    {
        var user = ToolsHost.CreateUser(InputRoute.Manual(), new InputUserOptions { Name = name, ActivateStartupContexts = false });
        user.EmitActionSignals = false;
        user.Sensors.Poll = false;   // the editor's pads' sensors are not what the tools look at
        foreach (var context in contexts)
            if (context != null) user.PushContext(context, context.DefaultPriority);
        return user;
    }

    private static void CloseToolsUser(InputUser user)
    {
        if (user != null && IsInstanceValid(user) && user.IsOpen) user.Close();
    }

    private void ExitTools()
    {
        FreeReplayPlayer();
        FreeLivePlayer();
        if (T.Tester == null || (!T.Tester.IsPlaying && !T.Tester.IsCyclingLight)) return;
        foreach (int pad in Input.GetConnectedJoypads()) Tester.Stop(pad);
    }
}
#endif
