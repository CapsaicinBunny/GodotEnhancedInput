using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using static GodotEnhancedInput.DiagnosticsUi;

namespace GodotEnhancedInput;

/// <summary>
/// A guided calibration screen around <see cref="CalibrationSession"/>, for a game's settings and for the editor,
/// in five steps: <b>select</b> the device (a controller, or this device's own gyroscope on phones and tablets),
/// what to calibrate (stick, trigger, wheel, pedal, gyroscope, axis) and the control; <b>rest</b> (its resting
/// value and noise; moving restarts this, so deliberate motion never counts as drift); <b>range</b> (move it to its
/// ends); <b>validate</b> (the corrected preview should rest at the centre and reach the edge everywhere); and
/// <b>save</b>. The raw reading and the corrected preview are shown side by side, with a table of what was measured
/// and what is proposed, and the inner and outer deadzone to preview. Results that are not trustworthy say so: a
/// stick that did not reach its edge in enough directions gets only its centre corrected, a gyroscope that moved
/// is rejected. <see cref="Apply"/>, <see cref="Revert"/> and <see cref="Reset"/> manage what is applied; with
/// <see cref="AutoApply"/> a finished calibration is applied (and written into <see cref="Profile"/>) at once.
/// It reads the device from <see cref="User"/>'s raw input when set (its device profile is then already applied —
/// calibrate against raw input to avoid correcting twice), else from Godot's <c>Input</c>.
/// </summary>
[Tool]
[GlobalClass]
public partial class CalibrationWizard : PanelContainer
{
    /// <summary>Emitted when a calibration finishes (the result is in <see cref="Result"/>).</summary>
    [Signal] public delegate void CalibrationFinishedEventHandler(int target, int device);

    /// <summary>Emitted when "Save to device profile…" is pressed (the editor shows a file dialog).</summary>
    [Signal] public delegate void SaveRequestedEventHandler();

    /// <summary>Raised when a calibration finishes, with its result.</summary>
    public event Action<CalibrationResult> Completed;

    /// <summary>What to calibrate.</summary>
    [Export]
    public CalibrationTarget Target
    {
        get => _target;
        set
        {
            _target = value;
            if (_targetPicker != null) _targetPicker.Selected = (int)value;
        }
    }
    private CalibrationTarget _target = CalibrationTarget.Stick;

    /// <summary>The joypad index, or <see cref="SourceKey.Handheld"/> for this device's own gyroscope.</summary>
    [Export]
    public int Device
    {
        get => _device;
        set
        {
            _device = value;
            SelectDevice();
        }
    }
    private int _device;

    /// <summary>The axis indices to read (empty: the target's defaults).</summary>
    [Export] public int[] Axes { get; set; } = Array.Empty<int>();

    /// <summary>How long the control must rest.</summary>
    [Export(PropertyHint.Range, "0.2,10,0.1,suffix:s")] public double RestSeconds { get; set; } = 1.5;

    /// <summary>When set, an applied calibration is written into this profile (axes) — save it afterwards.</summary>
    [Export] public DeviceProfile Profile { get; set; }

    /// <summary>Apply a finished calibration at once (off: wait for <see cref="Apply"/>, after validating).</summary>
    [Export] public bool AutoApply { get; set; } = true;

    /// <summary>
    /// When set, the device is read from this user's raw input instead of Godot's <c>Input</c> (a user that closed reads
    /// zero). Kept by its id: a disposed handle does not lose it.
    /// </summary>
    public InputUser User
    {
        get => _user.Get();
        set => _user = UserRef.Of(value);
    }
    private UserRef _user;

    /// <summary>The running (or last) session.</summary>
    public CalibrationSession Session { get; private set; }

    /// <summary>The last result, or null.</summary>
    public CalibrationResult Result => Session?.Result;

    /// <summary>The result applied now (by <see cref="Apply"/> or <see cref="AutoApply"/>), or null.</summary>
    public CalibrationResult Applied { get; private set; }

    /// <summary>Whether the corrected preview passed validation (rests at the centre, reaches the edge).</summary>
    public bool Validated { get; private set; }

    /// <summary>Whether the result was saved (see <see cref="MarkSaved"/>).</summary>
    public bool Saved { get; private set; }

    /// <summary>The inner deadzone previewed (a share of the travel; readings inside it read 0).</summary>
    public float InnerDeadzone
    {
        get => _inner;
        set
        {
            _inner = Mathf.Clamp(value, 0f, 0.9f);
            SyncDeadzoneUi();
        }
    }
    private float _inner;

    /// <summary>The outer deadzone previewed (readings past it read full).</summary>
    public float OuterDeadzone
    {
        get => _outer;
        set
        {
            _outer = Mathf.Clamp(value, 0.1f, 1f);
            SyncDeadzoneUi();
        }
    }
    private float _outer = 1f;

    /// <summary>Read the device every frame (off: feed <see cref="Session"/> yourself, e.g. in tests).</summary>
    public bool ReadDevice { get; set; } = true;

    private OptionButton _targetPicker, _devicePicker, _controlPicker;
    private HBoxContainer _steps;
    private Label _heading, _subject, _stepCaption, _instructions, _warning, _measuredTitle, _measuredCaption, _correctedCaption;
    private Label _coverageCaption, _coverageValue, _tableTitle, _hint;
    private ProgressBar _progress;
    private HFlowContainer _checks;
    private VBoxContainer _table;
    private Button _start, _finish, _cancel, _back, _continue, _apply, _revert, _reset, _save, _copy;
    private StickVisualizer _stick, _corrected;
    private AxisHistoryPlot _history;
    private PanelContainer _correctedPanel;
    private HSlider _innerSlider, _outerSlider;
    private Label _innerValue, _outerValue;
    private StyleBoxFlat _stepDone, _stepNow, _stepLater;
    private Font _fallbackBold;
    private CalibrationSession _preview;
    private CalibrationResult _previouslyApplied;
    private readonly StickAnalyzer _validator = new();
    private double _time;
    private Vector4 _shown = new(float.NaN, 0f, 0f, 0f);
    private bool _syncing, _styling, _paletteSet;
    private DiagnosticsPalette _palette;

    // The layout this node was built with: a node built by an older version (kept across an assembly reload) is
    // built again, since the controls it lacks would be null.
    private int _layout;
    private const int LayoutVersion = 5;

    /// <summary>The raw reading's stick plot (shown for sticks).</summary>
    public StickVisualizer StickView => _stick;

    /// <summary>The corrected preview's stick plot (shown for sticks).</summary>
    public StickVisualizer CorrectedStickView => _corrected;

    /// <summary>
    /// The graph for triggers, pedals, wheels, axes, pens, touchpads and motion sensors: the raw reading and the
    /// corrected preview in one graph, with the offset between them shaded (see <see cref="AxisHistoryPlot.SetComparison"/>).
    /// </summary>
    public AxisHistoryPlot HistoryView => _history;

    /// <summary>The corrected preview's graph: the same graph as <see cref="HistoryView"/>, which shows both.</summary>
    public AxisHistoryPlot CorrectedHistoryView => _history;

    /// <summary>
    /// The colours, fonts and scale the wizard draws with. Unset, it takes the editor theme's colours in the editor
    /// and dark defaults in a game.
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

    /// <summary>The five steps and where the wizard is (0 select … 4 save; a step before it is done).</summary>
    public int CurrentStep
    {
        get
        {
            var stage = Session?.Stage ?? CalibrationStage.Idle;
            return stage switch
            {
                CalibrationStage.Rest => 1,
                CalibrationStage.Range => 2,
                CalibrationStage.Done => Saved ? 5 : Validated || Result?.Target == CalibrationTarget.Gyroscope ? 4 : 3,
                _ => 0,
            };
        }
    }

    /// <summary>Creates the wizard.</summary>
    public CalibrationWizard()
    {
        // The editor runs constructors again when it reloads the C# assembly, on nodes that already have
        // their children (and get their references back): build only once.
        if (GetChildCount() > 0) return;
        Build();
        ApplyPalette();
        ConfigureView();
    }

    // ------------------------------------------------------------------
    //  Building
    // ------------------------------------------------------------------

    [IgnoreMember]
    private void Build()
    {
        _layout = LayoutVersion;
        As(this, "card");
        var column = Gap(new VBoxContainer(), 12);
        AddChild(column);

        // Header: what is calibrated, on which device and control; the pickers under it.
        var header = Gap(new HBoxContainer(), 12);
        _heading = Text("Stick calibration", "heading");
        header.AddChild(_heading);
        _subject = Text(string.Empty, "subject");
        _subject.HorizontalAlignment = HorizontalAlignment.Right;
        _subject.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _subject.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _subject.ClipText = true;
        header.AddChild(_subject);
        column.AddChild(header);

        var pickers = Gap(new HFlowContainer(), 18);
        _devicePicker = Min(new OptionButton { TooltipText = "The device to calibrate (devices with nothing to calibrate are greyed out; hover them for why)", ClipText = true, FitToLongestItem = false }, 220, 0);
        _devicePicker.ItemSelected += OnDevicePicked;
        pickers.AddChild(Picker("Device", _devicePicker));
        _targetPicker = new OptionButton { TooltipText = "What to calibrate" };
        foreach (CalibrationTarget t in Enum.GetValues(typeof(CalibrationTarget))) _targetPicker.AddItem(t.ToString(), (int)t);
        _targetPicker.Selected = (int)_target;
        _targetPicker.ItemSelected += i =>
        {
            _target = (CalibrationTarget)(int)i;
            Axes = Array.Empty<int>();   // the target's default control
            ConfigureView();
        };
        pickers.AddChild(Picker("Calibrate", _targetPicker));
        _controlPicker = new OptionButton { TooltipText = "Which stick, trigger or axis (wheels and pedals often use axes past the standard six)" };
        _controlPicker.ItemSelected += i =>
        {
            Axes = ParseAxes(_controlPicker.GetItemMetadata((int)i).AsString());
            ConfigureView();
        };
        pickers.AddChild(Picker("Control", _controlPicker));
        column.AddChild(pickers);
        RefreshDevices();

        // The flow scrolls between the header and the footer.
        var scroll = Min(new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill }, 0, 320);
        var body = Gap(new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill }, 14);
        scroll.AddChild(body);
        column.AddChild(scroll);

        // The steps: done ones ticked, the current one highlighted, later ones muted.
        _steps = Gap(new HBoxContainer(), 6);
        string[,] steps = { { "Select", "Pick the device and control" }, { "Rest", "Measure the neutral position" }, { "Range", "Measure the full travel" }, { "Validate", "Check the corrected input" }, { "Save", "Apply it, then write it into a device profile" } };
        for (int i = 0; i < 5; i++)
        {
            var step = Gap(new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center }, 1);
            var mark = Text((i + 1).ToString(CultureInfo.InvariantCulture), "step_mark");
            mark.HorizontalAlignment = HorizontalAlignment.Center;
            step.AddChild(mark);
            var name = Text(steps[i, 0], "step_name");
            name.HorizontalAlignment = HorizontalAlignment.Center;
            name.ClipText = true;
            step.AddChild(name);
            var panel = Min(As(new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = steps[i, 1], MouseFilter = MouseFilterEnum.Pass }, "step"), 0, 46);
            panel.AddChild(step);
            _steps.AddChild(panel);
        }
        body.AddChild(_steps);

        // What to do now.
        var now = Gap(new VBoxContainer(), 4);
        _stepCaption = Text("STEP 1 OF 5", "caption");
        now.AddChild(_stepCaption);
        _instructions = Text("Press Start to calibrate.", "instruction", wrap: true);
        now.AddChild(_instructions);
        _warning = Text(string.Empty, "warning", wrap: true);
        _warning.Visible = false;
        now.AddChild(_warning);
        body.AddChild(now);

        // The measured input and the proposed correction, side by side.
        var plots = Gap(new HBoxContainer(), 12);
        _stick = Min(As(new StickVisualizer
        {
            Title = "Raw input", ShowRate = false, ShowTitle = false, ShowTrail = true, TrailFade = false, ShowPointer = false, ShowRestMarker = false,
            ShowOutline = false, ShowCoverageRing = true, DashedDeadzone = true, Deadzone = 0f, SizeFlagsHorizontal = SizeFlags.ExpandFill,
        }, "plot_measured"), 200, 340);
        _history = Min(As(new AxisHistoryPlot { Title = "Raw input", ShowStats = false, SizeFlagsHorizontal = SizeFlags.ExpandFill }, "history"), 260, 260);
        plots.AddChild(PlotPanel("Measured input", _stick, _history, out _measuredTitle, out _measuredCaption));
        _corrected = Min(As(new StickVisualizer
        {
            Title = "Corrected (preview)", ShowRate = false, ShowTitle = false, ShowTrail = false, TrailFade = false, ShowPointer = false, ShowRestMarker = false,
            ShowOutline = false, ShowCoverageRing = true, DashedDeadzone = true, SizeFlagsHorizontal = SizeFlags.ExpandFill,
        }, "plot_corrected"), 200, 340);
        _correctedPanel = PlotPanel("Proposed correction", _corrected, null, out _, out _correctedCaption);
        plots.AddChild(_correctedPanel);
        body.AddChild(plots);

        // How far the current step is, and the checklist.
        var coverage = Gap(new VBoxContainer(), 4);
        _coverageCaption = Text("Progress", "label");
        coverage.AddChild(_coverageCaption);
        _coverageValue = Text("0%", "big");
        coverage.AddChild(_coverageValue);
        coverage.AddChild(Min(Gap(new VBoxContainer(), 0), 0, 2));
        _progress = Min(As(new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.001, ShowPercentage = false, SizeFlagsHorizontal = SizeFlags.ExpandFill }, "bar"), 0, 6);
        coverage.AddChild(_progress);
        _checks = Gap(new HFlowContainer(), 18);
        coverage.AddChild(_checks);
        body.AddChild(coverage);

        // Measured and proposed, one row per metric.
        var results = Gap(new VBoxContainer(), 6);
        _tableTitle = Text("RESULTS", "caption");
        results.AddChild(_tableTitle);
        _table = Gap(new VBoxContainer(), 0);
        results.AddChild(_table);
        body.AddChild(results);

        // The deadzone to preview, and what to do with the result.
        var tune = As(new PanelContainer(), "panel");
        var tuneBox = Gap(new VBoxContainer(), 8);
        tuneBox.AddChild(Text("DEADZONE (PREVIEW)", "caption"));
        var sliders = Gap(new HBoxContainer(), 18);
        (_innerSlider, _innerValue) = DeadzoneRow(sliders, "Inner", 0f);
        _innerSlider.ValueChanged += OnInnerSliderMoved;
        (_outerSlider, _outerValue) = DeadzoneRow(sliders, "Outer", 1f);
        _outerSlider.ValueChanged += OnOuterSliderMoved;
        tuneBox.AddChild(sliders);
        var actions = Gap(new HFlowContainer(), 6);
        _apply = new Button { Text = "Apply", Disabled = true, TooltipText = "Use this calibration (and write it into the profile, when one is set)" };
        _apply.Pressed += Apply;
        actions.AddChild(_apply);
        _revert = new Button { Text = "Revert", Disabled = true, TooltipText = "Go back to the calibration applied before" };
        _revert.Pressed += Revert;
        actions.AddChild(_revert);
        _reset = new Button { Text = "Reset", Disabled = true, TooltipText = "Discard the measurement and what was applied" };
        _reset.Pressed += Reset;
        actions.AddChild(_reset);
        _copy = new Button { Text = "Copy", Disabled = true, TooltipText = "Copy the result and the modifiers that apply it on a binding" };
        _copy.Pressed += CopyResult;
        actions.AddChild(_copy);
        _save = new Button { Text = "Save to device profile…", Disabled = true };
        _save.Pressed += () => EmitSignal(SignalName.SaveRequested);
        actions.AddChild(_save);
        tuneBox.AddChild(actions);
        tune.AddChild(tuneBox);
        body.AddChild(tune);

        // Footer: restart and the step's other ways out on the left; what is missing and Continue on the right.
        var footer = As(new PanelContainer(), "footer");
        var row = Gap(new HBoxContainer(), 6);
        _start = new Button { Text = "Restart", TooltipText = "Measure again from the rest step" };
        _start.Pressed += Begin;
        row.AddChild(_start);
        _back = new Button { Text = "Back", TooltipText = "Measure the rest again" };
        _back.Pressed += () => { if (Session != null && Session.Stage == CalibrationStage.Range) Begin(); };
        row.AddChild(_back);
        _cancel = new Button { Text = "Cancel", TooltipText = "Stop this calibration" };
        _cancel.Pressed += () => Session?.Cancel();
        row.AddChild(_cancel);
        _finish = new Button { Text = "Done moving", TooltipText = "Accept the range measured so far (pedals and wheels that never reach the nominal ends)" };
        _finish.Pressed += () => Session?.Finish();
        row.AddChild(_finish);
        row.AddChild(Spacer());
        _hint = Text(string.Empty, "hint");
        row.AddChild(_hint);
        _continue = Min(As(new Button { Text = "Start" }, "primary"), 96, 0);
        _continue.Pressed += Continue;
        row.AddChild(_continue);
        footer.AddChild(row);
        column.AddChild(footer);
    }

    [IgnoreMember]
    private static HBoxContainer Picker(string caption, OptionButton picker)
    {
        var row = Gap(new HBoxContainer(), 6);
        row.AddChild(Text(caption.ToUpperInvariant(), "caption"));
        row.AddChild(picker);
        return row;
    }

    private static PanelContainer PlotPanel(string title, Control stick, Control graph, out Label heading, out Label caption)
    {
        var panel = As(new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1f }, "panel");
        var box = Gap(new VBoxContainer(), 8);
        heading = Text(title, "panel_title");
        box.AddChild(heading);
        box.AddChild(stick);
        if (graph != null) box.AddChild(graph);
        caption = Text(string.Empty, "muted");
        caption.ClipText = true;
        caption.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        box.AddChild(caption);
        panel.AddChild(box);
        return panel;
    }

    // The sliders connect to methods of this node, not to a lambda that captures a delegate: after the editor reloads
    // the C# assembly, Godot restores a connection to a method of a [Tool] node it keeps, but not one to a closure, so a
    // wizard kept open in a tool scene lost its sliders (#175).
    [IgnoreMember]
    private void OnInnerSliderMoved(double value)
    {
        if (!_syncing) InnerDeadzone = (float)value;
    }

    [IgnoreMember]
    private void OnOuterSliderMoved(double value)
    {
        if (!_syncing) OuterDeadzone = (float)value;
    }

    private static (HSlider, Label) DeadzoneRow(Container parent, string name, float initial)
    {
        var row = Gap(new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill }, 8);
        row.AddChild(Min(Text(name, "label"), 44, 0));
        var slider = new HSlider { MinValue = 0, MaxValue = 1, Step = 0.01, Value = initial, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        var value = Min(Text(slider.Value.ToString("0.00", CultureInfo.InvariantCulture), "label"), 36, 0);
        value.HorizontalAlignment = HorizontalAlignment.Right;
        row.AddChild(slider);
        row.AddChild(value);
        parent.AddChild(row);
        return (slider, value);
    }

    // ------------------------------------------------------------------
    //  Styling
    // ------------------------------------------------------------------

    private int BaseSize => P.FontSize > 0 ? P.FontSize : GetThemeDefaultFontSize();

    private Font Bold => P.BoldFont ?? (_fallbackBold ??= FallbackBold(this));

    private StyleBoxFlat Box(Color background, Color? border = null, float radius = 6, float padX = 0, float padY = 0)
        => DiagnosticsUi.Box(P, background, border, radius, padX, padY);

    /// <summary>Styles every control from <see cref="Palette"/> (again after it changes).</summary>
    [IgnoreMember]
    private void ApplyPalette()
    {
        if (_steps == null || _styling) return;
        _styling = true;
        try
        {
            var p = P;
            _stepDone = Box(p.Raised, padX: 6, padY: 6);
            _stepNow = Box(p.Accent with { A = 0.3f }, p.Accent with { A = 0.7f }, padX: 6, padY: 6);
            _stepLater = Box(p.Raised with { A = p.Raised.A * 0.6f }, padX: 6, padY: 6);
            _wrapped = null;
            DiagnosticsUi.StyleTree(this, Style);
        }
        finally { _styling = false; }
        UpdateUi();
    }

    [IgnoreMember]
    private void Style(Control c)
    {
        var p = P;
        if (DiagnosticsUi.Style(c, p, BaseSize, Bold, Tip)) return;
        switch (c.GetMeta(RoleKey).AsString())
        {
            case "plot_measured":
            case "plot_corrected":
            {
                var view = (StickVisualizer)c;
                bool corrected = c.GetMeta(RoleKey).AsString() == "plot_corrected";
                view.TextColor = p.Text;
                view.StatsColor = p.Muted;
                view.GridColor = p.Text with { A = 0.16f };
                view.PlateColor = p.Text with { A = 0.035f };
                view.DotColor = p.Text;
                // The line stands out and the coverage ring around it recedes: a bright, thick line against thinner,
                // slightly see-through segments in the opposite hue. Measured: the raw readings in blue over amber segments
                // (and a faint reference circle). Correction: a green circle (green is the corrected reading
                // everywhere) over purple segments.
                bool light = p.Card.Luminance > 0.5f;
                var line = corrected ? p.Success : light ? p.Accent : p.Accent.Lightened(0.15f);
                var ring = corrected ? p.Purple : p.Offset;
                view.TrailColor = line;
                view.TrailWidth = 2.5f;
                view.OutlineColor = line;
                view.OutlineWidth = 3f;
                view.CoveredColor = ring with { A = 0.8f };
                view.UncoveredColor = p.Muted with { A = 0.18f };
                view.CircleColor = corrected ? line : p.Muted with { A = 0.3f };
                view.CircleWidth = corrected ? 3f : 1f;
                view.LineScale = p.Scale;
                view.QueueRedraw();
                break;
            }
        }
    }

    // Tooltips are set every frame: wrap each text once.
    private Dictionary<string, string> _wrapped;

    [IgnoreMember]
    private string Tip(string text)
    {
        if (P.Wrap == null) return text;
        _wrapped ??= new Dictionary<string, string>();
        if (_wrapped.TryGetValue(text, out var wrapped)) return wrapped;
        if (_wrapped.Count > 256) _wrapped.Clear();
        return _wrapped[text] = P.Wrap(text);
    }

    /// <inheritdoc/>
    public override void _Notification(int what)
    {
        // Follow the editor theme when no palette was given.
        if (what != NotificationThemeChanged || _paletteSet || _styling || _steps == null) return;
        _palette = null;
        ApplyPalette();
    }

    [IgnoreMember]
    private void SyncDeadzoneUi()
    {
        if (_innerSlider == null) return;
        _syncing = true;
        _innerSlider.Value = _inner;
        _outerSlider.Value = _outer;
        _innerValue.Text = _inner.ToString("0.00", CultureInfo.InvariantCulture);
        _outerValue.Text = _outer.ToString("0.00", CultureInfo.InvariantCulture);
        _syncing = false;
        if (_corrected != null) _corrected.Deadzone = _target == CalibrationTarget.Stick ? _inner : 0f;
        _validator.Clear();
        _validatedMin = _validatedMax = 0f;
        if (_target == CalibrationTarget.Touchpad) _validatedMin = 1f;
        _validMinY = 1f;
        _validMaxY = 0f;
        _validCount = 0;
        _validMean = _validM2 = 0;
        Validated = false;
    }

    // ------------------------------------------------------------------
    //  Devices and controls
    // ------------------------------------------------------------------

    /// <summary>A controller's name for menus: its recognised model and its own name ("DualShock 4 — PS4 Controller (#0)").</summary>
    [IgnoreMember]
    public static string DeviceLabel(int device)
    {
        string name = Input.GetJoyName(device);
        var family = ControllerDetection.Detect(device);
        string model = family is ControllerFamily.Unknown or ControllerFamily.Generic ? string.Empty : ControllerDetection.DisplayName(family);
        string label = string.IsNullOrEmpty(model) || model == name ? name : $"{model} — {name}";
        return $"{(string.IsNullOrEmpty(label) ? "Controller" : label)} (#{device})";
    }

    // Devices listed but with nothing to calibrate (their metadata in the device menu).
    private const int NoDevice = -100, KeyboardMouseDevice = -10, TouchDevice = -11;

    /// <summary>The device id the wizard uses for a pen (<see cref="Device"/>; its pressure is calibrated).</summary>
    public const int PenDevice = -12;

    /// <summary>Whether this device (a phone or tablet) reports motion sensors.</summary>
    [IgnoreMember]
    public static bool HasHandheldSensors()
        => Input.GetAccelerometer() != Vector3.Zero || Input.GetGyroscope() != Vector3.Zero || Input.GetGravity() != Vector3.Zero;

    /// <summary>
    /// The devices for the device menu: (label, device, why it cannot be calibrated — empty when it can).
    /// Connected controllers, this device's motion sensors (<see cref="SourceKey.Handheld"/>), a pen (its pressure),
    /// and the keyboard and mouse and the touchscreen, listed with the reason they have nothing to calibrate.
    /// </summary>
    public static List<(string Label, int Device, string Unavailable)> DeviceChoices()
    {
        var list = new List<(string, int, string)>();
        foreach (int pad in Input.GetConnectedJoypads()) list.Add((DeviceLabel(pad), pad, string.Empty));
        if (list.Count == 0) list.Add(("No controller connected", NoDevice, "Connect a controller, wheel or pedals to calibrate it."));
        list.Add(HasHandheldSensors()
            ? ("This device — motion sensors", SourceKey.Handheld, string.Empty)
            : ("This device — no motion sensors", SourceKey.Handheld, "This device reports no gyroscope or accelerometer (phones and tablets do; their sensors are turned on in Project Settings → Input Devices → Sensors)."));
        list.Add(("Keyboard and mouse — nothing to calibrate", KeyboardMouseDevice, "Keys and mouse buttons are on or off, and the mouse reports movement, not a position with a resting point: there is no drift or range to measure."));
        list.Add(("Touchscreen — nothing to calibrate", TouchDevice, "Touches report screen positions, which need no calibration."));
        list.Add(("Pen — pressure", PenDevice, string.Empty));
        return list;
    }

    /// <summary>Lists the devices by name (call when controllers connect or disconnect).</summary>
    [IgnoreMember]
    public void RefreshDevices()
    {
        if (_devicePicker == null) return;
        _devicePicker.Clear();
        foreach (var (label, device, unavailable) in DeviceChoices())
        {
            int i = _devicePicker.ItemCount;
            _devicePicker.AddItem(label);
            _devicePicker.SetItemMetadata(i, device);
            _devicePicker.SetItemDisabled(i, unavailable.Length > 0);
            _devicePicker.SetItemTooltip(i, unavailable.Length > 0 ? Tip(unavailable) : "Calibrate this device");
        }
        SelectDevice();
    }

    [IgnoreMember]
    private void SelectDevice()
    {
        if (_devicePicker == null) return;
        int first = -1;
        for (int i = 0; i < _devicePicker.ItemCount; i++)
        {
            if (_devicePicker.IsItemDisabled(i)) continue;
            int id = _devicePicker.GetItemMetadata(i).AsInt32();
            // Fall back to a controller or this device's sensors, never to the pen on its own.
            if (first < 0 && (id >= 0 || id == SourceKey.Handheld)) first = i;
            if (id != _device) continue;
            _devicePicker.Selected = i;
            UpdateTargets();
            return;
        }
        // The chosen device is not there: pick the first one that can be calibrated (or show that none can).
        if (first >= 0)
        {
            _devicePicker.Selected = first;
            _device = _devicePicker.GetItemMetadata(first).AsInt32();
        }
        else if (_devicePicker.ItemCount > 0) _devicePicker.Selected = 0;
        UpdateTargets();
    }

    /// <summary>What a device can calibrate: this device's sensors, a pen's pressure, a controller's sticks, triggers, axes and sensors.</summary>
    [IgnoreMember]
    public static bool Offers(int device, CalibrationTarget target) => device switch
    {
        SourceKey.Handheld => target is CalibrationTarget.Gyroscope or CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer,
        PenDevice => target == CalibrationTarget.PenPressure,
        // Godot reads no magnetometer from pads; a touchpad only on pads that report one.
        _ => target switch
        {
            CalibrationTarget.Magnetometer or CalibrationTarget.PenPressure => false,
            CalibrationTarget.Touchpad => device >= 0 && Input.GetConnectedJoypads().Contains(device) && Input.GetJoyNumTouchpads(device) > 0,
            _ => true,
        },
    };

    /// <summary>Greys out what the device cannot calibrate, and moves off it.</summary>
    [IgnoreMember]
    private void UpdateTargets()
    {
        if (_targetPicker == null) return;
        int first = -1;
        for (int i = 0; i < _targetPicker.ItemCount; i++)
        {
            bool offered = Offers(_device, (CalibrationTarget)_targetPicker.GetItemId(i));
            _targetPicker.SetItemDisabled(i, !offered);
            if (offered && first < 0) first = i;
        }
        if (Offers(_device, _target) || first < 0) return;
        _target = (CalibrationTarget)_targetPicker.GetItemId(first);
        _targetPicker.Selected = first;
        Axes = Array.Empty<int>();
    }

    [IgnoreMember]
    private void OnDevicePicked(long index)
    {
        int device = _devicePicker.GetItemMetadata((int)index).AsInt32();
        if (_devicePicker.IsItemDisabled((int)index)) return;
        _device = device;
        UpdateTargets();
        ConfigureView();
    }

    [IgnoreMember]
    internal void OnJoyConnectionChanged(long device, bool connected)
    {
        bool running = Session != null && Session.Stage is CalibrationStage.Rest or CalibrationStage.Range;
        // The pad being calibrated went away: its readings would be zeros, not a measurement.
        if (running && !connected && device == Session.Device)
        {
            Session.Cancel();
            running = false;
        }
        RefreshDevices();
        // Another pad came or went: leave a running calibration's view alone.
        if (!running) ConfigureView();
    }

    /// <inheritdoc/>
    public override void _EnterTree()
    {
#if TOOLS
        if (Engine.IsEditorHint())
            ListenToJoypadsInEditor(true);
        else
            Input.Singleton.JoyConnectionChanged += OnJoyConnectionChanged;
#else
        Input.Singleton.JoyConnectionChanged += OnJoyConnectionChanged;
#endif
        if (EnsureLayout()) return;
        RefreshDevices();
    }

    /// <summary>
    /// Builds the controls again when this node was built by an older version of the wizard and kept across an
    /// assembly reload (the controls it lacks would be null). Returns whether it did.
    /// </summary>
    [IgnoreMember]
    private bool EnsureLayout()
    {
        if (!DiagnosticsUi.ClearStaleLayout(this, _layout, LayoutVersion)) return false;
        Build();
        ApplyPalette();
        ConfigureView();
        return true;
    }

    /// <inheritdoc/>
    public override void _ExitTree()
    {
#if TOOLS
        if (Engine.IsEditorHint())
        {
            ListenToJoypadsInEditor(false);
            return;
        }
#endif
        Input.Singleton.JoyConnectionChanged -= OnJoyConnectionChanged;
    }

#if TOOLS
    // In the editor, Input's joy_connection_changed reaches the wizard through this method by name, not through a C#
    // delegate: when the editor reloads the C# assembly (a rebuild) a delegate connection breaks, cannot be
    // disconnected, and stays on the signal, failing whenever a pad comes or goes (#172). A connection by name keeps
    // working and goes with the node. Games keep the delegate connection: they never reload the assembly. Editor builds
    // only, so no game has this method.
    [IgnoreMember]
    private void ListenToJoypadsInEditor(bool listen)
    {
        var callable = new Callable(this, MethodName.OnJoyConnectionChangedInEditor);
        bool connected = Input.Singleton.IsConnected(Input.SignalName.JoyConnectionChanged, callable);
        if (listen && !connected) Input.Singleton.Connect(Input.SignalName.JoyConnectionChanged, callable);
        else if (!listen && connected) Input.Singleton.Disconnect(Input.SignalName.JoyConnectionChanged, callable);
    }

    // The one nonpublic member Godot registers on a class games ship (SB052's exception, recorded on the member): the
    // engine calls it by name. Not script API; editor builds only.
    [ScriptReachable("editor builds only: the engine calls it by name for Input.joy_connection_changed, which survives the editor reloading the C# assembly (#172); not script API")]
    private void OnJoyConnectionChangedInEditor(long device, bool connected) => OnJoyConnectionChanged(device, connected);
#endif

    [IgnoreMember]
    private static int[] ParseAxes(string text)
    {
        if (string.IsNullOrEmpty(text)) return Array.Empty<int>();
        var parts = text.Split(',');
        var axes = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++) axes[i] = int.Parse(parts[i], CultureInfo.InvariantCulture);
        return axes;
    }

    /// <summary>The controls offered for the current target (label, axes as "0,1").</summary>
    public static List<(string Label, string Axes)> ControlsFor(CalibrationTarget target)
    {
        var list = new List<(string, string)>();
        switch (target)
        {
            case CalibrationTarget.Stick:
                list.Add(("Left Stick", "0,1"));
                list.Add(("Right Stick", "2,3"));
                break;
            case CalibrationTarget.Trigger:
                list.Add(("Left Trigger", "4"));
                list.Add(("Right Trigger", "5"));
                break;
            case CalibrationTarget.Gyroscope:
                list.Add(("Gyroscope", ""));
                break;
            case CalibrationTarget.Accelerometer:
                list.Add(("Accelerometer", ""));
                break;
            case CalibrationTarget.Magnetometer:
                list.Add(("Magnetometer", ""));
                break;
            case CalibrationTarget.PenPressure:
                list.Add(("Pen pressure", ""));
                break;
            case CalibrationTarget.Touchpad:
                list.Add(("Touchpad", ""));
                break;
            default:
                for (int a = 0; a < 10; a++) list.Add(($"Axis {a}{(a <= 5 ? $" ({(JoyAxis)a})" : "")}", a.ToString(CultureInfo.InvariantCulture)));
                break;
        }
        return list;
    }

    /// <summary>Fills the control picker for the target and selects the control in use.</summary>
    private void RebuildControls(IReadOnlyList<int> axes)
    {
        _controlPicker.Clear();
        string current = string.Join(",", axes);
        int selected = 0;
        var controls = ControlsFor(_target);
        for (int i = 0; i < controls.Count; i++)
        {
            _controlPicker.AddItem(controls[i].Label);
            _controlPicker.SetItemMetadata(i, controls[i].Axes);
            if (controls[i].Axes == current) selected = i;
        }
        _controlPicker.Selected = selected;
    }

    // ------------------------------------------------------------------
    //  The views
    // ------------------------------------------------------------------

    [IgnoreMember]
    private void ConfigureView()
    {
        if (_stick == null) return;
        bool stick = _target == CalibrationTarget.Stick;
        _stick.Visible = _corrected.Visible = _correctedPanel.Visible = stick;
        _history.Visible = !stick;
        _measuredTitle.Text = stick ? "Measured input" : "Measured input and proposed correction";
        _shown = new Vector4(float.NaN, 0f, 0f, 0f);
        _preview = new CalibrationSession(_target, _device, Axes);
        RebuildControls(_preview.Axes);
        string control = _controlPicker.ItemCount > 0 ? _controlPicker.GetItemText(_controlPicker.Selected) : _target.ToString();
        _stick.Title = $"Raw input — {control}";
        foreach (var view in new[] { _stick, _corrected })
        {
            view.Analyzer.Clear();
            view.QueueRedraw();
        }
        _stick.Deadzone = 0f;
        _validator.Clear();
        // One graph: the raw reading, the corrected preview and the offset between them.
        _history.AutoRange = false;
        _history.ExpandRange = false;
        _history.Unit = string.Empty;
        if (_target is CalibrationTarget.Gyroscope or CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer)
        {
            _history.RangeMin = -3f;
            _history.RangeMax = 3f;
            _history.AutoRange = true;
            _history.SetComparison("X", "Y", "Z");
            _history.Unit = _target switch { CalibrationTarget.Gyroscope => "rad/s", CalibrationTarget.Accelerometer => "m/s²", _ => "" };
            _history.Title = _target switch
            {
                CalibrationTarget.Gyroscope => "Gyroscope (rad/s) · corrected: bias removed",
                CalibrationTarget.Accelerometer => "Accelerometer (m/s²) · corrected: offset and scale",
                _ => "Magnetometer · corrected: offset and scale",
            };
        }
        else if (_target == CalibrationTarget.Touchpad)
        {
            _history.RangeMin = 0f;
            _history.RangeMax = 1f;
            _history.SetComparison("X", "Y");
            _history.Title = "Touchpad finger (0…1) · corrected: edges reached → 0 and 1";
        }
        else if (_target == CalibrationTarget.PenPressure)
        {
            _history.RangeMin = 0f;
            _history.RangeMax = 1f;
            _history.SetComparison("Pressure");
            _history.Title = "Pen pressure";
        }
        else
        {
            // One-sided controls are graphed 0…1, growing to −1 when the raw reading rests there.
            bool oneSided = _target is CalibrationTarget.Trigger or CalibrationTarget.Pedal;
            _history.RangeMin = oneSided ? 0f : -1f;
            _history.RangeMax = 1f;
            _history.ExpandRange = oneSided;
            _history.SetComparison(_target.ToString());
            _history.Title = $"{control} (axis {string.Join("/", _preview.Axes)})";
        }
        UpdateUi();
    }

    /// <summary>Starts a calibration of <see cref="Target"/> on <see cref="Device"/>.</summary>
    [IgnoreMember]
    public void Begin()
    {
        ConfigureView();
        Validated = Saved = false;
        Session = new CalibrationSession(_target, _device, Axes) { RestSeconds = RestSeconds };
        Session.StageChanged += OnStage;
        Session.Start();
    }

    [IgnoreMember]
    private void OnStage(CalibrationStage stage)
    {
        if (stage == CalibrationStage.Done)
        {
            var result = Session.Result;
            if (_target == CalibrationTarget.Stick) _stick.Deadzone = result.SuggestedDeadzone;
            for (int i = 0; i < _history.ChannelCount; i++) _history.SetRest(i, result.Rest[i]);
            _inner = _target switch
            {
                CalibrationTarget.Gyroscope or CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer or CalibrationTarget.Touchpad => 0f,
                CalibrationTarget.PenPressure => result.ActivationPoint,
                _ => result.SuggestedDeadzone,
            };
            _outer = 1f;
            SyncDeadzoneUi();
            _corrected.Analyzer.Clear();
            if (AutoApply) Apply();
            Completed?.Invoke(result);
            this.EmitAndRelease(SignalName.CalibrationFinished, (int)result.Target, result.Device);
        }
        UpdateUi();
    }

    // ------------------------------------------------------------------
    //  Apply, revert, reset, save
    // ------------------------------------------------------------------

    /// <summary>Applies the result (writes it into <see cref="Profile"/> when set). A rejected result is not applied.</summary>
    [IgnoreMember]
    public void Apply()
    {
        var result = Result;
        if (result == null || result.Rejected) return;
        _previouslyApplied = Applied;
        Applied = result;
        if (Profile != null)
        {
            // What the profile held before, so Revert can put it back (even when nothing was applied before).
            _profileBefore = new Godot.Collections.Dictionary<int, Vector3>(Profile.AxisCalibration);
            _invertedBefore = (int[])(Profile.InvertedAxes ?? Array.Empty<int>()).Clone();
            result.ApplyTo(Profile);
        }
        UpdateUi();
    }

    private Godot.Collections.Dictionary<int, Vector3> _profileBefore;
    private int[] _invertedBefore;

    /// <summary>
    /// Goes back to the calibration applied before; <see cref="Profile"/>, when set, gets back what it held before
    /// the last <see cref="Apply"/>.
    /// </summary>
    [IgnoreMember]
    public void Revert()
    {
        Applied = _previouslyApplied;
        _previouslyApplied = null;
        if (Profile != null && _profileBefore != null)
        {
            Profile.AxisCalibration = _profileBefore;
            Profile.InvertedAxes = _invertedBefore;
            _profileBefore = null;
            _invertedBefore = null;
        }
        UpdateUi();
    }

    /// <summary>Discards the measurement and what was applied (a profile already written keeps what it has).</summary>
    [IgnoreMember]
    public void Reset()
    {
        Session = null;
        Applied = _previouslyApplied = null;
        _profileBefore = null;
        _invertedBefore = null;
        Validated = Saved = false;
        ConfigureView();
    }

    /// <summary>The result as text, with the modifiers that apply it on a binding (sensors and pens are calibrated there).</summary>
    [IgnoreMember]
    public string ResultText()
    {
        var result = Result;
        if (result == null) return string.Empty;
        var text = new System.Text.StringBuilder(result.ToString());
        if (result.Warning.Length > 0) text.Append('\n').Append(result.Warning);
        var modifiers = result.CreateModifiers();
        if (modifiers.Count > 0)
        {
            text.Append("\nOn a binding: ");
            var names = new List<string>();
            foreach (var m in modifiers)
                names.Add(m switch
                {
                    CalibrationModifier c => $"CalibrationModifier (min {c.Min}, centre {c.Center}, max {c.Max})",
                    DeadzoneModifier d => $"DeadzoneModifier (lower {d.Lower.ToString("0.###", CultureInfo.InvariantCulture)})",
                    RemapModifier r => $"RemapModifier ({r.InputMin}…{r.InputMax} → {r.OutputMin}…{r.OutputMax}{(r.Clamp ? string.Empty : ", not limited")})",
                    _ => m.GetType().Name,
                });
            text.Append(string.Join(", ", names));
        }
        return text.ToString();
    }

    [IgnoreMember]
    private void CopyResult() => DisplayServer.ClipboardSet(ResultText());

    /// <summary>Marks the result as saved (the editor calls it after writing the device profile).</summary>
    [IgnoreMember]
    public void MarkSaved()
    {
        Saved = true;
        UpdateUi();
    }

    // ------------------------------------------------------------------
    //  Correction preview and validation
    // ------------------------------------------------------------------

    /// <summary>
    /// The corrected reading: the result's calibration (centre and range per axis), then the inner and outer
    /// deadzone (radial for sticks); the gyroscope's bias removed. The raw reading when there is no result.
    /// </summary>
    [IgnoreMember]
    public Vector4 Correct(Vector4 raw)
    {
        var result = Result;
        if (result == null) return raw;
        if (result.Target == CalibrationTarget.Gyroscope) return raw - new Vector4(result.Rest.X, result.Rest.Y, result.Rest.Z, 0f);
        if (result.Target == CalibrationTarget.Touchpad)
        {
            // No finger: nothing to correct. Else the edges reached map to 0 and 1.
            if (raw.W < 0.5f || !result.RangeMeasured) return raw;
            float Remap(float v, float lo, float hi) => hi > lo ? Mathf.Clamp((v - lo) / (hi - lo), 0f, 1f) : v;
            return new Vector4(Remap(raw.X, result.Min.X, result.Max.X), Remap(raw.Y, result.Min.Y, result.Max.Y), 0f, 1f);
        }
        if (result.Target is CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer)
        {
            // Offset and scale per axis; the reading keeps its unit (m/s² stays m/s²). The very modifier a binding gets.
            if (!result.RangeMeasured) return raw;
            var corrected = result.SensorCorrection().Run(new Vector3(raw.X, raw.Y, raw.Z), new ModifierContext(ActionValueKind.Axis3D, 0, null, new ModifierMemory()));
            return new Vector4(corrected.X, corrected.Y, corrected.Z, 0f);
        }
        var v = Vector4.Zero;
        for (int i = 0; i < result.Components; i++)
        {
            var c = result.CalibrationOf(i);
            v[i] = CalibrationModifier.Map(raw[i], c.X, c.Y, c.Z);
            // One-sided controls that read downwards when pressed map to 0…−1: shown as 0…1.
            if (result.Inverted) v[i] = -v[i];
        }
        float span = Mathf.Max(0.01f, _outer - _inner);
        if (result.Target == CalibrationTarget.Stick)
        {
            var s = new Vector2(v.X, v.Y);
            float m = s.Length();
            float scaled = m <= _inner ? 0f : Mathf.Min(1f, (m - _inner) / span);
            var d = m > 0f ? s / m * scaled : Vector2.Zero;
            return new Vector4(d.X, d.Y, 0f, 0f);
        }
        float x = v.X, a = Mathf.Abs(x);
        float shaped = a <= _inner ? 0f : Mathf.Min(1f, (a - _inner) / span);
        return new Vector4(Mathf.Sign(x) * shaped, 0f, 0f, 0f);
    }

    /// <summary>Feeds one reading to the running session (what <c>_Process</c> does with the device).</summary>
    [IgnoreMember]
    public void Feed(Vector4 reading, double delta)
    {
        Session?.Update(reading, delta);
        Show(reading, delta);
        UpdateUi();
    }

    /// <summary>Adds a reading to the raw and corrected views (only when it changed, so trails show real readings).</summary>
    [IgnoreMember]
    private void Show(Vector4 reading, double delta)
    {
        _time += Math.Max(0.0, delta);
        if (reading == _shown) return;
        _shown = reading;
        ulong usec = (ulong)(_time * 1_000_000.0);
        var corrected = Correct(reading);
        if (_target == CalibrationTarget.Stick)
        {
            _stick.Analyzer.Add(new Vector2(reading.X, reading.Y), usec);
            _corrected.Analyzer.Add(new Vector2(corrected.X, corrected.Y), usec);
            _stick.QueueRedraw();
            _corrected.QueueRedraw();
        }
        else
        {
            _history.Add(reading, corrected, _time);
            _history.QueueRedraw();
        }
        if (Session?.Stage == CalibrationStage.Done) Validate(corrected, usec);
    }

    /// <summary>Checks the corrected preview: it should rest at the centre and reach the full range.</summary>
    [IgnoreMember]
    private void Validate(Vector4 corrected, ulong usec)
    {
        var result = Result;
        if (result == null || Validated) return;
        switch (result.Target)
        {
            case CalibrationTarget.Stick:
                _validator.Add(new Vector2(corrected.X, corrected.Y), usec);
                Validated = _validator.RestSamples >= 10 && _validator.Drift <= 0.02f && _validator.EdgeCoverage >= CalibrationResult.MinimumCoverage;
                break;
            case CalibrationTarget.Gyroscope:
                break;
            case CalibrationTarget.Touchpad:
                // Touching every corner, the corrected finger should reach 0 and 1 on both axes.
                if (corrected.W < 0.5f) break;
                _validatedMin = Mathf.Min(_validatedMin, corrected.X);
                _validatedMax = Mathf.Max(_validatedMax, corrected.X);
                _validMinY = Mathf.Min(_validMinY, corrected.Y);
                _validMaxY = Mathf.Max(_validMaxY, corrected.Y);
                Validated = _validatedMin <= 0.03f && _validatedMax >= 0.97f && _validMinY <= 0.03f && _validMaxY >= 0.97f;
                break;
            case CalibrationTarget.Accelerometer:
                // Wherever it lies still, the corrected reading should be gravity.
                float g = new Vector3(corrected.X, corrected.Y, corrected.Z).Length();
                if (Mathf.Abs(g - CalibrationSession.Gravity) < 0.25f) _validCount++;
                Validated = _validCount >= 30;
                break;
            case CalibrationTarget.Magnetometer:
                // Turned any way, the corrected field should keep the same strength.
                float m = new Vector3(corrected.X, corrected.Y, corrected.Z).Length();
                _validCount++;
                double d = m - _validMean;
                _validMean += d / _validCount;
                _validM2 += d * (m - _validMean);
                Validated = _validCount >= 60 && _validMean > 1e-6 && Math.Sqrt(_validM2 / (_validCount - 1)) / _validMean < 0.08;
                break;
            default:
                // Reaches 0 at rest and full travel (both ways for two-sided controls).
                _validator.Add(new Vector2(corrected.X, 0f), usec);
                bool oneSided = result.Target is CalibrationTarget.Trigger or CalibrationTarget.Pedal;
                _validatedMin = Mathf.Min(_validatedMin, corrected.X);
                _validatedMax = Mathf.Max(_validatedMax, corrected.X);
                Validated = _validator.RestSamples >= 10 && Mathf.Abs(_validator.RestMean.X) <= 0.02f && _validatedMax >= 0.98f && (oneSided || _validatedMin <= -0.98f);
                break;
        }
    }
    private float _validatedMin, _validatedMax;
    private int _validCount;
    private float _validMinY = 1f, _validMaxY;
    private double _validMean, _validM2;
    private float _penPressure;
    private bool _penSeen;

    /// <inheritdoc/>
    public override void _Input(InputEvent @event)
    {
        // Pens are not polled: keep the latest pressure. A mouse dragged with a button held reports pressure 1,
        // so a pen is recognised by its tilt, its eraser or a pressure between 0 and 1.
        if (_target != CalibrationTarget.PenPressure || @event is not InputEventMouseMotion motion) return;
        if (motion.PenInverted || motion.Tilt != Vector2.Zero || (motion.Pressure > 0f && motion.Pressure < 1f)) _penSeen = true;
        if (_penSeen) _penPressure = motion.Pressure;
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (!ReadDevice || !IsVisibleInTree() || EnsureLayout()) return;
        bool running = Session != null && Session.Stage is CalibrationStage.Rest or CalibrationStage.Range;
        var reader = running ? Session : _preview;
        if (reader == null)
        {
            // After a reload the preview (plain C# state) is gone: make it again.
            if (_stick == null) return;
            ConfigureView();
            return;
        }
        // The views follow the device all the time; the session only while it runs.
        reader.PenPressureReading = _penPressure;
        var reading = _user.IsSet ? reader.ReadUser(_user.Get()) : reader.ReadJoypad();
        if (running) Session.Update(reading, delta);
        Show(reading, delta);
        UpdateUi();
    }

    // ------------------------------------------------------------------
    //  Status, steps, results
    // ------------------------------------------------------------------

    [IgnoreMember]
    private static string TargetName(CalibrationTarget target) => target == CalibrationTarget.PenPressure ? "Pen pressure" : target.ToString();

    private string ControlName => _controlPicker != null && _controlPicker.ItemCount > 0 ? _controlPicker.GetItemText(_controlPicker.Selected) : TargetName(_target);

    // The device's short name for the header ("DualShock 4" from "DualShock 4 — PS4 Controller (#0)").
    private string DeviceName
    {
        get
        {
            if (_devicePicker == null || _devicePicker.ItemCount == 0 || _devicePicker.Selected < 0) return string.Empty;
            string label = _devicePicker.GetItemText(_devicePicker.Selected);
            int dash = label.IndexOf(" — ", StringComparison.Ordinal);
            if (dash > 0) return label[..dash];
            int hash = label.LastIndexOf(" (#", StringComparison.Ordinal);
            return hash > 0 ? label[..hash] : label;
        }
    }

    private bool CanStart => (_device >= 0 || _device == SourceKey.Handheld || _device == PenDevice) && Offers(_device, _target);

    private static bool Profileable(CalibrationResult result)
        => result != null && result.Target is not (CalibrationTarget.Gyroscope or CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer or CalibrationTarget.PenPressure or CalibrationTarget.Touchpad);

    /// <summary>Whether the range step has met its requirement (see <see cref="CalibrationSession.RequiredCoverage"/>).</summary>
    public bool RangeRequirementMet => Session?.Stage == CalibrationStage.Range && Session.Coverage >= CalibrationSession.RequiredCoverage(_target) - 1e-4f;

    /// <summary>
    /// Goes on from the current step once its requirement is met: starts the calibration, accepts the range, applies
    /// the validated result, then asks to save it (<see cref="SaveRequested"/>).
    /// </summary>
    [IgnoreMember]
    public void Continue()
    {
        var stage = Session?.Stage ?? CalibrationStage.Idle;
        switch (stage)
        {
            case CalibrationStage.Idle or CalibrationStage.Canceled:
                if (CanStart) Begin();
                break;
            case CalibrationStage.Range:
                if (RangeRequirementMet) Session.Finish();
                break;
            case CalibrationStage.Done:
                var result = Result;
                if (result == null || result.Rejected || CurrentStep < 4) break;
                if (Applied != result) Apply();
                else if (Profileable(result) && !Saved) EmitSignal(SignalName.SaveRequested);
                break;
        }
    }

    private enum HintKind { Muted, Warning, Success }

    // What Continue does now: its text, whether it can, and what the hint beside it says (and how).
    private (string Text, bool Enabled, string Hint, HintKind Kind) ContinueState()
    {
        var stage = Session?.Stage ?? CalibrationStage.Idle;
        var result = Result;
        switch (stage)
        {
            case CalibrationStage.Rest:
                return Session.RestRestarts > 0
                    ? ("Continue", false, "Moved — waiting for it to rest", HintKind.Warning)
                    : ("Continue", false, "Measuring the rest…", HintKind.Muted);
            case CalibrationStage.Range:
            {
                bool met = RangeRequirementMet;
                string missing = _target switch
                {
                    CalibrationTarget.Stick or CalibrationTarget.Touchpad or CalibrationTarget.Magnetometer => "More coverage needed",
                    CalibrationTarget.Accelerometer => "More sides needed",
                    CalibrationTarget.PenPressure => "Press harder",
                    _ => "More travel needed",
                };
                return ("Continue", met, met ? "Range covered" : missing, met ? HintKind.Success : HintKind.Warning);
            }
            case CalibrationStage.Done when result != null:
                if (result.Rejected) return ("Continue", false, "Rejected — measure again", HintKind.Warning);
                if (CurrentStep < 4) return ("Continue", false, "Validate the corrected input", HintKind.Warning);
                if (Saved) return ("Done", false, "Saved", HintKind.Success);
                if (Applied != result) return ("Apply", true, Validated ? "Validated" : "Measured", HintKind.Success);
                return Profileable(result)
                    ? ("Save…", true, "Applied", HintKind.Success)
                    : ("Done", false, "Applied — Copy lists the modifiers for a binding", HintKind.Muted);
            default:
                return ("Start", CanStart, CanStart ? string.Empty : "Nothing to calibrate on this device", HintKind.Warning);
        }
    }

    // The progress block: its caption, the big figure and the bar.
    private (string Caption, string Value, float Bar) StepProgress()
    {
        var stage = Session?.Stage ?? CalibrationStage.Idle;
        var result = Result;
        switch (stage)
        {
            case CalibrationStage.Rest:
                return ("Rest measurement", Fmt.WholePercent(Session.Progress), Session.Progress);
            case CalibrationStage.Range:
            {
                float covered = Session.Coverage, required = CalibrationSession.RequiredCoverage(_target);
                string caption = _target switch
                {
                    CalibrationTarget.Stick => "Directional coverage",
                    CalibrationTarget.Touchpad => "Edge coverage",
                    CalibrationTarget.Accelerometer => "Sides faced down",
                    CalibrationTarget.Magnetometer => "Axis coverage",
                    CalibrationTarget.PenPressure => "Pressure range",
                    _ => "Travel",
                };
                string value = _target == CalibrationTarget.Accelerometer
                    ? $"{Mathf.RoundToInt(covered * 6)} / 6 required"
                    : required < 1f ? $"{Fmt.WholePercent(covered)} / {Fmt.WholePercent(required)} required" : $"{Fmt.WholePercent(covered)} of the full range";
                return (caption, value, covered);
            }
            case CalibrationStage.Done when result != null:
                if (Saved) return ("Saved", "Written to the device profile", 1f);
                if (result.Target == CalibrationTarget.Gyroscope) return ("Bias", result.Rejected ? "Rejected — it moved" : "Measured", result.Rejected ? 0f : 1f);
                if (Validated) return ("Validation", "Passed", 1f);
                if (result.Target == CalibrationTarget.Stick)
                    return ("Validation coverage", $"{Fmt.WholePercent(_validator.EdgeCoverage)} / {Fmt.WholePercent(CalibrationResult.MinimumCoverage)} required", _validator.EdgeCoverage);
                return ("Validation", "Pending", 0f);
            case CalibrationStage.Canceled:
                return ("Progress", "Canceled", 0f);
            default:
                return ("Progress", "0%", 0f);
        }
    }

    // Which directions the rings show as covered: the session's while it measures the range (and after), else
    // where the raw reading reached its edge.
    [IgnoreMember]
    private bool MeasuredCovered(float angle)
    {
        var s = Session;
        if (s != null && _target == CalibrationTarget.Stick && s.Stage is CalibrationStage.Range or CalibrationStage.Done)
            return s.SectorCovered((int)(angle / Mathf.Tau * s.CoverageSectors));
        var a = _stick.Analyzer;
        return a.SectorRadius((int)(angle / Mathf.Tau * a.Sectors)) >= a.EdgeRadius;
    }

    // The correction's ring: what validation covered once there is a result, else the same as the measured one.
    [IgnoreMember]
    private bool CorrectedCovered(float angle)
    {
        if (Session?.Stage != CalibrationStage.Done) return MeasuredCovered(angle);
        return _validator.SectorRadius((int)(angle / Mathf.Tau * _validator.Sectors)) >= _validator.EdgeRadius;
    }

    [IgnoreMember]
    private void UpdateUi()
    {
        if (_steps == null || _continue == null) return;
        var p = P;
        var stage = Session?.Stage ?? CalibrationStage.Idle;
        var result = Result;
        int current = CurrentStep;
        bool stick = _target == CalibrationTarget.Stick;

        _heading.Text = $"{TargetName(_target)} calibration";
        string device = DeviceName;
        _subject.Text = device.Length > 0 ? $"{device} · {ControlName}" : ControlName;

        // The steps: done ones ticked, the current one highlighted, later ones muted.
        for (int i = 0; i < 5; i++)
        {
            var panel = (PanelContainer)_steps.GetChild(i);
            var mark = (Label)panel.GetChild(0).GetChild(0);
            var name = (Label)panel.GetChild(0).GetChild(1);
            bool done = i < current, now = i == current;
            mark.Text = done ? "✓" : (i + 1).ToString(CultureInfo.InvariantCulture);
            SetBox(panel, now ? _stepNow : done ? _stepDone : _stepLater);
            Paint(mark, done ? p.Success : now ? p.Accent : p.Muted);
            Paint(name, done || now ? p.Text : p.Muted);
        }

        string[] titles = { "Select the device and control", "Measure the rest", "Measure the full range", "Validate the correction", "Save" };
        _stepCaption.Text = stage == CalibrationStage.Canceled ? "CANCELED"
            : current >= 5 ? "SAVED"
            : $"STEP {current + 1} OF 5 · {titles[current].ToUpperInvariant()}";
        string instructions = stage switch
        {
            CalibrationStage.Done when result?.Target == CalibrationTarget.Gyroscope => result.Rejected ? result.Warning : "Bias measured. Apply it, then save it.",
            CalibrationStage.Done when !Validated && result?.Target == CalibrationTarget.Accelerometer => "Check the corrected preview: lay it still on any side — it should read 9.81 m/s².",
            CalibrationStage.Done when !Validated && result?.Target == CalibrationTarget.Touchpad => "Check the corrected preview: touch each corner — it should read 0 and 1 at the edges.",
            CalibrationStage.Done when !Validated && result?.Target == CalibrationTarget.Magnetometer => "Check the corrected preview: turn it slowly every way — the field's strength should stay the same.",
            CalibrationStage.Done when !Validated => result?.Target == CalibrationTarget.Stick
                ? "Check the corrected preview: let go of the stick (it should rest at the centre), then rotate it around its edge (it should reach the circle everywhere)."
                : "Check the corrected preview: let go (it should read 0), then move it through its full travel (it should reach the end).",
            CalibrationStage.Done when Saved => "Saved. Measure again to calibrate another control.",
            CalibrationStage.Done => "The corrected input rests at the centre and reaches its full range. Apply it, then save it.",
            CalibrationStage.Idle => "Pick the device and control, then press Start.",
            _ => (Session?.Instructions ?? "Pick the device and control, then press Start.")
                 + (Session != null && Session.RestRestarts > 0 && stage == CalibrationStage.Rest ? "  (moved — waiting for it to rest; movement never counts as drift)" : ""),
        };
        // "the stick" → "the left stick".
        if (stick) instructions = instructions.Replace("the stick", "the " + ControlName.ToLowerInvariant(), StringComparison.Ordinal);
        _instructions.Text = instructions;
        _warning.Text = result?.Warning ?? "";
        _warning.Visible = _warning.Text.Length > 0;

        // The plots: rings, the rest marker and captions.
        _stick.Covered ??= MeasuredCovered;
        _corrected.Covered ??= CorrectedCovered;
        var rest = result != null ? new Vector2(result.Rest.X, result.Rest.Y) : _stick.Analyzer.RestSamples >= 10 ? _stick.Analyzer.RestMean : Vector2.Zero;
        if (_stick.DeadzoneCenter != rest)
        {
            _stick.DeadzoneCenter = rest;
            _stick.QueueRedraw();
        }
        bool tracing = stage == CalibrationStage.Done;
        // The correction shows the corrected readings while validating; before that, a clean circle.
        if (_corrected.ShowTrail != tracing)
        {
            _corrected.ShowTrail = tracing;
            _corrected.QueueRedraw();
        }
        float measured = stage == CalibrationStage.Range ? Session.Coverage : result != null ? result.Coverage : _stick.Analyzer.EdgeCoverage;
        string measuredText = stick || _target == CalibrationTarget.Touchpad
            ? $"Measured · {Fmt.WholePercent(measured)} directional coverage"
            : stage == CalibrationStage.Range ? $"Measured · {Fmt.WholePercent(measured)} of the range covered" : "Measured · live reading";
        _correctedCaption.Text = result == null ? "Preview · not calibrated yet"
            : result.Rejected ? "Preview · rejected"
            : Applied == result ? (Validated ? "Preview · validated · applied" : "Preview · applied")
            : Validated ? "Preview · validated · not applied" : "Preview · not applied";
        // One graph shows both: blue measured, green corrected, the offset shaded orange.
        _measuredCaption.Text = stick ? measuredText : $"{measuredText}  ·  {_correctedCaption.Text}  ·  hover for values";

        // How far the step is.
        var (caption, value, bar) = StepProgress();
        _coverageCaption.Text = caption;
        _coverageValue.Text = value;
        _progress.Value = bar;
        UpdateChecks(stage, result);

        // The footer: the ways out of this step on the left, what is missing and Continue on the right.
        bool running = stage is CalibrationStage.Rest or CalibrationStage.Range;
        _start.Visible = stage is not (CalibrationStage.Idle or CalibrationStage.Canceled);
        _start.Text = running ? "Restart" : "Measure again";
        _back.Visible = stage == CalibrationStage.Range;
        _back.Disabled = stage != CalibrationStage.Range;
        _finish.Visible = stage == CalibrationStage.Range;
        _finish.Disabled = stage != CalibrationStage.Range;
        _cancel.Visible = running;
        _cancel.Disabled = !running;
        var (text, enabled, hint, kind) = ContinueState();
        _continue.Text = text;
        _continue.Disabled = !enabled;
        _hint.Text = hint;
        _hint.Visible = hint.Length > 0;
        Paint(_hint, kind switch { HintKind.Warning => p.Warning, HintKind.Success => p.Success, _ => p.Muted });

        // What to do with the result.
        _apply.Disabled = result == null || result.Rejected || Applied == result;
        _revert.Disabled = _previouslyApplied == null && Applied == null;
        _reset.Disabled = Session == null;
        _save.Disabled = result == null || result.Rejected || !Profileable(result);
        _copy.Disabled = result == null;
        string saveTip = result?.Target switch
        {
            CalibrationTarget.Gyroscope => "A gyroscope's bias changes with temperature and time: seed a GyroCalibrationModifier with it at run time instead of saving it.",
            CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer or CalibrationTarget.PenPressure or CalibrationTarget.Touchpad => "Device profiles calibrate joypad axes: apply this on the binding instead (Copy lists the modifiers).",
            _ => "Write the calibration into a DeviceProfile resource (new or existing)",
        };
        _save.TooltipText = Tip(saveTip);

        UpdateResults(result);
    }

    private void UpdateChecks(CalibrationStage stage, CalibrationResult result)
    {
        var checks = new List<(bool Done, string Text)>();
        bool restDone = stage is CalibrationStage.Range or CalibrationStage.Done;
        checks.Add((restDone, restDone && Session != null && result == null ? "Rest position captured" : result != null ? $"Rest position captured ({Fmt.Num(result.Rest.X, Fmt.Brief)}{(result.Axes.Length > 1 ? $", {Fmt.Num(result.Rest.Y, Fmt.Brief)}" : "")})" : "Rest position"));
        if (_target != CalibrationTarget.Gyroscope)
        {
            checks.Add((stage == CalibrationStage.Done || (stage == CalibrationStage.Range && (Session?.Progress ?? 0f) > 0.05f), "Movement detected"));
            checks.Add((result != null && result.RangeMeasured, _target switch
            {
                CalibrationTarget.Stick => $"Full 360° coverage (≥ {Fmt.WholePercent(CalibrationResult.MinimumCoverage)})",
                CalibrationTarget.Accelerometer => "All six sides faced down",
                CalibrationTarget.Magnetometer => "Every axis covered",
                CalibrationTarget.PenPressure => "Light touch and hard press",
                CalibrationTarget.Touchpad => "Every edge and corner reached",
                _ => "Full travel reached",
            }));
            checks.Add((Validated, "Corrected input validated"));
        }
        else checks.Add((result != null && !result.Rejected, "Device still during the measurement"));
        while (_checks.GetChildCount() < checks.Count)
        {
            var label = Text(string.Empty, "check");
            _checks.AddChild(label);
            Style(label);
        }
        var p = P;
        for (int i = 0; i < _checks.GetChildCount(); i++)
        {
            var label = (Label)_checks.GetChild(i);
            label.Visible = i < checks.Count;
            if (i >= checks.Count) continue;
            label.Text = (checks[i].Done ? "✓ " : "○ ") + checks[i].Text;
            Paint(label, checks[i].Done ? p.Success : p.Muted);
        }
    }

    // The outer endpoint the raw stick reached: the mean radius over the directions it reached its edge in.
    private static string Endpoint(StickAnalyzer a)
    {
        float sum = 0f;
        int n = 0;
        for (int s = 0; s < a.Sectors; s++)
        {
            float r = a.SectorRadius(s);
            if (r < a.EdgeRadius) continue;
            sum += r;
            n++;
        }
        return n == 0 ? "—" : Fmt.Num(sum / n, Fmt.Fixed2);
    }

    private readonly record struct Row(string Metric, string Measured, string Proposed, string Tip = null);

    private void UpdateResults(CalibrationResult result)
    {
        string state = result == null ? "" : result.Rejected ? " · rejected" : !result.RangeMeasured ? " · incomplete" : Saved ? " · saved" : Applied == result ? " · applied" : Validated ? " · validated" : " · provisional";
        _tableTitle.Text = ("Results" + state).ToUpperInvariant();

        var rows = new List<Row>();
        void Add(string metric, string measured, string proposed, string tip = null) => rows.Add(new Row(metric, measured, proposed, tip));
        var raw = _stick.Analyzer;
        bool stick = _target == CalibrationTarget.Stick;
        static string Circularity(StickAnalyzer a) => a.EdgeCoverage >= CalibrationResult.MinimumCoverage && a.CircularityError >= 0f ? Fmt.Percent(a.CircularityError, Fmt.Brief2) : "Incomplete";
        const string NoiseTip = "How much the reading jitters at rest; the inner deadzone hides it.";
        const string ResolutionTip = "The smallest step between readings, as bits.";
        if (result == null)
        {
            if (stick)
            {
                bool rested = raw.RestSamples >= 10;
                Add("Center offset (drift)", rested ? $"{Fmt.Num(raw.Drift, Fmt.Fixed3)} · ({Fmt.Num(raw.RestMean.X, Fmt.Fixed3)}, {Fmt.Num(raw.RestMean.Y, Fmt.Fixed3)})" : "—", rested ? "0.000" : "step 2",
                    "How far from the centre the stick rests, and where (its rest position); the calibration moves it to the centre.");
                Add("Noise", rested ? "±" + Fmt.Num(raw.Noise, Fmt.Fixed3) : "—", "—", NoiseTip);
                Add("Inner deadzone", "0.00", "after range", "Raw input has none; one is suggested from the drift and noise.");
                Add("Outer endpoint", Endpoint(raw), "after range", "How far the stick reaches at its edge (the mean over the directions it reached).");
                Add("Circularity", Circularity(raw), "Pending", "How far the edge is from a circle, once it was reached in 95% of the directions.");
                Add("Range", "—", "step 3");
                Add("Resolution", raw.ResolutionBits > 0 ? $"≈ {raw.ResolutionBits} bits" : "move slowly", "estimated", ResolutionTip);
            }
            else
            {
                Add("Rest", "—", "step 2");
                Add("Range", "—", "step 3");
            }
        }
        else if (result.Target is CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer)
        {
            var o = result.SensorOffset;
            var k = result.SensorScale;
            string[] axisNames = { "X", "Y", "Z" };
            for (int i = 0; i < 3; i++)
                Add($"Axis {axisNames[i]}", $"{Fmt.Num(result.Min[i], Fmt.Brief)} … {Fmt.Num(result.Max[i], Fmt.Brief)}", result.RangeMeasured ? $"offset {Fmt.Num(-o[i], Fmt.Brief)}, ×{Fmt.Num(k[i], Fmt.Brief)}" : "incomplete");
            Add("At rest", Fmt.Num(result.RestMagnitude, Fmt.Brief) + (result.Target == CalibrationTarget.Accelerometer ? " m/s²" : ""), result.Target == CalibrationTarget.Accelerometer ? "9.81 m/s²" : "same everywhere");
            if (result.Target == CalibrationTarget.Accelerometer) Add("Down axis", "XYZ"[Math.Max(0, result.DownAxis)].ToString(), "orientation");
            Add("Coverage", Fmt.WholePercent(result.Coverage), result.RangeMeasured ? "enough" : "turn it more");
            Add("Noise", Fmt.Num(result.MaxNoise, Fmt.Brief), "at rest");
        }
        else if (result.Target == CalibrationTarget.Touchpad)
        {
            Add("Edges X", result.RangeMeasured ? $"{Fmt.Num(result.Min.X, Fmt.Brief)} … {Fmt.Num(result.Max.X, Fmt.Brief)}" : "—", "map to 0 … 1");
            Add("Edges Y", result.RangeMeasured ? $"{Fmt.Num(result.Min.Y, Fmt.Brief)} … {Fmt.Num(result.Max.Y, Fmt.Brief)}" : "—", "map to 0 … 1");
            if (result.RangeMeasured)
                Add("Dead border", $"{Fmt.Percent(result.Min.X, Fmt.Brief2)} / {Fmt.Percent(1f - result.Max.X, Fmt.Brief2)} / {Fmt.Percent(result.Min.Y, Fmt.Brief2)} / {Fmt.Percent(1f - result.Max.Y, Fmt.Brief2)}", "left / right / top / bottom");
            Add("Coverage", Fmt.WholePercent(result.Coverage), result.RangeMeasured ? "enough" : "needs 90%");
            Add("Orientation", "(0, 0) is top-left", Validated ? "checked" : "touch the corners");
        }
        else if (result.Target == CalibrationTarget.PenPressure)
        {
            Add("Lightest touch", result.LightestPress > 0f ? Fmt.Num(result.LightestPress, Fmt.Brief) : "—", $"activation {Fmt.Percent(result.ActivationPoint, Fmt.Brief2)}");
            Add("Hardest press", Fmt.Num(result.Max.X, Fmt.Brief), "scale to 1");
            Add("Hover", Fmt.Num(result.Rest.X, Fmt.Brief), "reads 0");
            Add("Deadzone", "", $"{Fmt.Percent(_inner, Fmt.Brief2)} – {Fmt.Percent(_outer, Fmt.Brief2)}");
        }
        else if (result.Target == CalibrationTarget.Gyroscope)
        {
            Add("Bias X", Fmt.Num(result.Rest.X, Fmt.Brief) + " rad/s", "subtract");
            Add("Bias Y", Fmt.Num(result.Rest.Y, Fmt.Brief) + " rad/s", "subtract");
            Add("Bias Z", Fmt.Num(result.Rest.Z, Fmt.Brief) + " rad/s", "subtract");
            Add("Noise", Fmt.Num(result.MaxNoise, Fmt.Brief) + " rad/s", result.Rejected ? "rejected: moved" : $"still threshold {Fmt.Num(Mathf.Max(0.01f, result.MaxNoise * 4f), Fmt.Brief)}");
            if (result.EngineCalibrates)
                Add("Godot", $"offset ({Fmt.Num(result.EngineGyroOffset.X, Fmt.Brief)}, {Fmt.Num(result.EngineGyroOffset.Y, Fmt.Brief)}, {Fmt.Num(result.EngineGyroOffset.Z, Fmt.Brief)})", "calibrates it already");
        }
        else
        {
            // Joypad axes: sticks, triggers, wheels, pedals.
            bool twoAxes = result.Axes.Length > 1;
            bool drifts = result.Target is CalibrationTarget.Stick or CalibrationTarget.Wheel or CalibrationTarget.Axis;
            string restText = twoAxes ? $"({Fmt.Num(result.Rest.X, Fmt.Fixed3)}, {Fmt.Num(result.Rest.Y, Fmt.Fixed3)})" : Fmt.Num(result.Rest.X, Fmt.Fixed3);
            float offset = twoAxes ? new Vector2(result.Rest.X, result.Rest.Y).Length() : Mathf.Abs(result.Rest.X);
            if (drifts)
                Add("Center offset (drift)", $"{Fmt.Num(offset, Fmt.Fixed3)} · {restText}", "0.000",
                    $"Drift {Fmt.Percent(result.Drift, Fmt.Brief2)}: how far from the centre it rests, and where (its rest position); the calibration moves it to the centre.");
            else Add("Rest offset", restText, "0.000", "Where it rests when let go; the calibration maps it to 0.");
            Add("Noise", "±" + Fmt.Num(result.MaxNoise, Fmt.Fixed3), "—", NoiseTip);
            string[] axis = { "X", "Y", "Z", "W" };
            for (int i = 0; i < result.Axes.Length && i < 2; i++)
                Add(twoAxes ? $"Range {axis[i]}" : "Range", $"{Fmt.Num(result.Min[i], Fmt.Brief)} … {Fmt.Num(result.Max[i], Fmt.Brief)}", result.RangeMeasured ? "scale to ±1" : "nominal (incomplete)");
            Add("Inner deadzone", "0.00", Fmt.Num(_inner, Fmt.Fixed2), $"Raw input has none; {Fmt.Num(result.SuggestedDeadzone, Fmt.Fixed2)} is suggested from the drift and noise (the Inner slider previews it).");
            Add("Outer endpoint", stick ? Endpoint(raw) : "1.00", Fmt.Num(_outer, Fmt.Fixed2), "How far it reaches at its end; readings past the proposed endpoint read full (the Outer slider previews it).");
            if (stick)
            {
                string proposed = Validated ? "validated" : _validator.EdgeCoverage >= CalibrationResult.MinimumCoverage ? Circularity(_validator) : "Pending";
                Add("Circularity", Circularity(raw), proposed, "How far the edge is from a circle; the proposed figure is measured on the corrected preview while validating.");
                Add("Coverage", Fmt.WholePercent(result.Coverage), result.RangeMeasured ? "enough" : $"needs {Fmt.WholePercent(CalibrationResult.MinimumCoverage)}");
                Add("Resolution", raw.ResolutionBits > 0 ? $"≈ {raw.ResolutionBits} bits" : "—", "estimated", ResolutionTip);
            }
            if (result.Inverted) Add("Direction", "reads down when pressed", "inverted");
            if (result.Target is CalibrationTarget.Trigger or CalibrationTarget.Pedal)
            {
                Add("Activation", "", $"at {Fmt.Percent(result.ActivationPoint, Fmt.Brief2)} of the travel");
                Add("Release", "", $"{Fmt.Percent(result.ReleaseHysteresis, Fmt.Brief2)} below it");
                if (result.Target == CalibrationTarget.Pedal) Add("Saturation", $"raw end {Fmt.Num(result.Inverted ? result.Min.X : result.Max.X, Fmt.Brief)}", "maps to full");
            }
            if (result.Target == CalibrationTarget.Wheel)
                Add("Asymmetry", Fmt.Num(result.Asymmetry, Fmt.Brief), Mathf.Abs(result.Asymmetry - 1f) < 0.05f ? "symmetric" : "each side scaled");
        }
        SetTable(rows);
    }

    [IgnoreMember]
    private PanelContainer TableRow(bool header)
    {
        var row = As(new PanelContainer { MouseFilter = MouseFilterEnum.Pass }, "row");
        var cells = Gap(new HBoxContainer(), 10);
        float[] ratios = { 1.3f, 1.1f, 1f };
        string[] heads = { "Metric", "Measured", "Proposed" };
        for (int i = 0; i < 3; i++)
            cells.AddChild(As(new Label
            {
                Text = header ? heads[i] : string.Empty,
                ClipText = true,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsStretchRatio = ratios[i],
                MouseFilter = MouseFilterEnum.Pass,
            }, header ? "row_head" : "cell"));
        row.AddChild(cells);
        DiagnosticsUi.StyleTree(row, Style);
        return row;
    }

    private void SetTable(List<Row> rows)
    {
        if (_table.GetChildCount() == 0) _table.AddChild(TableRow(header: true));
        while (_table.GetChildCount() < rows.Count + 1) _table.AddChild(TableRow(header: false));
        for (int i = 1; i < _table.GetChildCount(); i++)
        {
            var row = (PanelContainer)_table.GetChild(i);
            row.Visible = i <= rows.Count;
            if (i > rows.Count) continue;
            var r = rows[i - 1];
            var cells = row.GetChild(0);
            string tip = r.Tip == null ? null : Tip(r.Tip);
            for (int c = 0; c < 3; c++)
            {
                var label = (Label)cells.GetChild(c);
                label.Text = c switch { 0 => r.Metric, 1 => r.Measured, _ => r.Proposed };
                label.TooltipText = tip ?? label.Text;
            }
        }
    }
}
