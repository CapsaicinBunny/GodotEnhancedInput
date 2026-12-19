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

    /// <summary>Most ticks sent each time the stream sends (every 0.1 s); older queued ticks are dropped and counted.</summary>
    internal const int MaxFramesPerMessage = 120;

    /// <summary>
    /// Most characters of JSON text in one profiler message, checked before the message is handed to Godot's debugger
    /// (which copies it into a Godot String of 4 bytes a character before encoding it). The ticks due are sent in as
    /// many messages as they need, each whole and under the limit; a tick whose frame alone is larger is never sent: it
    /// is dropped whole, counted (<c>"too_large"</c>, also part of <c>"dropped"</c>) and logged once while the profiler
    /// runs. 1 Mi characters: a message is then at most 4 MiB as a Godot String and, as the text is ASCII (System.Text.Json
    /// escapes the rest), 1 MiB on the wire. Measured with every action recorded every tick, a frame takes about 600
    /// characters an action: the largest frame of the project's sample and test configs is 12,000 characters, one of a
    /// 400-action config 252,000, and a frame reaches the limit alone at about 1,700 actions recorded in one tick. The
    /// 0.1 s messages of 4 users of the samples are under 290,000 characters; what is due at once beyond the limit (120
    /// ticks of 400 actions: 30 million characters, once sent as one message) goes in several.
    /// </summary>
    internal const int MaxMessageChars = 1 << 20;

    // More than the characters a message has besides its frames and arrivals ({"frames":[],"dropped":N,"too_large":N,
    // "arrivals":}: 49, and two counts of at most 11).
    private const int MessageOverheadChars = 80;

    [IgnoreMember]
    private int _streamTooLarge;   // of _streamDropped: ticks too large to send since the last message sent
    [IgnoreMember]
    private bool _streamSizeLogged;   // a tick too large to send was logged since the profiler started

    /// <summary>Tests: each profiler message's text as it is sent, and the ticks too large to send since the host started.</summary>
    [IgnoreMember]
    internal System.Action<string> StreamMessageSent;
    /// <summary>Tests: the limit this host applies (<see cref="MaxMessageChars"/>), smaller to test it with small frames.</summary>
    [IgnoreMember]
    internal int StreamMessageLimit = MaxMessageChars;
    [IgnoreMember]
    internal int StreamTooLargeTotal;

    private readonly System.Text.StringBuilder _streamMessage = new();
    [IgnoreMember]
    private int _streamMessageFrames;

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
                _streamSizeLogged = false;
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
        _streamMessage.Clear();
        _streamMessage.Capacity = 16;   // a message's buffer (up to the limit) is not kept while nothing streams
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
        var arrivals = new JsonArray();
        foreach (var player in _streamTargets)
            if (IsInstanceValid(player) && player.Profiler is { } profiler)
                foreach (var stats in profiler.Arrivals.Values)
                    arrivals.Add(new JsonObject { ["user"] = player.OwningUser?.Name ?? string.Empty, ["device"] = stats.Device, ["count"] = stats.Count, ["rate"] = System.Math.Round(stats.AverageRate, 2) });
        string arrivalsText;
        try { arrivalsText = arrivals.ToJsonString(); }
        catch (System.Exception e) when (FaultRuns.Recoverable(e)) { arrivalsText = "[]"; StreamFaults.Failed(this, StreamMessageOperation, e); }

        // Each frame is written once. The frames go in order, in as many messages as they need under the limit; the drop
        // counts since the previous message, and the arrivals, go with the last one.
        int budget = StreamMessageLimit - MessageOverheadChars;
        StartStreamMessage();
        for (int i = start; i < _streamQueue.Count; i++)
        {
            JsonObject node;
            // A frame whose custom payload cannot write itself is refused, logged once per run of failures, and counted
            // as dropped; the other frames are sent (#158, Step 7 decision 3).
            try
            {
                node = InputProfiler.FrameToJson(_streamQueue[i]);
                StreamFaults.Succeeded(this, StreamFrameOperation);
            }
            catch (System.Exception e) when (CustomPayloads.PayloadFailed(e, out _))
            {
                _streamDropped++;
                StreamFaults.Failed(this, StreamFrameOperation, e);
                continue;
            }
            string text;
            try
            {
                text = node.ToJsonString();
                StreamFaults.Succeeded(this, StreamMessageOperation);
            }
            catch (System.Exception e) when (FaultRuns.Recoverable(e))
            {
                // What the writer cannot write (more nesting than it may have): this frame is not sent and counts as
                // dropped, the others are, and the host's processing goes on.
                _streamDropped++;
                StreamFaults.Failed(this, StreamMessageOperation, e);
                continue;
            }
            if (text.Length > budget)
            {
                // Larger than any message may be: dropped whole, never cut.
                _streamDropped++;
                _streamTooLarge++;
                StreamTooLargeTotal++;
                LogTooLarge(_streamQueue[i], text.Length);
                continue;
            }
            if (_streamMessageFrames > 0 && _streamMessage.Length - FramesPrefix.Length + 1 + text.Length > budget) SendStreamMessage("[]");
            if (_streamMessageFrames > 0) _streamMessage.Append(',');
            _streamMessage.Append(text);
            _streamMessageFrames++;
        }
        _streamQueue.Clear();
        if (_streamMessage.Length - FramesPrefix.Length + arrivalsText.Length > budget)
        {
            if (_streamMessageFrames > 0) SendStreamMessage("[]");
            if (arrivalsText.Length > budget) arrivalsText = "[]";   // names of users and devices longer than a message
        }
        SendStreamMessage(arrivalsText);
    }

    private const string FramesPrefix = "{\"frames\":[";

    [IgnoreMember]
    private void StartStreamMessage()
    {
        _streamMessage.Clear().Append(FramesPrefix);
        _streamMessageFrames = 0;
    }

    // Sends the frames written so far as one message, with the drop counts since the previous message.
    [IgnoreMember]
    private void SendStreamMessage(string arrivalsText)
    {
        var text = _streamMessage;
        text.Append("],\"dropped\":").Append(_streamDropped.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (_streamTooLarge > 0) text.Append(",\"too_large\":").Append(_streamTooLarge.ToString(System.Globalization.CultureInfo.InvariantCulture));
        text.Append(",\"arrivals\":").Append(arrivalsText).Append('}');
        string message = text.ToString();
        StartStreamMessage();
        _streamDropped = 0;
        _streamTooLarge = 0;
        StreamMessageSent?.Invoke(message);
        // The message's Godot copies (the string's Variant and the array) are released here, not by a finalizer later.
        using var arg = Variant.From(message);
        using var args = new Godot.Collections.Array { arg };
        EngineDebugger.SendMessage($"{DebuggerCapture}:frames", args);
    }

    // Once while the profiler runs (profile_start starts it again): a game that makes such ticks makes many.
    [IgnoreMember]
    private void LogTooLarge(ProfiledFrame frame, int chars)
    {
        if (_streamSizeLogged) return;
        _streamSizeLogged = true;
        string who = string.IsNullOrEmpty(frame.UserName) ? frame.User : frame.UserName;
        GD.PushWarning($"[GodotEnhancedInput] The live profiler did not send tick {frame.Tick} of {who}: its frame is {chars} characters of JSON, "
                       + $"more than a profiler message may have ({StreamMessageLimit}). Ticks too large to send are counted in the profiler's dropped "
                       + "ticks and not logged again until profiling starts again.");
    }
}
