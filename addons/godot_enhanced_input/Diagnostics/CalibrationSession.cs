using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Godot;

namespace GodotEnhancedInput;

/// <summary>What a <see cref="CalibrationSession"/> measures.</summary>
public enum CalibrationTarget
{
    /// <summary>A two-axis stick: rest point (drift), noise, and the range in every direction.</summary>
    Stick,
    /// <summary>An analog trigger: resting value and full travel.</summary>
    Trigger,
    /// <summary>A steering wheel: the centre and the travel to each lock.</summary>
    Wheel,
    /// <summary>A pedal: the resting value (often −1 or 1 rather than 0) and full travel.</summary>
    Pedal,
    /// <summary>A gyroscope: the reading while the device lies still (its bias).</summary>
    Gyroscope,
    /// <summary>Any other axis: the centre and both ends.</summary>
    Axis,
    /// <summary>An accelerometer: its offset and scale per axis (each side faced down in turn) and gravity at rest.</summary>
    Accelerometer,
    /// <summary>A magnetometer (handheld): the hard-iron offset and soft-iron scale per axis, from turning it every way.</summary>
    Magnetometer,
    /// <summary>A pen's pressure: the lightest pressure registered and the hardest reached.</summary>
    PenPressure,
    /// <summary>A joypad's touchpad (Godot 4.8): the edges a finger really reaches, so they map to 0 and 1.</summary>
    Touchpad,
}

/// <summary>Where a <see cref="CalibrationSession"/> is.</summary>
public enum CalibrationStage
{
    /// <summary>Not started.</summary>
    Idle,
    /// <summary>Measuring the resting value: leave the control alone.</summary>
    Rest,
    /// <summary>Measuring the range: move the control to its ends.</summary>
    Range,
    /// <summary>Finished; <see cref="CalibrationSession.Result"/> holds the measurement.</summary>
    Done,
    /// <summary>Canceled.</summary>
    Canceled,
}

/// <summary>
/// A guided calibration of one control, usable in the editor and in a game's settings screen: first the
/// control rests (its resting value — stick drift, a pedal's released value, a wheel's centre, a
/// gyroscope's bias — and its noise are measured; any movement restarts this step), then it is moved to its
/// ends (the range is measured until it is covered, or until <see cref="Finish"/>). Feed it a reading every
/// frame with <see cref="Update"/> (or <see cref="UpdateFromJoypad"/> / <see cref="UpdateFromUser"/>); the
/// <see cref="Result"/> is applied to a <see cref="DeviceProfile"/>, a <see cref="CalibrationModifier"/>, a
/// deadzone, an adaptive <see cref="DeadzoneModifier"/> or a <see cref="GyroCalibrationModifier"/>.
/// <see cref="CalibrationWizard"/> is a ready-made screen around it.
/// </summary>
public sealed class CalibrationSession
{
    private const int Sectors = 16;
    private readonly int[] _axes;
    private Vector4 _restMean, _restM2;
    private long _restSamples;
    private Vector4 _min, _max;
    private readonly bool[] _sectors = new bool[Sectors];
    private Vector4 _last;

    /// <summary>
    /// Creates a session for a control of joypad <paramref name="device"/>. <paramref name="axes"/> are the
    /// joypad axis indices read, one per component (defaults: stick 0 and 1, trigger 4, wheel 0, pedal 1,
    /// axis 0; the gyroscope reads the pad's sensor and needs none).
    /// </summary>
    public CalibrationSession(CalibrationTarget target, int device = 0, params int[] axes)
    {
        Target = target;
        Device = device;
        _axes = axes != null && axes.Length > 0 ? axes : target switch
        {
            CalibrationTarget.Stick => new[] { (int)JoyAxis.LeftX, (int)JoyAxis.LeftY },
            CalibrationTarget.Trigger => new[] { (int)JoyAxis.TriggerLeft },
            CalibrationTarget.Pedal => new[] { (int)JoyAxis.LeftY },
            CalibrationTarget.Gyroscope or CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer or CalibrationTarget.PenPressure or CalibrationTarget.Touchpad => Array.Empty<int>(),
            _ => new[] { (int)JoyAxis.LeftX },
        };
        // Moving further than this restarts the rest step, in the control's own unit.
        StillTolerance = target switch
        {
            CalibrationTarget.Accelerometer => 0.5f,    // m/s²
            CalibrationTarget.Magnetometer => 5f,       // the sensor's unit (µT on most phones)
            CalibrationTarget.PenPressure => 0.02f,
            _ => 0.08f,
        };
    }

    /// <summary>Standard gravity, m/s².</summary>
    public const float Gravity = 9.80665f;

    private bool IsSensor => Target is CalibrationTarget.Gyroscope or CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer;

    /// <summary>
    /// The pen pressure to read for <see cref="CalibrationTarget.PenPressure"/> (pens are not polled: whoever
    /// receives the pen's motion events sets it, as <see cref="CalibrationWizard"/> does).
    /// </summary>
    public float PenPressureReading { get; set; }

    private readonly bool[] _faces = new bool[6];
    private float _lightestPress = float.MaxValue;

    /// <summary>What is calibrated.</summary>
    public CalibrationTarget Target { get; }
    /// <summary>The joypad (or custom device) index.</summary>
    public int Device { get; }
    /// <summary>The axis indices read, one per component.</summary>
    public IReadOnlyList<int> Axes => _axes;
    /// <summary>How many components the control has.</summary>
    public int Components => IsSensor ? 3 : Target == CalibrationTarget.PenPressure ? 1 : Target == CalibrationTarget.Touchpad ? 2 : Math.Min(4, _axes.Length);

    /// <summary>How long the control must rest, unmoved, for the resting value.</summary>
    public double RestSeconds { get; set; } = 1.5;
    /// <summary>Moving further than this from the resting average restarts the rest step (axis units; rad/s for the gyroscope).</summary>
    public float StillTolerance { get; set; } = 0.08f;
    /// <summary>How far from rest a stick must be pushed (towards its edge) for a direction to count as covered.</summary>
    public float EdgeRadius { get; set; } = 0.85f;
    /// <summary>
    /// How far from a touchpad's middle a finger must be (1 = the nominal edge) for its direction to count as
    /// covered. Lower than <see cref="EdgeRadius"/>: touchpads often stop short of their nominal edges.
    /// </summary>
    public float TouchpadEdgeRadius { get; set; } = 0.6f;
    /// <summary>The share of the expected travel that counts as full travel.</summary>
    public float FullTravel { get; set; } = 0.9f;
    /// <summary>Finish on its own once the range is covered (else wait for <see cref="Finish"/>).</summary>
    public bool AutoFinish { get; set; } = true;

    /// <summary>The current step.</summary>
    public CalibrationStage Stage { get; private set; }
    /// <summary>Seconds spent in the current step (the rest step restarts when the control moves).</summary>
    public double StageSeconds { get; private set; }
    /// <summary>How many times the rest step restarted because the control moved.</summary>
    public int RestRestarts { get; private set; }
    /// <summary>The measurement, once <see cref="Stage"/> is <see cref="CalibrationStage.Done"/> (else null).</summary>
    public CalibrationResult Result { get; private set; }
    /// <summary>Raised when the step changes.</summary>
    public event Action<CalibrationStage> StageChanged;

    /// <summary>The latest reading.</summary>
    public Vector4 Reading => _last;

    /// <summary>How much of the current step is done (0…1).</summary>
    public float Progress => Stage switch
    {
        CalibrationStage.Rest => RestSeconds <= 0 ? 1f : (float)Math.Clamp(StageSeconds / RestSeconds, 0.0, 1.0),
        CalibrationStage.Range => Coverage,
        CalibrationStage.Done => 1f,
        _ => 0f,
    };

    /// <summary>What to tell the player for the current step.</summary>
    public string Instructions => Stage switch
    {
        CalibrationStage.Idle => "Press Start to calibrate.",
        CalibrationStage.Rest => Target switch
        {
            CalibrationTarget.Stick => "Let go of the stick and leave it resting.",
            CalibrationTarget.Trigger => "Let go of the trigger.",
            CalibrationTarget.Wheel => "Centre the wheel and let go.",
            CalibrationTarget.Pedal => "Take your foot off the pedal.",
            CalibrationTarget.Gyroscope => Device == SourceKey.Handheld ? "Put the device down on a flat surface and do not touch it." : "Put the controller down on a flat surface and do not touch it.",
            CalibrationTarget.Accelerometer => "Lay it flat, face up, and do not touch it.",
            CalibrationTarget.Magnetometer => "Hold the device still, away from metal and magnets.",
            CalibrationTarget.PenPressure => "Hold the pen just above the tablet without touching it.",
            CalibrationTarget.Touchpad => "Keep your fingers off the touchpad.",
            _ => "Leave the control at rest.",
        },
        CalibrationStage.Range => Target switch
        {
            CalibrationTarget.Stick => "Rotate the stick slowly around its edge.",
            CalibrationTarget.Trigger => "Squeeze the trigger all the way, then let go.",
            CalibrationTarget.Wheel => "Turn the wheel to full lock both ways, then centre it.",
            CalibrationTarget.Pedal => "Press the pedal all the way down, then let go.",
            CalibrationTarget.Accelerometer => "Turn it so each of its six sides faces down in turn, holding each still for a moment.",
            CalibrationTarget.Magnetometer => "Turn the device slowly in every direction (figures of eight) until every axis is covered.",
            CalibrationTarget.PenPressure => "Touch the tablet as lightly as you can, then press as hard as you can; then press Done.",
            CalibrationTarget.Touchpad => "Slide one finger slowly around the touchpad's edge, into every corner.",
            _ => "Move the control to both ends.",
        },
        CalibrationStage.Done => "Calibrated.",
        _ => "Calibration canceled.",
    };

    /// <summary>
    /// How much of the range has been covered (0…1): the share of directions a stick reached its edge in,
    /// the travel of a trigger or pedal, the smaller of a wheel's two travels.
    /// </summary>
    public float Coverage
    {
        get
        {
            if (Stage == CalibrationStage.Done) return 1f;
            if (Stage != CalibrationStage.Range) return 0f;
            switch (Target)
            {
                case CalibrationTarget.Stick:
                case CalibrationTarget.Touchpad:
                    int n = 0;
                    foreach (var s in _sectors) if (s) n++;
                    return n / (float)Sectors;
                case CalibrationTarget.Accelerometer:
                {
                    int faces = 0;
                    foreach (var f in _faces) if (f) faces++;
                    return faces / 6f;
                }
                case CalibrationTarget.Magnetometer:
                {
                    // Turned every way, each axis spans the field's strength both ways, around the hard-iron offset
                    // (the middle of what was reached so far).
                    var middle = new Vector3((_min.X + _max.X) / 2f, (_min.Y + _max.Y) / 2f, (_min.Z + _max.Z) / 2f);
                    float strength = (new Vector3(_restMean.X, _restMean.Y, _restMean.Z) - middle).Length();
                    if (strength <= 1e-6f) return 0f;
                    float least = 1f;
                    for (int i = 0; i < 3; i++) least = Mathf.Min(least, (_max[i] - _min[i]) / (2f * strength * FullTravel));
                    return Mathf.Clamp(least, 0f, 1f);
                }
                case CalibrationTarget.PenPressure:
                    // Pens rarely reach 1: half of it counts as pressed hard; Done accepts what was reached.
                    return Mathf.Clamp((_max.X - _restMean.X) / 0.5f, 0f, 1f);
                case CalibrationTarget.Trigger:
                case CalibrationTarget.Pedal:
                {
                    float rest = _restMean.X;
                    float expected = Mathf.Max(1f - rest, rest + 1f);
                    float travel = Mathf.Max(_max.X - rest, rest - _min.X);
                    return expected <= 0f ? 1f : Mathf.Clamp(travel / (expected * FullTravel), 0f, 1f);
                }
                default:
                {
                    float rest = _restMean.X;
                    float up = (_max.X - rest) / Mathf.Max(1e-3f, (1f - rest) * FullTravel);
                    float down = (rest - _min.X) / Mathf.Max(1e-3f, (rest + 1f) * FullTravel);
                    return Mathf.Clamp(Mathf.Min(up, down), 0f, 1f);
                }
            }
        }
    }

    /// <summary>How many directions a stick's (or touchpad finger's) <see cref="Coverage"/> is counted in.</summary>
    public int CoverageSectors => Sectors;

    /// <summary>
    /// Whether the range step reached the edge in one of the <see cref="CoverageSectors"/> directions (0 points
    /// right, then clockwise on screen); sticks and touchpads only.
    /// </summary>
    public bool SectorCovered(int sector) => _sectors[(sector % Sectors + Sectors) % Sectors];

    /// <summary>
    /// The share of the range step's requirement that must be met before the range can be accepted as measured:
    /// <see cref="CalibrationResult.MinimumCoverage"/> for sticks, every side for accelerometers, 90 % for
    /// magnetometers and touchpads, the full travel otherwise.
    /// </summary>
    public static float RequiredCoverage(CalibrationTarget target) => target switch
    {
        CalibrationTarget.Stick => CalibrationResult.MinimumCoverage,
        CalibrationTarget.Magnetometer or CalibrationTarget.Touchpad => 0.9f,
        _ => 1f,
    };

    /// <summary>Starts (or restarts) the calibration with the rest step.</summary>
    public void Start()
    {
        Result = null;
        RestRestarts = 0;
        ResetRest();
        SetStage(CalibrationStage.Rest);
    }

    /// <summary>Cancels the calibration.</summary>
    public void Cancel()
    {
        if (Stage is CalibrationStage.Rest or CalibrationStage.Range) SetStage(CalibrationStage.Canceled);
    }

    /// <summary>Accepts the range measured so far (pedals and wheels that never reach the nominal ends).</summary>
    public void Finish()
    {
        if (Stage != CalibrationStage.Range) return;
        Complete();
    }

    /// <summary>Feeds one reading (one component per axis, or the gyroscope's rad/s) and the time since the last.</summary>
    public void Update(Vector4 reading, double delta)
    {
        _last = reading;
        if (Stage == CalibrationStage.Rest) UpdateRest(reading, delta);
        else if (Stage == CalibrationStage.Range) UpdateRange(reading, delta);
    }

    /// <summary>Reads the control from Godot's <c>Input</c> (joypad axes, the joypad's gyroscope, or this device's when <see cref="Device"/> is <see cref="SourceKey.Handheld"/>) and feeds it.</summary>
    public void UpdateFromJoypad(double delta) => Update(ReadJoypad(), delta);

    /// <summary>Reads the control from a user's raw input (joypad axes, or the motion sensor) and feeds it.</summary>
    public void UpdateFromUser(InputUser user, double delta)
    {
        if (user != null) Update(ReadUser(user), delta);
    }

    /// <summary>
    /// The control's current reading from a user's raw input (<see cref="InputUserDiagnostics.ReadRaw"/>; the device
    /// profile is already applied there). Zero for no user, or a closed one.
    /// </summary>
    public Vector4 ReadUser(InputUser user)
    {
        if (user == null || !GodotObject.IsInstanceValid(user)) return Vector4.Zero;
        var raw = user.Diagnostics;
        if (Target == CalibrationTarget.Gyroscope) return raw.ReadRaw(SourceKey.ForMotion(MotionSensor.Gyroscope, Device));
        if (Target == CalibrationTarget.Accelerometer) return raw.ReadRaw(SourceKey.ForMotion(MotionSensor.Accelerometer, Device));
        if (Target == CalibrationTarget.Magnetometer) return raw.ReadRaw(SourceKey.ForMotion(MotionSensor.Magnetometer, SourceKey.Handheld));
        if (Target == CalibrationTarget.PenPressure) return raw.ReadRaw(SourceKey.ForPen(PenChannel.Pressure));
        if (Target == CalibrationTarget.Touchpad)
        {
            // W is 1 while a finger touches (readings without a finger are not positions).
            if (raw.ReadRaw(SourceKey.ForTouchpad(TouchpadChannel.Fingers, Device)).X < 1f) return Vector4.Zero;
            var p = raw.ReadRaw(SourceKey.ForTouchpad(TouchpadChannel.Position, Device));
            return new Vector4(p.X, p.Y, 0f, 1f);
        }
        var v = Vector4.Zero;
        for (int i = 0; i < Components; i++) v[i] = raw.ReadRaw(SourceKey.ForJoyAxis((JoyAxis)_axes[i], Device)).X;
        return v;
    }

    /// <summary>The control's current reading from Godot's <c>Input</c>.</summary>
    public Vector4 ReadJoypad()
    {
        switch (Target)
        {
            case CalibrationTarget.PenPressure:
                return new Vector4(PenPressureReading, 0f, 0f, 0f);
            case CalibrationTarget.Touchpad:
            {
                // W is 1 while a finger touches (readings without a finger are not positions).
                if (Device < 0 || Input.GetJoyNumTouchpads(Device) == 0) return Vector4.Zero;
                var fingers = Input.GetJoyTouchpadFingers(Device, 0);
                if (fingers.Length == 0) return Vector4.Zero;
                var p = Input.GetJoyTouchpadFingerPosition(Device, 0, fingers[0]);
                return p.X < 0f ? Vector4.Zero : new Vector4(p.X, p.Y, 0f, 1f);
            }
            case CalibrationTarget.Magnetometer:
            {
                var m = Input.GetMagnetometer();
                return new Vector4(m.X, m.Y, m.Z, 0f);
            }
            case CalibrationTarget.Accelerometer:
            {
                if (Device == SourceKey.Handheld)
                {
                    var h = Input.GetAccelerometer();
                    return new Vector4(h.X, h.Y, h.Z, 0f);
                }
                if (!Input.IsJoyMotionSensorsEnabled(Device)) Input.SetJoyMotionSensorsEnabled(Device, true);
                var a = Input.GetJoyAccelerometer(Device);
                return new Vector4(a.X, a.Y, a.Z, 0f);
            }
        }
        if (Target == CalibrationTarget.Gyroscope)
        {
            if (Device == SourceKey.Handheld)
            {
                var h = Input.GetGyroscope();
                return new Vector4(h.X, h.Y, h.Z, 0f);
            }
            if (!Input.IsJoyMotionSensorsEnabled(Device)) Input.SetJoyMotionSensorsEnabled(Device, true);
            var g = Input.GetJoyGyroscope(Device);
            return new Vector4(g.X, g.Y, g.Z, 0f);
        }
        var v = Vector4.Zero;
        for (int i = 0; i < Components; i++) v[i] = Input.GetJoyAxis(Device, (JoyAxis)_axes[i]);
        return v;
    }

    private void SetStage(CalibrationStage stage)
    {
        Stage = stage;
        StageSeconds = 0;
        StageChanged?.Invoke(stage);
    }

    private void ResetRest()
    {
        _restMean = _restM2 = Vector4.Zero;
        _restSamples = 0;
    }

    private void UpdateRest(Vector4 v, double delta)
    {
        if (_restSamples > 0)
        {
            var off = v - _restMean;
            bool moved = false;
            for (int i = 0; i < Components; i++) moved |= Mathf.Abs(off[i]) > StillTolerance;
            if (moved)
            {
                // Touched: start over from this reading.
                RestRestarts++;
                ResetRest();
                StageSeconds = 0;
            }
        }
        _restSamples++;
        var d = v - _restMean;
        _restMean += d / _restSamples;
        var d2 = v - _restMean;
        _restM2 += new Vector4(d.X * d2.X, d.Y * d2.Y, d.Z * d2.Z, d.W * d2.W);
        StageSeconds += Math.Max(0.0, delta);
        if (StageSeconds < RestSeconds) return;

        if (Target == CalibrationTarget.Gyroscope)
        {
            Complete();
            return;
        }
        _min = _max = _restMean;
        if (Target == CalibrationTarget.Touchpad)
        {
            // Only touches count: the range starts empty.
            _min = new Vector4(float.MaxValue, float.MaxValue, 0f, 0f);
            _max = new Vector4(float.MinValue, float.MinValue, 0f, 0f);
        }
        Array.Clear(_sectors);
        Array.Clear(_faces);
        _lightestPress = float.MaxValue;
        SetStage(CalibrationStage.Range);
    }

    private void UpdateRange(Vector4 v, double delta)
    {
        StageSeconds += Math.Max(0.0, delta);
        if (Target == CalibrationTarget.Touchpad)
        {
            if (v.W < 0.5f) return;   // no finger
            _min = new Vector4(Mathf.Min(_min.X, v.X), Mathf.Min(_min.Y, v.Y), 0f, 0f);
            _max = new Vector4(Mathf.Max(_max.X, v.X), Mathf.Max(_max.Y, v.Y), 0f, 0f);
            // Pads often stop short of 0 and 1 (that is what this measures): near the edge counts, not at it.
            var offset = new Vector2(v.X - 0.5f, v.Y - 0.5f) * 2f;
            if (offset.Length() >= TouchpadEdgeRadius)
            {
                float angle = Mathf.PosMod(offset.Angle(), Mathf.Tau);
                _sectors[Math.Min(Sectors - 1, (int)(angle / Mathf.Tau * Sectors))] = true;
            }
            if (AutoFinish && Coverage >= 1f) Complete();
            return;
        }
        _min = new Vector4(Mathf.Min(_min.X, v.X), Mathf.Min(_min.Y, v.Y), Mathf.Min(_min.Z, v.Z), Mathf.Min(_min.W, v.W));
        _max = new Vector4(Mathf.Max(_max.X, v.X), Mathf.Max(_max.Y, v.Y), Mathf.Max(_max.Z, v.Z), Mathf.Max(_max.W, v.W));
        if (Target == CalibrationTarget.Stick)
        {
            var offset = new Vector2(v.X - _restMean.X, v.Y - _restMean.Y);
            if (offset.Length() >= EdgeRadius)
            {
                float angle = Mathf.PosMod(offset.Angle(), Mathf.Tau);
                _sectors[Math.Min(Sectors - 1, (int)(angle / Mathf.Tau * Sectors))] = true;
            }
        }
        if (Target == CalibrationTarget.Accelerometer)
        {
            // A side faces down when gravity lies along one axis (either way).
            for (int i = 0; i < 3; i++)
            {
                if (v[i] >= Gravity * 0.8f) _faces[i * 2] = true;
                if (v[i] <= -Gravity * 0.8f) _faces[i * 2 + 1] = true;
            }
        }
        if (Target == CalibrationTarget.PenPressure && v.X > _restMean.X + StillTolerance) _lightestPress = Mathf.Min(_lightestPress, v.X);
        // A pen finishes with Done: how light and how hard is for the person to judge.
        if (AutoFinish && Target != CalibrationTarget.PenPressure && Coverage >= 1f) Complete();
    }

    private void Complete()
    {
        var noise = _restSamples < 2 ? Vector4.Zero : new Vector4(
            Mathf.Sqrt(_restM2.X / (_restSamples - 1)), Mathf.Sqrt(_restM2.Y / (_restSamples - 1)),
            Mathf.Sqrt(_restM2.Z / (_restSamples - 1)), Mathf.Sqrt(_restM2.W / (_restSamples - 1)));
        bool gyro = Target == CalibrationTarget.Gyroscope;
        // Godot 4.8 calibrates a pad's gyroscope itself (automatically, by default): note it, so it is not corrected twice.
        bool engine = false;
        var engineOffset = Vector3.Zero;
        if (gyro && Device >= 0 && Input.GetConnectedJoypads().Contains(Device))
        {
            engine = Input.IsJoyMotionSensorsAutoCalibrationEnabled(Device) || Input.IsJoyMotionSensorsCalibrated(Device);
            using var calibration = Input.GetJoyMotionSensorsCalibration(Device);
            if (calibration.TryGetValue("gyroscope_offset", out var offset) && offset.VariantType == Variant.Type.Vector3) engineOffset = offset.AsVector3();
        }
        // A touchpad no finger touched has no range (not the empty range's sentinels).
        if (Target == CalibrationTarget.Touchpad && _min.X > _max.X) _min = _max = Vector4.Zero;
        Result = new CalibrationResult(Target, Device, (int[])_axes.Clone(), _restMean, noise,
            gyro ? _restMean : _min, gyro ? _restMean : _max, gyro ? 1f : Coverage, _restSamples)
        {
            LightestPress = _lightestPress == float.MaxValue ? 0f : _lightestPress,
            EngineCalibrates = engine,
            EngineGyroOffset = engineOffset,
        };
        SetStage(CalibrationStage.Done);
    }
}

/// <summary>
/// What a <see cref="CalibrationSession"/> measured, and how to use it: a <see cref="DeviceProfile"/>'s
/// per-axis calibration, a <see cref="CalibrationModifier"/>, a deadzone sized to the measured drift and
/// noise, or the learned state of an adaptive <see cref="DeadzoneModifier"/> or a <see cref="GyroCalibrationModifier"/>.
/// </summary>
public sealed class CalibrationResult
{
    /// <summary>Creates a result (normally made by <see cref="CalibrationSession"/>).</summary>
    public CalibrationResult(CalibrationTarget target, int device, int[] axes, Vector4 rest, Vector4 noise, Vector4 min, Vector4 max, float coverage, long restSamples)
    {
        Target = target;
        Device = device;
        Axes = axes ?? Array.Empty<int>();
        Rest = rest;
        Noise = noise;
        Min = min;
        Max = max;
        Coverage = coverage;
        RestSamples = restSamples;
    }

    /// <summary>What was calibrated.</summary>
    public CalibrationTarget Target { get; }
    /// <summary>The joypad (or custom device) index.</summary>
    public int Device { get; }
    /// <summary>The axis indices, one per component.</summary>
    public int[] Axes { get; }
    /// <summary>The resting value per component (stick drift, a pedal's released value, the wheel centre, the gyroscope bias).</summary>
    public Vector4 Rest { get; }
    /// <summary>The noise at rest (standard deviation) per component.</summary>
    public Vector4 Noise { get; }
    /// <summary>The smallest value reached per component.</summary>
    public Vector4 Min { get; }
    /// <summary>The largest value reached per component.</summary>
    public Vector4 Max { get; }
    /// <summary>How much of the range was covered (0…1).</summary>
    public float Coverage { get; }
    /// <summary>Readings the resting value is averaged from.</summary>
    public long RestSamples { get; }

    private bool OneSided => Target is CalibrationTarget.Trigger or CalibrationTarget.Pedal or CalibrationTarget.PenPressure;

    private bool IsSensor => Target is CalibrationTarget.Gyroscope or CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer;

    /// <summary>How many components the result covers (three for sensors, one for a pen, else one per axis).</summary>
    public int Components => IsSensor ? 3 : Target == CalibrationTarget.PenPressure ? 1 : Target == CalibrationTarget.Touchpad ? 2 : Math.Min(4, Axes.Length);

    /// <summary>A pen: the lightest pressure that registered as a touch (0 when unknown).</summary>
    public float LightestPress { get; init; }

    /// <summary>
    /// A pad's gyroscope that Godot already calibrates (its automatic calibration is on, or it was calibrated):
    /// the bias measured is what remains, and no <see cref="GyroCalibrationModifier"/> should be added on top.
    /// </summary>
    public bool EngineCalibrates { get; init; }

    /// <summary>The gyroscope offset Godot's own calibration holds (rad/s; zero when unknown).</summary>
    public Vector3 EngineGyroOffset { get; init; }

    /// <summary>The middle of the range per axis: an accelerometer's offset, a magnetometer's hard-iron offset.</summary>
    public Vector3 SensorOffset => new((Min.X + Max.X) / 2f, (Min.Y + Max.Y) / 2f, (Min.Z + Max.Z) / 2f);

    /// <summary>
    /// The scale per axis: for an accelerometer, what makes each side read exactly gravity; for a magnetometer,
    /// what makes every axis span the same (soft-iron correction). 1 when the range is not measured.
    /// </summary>
    public Vector3 SensorScale
    {
        get
        {
            if (!RangeMeasured || Target is not (CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer)) return Vector3.One;
            var span = new Vector3(Max.X - Min.X, Max.Y - Min.Y, Max.Z - Min.Z);
            if (Target == CalibrationTarget.Accelerometer)
                return new Vector3(Scale(2f * CalibrationSession.Gravity, span.X), Scale(2f * CalibrationSession.Gravity, span.Y), Scale(2f * CalibrationSession.Gravity, span.Z));
            float average = (span.X + span.Y + span.Z) / 3f;
            return new Vector3(Scale(average, span.X), Scale(average, span.Y), Scale(average, span.Z));
        }
    }

    private static float Scale(float want, float span) => span > 1e-6f ? want / span : 1f;

    /// <summary>
    /// An accelerometer's or magnetometer's correction on a binding: (reading − <see cref="SensorOffset"/>) ×
    /// <see cref="SensorScale"/> per axis, in the sensor's own unit, readings beyond the range turned through included
    /// (not limited). The same as the calibration wizard's preview.
    /// </summary>
    public RemapModifier SensorCorrection()
    {
        var offset = SensorOffset;
        return new RemapModifier { InputMin = offset, InputMax = offset + Vector3.One, OutputMin = Vector3.Zero, OutputMax = SensorScale, Clamp = false };
    }

    /// <summary>The length of the reading at rest: gravity for an accelerometer (about 9.81 m/s²), the field's strength for a magnetometer.</summary>
    public float RestMagnitude => new Vector3(Rest.X, Rest.Y, Rest.Z).Length();

    /// <summary>The axis gravity pointed along at rest (0 X, 1 Y, 2 Z; −1 when not an accelerometer).</summary>
    public int DownAxis
    {
        get
        {
            if (Target != CalibrationTarget.Accelerometer) return -1;
            var a = new Vector3(Mathf.Abs(Rest.X), Mathf.Abs(Rest.Y), Mathf.Abs(Rest.Z));
            return a.X >= a.Y && a.X >= a.Z ? 0 : a.Y >= a.Z ? 1 : 2;
        }
    }

    /// <summary>
    /// Triggers, pedals and pens: where a press should register (0…1 of the travel), above the noise at rest.
    /// For a pen, from the lightest touch that registered.
    /// </summary>
    public float ActivationPoint
    {
        get
        {
            if (!OneSided) return 0f;
            float travel = Mathf.Max(1e-3f, Mathf.Abs(Inverted ? Rest.X - Min.X : Max.X - Rest.X));
            float point = Target == CalibrationTarget.PenPressure && LightestPress > 0f ? (LightestPress - Rest.X) / travel : (MaxNoise * 4f + 0.02f) / travel;
            return Mathf.Clamp(point, 0.02f, 0.5f);
        }
    }

    /// <summary>Triggers and pedals: how far below the activation point a press must fall to release (0…1 of the travel).</summary>
    public float ReleaseHysteresis
    {
        get
        {
            if (!OneSided) return 0f;
            float travel = Mathf.Max(1e-3f, Mathf.Abs(Inverted ? Rest.X - Min.X : Max.X - Rest.X));
            return Mathf.Clamp(MaxNoise * 2f / travel + 0.02f, 0.02f, 0.2f);
        }
    }

    /// <summary>A wheel or axis: the travel to the high end over the travel to the low end (1 = symmetric).</summary>
    public float Asymmetry
    {
        get
        {
            if (Target is not (CalibrationTarget.Wheel or CalibrationTarget.Axis)) return 1f;
            float low = Rest.X - Min.X, high = Max.X - Rest.X;
            return low <= 1e-6f ? 1f : high / low;
        }
    }

    /// <summary>The share of directions a stick must reach before its range corrections are proposed.</summary>
    public const float MinimumCoverage = 0.95f;

    /// <summary>A gyroscope whose noise at rest is above this (rad/s) was moving: its bias is not trusted.</summary>
    public const float GyroStillNoise = 0.03f;

    /// <summary>
    /// Whether the range was measured well enough to correct it: a stick must have reached its edge in
    /// <see cref="MinimumCoverage"/> of the directions. When not, only the centre is corrected (the range stays
    /// nominal, −1…1).
    /// </summary>
    public bool RangeMeasured => Target switch
    {
        CalibrationTarget.Stick => Coverage >= MinimumCoverage,
        CalibrationTarget.Accelerometer => Coverage >= 1f,
        CalibrationTarget.Magnetometer => Coverage >= 0.9f,
        CalibrationTarget.Touchpad => Coverage >= 0.9f && Max.X > Min.X && Max.Y > Min.Y,
        _ => true,
    };

    /// <summary>A gyroscope that moved while its bias was measured: the result is not applied.</summary>
    public bool Rejected => Target == CalibrationTarget.Gyroscope && MaxNoise > GyroStillNoise;

    /// <summary>What to be careful about with this result, or an empty string.</summary>
    public string Warning => Rejected
        ? "The device moved while it should have been still: put it on a flat surface and measure again."
        : !RangeMeasured
            ? Target switch
            {
                CalibrationTarget.Accelerometer => $"Incomplete: {Mathf.RoundToInt(Coverage * 6)} of the six sides faced down; offset and scale need all six.",
                CalibrationTarget.Magnetometer => $"Incomplete: the axes were covered to {Coverage:P0} (needs 90 %); turn it every way.",
                CalibrationTarget.Touchpad => $"Incomplete: the finger reached {Coverage:P0} of the edge (needs 90 %); slide it into every corner.",
                _ => $"Incomplete: the stick reached its edge in {Coverage:P0} of the directions (needs {MinimumCoverage:P0}); only its centre is corrected.",
            }
            : Target == CalibrationTarget.Gyroscope && EngineCalibrates
                ? "Godot already calibrates this pad's gyroscope (its automatic calibration is on): what was measured is what remains. Do not add a GyroCalibrationModifier — it would correct the gyroscope twice."
            : Target == CalibrationTarget.Accelerometer && Mathf.Abs(RestMagnitude - CalibrationSession.Gravity) > 1.5f
                ? $"At rest it read {RestMagnitude:0.##} m/s² rather than about 9.81: it was moving, or its scale is far off."
                : string.Empty;

    /// <summary>For triggers and pedals: pressing moves the reading down from rest (e.g. a pedal resting at 1).</summary>
    public bool Inverted => OneSided && (Rest.X - Min.X) > (Max.X - Rest.X);

    /// <summary>The gyroscope's bias (rad/s) to subtract.</summary>
    public Vector3 GyroBias => Target == CalibrationTarget.Gyroscope ? new Vector3(Rest.X, Rest.Y, Rest.Z) : Vector3.Zero;

    /// <summary>How far a centred control rests from its nominal centre (sticks, wheels, axes; 0 for triggers, pedals and gyroscopes).</summary>
    public float Drift => Target is CalibrationTarget.Stick or CalibrationTarget.Wheel or CalibrationTarget.Axis
        ? (Target == CalibrationTarget.Stick ? new Vector2(Rest.X, Rest.Y).Length() : Mathf.Abs(Rest.X)) : 0f;

    /// <summary>The largest noise at rest of any component.</summary>
    public float MaxNoise => Mathf.Max(Mathf.Max(Noise.X, Noise.Y), Mathf.Max(Noise.Z, Noise.W));

    /// <summary>
    /// A deadzone that hides the measured drift and noise (drift plus four times the noise, plus a small
    /// margin), between 0.03 and 0.4. Triggers and pedals have no drift, so theirs follows the noise alone.
    /// </summary>
    public float SuggestedDeadzone => Mathf.Clamp(Drift + MaxNoise * 4f + 0.02f, 0.03f, 0.4f);

    /// <summary>The (min, centre, max) of one component for <see cref="CalibrationModifier.Map"/> and <see cref="DeviceProfile.AxisCalibration"/>.</summary>
    public Vector3 CalibrationOf(int component)
    {
        float min = Min[component], rest = Rest[component], max = Max[component];
        // Sensors: the middle of the range is the offset (rest is wherever the device lay).
        if (Target is CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer) return RangeMeasured ? new Vector3(min, (min + max) / 2f, max) : new Vector3(-1f, 0f, 1f);
        if (Target == CalibrationTarget.Touchpad) return RangeMeasured ? new Vector3(min, (min + max) / 2f, max) : new Vector3(0f, 0.5f, 1f);
        if (!RangeMeasured) return new Vector3(-1f, rest, 1f);
        if (!OneSided) return new Vector3(min, rest, max);
        // One-sided controls map rest → 0 and the pressed end → ±1; the other side reads 0.
        return Inverted ? new Vector3(min, rest, rest) : new Vector3(rest, rest, max);
    }

    /// <summary>
    /// Writes the calibration into a device profile (per axis, applied to every event of a matching device);
    /// triggers and pedals that read downwards when pressed are also added to its inverted axes, so they read 0…1.
    /// </summary>
    public void ApplyTo(DeviceProfile profile)
    {
        // Device profiles calibrate joypad axes; sensors and pens are calibrated on their bindings (CreateModifiers).
        if (profile == null || IsSensor || Target is CalibrationTarget.PenPressure or CalibrationTarget.Touchpad) return;
        var inverted = new List<int>(profile.InvertedAxes ?? Array.Empty<int>());
        for (int i = 0; i < Axes.Length && i < 4; i++)
        {
            profile.AxisCalibration[Axes[i]] = CalibrationOf(i);
            if (OneSided)
            {
                inverted.Remove(Axes[i]);
                if (Inverted) inverted.Add(Axes[i]);
            }
        }
        profile.InvertedAxes = inverted.ToArray();
    }

    /// <summary>Writes the calibration into a modifier (component order as <see cref="Axes"/>).</summary>
    public void ApplyTo(CalibrationModifier modifier)
    {
        if (modifier == null || Target == CalibrationTarget.Gyroscope) return;
        Vector3 min = modifier.Min, center = modifier.Center, max = modifier.Max;
        for (int i = 0; i < Components && i < 3; i++)
        {
            var c = CalibrationOf(i);
            min[i] = c.X;
            center[i] = c.Y;
            max[i] = c.Z;
        }
        modifier.Min = min;
        modifier.Center = center;
        modifier.Max = max;
    }

    /// <summary>
    /// Modifiers that apply the calibration on a binding: a <see cref="CalibrationModifier"/>, plus a
    /// <see cref="NegateModifier"/> for a trigger or pedal that reads downwards when pressed; a
    /// <see cref="GyroCalibrationModifier"/> for a gyroscope (seed it with <see cref="ApplyTo(GyroCalibrationModifier, ModifierMemory)"/>).
    /// </summary>
    public List<InputModifier> CreateModifiers()
    {
        var list = new List<InputModifier>();
        if (Target == CalibrationTarget.Gyroscope)
        {
            // Godot already calibrates it: a second correction would make it worse.
            if (!EngineCalibrates && !Rejected) list.Add(new GyroCalibrationModifier { StillThreshold = Mathf.Max(0.01f, MaxNoise * 4f) });
            return list;
        }
        if (Target == CalibrationTarget.Touchpad)
        {
            // The edges reached become 0 and 1.
            if (RangeMeasured)
                list.Add(new RemapModifier { InputMin = new Vector3(Min.X, Min.Y, 0f), InputMax = new Vector3(Max.X, Max.Y, 1f), OutputMin = Vector3.Zero, OutputMax = Vector3.One, Clamp = true });
            return list;
        }
        if (Target is CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer)
        {
            // Sensors keep their unit (m/s² stays m/s²): the preview's offset and gain. One whose range was not covered
            // has nothing trustworthy to apply.
            if (RangeMeasured) list.Add(SensorCorrection());
            return list;
        }
        var calibration = new CalibrationModifier();
        ApplyTo(calibration);
        list.Add(calibration);
        if (Inverted) list.Add(new NegateModifier { X = true, Y = false, Z = false, W = false });
        // A pen: touches lighter than the lightest that registered read 0.
        if (Target == CalibrationTarget.PenPressure) list.Add(new DeadzoneModifier { Lower = ActivationPoint });
        return list;
    }

    /// <summary>Sizes a deadzone to the measured drift and noise (<see cref="SuggestedDeadzone"/>).</summary>
    public void ApplyTo(DeadzoneModifier deadzone)
    {
        if (deadzone != null) deadzone.Lower = SuggestedDeadzone;
    }

    /// <summary>
    /// Seeds an adaptive deadzone (<see cref="DeadzoneModifier.Adaptive"/>) with the measured rest point and noise (a
    /// modifier's live memory), and by default stops it learning further. A deadzone that is not adaptive is left
    /// alone. For a user, <see cref="ApplyTo(DeadzoneModifier, InputUser, ActionBinding, EnhancedInputAction, bool)"/>.
    /// </summary>
    public void ApplyTo(DeadzoneModifier modifier, ModifierMemory memory, bool freezeLearning = true)
    {
        if (modifier == null || memory == null || !modifier.Adaptive) return;
        var center = new Vector2(Rest.X, Rest.Y);
        if (center.Length() > modifier.MaxCenterOffset) center = center.Normalized() * modifier.MaxCenterOffset;
        float jitter = Mathf.Max(Noise.X, Noise.Y) * 2f;
        memory.Previous4 = new Vector4(center.X, center.Y, jitter, modifier.RestSeconds);
        memory.Previous = new Vector3(Rest.X, Rest.Y, 0f);
        memory.HasPrevious = true;
        modifier.FreezeLearning = freezeLearning;
    }

    /// <summary>
    /// Seeds a gyroscope calibration with the measured bias (a modifier's live memory). For a user,
    /// <see cref="ApplyTo(GyroCalibrationModifier, InputUser, ActionBinding, EnhancedInputAction)"/>.
    /// </summary>
    public void ApplyTo(GyroCalibrationModifier modifier, ModifierMemory memory)
    {
        if (modifier == null || memory == null || Target != CalibrationTarget.Gyroscope || Rejected || EngineCalibrates) return;
        memory.Previous = GyroBias;
        memory.HasPrevious = true;
        modifier.StillThreshold = Mathf.Max(modifier.StillThreshold, MaxNoise * 4f);
    }

    /// <summary>
    /// Seeds the adaptive deadzone of a user's binding (its live memory: <see cref="InputUserDiagnostics.GetModifierMemory"/>
    /// gives only a copy). False when there was nothing to seed (no such modifier in the binding, a deadzone that is not
    /// adaptive).
    /// </summary>
    /// <exception cref="ObjectDisposedException">The user is closed.</exception>
    public bool ApplyTo(DeadzoneModifier modifier, InputUser user, ActionBinding binding, EnhancedInputAction action = null, bool freezeLearning = true)
    {
        if (modifier == null || !modifier.Adaptive || LiveMemory(user, binding, modifier, action) is not { } memory) return false;
        ApplyTo(modifier, memory, freezeLearning);
        return true;
    }

    /// <summary>
    /// Seeds the gyroscope calibration of a user's binding with the measured bias (its live memory). False when nothing
    /// was seeded (not a gyroscope result, rejected, calibrated by the engine, or no such modifier in the binding).
    /// </summary>
    /// <exception cref="ObjectDisposedException">The user is closed.</exception>
    public bool ApplyTo(GyroCalibrationModifier modifier, InputUser user, ActionBinding binding, EnhancedInputAction action = null)
    {
        if (modifier == null || Target != CalibrationTarget.Gyroscope || Rejected || EngineCalibrates) return false;
        if (LiveMemory(user, binding, modifier, action) is not { } memory) return false;
        ApplyTo(modifier, memory);
        return true;
    }

    // Seeding changes what the user reads: like any change, it needs an open user.
    private static ModifierMemory LiveMemory(InputUser user, ActionBinding binding, InputModifier modifier, EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(binding);
        if (!user.IsOpen || user.State.Runtime is not { } runtime) throw new ObjectDisposedException(nameof(InputUser), "The user is closed.");
        return runtime.GetModifierMemory(binding, modifier, action);
    }

    /// <summary>A short report of the measurement.</summary>
    public override string ToString()
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{Target} ({(Device == SourceKey.Handheld ? "this device" : $"device {Device}")}");
        if (Axes.Length > 0) text.Append(", axes ").Append(string.Join("/", Axes));
        text.Append("): ");
        if (Target == CalibrationTarget.Gyroscope)
            return text.Append($"bias ({Fmt.Num(Rest.X, Fmt.Brief)}, {Fmt.Num(Rest.Y, Fmt.Brief)}, {Fmt.Num(Rest.Z, Fmt.Brief)}) rad/s, noise {Fmt.Num(MaxNoise, Fmt.Brief)}{(Rejected ? " — rejected: it moved" : "")}{(EngineCalibrates ? " — Godot calibrates it already" : "")}").ToString();
        if (Target == CalibrationTarget.Touchpad && Max.X <= Min.X && Max.Y <= Min.Y)
            return text.Append("no touches measured — incomplete").ToString();
        if (Target == CalibrationTarget.Touchpad)
            return text.Append($"reached x {Fmt.Num(Min.X, Fmt.Brief)}…{Fmt.Num(Max.X, Fmt.Brief)}, y {Fmt.Num(Min.Y, Fmt.Brief)}…{Fmt.Num(Max.Y, Fmt.Brief)}, coverage {Coverage:P0}{(RangeMeasured ? "" : " — incomplete")}").ToString();
        if (Target is CalibrationTarget.Accelerometer or CalibrationTarget.Magnetometer)
        {
            var o = SensorOffset;
            var k = SensorScale;
            text.Append($"offset ({Fmt.Num(o.X, Fmt.Brief)}, {Fmt.Num(o.Y, Fmt.Brief)}, {Fmt.Num(o.Z, Fmt.Brief)}), scale ({Fmt.Num(k.X, Fmt.Brief)}, {Fmt.Num(k.Y, Fmt.Brief)}, {Fmt.Num(k.Z, Fmt.Brief)}), at rest {Fmt.Num(RestMagnitude, Fmt.Brief)}, coverage {Coverage:P0}");
            if (!RangeMeasured) text.Append(" — incomplete");
            return text.ToString();
        }
        if (Target == CalibrationTarget.PenPressure)
            return text.Append($"lightest touch {Fmt.Num(LightestPress, Fmt.Brief)}, hardest {Fmt.Num(Max.X, Fmt.Brief)}, activation {Fmt.Num(ActivationPoint, Fmt.Brief)}").ToString();
        text.Append($"rest {Fmt.Num(Rest.X, Fmt.Brief)}{(Axes.Length > 1 ? $"/{Fmt.Num(Rest.Y, Fmt.Brief)}" : "")}, range {Fmt.Num(Min.X, Fmt.Brief)}…{Fmt.Num(Max.X, Fmt.Brief)}");
        if (Axes.Length > 1) text.Append($" / {Fmt.Num(Min.Y, Fmt.Brief)}…{Fmt.Num(Max.Y, Fmt.Brief)}");
        text.Append($", noise {Fmt.Num(MaxNoise, Fmt.Brief)}, coverage {Coverage:P0}");
        if (Target is CalibrationTarget.Stick or CalibrationTarget.Wheel or CalibrationTarget.Axis) text.Append($", drift {Fmt.Num(Drift, Fmt.Brief)}, suggested deadzone {Fmt.Num(SuggestedDeadzone, Fmt.Brief)}");
        if (Target is CalibrationTarget.Trigger or CalibrationTarget.Pedal) text.Append($", activation {Fmt.Num(ActivationPoint, Fmt.Brief)}, release hysteresis {Fmt.Num(ReleaseHysteresis, Fmt.Brief)}");
        if (Target == CalibrationTarget.Wheel) text.Append($", asymmetry {Fmt.Num(Asymmetry, Fmt.Brief)}");
        if (Inverted) text.Append(", reads downwards when pressed");
        if (!RangeMeasured) text.Append(" — incomplete: centre only");
        return text.ToString();
    }
}
