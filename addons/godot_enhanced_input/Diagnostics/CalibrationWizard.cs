using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A ready-made calibration screen around <see cref="CalibrationSession"/>, for a game's settings and for the
/// editor: pick what to calibrate (stick, trigger, wheel, pedal, gyroscope, axis) and the device (a controller, or
/// this device's own gyroscope on phones and tablets), follow the
/// instructions (rest, then move to the ends), and get a <see cref="CalibrationResult"/> — shown, raised with
/// <see cref="Completed"/>, and written into <see cref="Profile"/> when one is set. It reads the device from
/// <see cref="Player"/>'s raw input when set (so a player's device profile is already applied), else from
/// Godot's <c>Input</c>.
/// </summary>
[Tool]
[GlobalClass]
public partial class CalibrationWizard : PanelContainer
{
    /// <summary>Emitted when a calibration finishes (the result is in <see cref="Result"/>).</summary>
    [Signal] public delegate void CalibrationFinishedEventHandler(int target, int device);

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

    /// <summary>When set, a finished calibration is written into this profile (axes) — save it afterwards.</summary>
    [Export] public DeviceProfile Profile { get; set; }

    /// <summary>When set, the device is read from this player's raw input instead of Godot's <c>Input</c>.</summary>
    public InputPlayer Player { get; set; }

    /// <summary>The running (or last) session.</summary>
    public CalibrationSession Session { get; private set; }

    /// <summary>The last result, or null.</summary>
    public CalibrationResult Result => Session?.Result;

    /// <summary>Read the device every frame (off: feed <see cref="Session"/> yourself, e.g. in tests).</summary>
    public bool ReadDevice { get; set; } = true;

    private OptionButton _targetPicker;
    private OptionButton _devicePicker;
    private Label _instructions, _result;
    private ProgressBar _progress;
    private Button _start, _finish, _cancel;
    private OptionButton _controlPicker;
    private StickVisualizer _stick, _other, _leftStick, _rightStick;
    private HBoxContainer _sticks;
    private CalibrationSession _otherPreview;
    private Vector2 _otherShown = new(float.NaN, 0f);
    private AxisHistoryPlot _history;
    private CalibrationSession _preview;
    private double _time;
    private Vector4 _shown = new(float.NaN, 0f, 0f, 0f);

    /// <summary>The stick plot (shown for sticks).</summary>
    public StickVisualizer StickView => _stick;

    /// <summary>The other stick's plot (shown next to the one calibrated, live, for comparison).</summary>
    public StickVisualizer OtherStickView => _other;

    /// <summary>The history graph (shown for triggers, pedals, wheels, axes and gyroscopes).</summary>
    public AxisHistoryPlot HistoryView => _history;

    /// <summary>Creates the wizard.</summary>
    public CalibrationWizard()
    {
        // The editor runs constructors again when it reloads the C# assembly, on nodes that already have
        // their children (and get their references back): build only once.
        if (GetChildCount() > 0) return;
        var box = new VBoxContainer();
        AddChild(box);
        var row = new HBoxContainer();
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
        row.AddChild(new Label { Text = "Device" });
        _devicePicker = new OptionButton { TooltipText = "The device to calibrate (devices with nothing to calibrate are greyed out; hover them for why)", CustomMinimumSize = new Vector2(220, 0) };
        _devicePicker.ItemSelected += OnDevicePicked;
        row.AddChild(_devicePicker);
        RefreshDevices();
        row.AddChild(new Label { Text = "Control" });
        _controlPicker = new OptionButton { TooltipText = "Which stick, trigger or axis (wheels and pedals often use axes past the standard six)" };
        _controlPicker.ItemSelected += i =>
        {
            Axes = ParseAxes(_controlPicker.GetItemMetadata((int)i).AsString());
            ConfigureView();
        };
        row.AddChild(_controlPicker);
        box.AddChild(row);

        _instructions = new Label { Text = "Press Start to calibrate.", AutowrapMode = TextServer.AutowrapMode.WordSmart };
        box.AddChild(_instructions);
        _progress = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.01, CustomMinimumSize = new Vector2(200, 16) };
        box.AddChild(_progress);
        // Both sticks side by side: the one calibrated is ringed brightly, the other follows live for comparison.
        _sticks = new HBoxContainer();
        _leftStick = new StickVisualizer { Title = "Left Stick", ShowRate = false, CustomMinimumSize = new Vector2(300, 360), TooltipText = "Click to calibrate this stick" };
        _rightStick = new StickVisualizer { Title = "Right Stick", ShowRate = false, CustomMinimumSize = new Vector2(300, 360), TrailColor = new Color(0.95f, 0.55f, 0.15f), TooltipText = "Click to calibrate this stick" };
        _leftStick.GuiInput += OnLeftStickInput;
        _rightStick.GuiInput += OnRightStickInput;
        _sticks.AddChild(_leftStick);
        _sticks.AddChild(_rightStick);
        box.AddChild(_sticks);
        _stick = _leftStick;
        _other = _rightStick;
        _history = new AxisHistoryPlot { CustomMinimumSize = new Vector2(420, 180), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddChild(_history);
        _result = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        box.AddChild(_result);

        var buttons = new HBoxContainer();
        _start = new Button { Text = "Start" };
        _start.Pressed += Begin;
        buttons.AddChild(_start);
        _finish = new Button { Text = "Done moving", Disabled = true, TooltipText = "Accept the range measured so far" };
        _finish.Pressed += () => Session?.Finish();
        buttons.AddChild(_finish);
        _cancel = new Button { Text = "Cancel", Disabled = true };
        _cancel.Pressed += () => Session?.Cancel();
        buttons.AddChild(_cancel);
        box.AddChild(buttons);
        ConfigureView();
    }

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
    private const int NoDevice = -100, KeyboardMouseDevice = -10, TouchDevice = -11, PenDevice = -12;

    /// <summary>Whether this device (a phone or tablet) reports motion sensors.</summary>
    public static bool HasHandheldSensors()
        => Input.GetAccelerometer() != Vector3.Zero || Input.GetGyroscope() != Vector3.Zero || Input.GetGravity() != Vector3.Zero;

    /// <summary>
    /// The devices for the device menu: (label, device, why it cannot be calibrated — empty when it can).
    /// Connected controllers, this device's motion sensors (<see cref="SourceKey.Handheld"/>), and the keyboard and
    /// mouse, touchscreen and pen, listed with the reason they have nothing to calibrate.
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
        list.Add(("Pen — nothing to calibrate", PenDevice, "The tablet driver reports pressure as 0…1 and tilt in degrees; shape the pressure on a binding with a CurveModifier instead."));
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
            if (first < 0) first = i;
            if (_devicePicker.GetItemMetadata(i).AsInt32() != _device) continue;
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

    /// <summary>This device's sensors offer only the gyroscope; controllers offer every target.</summary>
    private void UpdateTargets()
    {
        if (_targetPicker == null) return;
        bool handheld = _device == SourceKey.Handheld;
        for (int i = 0; i < _targetPicker.ItemCount; i++)
            _targetPicker.SetItemDisabled(i, handheld && _targetPicker.GetItemId(i) != (int)CalibrationTarget.Gyroscope);
        if (!handheld || _target == CalibrationTarget.Gyroscope) return;
        _target = CalibrationTarget.Gyroscope;
        _targetPicker.Selected = (int)_target;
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

    private void OnJoyConnectionChanged(long device, bool connected)
    {
        RefreshDevices();
        ConfigureView();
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

    private void ConfigureView()
    {
        if (_stick == null) return;
        bool stick = _target == CalibrationTarget.Stick;
        _sticks.Visible = _leftStick.Visible = _rightStick.Visible = stick;
        _history.Visible = !stick;
        _shown = new Vector4(float.NaN, 0f, 0f, 0f);
        _otherShown = new Vector2(float.NaN, 0f);
        _preview = new CalibrationSession(_target, _device, Axes);
        RebuildControls(_preview.Axes);
        bool right = stick && _preview.Axes.Count > 0 && _preview.Axes[0] == (int)JoyAxis.RightX;
        _stick = right ? _rightStick : _leftStick;
        _other = right ? _leftStick : _rightStick;
        _otherPreview = stick ? new CalibrationSession(CalibrationTarget.Stick, _device, right ? new[] { 0, 1 } : new[] { 2, 3 }) : null;
        foreach (var view in new[] { _leftStick, _rightStick })
        {
            view.Analyzer.Clear();
            view.Deadzone = 0f;
            bool calibrated = view == _stick;
            view.CircleColor = calibrated ? new Color(0.85f, 0.85f, 0.3f) : new Color(0.45f, 0.45f, 0.45f);
            view.QueueRedraw();
        }
        if (_target == CalibrationTarget.Gyroscope)
        {
            _history.Title = "Gyroscope (rad/s)";
            _history.RangeMin = -3f;
            _history.RangeMax = 3f;
            _history.SetChannels("X", "Y", "Z");
        }
        else
        {
            _history.Title = $"{_target} (axis {string.Join("/", _preview.Axes)})";
            _history.RangeMin = -1f;
            _history.RangeMax = 1f;
            _history.SetChannels(_target.ToString());
        }
    }

    private void OnLeftStickInput(InputEvent @event) => OnStickClicked(@event, right: false);

    private void OnRightStickInput(InputEvent @event) => OnStickClicked(@event, right: true);

    /// <summary>Clicking a stick's plot picks it for calibration (not while one is running).</summary>
    private void OnStickClicked(InputEvent @event, bool right)
    {
        if (@event is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) return;
        if (Session != null && Session.Stage is CalibrationStage.Rest or CalibrationStage.Range) return;
        Axes = right ? new[] { 2, 3 } : new[] { 0, 1 };
        ConfigureView();
    }

    /// <summary>Starts a calibration of <see cref="Target"/> on <see cref="Device"/>.</summary>
    public void Begin()
    {
        ConfigureView();
        Session = new CalibrationSession(_target, _device, Axes) { RestSeconds = RestSeconds };
        Session.StageChanged += OnStage;
        Session.Start();
    }

    private void OnStage(CalibrationStage stage)
    {
        _instructions.Text = Session.Instructions;
        bool running = stage is CalibrationStage.Rest or CalibrationStage.Range;
        _finish.Disabled = stage != CalibrationStage.Range;
        _cancel.Disabled = !running;
        _start.Text = running ? "Restart" : "Start";
        if (stage != CalibrationStage.Done) return;
        var result = Session.Result;
        _result.Text = result.ToString();
        if (_target == CalibrationTarget.Stick) _stick.Deadzone = result.SuggestedDeadzone;
        for (int i = 0; i < _history.ChannelCount; i++) _history.SetRest(i, result.Rest[i]);
        if (Profile != null) result.ApplyTo(Profile);
        Completed?.Invoke(result);
        EmitSignal(SignalName.CalibrationFinished, (int)result.Target, result.Device);
    }

    /// <summary>Feeds one reading to the running session (what <c>_Process</c> does with the device).</summary>
    public void Feed(Vector4 reading, double delta)
    {
        Session?.Update(reading, delta);
        Show(reading, delta);
        UpdateView();
    }

    /// <summary>Adds a reading to the plot or graph (only when it changed, so the trail shows real readings).</summary>
    private void Show(Vector4 reading, double delta)
    {
        _time += Math.Max(0.0, delta);
        if (reading == _shown) return;
        _shown = reading;
        if (_target == CalibrationTarget.Stick)
        {
            _stick.Analyzer.Add(new Vector2(reading.X, reading.Y), (ulong)(_time * 1_000_000.0));
            _stick.QueueRedraw();
        }
        else
        {
            _history.Add(reading, _time);
            _history.QueueRedraw();
        }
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
        // The plot follows the device all the time; the session only while it runs.
        var reading = Player != null ? reader.ReadPlayer(Player) : reader.ReadJoypad();
        if (running) Session.Update(reading, delta);
        Show(reading, delta);
        if (_otherPreview != null)
        {
            var o = Player != null ? _otherPreview.ReadPlayer(Player) : _otherPreview.ReadJoypad();
            var other = new Vector2(o.X, o.Y);
            if (other != _otherShown)
            {
                _otherShown = other;
                _other.Analyzer.Add(other, (ulong)(_time * 1_000_000.0));
                _other.QueueRedraw();
            }
        }
        if (running) UpdateView();
        else if (_history.Visible) _history.QueueRedraw();
    }

    private void UpdateView()
    {
        if (Session == null) return;
        _progress.Value = Session.Progress;
        if (Session.Stage is CalibrationStage.Rest or CalibrationStage.Range)
            _instructions.Text = Session.Instructions + (Session.RestRestarts > 0 && Session.Stage == CalibrationStage.Rest ? "  (moved — waiting for it to rest)" : "");
    }
}
