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
/// Why a capture ended without a press: what <see cref="RebindCapture.Canceled"/> and
/// <see cref="InputUserRebinding.RebindCaptureCanceled"/> carry. <see cref="TimedOut"/> and <see cref="Replaced"/> leave the
/// handle's <see cref="RebindCapture.Status"/> at <see cref="RebindCaptureStatus.TimedOut"/> and
/// <see cref="RebindCaptureStatus.Replaced"/>; every other reason at <see cref="RebindCaptureStatus.Canceled"/>.
/// </summary>
public enum RebindCaptureCancelReason
{
    /// <summary>The player pressed one of <see cref="CaptureOptions.CancelKeys"/> or <see cref="CaptureOptions.CancelJoyButtons"/>.</summary>
    CancelInput,
    /// <summary>Code canceled it: <see cref="RebindCapture.Cancel"/> or <see cref="InputUserRebinding.ForceCancelCapture"/>.</summary>
    CanceledByCode,
    /// <summary>Its <see cref="CaptureOptions.TimeoutSeconds"/> ran out.</summary>
    TimedOut,
    /// <summary>Another capture started on the same user before this one ended.</summary>
    Replaced,
    /// <summary>The rebinding session it ran in ended (a commit, a cancel, another profile replacing the session's).</summary>
    SessionEnded,
    /// <summary>Its user closed (the user's own signal is not raised then: only the handle's).</summary>
    UserClosed,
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
    private readonly InputPlayer _runtime;
    private RebindCaptureStatus _status;
    private double _endedElapsed;

    /// <summary>
    /// Raised once when a press was captured and the rebind made (the rebind may still be refused by the conflict policy:
    /// see <see cref="Result"/>), after the user's <see cref="InputUserRebinding.RebindCaptured"/> and
    /// <see cref="InputUserRebinding.RebindCompleted"/>. <see cref="Status"/>, <see cref="Source"/> and <see cref="Result"/>
    /// are final before any of the three.
    /// </summary>
    [Signal] public delegate void CompletedEventHandler(InputSource source);

    /// <summary>
    /// Raised once when the capture ended without a press, with the reason. <see cref="Status"/> already reads how it
    /// ended, and the user's <see cref="InputUserRebinding.RebindCaptureCanceled"/> was raised just before (unless its user closed).
    /// </summary>
    [Signal] public delegate void CanceledEventHandler(RebindCaptureCancelReason reason);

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
    public string Id { get; }

    /// <summary>The part of the slot it is for, or −1 for the whole slot.</summary>
    public int Part { get; }

    /// <summary>
    /// How it stands. It changes before any signal of its end is raised, so a listener of the handle's or the user's
    /// signals reads how it ended. A capture whose runtime went without ending it reads as <see cref="RebindCaptureStatus.Canceled"/>.
    /// </summary>
    public RebindCaptureStatus Status
        => _status == RebindCaptureStatus.Waiting && !IsRunning ? RebindCaptureStatus.Canceled : _status;

    /// <summary>Whether it is still waiting for a press.</summary>
    public bool IsWaiting => Status == RebindCaptureStatus.Waiting;

    private bool IsRunning => _runtime != null && IsInstanceValid(_runtime) && _runtime.RunningCapture == this;

    /// <summary>The press it captured (a copy of what the slot was given), or null.</summary>
    public InputSource Source => _source == null ? null : (InputSource)_source.Duplicate();

    private InputSource _source;

    /// <summary>What the rebind of the captured press did (applied or refused, conflicts), or null before a press.</summary>
    public RebindResult Result { get; private set; }

    /// <summary>Its time limit, in seconds (0: none).</summary>
    public double TimeoutSeconds { get; }

    /// <summary>Seconds of input time it has waited (frozen once it ended).</summary>
    public double Elapsed => IsRunning ? _runtime.CaptureElapsed : _endedElapsed;

    /// <summary>Seconds left before it times out (0 with no limit or once ended), for a countdown on the screen.</summary>
    public double Remaining => TimeoutSeconds > 0 && IsWaiting ? System.Math.Max(0, TimeoutSeconds - Elapsed) : 0;

    /// <summary>Ends it without a change, if it is still waiting (raises <see cref="Canceled"/>). False when it had ended.</summary>
    public bool Cancel()
    {
        if (!IsRunning) return false;
        _runtime.CancelCapture(RebindCaptureCancelReason.CanceledByCode);
        return true;
    }

    /// <summary>The status a capture ended for this reason reads as.</summary>
    internal static RebindCaptureStatus StatusOf(RebindCaptureCancelReason reason) => reason switch
    {
        RebindCaptureCancelReason.TimedOut => RebindCaptureStatus.TimedOut,
        RebindCaptureCancelReason.Replaced => RebindCaptureStatus.Replaced,
        _ => RebindCaptureStatus.Canceled,
    };

    // Ending is two steps, so the status is final before anyone hears of it: End (no signal), then RaiseCanceled.
    internal bool End(RebindCaptureCancelReason reason, double elapsed)
    {
        if (_status != RebindCaptureStatus.Waiting) return false;
        _status = StatusOf(reason);
        _endedElapsed = elapsed;
        return true;
    }

    internal void RaiseCanceled(RebindCaptureCancelReason reason) => EmitSignal(SignalName.Canceled, (int)reason);

    internal void Capture(InputSource source, double elapsed)
    {
        if (_status != RebindCaptureStatus.Waiting) return;
        _status = RebindCaptureStatus.Captured;
        _endedElapsed = elapsed;
        _source = source;
    }

    // Set as soon as the rebind is made, before the user's RebindCaptured and RebindCompleted.
    internal void SetResult(RebindResult result) => Result = result;

    internal void RaiseCompleted() => EmitSignal(SignalName.Completed, Source);

    /// <inheritdoc/>
    public override string ToString() => Part >= 0 ? $"RebindCapture({Id} part {Part}: {Status})" : $"RebindCapture({Id}: {Status})";

    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    /// <summary>GDScript: the slot.</summary>
    public string get_id() => Id;

    /// <summary>GDScript: the part, or −1.</summary>
    public int get_part() => Part;

    /// <summary>GDScript: <see cref="Status"/> (0 waiting, 1 captured, 2 canceled, 3 timed out, 4 replaced).</summary>
    public int get_status() => (int)Status;

    /// <summary>GDScript: whether it still waits for a press.</summary>
    public bool is_waiting() => IsWaiting;

    /// <summary>GDScript: the captured press, or null.</summary>
    public InputSource get_source() => Source;

    /// <summary>GDScript: whether the captured press was applied to the slot (false before a press, or when the conflict policy refused it).</summary>
    public bool is_applied() => Result?.Applied ?? false;

    /// <summary>GDScript: <see cref="TimeoutSeconds"/>.</summary>
    public double get_timeout_seconds() => TimeoutSeconds;

    /// <summary>GDScript: <see cref="Elapsed"/>.</summary>
    public double get_elapsed() => Elapsed;

    /// <summary>GDScript: <see cref="Remaining"/>.</summary>
    public double get_remaining() => Remaining;

    /// <summary>GDScript: <see cref="Cancel"/>.</summary>
    public bool cancel() => Cancel();
}
