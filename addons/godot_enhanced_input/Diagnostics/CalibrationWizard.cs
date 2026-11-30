using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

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
/// It reads the device from <see cref="Player"/>'s raw input when set (a player's device profile is then already
/// applied — calibrate against raw input to avoid correcting twice), else from Godot's <c>Input</c>.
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

    /// <summary>When set, the device is read from this player's raw input instead of Godot's <c>Input</c>.</summary>
    public InputPlayer Player { get; set; }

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
    private Label _stepTitle, _instructions, _coverageLabel, _resultsTitle, _warning;
    private ProgressBar _progress;
    private VBoxContainer _checks;
    private Button _start, _finish, _cancel, _back, _apply, _revert, _reset, _save, _copy;
    private StickVisualizer _stick, _corrected;
    private AxisHistoryPlot _history, _correctedHistory;
    private HBoxContainer _plots;
    private GridContainer _table;
    private HSlider _innerSlider, _outerSlider;
    private Label _innerValue, _outerValue;
    private CalibrationSession _preview;
    private CalibrationResult _previouslyApplied;
    private readonly StickAnalyzer _validator = new();
    private double _time;
    private Vector4 _shown = new(float.NaN, 0f, 0f, 0f);
    private bool _syncing;

    /// <summary>The raw reading's stick plot (shown for sticks).</summary>
    public StickVisualizer StickView => _stick;

    /// <summary>The corrected preview's stick plot (shown for sticks).</summary>
    public StickVisualizer CorrectedStickView => _corrected;

    /// <summary>The raw reading's graph (shown for triggers, pedals, wheels, axes and gyroscopes).</summary>
    public AxisHistoryPlot HistoryView => _history;

    /// <summary>The corrected preview's graph.</summary>
    public AxisHistoryPlot CorrectedHistoryView => _correctedHistory;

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
        ConfigureView();
    }

    // ------------------------------------------------------------------
    //  Building
    // ------------------------------------------------------------------

    private static PanelContainer Panel(Control content, float alpha = 0.05f)
    {
        var panel = new PanelContainer();
        var style = new StyleBoxFlat { BgColor = new Color(1, 1, 1, alpha), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 };
        style.SetContentMarginAll(6);
        panel.AddThemeStyleboxOverride("panel", style);
        panel.AddChild(content);
        return panel;
    }

    private void Build()
    {
        var box = new VBoxContainer();
        AddChild(box);

        // Select: device, what, which control.
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = "Device" });
        _devicePicker = new OptionButton { TooltipText = "The device to calibrate (devices with nothing to calibrate are greyed out; hover them for why)", CustomMinimumSize = new Vector2(240, 0) };
        _devicePicker.ItemSelected += OnDevicePicked;
        row.AddChild(_devicePicker);
        row.AddChild(new Label { Text = "Calibrate" });
        _targetPicker = new OptionButton();
        foreach (CalibrationTarget t in Enum.GetValues(typeof(CalibrationTarget))) _targetPicker.AddItem(t.ToString(), (int)t);
        _targetPicker.Selected = (int)_target;
        _targetPicker.ItemSelected += i =>
        {
            _target = (CalibrationTarget)(int)i;
            Axes = Array.Empty<int>();   // the target's default control
            ConfigureView();
        };
        row.AddChild(_targetPicker);
        row.AddChild(new Label { Text = "Control" });
        _controlPicker = new OptionButton { TooltipText = "Which stick, trigger or axis (wheels and pedals often use axes past the standard six)" };
        _controlPicker.ItemSelected += i =>
        {
            Axes = ParseAxes(_controlPicker.GetItemMetadata((int)i).AsString());
            ConfigureView();
        };
        row.AddChild(_controlPicker);
        box.AddChild(row);
        RefreshDevices();

        // The steps.
        _steps = new HBoxContainer();
        string[,] steps = { { "Select", "device and control" }, { "Rest", "measure the neutral position" }, { "Range", "measure the full travel" }, { "Validate", "check the corrected input" }, { "Save", "apply to a device profile" } };
        for (int i = 0; i < 5; i++)
        {
            var step = new HBoxContainer();
            step.AddChild(new Label { Text = (i + 1).ToString(CultureInfo.InvariantCulture), CustomMinimumSize = new Vector2(22, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            var text = new VBoxContainer();
            text.AddThemeConstantOverride("separation", 0);
            text.AddChild(new Label { Text = steps[i, 0] });
            text.AddChild(new Label { Text = steps[i, 1], Modulate = new Color(1, 1, 1, 0.55f) });
            step.AddChild(text);
            var panel = Panel(step);
            panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _steps.AddChild(panel);
        }
        box.AddChild(_steps);

        // Instructions | raw and corrected | results.
        var main = new HSplitContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        var left = new VBoxContainer { CustomMinimumSize = new Vector2(250, 0) };
        _stepTitle = new Label { Text = "Step 1: Select" };
        _stepTitle.AddThemeFontSizeOverride("font_size", 16);
        left.AddChild(_stepTitle);
        _instructions = new Label { Text = "Press Start to calibrate.", AutowrapMode = TextServer.AutowrapMode.WordSmart };
        left.AddChild(_instructions);
        var coverageRow = new HBoxContainer();
        coverageRow.AddChild(new Label { Text = "Progress", SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _coverageLabel = new Label { Text = "0%" };
        coverageRow.AddChild(_coverageLabel);
        left.AddChild(coverageRow);
        _progress = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.01, ShowPercentage = false, CustomMinimumSize = new Vector2(200, 10) };
        left.AddChild(_progress);
        _checks = new VBoxContainer();
        left.AddChild(_checks);
        var buttons = new HFlowContainer();
        _back = new Button { Text = "Back", Disabled = true, TooltipText = "Measure the rest again" };
        _back.Pressed += () => { if (Session != null && Session.Stage == CalibrationStage.Range) Begin(); };
        buttons.AddChild(_back);
        _start = new Button { Text = "Start" };
        _start.Pressed += Begin;
        buttons.AddChild(_start);
        _finish = new Button { Text = "Done moving", Disabled = true, TooltipText = "Accept the range measured so far (pedals and wheels that never reach the nominal ends)" };
        _finish.Pressed += () => Session?.Finish();
        buttons.AddChild(_finish);
        _cancel = new Button { Text = "Cancel", Disabled = true };
        _cancel.Pressed += () => Session?.Cancel();
        buttons.AddChild(_cancel);
        left.AddChild(buttons);
        main.AddChild(left);

        // The plots take the room; the results keep a readable width.
        var center = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _plots = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _stick = new StickVisualizer { Title = "Raw input", ShowRate = false, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(240, 300) };
        _corrected = new StickVisualizer { Title = "Corrected (preview)", ShowRate = false, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(240, 300), TrailColor = new Color(0.3f, 0.85f, 0.45f), CircleColor = new Color(0.3f, 0.85f, 0.45f) };
        _plots.AddChild(_stick);
        _plots.AddChild(_corrected);
        var graphs = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _history = new AxisHistoryPlot { Title = "Raw input", ShowStats = false, CustomMinimumSize = new Vector2(300, 150), SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        _correctedHistory = new AxisHistoryPlot { Title = "Corrected (preview)", ShowStats = false, CustomMinimumSize = new Vector2(300, 150), SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        graphs.AddChild(_history);
        graphs.AddChild(_correctedHistory);
        _plots.AddChild(graphs);
        center.AddChild(_plots);

        var right = new VBoxContainer { CustomMinimumSize = new Vector2(320, 0) };
        _resultsTitle = new Label { Text = "Results" };
        _resultsTitle.AddThemeFontSizeOverride("font_size", 16);
        right.AddChild(_resultsTitle);
        _warning = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, Visible = false };
        _warning.AddThemeColorOverride("font_color", new Color(1f, 0.75f, 0.3f));
        right.AddChild(_warning);
        _table = new GridContainer { Columns = 3 };
        right.AddChild(_table);
        right.AddChild(new HSeparator());
        right.AddChild(new Label { Text = "Deadzone (preview)" });
        (_innerSlider, _innerValue) = DeadzoneRow(right, "Inner", 0f, 0.5f, v => InnerDeadzone = v);
        (_outerSlider, _outerValue) = DeadzoneRow(right, "Outer", 0.5f, 1f, v => OuterDeadzone = v);
        var actions = new HFlowContainer();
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
        right.AddChild(actions);
        center.AddChild(right);
        main.AddChild(center);
        box.AddChild(main);
    }

    private (HSlider, Label) DeadzoneRow(Container parent, string name, float initial, float max, Action<float> changed)
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = name, CustomMinimumSize = new Vector2(48, 0) });
        var slider = new HSlider { MinValue = 0, MaxValue = 1, Step = 0.01, Value = name == "Outer" ? 1.0 : initial, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        var value = new Label { Text = slider.Value.ToString("0.00", CultureInfo.InvariantCulture), CustomMinimumSize = new Vector2(40, 0), HorizontalAlignment = HorizontalAlignment.Right };
        slider.ValueChanged += v => { if (!_syncing) changed((float)v); };
        row.AddChild(slider);
        row.AddChild(value);
        parent.AddChild(row);
        return (slider, value);
    }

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
            _devicePicker.SetItemTooltip(i, unavailable.Length > 0 ? unavailable : "Calibrate this device");
        }
        SelectDevice();
    }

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

    private void OnDevicePicked(long index)
    {
        int device = _devicePicker.GetItemMetadata((int)index).AsInt32();
        if (_devicePicker.IsItemDisabled((int)index)) return;
        _device = device;
        UpdateTargets();
        ConfigureView();
    }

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
        Input.Singleton.JoyConnectionChanged += OnJoyConnectionChanged;
        RefreshDevices();
    }

    /// <inheritdoc/>
    public override void _ExitTree() => Input.Singleton.JoyConnectionChanged -= OnJoyConnectionChanged;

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

    private void ConfigureView()
    {
        if (_stick == null) return;
        bool stick = _target == CalibrationTarget.Stick;
        _stick.Visible = _corrected.Visible = stick;
        _history.Visible = _correctedHistory.Visible = !stick;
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
        if (_target is CalibrationTarget.Gyroscope or CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer)
        {
            foreach (var plot in new[] { _history, _correctedHistory })
            {
                plot.RangeMin = -3f;
                plot.RangeMax = 3f;
                plot.AutoRange = true;
                plot.SetChannels("X", "Y", "Z");
            }
            _history.Title = _target switch
            {
                CalibrationTarget.Gyroscope => "Raw gyroscope (rad/s)",
                CalibrationTarget.Accelerometer => "Raw accelerometer (m/s²)",
                _ => "Raw magnetometer",
            };
            _correctedHistory.Title = _target == CalibrationTarget.Gyroscope ? "Corrected (bias removed)" : "Corrected (offset and scale)";
        }
        else if (_target == CalibrationTarget.Touchpad)
        {
            foreach (var plot in new[] { _history, _correctedHistory })
            {
                plot.AutoRange = false;
                plot.RangeMin = 0f;
                plot.RangeMax = 1f;
                plot.SetChannels("X", "Y");
            }
            _history.Title = "Raw touchpad finger (0…1)";
            _correctedHistory.Title = "Corrected (edges reached → 0 and 1)";
        }
        else if (_target == CalibrationTarget.PenPressure)
        {
            foreach (var plot in new[] { _history, _correctedHistory })
            {
                plot.AutoRange = false;
                plot.RangeMin = 0f;
                plot.RangeMax = 1f;
                plot.SetChannels("Pressure");
            }
            _history.Title = "Raw pen pressure";
            _correctedHistory.Title = "Corrected (preview)";
        }
        else
        {
            bool oneSided = _target is CalibrationTarget.Trigger or CalibrationTarget.Pedal;
            foreach (var plot in new[] { _history, _correctedHistory })
            {
                plot.AutoRange = false;
                plot.RangeMin = -1f;
                plot.RangeMax = 1f;
                plot.SetChannels(_target.ToString());
            }
            _correctedHistory.RangeMin = oneSided ? 0f : -1f;
            _history.Title = $"Raw input — {control} (axis {string.Join("/", _preview.Axes)})";
            _correctedHistory.Title = "Corrected (preview)";
        }
        UpdateUi();
    }

    /// <summary>Starts a calibration of <see cref="Target"/> on <see cref="Device"/>.</summary>
    public void Begin()
    {
        ConfigureView();
        Validated = Saved = false;
        Session = new CalibrationSession(_target, _device, Axes) { RestSeconds = RestSeconds };
        Session.StageChanged += OnStage;
        Session.Start();
    }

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
            EmitSignal(SignalName.CalibrationFinished, (int)result.Target, result.Device);
        }
        UpdateUi();
    }

    // ------------------------------------------------------------------
    //  Apply, revert, reset, save
    // ------------------------------------------------------------------

    /// <summary>Applies the result (writes it into <see cref="Profile"/> when set). A rejected result is not applied.</summary>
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
                    _ => m.GetType().Name,
                });
            text.Append(string.Join(", ", names));
        }
        return text.ToString();
    }

    private void CopyResult() => DisplayServer.ClipboardSet(ResultText());

    /// <summary>Marks the result as saved (the editor calls it after writing the device profile).</summary>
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
            // Offset and scale per axis; the reading keeps its unit (m/s² stays m/s²).
            if (!result.RangeMeasured) return raw;
            var o = result.SensorOffset;
            var k = result.SensorScale;
            return new Vector4((raw.X - o.X) * k.X, (raw.Y - o.Y) * k.Y, (raw.Z - o.Z) * k.Z, 0f);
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
    public void Feed(Vector4 reading, double delta)
    {
        Session?.Update(reading, delta);
        Show(reading, delta);
        UpdateUi();
    }

    /// <summary>Adds a reading to the raw and corrected views (only when it changed, so trails show real readings).</summary>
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
            _history.Add(reading, _time);
            _correctedHistory.Add(corrected, _time);
            _history.QueueRedraw();
            _correctedHistory.QueueRedraw();
        }
        if (Session?.Stage == CalibrationStage.Done) Validate(corrected, usec);
    }

    /// <summary>Checks the corrected preview: it should rest at the centre and reach the full range.</summary>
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
        if (!ReadDevice || !IsVisibleInTree()) return;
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
        var reading = Player != null ? reader.ReadPlayer(Player) : reader.ReadJoypad();
        if (running) Session.Update(reading, delta);
        Show(reading, delta);
        UpdateUi();
    }

    // ------------------------------------------------------------------
    //  Status, steps, results
    // ------------------------------------------------------------------

    private static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    private static string Pct(float v) => (v * 100f).ToString("0.##", CultureInfo.InvariantCulture) + "%";

    private void UpdateUi()
    {
        if (_steps == null) return;
        var stage = Session?.Stage ?? CalibrationStage.Idle;
        int current = CurrentStep;
        string[] titles = { "Step 1: Select", "Step 2: Measure the rest", "Step 3: Measure the full range", "Step 4: Validate", "Step 5: Save", "Saved" };
        _stepTitle.Text = stage == CalibrationStage.Canceled ? "Canceled" : titles[Math.Min(current, 5)];
        for (int i = 0; i < 5; i++)
        {
            var panel = (PanelContainer)_steps.GetChild(i);
            var number = (Label)panel.GetChild(0).GetChild(0);
            bool done = i < current, now = i == current;
            number.Text = done ? "✓" : (i + 1).ToString(CultureInfo.InvariantCulture);
            panel.Modulate = now ? new Color(0.75f, 0.88f, 1f) : done ? new Color(0.8f, 1f, 0.82f) : new Color(1, 1, 1, 0.6f);
        }

        bool running = stage is CalibrationStage.Rest or CalibrationStage.Range;
        _instructions.Text = stage switch
        {
            CalibrationStage.Done when Result?.Target == CalibrationTarget.Gyroscope => Result.Rejected ? Result.Warning : "Bias measured. Apply it, then save it.",
            CalibrationStage.Done when !Validated && Result?.Target == CalibrationTarget.Accelerometer => "Check the corrected preview: lay it still on any side — it should read 9.81 m/s².",
            CalibrationStage.Done when !Validated && Result?.Target == CalibrationTarget.Touchpad => "Check the corrected preview: touch each corner — it should read 0 and 1 at the edges.",
            CalibrationStage.Done when !Validated && Result?.Target == CalibrationTarget.Magnetometer => "Check the corrected preview: turn it slowly every way — the field's strength should stay the same.",
            CalibrationStage.Done when !Validated => Result?.Target == CalibrationTarget.Stick
                ? "Check the corrected preview: let go of the stick (it should rest at the centre), then rotate it around its edge (it should reach the circle everywhere)."
                : "Check the corrected preview: let go (it should read 0), then move it through its full travel (it should reach the end).",
            CalibrationStage.Done => "The corrected input rests at the centre and reaches its full range. Apply it, then save it.",
            _ => (Session?.Instructions ?? "Pick the device and control, then press Start.")
                 + (Session != null && Session.RestRestarts > 0 && stage == CalibrationStage.Rest ? "  (moved — waiting for it to rest; movement never counts as drift)" : ""),
        };
        float progress = Session?.Progress ?? 0f;
        _progress.Value = progress;
        _coverageLabel.Text = (stage == CalibrationStage.Range && _target == CalibrationTarget.Stick ? "Directional coverage " : "") + progress.ToString("P0", CultureInfo.InvariantCulture);

        // Checklist.
        var checks = new List<(bool Done, string Text)>();
        var result = Result;
        bool restDone = stage is CalibrationStage.Range or CalibrationStage.Done;
        checks.Add((restDone, restDone && Session != null && result == null ? "Rest position captured" : result != null ? $"Rest position captured ({F(result.Rest.X)}{(result.Axes.Length > 1 ? $", {F(result.Rest.Y)}" : "")})" : "Rest position"));
        if (_target != CalibrationTarget.Gyroscope)
        {
            checks.Add((stage == CalibrationStage.Done || (stage == CalibrationStage.Range && progress > 0.05f), "Movement detected"));
            checks.Add((result != null && result.RangeMeasured, _target switch
            {
                CalibrationTarget.Stick => $"Full 360° coverage (≥ {CalibrationResult.MinimumCoverage:P0})",
                CalibrationTarget.Accelerometer => "All six sides faced down",
                CalibrationTarget.Magnetometer => "Every axis covered",
                CalibrationTarget.PenPressure => "Light touch and hard press",
                CalibrationTarget.Touchpad => "Every edge and corner reached",
                _ => "Full travel reached",
            }));
            checks.Add((Validated, "Corrected input validated"));
        }
        else checks.Add((result != null && !result.Rejected, "Device still during the measurement"));
        while (_checks.GetChildCount() < checks.Count) _checks.AddChild(new Label());
        for (int i = 0; i < _checks.GetChildCount(); i++)
        {
            var label = (Label)_checks.GetChild(i);
            label.Visible = i < checks.Count;
            if (i >= checks.Count) continue;
            label.Text = (checks[i].Done ? "✓ " : "○ ") + checks[i].Text;
            label.Modulate = checks[i].Done ? new Color(0.6f, 1f, 0.65f) : new Color(1, 1, 1, 0.7f);
        }

        _back.Disabled = stage != CalibrationStage.Range;
        _finish.Disabled = stage != CalibrationStage.Range;
        _cancel.Disabled = !running;
        _start.Text = running ? "Restart" : stage == CalibrationStage.Done ? "Measure again" : "Start";
        _apply.Disabled = result == null || result.Rejected || Applied == result;
        _revert.Disabled = _previouslyApplied == null && Applied == null;
        _reset.Disabled = Session == null;
        bool profileable = result != null && result.Target is not (CalibrationTarget.Gyroscope or CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer or CalibrationTarget.PenPressure or CalibrationTarget.Touchpad);
        _save.Disabled = result == null || result.Rejected || !profileable;
        _copy.Disabled = result == null;
        _save.TooltipText = result?.Target switch
        {
            CalibrationTarget.Gyroscope => "A gyroscope's bias changes with temperature and time: seed a GyroCalibrationModifier with it at run time instead of saving it.",
            CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer or CalibrationTarget.PenPressure or CalibrationTarget.Touchpad => "Device profiles calibrate joypad axes: apply this on the binding instead (Copy lists the modifiers).",
            _ => "Write the calibration into a DeviceProfile resource (new or existing)",
        };

        UpdateResults(result);
    }

    private void UpdateResults(CalibrationResult result)
    {
        string correctedTitle = result == null ? "Corrected (preview — not calibrated yet)" : "Corrected (preview)";
        if (_corrected.Title != correctedTitle) { _corrected.Title = correctedTitle; _corrected.QueueRedraw(); }
        string state = result == null ? "" : result.Rejected ? "  (rejected)" : !result.RangeMeasured ? "  (incomplete)" : Saved ? "  (saved)" : Applied == result ? "  (applied)" : Validated ? "  (validated)" : "  (provisional)";
        _resultsTitle.Text = "Results" + state;
        _warning.Text = result?.Warning ?? "";
        _warning.Visible = _warning.Text.Length > 0;

        var rows = new List<(string Metric, string Measured, string Proposed)>();
        var raw = _stick.Analyzer;
        if (result == null)
        {
            rows.Add(("Rest", "—", "step 2"));
            rows.Add(("Range", "—", "step 3"));
            if (_target == CalibrationTarget.Stick)
            {
                rows.Add(("Circularity", raw.EdgeCoverage >= CalibrationResult.MinimumCoverage && raw.CircularityError >= 0f ? Pct(raw.CircularityError) : $"needs coverage ({raw.EdgeCoverage:P0})", "validate after"));
                rows.Add(("Resolution", raw.ResolutionBits > 0 ? $"≈ {raw.ResolutionBits} bits" : "move slowly", "estimated"));
            }
        }
        else if (result.Target is CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer)
        {
            var o = result.SensorOffset;
            var k = result.SensorScale;
            string[] axisNames = { "X", "Y", "Z" };
            for (int i = 0; i < 3; i++)
                rows.Add(($"Axis {axisNames[i]}", $"{F(result.Min[i])} … {F(result.Max[i])}", result.RangeMeasured ? $"offset {F(-o[i])}, ×{F(k[i])}" : "incomplete"));
            rows.Add(("At rest", F(result.RestMagnitude) + (result.Target == CalibrationTarget.Accelerometer ? " m/s²" : ""), result.Target == CalibrationTarget.Accelerometer ? "9.81 m/s²" : "same everywhere"));
            if (result.Target == CalibrationTarget.Accelerometer) rows.Add(("Down axis", "XYZ"[Math.Max(0, result.DownAxis)].ToString(), "orientation"));
            rows.Add(("Coverage", result.Coverage.ToString("P0", CultureInfo.InvariantCulture), result.RangeMeasured ? "enough" : "turn it more"));
            rows.Add(("Noise", F(result.MaxNoise), "at rest"));
        }
        else if (result.Target == CalibrationTarget.Touchpad)
        {
            rows.Add(("Edges X", result.RangeMeasured ? $"{F(result.Min.X)} … {F(result.Max.X)}" : "—", "map to 0 … 1"));
            rows.Add(("Edges Y", result.RangeMeasured ? $"{F(result.Min.Y)} … {F(result.Max.Y)}" : "—", "map to 0 … 1"));
            if (result.RangeMeasured)
                rows.Add(("Dead border", $"{Pct(result.Min.X)} / {Pct(1f - result.Max.X)} / {Pct(result.Min.Y)} / {Pct(1f - result.Max.Y)}", "left / right / top / bottom"));
            rows.Add(("Coverage", result.Coverage.ToString("P0", CultureInfo.InvariantCulture), result.RangeMeasured ? "enough" : "needs 90 %"));
            rows.Add(("Orientation", "(0, 0) is top-left", Validated ? "checked" : "touch the corners"));
        }
        else if (result.Target == CalibrationTarget.PenPressure)
        {
            rows.Add(("Lightest touch", result.LightestPress > 0f ? F(result.LightestPress) : "—", $"activation {Pct(result.ActivationPoint)}"));
            rows.Add(("Hardest press", F(result.Max.X), "scale to 1"));
            rows.Add(("Hover", F(result.Rest.X), "reads 0"));
            rows.Add(("Deadzone", "", $"{Pct(_inner)} – {Pct(_outer)}"));
        }
        else if (result.Target == CalibrationTarget.Gyroscope)
        {
            rows.Add(("Bias X", F(result.Rest.X) + " rad/s", "subtract"));
            rows.Add(("Bias Y", F(result.Rest.Y) + " rad/s", "subtract"));
            rows.Add(("Bias Z", F(result.Rest.Z) + " rad/s", "subtract"));
            rows.Add(("Noise", F(result.MaxNoise) + " rad/s", result.Rejected ? "rejected: moved" : $"still threshold {F(Mathf.Max(0.01f, result.MaxNoise * 4f))}"));
            if (result.EngineCalibrates)
                rows.Add(("Godot", $"offset ({F(result.EngineGyroOffset.X)}, {F(result.EngineGyroOffset.Y)}, {F(result.EngineGyroOffset.Z)})", "calibrates it already"));
        }
        else
        {
            string[] axis = { "X", "Y", "Z", "W" };
            for (int i = 0; i < result.Axes.Length && i < 2; i++)
            {
                string name = result.Axes.Length > 1 ? axis[i] : "";
                var c = result.CalibrationOf(i);
                rows.Add(($"Centre {name}", F(result.Rest[i]), Mathf.Abs(result.Rest[i]) < 1e-4f ? "—" : $"offset {F(-result.Rest[i])}"));
                rows.Add(($"Range {name}", $"{F(result.Min[i])} … {F(result.Max[i])}", result.RangeMeasured ? "scale to ±1" : "nominal (incomplete)"));
            }
            if (result.Target is CalibrationTarget.Stick or CalibrationTarget.Wheel or CalibrationTarget.Axis)
                rows.Add(("Drift", Pct(result.Drift), "centred"));
            rows.Add(("Noise", "±" + Pct(result.MaxNoise), "inside the deadzone"));
            if (result.Target == CalibrationTarget.Stick)
            {
                float circ = raw.CircularityError;
                rows.Add(("Circularity", raw.EdgeCoverage >= CalibrationResult.MinimumCoverage && circ >= 0f ? Pct(circ) : $"incomplete ({raw.EdgeCoverage:P0})", Validated ? "validated" : "validate after"));
                rows.Add(("Coverage", result.Coverage.ToString("P0", CultureInfo.InvariantCulture), result.RangeMeasured ? "enough" : $"needs {CalibrationResult.MinimumCoverage:P0}"));
                rows.Add(("Resolution", raw.ResolutionBits > 0 ? $"≈ {raw.ResolutionBits} bits" : "—", "estimated"));
            }
            if (result.Inverted) rows.Add(("Direction", "reads down when pressed", "inverted"));
            if (result.Target is CalibrationTarget.Trigger or CalibrationTarget.Pedal)
            {
                rows.Add(("Activation", "", $"at {Pct(result.ActivationPoint)} of the travel"));
                rows.Add(("Release", "", $"{Pct(result.ReleaseHysteresis)} below it"));
                if (result.Target == CalibrationTarget.Pedal) rows.Add(("Saturation", $"raw end {F(result.Inverted ? result.Min.X : result.Max.X)}", "maps to full"));
            }
            if (result.Target == CalibrationTarget.Wheel)
                rows.Add(("Asymmetry", F(result.Asymmetry), Mathf.Abs(result.Asymmetry - 1f) < 0.05f ? "symmetric" : "each side scaled"));
            rows.Add(("Deadzone", Pct(result.SuggestedDeadzone) + " suggested", $"{Pct(_inner)} – {Pct(_outer)}"));
        }
        SetTable(rows);
    }

    private void SetTable(List<(string Metric, string Measured, string Proposed)> rows)
    {
        int needed = (rows.Count + 1) * 3;
        while (_table.GetChildCount() < needed)
        {
            bool metric = _table.GetChildCount() % 3 == 0;
            _table.AddChild(new Label
            {
                ClipText = !metric,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                CustomMinimumSize = new Vector2(metric ? 96 : 120, 0),
                SizeFlagsHorizontal = metric ? SizeFlags.Fill : SizeFlags.ExpandFill,
                MouseFilter = MouseFilterEnum.Pass,
            });
        }
        for (int i = 0; i < _table.GetChildCount(); i++)
        {
            var label = (Label)_table.GetChild(i);
            int row = i / 3 - 1, column = i % 3;
            label.Visible = row < rows.Count;
            if (row >= rows.Count) continue;
            if (row < 0)
            {
                label.Text = column switch { 0 => "Metric", 1 => "Measured", _ => "Proposed" };
                label.Modulate = new Color(1, 1, 1, 0.6f);
                continue;
            }
            label.Text = column switch { 0 => rows[row].Metric, 1 => rows[row].Measured, _ => rows[row].Proposed };
            label.TooltipText = label.Text;
            label.Modulate = Colors.White;
        }
    }
}
