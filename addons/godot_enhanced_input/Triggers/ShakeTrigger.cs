using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Triggered when the value swings back and forth <see cref="Swings"/> times within <see cref="WindowSeconds"/>: a
/// shaken controller (its accelerometer), a waggled stick to break free of a grab, a mashed back-and-forth on a
/// direction pad. A swing is the value actuated (its magnitude at least <see cref="InputTrigger.ActuationThreshold"/>)
/// pointing more than a right angle away from the previous swing. Ongoing while swings are adding up, triggered for one
/// tick when the last one comes, then it needs all its swings again. Swings older than the window drop out.
/// </summary>
[Tool]
[BuiltInStage("Motion and pointing", "A value swung back and forth a few times quickly: a shaken pad, a waggled stick.")]
public partial class ShakeTrigger : InputTrigger
{
    /// <summary>How many swings make a shake (the first push counts as one).</summary>
    [Help("How many back-and-forth swings make a shake (the first push counts).")]
    [Export(PropertyHint.Range, "2,20,1,or_greater")] public int Swings { get; set; } = 4;

    /// <summary>The time the swings must come within.</summary>
    [Help("The swings must all come within this time.")]
    [Export(PropertyHint.Range, "0.05,5,0.05,or_greater,suffix:s")] public float WindowSeconds { get; set; } = 1f;

    private sealed class State
    {
        public readonly Queue<double> Times = new();
        public double Clock;
        public Vector4 Direction;   // of the last swing (zero: none yet)
    }

    /// <inheritdoc/>
    public override bool TryGetProgress(in TriggerContext context, out TriggerProgress progress)
    {
        int swings = System.Math.Max(2, Swings);
        int count = context.Memory.TryGetCustom<State>(out var state) ? state.Times.Count : 0;
        progress = new TriggerProgress(0, 0, count, swings);
        return true;
    }

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var s = context.Memory.GetCustom<State>();
        s.Clock += System.Math.Max(0.0, context.Delta);
        while (s.Times.Count > 0 && s.Times.Peek() < s.Clock - WindowSeconds - TimeEpsilon) s.Times.Dequeue();
        if (s.Times.Count == 0) s.Direction = Vector4.Zero;   // all swings dropped out: the next push starts over

        if (actuated)
        {
            var value = context.Value4;
            float length = value.Length();
            if (length > 0f && float.IsFinite(length))
            {
                var direction = value / length;
                if (s.Direction == Vector4.Zero || direction.Dot(s.Direction) < 0f)
                {
                    s.Direction = direction;
                    s.Times.Enqueue(s.Clock);
                    if (s.Times.Count >= System.Math.Max(2, Swings))
                    {
                        s.Times.Clear();
                        s.Direction = Vector4.Zero;
                        return TriggerPhase.Triggered;
                    }
                }
            }
        }
        return s.Times.Count > 0 ? TriggerPhase.Ongoing : TriggerPhase.Idle;
    }
}
