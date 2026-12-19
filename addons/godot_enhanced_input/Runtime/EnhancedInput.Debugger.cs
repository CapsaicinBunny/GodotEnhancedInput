using System.Collections.Generic;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The running game's side of the editor's Enhanced Input debugger tab: when the editor asks, every
/// user's pipeline is profiled and the recorded ticks are sent to the editor in batches; the editor can
/// also ask for a diagnostics report. Nothing is registered unless the game runs under the editor's
/// debugger, and nothing is profiled until the editor asks.
/// </summary>
public partial class EnhancedInput
{
    /// <summary>The debugger message prefix shared with the editor plugin.</summary>
    internal const string DebuggerCapture = "enhanced_input";

    [IgnoreMember]
    private bool _debuggerRegistered, _streamingProfile;
    [IgnoreMember]
    private int _streamCapacity = 600;
    private HashSet<string> _streamActions;
    private readonly List<ProfiledFrame> _streamQueue = new();
    private readonly Dictionary<InputPlayer, StreamedPlayer> _streamed = new();

    // What streaming changed on a player, so stopping puts the game's own profiling back as it was.
    private sealed class StreamedPlayer
    {
        public System.Action<ProfiledFrame> Handler;
        public bool Attached;          // streaming attached the profiler (else the game had one)
        public bool WasEnabled;
        public HashSet<string> Actions;
    }
    [IgnoreMember]
    private double _sinceStream;
    [IgnoreMember]
    private int _streamDropped;

    // A streamed frame that could not be written (a custom payload's ToJson threw), logged once per run.
    [IgnoreMember]
    internal readonly FaultRuns StreamFaults = new();
    private const string StreamFrameOperation = "writing a profiled frame for the debugger";
    private const string StreamMessageOperation = "writing a profiler message for the debugger";

    /// <summary>Most ticks sent in one message; older queued ticks are dropped when the editor falls behind.</summary>
    internal const int MaxFramesPerMessage = 120;

    [IgnoreMember]
    private void RegisterDebuggerCapture()
    {
        if (_debuggerRegistered || Engine.IsEditorHint() || !EngineDebugger.IsActive()) return;
        if (EngineDebugger.HasCapture(DebuggerCapture)) return;
        EngineDebugger.RegisterMessageCapture(DebuggerCapture, Callable.From<string, Godot.Collections.Array, bool>(OnDebuggerMessage));
        _debuggerRegistered = true;
    }

    [IgnoreMember]
    private void UnregisterDebuggerCapture()
    {
        StopStreamingProfile();
        if (!_debuggerRegistered) return;
        if (EngineDebugger.HasCapture(DebuggerCapture)) EngineDebugger.UnregisterMessageCapture(DebuggerCapture);
        _debuggerRegistered = false;
    }

    [IgnoreMember]
    internal bool OnDebuggerMessage(string message, Godot.Collections.Array data)
    {
        switch (message)
        {
            case "profile_start":
                _streamCapacity = data.Count > 0 ? Mathf.Max(1, data[0].AsInt32()) : 600;
                _streamActions = null;
                if (data.Count > 1 && data[1].AsString() is { Length: > 0 } names)
                    _streamActions = new HashSet<string>(names.Split(',', System.StringSplitOptions.RemoveEmptyEntries | System.StringSplitOptions.TrimEntries));
                _streamingProfile = true;
                return true;
            case "profile_stop":
                StopStreamingProfile();
                return true;
            case "report":
                EngineDebugger.SendMessage($"{DebuggerCapture}:report", new Godot.Collections.Array { DiagnosticsReport.Capture(this).ToJson() });
                return true;
        }
        return false;
    }

    [IgnoreMember]
    internal void StopStreamingProfile()
    {
        _streamingProfile = false;
        foreach (var (player, streamed) in _streamed)
        {
            if (!IsInstanceValid(player)) continue;
            if (player.Profiler is not { } profiler) continue;
            profiler.FrameRecorded -= streamed.Handler;
            if (streamed.Attached)
            {
                player.StopProfiling();
                continue;
            }
            // The game's own profiler: give back its filter and on/off state.
            profiler.Actions = streamed.Actions;
            profiler.Enabled = streamed.WasEnabled;
        }
        _streamed.Clear();
        _streamQueue.Clear();
    }

    private readonly List<InputPlayer> _streamTargets = new(), _streamGone = new();

    [IgnoreMember]
    internal void StreamProfilerFrames(double delta)
    {
        if (!_streamingProfile) return;
        // Every user's runtime: the debugger profiles every consumer of the host.
        _streamTargets.Clear();
        var open = _world.Open;
        for (int i = 0; i < open.Count; i++)
            if (open[i].Runtime is { } runtime) _streamTargets.Add(runtime);
        if (_streamed.Count > 0)
        {
            _streamGone.Clear();
            foreach (var key in _streamed.Keys)
                if (!IsInstanceValid(key)) _streamGone.Add(key);   // a closed user's runtime
            foreach (var key in _streamGone) _streamed.Remove(key);
        }
        foreach (var player in _streamTargets)
        {
            if (_streamed.ContainsKey(player)) continue;
            var streamed = new StreamedPlayer { Attached = player.Profiler == null, WasEnabled = player.Profiler?.Enabled ?? false, Actions = player.Profiler?.Actions };
            var profiler = player.StartProfiling(_streamCapacity);
            profiler.Actions = _streamActions;
            System.Action<ProfiledFrame> handler = frame =>
            {
                _streamQueue.Add(frame);
                if (_streamQueue.Count > MaxFramesPerMessage * 4)
                {
                    _streamQueue.RemoveAt(0);
                    _streamDropped++;
                }
            };
            profiler.FrameRecorded += handler;
            streamed.Handler = handler;
            _streamed[player] = streamed;
        }

        _sinceStream += delta;
        if (_sinceStream < 0.1 || _streamQueue.Count == 0) return;
        _sinceStream = 0;
        int start = System.Math.Max(0, _streamQueue.Count - MaxFramesPerMessage);
        _streamDropped += start;
        var frames = new JsonArray();
        for (int i = start; i < _streamQueue.Count; i++)
        {
            // A frame whose custom payload cannot write itself is refused, logged once per run of failures, and counted
            // as dropped; the other frames are sent (#158, Step 7 decision 3).
            try
            {
                frames.Add(InputProfiler.FrameToJson(_streamQueue[i]));
                StreamFaults.Succeeded(this, StreamFrameOperation);
            }
            catch (System.Exception e) when (CustomPayloads.PayloadFailed(e, out _))
            {
                _streamDropped++;
                StreamFaults.Failed(this, StreamFrameOperation, e);
            }
        }
        _streamQueue.Clear();
        var message = new JsonObject { ["frames"] = frames, ["dropped"] = _streamDropped };
        var arrivals = new JsonArray();
        foreach (var player in _streamTargets)
            if (IsInstanceValid(player) && player.Profiler is { } profiler)
                foreach (var stats in profiler.Arrivals.Values)
                    arrivals.Add(new JsonObject { ["user"] = player.OwningUser?.Name ?? string.Empty, ["device"] = stats.Device, ["count"] = stats.Count, ["rate"] = System.Math.Round(stats.AverageRate, 2) });
        message["arrivals"] = arrivals;
        string text;
        try
        {
            text = message.ToJsonString();
            StreamFaults.Succeeded(this, StreamMessageOperation);
        }
        catch (System.Exception e) when (FaultRuns.Recoverable(e))
        {
            // What the writer cannot write in the message as a whole (more nesting than it may have): the message is not
            // sent, its frames count as dropped in the next one, and the host's processing goes on.
            _streamDropped += frames.Count;
            StreamFaults.Failed(this, StreamMessageOperation, e);
            return;
        }
        _streamDropped = 0;
        // The message's Godot copies (the string's Variant and the array) are released here, not by a finalizer later.
        using var arg = Variant.From(text);
        using var args = new Godot.Collections.Array { arg };
        EngineDebugger.SendMessage($"{DebuggerCapture}:frames", args);
    }
}
