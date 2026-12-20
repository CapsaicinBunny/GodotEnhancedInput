using Godot;

namespace GodotEnhancedInput;

/// <summary>How a <see cref="RebindCapture"/> stands.</summary>
public enum RebindCaptureStatus
{
    /// <summary>Waiting for a press.</summary>
    Waiting,
    /// <summary>
    /// A press was captured and the slot's rebind tried (<see cref="RebindCapture.Source"/>; <see cref="RebindCapture.Result"/>
    /// says whether it was applied or refused by the conflict policy).
    /// </summary>
    Captured,
    /// <summary>Canceled: a cancel key or button, <see cref="RebindCapture.Cancel"/>, the session or the user ending.</summary>
    Canceled,
    /// <summary>Its <see cref="CaptureOptions.TimeoutSeconds"/> ran out.</summary>
    TimedOut,
    /// <summary>Another capture started on the same user before this one ended.</summary>
    Replaced,
}

/// <summary>
/// One rebinding capture, owned by the code that began it (<see cref="InputUserRebinding.BeginCapture"/>): its slot
/// and part, how it stands, the press it captured and what the rebind did, and its own <see cref="Completed"/> and
/// <see cref="Canceled"/> signals. A user runs one capture at a time; beginning another replaces this one
/// (<see cref="RebindCaptureStatus.Replaced"/>), so a screen that holds its handle never acts on another screen's
/// capture. It works inside a rebinding session (<see cref="InputRebindSession"/>) like any rebind: the captured
/// change is one step <c>Undo()</c> takes back, and ending the session cancels a capture still waiting.
/// </summary>
[GlobalClass]
public sealed partial class RebindCapture : RefCounted
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    [IgnoreMember]
    private readonly InputPlayer _runtime;
    [IgnoreMember]
    private RebindCaptureStatus _status;
    [IgnoreMember]
    private double _endedElapsed;

    /// <summary>
    /// Raised once when a press was captured and the rebind made (the rebind may still be refused by the conflict policy:
    /// see <see cref="Result"/>), after the user's <see cref="InputUserRebinding.RebindCaptured"/> and
    /// <see cref="InputUserRebinding.RebindCompleted"/>. <see cref="Status"/>, <see cref="Source"/> and <see cref="Result"/>
    /// are final before any of the three.
    /// </summary>
    [Signal] public delegate void CompletedEventHandler(InputSource source);

    /// <summary>
    /// Raised once when the capture ended without a press: canceled, timed out or replaced (the reason, the status it
    /// ended with). <see cref="Status"/> already reads how it ended, and the user's
    /// <see cref="InputUserRebinding.RebindCaptureCanceled"/> was raised just before (unless the user closed).
    /// </summary>
    [Signal] public delegate void CanceledEventHandler(RebindCaptureStatus reason);

    /// <summary>For Godot only: a capture that never ran (<see cref="RebindCaptureStatus.Canceled"/>).</summary>
    public RebindCapture()
    {
        _status = RebindCaptureStatus.Canceled;
        Id = string.Empty;
        Part = -1;
    }

    internal RebindCapture(InputPlayer runtime, string id, int part, double timeoutSeconds)
    {
        _runtime = runtime;
        Id = id;
        Part = part;
        TimeoutSeconds = timeoutSeconds > 0 ? timeoutSeconds : 0;
        _status = RebindCaptureStatus.Waiting;
    }

    /// <summary>The slot the capture is for.</summary>
    [IgnoreMember]
    public string Id { get; }

    /// <summary>The part of the slot it is for, or −1 for the whole slot.</summary>
    [IgnoreMember]
    public int Part { get; }

    /// <summary>
    /// How it stands. It changes before any signal of its end is raised, so a listener of the handle's or the user's
    /// signals reads how it ended. A capture whose runtime went without ending it reads as <see cref="RebindCaptureStatus.Canceled"/>.
    /// </summary>
    [IgnoreMember]
    public RebindCaptureStatus Status
        => _status == RebindCaptureStatus.Waiting && !IsRunning ? RebindCaptureStatus.Canceled : _status;

    /// <summary>Whether it is still waiting for a press.</summary>
    [IgnoreMember]
    public bool IsWaiting => Status == RebindCaptureStatus.Waiting;

    [IgnoreMember]
    private bool IsRunning => _runtime != null && IsInstanceValid(_runtime) && _runtime.RunningCapture == this;

    /// <summary>The press it captured (a copy of what the slot was given), or null.</summary>
    [IgnoreMember]
    public InputSource Source => _source == null ? null : (InputSource)_source.Duplicate();

    [IgnoreMember]
    private InputSource _source;

    /// <summary>What the rebind of the captured press did (applied or refused, conflicts), or null before a press.</summary>
    [ScriptBind("is_applied", Via = nameof(ScriptIsApplied))]
    public RebindResult Result { get; private set; }

    /// <summary>Its time limit, in seconds (0: none).</summary>
    [IgnoreMember]
    public double TimeoutSeconds { get; }

    /// <summary>Seconds of input time it has waited (frozen once it ended).</summary>
    [IgnoreMember]
    public double Elapsed => IsRunning ? _runtime.CaptureElapsed : _endedElapsed;

    /// <summary>Seconds left before it times out (0 with no limit or once ended), for a countdown on the screen.</summary>
    [IgnoreMember]
    public double Remaining => TimeoutSeconds > 0 && IsWaiting ? System.Math.Max(0, TimeoutSeconds - Elapsed) : 0;

    /// <summary>Ends it without a change, if it is still waiting (raises <see cref="Canceled"/>). False when it had ended.</summary>
    [IgnoreMember]
    public bool Cancel()
    {
        if (!IsRunning) return false;
        _runtime.CancelCapture(RebindCaptureStatus.Canceled);
        return true;
    }

    // Ending is two steps, so the status is final before anyone hears of it: End (no signal), then RaiseCanceled.
    [IgnoreMember]
    internal bool End(RebindCaptureStatus status, double elapsed)
    {
        if (_status != RebindCaptureStatus.Waiting) return false;
        _status = status;
        _endedElapsed = elapsed;
        return true;
    }

    [IgnoreMember]
    internal void RaiseCanceled(RebindCaptureStatus status) => EmitSignal(SignalName.Canceled, (int)status);

    [IgnoreMember]
    internal void Capture(InputSource source, double elapsed)
    {
        if (_status != RebindCaptureStatus.Waiting) return;
        _status = RebindCaptureStatus.Captured;
        _endedElapsed = elapsed;
        _source = source;
    }

    // Set as soon as the rebind is made, before the user's RebindCaptured and RebindCompleted.
    internal void SetResult(RebindResult result) => Result = result;

    [IgnoreMember]
    internal void RaiseCompleted() => this.EmitAndRelease(SignalName.Completed, Source);

    /// <inheritdoc/>
    public override string ToString() => Part >= 0 ? $"RebindCapture({Id} part {Part}: {Status})" : $"RebindCapture({Id}: {Status})";

    // is_applied: whether the capture's result applied (RebindResult is a C# object; false while it has none).
    [IgnoreMember]
    private bool ScriptIsApplied(string method) => Result?.Applied ?? false;
}
