using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A live view of every input device, for debug screens and the editor: a list of every channel seen —
/// joypad axes (also wheels, pedals and throttles past the standard six) and buttons, both sticks, motion
/// sensors of pads and of the handheld device, the mouse, keys, touch and pens — with its value, rate and
/// sample count; a lane per checked channel (a stick plot for sticks, a graph with a value scale, time axis,
/// readout under the mouse and statistics for the rest); and a log of the latest samples with their arrival
/// times and the gap since the channel's previous sample, which can be filtered, paused and saved as CSV or
/// JSON. Built on <see cref="InputCapture"/>.
/// </summary>
[Tool]
[GlobalClass]
public partial class InputScopeView : VBoxContainer
{
    /// <summary>Emitted when Save is pressed and <see cref="SaveToUserFolder"/> is off (the editor shows a file dialog).</summary>
    [Signal] public delegate void SaveRequestedEventHandler();

    /// <summary>Save logs to <c>user://input_capture/</c> (in games). Off: emit <see cref="SaveRequested"/> instead.</summary>
    [Export] public bool SaveToUserFolder { get; set; } = true;

    /// <summary>At most this many lanes are opened on their own as channels appear.</summary>
    [Export(PropertyHint.Range, "0,16,1")] public int AutoPlotLimit { get; set; } = 6;

    /// <summary>How many of the newest samples the log table shows.</summary>
    [Export(PropertyHint.Range, "50,5000,50")] public int LogRows { get; set; } = 400;

    /// <summary>Emitted when one of the view toggles (channels, graphs, log) changes.</summary>
    [Signal] public delegate void ViewChangedEventHandler();

    /// <summary>Show the channel list.</summary>
    [Export]
    public bool ShowChannels
    {
        get => _showChannels;
        set { _showChannels = value; ApplyView(); }
    }
    private bool _showChannels = true;

    /// <summary>Show the graphed lanes.</summary>
    [Export]
    public bool ShowGraphs
    {
        get => _showGraphs;
        set { _showGraphs = value; ApplyView(); }
    }
    private bool _showGraphs = true;

    /// <summary>Show the sample log (with its filter).</summary>
    [Export]
    public bool ShowLog
    {
        get => _showLog;
        set { _showLog = value; ApplyView(); }
    }
    private bool _showLog = true;

    // Capture options (items of the Capture menu).
    private const int ListenOption = 0, SensorsOption = 1, KeysOption = 2;

    private sealed class Lane
    {
        public Control Root;
        public AxisHistoryPlot Plot;
        public StickVisualizer Stick;
    }

    // State in a plain object: after the editor reloads the assembly it is made again and the view rebuilt.
    private sealed class ScopeState
    {
        public InputCapture Capture;
        public readonly Dictionary<string, Lane> Lanes = new(StringComparer.Ordinal);
        public readonly Dictionary<string, TreeItem> Items = new(StringComparer.Ordinal);
        public readonly HashSet<string> Unplotted = new(StringComparer.Ordinal);
        public readonly HashSet<string> Collapsed = new(StringComparer.Ordinal);
        public int KnownChannels = -1;
        public double SinceRefresh, SinceLog;
        public bool Paused;
        public readonly List<CapturedSample> Scratch = new();
    }

    private ScopeState _s;
    private ScopeState S => _s ??= NewState();

    private MenuButton CaptureMenu => GetNodeOrNull<MenuButton>("Bar/Capture");
    private Button PauseButton => GetNodeOrNull<Button>("Bar/Pause");
    private OptionButton Window => GetNodeOrNull<OptionButton>("Bar/Window");
    private Label Status => GetNodeOrNull<Label>("Bar/Status");
    private Tree ChannelTree => GetNodeOrNull<Tree>("Split/Channels");
    private Control Right => GetNodeOrNull<Control>("Split/Right");
    private Control Graphs => GetNodeOrNull<Control>("Split/Right/Graphs");
    private Label Hint => GetNodeOrNull<Label>("Split/Right/Graphs/Hint");
    private VBoxContainer LaneBox => GetNodeOrNull<VBoxContainer>("Split/Right/Graphs/Lanes/Box");
    private Control LogBox => GetNodeOrNull<Control>("Split/Right/LogBox");
    private LineEdit Filter => GetNodeOrNull<LineEdit>("Split/Right/LogBox/Filter");
    private Tree LogTree => GetNodeOrNull<Tree>("Split/Right/LogBox/Log");

    /// <summary>Whether a capture option of the Capture menu is on.</summary>
    private bool Option(int id)
    {
        var popup = CaptureMenu?.GetPopup();
        if (popup == null) return true;
        int index = popup.GetItemIndex(id);
        return index < 0 || popup.IsItemChecked(index);
    }

    /// <summary>
    /// Adds a control to the toolbar, before the status text (the editor adds its Devices toggle there).
    /// </summary>
    public void AddToolbarItem(Control control)
    {
        var bar = GetNodeOrNull<HBoxContainer>("Bar");
        if (bar == null) return;
        bar.AddChild(control);
        var status = Status;
        if (status != null) bar.MoveChild(control, status.GetIndex());
    }

    private static readonly double[] Windows = { 1, 2, 5, 10, 30 };

    /// <summary>The capture behind the view.</summary>
    public InputCapture Capture => S.Capture;

    /// <summary>Creates the view (channel list, graphs and log; each can be hidden from the toolbar).</summary>
    public InputScopeView()
    {
        SizeFlagsVertical = SizeFlags.ExpandFill;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        // The editor runs constructors again when it reloads the C# assembly, on nodes that already have
        // their children (and get their references back): build only once.
        if (GetChildCount() > 0) return;
        Build();
    }

    private ScopeState NewState()
    {
        var state = new ScopeState { Capture = new InputCapture() };
        _s = state;
        state.Capture.Sampled += OnSampled;
        state.Capture.CaptureKeys = Option(KeysOption);
        // Made again after a reload: lanes built before belong to nothing now.
        var box = LaneBox;
        if (box != null)
            for (int i = box.GetChildCount() - 1; i >= 0; i--)
            {
                var child = box.GetChild(i);
                box.RemoveChild(child);
                child.Free();
            }
        ChannelTree?.Clear();
        return state;
    }

    private const string RatesNote = "Event rates are measured arrival rates, not the device's polling rate; sensors are polled once a frame.";

    private void Build()
    {
        // One toolbar row: pause and clear, the time window, capture options and export in menus, what to show, the status.
        var bar = new HBoxContainer { Name = "Bar" };
        var pause = new Button { Name = "Pause", Text = "Pause", TooltipText = "Freeze the graphs and the log (capturing goes on)" };
        pause.Pressed += TogglePause;
        bar.AddChild(pause);
        var clear = new Button { Text = "Clear", TooltipText = "Forget every channel and sample" };
        clear.Pressed += ClearAll;
        bar.AddChild(clear);
        var window = new OptionButton { Name = "Window", TooltipText = "How much time the graphs show" };
        foreach (var w in Windows) window.AddItem(w.ToString(CultureInfo.InvariantCulture) + " s");
        window.Selected = 2;
        window.ItemSelected += OnWindowSelected;
        bar.AddChild(window);

        var capture = new MenuButton { Name = "Capture", Text = "Capture", Flat = false, TooltipText = "What to capture" };
        var options = capture.GetPopup();
        options.HideOnCheckableItemSelection = false;
        options.AddCheckItem("Listen", ListenOption);
        options.SetItemTooltip(options.GetItemIndex(ListenOption), "Capture input events while this view is visible");
        options.AddCheckItem("Motion sensors", SensorsOption);
        options.SetItemTooltip(options.GetItemIndex(SensorsOption), "Poll the gyroscope and accelerometer of pads that have them (turns them on), and the device's own sensors");
        options.AddCheckItem("Keys", KeysOption);
        options.SetItemTooltip(options.GetItemIndex(KeysOption), "Capture keys too (one channel per key)");
        for (int i = 0; i < options.ItemCount; i++) options.SetItemChecked(i, true);
        options.IdPressed += OnCaptureOption;
        bar.AddChild(capture);

        var export = new MenuButton { Text = "Export", Flat = false, TooltipText = "Save or copy what was captured" };
        export.GetPopup().AddItem("Save log…", 0);
        export.GetPopup().AddItem("Copy summary", 1);
        export.GetPopup().IdPressed += OnExport;
        bar.AddChild(export);

        bar.AddChild(new VSeparator());
        bar.AddChild(ViewToggle("ShowChannelsToggle", "Channels", "Show the channel list", _showChannels, on => ShowChannels = on));
        bar.AddChild(ViewToggle("ShowGraphsToggle", "Graphs", "Show the graphs of the checked channels", _showGraphs, on => ShowGraphs = on));
        bar.AddChild(ViewToggle("ShowLogToggle", "Log", "Show the sample log", _showLog, on => ShowLog = on));

        bar.AddChild(new Label
        {
            Name = "Status",
            Text = "Move any control.",
            TooltipText = RatesNote,
            MouseFilter = MouseFilterEnum.Pass,
            ClipText = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalAlignment = HorizontalAlignment.Right,
        });
        AddChild(bar);

        var split = new HSplitContainer { Name = "Split", SizeFlagsVertical = SizeFlags.ExpandFill, SplitOffsets = new[] { 380 } };
        var channels = new Tree { Name = "Channels", Columns = 4, ColumnTitlesVisible = true, HideRoot = true, CustomMinimumSize = new Vector2(340, 0) };
        string[] titles = { "Channel (check to graph)", "Value", "Rate/s", "Samples" };
        int[] widths = { 0, 74, 56, 64 };
        for (int i = 0; i < titles.Length; i++)
        {
            channels.SetColumnTitle(i, titles[i]);
            channels.SetColumnExpand(i, i == 0);
            if (widths[i] > 0) channels.SetColumnCustomMinimumWidth(i, widths[i]);
        }
        channels.ItemEdited += OnChannelEdited;
        channels.ItemCollapsed += OnGroupCollapsed;
        split.AddChild(channels);

        var right = new VSplitContainer { Name = "Right", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var graphs = new VBoxContainer { Name = "Graphs", SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 160) };
        graphs.AddChild(new Label { Name = "Hint", Text = "Check a channel in the list to graph it (sticks, triggers and sensors open on their own when they first move).", AutowrapMode = TextServer.AutowrapMode.WordSmart });
        var lanes = new ScrollContainer { Name = "Lanes", SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        lanes.AddChild(new VBoxContainer { Name = "Box", SizeFlagsHorizontal = SizeFlags.ExpandFill });
        graphs.AddChild(lanes);
        right.AddChild(graphs);

        var logBox = new VBoxContainer { Name = "LogBox", SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 120) };
        logBox.AddChild(new LineEdit { Name = "Filter", PlaceholderText = "Filter the log (pad0, gyro, mouse…)", ClearButtonEnabled = true });
        var log = new Tree { Name = "Log", Columns = 4, ColumnTitlesVisible = true, HideRoot = true, SizeFlagsVertical = SizeFlags.ExpandFill };
        string[] logTitles = { "Time (s)", "Gap (ms)", "Channel", "Value" };
        for (int i = 0; i < logTitles.Length; i++)
        {
            log.SetColumnTitle(i, logTitles[i]);
            log.SetColumnExpand(i, i >= 2);
        }
        logBox.AddChild(log);
        right.AddChild(logBox);
        split.AddChild(right);
        AddChild(split);
        ApplyView();
    }

    private static Button ViewToggle(string name, string text, string tooltip, bool on, Action<bool> toggled)
    {
        var button = new Button { Name = name, Text = text, ToggleMode = true, ButtonPressed = on, TooltipText = tooltip };
        button.Toggled += pressed => toggled(pressed);
        return button;
    }

    /// <summary>Shows the parts that are switched on (and keeps the toolbar toggles in step).</summary>
    private void ApplyView()
    {
        var channels = ChannelTree;
        if (channels == null) return;
        channels.Visible = _showChannels;
        Graphs.Visible = _showGraphs;
        LogBox.Visible = _showLog;
        Right.Visible = _showGraphs || _showLog;
        SetToggle("ShowChannelsToggle", _showChannels);
        SetToggle("ShowGraphsToggle", _showGraphs);
        SetToggle("ShowLogToggle", _showLog);
        EmitSignal(SignalName.ViewChanged);
    }

    private void SetToggle(string name, bool on)
    {
        var button = GetNodeOrNull<Button>("Bar/" + name);
        if (button != null && button.ButtonPressed != on) button.SetPressedNoSignal(on);
    }

    private void OnCaptureOption(long id)
    {
        var popup = CaptureMenu.GetPopup();
        int index = popup.GetItemIndex((int)id);
        popup.SetItemChecked(index, !popup.IsItemChecked(index));
        if (id == KeysOption) S.Capture.CaptureKeys = Option(KeysOption);
    }

    private void OnExport(long id)
    {
        if (id == 0) OnSavePressed();
        else OnCopySummary();
    }

    private void OnGroupCollapsed(TreeItem item)
    {
        string device = item.GetMetadata(1).AsString();
        if (string.IsNullOrEmpty(device)) return;
        if (item.Collapsed) S.Collapsed.Add(device);
        else S.Collapsed.Remove(device);
    }

    private void OnWindowSelected(long index)
    {
        foreach (var lane in S.Lanes.Values) lane.Plot.WindowSeconds = Windows[index];
    }

    private void TogglePause()
    {
        S.Paused = !S.Paused;
        foreach (var lane in S.Lanes.Values) lane.Plot.Paused = S.Paused;
        if (PauseButton != null) PauseButton.Text = S.Paused ? "Resume" : "Pause";
    }

    private void ClearAll()
    {
        _s = null;
        _ = S;   // a fresh state, lanes and channel list cleared
        LogTree?.Clear();
    }

    private void OnCopySummary() => DisplayServer.ClipboardSet(S.Capture.Summary());

    private void OnSavePressed()
    {
        if (!SaveToUserFolder)
        {
            EmitSignal(SignalName.SaveRequested);
            return;
        }
        string path = "user://input_capture/capture_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".csv";
        var error = S.Capture.Save(path, Filter?.Text);
        if (Status != null) Status.Text = error == Error.Ok ? $"Saved {ProjectSettings.GlobalizePath(path)}" : $"Could not save: {error}";
    }

    /// <summary>Saves the log (filtered as shown) to a path: CSV for ".csv", JSON otherwise.</summary>
    public Error SaveTo(string path) => S.Capture.Save(path, Filter?.Text);

    /// <summary>Feeds an event (what the view does with the events it receives while listening).</summary>
    public void Observe(InputEvent @event, ulong usec) => S.Capture.Observe(@event, usec);

    /// <inheritdoc/>
    public override void _Input(InputEvent @event)
    {
        if (IsVisibleInTree() && Option(ListenOption)) S.Capture.Observe(@event, Time.GetTicksUsec());
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        var s = S;
        if (Option(ListenOption) && Option(SensorsOption)) s.Capture.PollMotionSensors(Time.GetTicksUsec());
        s.SinceRefresh += delta;
        if (s.SinceRefresh >= 1.0 / 20.0)
        {
            s.SinceRefresh = 0;
            Refresh();
        }
        s.SinceLog += delta;
        if (s.SinceLog >= 0.25 && !s.Paused && _showLog)
        {
            s.SinceLog = 0;
            RefreshLog();
        }
    }

    // ------------------------------------------------------------------
    //  Lanes
    // ------------------------------------------------------------------

    private static bool PlotsOnItsOwn(CaptureChannel c) => c.Kind switch
    {
        CaptureKind.Stick or CaptureKind.Sensor => true,
        // Stick axes are shown in the stick lanes; triggers, wheels, pedals and other axes get their own.
        CaptureKind.Axis => c.Control is not ("LeftX" or "LeftY" or "RightX" or "RightY"),
        CaptureKind.Mouse => c.Control is "motion" or "wheel",
        CaptureKind.Pen => c.Control == "pressure",
        _ => false,
    };

    private void OnSampled(CaptureChannel channel, Vector3 value, ulong usec)
    {
        var s = _s;
        if (s == null) return;
        if (!s.Lanes.TryGetValue(channel.Id, out var lane))
        {
            if (channel.Count != 1 || s.Lanes.Count >= AutoPlotLimit || s.Unplotted.Contains(channel.Id) || !PlotsOnItsOwn(channel)) return;
            lane = OpenLane(channel);
            if (lane == null) return;
        }
        double t = usec / 1_000_000.0;
        lane.Plot.Add(new Vector4(value.X, value.Y, value.Z, 0f), t);
        lane.Stick?.Analyzer.Add(new Vector2(value.X, value.Y), usec);
    }

    private Lane OpenLane(CaptureChannel channel)
    {
        var box = LaneBox;
        if (box == null) return null;
        var plot = new AxisHistoryPlot
        {
            Title = $"{channel.Id}{(channel.Unit.Length > 0 ? $" ({channel.Unit})" : "")}",
            Unit = channel.Unit,
            WindowSeconds = Windows[Math.Max(0, Window?.Selected ?? 2)],
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(320, channel.Components >= 3 ? 220 : channel.Components == 2 ? 190 : 160),
        };
        switch (channel.Components)
        {
            case 1: plot.SetChannels(channel.Control); break;
            case 2: plot.SetChannels("X", "Y"); break;
            default: plot.SetChannels("X", "Y", "Z"); break;
        }
        switch (channel.Kind)
        {
            case CaptureKind.Button:
                plot.RangeMin = 0f;
                plot.RangeMax = 1.1f;
                break;
            case CaptureKind.Axis when channel.Control is "TriggerLeft" or "TriggerRight":
                plot.RangeMin = 0f;
                plot.RangeMax = 1f;
                break;
            case CaptureKind.Axis or CaptureKind.Stick:
                break;
            case CaptureKind.Pen when channel.Control == "pressure":
                plot.RangeMin = 0f;
                plot.RangeMax = 1f;
                break;
            default:
                plot.AutoRange = true;
                break;
        }
        plot.Paused = S.Paused;
        var lane = new Lane { Plot = plot };
        if (channel.Kind == CaptureKind.Stick)
        {
            var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            lane.Stick = new StickVisualizer { Title = channel.Id, CustomMinimumSize = new Vector2(250, 330) };
            if (channel.Control.StartsWith("Right", StringComparison.Ordinal)) lane.Stick.TrailColor = new Color(0.95f, 0.55f, 0.15f);
            row.AddChild(lane.Stick);
            row.AddChild(plot);
            lane.Root = row;
        }
        else lane.Root = plot;
        box.AddChild(lane.Root);
        box.AddChild(new HSeparator());
        S.Lanes[channel.Id] = lane;
        if (S.Items.TryGetValue(channel.Id, out var item)) item.SetChecked(0, true);
        return lane;
    }

    private void CloseLane(string id)
    {
        if (!S.Lanes.Remove(id, out var lane)) return;
        var box = LaneBox;
        int index = lane.Root.GetIndex();
        box.RemoveChild(lane.Root);
        lane.Root.Free();
        if (index < box.GetChildCount() && box.GetChild(index) is HSeparator separator)
        {
            box.RemoveChild(separator);
            separator.Free();
        }
    }

    /// <summary>Opens or closes the lane of a channel by id (as the checkbox in the channel list does).</summary>
    public void SetPlotted(string id, bool plotted)
    {
        var channel = S.Capture.Get(id);
        if (channel == null) return;
        if (plotted)
        {
            S.Unplotted.Remove(id);
            if (!S.Lanes.ContainsKey(id)) OpenLane(channel);
        }
        else
        {
            S.Unplotted.Add(id);
            CloseLane(id);
        }
        if (S.Items.TryGetValue(id, out var item)) item.SetChecked(0, plotted);
    }

    /// <summary>The ids of the channels with a lane.</summary>
    public List<string> PlottedChannels() => new(S.Lanes.Keys);

    private void OnChannelEdited()
    {
        var item = ChannelTree?.GetEdited();
        if (item == null) return;
        string id = item.GetMetadata(0).AsString();
        if (!string.IsNullOrEmpty(id)) SetPlotted(id, item.IsChecked(0));
    }

    // ------------------------------------------------------------------
    //  Channel list and log
    // ------------------------------------------------------------------

    /// <summary>Updates the channel list, redraws the lanes and the status line.</summary>
    public void Refresh()
    {
        var s = S;
        var tree = ChannelTree;
        if (tree == null) return;
        var channels = s.Capture.Channels();
        if (channels.Count != s.KnownChannels)
        {
            s.KnownChannels = channels.Count;
            tree.Clear();
            s.Items.Clear();
            var root = tree.CreateItem();
            TreeItem group = null;
            string device = null;
            foreach (var c in channels)
            {
                if (c.Device != device)
                {
                    device = c.Device;
                    group = tree.CreateItem(root);
                    group.SetMetadata(1, device);
                    group.Collapsed = s.Collapsed.Contains(device);
                    // Name pads after the controller ("pad0 — DualShock 4 — PS4 Controller (#0)").
                    group.SetText(0, device.StartsWith("pad", StringComparison.Ordinal) && int.TryParse(device.AsSpan(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pad)
                        && Input.GetConnectedJoypads().Contains(pad) ? $"{device} — {CalibrationWizard.DeviceLabel(pad)}" : device);
                }
                var item = tree.CreateItem(group);
                item.SetCellMode(0, TreeItem.TreeCellMode.Check);
                item.SetEditable(0, true);
                item.SetText(0, c.Control);
                item.SetMetadata(0, c.Id);
                item.SetChecked(0, s.Lanes.ContainsKey(c.Id));
                item.SetTooltipText(0, c.ToString());
                s.Items[c.Id] = item;
            }
        }
        foreach (var c in channels)
        {
            if (!s.Items.TryGetValue(c.Id, out var item)) continue;
            item.SetText(1, c.Format(c.Last));
            item.SetText(2, c.Rate.ToString("0.#", CultureInfo.InvariantCulture));
            item.SetTooltipText(2, c.Polled ? "Polled once a frame (not an event rate)" : "Measured arrival rate of changed values");
            item.SetText(3, c.Count.ToString(CultureInfo.InvariantCulture));
        }
        foreach (var lane in s.Lanes.Values)
        {
            lane.Plot.QueueRedraw();
            lane.Stick?.QueueRedraw();
        }
        var hint = Hint;
        if (hint != null) hint.Visible = s.Lanes.Count == 0;
        if (Status != null && s.Capture.LogCount > 0)
            Status.Text = string.Create(CultureInfo.InvariantCulture,
                $"{channels.Count} channels · {s.Capture.LogCount} samples{(s.Paused ? " · paused" : "")}");
    }

    /// <summary>Shows the newest samples (filtered) in the log table.</summary>
    public void RefreshLog()
    {
        var s = S;
        var log = LogTree;
        if (log == null) return;
        s.Capture.CopyLog(s.Scratch, Filter?.Text, LogRows);
        log.Clear();
        var root = log.CreateItem();
        var previous = new Dictionary<CaptureChannel, ulong>();
        ulong start = s.Capture.StartUsec;
        // Newest first; the gap is to the channel's previous sample within the rows shown.
        for (int i = 0; i < s.Scratch.Count; i++)
        {
            var sample = s.Scratch[i];
            previous.TryGetValue(sample.Channel, out var before);
            previous[sample.Channel] = sample.Usec;
            var item = log.CreateItem(root, 0);
            item.SetText(0, ((sample.Usec - start) / 1_000_000.0).ToString("0.000000", CultureInfo.InvariantCulture));
            item.SetText(1, before == 0 ? "" : ((sample.Usec - before) / 1000.0).ToString("0.###", CultureInfo.InvariantCulture));
            item.SetText(2, sample.Channel.Id);
            item.SetText(3, sample.Channel.Format(sample.Value));
        }
    }
}
