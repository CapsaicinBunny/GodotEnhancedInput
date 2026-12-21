using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Overload: waiting input stays bounded (#125). Two things can leave too much input waiting: one channel changing
/// faster than it is evaluated (<see cref="MaxQueuedChanges"/>), and more input events than a tick evaluates
/// (<see cref="InputPlayer.MaxStepsPerTick"/>) arriving tick after tick. Both are resolved the same way: consecutive
/// waiting input events are merged into one.
/// <para>A merged event is applied whole, at the moment its last part arrived, with the state every channel had after
/// it: no event is ever applied in part, nothing moves ahead of input that came after it, and every channel keeps its
/// newest state (its last change is never merged away). Only what went there and back inside the merged events is not
/// evaluated: a tap (press and release), a release and press again, a cut-off followed by a new press, an analog
/// value between two others on the same side of zero. Nothing is invented: a merge never makes a press, release or
/// cut-off that did not happen.</para>
/// <para>Merges that lose no press, release, cut-off or tracking change, and keep the order between such changes on
/// different channels, come first. Only if they are not enough are the oldest waiting events merged into one, until
/// the bound holds: under a genuine flood the oldest presses and releases are the ones lost, never the newest
/// state. Each overload warns once and is counted (<see cref="CoalescedChanges"/>, <see cref="LostTransitions"/>).</para>
/// </summary>
internal sealed partial class RawInputState
{
    private struct FlatChange
    {
        public ChannelQueue Queue;
        public QueuedChange Change;
        public bool Keep;
    }

    private struct PendingEvent
    {
        public int Start, End;        // in _flat
        public int Steps;             // evaluation steps it takes (more than one when it changes a channel twice)
        public int TargetEntries;     // its changes of the overflowing channel
        public bool RunStart;         // false: merged into the event before it
    }

    private readonly List<FlatChange> _flat = new();
    private readonly List<PendingEvent> _events = new();
    private readonly List<ChannelQueue> _scanned = new();
    private readonly List<ChannelQueue> _touched = new();
    private int _scanSerial;
    private static readonly Comparison<FlatChange> BySequence = (a, b) => a.Change.Seq.CompareTo(b.Change.Seq);

    // While an event step is evaluated, the first change of the channels it reads must stay as it is.
    private bool _inEventStep;
    // Non-zero: the changes up to this sequence were left waiting by a tick whose step budget ran out.
    private long _overdueUpTo;
    private bool _coalescedThisTick, _overloaded;

    // What matters about a channel's state for presses and releases: held or not, tracked or not, cut off or not.
    private static int ClassOf(in QueuedChange change) => ClassOf(change.Value, change.Present, change.Cancel);
    private static int ClassOf(Vector4 value, bool present, int cancel)
        => (value != Vector4.Zero ? 1 : 0) | (present ? 2 : 0) | (cancel >= 0 ? 4 : 0);

    /// <summary>
    /// Called when a tick's step budget ran out with input still waiting: that input is evaluated by the next tick. If
    /// it would take more steps than one tick evaluates, it is merged first (<see cref="CoalesceOverdue"/>), so input
    /// never waits more than one extra tick, however long the overload lasts.
    /// </summary>
    internal void NoteStepBudgetSpent()
    {
        Version++;
        if (HasPendingChanges) _overdueUpTo = _sequence;
    }

    /// <summary>At the start of a tick: merges input that already waited through a tick into at most <paramref name="maxSteps"/> steps.</summary>
    internal void CoalesceOverdue(int maxSteps)
    {
        Version++;
        if (_overdueUpTo == 0) return;
        long upTo = _overdueUpTo;
        _overdueUpTo = 0;
        Coalesce(null, 0, upTo, Math.Max(1, maxSteps));
    }

    /// <summary>Whether the latest value of a channel may update its last queued change in place (see <see cref="Set(in SourceKey, Vector4)"/>).</summary>
    private bool MayReplaceLast(ChannelQueue queue)
    {
        if (queue.Count == 1 && _inEventStep && queue.FirstSeq < FrozenBelow) return false;   // the step being evaluated reads it
        return _groupDepth > 0 ? queue.LastGroup == _currentGroup : queue.LastSeq == _sequence;
    }

    private long FrozenBelow => !_inEventStep ? long.MinValue : _boundary == long.MinValue ? _savedBoundary : _boundary;

    /// <summary>
    /// Merges waiting input events, oldest first, until <paramref name="target"/> has at most
    /// <paramref name="targetCount"/> changes waiting or, without a target, until the changes up to
    /// <paramref name="upTo"/> take at most <paramref name="maxSteps"/> evaluation steps. See the class summary.
    /// </summary>
    private void Coalesce(ChannelQueue target, int targetCount, long upTo, int maxSteps)
    {
        Flatten(upTo);
        BuildEvents(target);
        if (_events.Count < 2) { ReleaseScratch(); return; }
        int metric = 0;
        if (target != null) metric = target.ScanFrom + target.Scanned;
        else foreach (var e in _events) metric += e.Steps;
        int limit = target != null ? targetCount : maxSteps;
        if (metric <= limit) { ReleaseScratch(); return; }

        metric = MergeWithoutLoss(target, metric, limit);
        if (metric > limit) MergeOldest(target, metric, limit);
        Apply();
        ReleaseScratch();
    }

    // Every change the pass may touch, in the order it was made.
    private void Flatten(long upTo)
    {
        _flat.Clear();
        _scanned.Clear();
        long frozenBelow = FrozenBelow;
        for (int i = 0; i < _active.Count; i++)
        {
            var q = _active[i];
            if (q.Count == 0) continue;
            int from = q.FirstSeq < frozenBelow ? 1 : 0;
            q.ScanFrom = from;
            q.Prev = from == 0 ? ClassOf(q.Base, q.BasePresent, -1) : ClassOf(q.EntryAt(0));
            q.Running = q.Prev;
            int n = 0;
            for (int k = from; k < q.Count; k++, n++)
            {
                ref var change = ref q.EntryAt(k);
                if (change.Seq > upTo) break;
                _flat.Add(new FlatChange { Queue = q, Change = change, Keep = true });
            }
            q.Scanned = n;
            _scanned.Add(q);
        }
        _flat.Sort(BySequence);
    }

    // Input events: the changes of one group, which are consecutive in the order.
    private void BuildEvents(ChannelQueue target)
    {
        _events.Clear();
        int start = 0;
        for (int i = 1; i <= _flat.Count; i++)
        {
            if (i < _flat.Count && _flat[i].Change.Group == _flat[start].Change.Group) continue;
            int serial = ++_scanSerial, steps = 0, targetEntries = 0;
            for (int k = start; k < i; k++)
            {
                var q = _flat[k].Queue;
                if (q.EventSerial != serial) { q.EventSerial = serial; q.EventCount = 0; }
                steps = Math.Max(steps, ++q.EventCount);
                if (q == target) targetEntries++;
            }
            _events.Add(new PendingEvent { Start = start, End = i, Steps = steps, TargetEntries = targetEntries, RunStart = true });
            start = i;
        }
    }

    /// <summary>
    /// Merges consecutive events whose merge loses nothing: on every channel they share, the changes merged away keep
    /// the channel on one side (same held, tracked and cut-off state), and at most one of the events merged changes any
    /// channel's held, tracked or cut-off state, so the order of such changes on different channels stays. With a
    /// target channel, only merges that join two or more of its changes are kept. Returns the metric left.
    /// </summary>
    private int MergeWithoutLoss(ChannelQueue target, int metric, int limit)
    {
        int runSerial = 0, runFirst = 0, runFirstTarget = -1, runLastTarget = -1, lastTargetEntries = 0;
        int runDrop = 0, runSum = 0, runMax = 0;
        bool runChanges = false;
        for (int k = 0; k < _events.Count; k++)
        {
            bool changes = Summarize(k);
            var e = _events[k];
            bool merge = k > 0 && !(runChanges && changes);
            if (merge)
                for (int t = 0; t < _touched.Count && merge; t++)
                {
                    var q = _touched[t];
                    if (q.RunSerial != runSerial) continue;
                    int lost = q.RunTrans + (q.RunLast != q.EventFirst ? 1 : 0) - (q.RunStart != q.EventFirst ? 1 : 0);
                    merge = lost == 0;
                }
            if (merge)
            {
                e.RunStart = false;
                _events[k] = e;
                runChanges |= changes;
                runSum += e.Steps;
                runMax = Math.Max(runMax, e.Steps);
                if (e.TargetEntries > 0)
                {
                    if (runLastTarget >= 0) runDrop += lastTargetEntries;
                    if (runFirstTarget < 0) runFirstTarget = k;
                    runLastTarget = k;
                    lastTargetEntries = e.TargetEntries;
                }
                JoinRun(runSerial);
            }
            else
            {
                if (k > 0) metric -= CloseRun(target, runFirst, k - 1, runFirstTarget, runLastTarget, runDrop, runSum, runMax);
                runSerial = ++_scanSerial;
                runFirst = k;
                runChanges = changes;
                runSum = runMax = e.Steps;
                runDrop = 0;
                runFirstTarget = runLastTarget = e.TargetEntries > 0 ? k : -1;
                lastTargetEntries = e.TargetEntries;
                JoinRun(runSerial);
            }
            for (int t = 0; t < _touched.Count; t++) _touched[t].Running = _touched[t].EventLast;

            int pending = target != null ? runDrop : runSum - runMax;
            if (metric - pending <= limit)
            {
                metric -= CloseRun(target, runFirst, k, runFirstTarget, runLastTarget, runDrop, runSum, runMax);
                for (int rest = k + 1; rest < _events.Count; rest++) { var r = _events[rest]; r.RunStart = true; _events[rest] = r; }
                return metric;
            }
            if (k == _events.Count - 1) metric -= CloseRun(target, runFirst, k, runFirstTarget, runLastTarget, runDrop, runSum, runMax);
        }
        return metric;
    }

    // The channels event k changes, with their state before and after it; true when it changes any held, tracked or cut-off state.
    private bool Summarize(int k)
    {
        _touched.Clear();
        int serial = ++_scanSerial;
        var e = _events[k];
        for (int i = e.Start; i < e.End; i++)
        {
            var q = _flat[i].Queue;
            int cls = ClassOf(_flat[i].Change);
            if (q.EventSerial != serial)
            {
                q.EventSerial = serial;
                q.EventFirst = q.EventLast = cls;
                q.EventTrans = 0;
                _touched.Add(q);
            }
            else
            {
                if (cls != q.EventLast) q.EventTrans++;
                q.EventLast = cls;
            }
        }
        bool changes = false;
        for (int t = 0; t < _touched.Count; t++)
        {
            var q = _touched[t];
            if (q.Running != q.EventFirst || q.EventTrans > 0) changes = true;
        }
        return changes;
    }

    private void JoinRun(int runSerial)
    {
        for (int t = 0; t < _touched.Count; t++)
        {
            var q = _touched[t];
            if (q.RunSerial == runSerial)
            {
                q.RunTrans += (q.RunLast != q.EventFirst ? 1 : 0) + q.EventTrans;
            }
            else
            {
                q.RunSerial = runSerial;
                q.RunStart = q.Running;
                q.RunTrans = (q.Running != q.EventFirst ? 1 : 0) + q.EventTrans;
            }
            q.RunLast = q.EventLast;
        }
    }

    // Keeps a lossless run of events [first, last] when it helps (trimmed to its target changes), else splits it again.
    // Returns how much it lowers the metric.
    private int CloseRun(ChannelQueue target, int first, int last, int firstTarget, int lastTarget, int drop, int sum, int max)
    {
        if (last <= first) return 0;
        if (target == null) return sum - max;
        if (lastTarget > firstTarget && firstTarget >= 0)
        {
            for (int k = first; k <= last; k++)
            {
                if (k > firstTarget && k <= lastTarget) continue;
                var e = _events[k]; e.RunStart = true; _events[k] = e;
            }
            return drop;
        }
        for (int k = first; k <= last; k++) { var e = _events[k]; e.RunStart = true; _events[k] = e; }
        return 0;
    }

    // Not enough: the oldest waiting events become one, run by run, until the bound holds.
    private void MergeOldest(ChannelQueue target, int metric, int limit)
    {
        int firstTargetEntries = 0, firstSteps = 0;
        for (int k = 0; k < _events.Count; k++)
        {
            int end = k + 1;
            while (end < _events.Count && !_events[end].RunStart) end++;
            int runTarget = 0, runSteps = 0;
            for (int i = k; i < end; i++)
            {
                if (_events[i].TargetEntries > 0) runTarget = _events[i].TargetEntries;
                runSteps = Math.Max(runSteps, _events[i].Steps);
            }
            if (k == 0)
            {
                firstTargetEntries = runTarget;
                firstSteps = runSteps;
            }
            else
            {
                if (metric <= limit) return;
                var e = _events[k]; e.RunStart = false; _events[k] = e;
                if (target != null)
                {
                    if (firstTargetEntries > 0 && runTarget > 0) metric -= firstTargetEntries;
                    if (runTarget > 0) firstTargetEntries = runTarget;
                }
                else
                {
                    metric -= firstSteps + runSteps - Math.Max(firstSteps, runSteps);
                    firstSteps = Math.Max(firstSteps, runSteps);
                }
            }
            k = end - 1;
        }
    }

    // Carries out the merges: in each run, every channel keeps only its changes of the run's last event that changes it;
    // what is kept takes the run's last event and arrival. Then the queues are rewritten.
    private void Apply()
    {
        int merged = 0, lost = 0;
        for (int i = 0; i < _scanned.Count; i++) _scanned[i].Running = _scanned[i].Prev;
        for (int k = 0; k < _events.Count; k++)
        {
            int end = k + 1;
            while (end < _events.Count && !_events[end].RunStart) end++;
            int from = _events[k].Start, to = _events[end - 1].End;
            if (end - k > 1)
            {
                for (int i = k; i < end; i++)
                    for (int f = _events[i].Start; f < _events[i].End; f++) _flat[f].Queue.LastEvent = i;
                int serial = ++_scanSerial;
                var newest = _flat[to - 1].Change;
                for (int i = k; i < end; i++)
                    for (int f = _events[i].Start; f < _events[i].End; f++)
                    {
                        var item = _flat[f];
                        var q = item.Queue;
                        int cls = ClassOf(item.Change);
                        if (q.EventSerial != serial)
                        {
                            q.EventSerial = serial;
                            q.RunStart = q.Running;   // before the run
                            q.RunLast = q.Running;    // last of all its changes
                            q.EventLast = q.Running;  // last of the kept ones
                            q.RunTrans = q.EventTrans = 0;
                        }
                        if (cls != q.RunLast) q.RunTrans++;
                        q.RunLast = cls;
                        q.Running = cls;
                        item.Keep = i == q.LastEvent;
                        if (item.Keep)
                        {
                            if (cls != q.EventLast) q.EventTrans++;
                            q.EventLast = cls;
                            item.Change.Group = newest.Group;
                            item.Change.Stamp = newest.Stamp;
                            item.Change.Fraction = newest.Fraction;
                        }
                        else merged++;
                        _flat[f] = item;
                    }
                for (int f = from; f < to; f++)
                {
                    var q = _flat[f].Queue;
                    if (q.EventSerial != serial) continue;
                    lost += q.RunTrans - q.EventTrans;
                    q.EventSerial = 0;   // counted once
                }
            }
            else
                for (int f = from; f < to; f++) _flat[f].Queue.Running = ClassOf(_flat[f].Change);
            k = end - 1;
        }
        if (merged == 0) return;

        for (int i = 0; i < _scanned.Count; i++)
        {
            var q = _scanned[i];
            (q.Rebuilt ??= new()).Clear();
            for (int k = 0; k < q.ScanFrom; k++) q.Rebuilt.Add(q.EntryAt(k));
        }
        for (int f = 0; f < _flat.Count; f++)
            if (_flat[f].Keep) _flat[f].Queue.Rebuilt.Add(_flat[f].Change);
        for (int i = 0; i < _scanned.Count; i++)
        {
            var q = _scanned[i];
            for (int k = q.ScanFrom + q.Scanned; k < q.Count; k++) q.Rebuilt.Add(q.EntryAt(k));
            q.Rebuild(q.Rebuilt);
            q.Rebuilt.Clear();
        }
        NoteOverload(merged, lost);
    }

    private void ReleaseScratch()
    {
        _flat.Clear();   // no payload stays referenced from here
        _events.Clear();
        _scanned.Clear();
        _touched.Clear();
    }

    private void NoteOverload(int merged, int lost)
    {
        CoalescedChanges += merged;
        LostTransitions += lost;
        _coalescedThisTick = true;
        if (_overloaded) return;
        _overloaded = true;
        Overloads++;
        GD.PushWarning($"[GodotEnhancedInput] Input is arriving faster than it is evaluated: {merged} waiting changes were merged into later ones so the backlog stays bounded. "
            + $"Every channel keeps its newest state; {lost} presses, releases or cut-offs inside the merged input were not evaluated. (Warned once per overload.)");
    }
}
