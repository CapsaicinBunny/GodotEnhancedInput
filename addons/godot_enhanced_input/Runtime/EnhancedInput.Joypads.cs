using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Joypads: connection and reconnection, and identity. A pad is recognised by its serial number or its model; a user
/// whose route claims a pad keeps it while it is missing and gets it back wherever it reconnects (api-proposal.md §2.1,
/// §2.2 rule 5). A serial-less pad that could be the missing pad of several users is a question the game can answer.
/// </summary>
public partial class EnhancedInput
{
    /// <summary>A connected joypad's identity, or null (never asks Godot about a device that is not connected).</summary>
    private static string GuidOf(int device)
        => device >= 0 && Input.GetConnectedJoypads().Contains(device) ? Input.GetJoyGuid(device) : null;

    private void OnJoyConnectionChanged(long device, bool connected)
        => NotifyJoypadConnection((int)device, connected, connected ? GuidOf((int)device) : null);

    /// <summary>
    /// Handles a joypad connecting or disconnecting (called from Godot's signal; public for tests and custom
    /// backends).
    /// </summary>
    public void NotifyJoypadConnection(int device, bool connected, string guid = null) => NotifyJoypadConnection(device, connected, guid, null, null);

    /// <summary>
    /// Handles a joypad connecting or disconnecting, with its serial number and name when known (tests and backends
    /// can pass them). A pad that comes back (matched by serial, else by model) is the record a user's route claims,
    /// under whatever index; one that could be several users' missing pads raises
    /// <see cref="JoypadReconnectAmbiguous"/>.
    /// </summary>
    public void NotifyJoypadConnection(int device, bool connected, string guid, string serial, string name)
    {
        _connectedJoypadsValid = false;
        EnsureBuiltinDevices();
        if (!connected)
        {
            var losing = ConnectedJoypadAt(device);
            var losers = DeviceGoing(losing, InputEndReason.DeviceDisconnected);
            var gone = DisconnectJoypadRecord(device);
            DeviceGone(losing, losers);
            if (_ambiguous.Remove(device, out var pending) && pending.Pending == gone && gone != null)
                _devices.Remove(gone);   // it never became anyone's
            return;
        }

        var reading = ReadJoypad(device, guid, serial, name);
        bool refresh = ConnectedJoypadAt(device) is { } same && same.ModelKey == reading.Model;
        var info = ConnectJoypadRecord(device, reading, out bool returning, out bool bySerial);
        if (refresh) return;
        bool ambiguous = !bySerial && (_claimed.Count >= 2 || (ReconnectWithoutSerial == ReconnectPolicy.Ask && _claimed.Count >= 1));
        if (!ambiguous)
        {
            _ambiguous.Remove(device);
            return;
        }
        var a = new Ambiguity { Pending = returning ? null : info };
        a.Entries.AddRange(_claimed);
        _ambiguous[device] = a;
        UserState chosen = null;
        if (returning)
            foreach (var entry in a.Entries)
                if (entry.Identity == info) { chosen = entry.Claimer; break; }
        EmitSignal(SignalName.JoypadReconnectAmbiguous, info, Views(a), chosen?.View());
    }

    /// <summary>What Godot (or the caller) tells about a pad that just connected.</summary>
    private struct JoypadReading
    {
        public string Guid, Serial, Name, Model;
        public int Vendor, Product;
        public bool Known;
    }

    /// <summary>The candidates for a pad without a serial number whose owner is unclear.</summary>
    private sealed class Ambiguity
    {
        /// <summary>Missing pads of the model, lost first, first: each with the first user claiming it and its index then.</summary>
        public readonly List<(InputDeviceInfo Identity, UserState Claimer, int OldIndex)> Entries = new();
        /// <summary>The record standing in for the pad until it is resolved (<see cref="ReconnectPolicy.Ask"/>).</summary>
        public InputDeviceInfo Pending;
    }

    private readonly Dictionary<int, Ambiguity> _ambiguous = new();

    private readonly Dictionary<int, JoypadReading> _readings = new();

    // The missing, serial-less pads of an arriving pad's model that users claim (lost first, first): filled by
    // FindReturningJoypad.
    private readonly List<(InputDeviceInfo Identity, UserState Claimer, int OldIndex)> _claimed = new();

    private long _lostCounter;

    /// <summary>
    /// What to do when a pad without a serial number connects and could be the missing pad of more than one user (pads
    /// of one model cannot be told apart), or — with <see cref="ReconnectPolicy.Ask"/> — of any user.
    /// </summary>
    [Export] public ReconnectPolicy ReconnectWithoutSerial { get; set; } = ReconnectPolicy.Automatic;

    /// <summary>
    /// A pad without a serial number connected that could be the missing pad of several users (or, with
    /// <see cref="ReconnectPolicy.Ask"/>, of any user who lost one of that model): the pad as it connected, the
    /// candidates (who lost theirs first comes first), and the user it went back to (null while it waits for
    /// <see cref="ResolveJoypadReconnect"/>; its input reaches nobody meanwhile).
    /// </summary>
    [Signal] public delegate void JoypadReconnectAmbiguousEventHandler(InputDeviceInfo device, Godot.Collections.Array<InputUser> candidates, InputUser chosen);

    /// <summary>The users a just-connected pad could belong to (empty when there is no doubt).</summary>
    public IReadOnlyList<InputUser> GetReconnectCandidates(InputDeviceInfo device)
    {
        var users = new List<InputUser>();
        if (AmbiguityOf(device) is { } a)
            foreach (var entry in a.Entries)
                if (entry.Claimer.IsOpen) users.Add(entry.Claimer.View());
        return users;
    }

    /// <summary>True while a pad waits for <see cref="ResolveJoypadReconnect"/>: its input reaches nobody.</summary>
    public bool IsJoypadReconnectPending(InputDeviceInfo device)
        => device != null && AmbiguityOf(device) is { Pending: { } pending } && pending == device && pending.IsDeviceConnected;

    /// <summary>
    /// Says whose pad a doubtful reconnection is (see <see cref="JoypadReconnectAmbiguous"/>): the pad becomes the
    /// missing pad that user's route claims, and goes back to it; a pad given to another user by
    /// <see cref="ReconnectPolicy.Automatic"/> is missing again for that user (a physical loss for it). Works until the
    /// pad disconnects. False when the user is not a candidate.
    /// </summary>
    public bool ResolveJoypadReconnect(InputDeviceInfo device, InputUser user)
    {
        if (device == null || user == null || !IsInstanceValid(user) || !user.IsOpen || AmbiguityOf(device) is not { } a) return false;
        int index = device.Index;
        int e = a.Entries.FindIndex(x => x.Claimer == user.State || user.State.Route.ClaimsDevice(x.Identity));
        if (e < 0 || !_readings.TryGetValue(index, out var reading)) return false;
        var target = a.Entries[e];
        var current = ConnectedJoypadAt(index);
        if (current == target.Identity) return true;

        // The pad now is another record: for the users of the one it was, that is a physical loss.
        var losers = DeviceGoing(current, InputEndReason.DeviceDisconnected);
        if (current != null)
        {
            current.IsDeviceConnected = false;
            if (current == a.Pending)
            {
                _devices.Remove(current);
                a.Pending = null;
            }
            else
            {
                var back = a.Entries.Find(x => x.Identity == current);
                if (back.Identity != null) current.Index = back.OldIndex;   // a candidate's own record keeps its old index
                current.LostOrder = ++_lostCounter;
            }
            if (HasUsers) SyncAllDeviceOwnership();   // before anyone hears of it: no user drives the pad any more
            EmitSignal(SignalName.DeviceConnectionChanged, current, false);
            DeviceGone(current, losers);
        }
        ActivateJoypad(target.Identity, index, reading);
        return true;
    }

    // The question about the pad at the device's index, if the device is that pad.
    private Ambiguity AmbiguityOf(InputDeviceInfo device)
    {
        if (device == null || device.Kind != InputDeviceKind.Joypad || !_ambiguous.TryGetValue(device.Index, out var a)) return null;
        return a.Pending == device || ConnectedJoypadAt(device.Index) == device ? a : null;
    }

    /// <summary>Internal: whether the pad at a Godot index waits for <see cref="ResolveJoypadReconnect"/>.</summary>
    internal bool IsJoypadReconnectPending(int index)
        => _ambiguous.TryGetValue(index, out var a) && a.Pending != null && a.Pending.IsDeviceConnected;

    private static Godot.Collections.Array<InputUser> Views(Ambiguity a)
    {
        var list = new Godot.Collections.Array<InputUser>();
        foreach (var entry in a.Entries)
            if (entry.Claimer.IsOpen) list.Add(entry.Claimer.View());
        return list;
    }

    // The first open user whose route claims a device explicitly, or null.
    private UserState ClaimerOf(InputDeviceInfo device)
    {
        foreach (var state in _world.Open)
            if (state.IsOpen && state.Route.ClaimsDevice(device)) return state;
        return null;
    }

    private InputDeviceInfo ConnectedJoypadAt(int index)
    {
        foreach (var d in _devices)
            if (d.Kind == InputDeviceKind.Joypad && d.IsDeviceConnected && d.Index == index) return d;
        return null;
    }

    private JoypadReading ReadJoypad(int index, string guid, string serial, string name)
    {
        bool known = Input.GetConnectedJoypads().Contains(index);
        var r = new JoypadReading { Known = known, Guid = guid ?? string.Empty };
        r.Name = name ?? (known ? Input.GetJoyName(index) : $"Joypad {index}");
        if (known)
        {
            if (serial == null)
            {
                var info = Input.GetJoyInfo(index);
                serial = info.TryGetValue("serial_number", out var s) ? s.AsString() : string.Empty;
            }
            (r.Vendor, r.Product) = ControllerDetection.ReadIds(index);
        }
        if (r.Vendor == 0 && ControllerDetection.TryParseGuid(r.Guid, out _, out var vendor, out var product))
        {
            r.Vendor = vendor;
            r.Product = product;
        }
        r.Serial = serial ?? string.Empty;
        r.Model = ControllerDetection.ModelKey(r.Guid, r.Vendor, r.Product);
        return r;
    }

    /// <summary>
    /// The missing pad this one is: the same serial number and model if both have serials; otherwise a missing pad of
    /// the same model. Fills <see cref="_claimed"/> with the serial-less candidates users claim (lost first, first).
    /// Returns null for a new pad — or, with <see cref="ReconnectPolicy.Ask"/>, when only a guess would do.
    /// </summary>
    private InputDeviceInfo FindReturningJoypad(int index, in JoypadReading r, out bool bySerial)
    {
        bySerial = false;
        _claimed.Clear();
        InputDeviceInfo unclaimed = null;
        foreach (var d in _devices)
        {
            if (d.Kind != InputDeviceKind.Joypad || d.IsDeviceConnected || d.ModelKey != r.Model) continue;
            if (r.Serial.Length > 0 && d.Serial.Length > 0)
            {
                if (d.Serial != r.Serial) continue;
                bySerial = true;
                _claimed.Clear();
                return d;
            }
            if (r.Model.Length == 0 && d.Index != index) continue;   // nothing to go by but the index
            if (ClaimerOf(d) is { } claimer) _claimed.Add((d, claimer, d.Index));
            else if (unclaimed == null || d.Index == index) unclaimed = d;
        }
        if (_claimed.Count == 0) return unclaimed;
        _claimed.Sort((x, y) => x.Identity.LostOrder.CompareTo(y.Identity.LostOrder));
        if (ReconnectWithoutSerial != ReconnectPolicy.Automatic) return null;   // the game's question
        return _claimed[0].Identity;   // lost first
    }

    /// <summary>
    /// Finds or creates the record for a pad that connected and marks it connected. Returns the record;
    /// <paramref name="returning"/> says whether it is a pad seen before, <paramref name="bySerial"/>
    /// whether that was certain.
    /// </summary>
    private InputDeviceInfo ConnectJoypadRecord(int index, JoypadReading r, out bool returning, out bool bySerial)
    {
        _readings[index] = r;
        var existing = ConnectedJoypadAt(index);
        if (existing != null && existing.ModelKey == r.Model)
        {
            // Told twice about the same pad: refresh, do not count a reconnection.
            returning = true;
            bySerial = true;
            _claimed.Clear();
            RefreshJoypad(existing, index, r);
            return existing;
        }
        if (existing != null)
        {
            var losers = DeviceGoing(existing, InputEndReason.DeviceDisconnected);
            existing.IsDeviceConnected = false;   // replaced without a disconnect notice
            DeviceGone(existing, losers);
        }

        var device = FindReturningJoypad(index, r, out bySerial);
        returning = device != null;
        if (device == null)
        {
            device = new InputDeviceInfo(NewJoypadId(index, r.Guid, r.Serial), InputDeviceKind.Joypad, index, r.Name);
            _devices.Add(device);
        }
        ActivateJoypad(device, index, r);
        return device;
    }

    private void ActivateJoypad(InputDeviceInfo device, int index, in JoypadReading r)
    {
        device.PreviousIndex = device.Index != index ? device.Index : -1;
        device.IsDeviceConnected = true;
        device.ConnectionCount++;
        device.ConnectedAtMs = Time.GetTicksMsec();
        RefreshJoypad(device, index, r);
        if (HasUsers) SyncAllDeviceOwnership();   // before anyone hears of it: a handler finds the pad its users'
        EmitSignal(SignalName.DeviceConnectionChanged, device, true);
        DeviceCame(device);
    }

    private void RefreshJoypad(InputDeviceInfo device, int index, in JoypadReading r)
    {
        device.Index = index;
        device.Name = r.Name;
        device.Guid = r.Guid;
        if (r.Serial.Length > 0) device.Serial = r.Serial;
        device.ModelKey = r.Model;
        device.VendorId = r.Vendor;
        device.ProductId = r.Product;
        device.Profile = FindProfile(r.Name, r.Guid, r.Serial);
        device.Role = device.Profile?.Role ?? InputDeviceInfo.GuessJoypadRole(r.Name);
        if (r.Known)
        {
            device.Family = ControllerDetection.Detect(index);
            device.CanVibrate = Input.HasJoyVibration(index);
            device.HasMotionSensors = Input.HasJoyMotionSensors(index);
            device.HasLight = Input.HasJoyLight(index);
            device.Features = ControllerDetection.AvailableFeatures(index, device.Family);
        }
        else
        {
            device.Family = ControllerDetection.Detect(r.Name, r.Vendor, r.Product);
            device.Features = ControllerDetection.HardwareFeatures(device.Family) & (ControllerFeatures.Touchpad | ControllerFeatures.BackButtons | ControllerFeatures.ShareButton);
        }
        device.HardwareFeatures = ControllerDetection.HardwareFeatures(device.Family);
    }

    /// <summary>Marks the pad at an index disconnected. Returns its record.</summary>
    private InputDeviceInfo DisconnectJoypadRecord(int index)
    {
        var gone = ConnectedJoypadAt(index);
        if (gone == null) return null;
        gone.LostOrder = ++_lostCounter;
        gone.IsDeviceConnected = false;
        if (HasUsers) SyncAllDeviceOwnership();   // before anyone hears of it: no user drives the pad any more
        EmitSignal(SignalName.DeviceConnectionChanged, gone, false);
        return gone;
    }

    private string NewJoypadId(int index, string guid, string serial)
    {
        if (string.IsNullOrEmpty(guid)) return $"joypad:index{index}";
        string baseId = string.IsNullOrEmpty(serial) ? $"joypad:{guid}" : $"joypad:{guid}:{serial}";
        string id = baseId;
        for (int n = 2; GetDevice(id) != null; n++) id = $"{baseId}#{n}";
        return id;
    }

    /// <summary>
    /// Compares the registry with the joypads Godot reports and fixes any connection change that was
    /// missed (live only; done every few seconds while ticking).
    /// </summary>
    public void VerifyConnectedDevices()
    {
        EnsureBuiltinDevices();
        var connected = Input.GetConnectedJoypads();
        foreach (var index in connected)
        {
            var device = GetJoypadDevice(index);
            if (device == null || !device.IsDeviceConnected) NotifyJoypadConnection(index, true, Input.GetJoyGuid(index));
        }
        foreach (var device in _devices.ToArray())
            if (device.Kind == InputDeviceKind.Joypad && device.IsDeviceConnected && !connected.Contains(device.Index))
                NotifyJoypadConnection(device.Index, false);
        var touch = GetDevice("touch");
        if (touch != null) touch.IsDeviceConnected = DisplayServer.IsTouchscreenAvailable();
        _connectedJoypadsValid = false;
    }
}
