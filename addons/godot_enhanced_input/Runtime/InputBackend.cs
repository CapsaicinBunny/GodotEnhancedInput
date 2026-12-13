using System;
using System.Collections.Generic;
using System.Threading;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A provider of input devices that Godot does not deliver as ordinary input events: XR controllers,
/// racing wheels or flight sticks read through a native library, network or replay input, test
/// fixtures. A backend registers its devices with <see cref="EnhancedInput"/> and writes the values of
/// their named controls; bindings read them with <see cref="SourceKind.DeviceControl"/> sources
/// ("deviceType / control"). Devices are routed to users like joypads: to the users whose <see cref="InputRoute"/>
/// claims them.
/// <para>Every member is called on the main thread, and the protected methods that register devices and write
/// controls must be called from it too (from <see cref="Poll"/>, <see cref="HandleEvent"/> or another main-thread
/// callback). A backend that reads hardware on a thread of its own hands its readings over with <see cref="Post"/>.
/// See the backend contract in the docs (backends.md) for timing, units, identity and teardown.</para>
/// </summary>
public abstract class InputBackend
{
    /// <summary>The system this backend is attached to (set by <see cref="EnhancedInput.AddBackend"/>).</summary>
    public EnhancedInput Host { get; internal set; }

    /// <summary>A short name for logs and debug views.</summary>
    public abstract string Name { get; }

    /// <summary>Called once when the backend is added.</summary>
    public virtual void Attached() { }

    /// <summary>
    /// Called once when the backend is removed, after its <see cref="Attachment"/> ended (its token is canceled and it
    /// refuses posts). A backend with threads of its own stops them here; a thread that posts through the attachment it
    /// was started with can never reach a later attachment, even if it is not joined.
    /// </summary>
    public virtual void Detached() { }

    /// <summary>Called every tick before the users are evaluated: read the hardware and write control values.</summary>
    public virtual void Poll(double delta) { }

    /// <summary>
    /// Called on the main thread, before <see cref="Poll"/>, after <see cref="MaxPendingPosts"/> refused posts. A refused
    /// post may have been a release, so the host has already ended every input of this backend's devices
    /// (<see cref="InputEndReason.Cleared"/>), and they read as released: nothing stays held. Write every control's
    /// current value here (or in the next <see cref="Poll"/>) so what is still held is pressed again. The default does
    /// nothing, which leaves held controls released until they change.
    /// </summary>
    [ApiTier(ApiTier.Extension)]
    public virtual void ReportCurrentState() { }

    // The refused posts the host has dealt with (main thread only).
    internal long RefusedPostsHandled;

    // Refused posts so far in this attachment (any thread).
    internal long RefusedPostCount
    {
        get
        {
            lock (_postLock) return _refusedPosts;
        }
    }

    // Work handed over by the backend's own threads. Posting is open only while the backend is attached, and the lock
    // makes opening, posting and dropping one at a time: a thread that posts just as the backend is removed either gets
    // in before the drop (and is dropped with the rest) or finds posting closed. Each attachment is its own object
    // (BackendAttachment): a post made through an old one is refused, so nothing from one attachment runs during the
    // next, even when the backend is re-added from a posted action or an old thread is still running.
    private readonly object _postLock = new();
    private Queue<PostedWrite> _posted = new(), _running = new();
    private readonly Dictionary<object, PostedWrite> _latest = new();   // waiting coalesced writes, by key
    private BackendAttachment _attachment;
    private bool _warnedBacklog, _warnedRefused, _runningPosts;
    private long _refusedPosts;

    private sealed class PostedWrite
    {
        public Action Write;
        public object Key;
    }

    // A poll finding more than this many waiting says so once per attachment: the backend posts faster than it is
    // polled.
    internal const int PostBacklogWarning = 4096;

    /// <summary>
    /// The most posted actions that may wait for one poll (default 65,536). A post beyond it is refused: <see cref="Post"/>
    /// returns false, <see cref="RefusedPosts"/> counts it and the host warns once per attachment. Coalesced posts
    /// (<see cref="PostLatest"/>) that replace a waiting one never count twice. Override it to allow more, or fewer.
    /// </summary>
    protected virtual int MaxPendingPosts => 65_536;

    /// <summary>
    /// The current attachment: from <see cref="EnhancedInput.AddBackend"/> (<see cref="Attached"/> included) until the
    /// backend is removed; null while detached. A thread the backend starts takes it along and posts through it
    /// (<see cref="BackendAttachment.Post"/>) and watches its <see cref="BackendAttachment.Token"/>: once the backend is
    /// removed, that attachment refuses posts and its token is canceled, even if the backend is added again at once.
    /// </summary>
    protected BackendAttachment Attachment
    {
        get
        {
            lock (_postLock) return _attachment;
        }
    }

    /// <summary>
    /// Hands work to the main thread through the current <see cref="Attachment"/>: <paramref name="write"/> runs there
    /// when the host next polls this backend, just before <see cref="Poll"/>, in the order posted. Safe from any thread:
    /// a backend reading hardware on a thread of its own posts what it read (<c>Post(() =&gt; SetControl(...))</c>)
    /// instead of writing from that thread. A failing action is reported and the others still run. False when the
    /// backend is not attached, or when <see cref="MaxPendingPosts"/> actions already wait (see <see cref="RefusedPosts"/>).
    /// A thread that may outlive its attachment posts through the <see cref="BackendAttachment"/> it was started with.
    /// </summary>
    protected bool Post(Action write)
    {
        ArgumentNullException.ThrowIfNull(write);
        lock (_postLock) return _attachment != null && Enqueue(_attachment, write, null);
    }

    /// <summary>
    /// <see cref="Post"/> for a continuous reading whose latest value is all that matters (a stick, a pose, a gaze
    /// point): when an action posted with the same <paramref name="key"/> still waits, this one replaces it, in its place
    /// in the order. Post every change of a button with <see cref="Post"/> instead, so no press is lost.
    /// </summary>
    protected bool PostLatest(object key, Action write)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(write);
        lock (_postLock) return _attachment != null && Enqueue(_attachment, write, key);
    }

    // Under the lock: queues a write for the attachment that is current, coalescing by key.
    private bool Enqueue(BackendAttachment attachment, Action write, object key)
    {
        if (attachment == null || !ReferenceEquals(attachment, _attachment)) return false;
        if (key != null && _latest.TryGetValue(key, out var waiting))
        {
            waiting.Write = write;
            return true;
        }
        if (_posted.Count >= Math.Max(1, MaxPendingPosts))
        {
            _refusedPosts++;
            if (!_warnedRefused)
            {
                _warnedRefused = true;
                GD.PushWarning($"[GodotEnhancedInput] backend {Name}: {_posted.Count} posted actions already wait; further posts are refused until the host polls (MaxPendingPosts).");
            }
            return false;
        }
        var entry = new PostedWrite { Write = write, Key = key };
        _posted.Enqueue(entry);
        if (key != null) _latest[key] = entry;
        return true;
    }

    // Through an attachment object: refused once it is no longer the current one.
    internal bool PostThrough(BackendAttachment attachment, Action write, object key)
    {
        ArgumentNullException.ThrowIfNull(write);
        lock (_postLock) return Enqueue(attachment, write, key);
    }

    /// <summary>
    /// How many posted actions are waiting for the next poll (safe from any thread). A reading thread that finds it
    /// growing posts faster than the host polls: post continuous readings with <see cref="PostLatest"/>, and every change
    /// of a button with <see cref="Post"/>, rather than every report.
    /// </summary>
    protected int PendingPosts
    {
        get
        {
            lock (_postLock) return _posted.Count;
        }
    }

    /// <summary>How many posts <see cref="MaxPendingPosts"/> refused during the current attachment (safe from any thread).</summary>
    protected long RefusedPosts
    {
        get
        {
            lock (_postLock) return _refusedPosts;
        }
    }

    // From AddBackend, before Attached: posting opens for a new attachment.
    internal void OpenPosts()
    {
        lock (_postLock)
        {
            _attachment = new BackendAttachment(this);
            _warnedBacklog = false;
            _warnedRefused = false;
            _refusedPosts = 0;
            RefusedPostsHandled = 0;
        }
    }

    // On the main thread, before Poll: what was posted until now (an action that posts again runs at the next poll).
    internal void RunPosted()
    {
        if (_runningPosts) return;   // a posted action that ticks the host: the rest still run, in order, after it
        BackendAttachment attachment;
        lock (_postLock)
        {
            if (_posted.Count == 0) return;
            (_posted, _running) = (_running, _posted);
            _latest.Clear();
            attachment = _attachment;
        }
        if (_running.Count > PostBacklogWarning && !_warnedBacklog)
        {
            _warnedBacklog = true;
            GD.PushWarning($"[GodotEnhancedInput] backend {Name}: {_running.Count} posted actions waited for one poll; post only what changed (PostLatest for continuous readings).");
        }
        _runningPosts = true;
        try
        {
            while (_running.TryDequeue(out var entry))
            {
                if (Host == null || attachment == null || !attachment.IsActive) break;   // removed by a posted action
                try { entry.Write(); }
                catch (Exception e) { GD.PushError($"[GodotEnhancedInput] backend {Name}: a posted action failed: {e}"); }
            }
        }
        finally
        {
            _running.Clear();
            _runningPosts = false;
        }
    }

    // From RemoveBackend, before Detached: the attachment ends (its token is canceled, posting through it closes).
    internal void EndAttachment()
    {
        BackendAttachment ended;
        lock (_postLock)
        {
            ended = _attachment;
            _attachment = null;
            _posted.Clear();
            _latest.Clear();
        }
        ended?.End();
    }

    // From RemoveBackend, after Detached: what was posted in the meantime is dropped too.
    internal void DropPosted() => EndAttachment();

    /// <summary>
    /// Offered every input event the system receives, before the users see it (once per event): a backend whose
    /// hardware Godot reports as events (MIDI) writes its controls here. True when the event was this backend's, so the
    /// users do not get it.
    /// </summary>
    public virtual bool HandleEvent(InputEvent @event) => false;

    /// <summary>Vibration request for one of this backend's devices (ignore it if the device cannot vibrate).</summary>
    public virtual void Rumble(InputDeviceInfo device, float weak, float strong, float seconds) { }

    /// <summary>Vibrates a device at a frequency in Hz (0: the device's default). Defaults to <see cref="Rumble(InputDeviceInfo, float, float, float)"/>.</summary>
    public virtual void Rumble(InputDeviceInfo device, float weak, float strong, float seconds, float frequency) => Rumble(device, weak, strong, seconds);

    /// <summary>Applies force feedback to a device (wheels, force-feedback sticks). Does nothing unless overridden.</summary>
    public virtual void SetForceFeedback(InputDeviceInfo device, ForceFeedback force) { }

    /// <summary>
    /// Describes the controls of one of this backend's devices (see <see cref="InputDeviceInfo.Layout"/>), so
    /// tools and rebinding menus can list them. Null (default): not described.
    /// </summary>
    public virtual InputDeviceLayout DescribeDevice(InputDeviceInfo device) => null;

    /// <summary>
    /// Tells this backend's devices apart from another backend's that use the same device type and index
    /// (their ids become "type:namespace:index"). The class name by default.
    /// </summary>
    public virtual string Namespace => GetType().Name;

    /// <summary>
    /// Registers (or re-connects) a device of this backend and returns its record. Give a
    /// <paramref name="guid"/> that identifies the hardware: the device's id ("type:guid") then stays the
    /// same across reconnections and backends. <paramref name="index"/> is this backend's own number for
    /// the device; when another backend already uses it for that type, bindings and channels see another
    /// runtime index (<see cref="InputDeviceInfo.Index"/>), and this backend keeps using its own.
    /// </summary>
    protected InputDeviceInfo AddDevice(string deviceType, int index, string name, string guid = null)
        => Host?.RegisterCustomDevice(this, deviceType, index, name, guid, null);

    /// <summary>
    /// Registers (or re-connects) a device of this backend with what it has (see <see cref="SetDeviceFeatures"/>), so
    /// <see cref="EnhancedInput.DeviceConnectionChanged"/> handlers and the users the device goes to see its features
    /// from the start. Otherwise as <see cref="AddDevice(string, int, string, string)"/>.
    /// </summary>
    protected InputDeviceInfo AddDevice(string deviceType, int index, string name, string guid, ControllerFeatures features)
        => Host?.RegisterCustomDevice(this, deviceType, index, name, guid, features);

    /// <summary>
    /// Says what one of this backend's devices has: <see cref="ControllerFeatures.Rumble"/> (or trigger or HD rumble),
    /// <see cref="ControllerFeatures.Light"/>, <see cref="ControllerFeatures.MotionSensors"/> and the rest, as
    /// <see cref="InputDeviceInfo.HardwareFeatures"/>, <see cref="InputDeviceInfo.CanVibrate"/>,
    /// <see cref="InputDeviceInfo.HasLight"/> and <see cref="InputDeviceInfo.HasMotionSensors"/> report them. A backend
    /// device has none until declared. Declare them when you add the device
    /// (<see cref="AddDevice(string, int, string, string, ControllerFeatures)"/>), so connection handlers see them;
    /// call this for a device whose features change once connected (no event says so).
    /// </summary>
    protected void SetDeviceFeatures(string deviceType, int index, ControllerFeatures features)
        => Host?.SetCustomDeviceFeatures(this, deviceType, index, features);

    /// <summary>Marks a device as disconnected and releases its controls.</summary>
    protected void RemoveDevice(string deviceType, int index) => Host?.UnregisterCustomDevice(this, deviceType, index);

    /// <summary>Writes a control value (buttons 0/1, axes, vectors, positions).</summary>
    protected void SetControl(string deviceType, int index, string control, Vector3 value)
        => SetControl(deviceType, index, control, Lanes.Of(value));

    /// <summary>Sets a control to a rotation (stored as x, y, z, w).</summary>
    protected void SetControl(string deviceType, int index, string control, Quaternion value)
        => SetControl(deviceType, index, control, Lanes.Of(value));

    /// <summary>Sets a control of one of this backend's devices (up to four components).</summary>
    protected void SetControl(string deviceType, int index, string control, Vector4 value)
        => Host?.SetDeviceControl(this, deviceType, index, control, value, tracked: false);

    /// <summary>
    /// Sets a control with the moment the hardware reported the change: <paramref name="timestampUsec"/> in
    /// microseconds on Godot's monotonic clock (<see cref="Time.GetTicksUsec"/>). A user that places changes by their
    /// arrival (<c>UseEventTimes</c>, on unless the host is ticked manually) places it within the tick at that moment instead
    /// of at the moment it was written: a press and a release read in one poll keep the time between them. A moment
    /// before the tick's start counts as its start; 0 is the same as no timestamp.
    /// </summary>
    protected void SetControl(string deviceType, int index, string control, Vector4 value, ulong timestampUsec)
        => Host?.SetDeviceControl(this, deviceType, index, control, value, tracked: false, timestampUsec);

    /// <inheritdoc cref="SetControl(string, int, string, Vector4, ulong)"/>
    protected void SetControl(string deviceType, int index, string control, float value, ulong timestampUsec)
        => SetControl(deviceType, index, control, Lanes.Of(value), timestampUsec);

    /// <summary>
    /// Sets a tracked quantity — a pose's position or rotation, a gaze point: while it has a value it
    /// counts as input even at the origin or identity (see <see cref="ActionSnapshot.IsTracked"/>). Call
    /// <see cref="ClearControl"/> when tracking is lost.
    /// </summary>
    protected void SetTrackedControl(string deviceType, int index, string control, Vector4 value)
        => Host?.SetDeviceControl(this, deviceType, index, control, value, tracked: true);

    /// <inheritdoc cref="SetTrackedControl(string, int, string, Vector4)"/>
    protected void SetTrackedControl(string deviceType, int index, string control, Vector3 value)
        => SetTrackedControl(deviceType, index, control, Lanes.Of(value));

    /// <inheritdoc cref="SetTrackedControl(string, int, string, Vector4)"/>
    protected void SetTrackedControl(string deviceType, int index, string control, Quaternion value)
        => SetTrackedControl(deviceType, index, control, Lanes.Of(value));

    /// <summary>A control has no value any more (tracking lost): actions reading it end canceled with <see cref="InputEndReason.TrackingLost"/>.</summary>
    protected void ClearControl(string deviceType, int index, string control)
        => Host?.ClearDeviceControl(this, deviceType, index, control);

    /// <summary>
    /// Commits a whole pose of one of this backend's devices at once: "&lt;pose&gt;/position", "/orientation"
    /// (quaternion), "/rotation" (Euler), "/linear_velocity" and "/angular_velocity" are written together as one
    /// sample with one sequence number, so no evaluation step ever sees half of it and a
    /// <see cref="ActionValueKind.Pose3D"/> reading knows its fields belong together. Untracked parts are cleared.
    /// </summary>
    protected void SetPose(string deviceType, int index, string poseName, in InputPose pose)
        => Host?.SetDevicePose(this, deviceType, index, poseName, pose);

    /// <summary>A pose lost tracking: every part is cleared at once (actions reading it end canceled with <see cref="InputEndReason.TrackingLost"/>).</summary>
    protected void ClearPose(string deviceType, int index, string poseName)
        => Host?.SetDevicePose(this, deviceType, index, poseName, default);

    /// <summary>
    /// Commits a whole skeleton (a hand, a body) of one of this backend's devices as one sample: the control
    /// "&lt;name&gt;" (e.g. "hand", read as <c>@xr:hand</c>) carries the snapshot, its root position as the value. Build a
    /// new snapshot only when the joints changed (<see cref="InputSkeleton.Builder.SameAs"/>); an untracked or null
    /// skeleton clears it.
    /// </summary>
    protected void SetSkeleton(string deviceType, int index, string name, InputSkeleton skeleton)
        => Host?.SetDeviceSkeleton(this, deviceType, index, name, skeleton);

    /// <summary>A skeleton lost tracking: actions reading it end canceled with <see cref="InputEndReason.TrackingLost"/>.</summary>
    protected void ClearSkeleton(string deviceType, int index, string name)
        => Host?.SetDeviceSkeleton(this, deviceType, index, name, null);

    /// <summary>
    /// Commits a custom value (<see cref="ActionValue.FromCustom"/>: its record, four numeric lanes, its flags) of a
    /// control of one of this backend's devices as one sample. A value without <see cref="ActionValueFlags.Present"/> clears it.
    /// </summary>
    protected void SetCustom(string deviceType, int index, string control, in ActionValue sample)
        => Host?.SetDeviceCustom(this, deviceType, index, control, sample);

    /// <summary>A custom control has no reading any more.</summary>
    protected void ClearCustom(string deviceType, int index, string control)
        => Host?.SetDeviceCustom(this, deviceType, index, control, default);

    /// <summary>Writes a scalar control value.</summary>
    protected void SetControl(string deviceType, int index, string control, float value)
        => SetControl(deviceType, index, control, Lanes.Of(value));
}

/// <summary>
/// One attachment of an <see cref="InputBackend"/> to a host: from <see cref="EnhancedInput.AddBackend"/> until the backend
/// is removed. A thread the backend starts takes the attachment along, posts through it and stops when its
/// <see cref="Token"/> is canceled: an attachment that ended refuses every post, so an old thread never writes into a
/// later attachment of the same backend. Safe from any thread.
/// </summary>
public sealed class BackendAttachment
{
    private readonly InputBackend _backend;
    private readonly CancellationTokenSource _ending = new();
    private volatile bool _active = true;

    internal BackendAttachment(InputBackend backend) => _backend = backend;

    /// <summary>Canceled when the attachment ends, before <see cref="InputBackend.Detached"/> is called.</summary>
    public CancellationToken Token => _ending.Token;

    /// <summary>True until the backend is removed.</summary>
    public bool IsActive => _active;

    /// <summary>Like the backend's own <c>Post</c>, for this attachment only: false once it ended.</summary>
    public bool Post(Action write) => _active && _backend.PostThrough(this, write, null);

    /// <summary>Like the backend's own <c>PostLatest</c>, for this attachment only: false once it ended.</summary>
    public bool PostLatest(object key, Action write)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _active && _backend.PostThrough(this, write, key);
    }

    internal void End()
    {
        if (!_active) return;
        _active = false;
        _ending.Cancel();
    }
}
