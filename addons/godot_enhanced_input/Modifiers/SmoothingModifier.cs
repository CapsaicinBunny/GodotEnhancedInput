using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>How <see cref="SmoothingModifier"/> smooths.</summary>
public enum SmoothingMode
{
    /// <summary>The average of the last <see cref="SmoothingModifier.Samples"/> ticks.</summary>
    Average,
    /// <summary>Moves towards the input at <see cref="SmoothingModifier.Rate"/> per second (exponential: a low-pass filter).</summary>
    Exponential,
    /// <summary>The median of the last <see cref="SmoothingModifier.Samples"/> ticks, per component: single spikes are ignored.</summary>
    Median,
    /// <summary>Follows the input at most <see cref="SmoothingModifier.MaxRate"/> units per second (a slew limit).</summary>
    RateLimit,
    /// <summary>
    /// Only the fast part: the input minus its slow drift (followed at <see cref="SmoothingModifier.Rate"/> per second, as in
    /// Exponential), so a bias that creeps in fades away. A value held still fades to zero.
    /// </summary>
    HighPass,
    /// <summary>
    /// Steady when the input moves slowly, quick when it moves fast: an exponential follow whose speed rises with the
    /// input's speed (a "1€ filter": <see cref="SmoothingModifier.MinCutoff"/>, <see cref="SmoothingModifier.SpeedResponse"/>).
    /// For pointers, aim and tracked values: no jitter at rest, no lag in a quick move.
    /// </summary>
    Adaptive,
}

/// <summary>
/// Smooths a value over time: an average or the median of the last few ticks, an exponential follow, a rate limit,
/// a high-pass (the drift taken out), or an adaptive follow. Rotations (quaternion actions, a pose's rotation, a ray's
/// direction, a 2D pose's heading) are followed along the shortest arc: at <see cref="Rate"/> per second, or turning at
/// most <see cref="MaxRate"/> radians per second in RateLimit mode. <see cref="Predict"/> looks ahead by the output's
/// estimated velocity, making up for the lag smoothing adds (values, not rotations). Memory is kept per binding and user.
/// </summary>
[Tool]
[BuiltInStage("Smoothing", "Average, median, low-pass, rate limit, high-pass or adaptive (1€); rotations too; can predict.")]
public partial class SmoothingModifier : InputModifier
{
    [IgnoreMember]
    private SmoothingMode _mode = SmoothingMode.Average;

    /// <summary>How it smooths.</summary>
    [Export]
    public SmoothingMode Mode
    {
        get => _mode;
        set { _mode = value; NotifyPropertyListChanged(); }
    }

    /// <summary>Number of final tick samples averaged, or whose median is taken (Average, Median).</summary>
    [Export(PropertyHint.Range, "1,60,1")] public int Samples { get; set; } = 4;

    /// <summary>
    /// How quickly the output catches up, per second (Exponential; HighPass: how quickly the drift is followed; rotations
    /// in every mode but RateLimit). Higher is snappier.
    /// </summary>
    [Export(PropertyHint.Range, "0.1,60,0.1,or_greater")] public float Rate { get; set; } = 12f;

    /// <summary>The most the output changes per second (RateLimit): units for values, radians for rotations.</summary>
    [Export(PropertyHint.Range, "0,100,0.01,or_greater")] public float MaxRate { get; set; } = 2f;

    /// <summary>
    /// RateLimit, values: the most the output changes per second on its way back towards the centre (0: <see cref="MaxRate"/>,
    /// the same both ways). <see cref="MaxRate"/> is then the rise. Keyboard steering: rise 3.33 (full lock in 0.3 s),
    /// return 10 (centred in 0.1 s). Going straight from one side to the other, the output first returns to the centre at
    /// this rate, then rises on the other side at <see cref="MaxRate"/>, within the same step.
    /// </summary>
    [Export(PropertyHint.Range, "0,100,0.01,or_greater")] public float ReturnRate { get; set; }

    /// <summary>How much an input at rest is smoothed (Adaptive): its cutoff, in Hz. Lower is steadier and slower.</summary>
    [Export(PropertyHint.Range, "0.01,30,0.01,or_greater,suffix:Hz")] public float MinCutoff { get; set; } = 1f;

    /// <summary>How much faster the output follows as the input speeds up (Adaptive). Higher: less lag in quick moves.</summary>
    [Export(PropertyHint.Range, "0,10,0.001,or_greater")] public float SpeedResponse { get; set; } = 0.5f;

    /// <summary>
    /// Look ahead this many seconds: the output moves on by its estimated velocity (smoothed), making up for the lag of
    /// smoothing — for tracked hands and pointers. 0: off. Not for HighPass or rotations.
    /// </summary>
    [Export(PropertyHint.Range, "0,0.5,0.005,or_greater,suffix:s")] public float Predict { get; set; }

    // What a smoothing keeps besides ModifierMemory's own fields: the median's scratch and the prediction's estimate.
    private sealed class State
    {
        public float[] Scratch;
        public Vector3 LastOutput;
        public Vector3 Velocity;
        public bool HasOutput;
    }

    private static State StateOf(ModifierMemory memory)
    {
        var state = memory.GetCustom<State>();
        return state;
    }

    /// <inheritdoc/>
    internal override Vector3 ApplyXyz(Vector3 value, in ModifierContext context)
    {
        value = ModifierMath.Finite(value);   // a broken sample counts as zero, so it never stays in the memory
        var memory = context.Memory;
        bool sampled = _mode is SmoothingMode.Average or SmoothingMode.Median;
        if (sampled && !context.IsFrameSample)
            return memory.SampleCount == 0 ? Vector3.Zero : new Vector3(memory.Previous4.X, memory.Previous4.Y, memory.Previous4.Z);

        float dt = (float)(sampled ? context.FrameDelta : context.Delta);
        var smoothed = Smooth(value, memory, dt);
        float predict = ModifierMath.FiniteOr(Predict, 0f);
        if (predict > 0f && _mode != SmoothingMode.HighPass)
        {
            // Smooth the output velocity before using it to predict the next value.
            var state = StateOf(memory);
            if (state.HasOutput && dt > 0f) state.Velocity = state.Velocity.Lerp((smoothed - state.LastOutput) / dt, Alpha(2f, dt));
            state.LastOutput = smoothed;
            state.HasOutput = true;
            smoothed += state.Velocity * predict;
        }

        if (sampled) memory.Previous4 = new Vector4(smoothed.X, smoothed.Y, smoothed.Z, 0f);
        return smoothed;
    }

    private Vector3 Smooth(Vector3 value, ModifierMemory memory, float dt)
    {
        switch (_mode)
        {
            case SmoothingMode.Exponential:
            case SmoothingMode.HighPass:
            {
                if (!memory.HasPrevious)
                {
                    memory.Previous = value;
                    memory.HasPrevious = true;
                    return _mode == SmoothingMode.HighPass ? Vector3.Zero : value;
                }
                memory.Previous = memory.Previous.Lerp(value, 1f - Mathf.Exp(-Rate * dt));
                return _mode == SmoothingMode.HighPass ? value - memory.Previous : memory.Previous;
            }
            case SmoothingMode.RateLimit:
                if (!memory.HasPrevious)
                {
                    memory.Previous = value;
                    memory.HasPrevious = true;
                    return value;
                }
                memory.Previous = Slew(memory.Previous, value, dt);
                return memory.Previous;
            case SmoothingMode.Adaptive:
                return Adaptive(value, memory, dt);
        }

        // Average and Median keep a ring of the last samples.
        int samples = Mathf.Max(1, Samples);
        if (memory.Samples == null || memory.Samples.Length != samples)
        {
            memory.Samples = new Vector3[samples];
            memory.SampleCount = 0;
            memory.SampleIndex = 0;
        }
        memory.Samples[memory.SampleIndex] = value;
        memory.SampleIndex = (memory.SampleIndex + 1) % samples;
        if (memory.SampleCount < samples) memory.SampleCount++;

        if (_mode == SmoothingMode.Median)
        {
            var state = StateOf(memory);
            if (state.Scratch == null || state.Scratch.Length != samples) state.Scratch = new float[samples];
            return new Vector3(Median(memory, state.Scratch, 0), Median(memory, state.Scratch, 1), Median(memory, state.Scratch, 2));
        }
        var sum = Vector3.Zero;
        for (int i = 0; i < memory.SampleCount; i++) sum += memory.Samples[i];
        return sum / memory.SampleCount;
    }

    private static float Median(ModifierMemory memory, float[] scratch, int component)
    {
        int count = memory.SampleCount;
        for (int i = 0; i < count; i++) scratch[i] = memory.Samples[i][component];
        Array.Sort(scratch, 0, count);
        return count % 2 == 1 ? scratch[count / 2] : 0.5f * (scratch[count / 2 - 1] + scratch[count / 2]);
    }

    // The 1€ filter: an exponential follow whose cutoff rises with the (smoothed) speed of the input.
    private Vector3 Adaptive(Vector3 value, ModifierMemory memory, float dt)
    {
        if (!memory.HasPrevious)
        {
            // Starts where the input is, at rest.
            memory.Previous4 = Vector4.Zero;
            memory.Previous = value;
            memory.HasPrevious = true;
            return value;
        }
        // No time passed (an input event within the frame): the output stays; it follows once time passes.
        if (dt <= 0f) return memory.Previous;
        var speed = (value - memory.Previous) / dt;
        var smoothedSpeed = new Vector3(memory.Previous4.X, memory.Previous4.Y, memory.Previous4.Z).Lerp(speed, Alpha(1f, dt));
        memory.Previous4 = new Vector4(smoothedSpeed.X, smoothedSpeed.Y, smoothedSpeed.Z, 0f);
        float cutoff = Mathf.Max(0.0001f, MinCutoff) + Mathf.Max(0f, SpeedResponse) * smoothedSpeed.Length();
        memory.Previous = memory.Previous.Lerp(value, Alpha(cutoff, dt));
        return memory.Previous;
    }

    [IgnoreMember]
    private static float Alpha(float cutoff, float dt) => 1f / (1f + 1f / (Mathf.Tau * cutoff * dt));

    /// <inheritdoc/>
    public override Vector4 Apply(Vector4 value, in ModifierContext context)
    {
        if (context.Kind != ActionValueKind.Quaternion) return base.Apply(value, context);
        // A rotation: followed along the shortest arc.
        var memory = context.Memory;
        value = ModifierMath.Finite(value);
        if (value == Vector4.Zero)
        {
            memory.HasPrevious = false;
            return value;
        }
        var target = ActionValue.ToQuaternion(value);
        if (!memory.HasPrevious)
        {
            memory.HasPrevious = true;
            memory.Previous4 = ActionValue.FromQuaternion(target);
            // HighPass: no fast part yet, as for values (the first sample is all drift).
            return _mode == SmoothingMode.HighPass ? ActionValue.FromQuaternion(Quaternion.Identity) : memory.Previous4;
        }
        var previous = ActionValue.ToQuaternion(memory.Previous4);
        float dt = (float)context.Delta;
        float weight;
        if (_mode == SmoothingMode.RateLimit)
        {
            float angle = previous.AngleTo(target);
            float step = Mathf.Max(0f, MaxRate) * dt;
            weight = angle <= step || angle <= 1e-6f ? 1f : step / angle;
        }
        else weight = 1f - Mathf.Exp(-Rate * dt);
        var drift = previous.Slerp(target, Mathf.Clamp(weight, 0f, 1f)).Normalized();
        memory.Previous4 = ActionValue.FromQuaternion(drift);
        // HighPass: the turn from the slowly followed drift to the input (identity once the input is held still).
        return _mode == SmoothingMode.HighPass ? ActionValue.FromQuaternion((target * drift.Inverse()).Normalized()) : memory.Previous4;
    }

    // RateLimit: towards the target at MaxRate, or at ReturnRate while heading back to the centre (crossing it: back to the
    // centre first, then out on the other side with the time left).
    [IgnoreMember]
    private Vector3 Slew(Vector3 current, Vector3 target, float dt)
    {
        float rise = Mathf.Max(0f, MaxRate);
        float back = ReturnRate > 0f ? ReturnRate : rise;
        if (back == rise || dt <= 0f) return current.MoveToward(target, rise * dt);
        float time = dt;
        if (current != Vector3.Zero && current.Dot(target) < 0f)
        {
            float toCentre = current.Length();
            if (back * time < toCentre) return current.MoveToward(Vector3.Zero, back * time);
            time -= toCentre / back;
            current = Vector3.Zero;
        }
        float rate = target.LengthSquared() < current.LengthSquared() ? back : rise;
        return current.MoveToward(target, rate * time);
    }

    /// <inheritdoc/>
    public override ValueField SupportedFieldsFor(ActionValueKind kind) => kind switch
    {
        ActionValueKind.Pose3D => ValueField.Position | ValueField.Rotation | ValueField.Velocity | ValueField.AngularVelocity,
        ActionValueKind.Pose2D => ValueField.Position | ValueField.Heading | ValueField.Velocity | ValueField.AngularVelocity,
        ActionValueKind.Ray3D => ValueField.Origin | ValueField.Direction,
        ActionValueKind.TouchContact => ValueField.Position | ValueField.Velocity | ValueField.Pressure,
        ActionValueKind.PenSample => ValueField.Position | ValueField.Pressure,   // a pen sample has no velocity
        _ => base.SupportedFieldsFor(kind),
    };

    /// <inheritdoc/>
    [IgnoreMember]
    protected override ValueField StructuredFields => ValueField.Position | ValueField.Rotation | ValueField.Heading | ValueField.Direction
        | ValueField.Origin | ValueField.Velocity | ValueField.AngularVelocity | ValueField.Pressure;

    /// <inheritdoc/>
    public override bool TreatsAsRotation(ValueField field) => field is ValueField.Rotation or ValueField.Heading or ValueField.Direction;

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        bool shown = property["name"].AsString() switch
        {
            nameof(Samples) => _mode is SmoothingMode.Average or SmoothingMode.Median,
            nameof(Rate) => _mode != SmoothingMode.RateLimit,   // rotations follow it in Average, Median and Adaptive too
            nameof(MaxRate) or nameof(ReturnRate) => _mode == SmoothingMode.RateLimit,
            nameof(MinCutoff) or nameof(SpeedResponse) => _mode == SmoothingMode.Adaptive,
            nameof(Predict) => _mode != SmoothingMode.HighPass,
            _ => true,
        };
        PropertyVisibility.ShowIf(property, shown);
    }
}
