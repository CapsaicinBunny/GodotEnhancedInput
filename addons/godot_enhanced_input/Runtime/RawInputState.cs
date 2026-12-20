using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Decides whether one exact raw channel (with its device or finger) is hidden from the reader.</summary>
internal interface IChannelMask
{
    /// <summary>True when the channel must read as zero.</summary>
    bool IsMasked(in SourceKey exactKey);
}

/// <summary>
/// The raw input one user has received. Events only write here; all evaluation happens when the
/// user ticks.
///
/// Every on/off change of a channel (press, release, an axis leaving or returning to zero, and a cut-off
/// with its reason) is queued with a sequence number, the input event it came from and the time it
/// arrived. A tick evaluates the queue in steps, one input event at a time (a channel that changes
/// twice within one event, like a stick reversal, splits it), in arrival order; so every change
/// received since the last tick is processed in that tick, in order, at the moment it arrived. Changes
/// that do not cross zero (an axis moving from 0.4 to 0.7) simply update the latest value. The tick's
/// final step is "now": it carries the frame's per-frame amounts (mouse motion, scrolling, drags,
/// gestures).
/// </summary>
internal sealed partial class RawInputState
{

    /// <summary>
    /// Counts the changes to what this state reads as (every write, step, cut-off and clear), so a reader may keep an
    /// answer worked out from it while the count and the step's view (<see cref="View"/>) stay the same.
    /// </summary>
    internal ulong Version;

    /// <summary>Which changes the current step observes (see <see cref="ObserveBefore"/> and <see cref="PeekBefore"/>).</summary>
    internal long View => _boundary;

    private readonly Dictionary<SourceKey, Vector4> _current = new();
    private readonly Dictionary<SourceKey, ChannelQueue> _pending = new();
    private readonly List<ChannelQueue> _active = new();
    private long _sequence;
    private long _groupCounter;
    private long _currentGroup;
    private int _groupDepth;
    private long _boundary = long.MaxValue;
    private long _savedBoundary = long.MaxValue;
    private bool _frameStep = true;
    private ulong _windowStart, _windowEnd;
    private bool _useStamps;
    private bool _clearing;
    private readonly HashSet<SourceKey> _present = new();
    private readonly HashSet<SourceKey> _absolute = new();

    /// <summary>The clock changes are stamped with, in microseconds (Godot's monotonic clock by default).</summary>
    public System.Func<ulong> Clock { get; set; } = EngineClock;

    private static readonly System.Func<ulong> EngineClock = Time.GetTicksUsec;

    /// <summary>
    /// When non-zero, the moment (microseconds on <see cref="Clock"/>) the changes written now arrived, instead of the
    /// clock's reading: a backend that knows when the hardware reported a change (see
    /// <see cref="InputBackend.SetControl(string, int, string, Vector4, ulong)"/>).
    /// </summary>
    public ulong ArrivalOverride { get; set; }

    /// <summary>When set (not NaN), changes are placed at this fraction of the coming tick instead of by their arrival time (replays).</summary>
    public double FractionOverride { get; set; } = double.NaN;

    /// <summary>While true, cut-offs and clears are ignored (a replay owns the state).</summary>
    public bool Frozen { get; set; }

    /// <summary>Raised for every cut-off (key, reason) and once for a full clear (null key), for recording.</summary>
    public event System.Action<SourceKey?, InputEndReason> CutOff;

    private readonly Dictionary<SourceKey, InputEndReason> _canceled = new();
    private readonly Dictionary<RawKind, SortedSet<int>> _devices = new();
    private readonly SortedSet<int> _joyDevices = new();
    private readonly SortedSet<int> _fingers = new();
    private Vector2 _wheel;

    // Gestures (fingers tracked from touch events; values summed per tick).
    private readonly Dictionary<int, Vector2> _gestureFingers = new();
    private readonly Dictionary<int, (Vector2 Start, Vector2 Velocity)> _gestureTracks = new();
    private float _pinch;
    private float _rotate;
    private Vector2 _twoFingerDrag;
    private Vector2 _swipe;

    /// <summary>The shortest finger travel, in pixels, that counts as a swipe.</summary>
    public float SwipeMinDistance { get; set; } = 60f;

    /// <summary>The slowest finger speed at release, in pixels per second, that counts as a swipe.</summary>
    public float SwipeMinSpeed { get; set; } = 400f;
    private readonly Dictionary<int, Vector2> _touchDrag = new();
    private readonly Dictionary<string, Vector4> _virtualDelta = new(System.StringComparer.Ordinal);
    private readonly Dictionary<SourceKey, SourceKey> _physicalOf = new();
    private readonly List<SourceKey> _scratch = new();
    private Vector2 _motion;
    private Vector2 _screenMotion;
    private Vector2 _position;

    /// <summary>Mouse movement summed since the last tick.</summary>
    public Vector2 MouseMotion => _motion;

    /// <summary>Mouse movement in unscaled screen coordinates summed since the last tick.</summary>
    public Vector2 MouseScreenMotion => _screenMotion;

    /// <summary>Last known mouse position in viewport pixels.</summary>
    public Vector2 MousePosition => _position;

    /// <summary>Scrolling summed since the last tick (wheel notches and trackpad pans), down and right positive.</summary>
    public Vector2 MouseWheel => _wheel;

    /// <summary>
    /// Ignore mouse events that Godot generates from touches (Emulate Mouse From Touch), so one touch is
    /// not also a click. On by default.
    /// </summary>
    public bool IgnoreTouchEmulatedMouse { get; set; } = true;

    /// <summary>Joypad devices this state has seen.</summary>
    public IReadOnlyCollection<int> JoypadDevices => _joyDevices;

    /// <summary>Touch fingers this state has seen.</summary>
    public IReadOnlyCollection<int> Fingers => _fingers;

    private static Vector4 V4(float x, float y, float z) => new(x, y, z, 0f);

    /// <summary>Sets a channel's value (three components; the fourth is zero).</summary>
    public void Set(in SourceKey key, Vector3 value) => Set(key, new Vector4(value.X, value.Y, value.Z, 0f));

    /// <summary>Sets a channel's value from a rotation (x, y, z, w).</summary>
    public void Set(in SourceKey key, Quaternion value) => Set(key, new Vector4(value.X, value.Y, value.Z, value.W));

    /// <summary>
    /// How analog channels (axes, pressure, backend controls, virtual controls) are sampled between ticks.
    /// <see cref="GodotEnhancedInput.AnalogSampling.Extremes"/> (default) keeps every turning point, so a
    /// trigger squeezed past a threshold and back within one frame is seen past it.
    /// </summary>
    public AnalogSampling AnalogSampling { get; set; } = AnalogSampling.Extremes;

    /// <summary>How far an analog value must move back from a peak or dip before the turning point is kept (filters resting noise).</summary>
    public float AnalogBand { get; set; } = 0.02f;

    private AnalogSampling SamplingOf(in SourceKey key)
    {
        if (_absolute.Contains(key)) return AnalogSampling.Latest;   // poses and gaze: the latest reading is what matters
        return key.Kind is RawKind.JoyAxis or RawKind.PenPressure or RawKind.InputMapAction or RawKind.DeviceControl or RawKind.Virtual
            ? AnalogSampling
            : AnalogSampling.Latest;
    }

    /// <summary>
    /// While set, what is written is the game's own input (<see cref="InputUser.Feed"/>), not Godot's: the stuck-key
    /// check (<see cref="ReleaseStuck"/>) leaves such a channel alone until Godot's input writes it again.
    /// </summary>
    internal bool WritingFed;

    private readonly HashSet<SourceKey> _fed = new();
    private bool _hasUnorderedKeyboardMouseValue;
    internal bool HasUnorderedKeyboardMouseValue => _hasUnorderedKeyboardMouseValue;

    /// <summary>
    /// Sets a channel's value. Changes that cross zero, tracking gained, and (per <see cref="AnalogSampling"/>)
    /// analog turning points are queued, so the tick evaluates them in order; other movement updates the
    /// latest value.
    /// </summary>
    public void Set(in SourceKey key, Vector4 value)
    {
        Version++;
        var before = GetCurrent(key);
        if (before == Vector4.Zero && value != Vector4.Zero) _pressOrder[key] = ++_pressCounter;
        bool presentBefore = _present.Contains(key);
        bool crossing = (before != Vector4.Zero) != (value != Vector4.Zero);
        _pending.TryGetValue(key, out var queue);
        // A new record (a skeleton, a custom value) is a whole sample: always its own change, even when the value is the same.
        bool newRecord = _payloadBefore.Count != 0 && _payloadBefore.ContainsKey(key);
        if (crossing || newRecord || (!presentBefore && _absolute.Contains(key)))
        {
            queue ??= QueueOf(key);
            Enqueue(queue, value, before, -1, present: true, presentBefore);
            queue.Peak = value;
            queue.Trend = 0;
        }
        else if (value != before && value != Vector4.Zero)
        {
            // Backends may write a whole vector to a key channel. Its X component can change
            // independently of the queue's zero-vector crossing test.
            if (key.IsKey && before.X != value.X) KeyEvaluationVersion++;
            switch (SamplingOf(key))
            {
                case AnalogSampling.Latest:
                    // The queued change shows the latest value, when that moves nothing ahead of other input: the change
                    // belongs to the event being written, or nothing was queued on any channel since it. Otherwise the
                    // latest value is a change of its own, in its own place in the order (and its own event).
                    if (queue != null && queue.Count > 0)
                    {
                        if (MayReplaceLast(queue)) queue.ReplaceLast(value);
                        else Enqueue(queue, value, before, -1, present: true, presentBefore);
                    }
                    break;
                case AnalogSampling.All:
                    Enqueue(queue ?? QueueOf(key), value, before, -1, present: true, presentBefore);
                    break;
                default:
                    TrackExtreme(queue ?? QueueOf(key), before, value, presentBefore);
                    break;
            }
        }

        // A fixed keyboard or mouse channel is its own provenance unless its magnitude
        // can be unordered. Keep the general lookup after a raw write that can do so.
        if (!_hasUnorderedKeyboardMouseValue && float.IsNaN(value.X + value.Y + value.Z + value.W) && key.IsKeyboardMouse)
            _hasUnorderedKeyboardMouseValue = true;
        _current[key] = value;
        if (WritingFed) _fed.Add(key);
        else if (_fed.Count != 0) _fed.Remove(key);
        _present.Add(key);
        SetSampleMetadata(key, preserveSequence: false);
        var observer = Observer;
        if (observer != null) Observe(observer, key, value);
        // A present backend control already registered its device. A route or backend removal
        // clears presence before it can remove the device from the index.
        if (key.Device >= 0 && key.IsPerDevice && (key.Kind != RawKind.DeviceControl || !presentBefore ||
            observer != null || !ReferenceEquals(Clock, EngineClock)))
        {
            if (!_devices.TryGetValue(key.Kind, out var set)) _devices[key.Kind] = set = new SortedSet<int>();
            if (set.Add(key.Device)) _devicesVersion++;
            if (key.IsJoypad)
            {
                _joyDevices.Add(key.Device);
                if (_leavingJoypads.Count != 0) _leavingJoypads.Remove(key.Device);
            }
            if (key.IsTouch && _fingers.Add(key.Device)) _devicesVersion++;
        }
    }

    private uint _sampleSequence;
    private struct SampleMetadata
    {
        public uint Sequence;
        public ulong Stamp;
    }

    private readonly Dictionary<SourceKey, SampleMetadata> _sampleMetadata = new();
    private readonly Dictionary<SourceKey, object> _payloadOf = new();

    /// <summary>
    /// Attaches a record to a channel (a skeleton snapshot, a custom device's record), next to its value. Set it
    /// before the channel's value, inside the same sample. Cut-offs and clears drop it.
    /// </summary>
    public void SetPayload(in SourceKey key, object payload)
    {
        Version++;
        NotePayloadBefore(key);
        if (payload == null) _payloadOf.Remove(key);
        else _payloadOf[key] = payload;
    }

    // The record a channel had before its next queued change (kept until that change is queued).
    private readonly Dictionary<SourceKey, object> _payloadBefore = new();

    private void NotePayloadBefore(in SourceKey key)
    {
        if (!_payloadBefore.ContainsKey(key)) _payloadBefore[key] = _payloadOf.TryGetValue(key, out var payload) ? payload : null;
    }

    /// <summary>
    /// The record attached to a channel, or null — as the current evaluation step observes it: a record committed with
    /// a later input event of the frame is not seen before that event's step.
    /// </summary>
    public object PayloadOf(in SourceKey key)
    {
        if (_payloadOf.Count == 0 && _pending.Count == 0) return null;
        if (_pending.TryGetValue(key, out var queue) && queue.Count > 0) return queue.FirstSeq < _boundary ? queue.FirstPayload : queue.BasePayload;
        return _payloadOf.TryGetValue(key, out var payload) ? payload : null;
    }
    private void SetSampleMetadata(in SourceKey key, bool preserveSequence)
    {
        if (!IsStamped(key.Kind))
        {
            if (_sampleSequence != 0)
                CollectionsMarshal.GetValueRefOrAddDefault(_sampleMetadata, key, out _).Sequence = _sampleSequence;
            else if (!preserveSequence && _sampleMetadata.Count != 0)
                _sampleMetadata.Remove(key);
            return;
        }

        ref var metadata = ref CollectionsMarshal.GetValueRefOrAddDefault(_sampleMetadata, key, out _);
        if (!preserveSequence || _sampleSequence != 0) metadata.Sequence = _sampleSequence;
        if (StampOverride != 0)
            metadata.Stamp = StampOverride;
        else if (ReferenceEquals(Clock, EngineClock))
            metadata.Stamp = Time.GetTicksUsec();
        else
        {
            // User clocks can read or modify this state. Reacquire the slot after invoking one.
            ulong stamp = Clock();
            CollectionsMarshal.GetValueRefOrAddDefault(_sampleMetadata, key, out _).Stamp = stamp;
        }
    }

    // Channels whose write times structured samples report (touch, pens, backend controls, the pointer ray).
    private static bool IsStamped(RawKind kind) => kind is RawKind.TouchPressed or RawKind.TouchPosition or RawKind.TouchPressure
        or RawKind.TouchVelocity or RawKind.PenPressure or RawKind.PenTilt or RawKind.PenEraser or RawKind.DeviceControl
        or RawKind.PointerRayOrigin or RawKind.PointerRayDirection;

    /// <summary>
    /// Starts committing one whole sample (a pose): every channel written until <see cref="EndSample"/> belongs to
    /// one input event (so no tick step ever splits it) and carries <paramref name="sequence"/> (see <see cref="SequenceOf"/>).
    /// </summary>
    public void BeginSample(uint sequence)
    {
        BeginEventGroup();
        _sampleSequence = sequence;
    }

    /// <summary>Ends a sample started with <see cref="BeginSample"/>.</summary>
    public void EndSample()
    {
        _sampleSequence = 0;
        EndEventGroup();
    }

    /// <summary>The sequence of the whole sample a channel was last written with (0: written on its own).</summary>
    public uint SequenceOf(in SourceKey key) => _sampleMetadata.TryGetValue(key, out var metadata) ? metadata.Sequence : 0;

    /// <summary>When a touch, pen, backend or pointer-ray channel (or the mouse position) was last written, in microseconds on <see cref="Clock"/> (0: never).</summary>
    public ulong StampOf(in SourceKey key)
    {
        if (key.Kind == RawKind.MousePosition) return _positionStamp;
        return _sampleMetadata.TryGetValue(key, out var metadata) ? metadata.Stamp : 0;
    }

    private ulong _positionStamp;

    /// <summary>
    /// When non-zero, the time written channels are stamped with instead of <see cref="Clock"/> (a replay stamps
    /// each input with its recorded moment, so samples carry the same times however fast the replay runs).
    /// </summary>
    public ulong StampOverride { get; set; }

    private ulong Stamp() => StampOverride != 0 ? StampOverride : Clock();

    /// <summary>
    /// Receives every value written to a channel (hardware diagnostics, see <see cref="InputChannelMonitor"/>).
    /// Null by default: nothing extra is done per value. One that throws is logged (once while it keeps failing, once
    /// when it works again) and the channel is written all the same.
    /// </summary>
    public IRawInputObserver Observer { get; set; }

    // An observer that throws, logged as a run of failures (created at the first one) (owner decision D4 of the Step 7
    // closure, #149): its failure does not stop the write, so the channel, its device and what is evaluated from it are
    // as without the observer.
    private FaultRuns _observerFaults;
    private const string ObserverCall = nameof(IRawInputObserver.OnChannelSet);

    // Tests: the lines logged for a failing observer and its recoveries.
    internal int ObserverFaultsLogged => _observerFaults?.Logged ?? 0;
    internal int ObserverRecoveriesLogged => _observerFaults?.Recoveries ?? 0;

    private void Observe(IRawInputObserver observer, in SourceKey key, Vector4 value)
    {
        try
        {
            observer.OnChannelSet(key, value, Clock());
            _observerFaults?.Succeeded(observer, ObserverCall);
        }
        catch (System.Exception e) when (FaultRuns.Recoverable(e)) { (_observerFaults ??= new FaultRuns()).Failed(observer, ObserverCall, e); }
    }

    /// <summary>
    /// Whether a pen has shown itself (a pressure between 0 and 1, tilt or the eraser). Until then motion events are
    /// the mouse's: a mouse dragged with its left button reports pressure 1 on some platforms, which is not a pen.
    /// </summary>
    public bool PenSeen { get; set; }

    /// <summary>Adds every channel whose current value has at least <paramref name="threshold"/> magnitude.</summary>
    public void CollectActiveChannels(List<SourceKey> into, float threshold = 0.0001f)
    {
        float min = threshold * threshold;
        foreach (var pair in _current)
            if (pair.Value != Vector4.Zero && pair.Value.LengthSquared() >= min
                && pair.Key.Kind is RawKind.PhysicalKey or RawKind.LogicalKey or RawKind.MouseButton or RawKind.JoyButton or RawKind.JoyAxis)
                into.Add(pair.Key);
    }

    /// <summary>
    /// Releases keys and buttons this state holds that Godot's <c>Input</c> reports as not held (their
    /// release never reached the user). Never presses anything. Returns how many were released.
    /// </summary>
    public int ReleaseStuck()
    {
        Version++;
        _scratch.Clear();
        foreach (var pair in _current)
        {
            if (pair.Value == Vector4.Zero || (_fed.Count != 0 && _fed.Contains(pair.Key))) continue;
            var key = pair.Key;
            bool held = key.Kind switch
            {
                RawKind.PhysicalKey => Input.IsPhysicalKeyPressed(key.KeyCode),
                RawKind.LogicalKey => Input.IsKeyPressed(key.KeyCode),
                RawKind.KeyLabel => Input.IsKeyLabelPressed(key.KeyCode),
                RawKind.MouseButton => IsWheel((MouseButton)key.Code) || Input.IsMouseButtonPressed((MouseButton)key.Code),
                RawKind.JoyButton when key.Device >= 0 => Input.IsJoyButtonPressed(key.Device, (JoyButton)key.Code),
                _ => true,
            };
            if (!held) _scratch.Add(key);
        }
        for (int i = 0; i < _scratch.Count; i++) Set(_scratch[i], Vector4.Zero);
        return _scratch.Count;
    }

    /// <summary>Adds scrolling for this tick.</summary>
    public void AddWheel(Vector2 amount)
    {
        Version++;
        _wheel += amount;
    }

    private static readonly SortedSet<int> NoDevices = new();

    /// <summary>The devices (or fingers) that have written a channel of this kind.</summary>
    public IReadOnlyCollection<int> DevicesWithChannel(RawKind kind) => DevicesOf(kind);

    private int _devicesVersion;
    private readonly Dictionary<RawKind, (int Version, int[] List)> _deviceLists = new();

    /// <summary>
    /// The devices (or fingers) that have written a channel of this kind, lowest first, as a list that is only
    /// rebuilt when devices come or go (read it by index: nothing is allocated per reading).
    /// </summary>
    public IReadOnlyList<int> DeviceList(RawKind kind)
    {
        if (_deviceLists.TryGetValue(kind, out var cached) && cached.Version == _devicesVersion) return cached.List;
        var set = DevicesOf(kind);
        var list = new int[set.Count];
        set.CopyTo(list);
        _deviceLists[kind] = (_devicesVersion, list);
        return list;
    }

    private SortedSet<int> DevicesOf(RawKind kind)
    {
        if (kind is RawKind.TouchPressed or RawKind.TouchPosition or RawKind.TouchDrag or RawKind.TouchPressure or RawKind.TouchVelocity) return _fingers;
        return _devices.TryGetValue(kind, out var set) ? set : NoDevices;
    }

    /// <summary>Sets a scalar channel's value.</summary>
    public void Set(in SourceKey key, float value) => Set(key, V4(value, 0f, 0f));

    /// <summary>Adds to a virtual control for this tick only (three components).</summary>
    public void AddVirtualDelta(string name, Vector3 delta) => AddVirtualDelta(name, new Vector4(delta.X, delta.Y, delta.Z, 0f));

    /// <summary>Adds to a virtual control for this tick only (on top of its held value).</summary>
    public void AddVirtualDelta(string name, Vector4 delta)
    {
        Version++;
        name ??= string.Empty;
        _virtualDelta[name] = (_virtualDelta.TryGetValue(name, out var sum) ? sum : Vector4.Zero) + delta;
    }

    /// <summary>Adds finger movement for this tick.</summary>
    public void AddTouchDrag(int finger, Vector2 relative)
    {
        Version++;
        _touchDrag[finger] = (_touchDrag.TryGetValue(finger, out var sum) ? sum : Vector2.Zero) + relative;
        if (_fingers.Add(finger)) _devicesVersion++;
    }

    private readonly Dictionary<SourceKey, ulong> _pressOrder = new();
    private ulong _pressCounter;

    /// <summary>
    /// When a channel last went from zero to non-zero, as an ever-increasing count (larger = later; 0 = never).
    /// For "any device" channels, the latest of the devices.
    /// </summary>
    public ulong PressOrder(in SourceKey key)
    {
        if (_pressOrder.TryGetValue(key, out var order)) return order;
        if (!key.IsPerDevice || key.Device != SourceKey.AnyDevice) return 0;
        ulong latest = 0;
        var devices = DeviceList(key.Kind);
        for (int n = 0; n < devices.Count; n++)
            if (_pressOrder.TryGetValue(key with { Device = devices[n] }, out var o) && o > latest) latest = o;
        return latest;
    }

    /// <summary>The value last written to a channel, ignoring changes not yet observed by a tick.</summary>
    public Vector4 GetCurrent(in SourceKey key) => _current.TryGetValue(key, out var v) ? v : Vector4.Zero;

    /// <summary>Adds mouse movement for this tick.</summary>
    public void AddMouseMotion(Vector2 relative)
    {
        Version++;
        _motion += relative;
    }

    /// <summary>Updates the mouse position.</summary>
    public void SetMousePosition(Vector2 position)
    {
        Version++;
        _position = position;
        _positionStamp = Stamp();
    }

    /// <summary>
    /// The physical key behind a logical or label key, as learned from the key events received (so
    /// that consuming "Space" means the same key whichever way a binding names it). A side is dropped:
    /// consuming Left Shift consumes Shift. Both mouse motion channels refer to the same physical input.
    /// </summary>
    public SourceKey PhysicalOf(in SourceKey key)
        => (key.Kind is RawKind.LogicalKey or RawKind.KeyLabel && _physicalOf.TryGetValue(key, out var physical) ? physical : key)
            .WithoutMouseCoordinateSpace().WithoutSide();

    /// <summary>The value a channel has for this tick (see the class summary). Nothing is masked.</summary>
    public Vector4 Read(in SourceKey key) => Read(key, null);

    /// <summary>
    /// The value a channel has for this tick. Channels with <see cref="SourceKey.AnyDevice"/> read the
    /// strongest unmasked device (joypads) or finger (touch); a masked exact channel reads zero.
    /// </summary>
    public Vector4 Read(in SourceKey key, IChannelMask mask)
    {
        switch (key.Kind)
        {
            case RawKind.MouseMotion:
                return !_frameStep || Masked(mask, key) ? Vector4.Zero : V4(_motion.X, _motion.Y, 0f);
            case RawKind.MouseScreenMotion:
                return !_frameStep || Masked(mask, key) ? Vector4.Zero : V4(_screenMotion.X, _screenMotion.Y, 0f);
            case RawKind.MouseWheel:
                return !_frameStep || Masked(mask, key) ? Vector4.Zero : V4(_wheel.X, _wheel.Y, 0f);
            case RawKind.Gesture:
                if (!_frameStep || Masked(mask, key)) return Vector4.Zero;
                return (GestureChannel)key.Code switch
                {
                    GestureChannel.Pinch => V4(_pinch, 0f, 0f),
                    GestureChannel.Rotate => V4(_rotate, 0f, 0f),
                    GestureChannel.TwoFingerDrag => V4(_twoFingerDrag.X, _twoFingerDrag.Y, 0f),
                    _ => V4(_swipe.X, _swipe.Y, 0f),
                };
            case RawKind.MousePosition:
                return Masked(mask, key) ? Vector4.Zero : V4(_position.X, _position.Y, 0f);
            case RawKind.Virtual:
            {
                if (Masked(mask, key)) return Vector4.Zero;
                var held = Observed(key);
                return _frameStep && _virtualDelta.TryGetValue(key.Name ?? string.Empty, out var delta) ? held + delta : held;
            }
            case RawKind.TouchDrag:
            {
                if (!_frameStep) return Vector4.Zero;
                if (key.Device >= 0)
                    return Masked(mask, key) || !_touchDrag.TryGetValue(key.Device, out var d) ? Vector4.Zero : V4(d.X, d.Y, 0f);
                var sum = Vector2.Zero;
                foreach (var pair in _touchDrag)
                    if (!Masked(mask, key with { Device = pair.Key })) sum += pair.Value;
                return V4(sum.X, sum.Y, 0f);
            }
            case RawKind.TouchPosition when key.Device == SourceKey.AnyDevice:
            {
                int finger = SelectedDevice(key, mask);
                return finger < 0 ? Vector4.Zero : GetCurrent(key with { Device = finger });
            }
            case RawKind.TouchPosition:
                return Masked(mask, key) ? Vector4.Zero : GetCurrent(key);
        }

        if (key.Device == SourceKey.AnyDevice && key.IsPerDevice)
        {
            int device = SelectedDevice(key, mask);
            return device < 0 ? Vector4.Zero : Observed(key with { Device = device });
        }

        return Masked(mask, key) ? Vector4.Zero : Observed(key);
    }

    /// <summary>
    /// The device (or finger) a channel on any device is read from (<see cref="Read(in SourceKey, IChannelMask)"/>):
    /// the unmasked device whose value is strongest — of equals, the lowest-numbered — or, for a touch position, the
    /// lowest-numbered finger down. −1 when none gives it a value. Consumption asks this too, so what a binding claims
    /// on any device is the device its reading takes (InputPlayer.Consumption.cs).
    /// </summary>
    public int SelectedDevice(in SourceKey key, IChannelMask mask)
    {
        if (!key.IsPerDevice || key.Device != SourceKey.AnyDevice) return key.Device;
        if (key.Kind == RawKind.TouchPosition)
        {
            var fingers = DeviceList(RawKind.TouchPressed);
            for (int n = 0; n < fingers.Count; n++)
            {
                int finger = fingers[n];
                if (Masked(mask, key with { Device = finger })) continue;
                if (Observed(SourceKey.ForTouch(TouchChannel.Pressed, finger)) != Vector4.Zero) return finger;
            }
            return -1;
        }
        var devices = DeviceList(key.Kind);
        int best = -1;
        float bestStrength = 0f;
        for (int n = 0; n < devices.Count; n++)
        {
            var exact = key with { Device = devices[n] };
            if (Masked(mask, exact)) continue;
            float strength = Observed(exact).LengthSquared();
            if (strength > bestStrength) (best, bestStrength) = (devices[n], strength);
        }
        return best;
    }

    /// <summary>
    /// Both axes of a joypad stick, taken together from one device: the given one, or — for
    /// <see cref="SourceKey.AnyDevice"/> — the unmasked device whose stick is pushed furthest (<see cref="SelectedStick"/>).
    /// Two pads never combine into a direction neither of them points.
    /// </summary>
    public Vector2 ReadStick(JoyAxis x, JoyAxis y, int device, IChannelMask mask = null)
    {
        if (device < 0) device = SelectedStick(x, y, mask);
        return device < 0 ? Vector2.Zero : StickOf(x, y, device, mask);
    }

    /// <summary>The pad an any-pad stick is read from: the unmasked one pushed furthest, of equals the lowest-numbered; −1 when none is pushed.</summary>
    public int SelectedStick(JoyAxis x, JoyAxis y, IChannelMask mask)
    {
        int best = -1;
        float bestStrength = 0f;
        var devices = DeviceList(RawKind.JoyAxis);
        for (int n = 0; n < devices.Count; n++)
        {
            float strength = StickOf(x, y, devices[n], mask).LengthSquared();
            if (strength > bestStrength) (best, bestStrength) = (devices[n], strength);
        }
        return best;
    }

    private Vector2 StickOf(JoyAxis x, JoyAxis y, int device, IChannelMask mask)
    {
        var kx = SourceKey.ForJoyAxis(x, device);
        var ky = SourceKey.ForJoyAxis(y, device);
        return new Vector2(Masked(mask, kx) ? 0f : Observed(kx).X, Masked(mask, ky) ? 0f : Observed(ky).X);
    }

    private static bool Masked(IChannelMask mask, in SourceKey key) => mask != null && mask.IsMasked(key);

    private ulong _analogRun = 1;

    /// <summary>Called by the user after each tick: clears per-frame data (mouse motion, scrolling, drags, gestures).</summary>
    public void EndTick()
    {
        Version++;
        // A tick can leave queued edges behind. Reclaim a canceled control after its last edge is observed.
        if (_retiredChannels.Count > 0) _retiredChannels.RemoveWhere(ReclaimRetiredChannel);
        _analogRun++;   // the next sample on each analog channel starts a fresh run
        _frameStep = true;
        _motion = _screenMotion = Vector2.Zero;
        _wheel = Vector2.Zero;
        _touchDrag.Clear();
        _virtualDelta.Clear();
        _pinch = 0f;
        _rotate = 0f;
        _twoFingerDrag = Vector2.Zero;
        _swipe = Vector2.Zero;
    }

    /// <summary>Forgets everything (e.g. when the window loses focus). Held channels are cut off, not released.</summary>
    public void Clear() => Clear(InputEndReason.Cleared);

    /// <summary>
    /// Forgets everything; held channels are cut off for <paramref name="reason"/> (queued, so the tick sees
    /// them end canceled). Ignored while <see cref="Frozen"/> unless <paramref name="force"/>.
    /// </summary>
    public void Clear(InputEndReason reason, bool force = false)
    {
        Version++;
        if (Frozen && !force) return;
        bool frozen = Frozen;
        Frozen = false;
        _clearing = true;
        try
        {
            _scratch.Clear();
            foreach (var key in _current.Keys) _scratch.Add(key);
            foreach (var queue in _pending.Values)
                if (queue.Count > 0 && !_current.ContainsKey(queue.Key)) _scratch.Add(queue.Key);
            // One clear is one input event (see CancelWhere).
            BeginEventGroup();
            try { foreach (var key in _scratch) Cancel(key, reason); }
            finally { EndEventGroup(); }
        }
        finally
        {
            _clearing = false;
            Frozen = frozen;
        }
        _present.Clear();
        _fed.Clear();
        CutOff?.Invoke(null, reason);
        _wheel = Vector2.Zero;
        _gestureFingers.Clear();
        _gestureTracks.Clear();
        _pinch = _rotate = 0f;
        _twoFingerDrag = _swipe = Vector2.Zero;
        _touchDrag.Clear();
        _virtualDelta.Clear();
        _motion = _screenMotion = Vector2.Zero;
    }

    /// <summary>Forgets all channels of one joypad (e.g. when it disconnects). Held channels are cut off, not released.</summary>
    public void ClearDevice(int device, InputEndReason reason = InputEndReason.DeviceDisconnected)
    {
        Version++;
        if (Frozen) return;
        CancelWhere(static (in SourceKey key, int device, string _) => key.IsJoypad && key.Device == device, device, null, reason);
        // Its cut-offs are queued: until they are observed it stays listed, so the step before the loss still reads the
        // pad as it was (an action it holds there ends at the loss, canceled for it, not released a step early).
        if (HasQueuedJoypadChanges(device)) _leavingJoypads.Add(device);
        else ForgetJoypad(device);
    }

    // Disconnected pads whose queued cut-offs have not been observed yet (see ClearDevice).
    private readonly HashSet<int> _leavingJoypads = new();

    private bool HasQueuedJoypadChanges(int device)
    {
        for (int i = 0; i < _active.Count; i++)
            if (_active[i].Count > 0 && _active[i].Key.IsJoypad && _active[i].Key.Device == device) return true;
        return false;
    }

    private void ForgetJoypad(int device)
    {
        _leavingJoypads.Remove(device);
        _joyDevices.Remove(device);
        foreach (var pair in _devices)
            if (pair.Key is RawKind.JoyButton or RawKind.JoyAxis or RawKind.Motion or RawKind.JoyTouchpad) pair.Value.Remove(device);
        _devicesVersion++;
    }

    // After a step: a leaving pad whose cut-offs have all been observed is forgotten.
    private void ForgetLeftJoypads()
    {
        if (_leavingJoypads.Count == 0) return;
        _leftScratch.Clear();
        foreach (int device in _leavingJoypads)
            if (!HasQueuedJoypadChanges(device)) _leftScratch.Add(device);
        foreach (int device in _leftScratch) ForgetJoypad(device);
    }

    private readonly List<int> _leftScratch = new();

    /// <summary>Forgets all channels of one custom device (e.g. when its backend removes it). Held channels are cut off.</summary>
    public void ClearCustomDevice(string deviceType, int device, InputEndReason reason = InputEndReason.DeviceDisconnected)
    {
        Version++;
        if (Frozen) return;
        CancelWhere(static (in SourceKey key, int device, string prefix)
                => key.Kind == RawKind.DeviceControl && key.Device == device && key.Name != null && key.Name.StartsWith(prefix, System.StringComparison.Ordinal),
            device, deviceType + "/", reason, retire: true);
    }

    /// <summary>Cuts off every touch channel (fingers move to another user, or the touchscreen is taken away).</summary>
    public void ClearTouch(InputEndReason reason = InputEndReason.DeviceReassigned)
    {
        Version++;
        if (Frozen) return;
        CancelWhere(static (in SourceKey key, int _, string _) => IsTouchScreen(key), 0, null, reason);
        _touchDrag.Clear();
        _gestureFingers.Clear();
        _gestureTracks.Clear();
    }

    /// <summary>
    /// The channels a window gives: keys, mouse buttons, pen, touch (with the handheld's sensors, which go with the
    /// touchscreen) and game actions; what <see cref="ClearKeyboardMouse"/>, <see cref="ClearTouch"/> and
    /// <see cref="ClearInputMapActions"/> cut together.
    /// </summary>
    internal static bool IsWindowChannel(in SourceKey key)
        => IsKeyboardMouse(key) || key.Kind == RawKind.InputMapAction || IsTouchScreen(key);

    // The touchscreen's channels: its contacts, the count of fingers down, and the handheld's motion sensors, which go
    // with it.
    private static bool IsTouchScreen(in SourceKey key) => key.IsTouch || key.Kind == RawKind.TouchCount || IsHandheldMotion(key);

    // Keys, mouse buttons and pen: what moves with the keyboard and mouse.
    private static bool IsKeyboardMouse(in SourceKey key)
        => key.Kind is RawKind.PhysicalKey or RawKind.LogicalKey or RawKind.KeyLabel || IsMousePointer(key);

    // The mouse pointer's channels: its buttons and the pen.
    private static bool IsMousePointer(in SourceKey key)
        => key.Kind is RawKind.MouseButton or RawKind.PenPressure or RawKind.PenTilt or RawKind.PenEraser;

    // The handheld's own motion sensors, which go with its touchscreen.
    private static bool IsHandheldMotion(in SourceKey key) => key.Kind == RawKind.Motion && key.Device == SourceKey.Handheld;

    private delegate bool KeyFilter(in SourceKey key, int number, string text);

    // Cuts off every current channel the filter matches (retired too, with retire). Each caller passes a static lambda
    // (a cached delegate) and its arguments, so nothing is allocated.
    private void CancelWhere(KeyFilter filter, int number, string text, InputEndReason reason, bool retire = false)
    {
        _scratch.Clear();
        foreach (var key in _current.Keys)
            if (filter(key, number, text)) _scratch.Add(key);
        // One loss is one input event: no step sees part of it (a pose with some of its parts gone, a reading above let go
        // of a device whose other channels still look held below).
        BeginEventGroup();
        try
        {
            foreach (var key in _scratch)
            {
                if (retire) _retiredChannels.Add(key);
                Cancel(key, reason);
            }
        }
        finally { EndEventGroup(); }
    }

    /// <summary>Cuts off every game action channel (InputEventAction input of a window that is no longer the user's).</summary>
    public void ClearInputMapActions(InputEndReason reason = InputEndReason.DeviceReassigned)
    {
        Version++;
        if (Frozen) return;
        CancelWhere(static (in SourceKey key, int _, string _) => key.Kind == RawKind.InputMapAction, 0, null, reason);
    }

    /// <summary>
    /// Cuts off one pointer: the mouse's buttons and pen (<paramref name="pointer"/> −1) or one finger's touch channels,
    /// so an action held by it ends canceled, never waiting for a release that will not come to it.
    /// </summary>
    internal void ClearPointer(int pointer, InputEndReason reason)
    {
        Version++;
        if (Frozen) return;
        CancelWhere(static (in SourceKey key, int pointer, string _) => pointer < 0 ? IsMousePointer(key) : key.IsTouch && key.Device == pointer,
            pointer, null, reason);
        if (pointer >= 0) _touchDrag.Remove(pointer);
    }

    /// <summary>Cuts off every keyboard, mouse-button and pen channel (keyboard and mouse move to another user).</summary>
    public void ClearKeyboardMouse(InputEndReason reason = InputEndReason.DeviceReassigned)
    {
        Version++;
        if (Frozen) return;
        CancelWhere(static (in SourceKey key, int _, string _) => IsKeyboardMouse(key), 0, null, reason);
        _motion = _screenMotion = Vector2.Zero;
        _wheel = Vector2.Zero;
    }

}
