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
        public int KnownChannels = -1;
        public double SinceRefresh, SinceLog;
        public bool Paused;
        public readonly List<CapturedSample> Scratch = new();
    }

    private ScopeState _s;
    private ScopeState S => _s ??= NewState();

    private CheckButton Listen => GetNodeOrNull<CheckButton>("Bar/Listen");
    private CheckButton Sensors => GetNodeOrNull<CheckButton>("Bar/Sensors");
    private CheckButton Keys => GetNodeOrNull<CheckButton>("Bar/Keys");
    private Button PauseButton => GetNodeOrNull<Button>("Bar/Pause");
    private OptionButton Window => GetNodeOrNull<OptionButton>("Bar/Window");
    private LineEdit Filter => GetNodeOrNull<LineEdit>("Bar/Filter");
    private Label Status => GetNodeOrNull<Label>("Status");
    private Tree ChannelTree => GetNodeOrNull<Tree>("Split/Channels");
    private VBoxContainer LaneBox => GetNodeOrNull<VBoxContainer>("Split/Right/Lanes/Box");
    private Tree LogTree => GetNodeOrNull<Tree>("Split/Right/Log");

    private static readonly double[] Windows = { 1, 2, 5, 10, 30 };

    /// <summary>The capture behind the view.</summary>
    public InputCapture Capture => S.Capture;

    /// <summary>Creates the view.</summary>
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

    private void Build()
    {
        var bar = new HBoxContainer { Name = "Bar" };
        bar.AddChild(new CheckButton { Name = "Listen", Text = "Listen", ButtonPressed = true, TooltipText = "Capture input events while this view is visible" });
        bar.AddChild(new CheckButton { Name = "Sensors", Text = "Motion sensors", ButtonPressed = true, TooltipText = "Poll the gyroscope and accelerometer of pads that have them (turns them on), and the device's own sensors" });
        var keys = new CheckButton { Name = "Keys", Text = "Keys", ButtonPressed = true, TooltipText = "Capture keys too (one channel per key)" };
        keys.Toggled += OnKeysToggled;
        bar.AddChild(keys);
        var pause = new Button { Name = "Pause", Text = "Pause", TooltipText = "Freeze the graphs and the log (capturing goes on)" };
        pause.Pressed += TogglePause;
        bar.AddChild(pause);
        var clear = new Button { Text = "Clear", TooltipText = "Forget every channel and sample" };
        clear.Pressed += ClearAll;
        bar.AddChild(clear);
        bar.AddChild(new Label { Text = "Window" });
        var window = new OptionButton { Name = "Window" };
        foreach (var w in Windows) window.AddItem(w.ToString(CultureInfo.InvariantCulture) + " s");
        window.Selected = 2;
        window.ItemSelected += OnWindowSelected;
        bar.AddChild(window);
        bar.AddChild(new LineEdit { Name = "Filter", PlaceholderText = "Filter log (pad0, gyro, mouse…)", CustomMinimumSize = new Vector2(180, 0) });
        var save = new Button { Text = "Save log…", TooltipText = "Save the log and statistics (CSV or JSON)" };
        save.Pressed += OnSavePressed;
        bar.AddChild(save);
        var copy = new Button { Text = "Copy summary", TooltipText = "Copy every channel's statistics as text" };
        copy.Pressed += OnCopySummary;
        bar.AddChild(copy);
        AddChild(bar);

        AddChild(new Label
        {
            Name = "Status",
            Text = "Move any control. Event rates are measured arrival rates (not the device's polling rate); sensors are polled once a frame.",
            ClipText = true,
        });

        var split = new HSplitContainer { Name = "Split", SizeFlagsVertical = SizeFlags.ExpandFill, SplitOffsets = new[] { 330 } };
        var channels = new Tree { Name = "Channels", Columns = 4, ColumnTitlesVisible = true, HideRoot = true, CustomMinimumSize = new Vector2(300, 0) };
        string[] titles = { "Channel (check to graph)", "Value", "Rate/s", "Samples" };
        for (int i = 0; i < titles.Length; i++)
        {
            channels.SetColumnTitle(i, titles[i]);
            channels.SetColumnExpand(i, i <= 1);
        }
        channels.ItemEdited += OnChannelEdited;
        split.AddChild(channels);

        var right = new VSplitContainer { Name = "Right", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var lanes = new ScrollContainer { Name = "Lanes", SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 260), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        lanes.AddChild(new VBoxContainer { Name = "Box", SizeFlagsHorizontal = SizeFlags.ExpandFill });
        right.AddChild(lanes);
        var log = new Tree { Name = "Log", Columns = 4, ColumnTitlesVisible = true, HideRoot = true, CustomMinimumSize = new Vector2(0, 140) };
        string[] logTitles = { "Time (s)", "Gap (ms)", "Channel", "Value" };
        for (int i = 0; i < logTitles.Length; i++)
        {
            log.SetColumnTitle(i, logTitles[i]);
            log.SetColumnExpand(i, i >= 2);
        }
        right.AddChild(log);
        split.AddChild(right);
        AddChild(split);
    }

    private void OnKeysToggled(bool on) => S.Capture.CaptureKeys = on;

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
        if (Listen != null && Listen.ButtonPressed && IsVisibleInTree()) S.Capture.Observe(@event, Time.GetTicksUsec());
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        var s = S;
        if (Listen != null && Listen.ButtonPressed && Sensors != null && Sensors.ButtonPressed) s.Capture.PollMotionSensors(Time.GetTicksUsec());
        s.SinceRefresh += delta;
        if (s.SinceRefresh >= 1.0 / 20.0)
        {
            s.SinceRefresh = 0;
            Refresh();
        }
        s.SinceLog += delta;
        if (s.SinceLog >= 0.25 && !s.Paused)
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
            item.SetText(2, c.Rate.ToString("0.#", CultureInfo.InvariantCulture) + (c.Polled ? " (polled)" : ""));
            item.SetText(3, c.Count.ToString(CultureInfo.InvariantCulture));
        }
        foreach (var lane in s.Lanes.Values)
        {
            lane.Plot.QueueRedraw();
            lane.Stick?.QueueRedraw();
        }
        if (Status != null && s.Capture.LogCount > 0)
            Status.Text = string.Create(CultureInfo.InvariantCulture,
                $"{channels.Count} channels, {s.Capture.LogCount} samples logged{(s.Paused ? " — paused" : "")}. Event rates are measured arrival rates, not polling rates; sensors are polled once a frame.");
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
