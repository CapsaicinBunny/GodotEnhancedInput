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
/// ("deviceType / control"). Devices are routed to players like joypads: to the player they are
/// assigned to, or to players that take unowned devices.
/// <para>Every member is called on the main thread, and the protected methods that register devices and write
/// controls must be called from it too (from <see cref="Poll"/>, <see cref="HandleEvent"/> or another main-thread
/// callback). A backend that reads hardware on a thread of its own hands its readings over with <see cref="Post"/>.
/// See the backend contract in the docs (backends.md) for timing, units, identity and teardown.</para>
/// </summary>
public abstract class InputBackend
{
    /// <summary>The system this backend is attached to (set by <see cref="EnhancedInput.AddBackend"/>).</summary>
    public EnhancedInput System { get; internal set; }

    /// <summary>A short name for logs and debug views.</summary>
    public abstract string Name { get; }

    /// <summary>Called once when the backend is added.</summary>
    public virtual void Attached() { }

    /// <summary>
    /// Called once when the backend is removed. A backend with threads of its own stops them here and waits for them
    /// (joins them) before returning: posting closes when this returns, and a thread still running then could post
    /// into the next attachment if the backend is added again.
    /// </summary>
    public virtual void Detached() { }

    /// <summary>Called every tick before the players are evaluated: read the hardware and write control values.</summary>
    public virtual void Poll(double delta) { }

    // Work handed over by the backend's own threads. Posting is open only while the backend is attached, and the lock
    // makes opening, posting and dropping one at a time: a thread that posts just as the backend is removed either gets
    // in before the drop (and is dropped with the rest) or finds posting closed. Each attachment has its own
    // generation, so nothing posted during one runs during the next, even when it is re-added from a posted action.
    private readonly object _postLock = new();
    private Queue<Action> _posted = new(), _running = new();
    private bool _accepting;
    private int _generation;
    private bool _warnedBacklog, _runningPosts;

    // A poll finding more than this many waiting says so once per attachment: the backend posts faster than it is
    // polled. Nothing is dropped for it.
    internal const int PostBacklogWarning = 4096;

    /// <summary>
    /// Hands work to the main thread: <paramref name="write"/> runs there when the host next polls this backend, just
    /// before <see cref="Poll"/>, in the order posted. Safe from any thread: a backend reading hardware on a thread of
    /// its own posts what it read (<c>Post(() =&gt; SetControl(...))</c>) instead of writing from that thread. A failing
    /// action is reported and the others still run. Posting works only while the backend is attached (from
    /// <see cref="EnhancedInput.AddBackend"/>, <see cref="Attached"/> included, until it is removed): what is posted
    /// before that or after it, and what is still waiting when the backend is removed, is dropped, so a reading from
    /// one attachment never reaches the next, provided the threads of that attachment are stopped and joined in
    /// <see cref="Detached"/> (posting cannot tell an old thread from a new one). Nothing is dropped while attached,
    /// however much waits: see <see cref="PendingPosts"/>.
    /// </summary>
    protected void Post(Action write)
    {
        ArgumentNullException.ThrowIfNull(write);
        lock (_postLock)
        {
            if (_accepting) _posted.Enqueue(write);
        }
    }

    /// <summary>
    /// How many posted actions are waiting for the next poll (safe from any thread). A reading thread that finds it
    /// growing posts faster than the host polls: post only the latest value of a continuous control, and every change
    /// of a button, rather than every report.
    /// </summary>
    protected int PendingPosts
    {
        get
        {
            lock (_postLock) return _posted.Count;
        }
    }

    // From AddBackend, before Attached: posting opens for this attachment.
    internal void OpenPosts()
    {
        lock (_postLock)
        {
            _accepting = true;
            _warnedBacklog = false;
        }
    }

    // On the main thread, before Poll: what was posted until now (an action that posts again runs at the next poll).
    internal void RunPosted()
    {
        if (_runningPosts) return;   // a posted action that ticks the host: the rest still run, in order, after it
        int generation;
        lock (_postLock)
        {
            if (_posted.Count == 0) return;
            (_posted, _running) = (_running, _posted);
            generation = _generation;
        }
        if (_running.Count > PostBacklogWarning && !_warnedBacklog)
        {
            _warnedBacklog = true;
            GD.PushWarning($"[GodotEnhancedInput] backend {Name}: {_running.Count} posted actions waited for one poll; post only what changed.");
        }
        _runningPosts = true;
        try
        {
            while (_running.TryDequeue(out var write))
            {
                if (System == null || Volatile.Read(ref _generation) != generation) break;   // removed by a posted action
                try { write(); }
                catch (Exception e) { GD.PushError($"[GodotEnhancedInput] backend {Name}: a posted action failed: {e}"); }
            }
        }
        finally
        {
            _running.Clear();
            _runningPosts = false;
        }
    }

    // From RemoveBackend: posting closes, and what waits is dropped.
    internal void DropPosted()
    {
        lock (_postLock)
        {
            _accepting = false;
            _generation++;
            _posted.Clear();
        }
    }

    /// <summary>
    /// Offered every input event the system receives, before the players see it (once per event): a backend whose
    /// hardware Godot reports as events (MIDI) writes its controls here. True when the event was this backend's, so the
    /// players do not get it.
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
        => System?.RegisterCustomDevice(this, deviceType, index, name, guid, null);

    /// <summary>
    /// Registers (or re-connects) a device of this backend with what it has (see <see cref="SetDeviceFeatures"/>), so
    /// <see cref="EnhancedInput.DeviceConnectionChanged"/> handlers and the users the device goes to see its features
    /// from the start. Otherwise as <see cref="AddDevice(string, int, string, string)"/>.
    /// </summary>
    protected InputDeviceInfo AddDevice(string deviceType, int index, string name, string guid, ControllerFeatures features)
        => System?.RegisterCustomDevice(this, deviceType, index, name, guid, features);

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
        => System?.SetCustomDeviceFeatures(this, deviceType, index, features);

    /// <summary>Marks a device as disconnected and releases its controls.</summary>
    protected void RemoveDevice(string deviceType, int index) => System?.UnregisterCustomDevice(this, deviceType, index);

    /// <summary>Writes a control value (buttons 0/1, axes, vectors, positions).</summary>
    protected void SetControl(string deviceType, int index, string control, Vector3 value)
        => SetControl(deviceType, index, control, new Vector4(value.X, value.Y, value.Z, 0f));

    /// <summary>Sets a control to a rotation (stored as x, y, z, w).</summary>
    protected void SetControl(string deviceType, int index, string control, Quaternion value)
        => SetControl(deviceType, index, control, ActionValue.FromQuaternion(value));

    /// <summary>Sets a control of one of this backend's devices (up to four components).</summary>
    protected void SetControl(string deviceType, int index, string control, Vector4 value)
        => System?.SetDeviceControl(this, deviceType, index, control, value, tracked: false);

    /// <summary>
    /// Sets a control with the moment the hardware reported the change: <paramref name="timestampUsec"/> in
    /// microseconds on Godot's monotonic clock (<see cref="Time.GetTicksUsec"/>). A user that places changes by their
    /// arrival (<c>UseEventTimes</c>, on unless the host is ticked manually) places it within the tick at that moment instead
    /// of at the moment it was written: a press and a release read in one poll keep the time between them. A moment
    /// before the tick's start counts as its start; 0 is the same as no timestamp.
    /// </summary>
    protected void SetControl(string deviceType, int index, string control, Vector4 value, ulong timestampUsec)
        => System?.SetDeviceControl(this, deviceType, index, control, value, tracked: false, timestampUsec);

    /// <inheritdoc cref="SetControl(string, int, string, Vector4, ulong)"/>
    protected void SetControl(string deviceType, int index, string control, float value, ulong timestampUsec)
        => SetControl(deviceType, index, control, new Vector4(value, 0f, 0f, 0f), timestampUsec);

    /// <summary>
    /// Sets a tracked quantity — a pose's position or rotation, a gaze point: while it has a value it
    /// counts as input even at the origin or identity (see <see cref="ActionState.IsTracked"/>). Call
    /// <see cref="ClearControl"/> when tracking is lost.
    /// </summary>
    protected void SetTrackedControl(string deviceType, int index, string control, Vector4 value)
        => System?.SetDeviceControl(this, deviceType, index, control, value, tracked: true);

    /// <inheritdoc cref="SetTrackedControl(string, int, string, Vector4)"/>
    protected void SetTrackedControl(string deviceType, int index, string control, Vector3 value)
        => SetTrackedControl(deviceType, index, control, new Vector4(value.X, value.Y, value.Z, 0f));

    /// <inheritdoc cref="SetTrackedControl(string, int, string, Vector4)"/>
    protected void SetTrackedControl(string deviceType, int index, string control, Quaternion value)
        => SetTrackedControl(deviceType, index, control, ActionValue.FromQuaternion(value));

    /// <summary>A control has no value any more (tracking lost): actions reading it end canceled with <see cref="InputEndReason.TrackingLost"/>.</summary>
    protected void ClearControl(string deviceType, int index, string control)
        => System?.ClearDeviceControl(this, deviceType, index, control);

    /// <summary>
    /// Commits a whole pose of one of this backend's devices at once: "&lt;pose&gt;/position", "/orientation"
    /// (quaternion), "/rotation" (Euler), "/linear_velocity" and "/angular_velocity" are written together as one
    /// sample with one sequence number, so no evaluation step ever sees half of it and a
    /// <see cref="ActionValueKind.Pose3D"/> reading knows its fields belong together. Untracked parts are cleared.
    /// </summary>
    protected void SetPose(string deviceType, int index, string poseName, in InputPose pose)
        => System?.SetDevicePose(this, deviceType, index, poseName, pose);

    /// <summary>A pose lost tracking: every part is cleared at once (actions reading it end canceled with <see cref="InputEndReason.TrackingLost"/>).</summary>
    protected void ClearPose(string deviceType, int index, string poseName)
        => System?.SetDevicePose(this, deviceType, index, poseName, default);

    /// <summary>
    /// Commits a whole skeleton (a hand, a body) of one of this backend's devices as one sample: the control
    /// "&lt;name&gt;" (e.g. "hand", read as <c>@xr:hand</c>) carries the snapshot, its root position as the value. Build a
    /// new snapshot only when the joints changed (<see cref="InputSkeleton.Builder.SameAs"/>); an untracked or null
    /// skeleton clears it.
    /// </summary>
    protected void SetSkeleton(string deviceType, int index, string name, InputSkeleton skeleton)
        => System?.SetDeviceSkeleton(this, deviceType, index, name, skeleton);

    /// <summary>A skeleton lost tracking: actions reading it end canceled with <see cref="InputEndReason.TrackingLost"/>.</summary>
    protected void ClearSkeleton(string deviceType, int index, string name)
        => System?.SetDeviceSkeleton(this, deviceType, index, name, null);

    /// <summary>
    /// Commits a custom value (<see cref="ActionValue.FromCustom"/>: its record, four numeric lanes, its flags) of a
    /// control of one of this backend's devices as one sample. A value without <see cref="ActionValueFlags.Present"/> clears it.
    /// </summary>
    protected void SetCustom(string deviceType, int index, string control, in ActionValue sample)
        => System?.SetDeviceCustom(this, deviceType, index, control, sample);

    /// <summary>A custom control has no reading any more.</summary>
    protected void ClearCustom(string deviceType, int index, string control)
        => System?.SetDeviceCustom(this, deviceType, index, control, default);

    /// <summary>Writes a scalar control value.</summary>
    protected void SetControl(string deviceType, int index, string control, float value)
        => SetControl(deviceType, index, control, new Vector4(value, 0f, 0f, 0f));
}
