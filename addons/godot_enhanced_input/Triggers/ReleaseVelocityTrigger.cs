using Godot;

namespace GodotEnhancedInput;

/// <summary>What a <see cref="ReleaseVelocityTrigger"/> measures.</summary>
public enum VelocityMeasure
{
    /// <summary>The value is a position (a stick, a pointer or touch position): speed is how fast it changes.</summary>
    Position,
    /// <summary>The value is already movement per tick (mouse motion, a touch drag): speed is its size per second.</summary>
    Motion,
}

/// <summary>
/// Triggered for one tick on release if the value was moving fast just before — throwing, flinging,
/// flick-to-scroll, a swipe that must be quick. The speed is the fastest seen during the last
/// <see cref="WindowSeconds"/> before the release (so slowing down at the very end does not spoil a throw,
/// but a fast move followed by a pause does not count); a slow release cancels. Ongoing while actuated.
/// Movement is kept as timestamped samples, so evaluation steps in which no time passes still add their
/// movement to the next sample. Measuring <see cref="VelocityMeasure.Motion"/>, the release is the motion stopping for
/// longer than <see cref="ReleaseGraceSeconds"/> (it is reported then), and the window is the time before it stopped.
/// </summary>
[Tool]
[BuiltInStage("Motion and pointing", "On release, if it was moving fast (a throw, a fling).")]
public partial class ReleaseVelocityTrigger : InputTrigger
{
    /// <summary>The slowest release that counts, in value units per second (stick: 1 = full travel in a second; pointer: pixels per second).</summary>
    [Export(PropertyHint.Range, "0,10000,0.1,or_greater")] public float MinSpeed { get; set; } = 4f;

    /// <summary>How far back before the release the speed is looked for.</summary>
    [Export(PropertyHint.Range, "0.01,1,0.01,suffix:s")] public float WindowSeconds { get; set; } = 0.1f;

    /// <summary>Whether the value is a position or per-tick movement.</summary>
    [Export] public VelocityMeasure Measure { get; set; } = VelocityMeasure.Position;

    /// <summary>
    /// Motion: how long the motion may stop before it counts as a release. A mouse or touch screen reports less often
    /// than a fast frame rate, so some frames of a drag have no motion; within this time they are a pause, not the end.
    /// </summary>
    [Help("Motion: how long the motion may stop before it counts as let go (frames with no motion within a drag at high frame rates).")]
    [Export(PropertyHint.Range, "0,0.5,0.005,or_greater,suffix:s")] public float ReleaseGraceSeconds { get; set; } = 0.05f;

    // The fastest speeds of the last WindowSeconds, each sample covering [Time - span, Time]. The queue keeps only samples
    // no later one beats, so speeds fall from its front to its back and the first one still inside the window is the
    // fastest there; its length follows the window and the movement, never the input rate.
    private sealed class Samples
    {
        private readonly System.Collections.Generic.List<(double Time, double Speed)> _queue = new();
        private int _start;
        public double Clock;           // seconds since the press
        public double PendingSpan;     // time since the last sample
        public Vector3 PendingMotion;  // motion values seen since the last sample
        public Vector3 LastPosition;
        public bool Active;            // Motion: a movement under way (pauses within the grace time included)
        public double Paused;          // Motion: seconds without motion so far

        public void Clear()
        {
            _queue.Clear();
            _start = 0;
            Clock = PendingSpan = Paused = 0;
            PendingMotion = Vector3.Zero;
        }

        public void Add(double time, double speed, double since)
        {
            while (_queue.Count > _start && _queue[^1].Speed <= speed) _queue.RemoveAt(_queue.Count - 1);
            _queue.Add((time, speed));
            Expire(since);
        }

        public double FastestSince(double since)
        {
            Expire(since);
            return _start < _queue.Count ? _queue[_start].Speed : 0;
        }

        private void Expire(double since)
        {
            while (_start < _queue.Count && _queue[_start].Time < since) _start++;
            if (_start >= 32 && _start * 2 >= _queue.Count)
            {
                _queue.RemoveRange(0, _start);
                _start = 0;
            }
        }
    }

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var s = context.Memory.GetCustom<Samples>();
        bool motion = Measure == VelocityMeasure.Motion;
        // Motion: a frame without motion within the grace time is a pause in the same movement, not a release (at a
        // frame rate above the input's own, every other frame has none), so the movement keeps its own flag.
        bool active = motion ? s.Active : wasActuated;

        if (actuated && !active)
        {
            s.Clear();
            s.Active = true;
            s.LastPosition = context.Value;
            if (motion)
            {
                // The first frame's motion counts: it happened over this evaluation's time.
                if (context.Delta > 0) s.Add(0, context.Value.Length() / context.Delta, double.NegativeInfinity);
                else s.PendingMotion = context.Value;
            }
            return TriggerPhase.Ongoing;
        }
        if (!actuated && !active) return TriggerPhase.Idle;

        // Time passes for every evaluation, the release included, so old movement expires.
        s.Clock += context.Delta;
        s.PendingSpan += context.Delta;
        if (actuated)
        {
            s.Paused = 0;
            if (motion) s.PendingMotion += context.Value;
            if (s.PendingSpan > 0)
            {
                double distance = motion
                    ? s.PendingMotion.Length()
                    : (context.Value - s.LastPosition).Length();
                s.Add(s.Clock, distance / s.PendingSpan, s.Clock - WindowSeconds - TimeEpsilon);
                s.PendingSpan = 0;
                s.PendingMotion = Vector3.Zero;
                s.LastPosition = context.Value;
            }
            // No time passed: the movement waits for the next sample instead of being lost.
            return TriggerPhase.Ongoing;
        }

        if (motion)
        {
            s.Paused += context.Delta;
            if (s.Paused <= System.Math.Max(0f, ReleaseGraceSeconds) + TimeEpsilon) return TriggerPhase.Ongoing;
        }
        // The window is the time before the movement stopped (for motion, before the pause began).
        bool fast = s.FastestSince(s.Clock - s.Paused - WindowSeconds - TimeEpsilon) >= MinSpeed;
        s.Clear();
        s.Active = false;
        return fast ? TriggerPhase.Triggered : TriggerPhase.Idle;
    }

    /// <inheritdoc/>
    public override bool SupportsFieldTargeting => true;
}
