using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Backends: hardware Godot does not expose as joypads, with persistent device ids and runtime indices.</summary>
public partial class EnhancedInput
{
    /// <summary>Adds a backend; it is polled every tick before the users.</summary>
    public void AddBackend(InputBackend backend)
    {
        if (backend == null || _backends.Contains(backend)) return;
        if (backend.Host != null) throw new InvalidOperationException("The backend is already attached to an input host.");
        backend.Host = this;
        _backends.Add(backend);
        backend.OpenPosts();
        _attachedBackends = null;   // after OpenPosts: the next copy has the new attachment
        try { backend.Attached(); }
        catch
        {
            try { RemoveBackend(backend); }
            catch (Exception cleanupError) { GD.PushError($"[GodotEnhancedInput] backend cleanup failed: {cleanupError}"); }
            throw;
        }
    }

    // The failures of the backends' calls the host makes on its own (Poll, HandleEvent, DescribeDevice), logged once per run.
    [IgnoreMember]
    internal readonly FaultRuns BackendFaults = new();

    /// <summary>Removes a backend and disconnects its devices.</summary>
    public void RemoveBackend(InputBackend backend)
    {
        if (backend == null || !_backends.Remove(backend)) return;
        _attachedBackends = null;
        BackendFaults.Forget(backend);
        try
        {
            foreach (var device in _devices.ToArray())
            {
                if (device.Backend != backend) continue;
                try
                {
                    if (device.IsDeviceConnected) DisconnectCustomDevice(device);
                }
                catch (Exception e)
                {
                    GD.PushError($"[GodotEnhancedInput] device {device.Id} failed to disconnect: {e}");
                }
                finally
                {
                    if (device.Backend == backend) device.Backend = null;
                }
            }
        }
        finally
        {
            foreach (var key in _runtimeIndex.Keys.Where(key => key.Backend == backend).ToArray())
                _runtimeIndex.Remove(key);
            backend.EndAttachment();   // threads see their token canceled, and their posts are refused, before Detached
            try { backend.Detached(); }
            finally
            {
                backend.Host = null;
                backend.DropPosted();
            }
        }
    }

    private readonly Dictionary<(InputBackend Backend, string Type, int Local), int> _runtimeIndex = new();

    /// <summary>A backend device by its type and runtime index (the index bindings and channels use); the connected one first.</summary>
    [IgnoreMember]
    [ScriptBind("get_custom_device", Via = nameof(ScriptGetCustomDevice))]
    public InputDeviceInfo GetCustomDevice(string deviceType, int index) => GetCustomDevice(deviceType.AsSpan(), index);

    // By a span of the type, so a channel's "type/control" name finds its device without a substring.
    [IgnoreMember]
    internal InputDeviceInfo GetCustomDevice(ReadOnlySpan<char> deviceType, int index)
    {
        InputDeviceInfo found = null;
        foreach (var d in _devices)
            if (d.Kind == InputDeviceKind.Custom && d.Index == index && deviceType.SequenceEqual(d.DeviceType) && (found == null || d.IsDeviceConnected)) found = d;
        return found;
    }

    private int RuntimeIndexOf(InputBackend backend, string deviceType, int local)
        => backend != null && _runtimeIndex.TryGetValue((backend, deviceType, local), out var runtime) ? runtime : local;

    [IgnoreMember]
    private bool CustomIndexTaken(string deviceType, int index, InputDeviceInfo except)
    {
        foreach (var d in _devices)
            if (d != except && d.Kind == InputDeviceKind.Custom && d.IsDeviceConnected && d.DeviceType == deviceType && d.Index == index) return true;
        return false;
    }

    internal InputDeviceInfo RegisterCustomDevice(InputBackend backend, string deviceType, int index, string name, string guid, ControllerFeatures? features)
    {
        EnsureBuiltinDevices();
        guid ??= string.Empty;
        // A persistent id: the hardware identity when given, else the backend's own index.
        string id = guid.Length > 0 ? $"{deviceType}:{guid}" : $"{deviceType}:{index}";
        var device = GetDevice(id);
        if (backend != null && _runtimeIndex.TryGetValue((backend, deviceType, index), out var previousIndex))
        {
            var previous = _devices.Find(candidate => candidate.Backend == backend && candidate.DeviceType == deviceType
                && candidate.Index == previousIndex && candidate.Guid == guid);
            if (previous != null) { device = previous; id = previous.Id; }
        }

        if (TakenByAnotherDevice(device, backend, deviceType, index))
        {
            // Another live backend already has this id: keep them apart, however many share a namespace.
            string baseId = guid.Length > 0 ? $"{deviceType}:{backend?.Namespace}:{guid}" : $"{deviceType}:{backend?.Namespace}:{index}";
            id = baseId;
            device = GetDevice(id);
            for (int n = 2; TakenByAnotherDevice(device, backend, deviceType, index); n++)
            {
                id = $"{baseId}#{n}";
                device = GetDevice(id);
            }
        }

        // The runtime index: the one the device had, else the backend's own, else the next free one.
        int runtime = device?.Index ?? index;
        if (CustomIndexTaken(deviceType, runtime, device)) runtime = index;
        while (CustomIndexTaken(deviceType, runtime, device)) runtime++;
        if (backend != null) _runtimeIndex[(backend, deviceType, index)] = runtime;

        if (device == null)
        {
            device = new InputDeviceInfo(id, InputDeviceKind.Custom, runtime, name) { DeviceType = deviceType };
            _devices.Add(device);
        }
        device.Index = runtime;
        device.Backend = backend;   // a replacement backend takes the device over
        device.Name = name;
        device.Guid = guid;
        bool reconnect = !device.IsDeviceConnected || device.ConnectionCount == 0;
        device.IsDeviceConnected = true;
        if (reconnect) device.ConnectionCount++;
        device.Profile = FindProfile(name, guid);
        device.Role = device.Profile?.Role ?? GuessCustomRole(deviceType, name);
        if (features.HasValue) ApplyFeatures(device, features.Value);   // before anyone hears of the device
        if (HasUsers) SyncAllDeviceOwnership();   // before anyone hears of it: a handler finds the device its users'
        if (!reconnect) return device;   // already connected: nothing connected, so nothing is announced (#155)
        RaiseDeviceConnectionChanged(device, true);
        DeviceCame(device);
        return device;
    }

    [IgnoreMember]
    private static DeviceRole GuessCustomRole(string deviceType, string name)
    {
        var n = (name ?? string.Empty).ToLowerInvariant();
        if (deviceType == EyeTrackerBackend.DeviceType) return DeviceRole.EyeTracker;
        if (deviceType != XRInputBackend.DeviceType) return InputDeviceInfo.GuessJoypadRole(name) is var r && r != DeviceRole.Gamepad ? r : DeviceRole.Other;
        if (n.Contains("hand_tracker") || n.Contains("/hand/")) return DeviceRole.XRHand;
        if (n.Contains("head")) return DeviceRole.HeadTracker;
        if (n.Contains("eye") || n.Contains("face")) return DeviceRole.EyeTracker;
        return DeviceRole.XRController;
    }

    [IgnoreMember]
    internal void UnregisterCustomDevice(InputBackend backend, string deviceType, int index)
    {
        int runtime = RuntimeIndexOf(backend, deviceType, index);
        var device = GetCustomDevice(deviceType, runtime);
        if (device == null || !device.IsDeviceConnected || (backend != null && device.Backend != backend)) return;
        DisconnectCustomDevice(device);
    }

    [IgnoreMember]
    private void DisconnectCustomDevice(InputDeviceInfo device)
    {
        // Persistent output must be stopped while the backend can still address the device (a user's cut may wait for
        // its step to end).
        foreach (var runtime in UserRuntimes())
        {
            if (!runtime.DrivesCustom(device.Id)) continue;
            try { runtime.ReleaseHapticDevice(device); }
            catch (Exception e) { GD.PushError($"[GodotEnhancedInput] device {device.Id} failed to stop haptic output: {e}"); }
        }
        var losers = DeviceGoing(device, InputEndReason.DeviceDisconnected);
        device.IsDeviceConnected = false;
        if (HasUsers) SyncAllDeviceOwnership();   // before anyone hears of it: no user drives the device any more
        RaiseDeviceConnectionChanged(device, false);
        DeviceGone(device, losers);
    }

    /// <summary>Marks a backend device disconnected by its type and runtime index.</summary>
    [IgnoreMember]
    internal void UnregisterCustomDevice(string deviceType, int index) => UnregisterCustomDevice(null, deviceType, index);

    /// <summary>
    /// Writes a control value of a backend device (by its runtime index) and routes it to the users whose
    /// <see cref="InputRoute"/> claims the device; when none does, it reaches no user (see <see cref="UnclaimedDeviceUsed"/>).
    /// </summary>
    [IgnoreMember]
    [ApiTier(ApiTier.Extension)]
    public void SetDeviceControl(string deviceType, int index, string control, Vector3 value)
        => SetDeviceControl(deviceType, index, control, Lanes.Of(value));

    /// <summary>Sets a control of a backend device (up to four components, e.g. a rotation as x, y, z, w).</summary>
    [IgnoreMember]
    [ApiTier(ApiTier.Extension)]
    [ScriptBind("set_device_control", Via = nameof(ScriptSetDeviceControl))]
    public void SetDeviceControl(string deviceType, int index, string control, Vector4 value)
        => RouteDeviceControl(deviceType, index, control, value, tracked: false, clear: false);

    [IgnoreMember]
    internal void SetDeviceControl(InputBackend backend, string deviceType, int index, string control, Vector4 value, bool tracked, ulong arrivedUsec = 0)
    {
        int runtime = RuntimeIndexOf(backend, deviceType, index);
        if (IsCurrentDeviceOf(backend, deviceType, runtime)) RouteDeviceControl(deviceType, runtime, control, value, tracked, clear: false, arrivedUsec);
    }

    // What one of a backend's devices has (vibration, light, motion sensors), as the backend says.
    internal void SetCustomDeviceFeatures(InputBackend backend, string deviceType, int index, ControllerFeatures features)
    {
        var device = GetCustomDevice(deviceType, RuntimeIndexOf(backend, deviceType, index));
        if (IsCurrentDeviceOf(backend, device)) ApplyFeatures(device, features);
    }

    [IgnoreMember]
    private static void ApplyFeatures(InputDeviceInfo device, ControllerFeatures features)
    {
        device.HardwareFeatures = features;
        device.CanVibrate = (features & (ControllerFeatures.Rumble | ControllerFeatures.TriggerRumble | ControllerFeatures.HDHaptics)) != 0;
        device.HasLight = (features & ControllerFeatures.Light) != 0;
        device.HasMotionSensors = (features & ControllerFeatures.MotionSensors) != 0;
    }

    internal void ClearDeviceControl(InputBackend backend, string deviceType, int index, string control)
    {
        int runtime = RuntimeIndexOf(backend, deviceType, index);
        if (IsCurrentDeviceOf(backend, deviceType, runtime)) RouteDeviceControl(deviceType, runtime, control, Vector4.Zero, tracked: false, clear: true);
    }

    /// <summary>
    /// Commits a whole pose of a backend device (by its runtime index) as one sample (see
    /// <see cref="InputBackend.SetPose"/>) and routes it like a control. A pose with no tracking clears it.
    /// </summary>
    [ApiTier(ApiTier.Extension)]
    [ScriptBind("set_device_pose", Via = nameof(ScriptSetDevicePose))]
    public void SetDevicePose(string deviceType, int index, string poseName, in InputPose pose)
    {
        if (HasUsers) RouteDevicePose(GetCustomDevice(deviceType, index), deviceType, index, poseName, pose);
    }

    internal void SetDevicePose(InputBackend backend, string deviceType, int index, string poseName, in InputPose pose)
    {
        if (!HasUsers) return;
        int runtime = RuntimeIndexOf(backend, deviceType, index);
        var device = GetCustomDevice(deviceType, runtime);
        if (IsCurrentDeviceOf(backend, device)) RouteDevicePose(device, deviceType, runtime, poseName, pose);
    }

    private void RouteDevicePose(InputDeviceInfo device, string deviceType, int runtime, string poseName, in InputPose pose)
    {
        foreach (var state in RecipientsOf(device))
            if (state.IsOpen) state.Runtime.ReceivePose(deviceType, runtime, poseName, pose);
    }

    /// <summary>Commits a whole skeleton of a backend device (by its runtime index) as one sample (see <see cref="InputBackend.SetSkeleton"/>).</summary>
    [ApiTier(ApiTier.Extension)]
    public void SetDeviceSkeleton(string deviceType, int index, string name, InputSkeleton skeleton)
        => RouteDeviceSkeleton(deviceType, index, name, skeleton);

    internal void SetDeviceSkeleton(InputBackend backend, string deviceType, int index, string name, InputSkeleton skeleton)
    {
        int runtime = RuntimeIndexOf(backend, deviceType, index);
        if (IsCurrentDeviceOf(backend, deviceType, runtime)) RouteDeviceSkeleton(deviceType, runtime, name, skeleton);
    }

    private void RouteDeviceSkeleton(string deviceType, int runtime, string name, InputSkeleton skeleton)
    {
        if (!HasUsers) return;
        foreach (var state in RecipientsOf(GetCustomDevice(deviceType, runtime)))
            if (state.IsOpen) state.Runtime.ReceiveSkeleton(deviceType, runtime, name, skeleton);
    }

    /// <summary>Commits a custom value of a backend device's control (by runtime index) as one sample (see <see cref="InputBackend.SetCustom"/>).</summary>
    [ApiTier(ApiTier.Extension)]
    public void SetDeviceCustom(string deviceType, int index, string control, in ActionValue sample)
        => RouteDeviceCustom(deviceType, index, control, sample);

    internal void SetDeviceCustom(InputBackend backend, string deviceType, int index, string control, in ActionValue sample)
    {
        int runtime = RuntimeIndexOf(backend, deviceType, index);
        if (IsCurrentDeviceOf(backend, deviceType, runtime)) RouteDeviceCustom(deviceType, runtime, control, sample);
    }

    private void RouteDeviceCustom(string deviceType, int runtime, string control, in ActionValue sample)
    {
        if (!HasUsers) return;
        foreach (var state in RecipientsOf(GetCustomDevice(deviceType, runtime)))
            if (state.IsOpen) state.Runtime.ReceiveCustom(deviceType, runtime, control, sample);
    }

    /// <summary>Another live backend holds this record (so a new device must take another id).</summary>
    private bool TakenByAnotherDevice(InputDeviceInfo device, InputBackend backend, string type, int local)
    {
        if (device?.Backend == null || !device.IsDeviceConnected || !_backends.Contains(device.Backend)) return false;
        return device.Backend != backend
            || !_runtimeIndex.TryGetValue((backend, type, local), out var index)
            || index != device.Index;
    }

    /// <summary>
    /// Whether a backend still drives the device at a runtime index: input from a device that was removed,
    /// or that another backend has taken over, is ignored.
    /// </summary>
    private bool IsCurrentDeviceOf(InputBackend backend, string deviceType, int runtime)
        => IsCurrentDeviceOf(backend, GetCustomDevice(deviceType, runtime));

    private bool IsCurrentDeviceOf(InputBackend backend, InputDeviceInfo device)
        => device != null && device.IsDeviceConnected && (backend == null || device.Backend == backend && _backends.Contains(backend));

    [IgnoreMember]
    private void RouteDeviceControl(string deviceType, int runtime, string control, Vector4 value, bool tracked, bool clear, ulong arrivedUsec = 0)
    {
        var device = GetCustomDevice(deviceType, runtime);
        var targets = RecipientsOf(device);
        if (targets.Count == 0)
        {
            UnclaimedBackendUse(deviceType, runtime, control, value, tracked, clear);
            return;
        }
        var key = SourceKey.ForDeviceControl(deviceType, control, runtime);
        foreach (var state in targets)
        {
            if (!state.IsOpen) continue;
            if (clear) state.Runtime.ClearDeviceControl(key);
            else state.Runtime.ReceiveDeviceControl(key, value, tracked, arrivedUsec);
        }
    }

    // True while a tick polls the backends, so a Poll that makes the host tick again doesn't poll them twice.
    [IgnoreMember]
    private bool _pollingBackends;

    [IgnoreMember]
    private void PollBackends(double delta)
    {
        if (_backends.Count == 0 || _pollingBackends) return;
        _pollingBackends = true;
        try
        {
            // The backends attached when the tick started, by attachment, as FeedEvent offers an event: one removed
            // meanwhile isn't polled, and one added meanwhile, or removed and added again, is first polled next tick
            // (#162). The copy is made again only after a backend is added or removed.
            foreach (var entry in AttachedBackends())
            {
                if (!entry.Attached) continue;
                var backend = entry.Backend;
                backend.RunPosted();   // what its own threads handed over, on this thread, just before it polls
                // A posted action may have removed it, or removed and added it again: that attachment's tick is over.
                if (!entry.Attached) continue;
                // The failure is the attachment's the call was made in: one that ended during the call (the backend
                // removed itself) is logged and kept by none, so it neither keeps the backend alive nor counts against
                // a later attachment (as in FeedEvent).
                try
                {
                    backend.Poll(delta);
                    if (entry.Attached) BackendFaults.Succeeded(backend, nameof(InputBackend.Poll));
                }
                catch (Exception e) when (FaultRuns.Recoverable(e))
                {
                    if (entry.Attached) BackendFaults.Failed(backend, nameof(InputBackend.Poll), e);
                    else BackendFaults.FailedUnkept(backend, nameof(InputBackend.Poll), e);
                }
            }
        }
        finally { _pollingBackends = false; }
    }
}
