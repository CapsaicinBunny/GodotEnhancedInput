using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Godot;

namespace GodotEnhancedInput;

/// <summary>What an <see cref="InputRecording"/> holds, for inspecting captured sessions.</summary>
public sealed class RecordingSummary
{
    /// <summary>Recorded ticks.</summary>
    public int Ticks { get; init; }
    /// <summary>Recorded time in seconds.</summary>
    public double Duration { get; init; }
    /// <summary>Recorded inputs in all.</summary>
    public int Inputs { get; init; }
    /// <summary>Ticks that received at least one input.</summary>
    public int TicksWithInput { get; init; }
    /// <summary>The first tick with input (−1 when none).</summary>
    public int FirstInputTick { get; init; } = -1;
    /// <summary>The last tick with input (−1 when none).</summary>
    public int LastInputTick { get; init; } = -1;
    /// <summary>The shortest and longest tick time steps (seconds).</summary>
    public double MinDelta { get; init; }
    /// <inheritdoc cref="MinDelta"/>
    public double MaxDelta { get; init; }
    /// <summary>Inputs per kind.</summary>
    public Dictionary<RecordedInputKind, int> ByKind { get; } = new();
    /// <summary>Inputs per device ("keyboard", "joypad 0", "mouse"…).</summary>
    public Dictionary<string, int> ByDevice { get; } = new(StringComparer.Ordinal);
    /// <summary>The most inputs one tick received.</summary>
    public int MaxInputsPerTick { get; init; }
    /// <summary>The recording's notes.</summary>
    public string Notes { get; init; } = string.Empty;

    /// <inheritdoc/>
    public override string ToString()
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{Ticks} ticks, {Duration:0.###} s, {Inputs} inputs on {TicksWithInput} ticks");
        if (Ticks > 0) text.Append(CultureInfo.InvariantCulture, $", dt {MinDelta * 1000:0.##}…{MaxDelta * 1000:0.##} ms");
        if (MaxInputsPerTick > 0) text.Append(CultureInfo.InvariantCulture, $", at most {MaxInputsPerTick} per tick");
        foreach (var pair in ByDevice) text.Append(CultureInfo.InvariantCulture, $"\n  {pair.Key}: {pair.Value}");
        return text.ToString();
    }
}

/// <summary>
/// Tools for captured sessions (<see cref="InputRecording"/>): a summary, readable descriptions of each
/// recorded input and tick, cutting a range of ticks out, and finding where an action's input happened.
/// <see cref="RecordingPlayback"/> replays one step by step.
/// </summary>
public static class RecordingInspector
{
    /// <summary>Counts what a recording holds.</summary>
    public static RecordingSummary Summarize(InputRecording recording)
    {
        if (recording == null) return new RecordingSummary();
        int inputs = 0, withInput = 0, first = -1, last = -1, most = 0;
        double min = double.MaxValue, max = 0;
        var byKind = new Dictionary<RecordedInputKind, int>();
        var byDevice = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int t = 0; t < recording.Ticks.Count; t++)
        {
            var tick = recording.Ticks[t];
            min = Math.Min(min, tick.Delta);
            max = Math.Max(max, tick.Delta);
            int n = tick.Inputs.Count;
            if (n == 0) continue;
            inputs += n;
            withInput++;
            most = Math.Max(most, n);
            if (first < 0) first = t;
            last = t;
            foreach (var input in tick.Inputs)
            {
                byKind[input.Kind] = byKind.GetValueOrDefault(input.Kind) + 1;
                string device = DeviceOf(input);
                byDevice[device] = byDevice.GetValueOrDefault(device) + 1;
            }
        }
        var summary = new RecordingSummary
        {
            Ticks = recording.Ticks.Count, Duration = recording.Duration, Inputs = inputs, TicksWithInput = withInput,
            FirstInputTick = first, LastInputTick = last, MinDelta = recording.Ticks.Count == 0 ? 0 : min, MaxDelta = max,
            MaxInputsPerTick = most, Notes = recording.Notes,
        };
        foreach (var pair in byKind) summary.ByKind[pair.Key] = pair.Value;
        foreach (var pair in byDevice) summary.ByDevice[pair.Key] = pair.Value;
        return summary;
    }

    /// <summary>Which device a recorded input came from ("keyboard", "joypad 0", "virtual", "injected"…).</summary>
    public static string DeviceOf(RecordedInput input) => input.Kind switch
    {
        RecordedInputKind.Event => input.Event == null ? "unknown" : InputEvents.DeviceClass(input.Event, gestures: "touch"),
        RecordedInputKind.Virtual or RecordedInputKind.VirtualDelta => "virtual controls",
        RecordedInputKind.Inject or RecordedInputKind.InjectStart or RecordedInputKind.InjectStop or RecordedInputKind.InjectHold or RecordedInputKind.InjectCut => "injected",
        RecordedInputKind.DeviceControl => "backend device " + input.Device.ToString(CultureInfo.InvariantCulture),
        RecordedInputKind.Sensor => input.Device == SourceKey.Handheld ? "handheld sensors" : "joypad " + input.Device.ToString(CultureInfo.InvariantCulture) + " sensors",
        RecordedInputKind.Channel => "joypad " + input.Device.ToString(CultureInfo.InvariantCulture) + " polled channels",
        _ => "cut-offs",
    };

    /// <summary>One recorded input as a short line ("key W down", "joypad 0 LeftX 0.53").</summary>
    public static string Describe(RecordedInput input)
    {
        string at = input.At > 0 ? string.Create(CultureInfo.InvariantCulture, $" @{input.At:0.###}") : "";
        string text = input.Kind switch
        {
            RecordedInputKind.Event => DescribeEvent(input.Event) + (input.Stage != IntakeStage.Direct ? $" [{input.Stage}]" : ""),
            RecordedInputKind.Virtual => $"virtual {input.Name} = {Fmt.VecTrimmed(input.Value, Fmt.Brief)}",
            RecordedInputKind.VirtualDelta => $"virtual {input.Name} += {Fmt.VecTrimmed(input.Value, Fmt.Brief)}",
            RecordedInputKind.Inject => $"inject {input.Name} {Fmt.VecTrimmed(input.Value, Fmt.Brief)}",
            RecordedInputKind.InjectStart => $"inject {input.Name} {Fmt.VecTrimmed(input.Value, Fmt.Brief)} (held)",
            RecordedInputKind.InjectStop => $"stop injecting {input.Name}",
            RecordedInputKind.InjectHold => $"hold {input.Name} at {Fmt.VecTrimmed(input.Value, Fmt.Brief)} (injection handles)",
            RecordedInputKind.InjectCut => $"cut off injected {input.Name} ({input.Reason})",
            RecordedInputKind.DeviceControl => $"device {input.Device} {input.Name} = {Fmt.VecTrimmed(input.Value, Fmt.Brief)}{(input.Tracked ? " (tracked)" : "")}",
            RecordedInputKind.Sensor => $"{(input.Device == SourceKey.Handheld ? "handheld" : $"joypad {input.Device}")} {input.Sensor} {Fmt.VecTrimmed(input.Value, Fmt.Brief)}",
            RecordedInputKind.Cancel => $"cut off {input.ChannelKind} {input.Code}{(string.IsNullOrEmpty(input.Name) ? "" : " " + input.Name)} ({input.Reason})",
            RecordedInputKind.Channel => $"{new SourceKey(input.ChannelKind, input.Code, input.Device, input.Name)} {Fmt.VecTrimmed(input.Value, Fmt.Brief)}",
            _ => $"all input cut off ({input.Reason})",
        };
        return text + at;
    }

    /// <summary>An input event as a short line.</summary>
    public static string DescribeEvent(InputEvent @event) => @event switch
    {
        InputEventKey k => $"key {InputEvents.EffectiveKey(k)} {(k.Pressed ? (k.Echo ? "repeat" : "down") : "up")}",
        InputEventMouseButton b => $"mouse {b.ButtonIndex} {(b.Pressed ? "down" : "up")} at ({Fmt.Num(b.Position.X, Fmt.Brief)}, {Fmt.Num(b.Position.Y, Fmt.Brief)})",
        InputEventMouseMotion m => $"mouse moved ({Fmt.Num(m.Relative.X, Fmt.Brief)}, {Fmt.Num(m.Relative.Y, Fmt.Brief)})",
        InputEventJoypadButton jb => $"joypad {jb.Device} {jb.ButtonIndex} {(jb.Pressed ? "down" : "up")}",
        InputEventJoypadMotion jm => $"joypad {jm.Device} {jm.Axis} {Fmt.Num(jm.AxisValue, Fmt.Brief)}",
        InputEventScreenTouch t => $"touch {t.Index} {(t.Pressed ? "down" : "up")} at ({Fmt.Num(t.Position.X, Fmt.Brief)}, {Fmt.Num(t.Position.Y, Fmt.Brief)})",
        InputEventScreenDrag d => $"drag {d.Index} ({Fmt.Num(d.Relative.X, Fmt.Brief)}, {Fmt.Num(d.Relative.Y, Fmt.Brief)})",
        InputEventAction a => $"action {a.Action} {(a.Pressed ? "pressed" : "released")}",
        null => "(no event)",
        _ => @event.AsText(),
    };

    /// <summary>The recording as text: the summary, then each tick that received input (up to <paramref name="maxTicks"/> of them).</summary>
    public static string ToText(InputRecording recording, int maxTicks = 500)
    {
        if (recording == null) return string.Empty;
        var text = new StringBuilder();
        text.AppendLine(Summarize(recording).ToString());
        if (!string.IsNullOrEmpty(recording.Notes)) text.AppendLine("Notes: " + recording.Notes);
        double time = 0;
        int shown = 0;
        for (int t = 0; t < recording.Ticks.Count; t++)
        {
            var tick = recording.Ticks[t];
            if (tick.Inputs.Count > 0)
            {
                if (shown++ >= maxTicks)
                {
                    text.AppendLine("…");
                    break;
                }
                text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"tick {t} at {time:0.###} s (dt {tick.Delta * 1000:0.##} ms):"));
                foreach (var input in tick.Inputs) text.AppendLine("  " + Describe(input));
            }
            time += tick.Delta;
        }
        return text.ToString();
    }

    /// <summary>The input time (seconds from the start) at which each tick begins.</summary>
    public static double[] TickTimes(InputRecording recording)
    {
        var times = new double[recording?.Ticks.Count ?? 0];
        double time = 0;
        for (int i = 0; i < times.Length; i++)
        {
            times[i] = time;
            time += recording.Ticks[i].Delta;
        }
        return times;
    }

    /// <summary>
    /// A new recording of ticks <paramref name="from"/>…<paramref name="to"/> (inclusive). Input held before
    /// <paramref name="from"/> is not in it: cut where nothing is held (the inputs themselves are shared, not copied).
    /// </summary>
    public static InputRecording Slice(InputRecording recording, int from, int to)
    {
        var slice = new InputRecording { Notes = recording?.Notes ?? string.Empty, SetupFingerprint = recording?.SetupFingerprint ?? string.Empty };
        if (recording == null || recording.Ticks.Count == 0) return slice;
        from = Math.Clamp(from, 0, recording.Ticks.Count - 1);
        to = Math.Clamp(to, from, recording.Ticks.Count - 1);
        for (int i = from; i <= to; i++)
        {
            var source = recording.Ticks[i];
            var tick = new RecordedTick { Delta = source.Delta };
            tick.Inputs.AddRange(source.Inputs);
            slice.Ticks.Add(tick);
        }
        return slice;
    }

    /// <summary>Drops empty ticks at the start and the end (keeps <paramref name="margin"/> ticks of each).</summary>
    public static InputRecording Trim(InputRecording recording, int margin = 0)
    {
        var summary = Summarize(recording);
        if (summary.FirstInputTick < 0) return new InputRecording { Notes = recording?.Notes ?? string.Empty, SetupFingerprint = recording?.SetupFingerprint ?? string.Empty };
        return Slice(recording, summary.FirstInputTick - margin, summary.LastInputTick + margin);
    }
}

/// <summary>
/// Replays an <see cref="InputRecording"/> into a user under control — play, pause, a tick at a time, seek,
/// speed — for inspecting a captured session; profile the user (<see cref="InputUserDiagnostics.StartProfiling"/>)
/// to see the pipeline of every replayed tick. The user should hold the same contexts (and control scheme, profile and
/// settings) as when the recording was made, and take nothing else (a manual route): each step ticks it alone. Its
/// host must not tick it meanwhile (a host in <see cref="TickMode.Manual"/> that the game does not tick, like the editor
/// dock's): a step finds out if it did, and stops the playback with an error instead of drifting off the recording. Seeking backwards replays from the start (replays are
/// deterministic, so the state at a tick is always the same).
/// </summary>
public sealed class RecordingPlayback
{
    private double _carry;

    private readonly UserRef _user;

    /// <summary>Replays <paramref name="recording"/> into <paramref name="user"/> (call <see cref="Restart"/> or <see cref="Play"/>).</summary>
    public RecordingPlayback(InputUser user, InputRecording recording)
    {
        _user = UserRef.Of(user);
        Recording = recording;
    }

    /// <summary>The user replayed into (null once it closed). Kept by its id: a disposed handle does not lose it.</summary>
    public InputUser User => _user.Get();
    /// <summary>The recording.</summary>
    public InputRecording Recording { get; }
    /// <summary>Playback speed for <see cref="Update"/> (1 = as recorded; a negative or non-finite one plays nothing).</summary>
    public double Speed { get; set; } = 1.0;
    /// <summary>Whether <see cref="Update"/> advances the replay.</summary>
    public bool IsPlaying { get; private set; }
    /// <summary>Ticks replayed so far.</summary>
    public int Position { get; private set; }
    /// <summary>Ticks in the recording.</summary>
    public int Length => Recording?.Ticks.Count ?? 0;
    /// <summary>Whether every tick has been replayed.</summary>
    public bool IsFinished => Position >= Length;
    /// <summary>Raised after each replayed tick with its index.</summary>
    public event Action<int> TickReplayed;

    /// <summary>Starts again from the first tick (paused).</summary>
    public void Restart()
    {
        IsPlaying = false;
        _carry = 0;
        Position = 0;
        if (User is not { } user || Recording == null) return;
        if (user.Recording.IsReplaying) user.Recording.StopReplay();
        user.Recording.StartReplay(Recording);
        _ticks = user.Diagnostics.TickCount;
    }

    // The user's tick count after the last step: when it moved otherwise, something else ticked the user.
    private ulong _ticks;

    /// <summary>Plays from the current position (from the start when finished or not started).</summary>
    public void Play()
    {
        if (User is not { } user || Recording == null) return;
        if (IsFinished || !user.Recording.IsReplaying) Restart();
        IsPlaying = true;
    }

    /// <summary>Stops advancing (the position is kept).</summary>
    public void Pause() => IsPlaying = false;

    /// <summary>Replays one tick. False when finished.</summary>
    public bool Step()
    {
        if (User is not { } user || Recording == null || IsFinished) return false;
        if (user.Diagnostics.TickCount != _ticks)
        {
            // Its host ticked it too: the replay ran ahead of Position, and every later step would be off.
            GD.PushError($"[GodotEnhancedInput] RecordingPlayback: {user.Name} was ticked by its host during the playback; it stops. Replay into a user of a host that is not ticked (TickMode.Manual).");
            IsPlaying = false;
            user.Recording.StopReplay();
            _ticks = user.Diagnostics.TickCount;
            return false;
        }
        if (!user.Recording.IsReplaying)
        {
            if (Position != 0) return false;   // the replay was stopped from outside
            user.Recording.StartReplay(Recording);
        }
        // The user alone, at once: a replay uses the recorded time step (as InputRecording.ReplayInto does).
        user.State.Host.TickUser(user.State, 0);
        _ticks = user.Diagnostics.TickCount;
        int index = Position++;
        TickReplayed?.Invoke(index);
        if (IsFinished) IsPlaying = false;
        return true;
    }

    /// <summary>Moves to just after tick <paramref name="tick"/> has been replayed (replaying from the start when going back).</summary>
    public void Seek(int tick)
    {
        if (User is not { } user || Recording == null) return;
        int target = Math.Clamp(tick + 1, 0, Length);
        bool playing = IsPlaying;
        if (target < Position || (!user.Recording.IsReplaying && !(IsFinished && target == Position))) Restart();
        while (Position < target && Step()) { }
        IsPlaying = playing && !IsFinished;
    }

    /// <summary>While playing, replays as many ticks as <paramref name="delta"/> (times <see cref="Speed"/>) covers.</summary>
    public void Update(double delta)
    {
        if (!IsPlaying || Recording == null) return;
        // A time that is no finite number (NaN, infinity, or zero times an infinite speed) counts as none: carried, it
        // would play the whole recording at once and every later call again.
        double advance = delta * Speed;
        if (double.IsFinite(advance) && advance > 0) _carry += advance;
        int guard = 0;
        while (!IsFinished && guard++ < 1000)
        {
            double next = Recording.Ticks[Position].Delta;
            if (_carry < next && next > 0) break;
            _carry -= Math.Max(0.0, next);
            if (!Step()) break;   // stopped (its host ticked the user, or the replay was stopped): no more this call
        }
    }
}
