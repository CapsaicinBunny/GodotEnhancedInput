using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Backends: hardware Godot does not expose as joypads, with persistent device ids and runtime indices.</summary>
public partial class EnhancedInput
{
    /// <summary>Adds a backend; it is polled every tick before the players.</summary>
    public void AddBackend(InputBackend backend)
    {
        if (backend == null || _backends.Contains(backend)) return;
        if (backend.System != null) throw new InvalidOperationException("The backend is already attached to an input host.");
        backend.System = this;
        _backends.Add(backend);
        try { backend.Attached(); }
        catch
        {
            try { RemoveBackend(backend); }
            catch (Exception cleanupError) { GD.PushError($"[GodotEnhancedInput] backend cleanup failed: {cleanupError}"); }
            throw;
        }
    }

    /// <summary>Removes a backend and disconnects its devices.</summary>
    public void RemoveBackend(InputBackend backend)
    {
        if (backend == null || !_backends.Remove(backend)) return;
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
            try { backend.Detached(); }
            finally { backend.System = null; }
        }
    }

    private readonly Dictionary<(InputBackend Backend, string Type, int Local), int> _runtimeIndex = new();

    /// <summary>A backend device by its type and runtime index (the index bindings and channels use); the connected one first.</summary>
    public InputDeviceInfo GetCustomDevice(string deviceType, int index)
    {
        InputDeviceInfo found = null;
        foreach (var d in _devices)
            if (d.Kind == InputDeviceKind.Custom && d.DeviceType == deviceType && d.Index == index && (found == null || d.IsDeviceConnected)) found = d;
        return found;
    }

    private int RuntimeIndexOf(InputBackend backend, string deviceType, int local)
        => backend != null && _runtimeIndex.TryGetValue((backend, deviceType, local), out var runtime) ? runtime : local;

    private bool CustomIndexTaken(string deviceType, int index, InputDeviceInfo except)
    {
        foreach (var d in _devices)
            if (d != except && d.Kind == InputDeviceKind.Custom && d.IsDeviceConnected && d.DeviceType == deviceType && d.Index == index) return true;
        return false;
    }

    internal InputDeviceInfo RegisterCustomDevice(InputBackend backend, string deviceType, int index, string name, string guid)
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
        if (HasUsers) SyncAllDeviceOwnership();   // before anyone hears of it: a handler finds the device its users'
        DeviceConnected?.Invoke(device);
        EmitSignal(SignalName.DeviceConnectionChanged, device.Id, true);
        if (reconnect) DeviceCame(device);
        return device;
    }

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

    internal void UnregisterCustomDevice(InputBackend backend, string deviceType, int index)
    {
        int runtime = RuntimeIndexOf(backend, deviceType, index);
        var device = GetCustomDevice(deviceType, runtime);
        if (device == null || !device.IsDeviceConnected || (backend != null && device.Backend != backend)) return;
        DisconnectCustomDevice(device);
    }

    private void DisconnectCustomDevice(InputDeviceInfo device)
    {
        // Persistent output must be stopped while the backend can still address the device.
        foreach (var player in _players)
        {
            try { player.ReleaseHapticDevice(device); }
            catch (Exception e) { GD.PushError($"[GodotEnhancedInput] device {device.Id} failed to stop haptic output: {e}"); }
        }
        var losers = DeviceGoing(device, InputEndReason.DeviceDisconnected);
        device.IsDeviceConnected = false;
        foreach (var player in _players) player.Raw.ClearCustomDevice(device.DeviceType, device.Index);
        if (HasUsers) SyncAllDeviceOwnership();   // before anyone hears of it: no user drives the device any more
        DeviceDisconnected?.Invoke(device);
        EmitSignal(SignalName.DeviceConnectionChanged, device.Id, false);
        DeviceGone(device, losers);
    }

    /// <summary>Marks a backend device disconnected by its type and runtime index.</summary>
    internal void UnregisterCustomDevice(string deviceType, int index) => UnregisterCustomDevice(null, deviceType, index);

    /// <summary>
    /// Writes a control value of a backend device (by its runtime index) and routes it to the device's
    /// owner, or — when nobody owns it — to players that take unowned devices.
    /// </summary>
    public void SetDeviceControl(string deviceType, int index, string control, Vector3 value)
        => SetDeviceControl(deviceType, index, control, new Vector4(value.X, value.Y, value.Z, 0f));

    /// <summary>Sets a control of a backend device (up to four components, e.g. a rotation as x, y, z, w).</summary>
    public void SetDeviceControl(string deviceType, int index, string control, Vector4 value)
        => RouteDeviceControl(deviceType, index, control, value, tracked: false, clear: false);

    internal void SetDeviceControl(InputBackend backend, string deviceType, int index, string control, Vector4 value, bool tracked)
    {
        int runtime = RuntimeIndexOf(backend, deviceType, index);
        if (IsCurrentDeviceOf(backend, deviceType, runtime)) RouteDeviceControl(deviceType, runtime, control, value, tracked, clear: false);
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
    public void SetDevicePose(string deviceType, int index, string poseName, in InputPose pose)
        => RouteDevicePose(deviceType, index, poseName, pose);

    internal void SetDevicePose(InputBackend backend, string deviceType, int index, string poseName, in InputPose pose)
    {
        int runtime = RuntimeIndexOf(backend, deviceType, index);
        if (IsCurrentDeviceOf(backend, deviceType, runtime)) RouteDevicePose(deviceType, runtime, poseName, pose);
    }

    private void RouteDevicePose(string deviceType, int runtime, string poseName, in InputPose pose)
    {
        EnsureDefaultPlayer();
        if (HasUsers)
        {
            var copy = pose;
            RouteDeviceToUsers(deviceType, runtime, r => r.ReceivePose(deviceType, runtime, poseName, copy));
        }
        var id = GetCustomDevice(deviceType, runtime)?.Id ?? $"{deviceType}:{runtime}";
        foreach (var p in _players)
            if (p.OwnedCustomDevices.Contains(id)) { p.ReceivePose(deviceType, runtime, poseName, pose); return; }
        foreach (var p in _players)
            if (p.ReceivesUnownedJoypads && p.OwnedCustomDevices.Count == 0) p.ReceivePose(deviceType, runtime, poseName, pose);
    }

    /// <summary>Commits a whole skeleton of a backend device (by its runtime index) as one sample (see <see cref="InputBackend.SetSkeleton"/>).</summary>
    public void SetDeviceSkeleton(string deviceType, int index, string name, InputSkeleton skeleton)
        => RouteDeviceSkeleton(deviceType, index, name, skeleton);

    internal void SetDeviceSkeleton(InputBackend backend, string deviceType, int index, string name, InputSkeleton skeleton)
    {
        int runtime = RuntimeIndexOf(backend, deviceType, index);
        if (IsCurrentDeviceOf(backend, deviceType, runtime)) RouteDeviceSkeleton(deviceType, runtime, name, skeleton);
    }

    private void RouteDeviceSkeleton(string deviceType, int runtime, string name, InputSkeleton skeleton)
    {
        EnsureDefaultPlayer();
        if (HasUsers) RouteDeviceToUsers(deviceType, runtime, r => r.ReceiveSkeleton(deviceType, runtime, name, skeleton));
        var id = GetCustomDevice(deviceType, runtime)?.Id ?? $"{deviceType}:{runtime}";
        foreach (var p in _players)
            if (p.OwnedCustomDevices.Contains(id)) { p.ReceiveSkeleton(deviceType, runtime, name, skeleton); return; }
        foreach (var p in _players)
            if (p.ReceivesUnownedJoypads && p.OwnedCustomDevices.Count == 0) p.ReceiveSkeleton(deviceType, runtime, name, skeleton);
    }

    /// <summary>Commits a custom value of a backend device's control (by runtime index) as one sample (see <see cref="InputBackend.SetCustom"/>).</summary>
    public void SetDeviceCustom(string deviceType, int index, string control, in ActionValue sample)
        => RouteDeviceCustom(deviceType, index, control, sample);

    internal void SetDeviceCustom(InputBackend backend, string deviceType, int index, string control, in ActionValue sample)
    {
        int runtime = RuntimeIndexOf(backend, deviceType, index);
        if (IsCurrentDeviceOf(backend, deviceType, runtime)) RouteDeviceCustom(deviceType, runtime, control, sample);
    }

    private void RouteDeviceCustom(string deviceType, int runtime, string control, in ActionValue sample)
    {
        EnsureDefaultPlayer();
        if (HasUsers)
        {
            var copy = sample;
            RouteDeviceToUsers(deviceType, runtime, r => r.ReceiveCustom(deviceType, runtime, control, copy));
        }
        var id = GetCustomDevice(deviceType, runtime)?.Id ?? $"{deviceType}:{runtime}";
        foreach (var p in _players)
            if (p.OwnedCustomDevices.Contains(id)) { p.ReceiveCustom(deviceType, runtime, control, sample); return; }
        foreach (var p in _players)
            if (p.ReceivesUnownedJoypads && p.OwnedCustomDevices.Count == 0) p.ReceiveCustom(deviceType, runtime, control, sample);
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
    {
        var device = GetCustomDevice(deviceType, runtime);
        return device != null && device.IsDeviceConnected && (backend == null || device.Backend == backend) && (backend == null || _backends.Contains(backend));
    }

    private void RouteDeviceControl(string deviceType, int runtime, string control, Vector4 value, bool tracked, bool clear)
    {
        EnsureDefaultPlayer();
        var key = SourceKey.ForDeviceControl(deviceType, control, runtime);
        if (UnclaimedBackendUse(deviceType, runtime, control, value, tracked, clear)) { }   // reaches no user; players as before
        else if (HasUsers) RouteDeviceToUsers(deviceType, runtime, r =>
        {
            if (clear) r.ClearDeviceControl(key);
            else r.ReceiveDeviceControl(key, value, tracked);
        });
        var id = GetCustomDevice(deviceType, runtime)?.Id ?? $"{deviceType}:{runtime}";
        InputPlayer owner = null;
        foreach (var p in _players)
            if (p.OwnedCustomDevices.Contains(id)) { owner = p; break; }
        if (owner != null)
        {
            if (clear) owner.ClearDeviceControl(key);
            else owner.ReceiveDeviceControl(key, value, tracked);
            return;
        }
        foreach (var p in _players)
            if (p.ReceivesUnownedJoypads && p.OwnedCustomDevices.Count == 0)
            {
                if (clear) p.ClearDeviceControl(key);
                else p.ReceiveDeviceControl(key, value, tracked);
            }
    }

    private readonly List<InputBackend> _pollingBackends = new();

    private void PollBackends(double delta)
    {
        if (_backends.Count == 0 || _pollingBackends.Count > 0) return;
        _pollingBackends.AddRange(_backends);
        try
        {
            foreach (var backend in _pollingBackends)
            {
                if (!_backends.Contains(backend)) continue;
                try { backend.Poll(delta); }
                catch (Exception e) { GD.PushError($"[GodotEnhancedInput] backend {backend.Name} failed: {e}"); }
            }
        }
        finally { _pollingBackends.Clear(); }
    }
}
