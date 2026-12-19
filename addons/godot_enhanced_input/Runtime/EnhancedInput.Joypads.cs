using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Joypads: connection and reconnection, and identity. A pad is recognised by its serial number or its model; a user
/// whose route claims a pad keeps it while it is missing and gets it back wherever it reconnects. A serial-less pad that could be the missing pad of several users is a question the game can answer.
/// </summary>
public partial class EnhancedInput
{
    /// <summary>A connected joypad's identity, or null (never asks Godot about a device that is not connected).</summary>
    [IgnoreMember]
    private static string GuidOf(int device)
        => JoypadFacts.IsConnected(device) ? Input.GetJoyGuid(device) : null;

    [IgnoreMember]
    private void OnJoyConnectionChanged(long device, bool connected)
    {
        if (connected) _godotJoypads.Add((int)device);
        else _godotJoypads.Remove((int)device);
        NotifyJoypadConnection((int)device, connected, connected ? GuidOf((int)device) : null);
    }

    // The pad indices Godot itself has reported connected. A pad only the game reported (NotifyJoypadConnection: tests,
    // a custom backend) is not in Godot's list, so the periodic check must not unplug it.
    private readonly HashSet<int> _godotJoypads = new();

    /// <summary>
    /// Handles a joypad connecting or disconnecting (called from Godot's signal; public for tests and custom
    /// backends).
    /// </summary>
    [IgnoreMember]
    [ApiTier(ApiTier.Extension)]
    public void NotifyJoypadConnection(int device, bool connected, string guid = null) => NotifyJoypadConnection(device, connected, guid, null, null);

    /// <summary>
    /// Handles a joypad connecting or disconnecting, with its serial number and name when known (tests and backends
    /// can pass them). A pad that comes back (matched by serial, else by model) is the record a user's route claims,
    /// under whatever index; one that could be several users' missing pads raises
    /// <see cref="JoypadReconnectAmbiguous"/>.
    /// </summary>
    [IgnoreMember]
    [ApiTier(ApiTier.Extension)]
    [ScriptBind("notify_joypad_connection", Via = nameof(ScriptNotifyJoypadConnection))]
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
        UserState chosen = returning ? ClaimerOf(info) : null;
        if (a.Pending != null && !HasReconnectListener())
            GD.PushWarning($"[GodotEnhancedInput] A pad ({info.Name}, index {device}) waits for ResolveJoypadReconnect (ReconnectPolicy.Ask), "
                           + "but nothing listens to JoypadReconnectAmbiguous: its input reaches no user until the game resolves it.");
        using var deviceArg = Variant.From(info);
        using var candidates = (Godot.Collections.Array)Views(a, device);
        using var candidatesArg = Variant.From(candidates);
        using var chosenArg = Variant.From(chosen?.View());
        EmitSignal(SignalName.JoypadReconnectAmbiguous, deviceArg, candidatesArg, chosenArg);
    }

    // Whether anything listens to JoypadReconnectAmbiguous: a C# handler, or a script connection (the entry whose
    // target is the host itself is the bridge to C# handlers, not a listener).
    [IgnoreMember]
    internal bool HasReconnectListener()
    {
        if (backing_JoypadReconnectAmbiguous != null) return true;
        using var list = Call(GodotObject.MethodName.GetSignalConnectionList, SignalName.JoypadReconnectAmbiguous);   // every copy disposed
        using var connections = list.AsGodotArray();
        foreach (var entry in connections)
        {
            using (entry)
            {
                using var connection = entry.AsGodotDictionary();
                using var callable = connection["callable"];
                if (callable.AsCallable().Target != this) return true;
            }
        }
        return false;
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

    [IgnoreMember]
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

    /// <summary>
    /// The users a just-connected pad could belong to, while its question is open (empty when there is no doubt, or
    /// once it was resolved): the open users whose routes claim, now, a missing pad of its model, lost first, first. A
    /// user that closed, changed its route or had the missing pad's claim transferred away is no candidate any more;
    /// the user the claim went to is.
    /// </summary>
    [ScriptReleasedArray("GDScript's form, not C# API: its array is released on the engine thread once Godot holds it (#169)")]
    public IReadOnlyList<InputUser> GetReconnectCandidates(InputDeviceInfo device)
    {
        var users = new List<InputUser>();
        if (AmbiguityOf(device) is { } a)
            foreach (var entry in LiveEntries(a, device.Index))
                if (!users.Contains(entry.Claimer.View())) users.Add(entry.Claimer.View());
        return users;
    }

    /// <summary>
    /// True while a pad waits for <see cref="ResolveJoypadReconnect"/> (<see cref="ReconnectPolicy.Ask"/>): its input
    /// reaches nobody until then.
    /// </summary>
    [IgnoreMember]
    public bool IsJoypadReconnectPending(InputDeviceInfo device)
        => device != null && AmbiguityOf(device) is { Pending: { } pending } && pending == device && pending.IsDeviceConnected;

    /// <summary>
    /// True while a pad that went back to a user on its own (<see cref="ReconnectPolicy.Automatic"/>, lost first) can
    /// still be given to another candidate with <see cref="ResolveJoypadReconnect"/>: until it is, once, or until the pad
    /// disconnects.
    /// </summary>
    [IgnoreMember]
    public bool IsJoypadReconnectCorrectable(InputDeviceInfo device)
        => device != null && AmbiguityOf(device) is { Pending: null } a
           && LiveEntries(a, device.Index).Exists(e => e.Identity != device);   // another candidate's pad, not where it went

    /// <summary>
    /// Answers the question about a doubtful reconnection (see <see cref="JoypadReconnectAmbiguous"/>), in either of its
    /// two cases: it resolves a pad that waits (<see cref="IsJoypadReconnectPending(InputDeviceInfo)"/>), or corrects where a pad went on
    /// its own (<see cref="IsJoypadReconnectCorrectable"/>). The pad becomes the missing pad the user's route claims now,
    /// and goes back to it; a user it had gone to has it missing again (a physical loss for that user). The question is
    /// then closed. False when the user is not a candidate now (closed, or its route no longer claims such a pad).
    /// </summary>
    [IgnoreMember]
    public bool ResolveJoypadReconnect(InputDeviceInfo device, InputUser user)
    {
        if (device == null || user == null || !IsInstanceValid(user) || !user.IsOpen || AmbiguityOf(device) is not { } a) return false;
        int index = device.Index;
        var live = LiveEntries(a, index);
        int e = live.FindIndex(x => x.Claimer == user.State || user.State.Route.ClaimsDevice(x.Identity));
        if (e < 0 || !_readings.TryGetValue(index, out var reading)) return false;
        var target = live[e];
        var current = ConnectedJoypadAt(index);
        _ambiguous.Remove(index);   // answered: no more candidates, nothing more to correct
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
            RaiseDeviceConnectionChanged(current, false);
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
    [IgnoreMember]
    internal bool IsJoypadReconnectPending(int index)
        => _ambiguous.TryGetValue(index, out var a) && a.Pending != null && a.Pending.IsDeviceConnected;

    private Godot.Collections.Array<InputUser> Views(Ambiguity a, int index)
    {
        var list = new Godot.Collections.Array<InputUser>();
        foreach (var entry in LiveEntries(a, index))
            if (!list.Contains(entry.Claimer.View())) list.Add(entry.Claimer.View());
        return list;
    }

    // A question's candidates as they stand now: each missing pad of the question that is still missing (or is the pad
    // the question is about, when it went back on its own), with the first open user whose route claims it now. A pad
    // another question gave back meanwhile, or that no open route claims any more, drops out.
    private List<(InputDeviceInfo Identity, UserState Claimer, int OldIndex)> LiveEntries(Ambiguity a, int index)
    {
        var live = new List<(InputDeviceInfo, UserState, int)>(a.Entries.Count);
        var current = ConnectedJoypadAt(index);
        foreach (var entry in a.Entries)
        {
            if (entry.Identity.IsDeviceConnected && entry.Identity != current) continue;
            if (ClaimerOf(entry.Identity) is { } claimer) live.Add((entry.Identity, claimer, entry.OldIndex));
        }
        return live;
    }

    // The first open user whose route claims a device explicitly, or null.
    private UserState ClaimerOf(InputDeviceInfo device)
    {
        foreach (var state in _world.Open)
            if (state.IsOpen && state.Route.ClaimsDevice(device)) return state;
        return null;
    }

    [IgnoreMember]
    private InputDeviceInfo ConnectedJoypadAt(int index)
    {
        foreach (var d in _devices)
            if (d.Kind == InputDeviceKind.Joypad && d.IsDeviceConnected && d.Index == index) return d;
        return null;
    }

    private JoypadReading ReadJoypad(int index, string guid, string serial, string name)
    {
        bool known = JoypadFacts.IsConnected(index);
        var r = new JoypadReading { Known = known, Guid = guid ?? string.Empty };
        r.Name = name ?? (known ? Input.GetJoyName(index) : $"Joypad {index}");
        if (known)
        {
            var facts = JoypadFacts.Read(index);
            serial ??= facts.Serial;
            (r.Vendor, r.Product) = (facts.Vendor, facts.Product);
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
        RaiseDeviceConnectionChanged(device, true);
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
    [IgnoreMember]
    private InputDeviceInfo DisconnectJoypadRecord(int index)
    {
        var gone = ConnectedJoypadAt(index);
        if (gone == null) return null;
        gone.LostOrder = ++_lostCounter;
        gone.IsDeviceConnected = false;
        if (HasUsers) SyncAllDeviceOwnership();   // before anyone hears of it: no user drives the pad any more
        RaiseDeviceConnectionChanged(gone, false);
        return gone;
    }

    [IgnoreMember]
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
    /// missed. A pad Godot does not report is disconnected, including one only the game reported with
    /// <see cref="NotifyJoypadConnection(int, bool, string)"/>. The periodic check while ticking (live only, every
    /// <see cref="DeviceCheckSeconds"/>) is gentler: it disconnects only pads Godot itself had reported, so a pad a
    /// test or a backend connected stays until the game reports it gone.
    /// </summary>
    [IgnoreMember]
    public void VerifyConnectedDevices() => VerifyConnectedDevices(onlyEngineReported: false);

    [IgnoreMember]
    private void VerifyConnectedDevices(bool onlyEngineReported)
    {
        EnsureBuiltinDevices();
        var connected = Input.GetConnectedJoypads();
        foreach (var index in connected)
        {
            _godotJoypads.Add(index);
            var device = GetJoypadDevice(index);
            if (device == null || !device.IsDeviceConnected) NotifyJoypadConnection(index, true, Input.GetJoyGuid(index));
        }
        foreach (var device in _devices.ToArray())
        {
            if (device.Kind != InputDeviceKind.Joypad || !device.IsDeviceConnected || connected.Contains(device.Index)) continue;
            if (_godotJoypads.Remove(device.Index) || !onlyEngineReported) NotifyJoypadConnection(device.Index, false);
        }
        var touch = GetDevice("touch");
        if (touch != null) touch.IsDeviceConnected = DisplayServer.IsTouchscreenAvailable();
        _connectedJoypadsValid = false;
    }
}
