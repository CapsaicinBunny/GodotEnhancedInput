using System;
using System.Collections.Concurrent;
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

    /// <summary>Called once when the backend is removed.</summary>
    public virtual void Detached() { }

    /// <summary>Called every tick before the players are evaluated: read the hardware and write control values.</summary>
    public virtual void Poll(double delta) { }

    private readonly ConcurrentQueue<Action> _posted = new();

    /// <summary>
    /// Hands work to the main thread: <paramref name="write"/> runs there when the host next polls this backend, just
    /// before <see cref="Poll"/>, in the order posted. Safe from any thread: a backend reading hardware on a thread of
    /// its own posts what it read (<c>Post(() =&gt; SetControl(...))</c>) instead of writing from that thread. A failing
    /// action is reported and the others still run. What is still waiting when the backend is removed is dropped.
    /// </summary>
    protected void Post(Action write)
    {
        ArgumentNullException.ThrowIfNull(write);
        _posted.Enqueue(write);
    }

    // On the main thread, before Poll: what was posted until now (an action that posts again runs at the next poll).
    internal void RunPosted()
    {
        for (int count = _posted.Count; count > 0 && System != null && _posted.TryDequeue(out var write); count--)
        {
            try { write(); }
            catch (Exception e) { GD.PushError($"[GodotEnhancedInput] backend {Name}: a posted action failed: {e}"); }
        }
    }

    internal void DropPosted() => _posted.Clear();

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
        => System?.RegisterCustomDevice(this, deviceType, index, name, guid);

    /// <summary>
    /// Says what one of this backend's devices has: <see cref="ControllerFeatures.Rumble"/> (or trigger or HD rumble),
    /// <see cref="ControllerFeatures.Light"/>, <see cref="ControllerFeatures.MotionSensors"/> and the rest, as
    /// <see cref="InputDeviceInfo.HardwareFeatures"/>, <see cref="InputDeviceInfo.CanVibrate"/>,
    /// <see cref="InputDeviceInfo.HasLight"/> and <see cref="InputDeviceInfo.HasMotionSensors"/> report them. Call it
    /// after <see cref="AddDevice"/>; a backend device has none until then.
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
