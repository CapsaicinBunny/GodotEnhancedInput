using System.Collections.Generic;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The running game's side of the editor's Enhanced Input debugger tab: when the editor asks, every
/// player's pipeline is profiled and the recorded ticks are sent to the editor in batches; the editor can
/// also ask for a diagnostics report. Nothing is registered unless the game runs under the editor's
/// debugger, and nothing is profiled until the editor asks.
/// </summary>
public partial class EnhancedInput
{
    /// <summary>The debugger message prefix shared with the editor plugin.</summary>
    public const string DebuggerCapture = "enhanced_input";

    private bool _debuggerRegistered, _streamingProfile;
    private int _streamCapacity = 600;
    private HashSet<string> _streamActions;
    private readonly List<ProfiledFrame> _streamQueue = new();
    private readonly Dictionary<InputPlayer, System.Action<ProfiledFrame>> _streamed = new();
    private double _sinceStream;
    private int _streamDropped;

    /// <summary>Most ticks sent in one message; older queued ticks are dropped when the editor falls behind.</summary>
    public const int MaxFramesPerMessage = 120;

    private void RegisterDebuggerCapture()
    {
        if (_debuggerRegistered || Engine.IsEditorHint() || !EngineDebugger.IsActive()) return;
        if (EngineDebugger.HasCapture(DebuggerCapture)) return;
        EngineDebugger.RegisterMessageCapture(DebuggerCapture, Callable.From<string, Godot.Collections.Array, bool>(OnDebuggerMessage));
        _debuggerRegistered = true;
    }

    private void UnregisterDebuggerCapture()
    {
        StopStreamingProfile();
        if (!_debuggerRegistered) return;
        if (EngineDebugger.HasCapture(DebuggerCapture)) EngineDebugger.UnregisterMessageCapture(DebuggerCapture);
        _debuggerRegistered = false;
    }

    private bool OnDebuggerMessage(string message, Godot.Collections.Array data)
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

    private void StopStreamingProfile()
    {
        _streamingProfile = false;
        foreach (var pair in _streamed)
        {
            if (!IsInstanceValid(pair.Key)) continue;
            if (pair.Key.Profiler is { } profiler) profiler.FrameRecorded -= pair.Value;
            pair.Key.StopProfiling();
        }
        _streamed.Clear();
        _streamQueue.Clear();
    }

    private void StreamProfilerFrames(double delta)
    {
        if (!_streamingProfile) return;
        foreach (var player in _players)
        {
            if (_streamed.ContainsKey(player)) continue;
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
            _streamed[player] = handler;
        }

        _sinceStream += delta;
        if (_sinceStream < 0.1 || _streamQueue.Count == 0) return;
        _sinceStream = 0;
        int start = System.Math.Max(0, _streamQueue.Count - MaxFramesPerMessage);
        _streamDropped += start;
        var frames = new JsonArray();
        for (int i = start; i < _streamQueue.Count; i++) frames.Add(InputProfiler.FrameToJson(_streamQueue[i]));
        _streamQueue.Clear();
        var message = new JsonObject { ["frames"] = frames, ["dropped"] = _streamDropped };
        var arrivals = new JsonArray();
        foreach (var player in _players)
            if (player.Profiler is { } profiler)
                foreach (var stats in profiler.Arrivals.Values)
                    arrivals.Add(new JsonObject { ["player"] = player.PlayerIndex, ["device"] = stats.Device, ["count"] = stats.Count, ["rate"] = System.Math.Round(stats.AverageRate, 2) });
        message["arrivals"] = arrivals;
        _streamDropped = 0;
        EngineDebugger.SendMessage($"{DebuggerCapture}:frames", new Godot.Collections.Array { message.ToJsonString() });
    }
}
