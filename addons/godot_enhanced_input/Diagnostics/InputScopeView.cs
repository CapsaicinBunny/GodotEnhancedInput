using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using static GodotEnhancedInput.DiagnosticsUi;

namespace GodotEnhancedInput;

/// <summary>What <see cref="InputScopeView"/> graphs for pad axes and sticks.</summary>
public enum ScopeValues
{
    /// <summary>What the hardware reports.</summary>
    Raw,
    /// <summary>After the device's calibration (its <see cref="DeviceProfile"/>).</summary>
    Calibrated,
    /// <summary>Both, overlaid.</summary>
    Both,
}

/// <summary>
/// A live view of every input device, for debug screens and the editor, in three resizable panels and a log:
/// <list type="bullet">
/// <item><b>Channels</b>: every channel seen — joypad axes (also wheels, pedals and throttles past the standard six)
/// and buttons, both sticks, motion sensors of pads and of the handheld device, the mouse, keys, touch and pens —
/// grouped by device, filterable, with value and arrival rate; check one to graph it, select one to inspect it, pin
/// the ones to keep on top.</item>
/// <item><b>Graphs</b>: a lane per checked channel (a stick plot next to a stick's graph), sharing one clock, time
/// window, cursor and view: hover shows every graph at the same moment, Ctrl + wheel zooms, dragging pans back
/// through the last minute. Presets graph the channels for a controller, the mouse, the keyboard, motion sensors,
/// racing or flight hardware. A triggered capture freezes the graphs when a channel crosses a threshold.</item>
/// <item><b>Statistics</b> of the selected channel: value, range, mean, standard deviation, RMS, measured arrival
/// rate and the gaps between arrivals (minimum, median, P95, P99, maximum).</item>
/// <item>An <b>event log</b> of the newest samples (time, gap since the channel's previous sample, channel,
/// value), filterable, collapsible, saved as CSV or JSON.</item>
/// </list>
/// Rates are measured arrival rates — how often values reached Godot — not the device's polling rate; sensors are
/// polled once a frame. Built on <see cref="InputCapture"/>.
/// </summary>
[Tool]
[GlobalClass]
public partial class InputScopeView : VBoxContainer
{
    /// <summary>Emitted when Save is chosen and <see cref="SaveToUserFolder"/> is off (the editor shows a file dialog).</summary>
    [Signal] public delegate void SaveRequestedEventHandler();

    /// <summary>Emitted when one of the view toggles (channels, statistics, log) changes.</summary>
    [Signal] public delegate void ViewChangedEventHandler();

    /// <summary>Save logs to <c>user://input_capture/</c> (in games). Off: emit <see cref="SaveRequested"/> instead.</summary>
    [Export] public bool SaveToUserFolder { get; set; } = true;

    /// <summary>At most this many lanes are opened on their own as channels appear.</summary>
    [Export(PropertyHint.Range, "0,16,1")] public int AutoPlotLimit { get; set; } = 6;

    /// <summary>How many of the newest samples the log table shows.</summary>
    [Export(PropertyHint.Range, "50,5000,50")] public int LogRows { get; set; } = 400;

    /// <summary>Show the channel list.</summary>
    [Export]
    public bool ShowChannels
    {
        get => _showChannels;
        set { _showChannels = value; ApplyView(); }
    }
    [IgnoreMember]
    private bool _showChannels = true;

    /// <summary>Show the graphs.</summary>
    [Export]
    public bool ShowGraphs
    {
        get => _showGraphs;
        set { _showGraphs = value; ApplyView(); }
    }
    [IgnoreMember]
    private bool _showGraphs = true;

    /// <summary>Show the statistics of the selected channel.</summary>
    [Export]
    public bool ShowStatistics
    {
        get => _showStatistics;
        set { _showStatistics = value; ApplyView(); }
    }
    [IgnoreMember]
    private bool _showStatistics = true;

    /// <summary>Show the event log expanded (collapsed: only its header).</summary>
    [Export]
    public bool ShowLog
    {
        get => _showLog;
        set { _showLog = value; ApplyView(); }
    }
    [IgnoreMember]
    private bool _showLog = true;

    /// <summary>Graph presets: name and which channels they graph.</summary>
    public static readonly IReadOnlyList<(string Name, Func<CaptureChannel, bool> Matches)> Presets = new (string, Func<CaptureChannel, bool>)[]
    {
        ("Controller", c => c.Device.StartsWith("pad", StringComparison.Ordinal) && (c.Kind == CaptureKind.Stick || c.Control is "TriggerLeft" or "TriggerRight" || (c.Kind == CaptureKind.Touchpad && c.Components == 2))),
        ("Mouse", c => c.Device == "mouse" && c.Control is "motion" or "screen_motion" or "velocity" or "wheel"),
        ("Keyboard", c => c.Device == "keyboard"),
        ("Motion sensors", c => c.Kind == CaptureKind.Sensor && !c.Device.StartsWith("xr:", StringComparison.Ordinal)),
        ("Racing", c => c.Device.StartsWith("pad", StringComparison.Ordinal) && c.Kind == CaptureKind.Axis && c.Control is not ("LeftY" or "RightX" or "RightY")),
        ("Flight", c => c.Device.StartsWith("pad", StringComparison.Ordinal) && (c.Kind == CaptureKind.Stick || (c.Kind == CaptureKind.Axis && c.Control is not ("LeftX" or "LeftY" or "RightX" or "RightY")))),
        ("XR", c => c.Device.StartsWith("xr:", StringComparison.Ordinal) && c.Kind != CaptureKind.Button),
    };

    // Capture options (items of the Capture menu).
    private const int ListenOption = 0, SensorsOption = 1, KeysOption = 2, XROption = 3;
    // Scale modes.
    private const int NaturalScale = 0, FitScale = 1, ManualScale = 2;
    private const string RatesNote = "Rates are measured arrival rates — how often values reached Godot — not the device's polling rate. Sensors are polled once a frame, so theirs is the frame rate.";
    private const double StaleSeconds = 3.0;

    private sealed class Lane
    {
        public Control Root;
        public AxisHistoryPlot Plot;
        public Label Range;
    }

    // State in a plain object: after the editor reloads the assembly it is made again and the view rebuilt.
    private sealed class ScopeState
    {
        public InputCapture Capture;
        public readonly PlotGroup Group = new();
        public readonly Dictionary<string, Lane> Lanes = new(StringComparer.Ordinal);
        // Every stick's readings, for the inspector's stick plot (whichever stick is selected).
        public readonly Dictionary<string, StickAnalyzer> Sticks = new(StringComparer.Ordinal);
        public readonly Dictionary<string, TreeItem> Items = new(StringComparer.Ordinal);
        public readonly HashSet<string> Unplotted = new(StringComparer.Ordinal);
        public readonly HashSet<string> Collapsed = new(StringComparer.Ordinal);
        public readonly HashSet<string> Wanted = new(StringComparer.Ordinal);
        public string PendingDevice;
        public readonly List<string> Pinned = new();
        public string TreeShape = string.Empty;
        public string Selected;
        public int Preset = -1;
        public double SinceRefresh, SinceLog;
        public readonly List<CapturedSample> Scratch = new();
        // Triggered capture.
        public string TriggerChannel;
        public bool TriggerRising = true;
        public float TriggerThreshold = 0.5f;
        public bool TriggerArmed;
        public float TriggerPrevious = float.NaN;
        public double TriggerFiredAt = double.NaN;
        public string Notice = string.Empty;
    }

    private ScopeState _s;
    private ScopeState S => _s ??= NewState();

    // Where the parts are (node paths: they survive an assembly reload, fields would not).
    private const string BarPath = "BarPanel/Row/Bar/", ToolsPath = "BarPanel/Row/Tools/", StatsPath = "Main/Panels/Right/Stats/Scroll/Box/";
    [IgnoreMember]
    private MenuButton CaptureMenu => GetNodeOrNull<MenuButton>(ToolsPath + "Capture");
    [IgnoreMember]
    private MenuButton ViewMenu => GetNodeOrNull<MenuButton>(ToolsPath + "View");
    [IgnoreMember]
    private Label StateChip => GetNodeOrNull<Label>(BarPath + "State");
    [IgnoreMember]
    private Button FreezeButton => GetNodeOrNull<Button>(ToolsPath + "Freeze");
    [IgnoreMember]
    private OptionButton DeviceFilter => GetNodeOrNull<OptionButton>(BarPath + "Devices");
    [IgnoreMember]
    private OptionButton Window => GetNodeOrNull<OptionButton>(BarPath + "Window");
    [IgnoreMember]
    private OptionButton ScalePicker => GetNodeOrNull<OptionButton>(BarPath + "Scale");
    [IgnoreMember]
    private SpinBox ScaleMin => GetNodeOrNull<SpinBox>(BarPath + "ScaleMin");
    [IgnoreMember]
    private SpinBox ScaleMax => GetNodeOrNull<SpinBox>(BarPath + "ScaleMax");
    [IgnoreMember]
    private Label Status => GetNodeOrNull<Label>(BarPath + "Status");
    [IgnoreMember]
    private HBoxContainer Cards => GetNodeOrNull<HBoxContainer>("Cards");
    [IgnoreMember]
    private Control ChannelPanel => GetNodeOrNull<Control>("Main/Panels/ChannelPanel");
    [IgnoreMember]
    private LineEdit ChannelFilter => GetNodeOrNull<LineEdit>("Main/Panels/ChannelPanel/Box/Filter");
    [IgnoreMember]
    private Tree ChannelTree => GetNodeOrNull<Tree>("Main/Panels/ChannelPanel/Box/Channels");
    [IgnoreMember]
    private Control GraphPanel => GetNodeOrNull<Control>("Main/Panels/Right/Graphs");
    [IgnoreMember]
    private Control Hint => GetNodeOrNull<Control>("Main/Panels/Right/Graphs/Hint");
    [IgnoreMember]
    private VBoxContainer LaneBox => GetNodeOrNull<VBoxContainer>("Main/Panels/Right/Graphs/Lanes/Box");
    [IgnoreMember]
    private Control StatsPanel => GetNodeOrNull<Control>("Main/Panels/Right/Stats");
    [IgnoreMember]
    private Label StatsTitle => GetNodeOrNull<Label>(StatsPath + "Title");
    [IgnoreMember]
    private Label StatsKind => GetNodeOrNull<Label>(StatsPath + "Kind");
    [IgnoreMember]
    private StickVisualizer StatsStick => GetNodeOrNull<StickVisualizer>(StatsPath + "Stick");
    [IgnoreMember]
    private GridContainer StatsGrid => GetNodeOrNull<GridContainer>(StatsPath + "Grid");
    [IgnoreMember]
    private Button PinButton => GetNodeOrNull<Button>(StatsPath + "Buttons/Pin");
    [IgnoreMember]
    private Button GraphButton => GetNodeOrNull<Button>(StatsPath + "Buttons/Graph");
    [IgnoreMember]
    private Control LogPanel => GetNodeOrNull<Control>("Main/LogPanel");
    [IgnoreMember]
    private Button LogToggle => GetNodeOrNull<Button>("Main/LogPanel/Box/Head/Toggle");
    [IgnoreMember]
    private Label LogCount => GetNodeOrNull<Label>("Main/LogPanel/Box/Head/Count");
    [IgnoreMember]
    private LineEdit Filter => GetNodeOrNull<LineEdit>("Main/LogPanel/Box/Head/Filter");
    [IgnoreMember]
    private CheckBox Follow => GetNodeOrNull<CheckBox>("Main/LogPanel/Box/Head/Follow");
    [IgnoreMember]
    private Tree LogTree => GetNodeOrNull<Tree>("Main/LogPanel/Box/Log");

    private static readonly double[] Windows = { 0.5, 1, 2, 5, 10, 30, 60 };

    /// <summary>The capture behind the view.</summary>
    public InputCapture Capture => S.Capture;

    /// <summary>The clock, window, cursor and view the graphs share.</summary>
    public PlotGroup Graphs => S.Group;

    /// <summary>The channel whose statistics are shown, or null.</summary>
    public string SelectedChannel => S.Selected;

    /// <summary>The pinned channels (listed first and graphed first), in pinning order.</summary>
    public IReadOnlyList<string> PinnedChannels => S.Pinned;

    /// <summary>Whether a triggered capture is waiting for its channel to cross the threshold.</summary>
    public bool TriggerArmed => S.TriggerArmed;

    /// <summary>When the triggered capture fired (seconds on the graphs' clock), or NaN.</summary>
    public double TriggerFiredAt => S.TriggerFiredAt;

    /// <summary>Creates the view.</summary>
    public InputScopeView()
    {
        SizeFlagsVertical = SizeFlags.ExpandFill;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        // The editor runs constructors again when it reloads the C# assembly, on nodes that already have
        // their children (and get their references back): build only once.
        if (GetChildCount() > 0) return;
        Build();
        ApplyPalette();
    }

    private ScopeState NewState()
    {
        var state = new ScopeState { Capture = new InputCapture() };
        _s = state;
        state.Capture.Sampled += OnSampled;
        state.Capture.CaptureKeys = Option(KeysOption);
        state.Group.WindowSeconds = Windows[Math.Max(0, Window?.Selected ?? 3)];
        // Made again after a reload: lanes built before belong to nothing now.
        var box = LaneBox;
        box?.ClearChildren(immediate: true);
        ChannelTree?.Clear();
        return state;
    }

    // ------------------------------------------------------------------
    //  Building
    // ------------------------------------------------------------------

    // The layout this node was built with: a node built by an older version (kept across an assembly reload) is
    // built again, since the parts it lacks would not be found.
    [IgnoreMember]
    private int _layout;
    private const int LayoutVersion = 2;

    // View menu items.
    private const int ViewChannels = 0, ViewStatistics = 1, ViewLog = 2;

    [IgnoreMember]
    private void Build()
    {
        _layout = LayoutVersion;
        Gap(this, 10);

        // Toolbar: what is shown on the left (state, device, window, values, scale, notices); the tools on the right.
        // The left part wraps onto a second line when the view is narrow rather than clipping.
        var row = Gap(new HBoxContainer { Name = "Row" }, 8);
        var bar = Gap(new HFlowContainer { Name = "Bar", SizeFlagsHorizontal = SizeFlags.ExpandFill }, 8);
        bar.AddChild(As(new Label { Name = "State", Text = "● Recording", TooltipText = "Whether input is being captured, and whether the graphs are frozen", VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Pass }, "state"));
        var devices = Min(new OptionButton { Name = "Devices", TooltipText = "Show the channels of one device, or all", FitToLongestItem = false, ClipText = true }, 170, 0);
        devices.AddItem("All devices");
        devices.SetItemMetadata(0, string.Empty);
        devices.ItemSelected += _ => { S.TreeShape = string.Empty; Refresh(); ApplyDeviceFilterToLanes(); };
        bar.AddChild(devices);
        var window = new OptionButton { Name = "Window", TooltipText = "How much time the graphs show (Ctrl + wheel on a graph zooms too)" };
        foreach (var w in Windows) window.AddItem(w < 1 ? (w * 1000).ToString("0", CultureInfo.InvariantCulture) + " ms" : w.ToString(CultureInfo.InvariantCulture) + (w == 1 ? " second" : " seconds"));
        window.Selected = 3;
        window.ItemSelected += OnWindowSelected;
        bar.AddChild(window);
        var values = Min(new OptionButton { Name = "Values", FitToLongestItem = false, ClipText = true, TooltipText = "Graph what the hardware reports, the readings after the device's calibration (its DeviceProfile), or both in one graph (raw blue, calibrated green, the offset between them shaded)" }, 150, 0);
        values.AddItem("Raw", (int)ScopeValues.Raw);
        values.AddItem("Calibrated", (int)ScopeValues.Calibrated);
        values.AddItem("Raw + calibrated", (int)ScopeValues.Both);
        values.ItemSelected += i => Values = (ScopeValues)values.GetItemId((int)i);
        bar.AddChild(values);
        var scale = Min(new OptionButton { Name = "Scale", FitToLongestItem = false, ClipText = true, TooltipText = "Value scale: each control's own range (−1…1 sticks, 0…1 triggers), fitted to the data, or set by hand" }, 130, 0);
        scale.AddItem("Natural range", NaturalScale);
        scale.AddItem("Fit to data", FitScale);
        scale.AddItem("Manual range", ManualScale);
        scale.ItemSelected += _ => ApplyScale();
        bar.AddChild(scale);
        foreach (var (name, value) in new[] { ("ScaleMin", -1.0), ("ScaleMax", 1.0) })
        {
            var spin = Min(new SpinBox { Name = name, MinValue = -100000, MaxValue = 100000, Step = 0.01, Value = value, Visible = false, TooltipText = name == "ScaleMin" ? "Bottom of the scale" : "Top of the scale" }, 80, 0);
            spin.ValueChanged += _ => ApplyScale();
            bar.AddChild(spin);
        }
        bar.AddChild(Min(As(new Label { Name = "Status", TooltipText = RatesNote, MouseFilter = MouseFilterEnum.Pass, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, VerticalAlignment = VerticalAlignment.Center }, "warning"), 160, 0));
        row.AddChild(bar);

        var tools = Gap(new HBoxContainer { Name = "Tools", SizeFlagsVertical = SizeFlags.ShrinkBegin }, 2);
        var presets = As(new MenuButton { Name = "Presets", Text = "Presets", TooltipText = "Graph the channels for a kind of hardware (and the ones that appear later)" }, "tool");
        for (int i = 0; i < Presets.Count; i++) presets.GetPopup().AddItem(Presets[i].Name, i);
        presets.GetPopup().AddSeparator();
        presets.GetPopup().AddItem("Close every graph", 100);
        presets.GetPopup().IdPressed += id => ApplyPreset(id == 100 ? -2 : (int)id);
        tools.AddChild(presets);
        var trigger = As(new Button { Name = "Trigger", Text = "Trigger…", TooltipText = "Freeze the graphs when the selected channel crosses a threshold" }, "tool");
        trigger.Pressed += ShowTriggerPopup;
        tools.AddChild(trigger);
        var capture = As(new MenuButton { Name = "Capture", Text = "Capture", TooltipText = "What to capture" }, "tool");
        var options = capture.GetPopup();
        options.HideOnCheckableItemSelection = false;
        options.AddCheckItem("Listen", ListenOption);
        options.SetItemTooltip(options.GetItemIndex(ListenOption), "Capture input events while this view is visible");
        options.AddCheckItem("Motion sensors", SensorsOption);
        options.SetItemTooltip(options.GetItemIndex(SensorsOption), "Poll the gyroscope and accelerometer of pads that have them (turns them on), and the device's own sensors");
        options.AddCheckItem("Keys", KeysOption);
        options.SetItemTooltip(options.GetItemIndex(KeysOption), "Capture keys too (one channel per key)");
        options.AddCheckItem("XR trackers", XROption);
        options.SetItemTooltip(options.GetItemIndex(XROption), "Poll XR trackers once a frame: poses, controller inputs, hand tracking (nothing without a running XR interface)");
        for (int i = 0; i < options.ItemCount; i++) options.SetItemChecked(i, true);
        options.IdPressed += OnCaptureOption;
        tools.AddChild(capture);
        var freeze = As(new Button { Name = "Freeze", Text = "Freeze", ToggleMode = true, TooltipText = "Freeze the graphs to inspect them (capturing goes on; drag a graph to look back)" }, "tool");
        freeze.Toggled += on => SetFrozen(on);
        tools.AddChild(freeze);
        var clear = As(new Button { Name = "Clear", Text = "Clear", TooltipText = "Forget every channel and sample" }, "tool");
        clear.Pressed += ClearAll;
        tools.AddChild(clear);
        var export = As(new MenuButton { Name = "Export", Text = "Export", TooltipText = "Save or copy what was captured" }, "tool");
        export.GetPopup().AddItem("Save log… (CSV or JSON)", 0);
        export.GetPopup().AddItem("Copy summary", 1);
        export.GetPopup().IdPressed += OnExport;
        tools.AddChild(export);
        var view = As(new MenuButton { Name = "View", Text = "View", TooltipText = "Show or hide the channel list, the statistics and the event log" }, "tool");
        var viewItems = view.GetPopup();
        viewItems.HideOnCheckableItemSelection = false;
        viewItems.AddCheckItem("Channels", ViewChannels);
        viewItems.AddCheckItem("Statistics", ViewStatistics);
        viewItems.AddCheckItem("Event log", ViewLog);
        viewItems.IdPressed += id =>
        {
            switch (id)
            {
                case ViewChannels: ShowChannels = !_showChannels; break;
                case ViewStatistics: ShowStatistics = !_showStatistics; break;
                case ViewLog: ShowLog = !_showLog; break;
            }
        };
        tools.AddChild(view);
        row.AddChild(tools);
        var barPanel = As(new PanelContainer { Name = "BarPanel" }, "bar_band");
        barPanel.AddChild(row);
        AddChild(barPanel);

        // Summary cards.
        var cards = Gap(new HBoxContainer { Name = "Cards" }, 10);
        foreach (var (name, title, tip) in new[]
        {
            ("Devices", "Devices", "Devices that sent input"),
            ("Channels", "Channels", "Channels seen"),
            ("Samples", "Samples", "Samples in the log, how full it is, and how many the full log overwrote (statistics count every sample)"),
            ("Time", "Duration", "Time since the first sample"),
        })
            cards.AddChild(Card(name, title, tip));
        AddChild(cards);

        // Main: the three panels above the log.
        var main = new VSplitContainer { Name = "Main", SizeFlagsVertical = SizeFlags.ExpandFill };
        var panels = new HSplitContainer { Name = "Panels", SizeFlagsVertical = SizeFlags.ExpandFill, SplitOffsets = new[] { 300 } };

        var channelPanel = Min(As(new PanelContainer { Name = "ChannelPanel" }, "panel"), 240, 0);
        var channelBox = Gap(new VBoxContainer { Name = "Box" }, 8);
        var channelsTitle = Text("Channels", "panel_title");
        channelsTitle.Name = "Title";
        channelBox.AddChild(channelsTitle);
        var filter = new LineEdit { Name = "Filter", PlaceholderText = "Filter channels", ClearButtonEnabled = true };
        filter.TextChanged += _ => { S.TreeShape = string.Empty; Refresh(); };
        channelBox.AddChild(filter);
        var channels = As(new Tree { Name = "Channels", Columns = 3, ColumnTitlesVisible = true, HideRoot = true, SizeFlagsVertical = SizeFlags.ExpandFill, SelectMode = Tree.SelectModeEnum.Row, TooltipText = "Check a channel to graph it; click it to inspect it" }, "tree");
        DiagnosticsUi.SetTitles(channels, new[] { "Channel", "Value", "Rate/s" }, i => i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right);
        int[] widths = { 0, 96, 52 };
        for (int i = 0; i < widths.Length; i++)
        {
            channels.SetColumnExpand(i, i == 0);
            channels.SetColumnClipContent(i, true);
            if (widths[i] > 0) channels.SetColumnCustomMinimumWidth(i, widths[i]);
        }
        channels.ItemEdited += OnChannelEdited;
        channels.ItemCollapsed += OnGroupCollapsed;
        channels.ItemSelected += OnChannelSelected;
        channelBox.AddChild(channels);
        channelPanel.AddChild(channelBox);
        panels.AddChild(channelPanel);

        var right = new HSplitContainer { Name = "Right", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var graphs = Min(Gap(new VBoxContainer { Name = "Graphs", SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill }, 10), 320, 150);
        var hint = As(new PanelContainer { Name = "Hint" }, "panel");
        var hintBox = Gap(new VBoxContainer(), 8);
        hintBox.AddChild(Text("Check a channel to graph it, or pick a preset (sticks, triggers and sensors open on their own when they first move):", "hint", wrap: true));
        var presetRow = Gap(new HFlowContainer(), 6);
        for (int i = 0; i < Presets.Count; i++)
        {
            int index = i;
            var button = new Button { Text = Presets[i].Name };
            button.Pressed += () => ApplyPreset(index);
            presetRow.AddChild(button);
        }
        hintBox.AddChild(presetRow);
        hint.AddChild(hintBox);
        graphs.AddChild(hint);
        var lanes = new ScrollContainer { Name = "Lanes", SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        lanes.AddChild(Gap(new VBoxContainer { Name = "Box", SizeFlagsHorizontal = SizeFlags.ExpandFill }, 10));
        graphs.AddChild(lanes);
        right.AddChild(graphs);

        // The inspector: the selected channel, a stick's plot, its statistics.
        var stats = Min(As(new PanelContainer { Name = "Stats" }, "panel"), 260, 0);
        var statsScroll = new ScrollContainer { Name = "Scroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var statsBox = Gap(new VBoxContainer { Name = "Box", SizeFlagsHorizontal = SizeFlags.ExpandFill }, 8);
        var statsTitle = Text("Select a channel to inspect it.", "panel_title", wrap: true);
        statsTitle.Name = "Title";
        statsBox.AddChild(statsTitle);
        var kind = Text(string.Empty, "small", wrap: true);
        kind.Name = "Kind";
        statsBox.AddChild(kind);
        statsBox.AddChild(Min(As(new StickVisualizer
        {
            Name = "Stick", Title = string.Empty, ShowTitle = false, ShowStats = false, ShowRate = false, ShowRestMarker = false,
            DashedDeadzone = true, Deadzone = 0.15f, Visible = false, SizeFlagsHorizontal = SizeFlags.ExpandFill,
        }, "live_stick"), 0, 220));
        statsBox.AddChild(Gap(new GridContainer { Name = "Grid", Columns = 2 }, 10));
        var statButtons = Gap(new HBoxContainer { Name = "Buttons" }, 6);
        var pin = As(new Button { Name = "Pin", Text = "Pin", ToggleMode = true, TooltipText = "Keep this channel at the top of the list and of the graphs", Disabled = true }, "tool");
        pin.Toggled += on => { if (S.Selected != null) SetPinned(S.Selected, on); };
        statButtons.AddChild(pin);
        var graph = As(new Button { Name = "Graph", Text = "Graph", ToggleMode = true, TooltipText = "Graph this channel", Disabled = true }, "tool");
        graph.Toggled += on => { if (S.Selected != null) SetPlotted(S.Selected, on); };
        statButtons.AddChild(graph);
        statsBox.AddChild(statButtons);
        var note = Text(RatesNote, "small", wrap: true);
        note.Name = "Note";
        statsBox.AddChild(note);
        statsScroll.AddChild(statsBox);
        stats.AddChild(statsScroll);
        right.AddChild(stats);
        panels.AddChild(right);
        main.AddChild(panels);

        // The event log: a header that folds it, then the table.
        var logPanel = As(new PanelContainer { Name = "LogPanel" }, "panel");
        var logBox = Gap(new VBoxContainer { Name = "Box" }, 6);
        var head = Gap(new HBoxContainer { Name = "Head" }, 8);
        var toggle = As(new Button { Name = "Toggle", Text = "▾ Event log", ToggleMode = true, ButtonPressed = _showLog, TooltipText = "Show or hide the newest samples" }, "tool");
        toggle.Toggled += on => ShowLog = on;
        head.AddChild(toggle);
        var count = Text(string.Empty, "small");
        count.Name = "Count";
        head.AddChild(count);
        head.AddChild(new LineEdit { Name = "Filter", PlaceholderText = "Filter the log (pad0, gyro, mouse…)", ClearButtonEnabled = true, SizeFlagsHorizontal = SizeFlags.ExpandFill });
        head.AddChild(new CheckBox { Name = "Follow", Text = "Follow latest", ButtonPressed = true, TooltipText = "Keep showing the newest samples (off: the table stays still to read)" });
        logBox.AddChild(head);
        var log = Min(As(new Tree { Name = "Log", Columns = 4, ColumnTitlesVisible = true, HideRoot = true, SizeFlagsVertical = SizeFlags.ExpandFill }, "tree"), 0, 110);
        DiagnosticsUi.SetTitles(log, new[] { "Time (s)", "Gap (ms)", "Channel", "Value" });
        for (int i = 0; i < log.Columns; i++) log.SetColumnExpand(i, i >= 2);
        logBox.AddChild(log);
        logPanel.AddChild(logBox);
        main.AddChild(logPanel);
        AddChild(main);
        ApplyView();
    }

    [IgnoreMember]
    private static PanelContainer Card(string name, string title, string tooltip)
    {
        var panel = As(new PanelContainer { Name = name, SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = tooltip }, "stat");
        // A caption over a large value, and a detail under it.
        var column = Gap(new VBoxContainer { MouseFilter = MouseFilterEnum.Pass }, 2);
        var caption = Text(title, "muted");
        caption.MouseFilter = MouseFilterEnum.Pass;
        column.AddChild(caption);
        var value = Text("0", "stat_value");
        value.Name = "Value";
        value.MouseFilter = MouseFilterEnum.Pass;
        value.ClipText = true;
        value.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        column.AddChild(value);
        var sub = Text(string.Empty, "small");
        sub.Name = "Sub";
        sub.MouseFilter = MouseFilterEnum.Pass;
        sub.ClipText = true;
        sub.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        sub.Visible = false;
        column.AddChild(sub);
        panel.AddChild(column);
        return panel;
    }

    [IgnoreMember]
    private void SetCard(string name, string value, string sub = null)
    {
        var column = Cards?.GetNodeOrNull<PanelContainer>(name)?.GetChild(0);
        if (column == null) return;
        if (column.GetNodeOrNull<Label>("Value") is { } label) label.Text = value;
        if (column.GetNodeOrNull<Label>("Sub") is { } detail)
        {
            detail.Text = sub ?? string.Empty;
            detail.Visible = !string.IsNullOrEmpty(sub);
        }
    }

    /// <summary>Adds a control to the end of the toolbar's tools.</summary>
    public void AddToolbarItem(Control control) => GetNodeOrNull<Container>(ToolsPath.TrimEnd('/'))?.AddChild(control);

    /// <summary>Shows the parts that are switched on (and keeps the View menu in step).</summary>
    [IgnoreMember]
    private void ApplyView()
    {
        var channels = ChannelPanel;
        if (channels == null) return;
        channels.Visible = _showChannels;
        GraphPanel.Visible = _showGraphs;
        StatsPanel.Visible = _showStatistics;
        LogTree.Visible = _showLog;
        Filter.Visible = _showLog;
        Follow.Visible = _showLog;
        var toggle = LogToggle;
        toggle.Text = (_showLog ? "▾" : "▸") + " Event log";
        if (toggle.ButtonPressed != _showLog) toggle.SetPressedNoSignal(_showLog);
        // A folded log keeps only its header; the panels take the room.
        LogPanel.SizeFlagsVertical = _showLog ? SizeFlags.Fill : SizeFlags.ShrinkEnd;
        var menu = ViewMenu?.GetPopup();
        if (menu != null)
        {
            menu.SetItemChecked(menu.GetItemIndex(ViewChannels), _showChannels);
            menu.SetItemChecked(menu.GetItemIndex(ViewStatistics), _showStatistics);
            menu.SetItemChecked(menu.GetItemIndex(ViewLog), _showLog);
        }
        EmitSignal(SignalName.ViewChanged);
    }

    // ------------------------------------------------------------------
    //  Styling
    // ------------------------------------------------------------------

    private DiagnosticsPalette _palette;
    [IgnoreMember]
    private bool _paletteSet, _styling;
    [IgnoreMember]
    private Font _fallbackBold;
    [IgnoreMember]
    private StyleBoxFlat _laneBox, _laneSelectedBox;

    /// <summary>
    /// The colours, fonts and scale the view draws with. Unset, it takes the editor theme's colours in the editor and
    /// dark defaults in a game.
    /// </summary>
    public DiagnosticsPalette Palette
    {
        get => P;
        set
        {
            _palette = value;
            _paletteSet = value != null;
            ApplyPalette();
        }
    }

    private DiagnosticsPalette P => _palette ??= DiagnosticsPalette.FromTheme(this);

    [IgnoreMember]
    private int BaseSize => P.FontSize > 0 ? P.FontSize : GetThemeDefaultFontSize();

    [IgnoreMember]
    private Font Bold => P.BoldFont ?? (_fallbackBold ??= FallbackBold(this));

    /// <summary>Styles every part from <see cref="Palette"/> (again after it changes).</summary>
    [IgnoreMember]
    private void ApplyPalette()
    {
        if (_styling || GetChildCount() == 0) return;
        _styling = true;
        try
        {
            var p = P;
            _laneBox = DiagnosticsUi.Box(p, p.Panel, p.Line, radius: 6, padX: 12, padY: 8);
            _laneSelectedBox = DiagnosticsUi.Box(p, p.Panel, p.Accent with { A = 0.7f }, radius: 6, padX: 12, padY: 8);
            DiagnosticsUi.StyleTree(this, Style);
        }
        finally { _styling = false; }
        if (_s != null) Refresh();
    }

    [IgnoreMember]
    private void Style(Control c)
    {
        var p = P;
        if (DiagnosticsUi.Style(c, p, BaseSize, Bold, p.Wrap)) return;
        switch (c.GetMeta(DiagnosticsUi.RoleKey).AsString())
        {
            case "lane":
                SetBox(c, S.Selected != null && c.Name == LaneName(S.Selected) ? _laneSelectedBox : _laneBox);
                break;
            case "live_stick":
            {
                var view = (StickVisualizer)c;
                view.TextColor = p.Text;
                view.GridColor = p.Text with { A = 0.16f };
                view.PlateColor = p.Text with { A = 0.035f };
                view.CircleColor = p.Muted with { A = 0.5f };
                view.TrailColor = p.Accent;
                view.DotColor = p.Accent;
                view.LineScale = p.Scale;
                view.QueueRedraw();
                break;
            }
        }
    }

    // Lanes are named after their channel; Godot names cannot hold "/", ":" or "@".
    [IgnoreMember]
    private static string LaneName(string id) => id.Replace('/', '|').Replace(':', ';').Replace('@', '#').Replace('.', ',');

    // Built by an older version and kept across a reload: build again (the state is made again with it).
    [IgnoreMember]
    private bool EnsureLayout()
    {
        if (!DiagnosticsUi.ClearStaleLayout(this, _layout, LayoutVersion)) return false;
        _s = null;
        Build();
        ApplyPalette();
        return true;
    }

    // ------------------------------------------------------------------
    //  Toolbar
    // ------------------------------------------------------------------

    /// <summary>Whether a capture option of the Capture menu is on.</summary>
    [IgnoreMember]
    private bool Option(int id)
    {
        var popup = CaptureMenu?.GetPopup();
        if (popup == null) return true;
        int index = popup.GetItemIndex(id);
        return index < 0 || popup.IsItemChecked(index);
    }

    [IgnoreMember]
    private void OnCaptureOption(long id)
    {
        var popup = CaptureMenu.GetPopup();
        int index = popup.GetItemIndex((int)id);
        popup.SetItemChecked(index, !popup.IsItemChecked(index));
        if (id == KeysOption) S.Capture.CaptureKeys = Option(KeysOption);
    }

    [IgnoreMember]
    private void OnExport(long id)
    {
        if (id == 0) OnSavePressed();
        else DisplayServer.ClipboardSet(S.Capture.Summary());
    }

    [IgnoreMember]
    private void OnWindowSelected(long index) => S.Group.WindowSeconds = Windows[index];

    /// <summary>Freezes the graphs (capturing goes on) or returns them to live.</summary>
    public void SetFrozen(bool frozen)
    {
        S.Group.ViewEnd = frozen ? S.Group.Clock : null;
        if (!frozen) S.Group.Marker = null;
        var button = FreezeButton;
        if (button != null && button.ButtonPressed != frozen) button.SetPressedNoSignal(frozen);
    }

    [IgnoreMember]
    private void ClearAll()
    {
        var pinned = new List<string>(S.Pinned);
        var collapsed = new HashSet<string>(S.Collapsed);
        _s = null;
        _ = S;   // a fresh state, lanes and channel list cleared
        S.Pinned.AddRange(pinned);
        S.Collapsed.UnionWith(collapsed);
        LogTree?.Clear();
        SetFrozen(false);
        ShowStatisticsOf(null);
    }

    [IgnoreMember]
    private void OnSavePressed()
    {
        if (!SaveToUserFolder)
        {
            EmitSignal(SignalName.SaveRequested);
            return;
        }
        string path = "user://input_capture/capture_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".csv";
        var error = S.Capture.Save(path, Filter?.Text);
        S.Notice = error == Error.Ok ? $"Saved {ProjectSettings.GlobalizePath(path)}" : $"Could not save: {error}";
    }

    /// <summary>Saves the log (filtered as shown) to a path: CSV for ".csv", JSON otherwise.</summary>
    public Error SaveTo(string path) => S.Capture.Save(path, Filter?.Text);

    /// <summary>Feeds an event (what the view does with the events it receives while listening).</summary>
    public void Observe(InputEvent @event, ulong usec) => S.Capture.Observe(@event, usec);

    // ------------------------------------------------------------------
    //  Scale and presets
    // ------------------------------------------------------------------

    [IgnoreMember]
    private void ApplyScale()
    {
        int mode = ScalePicker?.GetSelectedId() ?? NaturalScale;
        if (ScaleMin != null) ScaleMin.Visible = ScaleMax.Visible = mode == ManualScale;
        foreach (var (id, lane) in S.Lanes)
        {
            var channel = S.Capture.Get(id);
            if (channel != null) ScalePlot(lane.Plot, channel);
            if (lane.Range != null) lane.Range.Text = RangeText(lane.Plot);
            lane.Plot.QueueRedraw();
        }
    }

    private void ScalePlot(AxisHistoryPlot plot, CaptureChannel channel)
    {
        int mode = ScalePicker?.GetSelectedId() ?? NaturalScale;
        if (mode == FitScale)
        {
            plot.AutoRange = true;
            return;
        }
        if (mode == ManualScale && ScaleMin != null)
        {
            plot.AutoRange = false;
            plot.RangeMin = (float)Math.Min(ScaleMin.Value, ScaleMax.Value - 1e-3);
            plot.RangeMax = (float)Math.Max(ScaleMax.Value, ScaleMin.Value + 1e-3);
            return;
        }
        // The control's own range: 0…1 for buttons, triggers and pressure, −1…1 for sticks and axes, fitted for the unbounded.
        plot.AutoRange = false;
        switch (channel.Kind)
        {
            case CaptureKind.Button:
                plot.RangeMin = 0f;
                plot.RangeMax = 1.1f;
                break;
            case CaptureKind.Axis when channel.Control is "TriggerLeft" or "TriggerRight":
            case CaptureKind.Pen when channel.Control == "pressure":
            case CaptureKind.Touchpad when channel.Components == 2 || channel.Control.Contains("pressure", StringComparison.Ordinal):
                plot.RangeMin = 0f;
                plot.RangeMax = 1f;
                break;
            case CaptureKind.Axis or CaptureKind.Stick:
                plot.RangeMin = -1f;
                plot.RangeMax = 1f;
                break;
            default:
                plot.AutoRange = true;
                break;
        }
    }

    // What a lane's header says about its scale: "±1.0", "0 … 1", "auto".
    [IgnoreMember]
    private static string RangeText(AxisHistoryPlot plot)
    {
        if (plot.AutoRange) return "auto";
        static string N(float v) => v.ToString("0.0##", CultureInfo.InvariantCulture);
        return Mathf.Abs(plot.RangeMin + plot.RangeMax) < 1e-4f ? "±" + N(plot.RangeMax) : $"{N(plot.RangeMin)} … {N(plot.RangeMax)}";
    }

    /// <summary>
    /// Graphs the channels of a preset (its index in <see cref="Presets"/>), now and as they appear; −1 returns to
    /// opening sticks, triggers and sensors on their own; −2 closes every graph.
    /// </summary>
    public void ApplyPreset(int index)
    {
        var s = S;
        foreach (var id in new List<string>(s.Lanes.Keys)) CloseLane(id);
        s.Unplotted.Clear();
        s.Wanted.Clear();
        s.Preset = index;
        if (index == -2)
        {
            foreach (var c in s.Capture.Channels()) s.Unplotted.Add(c.Id);
            s.Preset = -1;
        }
        else if (index >= 0)
        {
            foreach (var c in s.Capture.Channels())
                if (Presets[index].Matches(c) && s.Lanes.Count < 12) OpenLane(c);
        }
        S.Notice = index >= 0 ? $"Preset: {Presets[index].Name}" : string.Empty;
        SyncChecks();
    }

    private bool WantsLane(CaptureChannel c)
    {
        var s = S;
        if (s.Unplotted.Contains(c.Id) || !InDeviceFilter(c)) return false;
        if (s.Wanted.Contains(c.Id)) return true;
        if (s.Preset >= 0) return Presets[s.Preset].Matches(c) && s.Lanes.Count < 12;
        return s.Lanes.Count < AutoPlotLimit && PlotsOnItsOwn(c);
    }

    private static bool PlotsOnItsOwn(CaptureChannel c) => c.Kind switch
    {
        CaptureKind.Stick or CaptureKind.Sensor => true,
        // Stick axes are shown in the stick lanes; triggers, wheels, pedals and other axes get their own.
        CaptureKind.Axis => c.Control is not ("LeftX" or "LeftY" or "RightX" or "RightY"),
        CaptureKind.Mouse => c.Control is "motion" or "wheel",
        CaptureKind.Pen => c.Control == "pressure",
        CaptureKind.Touchpad => c.Components == 2,
        _ => false,
    };

    private bool InDeviceFilter(CaptureChannel c)
    {
        var filter = DeviceFilter;
        if (filter == null || filter.Selected <= 0) return true;
        return filter.GetItemMetadata(filter.Selected).AsString() == c.Device;
    }

    [IgnoreMember]
    private void ApplyDeviceFilterToLanes()
    {
        foreach (var (id, lane) in S.Lanes)
        {
            var c = S.Capture.Get(id);
            bool show = c == null || InDeviceFilter(c);
            lane.Root.Visible = show;
        }
    }

    // ------------------------------------------------------------------
    //  Raw and calibrated values
    // ------------------------------------------------------------------

    /// <summary>
    /// Graph raw readings, readings after the device's calibration (its <see cref="DeviceProfile"/> from
    /// <see cref="DeviceProfiles"/>: per-axis calibration and inversion, as the runtime applies them), or both
    /// overlaid. Channels without a profile are shown raw.
    /// </summary>
    [Export]
    public ScopeValues Values
    {
        get => _values;
        set
        {
            if (_values == value) return;
            _values = value;
            var picker = GetNodeOrNull<OptionButton>(BarPath + "Values");
            if (picker != null && picker.GetSelectedId() != (int)value) picker.Select(picker.GetItemIndex((int)value));
            ReopenLanes();
        }
    }
    [IgnoreMember]
    private ScopeValues _values = ScopeValues.Raw;

    /// <summary>The device profiles that calibrate pads (the first that matches a pad's name or GUID is used).</summary>
    public Godot.Collections.Array<DeviceProfile> DeviceProfiles
    {
        get => _profiles;
        set
        {
            _profiles = value ?? new Godot.Collections.Array<DeviceProfile>();
            _profileCache.Clear();
            ReopenLanes();
        }
    }
    [IgnoreMember]
    private Godot.Collections.Array<DeviceProfile> _profiles = new();
    private readonly Dictionary<int, DeviceProfile> _profileCache = new();

    /// <summary>The profile calibrating a pad, or null.</summary>
    public DeviceProfile ProfileFor(int pad)
    {
        if (_profileCache.TryGetValue(pad, out var cached)) return cached;
        DeviceProfile found = null;
        if (_profiles.Count > 0 && Input.GetConnectedJoypads().Contains(pad))
            found = DeviceProfile.Find(_profiles, Input.GetJoyName(pad), Input.GetJoyGuid(pad), DeviceProfile.SerialOf(pad));
        _profileCache[pad] = found;
        return found;
    }

    private static bool TryPad(string device, out int pad)
    {
        pad = -1;
        return device.StartsWith("pad", StringComparison.Ordinal) && int.TryParse(device.AsSpan(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out pad);
    }

    /// <summary>The joypad axes a channel reads (one per component), or null.</summary>
    public static int[] AxesOf(CaptureChannel channel)
    {
        if (channel.Kind == CaptureKind.Stick)
            return channel.Control.StartsWith("Right", StringComparison.Ordinal) ? new[] { 2, 3 } : new[] { 0, 1 };
        if (channel.Kind != CaptureKind.Axis) return null;
        if (Enum.TryParse<JoyAxis>(channel.Control, out var axis)) return new[] { (int)axis };
        if (channel.Control.StartsWith("axis ", StringComparison.Ordinal) && int.TryParse(channel.Control.AsSpan(5), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) return new[] { n };
        return null;
    }

    private bool CanCalibrate(CaptureChannel channel) => AxesOf(channel) != null && TryPad(channel.Device, out int pad) && ProfileFor(pad) != null;

    /// <summary>A reading after its pad's device profile (calibration and inversion), or null when no profile calibrates it.</summary>
    public Vector3? Calibrate(CaptureChannel channel, Vector3 value)
    {
        if (_values == ScopeValues.Raw) return null;
        var axes = AxesOf(channel);
        if (axes == null || !TryPad(channel.Device, out int pad)) return null;
        var profile = ProfileFor(pad);
        if (profile == null) return null;
        var v = value;
        for (int i = 0; i < axes.Length; i++) v[i] = profile.AdjustAxis(axes[i], value[i]);
        return v;
    }

    /// <summary>Closes and opens every lane again (after the values shown change).</summary>
    [IgnoreMember]
    private void ReopenLanes()
    {
        if (_s == null) return;
        var ids = new List<string>(_s.Lanes.Keys);
        foreach (var id in ids) CloseLane(id);
        foreach (var id in ids)
        {
            var channel = _s.Capture.Get(id);
            if (channel != null) OpenLane(channel);
        }
        foreach (var id in _s.Pinned)
            if (_s.Lanes.TryGetValue(id, out var lane)) LaneBox.MoveChild(lane.Root, 0);
    }

    // ------------------------------------------------------------------
    //  Remembering the view
    // ------------------------------------------------------------------

    /// <summary>
    /// What the view looks like — panel sizes, the channels graphed and pinned, the preset, window, scale,
    /// values shown, device filter, selected channel and collapsed groups — to keep between sessions
    /// (<see cref="RestoreState"/>). Channels graphed before open again when they next appear.
    /// </summary>
    public Godot.Collections.Dictionary SaveState()
    {
        var s = S;
        var plotted = new Godot.Collections.Array<string>();
        foreach (var id in s.Lanes.Keys) plotted.Add(id);
        foreach (var id in s.Wanted) if (!plotted.Contains(id)) plotted.Add(id);
        var pinned = new Godot.Collections.Array<string>();
        foreach (var id in s.Pinned) pinned.Add(id);
        var collapsed = new Godot.Collections.Array<string>();
        foreach (var id in s.Collapsed) collapsed.Add(id);
        var picker = DeviceFilter;
        return new Godot.Collections.Dictionary
        {
            ["plotted"] = plotted,
            ["pinned"] = pinned,
            ["collapsed"] = collapsed,
            ["preset"] = s.Preset,
            ["window"] = Window?.Selected ?? 3,
            ["scale"] = ScalePicker?.GetSelectedId() ?? NaturalScale,
            ["values"] = (int)_values,
            ["device"] = picker != null && picker.Selected > 0 ? picker.GetItemMetadata(picker.Selected).AsString() : string.Empty,
            ["selected"] = s.Selected ?? string.Empty,
            ["panels"] = Offset("Main/Panels"),
            ["right"] = Offset("Main/Panels/Right"),
            ["main"] = Offset("Main"),
        };
    }

    /// <summary>Restores what <see cref="SaveState"/> kept.</summary>
    public void RestoreState(Godot.Collections.Dictionary state)
    {
        if (state == null || state.Count == 0) return;
        var s = S;
        Variant v;
        if (state.TryGetValue("collapsed", out v)) foreach (string id in v.AsStringArray()) s.Collapsed.Add(id);
        if (state.TryGetValue("pinned", out v)) foreach (string id in v.AsStringArray()) if (!s.Pinned.Contains(id)) s.Pinned.Add(id);
        if (state.TryGetValue("preset", out v)) s.Preset = Math.Clamp(v.AsInt32(), -1, Presets.Count - 1);
        if (state.TryGetValue("plotted", out v)) foreach (string id in v.AsStringArray()) s.Wanted.Add(id);
        foreach (var id in s.Pinned) s.Wanted.Add(id);
        if (state.TryGetValue("window", out v) && Window != null)
        {
            int index = Math.Clamp(v.AsInt32(), 0, Windows.Length - 1);
            Window.Selected = index;
            s.Group.WindowSeconds = Windows[index];
        }
        if (state.TryGetValue("scale", out v) && ScalePicker != null) ScalePicker.Select(ScalePicker.GetItemIndex(v.AsInt32()));
        if (state.TryGetValue("values", out v)) Values = (ScopeValues)v.AsInt32();
        if (state.TryGetValue("device", out v)) s.PendingDevice = v.AsString();
        if (state.TryGetValue("selected", out v) && v.AsString().Length > 0) s.Selected = v.AsString();
        if (state.TryGetValue("panels", out v)) SetOffset("Main/Panels", v.AsInt32());
        if (state.TryGetValue("right", out v)) SetOffset("Main/Panels/Right", v.AsInt32());
        if (state.TryGetValue("main", out v)) SetOffset("Main", v.AsInt32());
        ApplyScale();
        foreach (var c in s.Capture.Channels())
            if (s.Wanted.Contains(c.Id) && !s.Lanes.ContainsKey(c.Id)) OpenLane(c);
        s.TreeShape = string.Empty;
    }

    [IgnoreMember]
    private int Offset(string path)
    {
        var split = GetNodeOrNull<SplitContainer>(path);
        return split == null || split.SplitOffsets.Length == 0 ? 0 : split.SplitOffsets[0];
    }

    [IgnoreMember]
    private void SetOffset(string path, int offset)
    {
        var split = GetNodeOrNull<SplitContainer>(path);
        if (split != null && offset != 0) split.SplitOffsets = new[] { offset };
    }

    // ------------------------------------------------------------------
    //  Triggered capture
    // ------------------------------------------------------------------

    /// <summary>
    /// Arms a triggered capture: when the channel's first component crosses the threshold (upwards when
    /// <paramref name="rising"/>, else downwards), the graphs freeze with that moment in the middle and marked.
    /// </summary>
    public void ArmTrigger(string channel, bool rising, float threshold)
    {
        var s = S;
        s.TriggerChannel = channel;
        s.TriggerRising = rising;
        s.TriggerThreshold = threshold;
        s.TriggerArmed = !string.IsNullOrEmpty(channel);
        s.TriggerPrevious = float.NaN;
        s.TriggerFiredAt = double.NaN;
        s.Group.Marker = null;
        if (s.TriggerArmed) SetFrozen(false);
        s.Notice = s.TriggerArmed ? $"Trigger armed: {channel} {(rising ? "rises above" : "falls below")} {threshold.ToString("0.###", CultureInfo.InvariantCulture)}" : "Trigger off";
    }

    [IgnoreMember]
    private void ShowTriggerPopup()
    {
        var s = S;
        var popup = new PopupPanel();
        var box = new VBoxContainer();
        string channel = s.Selected ?? s.TriggerChannel;
        box.AddChild(new Label { Text = channel == null ? "Select a channel first (click it in the list)." : $"When {channel} …" });
        var direction = new OptionButton();
        direction.AddItem("rises above");
        direction.AddItem("falls below");
        direction.Selected = s.TriggerRising ? 0 : 1;
        var threshold = new SpinBox { MinValue = -100000, MaxValue = 100000, Step = 0.01, Value = s.TriggerThreshold };
        var row = new HBoxContainer();
        row.AddChild(direction);
        row.AddChild(threshold);
        box.AddChild(row);
        box.AddChild(new Label { Text = "… freeze the graphs with that moment in the middle.", Modulate = new Color(1, 1, 1, 0.7f) });
        var buttons = new HBoxContainer();
        var arm = new Button { Text = "Arm", Disabled = channel == null };
        arm.Pressed += () => { ArmTrigger(channel, direction.Selected == 0, (float)threshold.Value); popup.Hide(); };
        buttons.AddChild(arm);
        var off = new Button { Text = "Disarm", Disabled = !s.TriggerArmed };
        off.Pressed += () => { ArmTrigger(null, true, 0f); popup.Hide(); };
        buttons.AddChild(off);
        box.AddChild(buttons);
        popup.AddChild(box);
        popup.PopupHide += popup.QueueFree;
        AddChild(popup);
        var button = GetNodeOrNull<Control>(ToolsPath + "Trigger");
        var at = button != null ? (Vector2I)(button.GetScreenPosition() + new Vector2(0, button.Size.Y)) : Vector2I.Zero;
        popup.Popup(new Rect2I(at, new Vector2I(320, 0)));
    }

    private void CheckTrigger(CaptureChannel channel, Vector3 value, double time)
    {
        var s = S;
        if (!s.TriggerArmed || channel.Id != s.TriggerChannel) return;
        float previous = s.TriggerPrevious;
        s.TriggerPrevious = value.X;
        if (float.IsNaN(previous)) return;
        bool crossed = s.TriggerRising ? previous < s.TriggerThreshold && value.X >= s.TriggerThreshold
                                       : previous > s.TriggerThreshold && value.X <= s.TriggerThreshold;
        if (!crossed) return;
        s.TriggerArmed = false;
        s.TriggerFiredAt = time;
        s.Group.Marker = time;
        s.Notice = $"Triggered: {channel.Id} at {(time - s.Capture.StartUsec / 1_000_000.0).ToString("0.000", CultureInfo.InvariantCulture)} s";
    }

    // ------------------------------------------------------------------
    //  Frame
    // ------------------------------------------------------------------

    /// <inheritdoc/>
    public override void _Input(InputEvent @event)
    {
        if (IsVisibleInTree() && Option(ListenOption)) S.Capture.Observe(@event, Time.GetTicksUsec());
    }

    /// <inheritdoc/>
    public override void _Notification(int what)
    {
        // Follow the editor theme when no palette was given.
        if (what == NotificationThemeChanged && !_paletteSet && !_styling && GetChildCount() > 0)
        {
            _palette = null;
            ApplyPalette();
            return;
        }
        // Releases while the window is not focused go elsewhere: do not leave keys and buttons reading held.
        if (what is (int)NotificationApplicationFocusOut or (int)NotificationWMWindowFocusOut && _s != null)
        {
            int released = _s.Capture.ReleaseHeld(Time.GetTicksUsec());
            if (released > 0) _s.Notice = $"Focus lost: {released} held key(s)/button(s) marked released";
        }
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (!IsVisibleInTree() || EnsureLayout()) return;
        var s = S;
        ulong now = Time.GetTicksUsec();
        if (Option(ListenOption) && Option(SensorsOption)) s.Capture.PollMotionSensors(now);
        if (Option(ListenOption) && Option(XROption)) s.Capture.PollXR(now);
        s.Group.Clock = now / 1_000_000.0;
        // A fired trigger freezes once half a window has passed after it, so it sits in the middle.
        if (!double.IsNaN(s.TriggerFiredAt) && !s.Group.Frozen && s.Group.Clock >= s.TriggerFiredAt + s.Group.WindowSeconds / 2)
        {
            s.Group.ViewEnd = s.TriggerFiredAt + s.Group.WindowSeconds / 2;
            var button = FreezeButton;
            if (button != null) button.SetPressedNoSignal(true);
        }
        if (!s.Group.Frozen)
        {
            foreach (var lane in s.Lanes.Values) lane.Plot.QueueRedraw();
            if (StatsStick is { Visible: true } stick) stick.QueueRedraw();
        }
        s.SinceRefresh += delta;
        if (s.SinceRefresh >= 1.0 / 15.0)
        {
            s.SinceRefresh = 0;
            Refresh();
        }
        s.SinceLog += delta;
        if (s.SinceLog >= 0.25 && _showLog && (Follow == null || Follow.ButtonPressed))
        {
            s.SinceLog = 0;
            RefreshLog();
        }
    }

    // ------------------------------------------------------------------
    //  Lanes
    // ------------------------------------------------------------------

    private void OnSampled(CaptureChannel channel, Vector3 value, ulong usec)
    {
        var s = _s;
        if (s == null) return;
        double t = usec / 1_000_000.0;
        CheckTrigger(channel, value, t);
        var calibrated = Calibrate(channel, value);
        var shown = _values == ScopeValues.Calibrated && calibrated.HasValue ? calibrated.Value : value;
        if (channel.Kind == CaptureKind.Stick) StickOf(channel.Id).Add(new Vector2(shown.X, shown.Y), usec);
        if (!s.Lanes.TryGetValue(channel.Id, out var lane))
        {
            if (channel.Count != 1 || !WantsLane(channel)) return;
            lane = OpenLane(channel);
            if (lane == null) return;
        }
        if (lane.Plot.Comparing && calibrated.HasValue)
            lane.Plot.Add(new Vector4(value.X, value.Y, value.Z, 0f), new Vector4(calibrated.Value.X, calibrated.Value.Y, calibrated.Value.Z, 0f), t);
        else lane.Plot.Add(new Vector4(shown.X, shown.Y, shown.Z, 0f), t);
    }

    private StickAnalyzer StickOf(string id)
    {
        if (!S.Sticks.TryGetValue(id, out var analyzer)) S.Sticks[id] = analyzer = new StickAnalyzer();
        return analyzer;
    }

    private Lane OpenLane(CaptureChannel channel)
    {
        var box = LaneBox;
        if (box == null) return null;
        var plot = As(new AxisHistoryPlot
        {
            Unit = channel.Unit,
            ShowStats = false,
            ShowValues = true,
            HistorySeconds = 60,
            Group = S.Group,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        }, "history");
        Min(plot, 280, channel.Components >= 3 ? 190 : channel.Components == 2 ? 170 : 140);
        bool calibrates = CanCalibrate(channel);
        string[] components = channel.Components switch { 1 => new[] { channel.Control }, 2 => new[] { "X", "Y" }, _ => new[] { "X", "Y", "Z" } };
        // Raw and calibrated in one graph: raw blue, calibrated green, the offset between them shaded.
        if (_values == ScopeValues.Both && calibrates) plot.SetComparison(components);
        else plot.SetChannels(components);
        ScalePlot(plot, channel);

        string id = channel.Id;
        var card = As(new PanelContainer { Name = LaneName(id), SizeFlagsHorizontal = SizeFlags.ExpandFill }, "lane");
        var column = Gap(new VBoxContainer(), 4);
        var head = Gap(new HBoxContainer { MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.PointingHand, TooltipText = "Click to inspect this channel" }, 8);
        string name = channel.Control.Length > 0 ? char.ToUpperInvariant(channel.Control[0]) + channel.Control[1..] : channel.Id;
        head.AddChild(Text(name, "panel_title"));
        string note = _values switch
        {
            ScopeValues.Calibrated when calibrates => " · calibrated",
            ScopeValues.Both when calibrates => " · raw + calibrated",
            _ => "",
        };
        head.AddChild(Text(ShortDevice(channel.Device) + (channel.Unit.Length > 0 ? " · " + channel.Unit : "") + note, "small"));
        head.AddChild(Spacer());
        var range = Text(RangeText(plot), "small");
        head.AddChild(range);
        head.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) SelectChannel(id);
        };
        column.AddChild(head);
        column.AddChild(plot);
        card.AddChild(column);
        DiagnosticsUi.StyleTree(card, Style);
        box.AddChild(card);
        var lane = new Lane { Root = card, Plot = plot, Range = range };
        S.Lanes[id] = lane;
        // Pinned channels' graphs come first.
        if (S.Pinned.Contains(id)) box.MoveChild(card, 0);
        if (S.Items.TryGetValue(id, out var item)) item.SetChecked(0, true);
        return lane;
    }

    // A device's short name for a lane's header ("pad0 · DualShock 4").
    [IgnoreMember]
    private static string ShortDevice(string device)
    {
        if (!TryPad(device, out int pad) || !Input.GetConnectedJoypads().Contains(pad)) return device;
        string label = CalibrationWizard.DeviceLabel(pad);
        int dash = label.IndexOf(" — ", StringComparison.Ordinal);
        if (dash > 0) label = label[..dash];
        else if (label.LastIndexOf(" (#", StringComparison.Ordinal) is int hash and > 0) label = label[..hash];
        return $"{device} · {label}";
    }

    [IgnoreMember]
    private void CloseLane(string id)
    {
        if (!S.Lanes.Remove(id, out var lane)) return;
        LaneBox.RemoveChild(lane.Root);
        lane.Root.Free();
    }

    /// <summary>Opens or closes the lane of a channel by id (as the checkbox in the channel list does).</summary>
    public void SetPlotted(string id, bool plotted)
    {
        var channel = S.Capture.Get(id);
        if (channel == null) return;
        if (plotted)
        {
            S.Wanted.Add(id);
            S.Unplotted.Remove(id);
            if (!S.Lanes.ContainsKey(id)) OpenLane(channel);
        }
        else
        {
            S.Wanted.Remove(id);
            S.Unplotted.Add(id);
            CloseLane(id);
        }
        if (S.Items.TryGetValue(id, out var item)) item.SetChecked(0, plotted);
        if (id == S.Selected) GraphButton?.SetPressedNoSignal(plotted);
    }

    /// <summary>The ids of the channels with a lane.</summary>
    public List<string> PlottedChannels() => new(S.Lanes.Keys);

    /// <summary>Pins a channel (listed first and graphed first) or unpins it.</summary>
    public void SetPinned(string id, bool pinned)
    {
        var s = S;
        s.Pinned.Remove(id);
        if (pinned)
        {
            s.Pinned.Add(id);
            SetPlotted(id, true);
            if (s.Lanes.TryGetValue(id, out var lane)) LaneBox.MoveChild(lane.Root, 0);
        }
        s.TreeShape = string.Empty;
        if (id == s.Selected) PinButton?.SetPressedNoSignal(pinned);
        Refresh();
    }

    [IgnoreMember]
    private void SyncChecks()
    {
        foreach (var (id, item) in S.Items) item.SetChecked(0, S.Lanes.ContainsKey(id));
    }

    [IgnoreMember]
    private void OnChannelEdited()
    {
        var item = ChannelTree?.GetEdited();
        if (item == null) return;
        string id = item.GetMetadata(0).AsString();
        if (!string.IsNullOrEmpty(id)) SetPlotted(id, item.IsChecked(0));
    }

    [IgnoreMember]
    private void OnChannelSelected()
    {
        var item = ChannelTree?.GetSelected();
        string id = item?.GetMetadata(0).AsString();
        if (!string.IsNullOrEmpty(id)) SelectChannel(id);
    }

    /// <summary>Shows a channel's statistics.</summary>
    public void SelectChannel(string id)
    {
        S.Selected = S.Capture.Get(id) != null ? id : null;
        if (S.Selected != null && S.Items.TryGetValue(S.Selected, out var item) && !item.IsSelected(0)) item.Select(0);
        HighlightLanes();
        ShowStatisticsOf(S.Selected == null ? null : S.Capture.Get(S.Selected));
    }

    // The selected channel's lane is outlined in the accent.
    [IgnoreMember]
    private void HighlightLanes()
    {
        if (_laneBox == null) return;
        foreach (var (laneId, lane) in S.Lanes) SetBox(lane.Root, laneId == S.Selected ? _laneSelectedBox : _laneBox);
    }

    [IgnoreMember]
    private void OnGroupCollapsed(TreeItem item)
    {
        string device = item.GetMetadata(1).AsString();
        if (string.IsNullOrEmpty(device)) return;
        if (item.Collapsed) S.Collapsed.Add(device);
        else S.Collapsed.Remove(device);
    }

    // ------------------------------------------------------------------
    //  Channel list, statistics, cards and log
    // ------------------------------------------------------------------

    [IgnoreMember]
    private static string DeviceName(string device)
    {
        // Pads by their controller's name ("pad0 — DualShock 4 — PS4 Controller (#0)").
        if (device.StartsWith("pad", StringComparison.Ordinal) && int.TryParse(device.AsSpan(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pad)
            && Input.GetConnectedJoypads().Contains(pad))
            return $"{device} — {CalibrationWizard.DeviceLabel(pad)}";
        return device;
    }

    /// <summary>Updates the channel list, the statistics, the cards and the status.</summary>
    public void Refresh()
    {
        var s = S;
        var tree = ChannelTree;
        if (tree == null) return;
        var channels = s.Capture.Channels();
        _profileCache.Clear();
        RefreshDeviceFilter(channels);
        string filter = ChannelFilter?.Text?.Trim() ?? string.Empty;
        var shown = new List<CaptureChannel>();
        foreach (var c in channels)
            if (InDeviceFilter(c) && (filter.Length == 0 || c.Id.Contains(filter, StringComparison.OrdinalIgnoreCase))) shown.Add(c);

        string shape = string.Join("|", s.Pinned) + "#" + shown.Count + "#" + filter + "#" + (DeviceFilter?.Selected ?? 0);
        if (shape != s.TreeShape)
        {
            s.TreeShape = shape;
            tree.Clear();
            s.Items.Clear();
            var root = tree.CreateItem();
            if (s.Pinned.Count > 0)
            {
                var pins = tree.CreateItem(root);
                pins.SetText(0, "PINNED");
                pins.SetSelectable(0, false);
                Caption(pins);
                foreach (var id in s.Pinned)
                {
                    var c = s.Capture.Get(id);
                    if (c != null) AddChannelItem(tree, pins, c, c.Id);
                }
            }
            TreeItem group = null;
            string device = null;
            foreach (var c in shown)
            {
                if (s.Pinned.Contains(c.Id)) continue;
                if (c.Device != device)
                {
                    device = c.Device;
                    group = tree.CreateItem(root);
                    group.SetText(0, DeviceName(device));
                    group.SetTooltipText(0, DeviceName(device));
                    group.SetMetadata(1, device);
                    group.SetSelectable(0, false);
                    group.Collapsed = s.Collapsed.Contains(device);
                    Caption(group);
                }
                AddChannelItem(tree, group, c, c.Control);
            }
        }
        double clock = s.Group.Clock;
        var dim = P.Muted;
        foreach (var c in channels)
        {
            if (!s.Items.TryGetValue(c.Id, out var item)) continue;
            item.SetText(1, c.FormatCompact(c.Last));
            double age = clock - c.LastUsec / 1_000_000.0;
            bool stale = age > StaleSeconds && c.Kind != CaptureKind.Sensor;
            item.SetCustomColor(1, stale ? dim : P.Text);
            item.SetCustomColor(2, dim);
            item.SetTooltipText(1, stale ? $"Last sample {age.ToString("0", CultureInfo.InvariantCulture)} s ago" : c.Format(c.Last));
            item.SetText(2, c.Rate.ToString("0.#", CultureInfo.InvariantCulture));
            item.SetTooltipText(2, c.Polled ? "Polled once a frame (the frame rate, not an event rate)" : "Measured arrival rate of changed values (events reaching Godot)");
        }
        if (s.Selected == null && s.Lanes.Count > 0)
            foreach (var c in channels)
                if (s.Lanes.ContainsKey(c.Id)) { s.Selected = c.Id; break; }
        if (s.Selected != null) ShowStatisticsOf(s.Capture.Get(s.Selected));
        var hint = Hint;
        if (hint != null) hint.Visible = s.Lanes.Count == 0;
        HighlightLanes();

        var devices = new HashSet<string>();
        foreach (var c in channels) devices.Add(c.Device);
        SetCard("Devices", devices.Count.ToString(CultureInfo.InvariantCulture));
        SetCard("Channels", channels.Count.ToString(CultureInfo.InvariantCulture));
        double fill = s.Capture.LogCapacity == 0 ? 0 : 100.0 * s.Capture.LogCount / s.Capture.LogCapacity;
        SetCard("Samples", s.Capture.LogTotal.ToString("N0", CultureInfo.InvariantCulture),
            string.Create(CultureInfo.InvariantCulture, $"{fill:0}% of the log{(s.Capture.Overwritten > 0 ? " · " + s.Capture.Overwritten.ToString("N0", CultureInfo.InvariantCulture) + " overwritten" : "")}"));
        double span = s.Capture.StartUsec == 0 ? 0 : clock - s.Capture.StartUsec / 1_000_000.0;
        SetCard("Time", span.ToString("0.0", CultureInfo.InvariantCulture) + " s");

        var chip = StateChip;
        if (chip != null)
        {
            bool listening = Option(ListenOption);
            chip.Text = !listening ? "○ Not listening" : s.Group.Frozen ? "❚❚ Frozen" : s.TriggerArmed ? "◎ Armed" : "● Recording";
            Paint(chip, !listening ? P.Muted : s.Group.Frozen ? P.Warning : s.TriggerArmed ? P.Accent : P.Success);
        }
        if (Status != null)
        {
            Status.Text = s.Notice;
            Status.Visible = s.Notice.Length > 0;
        }
        if (LogCount is { } count) count.Text = string.Create(CultureInfo.InvariantCulture, $"{s.Capture.LogCount:N0} events");
    }

    // A device's row in the channel list: a small muted caption.
    [IgnoreMember]
    private void Caption(TreeItem item)
    {
        item.SetCustomColor(0, P.Muted);
        item.SetCustomFontSize(0, Mathf.RoundToInt(BaseSize * 0.85f));
        if (P.BoldFont != null || _fallbackBold != null) item.SetCustomFont(0, Bold);
    }

    private void AddChannelItem(Tree tree, TreeItem parent, CaptureChannel c, string text)
    {
        var item = tree.CreateItem(parent);
        item.SetCellMode(0, TreeItem.TreeCellMode.Check);
        item.SetEditable(0, true);
        item.SetText(0, text);
        item.SetMetadata(0, c.Id);
        item.SetChecked(0, S.Lanes.ContainsKey(c.Id));
        item.SetTooltipText(0, $"{c.Id} ({c.Kind}{(c.Unit.Length > 0 ? ", " + c.Unit : "")})");
        S.Items[c.Id] = item;
        if (c.Id == S.Selected) item.Select(0);
    }

    private void RefreshDeviceFilter(List<CaptureChannel> channels)
    {
        var picker = DeviceFilter;
        if (picker == null) return;
        var devices = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var c in channels) devices.Add(c.Device);
        if (picker.ItemCount == devices.Count + 1) return;
        string current = picker.Selected > 0 ? picker.GetItemMetadata(picker.Selected).AsString() : S.PendingDevice ?? string.Empty;
        if (S.PendingDevice != null && devices.Contains(S.PendingDevice)) S.PendingDevice = null;
        picker.Clear();
        picker.AddItem("All devices");
        picker.SetItemMetadata(0, string.Empty);
        foreach (var d in devices)
        {
            picker.AddItem(DeviceName(d));
            picker.SetItemMetadata(picker.ItemCount - 1, d);
            if (d == current) picker.Selected = picker.ItemCount - 1;
        }
    }

    private void ShowStatisticsOf(CaptureChannel c)
    {
        var grid = StatsGrid;
        if (grid == null) return;
        if (PinButton != null) { PinButton.Disabled = c == null; PinButton.SetPressedNoSignal(c != null && S.Pinned.Contains(c.Id)); }
        if (GraphButton != null) { GraphButton.Disabled = c == null; GraphButton.SetPressedNoSignal(c != null && S.Lanes.ContainsKey(c.Id)); }
        var stick = StatsStick;
        if (c == null)
        {
            StatsTitle.Text = "Select a channel to inspect it.";
            if (StatsKind != null) StatsKind.Text = string.Empty;
            if (stick != null) stick.Visible = false;
            SetRows(grid, Array.Empty<(string, string)>());
            return;
        }
        StatsTitle.Text = c.Control.Length > 0 ? char.ToUpperInvariant(c.Control[0]) + c.Control[1..] : c.Id;
        if (StatsKind != null) StatsKind.Text = $"{c.Kind}{(c.Components > 1 ? " · " + c.Components + " axes" : "")} · {DeviceName(c.Device)}";
        if (stick != null)
        {
            stick.Visible = c.Kind == CaptureKind.Stick;
            if (stick.Visible && stick.Analyzer != StickOf(c.Id))
            {
                stick.Analyzer = StickOf(c.Id);
                stick.QueueRedraw();
            }
        }
        var gaps = c.Gaps();
        double age = S.Group.Clock - c.LastUsec / 1_000_000.0;
        static string G(float ms) => Fmt.Num(ms, Fmt.Brief) + " ms";
        string unit = c.Unit.Length > 0 ? " " + c.Unit : "";
        string V(float v) => Fmt.Plus(v) + Fmt.Num(v, Mathf.Abs(v) >= 100f ? Fmt.Brief1 : Fmt.Fixed3) + unit;
        var rows = new List<(string, string)> { ("#Now", "") };
        if (c.Components > 1)
        {
            string[] axes = { "X", "Y", "Z" };
            for (int i = 0; i < c.Components && i < 3; i++) rows.Add((axes[i], V(c.Last[i])));
        }
        else rows.Add(("Value", c.Format(c.Last)));
        rows.Add((c.Polled ? "Polling rate" : "Rate", string.Create(CultureInfo.InvariantCulture, $"{c.Rate:0.#}/s")));
        rows.Add(("Noise", c.Format(c.StdDev)));
        rows.Add(("Gap P95", gaps.Count == 0 ? "—" : G(gaps.P95)));
        rows.Add(("#Range", ""));
        rows.Add(("Minimum", c.Format(c.Min)));
        rows.Add(("Maximum", c.Format(c.Max)));
        rows.Add(("Mean", c.Format(c.Mean)));
        rows.Add(("RMS", c.Format(c.Rms)));
        rows.Add(("#Timing", ""));
        rows.Add(("Samples", c.Count.ToString("N0", CultureInfo.InvariantCulture)));
        rows.Add(("Last sample", age < 0.05 ? "now" : age.ToString("0.0", CultureInfo.InvariantCulture) + " s ago"));
        rows.Add(("Arrivals", c.Polled ? "once a frame" : "events reaching Godot"));
        rows.Add(("Gap min", gaps.Count == 0 ? "—" : G(gaps.Min)));
        rows.Add(("Gap median", gaps.Count == 0 ? "—" : G(gaps.Median)));
        rows.Add(("Gap P99", gaps.Count == 0 ? "—" : G(gaps.P99)));
        rows.Add(("Gap max", gaps.Count == 0 ? "—" : G(gaps.Max) + $" (last {gaps.Count})"));
        SetRows(grid, rows);
    }

    // Two labels per row: a muted key on the left, the value on the right; a key starting with "#" is a section
    // caption ("NOW", "RANGE").
    private void SetRows(GridContainer grid, IReadOnlyList<(string Key, string Value)> rows)
    {
        while (grid.GetChildCount() < rows.Count * 2)
        {
            bool key = grid.GetChildCount() % 2 == 0;
            var label = Text(string.Empty, key ? "key" : "value");
            label.MouseFilter = MouseFilterEnum.Pass;
            if (!key)
            {
                label.ClipText = true;
                label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                label.HorizontalAlignment = HorizontalAlignment.Right;
            }
            grid.AddChild(label);
            Style(label);
        }
        var p = P;
        for (int i = 0; i < grid.GetChildCount(); i++)
        {
            var label = (Label)grid.GetChild(i);
            int row = i / 2;
            label.Visible = row < rows.Count;
            if (row >= rows.Count) continue;
            bool caption = rows[row].Key.StartsWith('#');
            if (i % 2 == 1)
            {
                label.Text = rows[row].Value;
                label.TooltipText = rows[row].Value;
                continue;
            }
            label.Text = caption ? rows[row].Key[1..].ToUpperInvariant() : rows[row].Key;
            // Captions are small and bold, with room above them; set only when a row changes kind.
            string kind = caption ? "caption" : "key";
            if (label.GetMeta("row_kind", "key").AsString() == kind) continue;
            label.SetMeta("row_kind", kind);
            label.AddThemeFontSizeOverride("font_size", Mathf.RoundToInt(BaseSize * (caption ? 0.8f : 0.92f)));
            if (caption) label.AddThemeFontOverride("font", Bold);
            else label.RemoveThemeFontOverride("font");
            label.VerticalAlignment = caption ? VerticalAlignment.Bottom : VerticalAlignment.Center;
            label.CustomMinimumSize = new Vector2(0, caption ? p.Px(26) : 0);
            Paint(label, p.Muted);
        }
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
        if (LogCount is { } count) count.Text = string.Create(CultureInfo.InvariantCulture, $"{s.Capture.LogCount:N0} events");
    }
}
