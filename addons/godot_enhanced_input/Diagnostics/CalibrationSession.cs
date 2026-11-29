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
/// frame with <see cref="Update"/> (or <see cref="UpdateFromJoypad"/> / <see cref="UpdateFromPlayer"/>); the
/// <see cref="Result"/> is applied to a <see cref="DeviceProfile"/>, a <see cref="CalibrationModifier"/>, a
/// deadzone, an <see cref="AdaptiveDeadzoneModifier"/> or a <see cref="GyroCalibrationModifier"/>.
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
            CalibrationTarget.Gyroscope => Array.Empty<int>(),
            _ => new[] { (int)JoyAxis.LeftX },
        };
    }

    /// <summary>What is calibrated.</summary>
    public CalibrationTarget Target { get; }
    /// <summary>The joypad (or custom device) index.</summary>
    public int Device { get; }
    /// <summary>The axis indices read, one per component.</summary>
    public IReadOnlyList<int> Axes => _axes;
    /// <summary>How many components the control has.</summary>
    public int Components => Target == CalibrationTarget.Gyroscope ? 3 : Math.Min(4, _axes.Length);

    /// <summary>How long the control must rest, unmoved, for the resting value.</summary>
    public double RestSeconds { get; set; } = 1.5;
    /// <summary>Moving further than this from the resting average restarts the rest step (axis units; rad/s for the gyroscope).</summary>
    public float StillTolerance { get; set; } = 0.08f;
    /// <summary>How far from rest a stick must be pushed (towards its edge) for a direction to count as covered.</summary>
    public float EdgeRadius { get; set; } = 0.85f;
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
            _ => "Leave the control at rest.",
        },
        CalibrationStage.Range => Target switch
        {
            CalibrationTarget.Stick => "Rotate the stick slowly around its edge.",
            CalibrationTarget.Trigger => "Squeeze the trigger all the way, then let go.",
            CalibrationTarget.Wheel => "Turn the wheel to full lock both ways, then centre it.",
            CalibrationTarget.Pedal => "Press the pedal all the way down, then let go.",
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
                    int n = 0;
                    foreach (var s in _sectors) if (s) n++;
                    return n / (float)Sectors;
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

    /// <summary>Reads the control from a player's raw input (joypad axes, or the motion sensor) and feeds it.</summary>
    public void UpdateFromPlayer(InputPlayer player, double delta)
    {
        if (player != null) Update(ReadPlayer(player), delta);
    }

    /// <summary>The control's current reading from a player's raw input (a player's device profile is already applied there).</summary>
    public Vector4 ReadPlayer(InputPlayer player)
    {
        if (player == null) return Vector4.Zero;
        if (Target == CalibrationTarget.Gyroscope) return player.Raw.GetCurrent(SourceKey.ForMotion(MotionSensor.Gyroscope, Device));
        var v = Vector4.Zero;
        for (int i = 0; i < Components; i++) v[i] = player.Raw.GetCurrent(SourceKey.ForJoyAxis((JoyAxis)_axes[i], Device)).X;
        return v;
    }

    /// <summary>The control's current reading from Godot's <c>Input</c>.</summary>
    public Vector4 ReadJoypad()
    {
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
        Array.Clear(_sectors);
        SetStage(CalibrationStage.Range);
    }

    private void UpdateRange(Vector4 v, double delta)
    {
        StageSeconds += Math.Max(0.0, delta);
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
        if (AutoFinish && Coverage >= 1f) Complete();
    }

    private void Complete()
    {
        var noise = _restSamples < 2 ? Vector4.Zero : new Vector4(
            Mathf.Sqrt(_restM2.X / (_restSamples - 1)), Mathf.Sqrt(_restM2.Y / (_restSamples - 1)),
            Mathf.Sqrt(_restM2.Z / (_restSamples - 1)), Mathf.Sqrt(_restM2.W / (_restSamples - 1)));
        bool gyro = Target == CalibrationTarget.Gyroscope;
        Result = new CalibrationResult(Target, Device, (int[])_axes.Clone(), _restMean, noise,
            gyro ? _restMean : _min, gyro ? _restMean : _max, gyro ? 1f : Coverage, _restSamples);
        SetStage(CalibrationStage.Done);
    }
}

/// <summary>
/// What a <see cref="CalibrationSession"/> measured, and how to use it: a <see cref="DeviceProfile"/>'s
/// per-axis calibration, a <see cref="CalibrationModifier"/>, a deadzone sized to the measured drift and
/// noise, or the learned state of an <see cref="AdaptiveDeadzoneModifier"/> or a <see cref="GyroCalibrationModifier"/>.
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

    private bool OneSided => Target is CalibrationTarget.Trigger or CalibrationTarget.Pedal;

    /// <summary>The share of directions a stick must reach before its range corrections are proposed.</summary>
    public const float MinimumCoverage = 0.95f;

    /// <summary>A gyroscope whose noise at rest is above this (rad/s) was moving: its bias is not trusted.</summary>
    public const float GyroStillNoise = 0.03f;

    /// <summary>
    /// Whether the range was measured well enough to correct it: a stick must have reached its edge in
    /// <see cref="MinimumCoverage"/> of the directions. When not, only the centre is corrected (the range stays
    /// nominal, −1…1).
    /// </summary>
    public bool RangeMeasured => Target != CalibrationTarget.Stick || Coverage >= MinimumCoverage;

    /// <summary>A gyroscope that moved while its bias was measured: the result is not applied.</summary>
    public bool Rejected => Target == CalibrationTarget.Gyroscope && MaxNoise > GyroStillNoise;

    /// <summary>What to be careful about with this result, or an empty string.</summary>
    public string Warning => Rejected
        ? "The device moved while it should have been still: put it on a flat surface and measure again."
        : !RangeMeasured
            ? $"Incomplete: the stick reached its edge in {Coverage:P0} of the directions (needs {MinimumCoverage:P0}); only its centre is corrected."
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
        if (profile == null || Target == CalibrationTarget.Gyroscope) return;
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
        for (int i = 0; i < Axes.Length && i < 3; i++)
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
            list.Add(new GyroCalibrationModifier { StillThreshold = Mathf.Max(0.01f, MaxNoise * 4f) });
            return list;
        }
        var calibration = new CalibrationModifier();
        ApplyTo(calibration);
        list.Add(calibration);
        if (Inverted) list.Add(new NegateModifier { X = true, Y = false, Z = false, W = false });
        return list;
    }

    /// <summary>Sizes a deadzone to the measured drift and noise (<see cref="SuggestedDeadzone"/>).</summary>
    public void ApplyTo(DeadzoneModifier deadzone)
    {
        if (deadzone != null) deadzone.Lower = SuggestedDeadzone;
    }

    /// <summary>
    /// Seeds an adaptive deadzone with the measured rest point and noise (the memory from
    /// <see cref="InputPlayer.GetModifierMemory"/>), and by default stops it learning further.
    /// </summary>
    public void ApplyTo(AdaptiveDeadzoneModifier modifier, ModifierMemory memory, bool freezeLearning = true)
    {
        if (modifier == null || memory == null) return;
        var center = new Vector2(Rest.X, Rest.Y);
        if (center.Length() > modifier.MaxCenterOffset) center = center.Normalized() * modifier.MaxCenterOffset;
        float jitter = Mathf.Max(Noise.X, Noise.Y) * 2f;
        memory.Previous4 = new Vector4(center.X, center.Y, jitter, modifier.RestSeconds);
        memory.Previous = new Vector3(Rest.X, Rest.Y, 0f);
        memory.HasPrevious = true;
        modifier.FreezeLearning = freezeLearning;
    }

    /// <summary>Seeds a gyroscope calibration with the measured bias (the memory from <see cref="InputPlayer.GetModifierMemory"/>).</summary>
    public void ApplyTo(GyroCalibrationModifier modifier, ModifierMemory memory)
    {
        if (modifier == null || memory == null || Target != CalibrationTarget.Gyroscope || Rejected) return;
        memory.Previous = GyroBias;
        memory.HasPrevious = true;
        modifier.StillThreshold = Mathf.Max(modifier.StillThreshold, MaxNoise * 4f);
    }

    private static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>A short report of the measurement.</summary>
    public override string ToString()
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{Target} ({(Device == SourceKey.Handheld ? "this device" : $"device {Device}")}");
        if (Axes.Length > 0) text.Append(", axes ").Append(string.Join("/", Axes));
        text.Append("): ");
        if (Target == CalibrationTarget.Gyroscope)
            return text.Append($"bias ({F(Rest.X)}, {F(Rest.Y)}, {F(Rest.Z)}) rad/s, noise {F(MaxNoise)}{(Rejected ? " — rejected: it moved" : "")}").ToString();
        text.Append($"rest {F(Rest.X)}{(Axes.Length > 1 ? $"/{F(Rest.Y)}" : "")}, range {F(Min.X)}…{F(Max.X)}");
        if (Axes.Length > 1) text.Append($" / {F(Min.Y)}…{F(Max.Y)}");
        text.Append($", noise {F(MaxNoise)}, coverage {Coverage:P0}");
        if (Target is CalibrationTarget.Stick or CalibrationTarget.Wheel or CalibrationTarget.Axis) text.Append($", drift {F(Drift)}, suggested deadzone {F(SuggestedDeadzone)}");
        if (Inverted) text.Append(", reads downwards when pressed");
        if (!RangeMeasured) text.Append(" — incomplete: centre only");
        return text.ToString();
    }
}
