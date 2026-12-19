#if TOOLS
using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput;

/// <summary>The contents of one debugger session's Enhanced Input tab.</summary>
[Tool]
[ExcludeFromCodeCoverage]
public partial class EnhancedInputDebuggerTab : VBoxContainer
{
    private EnhancedInputDebuggerPlugin _plugin;
    private int _sessionId;
    private bool _running;
    private Button _toggle;
    private Label _status;
    private LineEdit _actions;
    private TextEdit _report;
    private InputProfilerView _view;
    private InputProfiler _profiler;

    /// <summary>The ticks received from the game (recreated after the editor reloads the assembly).</summary>
    public InputProfiler Profiler
    {
        get
        {
            if (_profiler != null) return _profiler;
            _profiler = new InputProfiler(3000);
            if (_view != null) _view.Profiler = _profiler;
            return _profiler;
        }
    }

    /// <summary>Builds the tab for a session.</summary>
    public void Setup(EnhancedInputDebuggerPlugin plugin, int sessionId)
    {
        _plugin = plugin;
        _sessionId = sessionId;
        Name = "Enhanced Input";

        var bar = new HBoxContainer();
        _toggle = new Button { Text = "Start profiling", TooltipText = "Profile every user's input pipeline in the running game" };
        _toggle.Pressed += ToggleProfiling;
        bar.AddChild(_toggle);
        _actions = new LineEdit { PlaceholderText = "Only these actions (comma-separated; empty: all active)", CustomMinimumSize = new Vector2(260, 0) };
        bar.AddChild(_actions);
        var report = new Button { Text = "Device report", TooltipText = "Ask the running game for a diagnostics report (devices, users, measured rates)" };
        report.Pressed += RequestReport;
        bar.AddChild(report);
        var save = new Button { Text = "Save trace…", TooltipText = "Save the received ticks as JSON" };
        save.Pressed += SaveTrace;
        bar.AddChild(save);
        _status = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true, Text = "Run the project, then start profiling. Times are arrival times at the player; hardware polling rate and latency are not measured." };
        bar.AddChild(_status);
        AddChild(bar);

        var split = new HSplitContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        _view = new InputProfilerView();
        split.AddChild(_view);
        _report = new TextEdit { Editable = false, Visible = false, CustomMinimumSize = new Vector2(320, 0) };
        split.AddChild(_report);
        AddChild(split);
        _view.Profiler = Profiler;
    }

    private EditorDebuggerSession Session => _plugin != null && IsInstanceValid(_plugin) ? _plugin.GetSession(_sessionId) : null;

    private void ToggleProfiling()
    {
        var session = Session;
        if (session == null || !session.IsActive()) return;
        _running = !_running;
        if (_running) session.SendMessage(EnhancedInput.DebuggerCapture + ":profile_start", new Godot.Collections.Array { Profiler.Capacity, _actions.Text });
        else session.SendMessage(EnhancedInput.DebuggerCapture + ":profile_stop", new Godot.Collections.Array());
        _toggle.Text = _running ? "Stop profiling" : "Start profiling";
    }

    private void RequestReport()
    {
        var session = Session;
        if (session != null && session.IsActive()) session.SendMessage(EnhancedInput.DebuggerCapture + ":report", new Godot.Collections.Array());
    }

    /// <summary>A new run of the game: forget the previous run's ticks.</summary>
    public void OnSessionStarted()
    {
        Profiler.Clear();
        _running = false;
        _toggle.Text = "Start profiling";
        _view.Refresh();
    }

    /// <summary>The game stopped.</summary>
    public void OnSessionStopped()
    {
        _running = false;
        _toggle.Text = "Start profiling";
    }

    /// <summary>Tests: the status line (ticks received, dropped ticks, arrivals).</summary>
    internal string StatusText => _status.Text;

    /// <summary>Handles a message from the game; false when it is not one of ours.</summary>
    public bool Receive(string message, string payload)
    {
        switch (message)
        {
            case EnhancedInput.DebuggerCapture + ":frames":
                ReceiveFrames(payload);
                return true;
            case EnhancedInput.DebuggerCapture + ":report":
                _report.Text = payload;
                _report.Visible = true;
                return true;
        }
        return false;
    }

    private void ReceiveFrames(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root) return;
            var profiler = Profiler;
            if (root["frames"] is JsonArray frames)
                foreach (var f in frames)
                    if (f is JsonObject o) profiler.AddFrame(InputProfiler.FrameFromJson(o));
            var status = $"{profiler.FrameCount} ticks";
            int dropped = (int?)root["dropped"] ?? 0, tooLarge = (int?)root["too_large"] ?? 0;
            if (dropped > 0)
                status += tooLarge > 0 ? $" ({dropped} dropped, {tooLarge} of them too large to send)" : $" ({dropped} dropped: the editor fell behind)";
            if (root["arrivals"] is JsonArray arrivals && arrivals.Count > 0)
            {
                status += "   measured event arrivals:";
                foreach (var a in arrivals)
                    if (a is JsonObject s)
                        status += string.Create(CultureInfo.InvariantCulture, $"  {(string)s["user"] ?? ""} {(string)s["device"]} {(double?)s["rate"] ?? 0:0.#}/s");
            }
            _status.Text = status;
        }
        // A value of the wrong type (InvalidOperationException, FormatException) or an object that repeats a key
        // (ArgumentException, thrown when it is first read) is a message this version cannot read, not a crash.
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            _status.Text = "Could not read a profiler message: " + e.Message;
        }
    }

    private EditorFileDialog _saveDialog;

    private void SaveTrace()
    {
        if (_saveDialog == null || !IsInstanceValid(_saveDialog))
        {
            _saveDialog = new EditorFileDialog
            {
                FileMode = EditorFileDialog.FileModeEnum.SaveFile,
                Access = EditorFileDialog.AccessEnum.Filesystem,
                Title = "Save input trace",
                CurrentFile = "input_trace.json",
            };
            _saveDialog.AddFilter("*.json", "JSON");
            _saveDialog.FileSelected += WriteTrace;
            AddChild(_saveDialog);
        }
        _saveDialog.PopupCentered(new Vector2I(800, 500));
    }

    private void WriteTrace(string path)
    {
        string json;
        try { json = Profiler.ToJson(); }
        catch (Exception e) when (CustomPayloads.PayloadFailed(e, out var payload))   // a custom payload's own ToJson
        {
            _status.Text = $"Could not write {path}: {CustomPayloads.RefusedSave(payload, e)}";
            return;
        }
        // What the writer cannot write: a NaN or infinity the game sent (ArgumentException), more nesting than a file may have.
        catch (Exception e) when (FaultRuns.Recoverable(e))
        {
            _status.Text = $"Could not write {path}: {e.Message}";
            return;
        }
        _status.Text = SavedFileBackups.Save(SavedJsonFormats.ProfilerTrace, path, json) == Error.Ok ? $"Saved {path}." : $"Could not write {path}.";
    }
}
#endif
