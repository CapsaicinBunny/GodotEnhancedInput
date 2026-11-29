using System;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A ready-made calibration screen around <see cref="CalibrationSession"/>, for a game's settings and for the
/// editor: pick what to calibrate (stick, trigger, wheel, pedal, gyroscope, axis) and the device, follow the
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

    /// <summary>The joypad index.</summary>
    [Export]
    public int Device
    {
        get => _device;
        set
        {
            _device = value;
            if (_devicePicker != null) _devicePicker.Value = value;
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
    private SpinBox _devicePicker;
    private Label _instructions, _result;
    private ProgressBar _progress;
    private Button _start, _finish, _cancel;
    private Control _plot;

    /// <summary>Creates the wizard.</summary>
    public CalibrationWizard()
    {
        var box = new VBoxContainer();
        AddChild(box);
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = "Calibrate" });
        _targetPicker = new OptionButton();
        foreach (CalibrationTarget t in Enum.GetValues(typeof(CalibrationTarget))) _targetPicker.AddItem(t.ToString(), (int)t);
        _targetPicker.Selected = (int)_target;
        _targetPicker.ItemSelected += i => _target = (CalibrationTarget)(int)i;
        row.AddChild(_targetPicker);
        row.AddChild(new Label { Text = "Device" });
        _devicePicker = new SpinBox { MinValue = 0, MaxValue = 15, Value = _device };
        _devicePicker.ValueChanged += v => _device = (int)v;
        row.AddChild(_devicePicker);
        box.AddChild(row);

        _instructions = new Label { Text = "Press Start to calibrate.", AutowrapMode = TextServer.AutowrapMode.WordSmart };
        box.AddChild(_instructions);
        _progress = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.01, CustomMinimumSize = new Vector2(200, 16) };
        box.AddChild(_progress);
        _plot = new Control { CustomMinimumSize = new Vector2(160, 110) };
        _plot.Draw += DrawPlot;
        box.AddChild(_plot);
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
    }

    /// <summary>Starts a calibration of <see cref="Target"/> on <see cref="Device"/>.</summary>
    public void Begin()
    {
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
        if (Profile != null) result.ApplyTo(Profile);
        Completed?.Invoke(result);
        EmitSignal(SignalName.CalibrationFinished, (int)result.Target, result.Device);
    }

    /// <summary>Feeds one reading to the running session (what <c>_Process</c> does with the device).</summary>
    public void Feed(Vector4 reading, double delta)
    {
        Session?.Update(reading, delta);
        UpdateView();
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (Session == null || Session.Stage is not (CalibrationStage.Rest or CalibrationStage.Range)) return;
        if (ReadDevice)
        {
            if (Player != null) Session.UpdateFromPlayer(Player, delta);
            else Session.UpdateFromJoypad(delta);
        }
        UpdateView();
    }

    private void UpdateView()
    {
        if (Session == null) return;
        _progress.Value = Session.Progress;
        if (Session.Stage is CalibrationStage.Rest or CalibrationStage.Range)
            _instructions.Text = Session.Instructions + (Session.RestRestarts > 0 && Session.Stage == CalibrationStage.Rest ? "  (moved — waiting for it to rest)" : "");
        _plot.QueueRedraw();
    }

    private void DrawPlot()
    {
        var size = _plot.Size;
        var dim = new Color(0.5f, 0.5f, 0.5f, 0.6f);
        var accent = new Color(0.05f, 0.6f, 0.55f);
        var v = Session?.Reading ?? Vector4.Zero;
        if (_target == CalibrationTarget.Stick)
        {
            float r = Mathf.Min(size.X, size.Y) * 0.45f;
            var c = new Vector2(r + 4, size.Y / 2f);
            _plot.DrawArc(c, r, 0, Mathf.Tau, 48, dim, 1.5f);
            _plot.DrawLine(c - new Vector2(r, 0), c + new Vector2(r, 0), dim);
            _plot.DrawLine(c - new Vector2(0, r), c + new Vector2(0, r), dim);
            _plot.DrawCircle(c + new Vector2(Mathf.Clamp(v.X, -1f, 1f), Mathf.Clamp(v.Y, -1f, 1f)) * r, 4f, accent);
            if (Result != null) _plot.DrawCircle(c + new Vector2(Result.Rest.X, Result.Rest.Y) * r, 2.5f, new Color(0.93f, 0.55f, 0.1f));
            return;
        }
        int lines = _target == CalibrationTarget.Gyroscope ? 3 : 1;
        for (int i = 0; i < lines; i++)
        {
            float y = 14 + i * 22;
            _plot.DrawLine(new Vector2(4, y), new Vector2(size.X - 4, y), dim, 6f);
            float value = _target == CalibrationTarget.Gyroscope ? Mathf.Clamp(v[i] / 2f, -1f, 1f) : Mathf.Clamp(v.X, -1f, 1f);
            float x = 4 + (value + 1f) / 2f * (size.X - 8);
            _plot.DrawLine(new Vector2(size.X / 2f, y), new Vector2(x, y), accent, 6f);
            _plot.DrawString(GetThemeDefaultFont(), new Vector2(4, y + 18), (_target == CalibrationTarget.Gyroscope ? v[i] : v.X).ToString("0.000", CultureInfo.InvariantCulture), HorizontalAlignment.Left, -1, 12, dim);
        }
    }
}
