using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The queue of on/off changes, the steps a tick evaluates it in, cut-offs and tracked presence.
/// </summary>
internal sealed partial class RawInputState
{
    /// <summary>
    /// How many changes one channel keeps waiting for evaluation (D8, provisional). Past it the oldest waiting input
    /// events are merged (see <see cref="Coalesce"/>) until the channel has <see cref="CoalescedQueueLength"/> waiting, so
    /// a flood costs bounded memory and ends in its last state.
    /// </summary>
    internal const int MaxQueuedChanges = 256;

    // What an overflowing channel is brought down to: a flood is merged in batches, not at every further change.
    private const int CoalescedQueueLength = MaxQueuedChanges * 3 / 4;

    /// <summary>Waiting changes merged into a later change of their channel because of overload (diagnostics, tests).</summary>
    internal long CoalescedChanges { get; private set; }

    /// <summary>
    /// Presses, releases, cut-offs and tracking changes that were merged away under overload, so never evaluated: the
    /// channel went there and back (or back and forth) inside one merged event (diagnostics, tests).
    /// </summary>
    internal long LostTransitions { get; private set; }

    /// <summary>How many overloads started (each warns once): runs of ticks in which waiting input had to be merged.</summary>
    internal int Overloads { get; private set; }

    /// <summary>The most changes any one channel has waiting (diagnostics and tests).</summary>
    internal int LongestQueue
    {
        get
        {
            int longest = 0;
            for (int i = 0; i < _active.Count; i++) longest = System.Math.Max(longest, _active[i].Count);
            return longest;
        }
    }

    /// <summary>How many changes wait on all channels together (diagnostics and tests).</summary>
    internal int QueuedChanges
    {
        get
        {
            int total = 0;
            for (int i = 0; i < _active.Count; i++) total += _active[i].Count;
            return total;
        }
    }

    /// <summary>How many channels have changes waiting (diagnostics and tests).</summary>
    internal int QueuedChannels => _active.Count;

    /// <summary>One queued change: the channel's whole state after it, with its place in the order of input events.</summary>
    private struct QueuedChange
    {
        public Vector4 Value;
        public long Seq;
        public long Group;
        public ulong Stamp;
        public double Fraction;   // NaN unless given (replays)
        public int Cancel;        // −1, or the InputEndReason of a cut-off
        public bool Present;      // whether the channel has a value after this change
        public object Payload;    // the record attached after this change
    }

    /// <summary>A channel's queued on/off changes (a small ring buffer).</summary>
    private sealed class ChannelQueue
    {
        public SourceKey Key;
        public Vector4 Base;          // the value observed before the first queued change
        public bool BasePresent;      // whether the channel had a value before the first queued change
        public ulong BaseRun;        // the frame that started this run of samples; zero means it ended
        public object BasePayload;    // the record attached before the first queued change (skeletons, custom values)
        public Vector4 Peak;          // the most extreme value of the current run (analog extremes)
        public int Trend;             // +1 moving away from zero, −1 towards it, 0 not yet known
        private QueuedChange[] _entries = new QueuedChange[4];
        private int _head;
        public int Count;
        public bool Active;

        private ref QueuedChange At(int i) => ref _entries[(_head + i) % _entries.Length];

        public Vector4 First => _entries[_head].Value;
        public long FirstSeq => _entries[_head].Seq;
        public long FirstGroup => _entries[_head].Group;
        public ulong FirstStamp => _entries[_head].Stamp;
        public double FirstFraction => _entries[_head].Fraction;
        public int FirstCancel => _entries[_head].Cancel;
        public bool FirstPresent => _entries[_head].Present;
        public object FirstPayload => _entries[_head].Payload;
        public long SeqAt(int i) => At(i).Seq;
        public Vector4 Last => At(Count - 1).Value;

        public void ReplaceLast(Vector4 value) => At(Count - 1).Value = value;
        public long LastSeq => At(Count - 1).Seq;
        public long LastGroup => At(Count - 1).Group;
        public ref QueuedChange EntryAt(int i) => ref At(i);

        // Scratch for Coalesce (only touched under overload).
        public int ScanFrom, Scanned;            // the entries the pass may change: [ScanFrom, ScanFrom + Scanned)
        public int Prev;                         // the class (ClassOf) of what the channel holds before them
        public int Running;                      // the class of the latest entry walked
        public int RunSerial, RunStart, RunLast, RunTrans;
        public int EventSerial, EventCount, EventFirst, EventLast, EventTrans;
        public int LastEvent;
        public List<QueuedChange> Rebuilt;

        /// <summary>Replaces the queued changes with <paramref name="entries"/> (same channel, in order).</summary>
        public void Rebuild(List<QueuedChange> entries)
        {
            if (_entries.Length < entries.Count) _entries = new QueuedChange[System.Math.Max(4, entries.Count)];
            System.Array.Clear(_entries);
            for (int i = 0; i < entries.Count; i++) _entries[i] = entries[i];
            _head = 0;
            Count = entries.Count;
        }

        public void Push(Vector4 value, long seq, long group, ulong stamp, double fraction, int cancel, bool present, object payload)
        {
            if (Count == _entries.Length)
            {
                var entries = new QueuedChange[_entries.Length * 2];
                for (int i = 0; i < Count; i++) entries[i] = At(i);
                _entries = entries;
                _head = 0;
            }
            _entries[(_head + Count) % _entries.Length] = new QueuedChange
            {
                Value = value, Seq = seq, Group = group, Stamp = stamp, Fraction = fraction, Cancel = cancel, Present = present, Payload = payload,
            };
            Count++;
        }

        public void PopFirst()
        {
            Base = _entries[_head].Value;
            BasePresent = _entries[_head].Present;
            BasePayload = _entries[_head].Payload;
            _entries[_head].Payload = null;
            _head = (_head + 1) % _entries.Length;
            Count--;
        }

        public void Clear()
        {
            for (int i = 0; i < Count; i++) At(i).Payload = null;
            Count = 0;
            _head = 0;
        }
    }

    /// <summary>
    /// Forgets the queued changes no step has evaluated yet: every channel goes back to what the last step saw. For a
    /// runtime that stops part-way (a user closed from its own callback, or before its next tick): a following
    /// <see cref="Clear(InputEndReason, bool)"/> then cuts off what was held as of that step.
    /// </summary>
    internal void DiscardPending()
    {
        Version++;
        DiscardPending(null);
        _active.Clear();
        _boundary = long.MaxValue;
        _canceled.Clear();
        ForgetLeftJoypads();
    }

    /// <summary>
    /// Like <see cref="DiscardPending()"/> for the channels <paramref name="match"/> picks (all when null), between two
    /// evaluation steps or outside a tick: a channel a user no longer owns takes no more of what was queued for it.
    /// </summary>
    internal void DiscardPending(System.Predicate<SourceKey> match)
    {
        Version++;
        if (Frozen && match != null) return;   // a replay owns the queue: a route cut leaves what it plays alone
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            var queue = _active[i];
            if (match != null && !match(queue.Key)) continue;
            if (queue.Count > 0)
            {
                _current[queue.Key] = queue.Base;
                if (queue.BasePresent) _present.Add(queue.Key);
                else _present.Remove(queue.Key);
                if (queue.BasePayload != null) _payloadOf[queue.Key] = queue.BasePayload;
                else _payloadOf.Remove(queue.Key);
                queue.Clear();
            }
            queue.Active = false;
            queue.BaseRun = 0;
            if (match != null) _active.RemoveAt(i);
        }
        if (match != null) ForgetLeftJoypads();
    }

    /// <summary>Starts a group: every change made until <see cref="EndEventGroup"/> belongs to one input event.</summary>
    public void BeginEventGroup()
    {
        if (_groupDepth++ == 0) _currentGroup = ++_groupCounter;
    }

    /// <summary>Ends a group started with <see cref="BeginEventGroup"/>.</summary>
    public void EndEventGroup()
    {
        if (_groupDepth > 0) _groupDepth--;
    }

    private long NextGroup() => _groupDepth > 0 ? _currentGroup : ++_groupCounter;

    /// <summary>The input event a group started with <see cref="BeginEventGroup"/> makes, while one is open; else 0.</summary>
    internal long OpenEventGroup => _groupDepth > 0 ? _currentGroup : 0;

    private readonly HashSet<SourceKey> _retiredChannels = new();

    private bool ReclaimRetiredChannel(SourceKey key)
    {
        if (_present.Contains(key)) return true; // Written again since the cancellation.
        if (_pending.TryGetValue(key, out var queue) && queue.Count > 0) return false;

        _pending.Remove(key);
        _current.Remove(key);
        _pressOrder.Remove(key);
        _sampleMetadata.Remove(key);
        _payloadOf.Remove(key);
        _payloadBefore.Remove(key);
        if (key.Kind == RawKind.DeviceControl)
        {
            _absolute.Remove(key);
            if (_devices.TryGetValue(key.Kind, out var indexes) && indexes.Contains(key.Device))
            {
                foreach (var current in _current.Keys)
                    if (current.Kind == key.Kind && current.Device == key.Device) return true;
                indexes.Remove(key.Device);
                _devicesVersion++;
            }
        }
        return true;
    }

    private ChannelQueue QueueOf(in SourceKey key)
    {
        if (!_pending.TryGetValue(key, out var queue)) _pending[key] = queue = new ChannelQueue { Key = key };
        return queue;
    }

    private void Enqueue(ChannelQueue queue, Vector4 value, Vector4 before, int cancel, bool present, bool presentBefore)
    {
        // A record attached to the channel changes with its value, in the same step (never ahead of it).
        object payload = null, payloadBefore = null;
        if (_payloadOf.Count != 0 || _payloadBefore.Count != 0)
        {
            _payloadOf.TryGetValue(queue.Key, out payload);
            if (!_payloadBefore.Remove(queue.Key, out payloadBefore)) payloadBefore = payload;
        }
        if (queue.Count == 0)
        {
            if (queue.BaseRun != _analogRun) queue.Base = before;
            queue.BasePresent = presentBefore;
            queue.BasePayload = payloadBefore;
        }
        queue.BaseRun = 0;
        if (queue.Count >= MaxQueuedChanges) Coalesce(queue, CoalescedQueueLength, long.MaxValue, 0);
        queue.Push(value, ++_sequence, NextGroup(), ArrivalOverride != 0 ? ArrivalOverride : Clock(), FractionOverride, cancel, present, payload);
        if (!queue.Active) { queue.Active = true; _active.Add(queue); }
    }

    /// <summary>
    /// Follows an analog channel within one side of zero and queues its turning points (a peak or a dip
    /// that the value has moved back from by more than <see cref="AnalogBand"/>), so a trigger squeezed past
    /// a threshold and back within one frame is still seen past it.
    /// </summary>
    private void TrackExtreme(ChannelQueue q, Vector4 before, Vector4 value, bool presentBefore)
    {
        if (q.Count == 0 && q.BaseRun != _analogRun)
        {
            // A new run starts from the value already seen: earlier peaks are history, not turning points.
            q.Base = before;
            q.BaseRun = _analogRun;
            q.Peak = before;
            q.Trend = 0;
        }
        float mv = value.Length(), mp = q.Peak.Length();
        if (q.Trend >= 0)
        {
            if (mv >= mp) { q.Peak = value; if (mv > mp) q.Trend = 1; return; }
            if (mp - mv <= AnalogBand) return;
            CommitPeak(q, presentBefore);
            q.Trend = -1;
        }
        else
        {
            if (mv <= mp) { q.Peak = value; return; }
            if (mv - mp <= AnalogBand) return;
            CommitPeak(q, presentBefore);
            q.Trend = 1;
        }
        q.Peak = value;
    }

    private void CommitPeak(ChannelQueue q, bool presentBefore)
    {
        if (q.Count > 0 ? q.Last == q.Peak : q.Base == q.Peak) return;   // nothing new
        Enqueue(q, q.Peak, q.Base, -1, present: true, presentBefore);
    }

    /// <summary>Whether a channel has a value in the step being evaluated (tracking gained or lost is queued like any change).</summary>
    private bool PresentObserved(in SourceKey key)
    {
        if (_active.Count > 0 && _pending.TryGetValue(key, out var queue) && queue.Count > 0) return queue.FirstSeq < _boundary ? queue.FirstPresent : queue.BasePresent;
        return _present.Contains(key);
    }

    /// <summary>The value the current step observes: its first queued change if it belongs to this step, else the last observed value.</summary>
    private Vector4 Observed(in SourceKey key)
    {
        if (_active.Count == 0 || !_pending.TryGetValue(key, out var queue) || queue.Count == 0) return GetCurrent(key);
        return queue.FirstSeq < _boundary ? queue.First : queue.Base;
    }

    /// <summary>Whether queued changes are waiting for another evaluation step.</summary>
    public bool HasPendingChanges
    {
        get
        {
            for (int i = 0; i < _active.Count; i++)
                if (_active[i].Count > 0) return true;
            return false;
        }
    }

    /// <summary>
    /// Sets the time span the coming tick covers (microseconds on <see cref="Clock"/>), for placing changes
    /// within it. Without <paramref name="useStamps"/>, every change counts as arriving at the start.
    /// </summary>
    public void SetFrameWindow(ulong start, ulong end, bool useStamps)
    {
        Version++;
        _windowStart = start;
        _windowEnd = end;
        _useStamps = useStamps;
    }

    /// <summary>
    /// Starts the next event step: the earliest queued input event's changes (up to a channel that changes
    /// twice in it). Fills <paramref name="changed"/> with the channels it changes and gives the fraction of
    /// the tick at which it arrived (0…1). False when nothing is queued.
    /// </summary>
    public bool NextEventStep(List<SourceKey> changed, out double fraction)
    {
        Version++;
        changed.Clear();
        _canceled.Clear();
        ChannelQueue first = null;
        for (int i = 0; i < _active.Count; i++)
        {
            var q = _active[i];
            if (q.Count > 0 && (first == null || q.FirstSeq < first.FirstSeq)) first = q;
        }
        if (first == null)
        {
            fraction = 0;
            return false;
        }
        long group = first.FirstGroup;
        _boundary = long.MaxValue;
        for (int i = 0; i < _active.Count; i++)
        {
            var q = _active[i];
            if (q.Count == 0) continue;
            if (q.FirstGroup != group && q.FirstSeq < _boundary) _boundary = q.FirstSeq;
            if (q.Count >= 2 && q.SeqAt(1) < _boundary) _boundary = q.SeqAt(1);
        }
        for (int i = 0; i < _active.Count; i++)
        {
            var q = _active[i];
            if (q.Count == 0 || q.FirstSeq >= _boundary) continue;
            changed.Add(q.Key);
            if (q.FirstCancel >= 0) _canceled[q.Key] = (InputEndReason)q.FirstCancel;
        }
        fraction = FractionOf(first);
        StepArrivalUsec = first.FirstStamp;
        _frameStep = false;
        _inEventStep = true;
        return true;
    }

    /// <summary>When the input event of the current event step reached this state, in microseconds on <see cref="Clock"/>.</summary>
    public ulong StepArrivalUsec { get; private set; }

    private double FractionOf(ChannelQueue q)
    {
        double f = q.FirstFraction;
        if (double.IsNaN(f))
        {
            if (!_useStamps || _windowEnd <= _windowStart || q.FirstStamp <= _windowStart) return 0.0;
            f = (double)(q.FirstStamp - _windowStart) / (_windowEnd - _windowStart);
        }
        return f < 0 ? 0 : f > 1 ? 1 : f;
    }

    /// <summary>Within an event step: read the channels as they were before its changes (time passing up to it).</summary>
    public void ObserveBefore()
    {
        _savedBoundary = _boundary;
        _boundary = long.MinValue;
    }

    /// <summary>Within an event step: read the channels with its changes applied.</summary>
    public void ObserveStep() => _boundary = _savedBoundary;

    /// <summary>
    /// Reads the channels as they were before the step's change, from any view (also inside <see cref="ObserveBefore"/>):
    /// returns the view to give back to <see cref="EndPeekBefore"/>, and leaves the view <see cref="ObserveStep"/> restores alone.
    /// </summary>
    internal long PeekBefore()
    {
        long view = _boundary;
        _boundary = long.MinValue;
        return view;
    }

    /// <summary>Ends <see cref="PeekBefore"/>: back to the view it returned.</summary>
    internal void EndPeekBefore(long view) => _boundary = view;

    /// <summary>Starts the tick's final step: settled values plus the frame's per-frame amounts.</summary>
    public void BeginFinalStep()
    {
        Version++;
        _boundary = long.MinValue;
        _canceled.Clear();
        _frameStep = true;
        _inEventStep = false;
        if (!_coalescedThisTick) _overloaded = false;   // a tick without merging ends an overload
        _coalescedThisTick = false;
    }

    /// <summary>Ends an evaluation step: the changes it observed become the channels' settled values.</summary>
    public void EndStep()
    {
        Version++;
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            var q = _active[i];
            if (q.Count > 0 && q.FirstSeq < _boundary) q.PopFirst();
            if (q.Count == 0)
            {
                q.Active = false;
                q.BaseRun = 0;
                _active[i] = _active[^1];
                _active.RemoveAt(_active.Count - 1);
            }
        }
        _boundary = long.MaxValue;
        _canceled.Clear();
        _inEventStep = false;
        ForgetLeftJoypads();
    }

    /// <summary>Whether a channel was cut off this step (device lost, focus lost…) rather than released, and why.</summary>
    public bool WasCanceled(in SourceKey key, out InputEndReason reason)
    {
        // Read as before the event (ObserveBefore, PeekBefore): the event's cut-offs have not happened yet, so they are
        // nobody's reason (an action the step before a focus loss ends for a menu that took its key ends Blocked).
        if (_boundary == long.MinValue)
        {
            reason = default;
            return false;
        }
        if (_canceled.TryGetValue(key, out reason)) return true;
        if (key.Device == SourceKey.AnyDevice && key.IsPerDevice)
            foreach (var pair in _canceled)
                if (pair.Key.Kind == key.Kind && pair.Key.Code == key.Code && pair.Key.Name == key.Name) { reason = pair.Value; return true; }
        return false;
    }

    /// <summary>Whether any channel was cut off this step.</summary>
    public bool AnyCanceled => _canceled.Count > 0;

    internal bool IsIdleDigitalChannel(in SourceKey key)
        => Observed(key).X == 0f && !IsTracked(key);

    /// <summary>
    /// Takes a value held outside the raw state (a polled InputMap action) as the channel's value without an input
    /// event: it was held already, so no step sees it pressed, and a cut-off that follows ends it canceled. False (and
    /// nothing changes) when changes are queued on the channel.
    /// </summary>
    internal bool Adopt(in SourceKey key, Vector4 value)
    {
        Version++;
        if (_pending.TryGetValue(key, out var queue) && queue.Count > 0) return false;
        if (GetCurrent(key) == Vector4.Zero && value != Vector4.Zero) _pressOrder[key] = ++_pressCounter;
        _current[key] = value;
        _present.Add(key);
        SetSampleMetadata(key, preserveSequence: false);
        return true;
    }

    /// <summary>
    /// Cuts a channel off: it goes to zero as a queued change that carries <paramref name="reason"/>, so the
    /// tick sees it in order with everything else and actions end canceled instead of released. The
    /// channel also stops being tracked (see <see cref="IsPresent"/>).
    /// </summary>
    public void Cancel(in SourceKey key, InputEndReason reason)
    {
        Version++;
        if (Frozen) return;
        if (key.Kind == RawKind.Virtual) _retiredChannels.Add(key);
        bool wasPresent = _present.Remove(key);
        var last = GetCurrent(key);
        _current[key] = Vector4.Zero;
        SetSampleMetadata(key, preserveSequence: true);
        if (_payloadOf.Count != 0)
        {
            NotePayloadBefore(key);
            _payloadOf.Remove(key);
        }
        // A tracked value at the origin that loses tracking is a change too.
        if (last == Vector4.Zero && !(wasPresent && _absolute.Contains(key))) return;
        var queue = QueueOf(key);
        Enqueue(queue, Vector4.Zero, last, (int)reason, present: false, wasPresent);
        queue.Trend = 0;
        queue.Peak = Vector4.Zero;
        if (!_clearing) CutOff?.Invoke(key, reason);
    }

    /// <summary>
    /// The exact channel (with its device or finger) among <paramref name="keys"/> that is strongest in the
    /// step being evaluated; for a channel of "any device" with nothing held, the only device that has used
    /// it, if there is one. False when there are no keys.
    /// </summary>
    public bool TryStrongestChannel(SourceKey[] keys, out SourceKey exact)
    {
        exact = default;
        if (keys == null || keys.Length == 0) return false;
        if (keys.Length == 1 && !_hasUnorderedKeyboardMouseValue && keys[0].IsKeyboardMouse)
        {
            exact = keys[0];
            return true;
        }
        float best = -1f;
        for (int i = 0; i < keys.Length; i++)
        {
            var key = keys[i];
            if (key.Device == SourceKey.AnyDevice && key.IsPerDevice)
            {
                var devices = DeviceList(key.Kind);
                for (int n = 0; n < devices.Count; n++)
                {
                    var candidate = key with { Device = devices[n] };
                    float m = Observed(candidate).LengthSquared();
                    if (m > best) { best = m; exact = candidate; }
                }
                if (devices.Count == 0 && best < 0f) { best = 0f; exact = key; }
            }
            else
            {
                float m = Observed(key).LengthSquared();
                if (m > best) { best = m; exact = key; }
            }
        }
        return true;
    }

    /// <summary>Whether a channel has a value now (written and not cut off since) — a tracked pose at the origin is present.</summary>
    public bool IsPresent(in SourceKey key)
    {
        if (key.Device == SourceKey.AnyDevice && key.IsPerDevice)
        {
            var devices = DeviceList(key.Kind);
            for (int n = 0; n < devices.Count; n++)
                if (PresentObserved(key with { Device = devices[n] })) return true;
            return false;
        }
        return PresentObserved(key);
    }

    // Key changes that can be visible without their own queued input step.
    internal int KeyEvaluationVersion { get; private set; }

    /// <summary>Marks a channel as a tracked quantity (a pose, position or gaze): while present it counts as input even at zero or identity.</summary>
    public void MarkTracked(in SourceKey key)
    {
        Version++;
        if (_absolute.Add(key) && key.IsKey) KeyEvaluationVersion++;
    }

    /// <summary>Whether a channel is a tracked quantity that currently has a value.</summary>
    public bool IsTracked(in SourceKey key)
    {
        if (_absolute.Count == 0) return false;
        if (key.Device == SourceKey.AnyDevice && key.IsPerDevice)
        {
            var devices = DeviceList(key.Kind);
            for (int n = 0; n < devices.Count; n++)
            {
                var exact = key with { Device = devices[n] };
                if (_absolute.Contains(exact) && PresentObserved(exact)) return true;
            }
            return false;
        }
        return _absolute.Contains(key) && PresentObserved(key);
    }
}
