using System.Globalization;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>How the frames of a run are cut: fixed fps, irregular seeded deltas, zero-delta ticks, a long stall.</summary>
public enum CadenceKind
{
    /// <summary><see cref="ScheduleSpec.Fps"/> frames a second; tick ends at round(k·10⁶/fps) µs, so nothing drifts.</summary>
    Fixed,
    /// <summary>Seeded deltas between <see cref="ScheduleSpec.MinMs"/> and <see cref="ScheduleSpec.MaxMs"/>.</summary>
    Irregular,
}

/// <summary>
/// A frame schedule as data (stored with the trace): a cadence, optionally a zero-delta tick after every
/// <see cref="ZeroEvery"/>th tick, and optionally one stall of <see cref="StallMs"/> starting at <see cref="StallAtMs"/>.
/// Every tick's delta is exactly its window on the virtual clock (end − start, in µs), so input time and the clock
/// never drift apart and the same timestamped events mean the same thing under any schedule.
/// </summary>
public sealed class ScheduleSpec
{
    public CadenceKind Kind { get; set; }
    public double Fps { get; set; } = 60;
    public double MinMs { get; set; }
    public double MaxMs { get; set; }
    public int Seed { get; set; }
    public int ZeroEvery { get; set; }
    public double StallAtMs { get; set; }
    public double StallMs { get; set; }

    public static ScheduleSpec FixedFps(double fps) => new() { Kind = CadenceKind.Fixed, Fps = fps };

    public static ScheduleSpec Irregular(int seed, double minMs = 1, double maxMs = 50) => new() { Kind = CadenceKind.Irregular, Seed = seed, MinMs = minMs, MaxMs = maxMs };

    public ScheduleSpec WithZeroTicks(int every)
    {
        var copy = (ScheduleSpec)MemberwiseClone();
        copy.ZeroEvery = every;
        return copy;
    }

    public ScheduleSpec WithStall(double atMs, double stallMs)
    {
        var copy = (ScheduleSpec)MemberwiseClone();
        copy.StallAtMs = atMs;
        copy.StallMs = stallMs;
        return copy;
    }

    /// <summary>The fixed cadences of the timing matrix (brief: 15–1000 fps).</summary>
    public static readonly double[] MatrixFps = { 15, 30, 60, 120, 144, 240, 1000 };

    /// <summary>
    /// Tick ends (µs on the trace clock, from <see cref="TraceRunner.StartUsec"/>) until the clock passes
    /// <paramref name="endUsec"/>. A zero-delta tick repeats the previous end.
    /// </summary>
    public IEnumerable<ulong> TickEnds(ulong endUsec)
    {
        ulong gridStart = TraceRunner.StartUsec, now = gridStart;
        var random = new Random(Seed);
        bool stalled = StallMs <= 0;
        ulong stallAt = TraceRunner.StartUsec + (ulong)Math.Round(StallAtMs * 1000);
        int k = 0, ticks = 0;
        while (now < endUsec)
        {
            if (!stalled && now >= stallAt)
            {
                // One long frame; the fixed grid restarts at its end.
                stalled = true;
                now += (ulong)Math.Round(StallMs * 1000);
                gridStart = now;
                k = 0;
                yield return now;
                continue;
            }
            k++;
            now = Kind == CadenceKind.Fixed
                ? Math.Max(now + 1, gridStart + (ulong)Math.Round(k * 1_000_000.0 / Fps))   // cumulative rounding: no drift
                : now + (ulong)Math.Max(1, Math.Round((MinMs + random.NextDouble() * (MaxMs - MinMs)) * 1000));
            yield return now;
            if (ZeroEvery > 0 && ++ticks % ZeroEvery == 0) yield return now;
        }
    }

    public override string ToString()
    {
        string text = Kind == CadenceKind.Fixed
            ? string.Create(CultureInfo.InvariantCulture, $"fixed {Fps} fps")
            : string.Create(CultureInfo.InvariantCulture, $"irregular {MinMs}-{MaxMs} ms (seed {Seed})");
        if (ZeroEvery > 0) text += string.Create(CultureInfo.InvariantCulture, $", a zero-delta tick every {ZeroEvery}");
        if (StallMs > 0) text += string.Create(CultureInfo.InvariantCulture, $", a {StallMs} ms stall at {StallAtMs} ms");
        return text;
    }
}

/// <summary>
/// Timestamped operations independent of any frame schedule: the same timeline compiles to a trace under any
/// <see cref="ScheduleSpec"/>. Times are milliseconds from the trace start (<see cref="TraceRunner.StartUsec"/>).
/// Operations at equal times keep the order they were added in.
/// </summary>
public sealed class WorldTimeline
{
    private readonly List<TraceOp> _ops = new();
    private ulong _now = TraceRunner.StartUsec;

    public IReadOnlyList<TraceOp> Ops => _ops;

    /// <summary>The time of the last operation, in µs on the trace clock.</summary>
    public ulong EndUsec => _ops.Count == 0 ? TraceRunner.StartUsec : _ops.Max(o => o.At);

    public static ulong Usec(double ms) => TraceRunner.StartUsec + (ulong)Math.Round(ms * 1000.0);

    /// <summary>Operations that follow happen <paramref name="ms"/> milliseconds after the start.</summary>
    public WorldTimeline At(double ms)
    {
        _now = Usec(ms);
        return this;
    }

    public WorldTimeline Add(TraceOp op)
    {
        op.At = _now;
        _ops.Add(op);
        return this;
    }

    public WorldTimeline Key(Godot.Key key, bool down) => Add(new TraceOp { Kind = TraceOpKind.Key, Name = key.ToString(), Pressed = down });
    public WorldTimeline Mouse(Godot.MouseButton button, bool down) => Add(new TraceOp { Kind = TraceOpKind.MouseButton, Code = (int)button, Pressed = down });
    public WorldTimeline MouseMotion(float x, float y) => Add(new TraceOp { Kind = TraceOpKind.MouseMotion, X = x, Y = y });
    public WorldTimeline Button(int pad, Godot.JoyButton button, bool down) => Add(new TraceOp { Kind = TraceOpKind.JoyButton, Device = pad, Code = (int)button, Pressed = down });
    public WorldTimeline Axis(int pad, Godot.JoyAxis axis, float value) => Add(new TraceOp { Kind = TraceOpKind.JoyAxis, Device = pad, Code = (int)axis, X = value });
    public WorldTimeline Control(string device, string control, float value) => Add(new TraceOp { Kind = TraceOpKind.BackendControl, Text = device, Name = control, X = value });
    public WorldTimeline Virtual(string name, float value, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.Virtual, Name = name, X = value, User = user });
    public WorldTimeline PushContext(string context, int priority, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.AddContext, Name = context, Priority = priority, User = user });
    public WorldTimeline RemoveContext(string context, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.RemoveContext, Name = context, User = user });
    public WorldTimeline SetPriority(string context, int priority, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.SetContextPriority, Name = context, Priority = priority, User = user });
    public WorldTimeline ClearInput(InputEndReason reason, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.ClearInput, Text = reason.ToString(), User = user });
    public WorldTimeline Disconnect(int pad) => Add(new TraceOp { Kind = TraceOpKind.Disconnect, Device = pad });
    public WorldTimeline Connect(int pad, string serial = null) => Add(new TraceOp { Kind = TraceOpKind.Connect, Device = pad, Text = serial });
    public WorldTimeline Transfer(int pad, int toUser) => Add(new TraceOp { Kind = TraceOpKind.TransferDevice, Device = pad, User = toUser });
    public WorldTimeline Rumble(string device, float weak, float strong, float seconds, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.Rumble, Text = device, X = weak, Y = strong, Z = seconds, User = user });
    public WorldTimeline SetEnabled(string action, bool enabled, int user = 0) => Add(new TraceOp { Kind = TraceOpKind.SetActionEnabled, Name = action, Pressed = enabled, User = user });

    /// <summary>
    /// The trace of this timeline under <paramref name="schedule"/>: every operation in the tick whose window
    /// (start, end] holds its time (an operation exactly at a tick's end belongs to that tick), then the tick; ticks
    /// run until <paramref name="tailMs"/> past the last operation, and for at least <paramref name="tailTicks"/> ticks
    /// after the tick of the last operation (so a one-shot that fires in the last frame, or after a stall that covers
    /// the whole timeline, still ends).
    /// </summary>
    public InputTrace Compile(WorldSpec world, ScheduleSpec schedule, double tailMs = 100, int seed = 0, string note = null, int tailTicks = 2)
    {
        var trace = new InputTrace { Scenario = "world", World = world, Schedule = schedule, Users = world.Users.Count, Seed = seed, Note = note ?? $"{world.Name} at {schedule}" };
        var ordered = _ops.Select((op, i) => (op, i)).OrderBy(p => p.op.At).ThenBy(p => p.i).Select(p => p.op).ToList();
        int next = 0;
        ulong previous = TraceRunner.StartUsec;
        ulong end = EndUsec + (ulong)Math.Round(tailMs * 1000.0);
        // Operations at the very start belong to the first tick.
        int after = 0;
        foreach (ulong tickEnd in schedule.TickEnds(ulong.MaxValue))
        {
            if (tickEnd >= end && next >= ordered.Count && after >= tailTicks) break;
            if (next >= ordered.Count) after++;
            while (next < ordered.Count && ordered[next].At <= tickEnd) trace.Ops.Add(ordered[next++].Clone());
            trace.Ops.Add(new TraceOp { Kind = TraceOpKind.Tick, At = tickEnd, Delta = (tickEnd - previous) / 1_000_000.0 });
            previous = tickEnd;
        }
        while (next < ordered.Count) trace.Ops.Add(ordered[next++].Clone());
        return trace;
    }
}
