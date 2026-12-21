using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;

namespace GodotEnhancedInput;

internal partial class InputPlayer
{
    /// <summary>True while the scene tree is paused (only when this player is inside a tree).</summary>
    [IgnoreMember]
    public bool IsTreePaused => IsInsideTree() && GetTree().Paused;

    /// <summary>
    /// Evaluates the input received since the last tick, then the frame:
    /// <list type="number">
    /// <item>polls motion sensors (live) and closes or plays the recorded frame;</item>
    /// <item>for every queued input event, in arrival order: lets time pass up to the moment it arrived for
    /// the actions it touches (with the input as it was), then applies it and evaluates those actions
    /// again; their phase changes are raised at once, in order;</item>
    /// <item>evaluates every action at the end of the frame, with the frame's per-frame amounts (mouse
    /// motion, scrolling, drags, gestures, injections). Held actions raise their steady events here, at
    /// most once per frame.</item>
    /// </list>
    /// Each action's time advances by exactly the frame's delta over the tick, split at the moments its
    /// input changed. Changes are placed in time by when they reached the player (see
    /// <see cref="UseEventTimes"/>); Godot does not give events their own timestamps.
    /// </summary>
    [IgnoreMember]
    public void Tick(double delta)
    {
        if (_ticking || _dispatching)
        {
            // Called from a trigger, modifier or event callback: a nested tick would advance the state
            // half-way through this one. Ignored; the next regular tick sees everything.
            if (!_warnedReentrantTick)
            {
                _warnedReentrantTick = true;
                GD.PushWarning($"InputPlayer {PlayerIndex}: Tick was called from inside a tick and was ignored.");
            }
            ReentrantTicksIgnored++;
            return;
        }

        // A NaN or infinite delta would leave the input time NaN or infinite for good (Math.Max passes NaN through).
        if (!double.IsFinite(delta)) delta = 0.0;
        ReentryGuard.ResetWorkOutside();   // an exception out of a stage last tick may have left a work budget open
        StageGuard.TakeFault();            // and a stage failure no refusal took
        _tickStarts++;
        ulong now = Raw.Clock();
        if (_lastFrameUsec == 0 || now < _lastFrameUsec) _lastFrameUsec = now;
        if (_replay == null) PollSensorsForTick(delta);   // before the recorded frame closes, so replays see them in the same frame
        delta = BeginTickRecording(delta, now);
        _tick++;
        double frameDelta = double.IsFinite(delta) ? Math.Max(0.0, delta) : 0.0;   // a replayed tick's too
        UpdateCapture(frameDelta);
        Raw.SetFrameWindow(_lastFrameUsec, now, UseEventTimes || _replay != null);
        _frameStartSeconds = _lastFrameUsec / 1_000_000.0;
        _frameSeconds = (now - _lastFrameUsec) / 1_000_000.0;
        _frameDelta = frameDelta;
        _profileFrame = _profiler != null && _profiler.Enabled
            ? _profiler.BeginFrame(OwningUser?.Id.ToString() ?? $"player {PlayerIndex}", OwningUser?.Name ?? Name, _tick, frameDelta, _inputTime, (ulong)Math.Round(_frameStartSeconds * 1_000_000.0), now)
            : null;
        _lastFrameUsec = now;
        _frameTime = 0;

        _captureFrameChanges = _physicsData != null || _processData != null;
        _frameChanges.Clear();
        _ticking = true;
        try
        {
            PrepareTick();
            SnapshotInjections();

            // Input events, one at a time. What a tick's step budget left waiting is evaluated by this one: merged first
            // if it would not fit (overload, see RawInputState.Coalesce), so input waits at most one extra tick.
            Raw.CoalesceOverdue(MaxStepsPerTick);
            int steps = 0;
            // A user closed from its own callback (CallbacksSuspended) evaluates no further event: what was not
            // evaluated yet is discarded when the close finishes, and what is held is cut off as of this step.
            while (steps < MaxStepsPerTick && !CallbacksSuspended && Raw.NextEventStep(_stepKeys, out double fraction))
            {
                steps++;
                double at = Math.Max(_frameTime, fraction * frameDelta);
                if (_profileFrame != null) TraceEventStep(fraction, at);
                CollectAffected();
                UpdateIgnoredAll();

                // Time passes up to the event under the input as it was.
                if (at > _frameTime)
                {
                    _frameTime = at;
                    _step++;
                    _profileStep = ProfiledStepKind.BeforeEvent;
                    Raw.ObserveBefore();
                    for (int i = 0; i < _affected.Count; i++)
                    {
                        var program = _affected[i];
                        var state = StateOf(program);
                        if (state.EvalTick != _tick || state.EvalTime < at) Resolve(state, program);
                    }
                    Raw.ObserveStep();
                    Dispatch(final: false);
                    ReplanIfChanged();
                    if (CallbacksSuspended) break;   // closed before the event: it stays unevaluated
                }

                // The event happens.
                _step++;
                _profileStep = ProfiledStepKind.Event;
                _eventPhase = true;
                for (int i = 0; i < _affected.Count; i++) Resolve(_affected[i]);
                _eventPhase = false;
                Dispatch(final: false);
                Raw.EndStep();
                ReplanIfChanged();
                RunAfterStep();
            }
            if (steps == MaxStepsPerTick && !CallbacksSuspended) Raw.NoteStepBudgetSpent();

            // The frame: every action, with the frame's per-frame amounts.
            _frameTime = frameDelta;
            _step++;
            _profileStep = ProfiledStepKind.Frame;
            _finalStep = true;
            Raw.BeginFinalStep();
            UpdateIgnoredAll();
            ResolveFinalPrograms();
            for (int i = 0; i < _extraTickActions.Count; i++) Resolve(GetOrCreateState(_extraTickActions[i]), scheduled: true);
            Dispatch(final: true);
            Raw.EndStep();
            _finalStep = false;
            RunAfterStep();
            LastTickSteps = steps + 1;
        }
        finally
        {
            _ticking = false;
            _planCuts.Clear();
            // A tick a failure ended part-way leaves no step of its own behind for the next one to finish: the actions it
            // evaluated were not dispatched yet, and dispatching them with the next step would raise their events twice.
            _stepResolved.Clear();
            _eventPhase = false;
            _finalStep = false;
        }
        if (_profileFrame != null)
        {
            var recorded = _profileFrame;
            _profileFrame = null;
            _profiler?.EndFrame(recorded, LastTickSteps);
        }
        _delta = frameDelta;
        _inputTime += frameDelta;

        RunAfterStep();   // anything asked for outside the steps (a failed tick, a callback of the outputs)
        AfterTickOutputs();
        EndTick();   // injections made during the tick (fire-action markers included) become the next tick's
        EndTickRecording();
        UpdateHaptics(frameDelta);
        RaisePromptsChanged();   // once, after everything the tick changed
    }

    /// <summary>
    /// Place each change at the moment it reached this player within the frame, so time passes between
    /// them (a press and release within one slow frame last as long as they really did, as far as
    /// arrival times tell). Off: every change counts as arriving at the start of the frame. On by default
    /// for players ticked by <see cref="EnhancedInput"/> in real time; off for manual ticking, where the
    /// deltas passed in are not wall-clock time. Godot delivers most events once per frame; enable
    /// <c>input_devices/buffering/agile_event_flushing</c> for finer arrival times.
    /// </summary>
    [IgnoreMember]
    public bool UseEventTimes { get; set; }

    /// <summary>The clock arrival times are taken from, in microseconds (Godot's monotonic clock by default; tests can set their own).</summary>
    public Func<ulong> Clock
    {
        get => Raw.Clock;
        set => Raw.Clock = value ?? Time.GetTicksUsec;
    }

    /// <summary>
    /// Most input events one tick evaluates one by one. More wait for the next tick, which evaluates them first; input
    /// that would still not fit there is merged (overload), so nothing waits more than one extra tick.
    /// </summary>
    public const int MaxStepsPerTick = 128;

    /// <summary>The evaluation steps the last tick ran: one per input event evaluated, plus the frame itself.</summary>
    [IgnoreMember]
    public int LastTickSteps { get; private set; }

    [IgnoreMember]
    private ulong _lastFrameUsec;
    [IgnoreMember]
    private double _frameStartSeconds, _frameSeconds, _frameDelta;
    [IgnoreMember]
    private double _inputTime;

    /// <summary>
    /// The player's input time in seconds: the sum of the deltas of every tick so far (during a tick, up to
    /// the moment being evaluated). It follows the deltas the player is ticked with, so it pauses with the
    /// game and replays exactly; input buffers and <see cref="ActionState.LastTriggeredTime"/> use it.
    /// </summary>
    [IgnoreMember]
    public double InputTime => _ticking ? StepInputTime : _inputTime;

    [IgnoreMember]
    private double StepInputTime => _inputTime + _frameTime;
    [IgnoreMember]
    private double _frameTime;   // seconds into the tick of the step being evaluated
    [IgnoreMember]
    private bool _finalStep;
    [IgnoreMember]
    private bool _eventPhase;   // evaluating an input event with its changes applied
    private readonly List<SourceKey> _stepKeys = new();
    private readonly List<ActionProgram> _affected = new();
    [IgnoreMember]
    private ulong _affectedAt;
    private readonly List<ActionState> _stepResolved = new();
    private readonly Dictionary<SourceKey, List<ActionProgram>> _actionsByKey = new();
    private readonly List<ActionProgram> _alwaysEvaluate = new();
    private readonly Stack<List<ActionProgram>> _programLists = new();

    /// <summary>
    /// The actions an input event touches: those reading its channels (a macro's steps' keys and sticks included), those
    /// whose reads cannot be known (evaluated at every step), then every action that reads one of those, and so on.
    /// </summary>
    [IgnoreMember]
    private void CollectAffected()
    {
        _affected.Clear();
        _affectedAt++;
        for (int i = 0; i < _stepKeys.Count; i++)
        {
            var key = _stepKeys[i];
            AddAffected(key);
            if (key.Device != SourceKey.AnyDevice) AddAffected(key with { Device = SourceKey.AnyDevice });
        }
        for (int i = 0; i < _alwaysEvaluate.Count; i++) AddAffected(_alwaysEvaluate[i]);
        AddClaimDependents();
        // An action evaluated at this step can change what the actions reading it see: they are evaluated here too.
        if (_readers.Count == 0) return;
        for (int i = 0; i < _affected.Count; i++)
        {
            if (_affected[i].Readers is not { } readers) continue;
            for (int r = 0; r < readers.Count; r++) AddAffected(readers[r]);
        }
    }

    private void AddAffected(in SourceKey key)
    {
        if (!_actionsByKey.TryGetValue(key, out var actions)) return;
        for (int i = 0; i < actions.Count; i++) AddAffected(actions[i]);
    }

    private void AddAffected(ActionProgram program)
    {
        if (program.AffectedAt == _affectedAt) return;
        program.AffectedAt = _affectedAt;
        _affected.Add(program);
    }

    /// <summary>A callback changed contexts, the mode or bindings mid-tick: the rest of the tick uses the new plan.</summary>
    [IgnoreMember]
    private void ReplanIfChanged()
    {
        if (PlanIsStale()) PrepareTick();
    }

    [IgnoreMember]
    private void PollSensorsForTick(double delta)
    {
        if (PlanIsStale()) CompilePlan();
        _polledSensors.Clear();
        _fusionWanted.Clear();
        for (int i = 0; i < _sensorSources.Count; i++) PollSensors(_sensorSources[i]);
        if (_fusionWanted.Count > 0) FuseOrientations(delta);
        if (_pollMouseRay) PollPointerRay(0);
        if (_pollTouchRay) PollPointerRay(1);
    }

    /// <summary>
    /// Projects a pointer position into a ray (origin, direction), replacing the view camera's projection — for
    /// tests, tools and custom views. Return null when there is no ray. Null (default): the view camera projects.
    /// </summary>
    public Func<Vector2, (Vector3 Origin, Vector3 Direction)?> PointerRayProjector { get; set; }

    /// <summary>
    /// The pointer's ray through the view camera, written once per tick as one sample (mouse: pointer 0, the
    /// first finger down: pointer 1) and recorded as such — so a replay uses the rays that were seen, whatever the
    /// camera does meanwhile. No camera, or no finger down: no ray.
    /// </summary>
    [IgnoreMember]
    private void PollPointerRay(long pointer)
    {
        var originKey = SourceKey.ForPointerRay(false, pointer);
        var directionKey = SourceKey.ForPointerRay(true, pointer);
        bool has = true;
        Vector2 position;
        if (pointer == 0) position = Raw.MousePosition;
        else
        {
            var touch = Raw.Read(SourceKey.ForTouch(TouchChannel.Position));
            position = new Vector2(touch.X, touch.Y);
            has = Raw.Read(SourceKey.ForTouch(TouchChannel.Pressed)) != Vector4.Zero;
        }
        (Vector3 Origin, Vector3 Direction)? ray = null;
        if (has)
        {
            if (PointerRayProjector != null) ray = PointerRayProjector(position);
            else
            {
                var camera = GetViewCamera();
                if (camera != null && camera.IsInsideTree()) ray = (camera.ProjectRayOrigin(position), camera.ProjectRayNormal(position));
            }
        }
        if (ray == null)
        {
            if (Raw.IsPresent(directionKey))
            {
                Raw.Cancel(originKey, InputEndReason.TrackingLost);
                Raw.Cancel(directionKey, InputEndReason.TrackingLost);
            }
            return;
        }
        Raw.MarkTracked(originKey);
        Raw.MarkTracked(directionKey);
        Raw.BeginSample(++_poseSequence);
        try
        {
            ReceiveChannel(originKey, Lanes.Of(ray.Value.Origin));
            ReceiveChannel(directionKey, Lanes.Of(ray.Value.Direction));
        }
        finally
        {
            Raw.EndSample();
        }
    }

    /// <summary>
    /// Forces the active bindings to be compiled again on the next tick. Needed only after editing, in place, a
    /// condition, sequence, trigger group's list or curve that an active binding uses: edits to bindings, their
    /// sources, modifier and trigger lists, contexts, rebinding and mode changes are noticed on their own.
    /// </summary>
    [IgnoreMember]
    public void RefreshBindings()
    {
        _planDirty = true;
        InvalidatePrompts();
    }

    /// <summary>How many times the active bindings were compiled (for profiling and tests).</summary>
    [IgnoreMember]
    public int PlanCompileCount { get; private set; }

    /// <summary>How many calls to <see cref="Tick"/> were ignored because they came from inside a tick.</summary>
    [IgnoreMember]
    public int ReentrantTicksIgnored { get; private set; }

    [IgnoreMember]
    private bool _warnedReentrantTick;

    [IgnoreMember]
    private bool PlanIsStale()
    {
        if (_planDirty || LayoutIsStale()) return true;
        foreach (var entry in _ordered)
        {
            var context = entry.Context;
            if (entry.PlanVersion != context.Version) return true;
            if (context.BindingList.Shared && entry.PlanCount != context.BindingList.Items.Count) return true;
        }
        // A source edited anywhere: compile again only if it is one this plan read (a composite's parts included).
        if (_seenSourceVersion != InputSource.EditVersion)
        {
            _seenSourceVersion = InputSource.EditVersion;
            foreach (var compiled in _plan)
            {
                var nodes = compiled.SourceNodes;
                for (int i = 0; i < nodes.Length; i++)
                    if (nodes[i].Version != compiled.SourceVersions[i]) return true;
            }
        }
        // Godot arrays handed out can change through any alias, which raises nothing. They are compared with the
        // snapshots taken when the plan was compiled, item by item (one native pass each), once a tick: such an edit
        // takes effect at the next tick (docs/ownership.md). Exact: a same-count replacement or a reorder is seen.
        if (_aliasesCheckedAt == _tickStarts) return false;
        _aliasesCheckedAt = _tickStarts;
        foreach (var entry in _ordered)
            if (entry.Context.BindingList.Shared && (entry.PlanItems == null || !entry.Context.BindingList.Items.RecursiveEqual(entry.PlanItems))) return true;
        if (_watchedLists.Count != 0 && !_watchedLists.RecursiveEqual(_watchedSnapshot)) return true;
        // A binding handed its modifier or trigger list out (or took one in) since the compile (rare: once per list a
        // binding holds). An edit through the new alias may already have happened: its lists are compared item by item
        // with what was compiled, then watched like the rest. Reading a list is no edit, so nothing is compiled again.
        if (_watchedListsVersion != ActionBinding.SharedListsVersion && !WatchNewlySharedLists()) return true;
        return false;
    }

    // False when a newly handed-out list no longer holds what the plan compiled.
    [IgnoreMember]
    private bool WatchNewlySharedLists()
    {
        _watchedListsVersion = ActionBinding.SharedListsVersion;
        foreach (var compiled in _plan)
        {
            var binding = compiled.Binding;
            if (binding == null) continue;
            if (binding.ModifiersShared && !compiled.ModifiersWatched)
            {
                if (!SameItems(binding.ModifierList, compiled.Modifiers)) return false;
                Watch(binding.ModifierList);
                compiled.ModifiersWatched = true;
            }
            if (binding.TriggersShared && !compiled.TriggersWatched)
            {
                if (!SameItems(binding.TriggerList, compiled.Triggers)) return false;
                Watch(binding.TriggerList);
                compiled.TriggersWatched = true;
            }
        }
        return true;
    }

    private static bool SameItems<[MustBeVariant] T>(Godot.Collections.Array<T> list, T[] compiled) where T : GodotObject
    {
        int count = list?.Count ?? 0;
        if (count != compiled.Length) return false;
        for (int i = 0; i < count; i++)
            if (!ReferenceEquals(list[i], compiled[i])) return false;
        return true;
    }

    // The source edit count the plan was last checked against.
    [IgnoreMember]
    private int _seenSourceVersion = -1;

    // Ticks started, and the one whose handed-out lists were last compared (see PlanIsStale).
    [IgnoreMember]
    private long _tickStarts, _aliasesCheckedAt = -1;

    // The lists the plan compiled that may change through an alias (modifier and trigger lists handed out, a
    // composite's parts), and a copy of each as compiled: only the lists the current plan reads, compared once a tick
    // (PlanIsStale) in one native pass. Copies are kept across compiles (see BeginWatching and Watch): a context switch
    // compiles every binding again, and copying every list each time made one cost about ten times what it did.
    [IgnoreMember]
    private Godot.Collections.Array _watchedLists = new();
    [IgnoreMember]
    private Godot.Collections.Array _watchedSnapshot = new();
    [IgnoreMember]
    private int _watchedListsVersion = -1;

    // Every list watched (by reference), with its copy, its slot in the two arrays above (-1 while the plan does not
    // read it: kept, uncompared, for a context switched back in) and the last compile that read it.
    [IgnoreMember]
    private readonly Dictionary<object, WatchedList> _watchedByList = new(ReferenceEqualityComparer.Instance);
    [IgnoreMember]
    private int _watchCompile, _liveWatched;

    private sealed class WatchedList
    {
        public Godot.Collections.Array Live;   // the list itself (an untyped view of it, not a copy)
        public Godot.Collections.Array Copy;   // what it held when last compiled or checked
        public Variant LiveValue, CopyValue;   // the two as Variants, made once: putting them in a slot allocates nothing
        public int Slot = -1;
        public int UsedBy;

        // The copy is the player's own: a replaced one is released now, not when the garbage collector finds it, so the
        // stages a copy held (a modifier removed through an alias, say) are not kept alive by it.
        public void TakeCopy()
        {
            CopyValue.Dispose();
            Copy?.Dispose();
            Copy = Live.Duplicate();
            CopyValue = Variant.From(Copy);
        }

        // The list itself is the binding's (Live is only a view of it): only the player's own references go.
        public void Release()
        {
            LiveValue.Dispose();
            CopyValue.Dispose();
            Copy?.Dispose();
        }
    }

    // Slots of the compared arrays no list uses (a list left the plan): they hold one empty array on both sides, which
    // compares equal at once, until a list that joins the comparison takes the slot.
    [IgnoreMember]
    private readonly Stack<int> _vacantSlots = new();
    [IgnoreMember]
    private Variant _vacant;

    [IgnoreMember]
    private readonly List<InputSource> _sourceScratch = new();

    // Notes every source a binding reads (the effective source and, for a composite, its parts at every depth) with its
    // edit count, and watches the parts lists.
    [IgnoreMember]
    private void RecordSources(CompiledBinding compiled, InputSource source)
    {
        _sourceScratch.Clear();
        if (source != null) CollectSourceNodes(source, 0);
        if (_sourceScratch.Count == 0)
        {
            compiled.SourceNodes = Array.Empty<InputSource>();
            compiled.SourceVersions = Array.Empty<int>();
            return;
        }
        // The same sources as compiled last time (the usual case: a context switch compiles every binding again) keep
        // their arrays; only the edit counts are taken again.
        if (!CollectionsMarshal.AsSpan(_sourceScratch).SequenceEqual(compiled.SourceNodes))
        {
            compiled.SourceNodes = _sourceScratch.ToArray();
            compiled.SourceVersions = new int[_sourceScratch.Count];
        }
        for (int i = 0; i < _sourceScratch.Count; i++)
        {
            var node = _sourceScratch[i];
            compiled.SourceVersions[i] = node.Version;
            if (node.PartList is { } parts) Watch(parts);
        }
    }

    [IgnoreMember]
    private void CollectSourceNodes(InputSource source, int depth)
    {
        // Cycles were refused before; the depth bound keeps a deep but finite graph from recursing without end.
        if (source == null || depth > InputSource.MaxCompositeDepth) return;
        _sourceScratch.Add(source);
        if (source.PartList is not { } parts) return;
        foreach (var part in parts) CollectSourceNodes(part, depth + 1);
    }

    // A list the plan compiled, compared once a tick with its copy (PlanIsStale). A list compared until now keeps its
    // copy, which BeginWatching (or this tick's comparison) found exact; one known but not compared since (its context
    // was out) is checked first and copied again if it changed meanwhile; a new one is copied as it is now, which is
    // what was just compiled.
    private void Watch<[MustBeVariant] T>(Godot.Collections.Array<T> list)
    {
        ref var watched = ref CollectionsMarshal.GetValueRefOrAddDefault(_watchedByList, list, out bool known);
        if (!known)
        {
            var live = (Godot.Collections.Array)list;
            watched = new WatchedList { Live = live, LiveValue = Variant.From(live), UsedBy = _watchCompile - 1 };
            watched.TakeCopy();
        }
        else if (watched.Slot < 0 && !watched.Live.RecursiveEqual(watched.Copy)) watched.TakeCopy();
        if (watched.Slot < 0) Compare(watched);
        if (watched.UsedBy == _watchCompile) return;
        watched.UsedBy = _watchCompile;
        _liveWatched++;
    }

    // Puts a list and its copy in the comparison, in a vacant slot if there is one.
    [IgnoreMember]
    private void Compare(WatchedList watched)
    {
        if (_vacantSlots.TryPop(out int slot))
        {
            _watchedLists[slot] = watched.LiveValue;
            _watchedSnapshot[slot] = watched.CopyValue;
        }
        else
        {
            slot = _watchedLists.Count;
            _watchedLists.Add(watched.LiveValue);
            _watchedSnapshot.Add(watched.CopyValue);
        }
        watched.Slot = slot;
    }

    // Before a compile: the compared lists keep their copies while they all still hold exactly what their copies hold
    // (one native pass, the same comparison as at every tick). Otherwise (a list edited through an alias, the usual
    // reason for this compile) only the lists that changed are copied afresh, as the compile is about to read them.
    [IgnoreMember]
    private void BeginWatching()
    {
        _watchCompile++;
        _liveWatched = 0;
        if (_watchedLists.Count == 0 || _watchedLists.RecursiveEqual(_watchedSnapshot)) return;
        foreach (var watched in _watchedByList.Values)
        {
            if (watched.Slot < 0 || watched.Live.RecursiveEqual(watched.Copy)) continue;
            watched.TakeCopy();
            _watchedSnapshot[watched.Slot] = watched.CopyValue;
        }
    }

    // After a compile: lists no binding of the plan reads any more (a context removed, a binding replaced) leave the
    // comparison, since no edit to them can change what the plan does; their copies are kept for a context switched back
    // in (Watch checks them then). Once they outnumber the lists in use (and 64) they are dropped, so the references
    // held do not grow without end; vacant slots are compacted away on the same terms.
    [IgnoreMember]
    private void EndWatching()
    {
        if (_liveWatched < _watchedLists.Count - _vacantSlots.Count)
        {
            if (_vacant.VariantType == Variant.Type.Nil) _vacant = Variant.From(new Godot.Collections.Array());
            foreach (var watched in _watchedByList.Values)
            {
                if (watched.Slot < 0 || watched.UsedBy == _watchCompile) continue;
                _watchedLists[watched.Slot] = _vacant;
                _watchedSnapshot[watched.Slot] = _vacant;
                _vacantSlots.Push(watched.Slot);
                watched.Slot = -1;
            }
        }
        if (_vacantSlots.Count > 64 && _vacantSlots.Count > _liveWatched)
        {
            _vacantSlots.Clear();
            _watchedLists.Clear();
            _watchedSnapshot.Clear();
            foreach (var watched in _watchedByList.Values)
                if (watched.Slot >= 0)
                {
                    watched.Slot = -1;
                    Compare(watched);
                }
        }
        int unused = _watchedByList.Count - _liveWatched;
        if (unused <= 64 || unused <= _liveWatched) return;
        _staleWatched.Clear();
        foreach (var (list, watched) in _watchedByList)
            if (watched.UsedBy != _watchCompile) _staleWatched.Add(list);
        foreach (var list in _staleWatched)
            if (_watchedByList.Remove(list, out var dropped)) dropped.Release();
        _staleWatched.Clear();
    }

    [IgnoreMember]
    private readonly List<object> _staleWatched = new();

    /// <summary>
    /// Reads every active binding once — its action, effective source, the channels it reads, and its
    /// modifier and trigger lists, as the player's layout resolves them — in context order, then the bindings
    /// the layout adds to each context. Reused until something it depends on changes.
    /// </summary>
    [IgnoreMember]
    private void CompilePlan()
    {
        _planDirty = false;
        _unboundBuffers.Clear();   // the context changes take effect: what they left unbound stays forgotten
        InvalidatePrompts();   // also edits to active contexts and layouts, which are seen only here
        _replacedReason = _layoutSwitched ? InputEndReason.LayoutChanged : InputEndReason.BindingChanged;
        foreach (var (action, reason) in _removedCuts) _planCuts.TryAdd(action, reason);
        _removedCuts.Clear();
        _layoutSwitched = false;
        _layoutSignature = _layout?.Signature ?? 0;
        _actionSettings.Clear();
        BeginCompileChecks();
        _eventLoops.Clear();
        PlanCompileCount++;
        OrderEntries();
        _plan.Clear();
        _planActions.Clear();
        _plannedStateCount = 0;
        _hasSleepablePrograms = false;
        _sensorSources.Clear();
        _pollMouseRay = _pollTouchRay = false;
        _consumptionDirty = true;
        BeginWatching();
        _watchedListsVersion = ActionBinding.SharedListsVersion;
        _seenSourceVersion = InputSource.EditVersion;
        _aliasesCheckedAt = _tickStarts;
        RecycleProgramLists(_actionsByKey);
        foreach (var program in _programs.Values) program.Bindings.Clear();

        foreach (var entry in _ordered)
        {
            var context = entry.Context;
            var bindings = context.BindingList.Items;
            entry.PlanVersion = context.Version;
            int count = bindings.Count;
            entry.PlanCount = count;
            // A handed-out list is compared with a copy once a tick; the copy taken last time is kept while it still
            // matches (a context switch or a priority change compiles again with the same bindings).
            if (!context.BindingList.Shared) entry.PlanItems = null;
            else if (entry.PlanItems == null || !bindings.RecursiveEqual(entry.PlanItems)) entry.PlanItems = bindings.Duplicate();
            var added = _layout?.AddedBindings(context);
            int slots = count + (added?.Count ?? 0);
            if (entry.Memories.Length < slots) Array.Resize(ref entry.Memories, slots);
            if (entry.CompiledSlots.Length < slots) Array.Resize(ref entry.CompiledSlots, slots);
            else Array.Clear(entry.CompiledSlots, slots, entry.CompiledSlots.Length - slots);

            for (int i = 0; i < count; i++)
            {
                var binding = bindings[i];
                binding?.BelongsTo(context);   // its shortcuts tell this context when they change it
                CompileBinding(entry, binding, i);
            }
            // Bindings the layout adds: their memories follow the context's own.
            for (int i = count; i < slots; i++) CompileBinding(entry, added[i - count], i);
        }

        PairPointerTaps();
        ResetFinalWork();

        // Which actions each channel drives, and which actions look at other actions.
        _alwaysEvaluate.Clear();
        RecycleProgramLists(_readers);
        ScheduleReaders();
        foreach (var (action, program) in _programs)
            _readers.TryGetValue(action, out program.Readers);

        // Drop lists of actions no longer bound (keeps the dictionary from growing forever).
        _keyActions.Clear();
        foreach (var pair in _programs)
            if (pair.Value.Bindings.Count == 0) _keyActions.Add(pair.Key);
        foreach (var action in _keyActions)
            if (_programs.Remove(action, out var removed) && removed.State is { } retired)
            {
                retired.StopSharingEvaluationClock();
                removed.State = null;
            }
        _keyActions.Clear();
        ForgetStageFaults();
        EndCompileChecks();
        EndWatching();
    }

    private readonly List<EnhancedInputAction> _keyActions = new();
    private readonly List<InputSource> _sensorSources = new();
    [IgnoreMember]
    private bool _pollMouseRay, _pollTouchRay;
    private readonly HashSet<InputSource> _warnedSourceCycles = new();

    [IgnoreMember]
    private void PairPointerTaps()
    {
        Dictionary<(ContextEntry, SourceKey, ControllerFamilies, float, float, float, float, bool), float> distances = null;
        foreach (var binding in _plan)
        {
            if (!SimplePointerTap(binding, out var tap) || tap.Taps != 2 || tap.Exclusive) continue;
            distances ??= new();
            var key = TapPairKey(binding, tap);
            // Several double-tap rules for one pointer are ambiguous if their distances differ.
            if (distances.TryGetValue(key, out float distance) && distance != tap.MaxDistance) distances[key] = 0f;
            else distances[key] = tap.MaxDistance;
        }
        if (distances == null) return;
        foreach (var binding in _plan)
            if (SimplePointerTap(binding, out var tap) && tap.Taps == 1 && tap.Exclusive && tap.MaxDistance <= 0f
                && distances.TryGetValue(TapPairKey(binding, tap), out float distance))
                binding.PairedTapDistance = distance;
    }

    private bool SimplePointerTap(CompiledBinding binding, out TapTrigger tap)
    {
        tap = SoleTap(binding.Triggers);
        return tap != null && binding.Keys.Length == 1 && binding.Keys[0].Kind is RawKind.MouseButton or RawKind.TouchPressed
            && binding.Action.ValueKind == ActionValueKind.Digital && binding.Modifiers.Length == 0
            && !HasTriggers(ActionTriggers(binding.Action)) && (ActionModifiers(binding.Action)?.Count ?? 0) == 0;
    }

    // The binding's one trigger when it is a Tap, or a group (at any depth) whose only trigger is one: inside a group a
    // tap pairs with a double tap by pointer position as it does outside one (the group hands the distance down).
    // Decided when the plan is made, so Enabled is not asked: switching it never rebuilds the plan, and a disabled tap
    // evaluates nothing, so pairing it costs nothing.
    [IgnoreMember]
    private static TapTrigger SoleTap(InputTrigger[] triggers)
    {
        if (triggers.Length != 1) return null;
        if (triggers[0] is TapTrigger direct) return direct;
        if (triggers[0] is not TriggerGroup group) return null;
        TapTrigger found = null;
        foreach (var leaf in TriggerGroup.Leaves(group.Triggers))
        {
            if (found != null || leaf is not TapTrigger tap) return null;
            found = tap;
        }
        return found;
    }

    private static (ContextEntry, SourceKey, ControllerFamilies, float, float, float, float, bool) TapPairKey(CompiledBinding binding, TapTrigger tap)
        => (binding.Entry, binding.Keys[0], binding.Controllers, tap.TapSeconds, tap.GapSeconds,
            tap.ActuationThreshold, tap.ReleaseThreshold, binding.Action.TriggerWhenPaused);

    private void AddKeyAction(in SourceKey key, ActionProgram program)
        => AddProgramEdge(_actionsByKey, key, program);

    private void AddProgramEdge<TKey>(Dictionary<TKey, List<ActionProgram>> index, TKey key, ActionProgram program)
    {
        if (!index.TryGetValue(key, out var list))
            index[key] = list = _programLists.TryPop(out var reuse) ? reuse : new List<ActionProgram>(2);
        if (!list.Contains(program)) list.Add(program);
    }

    private void RecycleProgramLists<TKey>(Dictionary<TKey, List<ActionProgram>> index)
    {
        foreach (var list in index.Values)
        {
            list.Clear();
            _programLists.Push(list);
        }
        index.Clear();
    }

    // ------------------------------------------------------------------
    //  Scheduling actions that read other actions
    // ------------------------------------------------------------------

    // Who reads whom: when an action is evaluated at an input event, the actions reading it are evaluated there too.
    private readonly Dictionary<EnhancedInputAction, List<ActionProgram>> _readers = new();
    private readonly List<SourceKey> _readerKeyScratch = new();
    private ReadCollector _readerScratch;

    /// <summary>
    /// For every bound action whose triggers or modifiers (its bindings' or its own, as the layout has them) read other
    /// actions or raw inputs of their own (macros, chords, conditions, Combine, Latch, Branch): what they read,
    /// so an input event evaluates them only when it touches one of those — the raw inputs join the channel index, the
    /// actions the readers index. An action whose reads cannot all be known (code predicates, a custom trigger,
    /// modifier, condition or macro step, a cooldown's own timing) is evaluated at every step instead, as before. Every
    /// action is still evaluated at the frame's end, where time-based triggers move on.
    /// </summary>
    [IgnoreMember]
    private void ScheduleReaders()
    {
        var collector = _readerScratch ??= new ReadCollector(FindAction);
        var keys = _readerKeyScratch;
        foreach (var (action, program) in _programs)
        {
            var list = program.Bindings;
            collector.Clear();
            // What the bindings' stages read was read once already (CompilesSafely); one read again that throws now
            // leaves its action evaluated at every step.
            var outer = StageGuard.BeginScope();
            bool reads = false;
            StageFault failed;
            try { reads = ScheduleReads(action, list, collector); }
            finally { failed = StageGuard.EndScope(outer); }
            if (failed != null)
            {
                CompileFailed(action, null, failed, scheduling: true);
                _alwaysEvaluate.Add(program);
                continue;
            }
            if (!reads) continue;
            if (!collector.Known)
            {
                _alwaysEvaluate.Add(program);
                continue;
            }
            foreach (var read in collector.Actions)
            {
                if (read == null) continue;
                AddProgramEdge(_readers, read, program);
            }
            foreach (var input in collector.Inputs)
            {
                keys.Clear();
                input.CollectKeys(keys);
                foreach (var key in keys) AddKeyAction(key, program);
            }
        }
        collector.Clear();
        keys.Clear();
    }

    // What an action's bindings and its own stages read, into the collector; whether any reads other actions.
    private bool ScheduleReads(EnhancedInputAction action, List<CompiledBinding> list, ReadCollector collector)
    {
        bool reads = false;
        for (int i = 0; i < list.Count; i++)
        {
            var compiled = list[i];
            if (!ReadsOtherActions(compiled.Triggers) && !ModifiersReadOtherActions(compiled.Modifiers)) continue;
            reads = true;
            foreach (var trigger in compiled.Triggers) collector.Trigger(trigger);
            foreach (var modifier in compiled.Modifiers) collector.Modifier(modifier);
        }
        var actionTriggers = _layout != null || action.Stages.Shared ? ActionTriggers(action) : null;
        var actionModifiers = _layout != null || action.Stages.Shared ? ActionModifiers(action) : null;
        if (ReadsOtherActions(actionTriggers) || ModifiersReadOtherActions(actionModifiers))
        {
            reads = true;
            if (actionTriggers != null) foreach (var trigger in actionTriggers) collector.Trigger(trigger);
            if (actionModifiers != null) foreach (var modifier in actionModifiers) collector.Modifier(modifier);
        }
        return reads;
    }

    // One binding into the plan, as the layout resolves it (skipped when disabled there or outside the mode's groups).
    private void CompileBinding(ContextEntry entry, ActionBinding binding, int index)
    {
        ref var slot = ref entry.CompiledSlots[index];
        var action = binding?.Action;
        if (action == null)
        {
            slot = null;
            return;
        }
        var resolved = InputBindingLayout.ResolveLive(_layout, entry.Context, binding);
        binding.BelongsTo(resolved.AddedBy);   // also covers layout resources loaded from disk
        if (!resolved.Enabled || (_activeMode != null && !_activeMode.Allows(resolved.GroupList)))
        {
            slot = null;
            LeavePlan(entry, binding, index, action, resolved.Enabled ? InputEndReason.ControlSchemeChanged : _replacedReason);
            return;
        }

        var source = EffectiveSource(resolved, out _);
        if (source != null && source.Kind == SourceKind.Composite && source.FindPartCycle() is { } cycle)
        {
            // A composite holding itself would never finish reading: the binding reads nothing (the validator reports it).
            if (_warnedSourceCycles.Add(source))
                GD.PushWarning($"[GodotEnhancedInput] An input of {action} contains itself ({BindingValidator.DescribeCycle(cycle)}): it reads nothing.");
            source = null;
        }
        _keyScratch.Clear();
        source?.CollectKeys(_keyScratch);
        // Re-resolve every resource as before. Keep the backing objects and snapshots for unchanged slots.
        var compiled = slot ??= new CompiledBinding { Entry = entry, Index = index, Keys = Array.Empty<SourceKey>() };
        compiled.Binding = binding;
        compiled.Action = action;
        compiled.Source = source;
        if (!CollectionsMarshal.AsSpan(_keyScratch).SequenceEqual(compiled.Keys)) compiled.Keys = _keyScratch.ToArray();
        compiled.Controllers = resolved.Controllers;
        compiled.Modifiers = Snapshot(resolved.ModifierList, compiled.Modifiers);
        compiled.Triggers = Snapshot(resolved.TriggerList, compiled.Triggers);
        compiled.HasTriggers = HasTriggers(compiled.Triggers);
        RecordSources(compiled, source);
        // Lists that may change through an alias: the binding's own once handed out (or in), and any a layout gives
        // instead. Each list on its own: one handed out leaves the other unwatched.
        compiled.ModifiersWatched = binding.ModifiersShared || !ReferenceEquals(resolved.ModifierList, binding.ModifierList);
        compiled.TriggersWatched = binding.TriggersShared || !ReferenceEquals(resolved.TriggerList, binding.TriggerList);
        if (compiled.ModifiersWatched && resolved.ModifierList != null) Watch(resolved.ModifierList);
        if (compiled.TriggersWatched && resolved.TriggerList != null) Watch(resolved.TriggerList);
        if (!CompilesSafely(compiled))
        {
            // A stage of the project's threw while the plan read what it needs of it: the binding is left out, as a
            // disabled one is, until a later plan compiles it (StageFaults).
            slot = null;
            ref var memory = ref entry.Memories[index];
            if (memory != null && memory.Matches(compiled)) LeavePlan(entry, binding, index, action, InputEndReason.BindingChanged);
            else
            {
                // Never evaluated yet: a memory of its own, hidden, so input held when it comes back was held all along.
                memory = new BindingMemory { Binding = binding, Source = compiled.Source, ModifierRefs = compiled.Modifiers, TriggerRefs = compiled.Triggers };
                memory.Ensure(compiled.Modifiers.Length, compiled.Triggers.Length);
                memory.Suppressed = true;
            }
            return;
        }
        compiled.PairedTapDistance = 0;
        compiled.ClaimAbove = false;   // worked out with the claimants (BuildClaimants)
        if (source != null && UsesSensors(source)) _sensorSources.Add(source);
        int ray = PointerRayOf(action, source);
        _pollMouseRay |= ray == 1;
        _pollTouchRay |= ray == 2;

        ref var program = ref CollectionsMarshal.GetValueRefOrAddDefault(_programs, action, out _);
        program ??= new ActionProgram(action);
        if (program.Bindings.Count == 0)
        {
            program.PlanIndex = _planActions.Count;
            program.CanSettle = program.CanSleep = true;
            program.SettledIdle = false;
            program.SettledSuppressed = false;
            if (_states.TryGetValue(action, out program.State)) _plannedStateCount++;
            _planActions.Add(program);
        }
        program.CanSettle &= CanSettleBinding(compiled);
        program.CanSleep = program.CanSleep && program.CanSettle && IsPhysicalKeyBinding(compiled);
        _hasSleepablePrograms |= program.CanSleep || entry.Rank > 0;
        program.Bindings.Add(compiled);
        for (int k = 0; k < compiled.Keys.Length; k++) AddKeyAction(compiled.Keys[k], program);
        _plan.Add(compiled);
    }

    // A binding the active control scheme leaves out, or the layout disables: if it was giving its action input, the
    // action is cut off with the reason (ControlSchemeChanged; LayoutChanged or BindingChanged) — not released: the key is
    // still down — and its memory is kept as hidden, so input still held when the binding comes back was held all along
    // (InputPlayer.PrimeResumed), not a new press, and its modifiers start afresh.
    private void LeavePlan(ContextEntry entry, ActionBinding binding, int index, EnhancedInputAction action, InputEndReason reason)
    {
        var memory = entry.Memories[index];
        if (memory == null || !ReferenceEquals(memory.Binding, binding)) return;
        memory.ClaimsOnlyHeld = false;   // what it claimed ends here; failing again later, it keeps nothing it took meanwhile
        memory.HeldClaims?.Clear();
        if (memory.Suppressed) return;
        if (GivesInput(memory, action)) _planCuts.TryAdd(action, reason);
        memory.Held = false;
        memory.Reset();
        memory.Structured?.Reset();
        memory.ActuatedSince = 0;
        memory.Suppressed = true;
    }

    // Whether a binding (its memory) gives its active action input: a numeric binding read non-zero, a structured one
    // owning the action's sample.
    private bool GivesInput(BindingMemory memory, EnhancedInputAction action)
    {
        if (action == null || !_states.TryGetValue(action, out var state) || state.Phase == TriggerPhase.Idle) return false;
        if (!ValueFields.IsStructured(action.ValueKind)) return memory.Held;
        return memory.Binding != null && (ReferenceEquals(state.Owner, memory.Binding) || ReferenceEquals(state.ExplicitOwner, memory.Binding));
    }

    private static T[] Snapshot<[MustBeVariant] T>(Godot.Collections.Array<T> array, T[] previous) where T : GodotObject
    {
        int count = array?.Count ?? 0;
        if (count == 0) return Array.Empty<T>();
        if (previous?.Length == count)
        {
            int i = 0;
            while (i < count && ReferenceEquals(previous[i], array[i])) i++;
            if (i == count) return previous;
        }
        var result = new T[count];
        for (int i = 0; i < count; i++) result[i] = array[i];
        return result;
    }

    // These exact trigger implementations are idle at zero after a release. A subclass may depend
    // on time or external state even at zero and therefore uses the general evaluator.
    private static bool CanSettleBinding(CompiledBinding binding)
    {
        if (binding.Source == null || !CanProbeNeutral(binding.Source.Kind) || binding.Keys.Length == 0 ||
            binding.Modifiers.Length != 0) return false;
        foreach (var trigger in binding.Triggers)
            if (trigger != null && trigger.GetType() != typeof(PressedTrigger) && trigger.GetType() != typeof(HoldTrigger)) return false;
        return true;
    }

    private static bool IsPhysicalKeyBinding(CompiledBinding binding)
        => binding.Source.Kind == SourceKind.Key && binding.Keys.Length == 1 && binding.Keys[0].Kind == RawKind.PhysicalKey;

    // These sources can be observed without polling InputMap or visiting mutable composite parts.
    [IgnoreMember]
    private static bool CanProbeNeutral(SourceKind kind)
        => kind is not (SourceKind.None or SourceKind.InputMapAction or SourceKind.Composite);

    private static bool ReadsOtherActions(IList<InputTrigger> triggers)
    {
        if (triggers == null) return false;
        for (int i = 0; i < triggers.Count; i++)
            if (triggers[i] is TriggerGroup || (triggers[i] != null && triggers[i].ReadsActions())) return true;
        return false;
    }

    // A disabled modifier never runs, so it reads nothing.
    private static bool ModifiersReadOtherActions(IList<InputModifier> modifiers)
    {
        if (modifiers == null) return false;
        for (int i = 0; i < modifiers.Count; i++)
            if (modifiers[i] != null && modifiers[i].Enabled && modifiers[i].ReadsActions()) return true;
        return false;
    }

    // 0: none, 1: a ray from the mouse, 2: a ray from a finger.
    [IgnoreMember]
    private static int PointerRayOf(EnhancedInputAction action, InputSource source)
    {
        if (source == null) return 0;
        var pointer = source.IsPointerPosition && action.ValueKind == ActionValueKind.Ray3D ? source
            : source.Kind == SourceKind.Composite && source.CompositeMode == CompositeMode.Ray && source.PartList is { Count: 1 } parts && parts[0] != null && parts[0].IsPointerPosition ? parts[0]
            : null;
        if (pointer == null) return 0;
        return pointer.Kind == SourceKind.Touch ? 2 : 1;
    }

    [IgnoreMember]
    private static bool UsesSensors(InputSource source)
    {
        if (source.Kind is SourceKind.Motion or SourceKind.JoyTouchpad) return true;
        // The parts as they are (PartList): reading Parts would make an empty list for a composite that has none.
        if (source.Kind != SourceKind.Composite || source.PartList is not { } parts || !InputSource.EnterParts()) return false;
        try
        {
            foreach (var part in parts)
                if (part != null && UsesSensors(part)) return true;
            return false;
        }
        finally { InputSource.LeaveParts(); }
    }

    // Once per tick, at its start: what handles give for the tick (and which are held off behind a handle's cut). Not
    // part of PrepareTick, which a mid-tick replan runs again: a handle changed during the tick must stay unseen until the next.
    [IgnoreMember]
    private void SnapshotInjections()
    {
        foreach (var pair in _injections) pair.Value.BeginTick(HandleCutWaits(pair.Key));
    }

    [IgnoreMember]
    private void PrepareTick()
    {
        if (PlanIsStale()) CompilePlan();

        _extraTickActions.Clear();
        _extraTickActionSet.Clear();
        _blockRank = int.MaxValue;

        foreach (var entry in _ordered)
            if (entry.Context.BlockLowerPriority && _blockRank == int.MaxValue) _blockRank = entry.Rank;
        RefreshConsumption();

        foreach (var pair in _injections)
            if (pair.Value.IsHeld || pair.Value.HasPeak) AddTickAction(pair.Key);

        // Bound state is owned by the current programs. Only look for detached states when one exists.
        if (_states.Count == _plannedStateCount) return;

        // Let detached actions finish, then keep their history only while a caller still owns the action.
        _retiredActions.Clear();
        foreach (var (action, state) in _states)
        {
            if (_programs.ContainsKey(action)) continue;
            if (state.IsActive) AddExtraTickAction(action);
            else if (state.LastTick != _tick && !_extraTickActionSet.Contains(action)) _retiredActions.Add(action);
        }
        foreach (var action in _retiredActions)
            if (_states.Remove(action, out var state))
            {
                _dormantStates.Add(action, state);
                StateSetVersion++;
                RetireIntoFrames(action, state);
            }
        _retiredActions.Clear();
    }

    [IgnoreMember]
    private bool _consumptionDirty = true;
    [IgnoreMember]
    private ulong _maskVersion = 1;
    [IgnoreMember]
    private int _seenConsumptionVersion, _seenPhysicalKeyVersion;

    // At the start of a tick (and after a mid-tick replan): the claimants again when the plan, an action's ConsumeInput or
    // the keyboard's physical keys changed; which of them run when enabling, pausing or blocking changed.
    [IgnoreMember]
    private void RefreshConsumption()
    {
        int consumptionVersion = EnhancedInputAction.ConsumptionVersion;
        int physicalKeyVersion = Raw.PhysicalKeyVersion;
        if (_consumptionDirty || _seenConsumptionVersion != consumptionVersion || _seenPhysicalKeyVersion != physicalKeyVersion)
        {
            _consumptionDirty = false;
            _maskVersion++;
            _seenConsumptionVersion = consumptionVersion;
            _seenPhysicalKeyVersion = physicalKeyVersion;
            BuildClaimants();
        }
        RefreshClaimEligibility();
    }

    // The bit set is indexed by plan order. A slot stays scheduled until its settled result can
    // be proven unchanged by everything except an event on its indexed keys or a policy edit.
    private readonly SettledEvaluationClock _settledClock = new();
    private ulong[] _finalWork = Array.Empty<ulong>();
    [IgnoreMember]
    private int _sleepingPrograms;
    [IgnoreMember]
    private int _actionEnableVersion;
    [IgnoreMember]
    private bool _canSleep, _hasSleepablePrograms;
    private (int Settings, int Enabled, int Tracking, int BlockRank, ulong Mask) _sleepVersion;

    [IgnoreMember]
    private void ResetFinalWork()
    {
        int words = (_planActions.Count + 63) / 64;
        if (_finalWork.Length < words) Array.Resize(ref _finalWork, words);
        _finalWork.AsSpan(0, words).Fill(ulong.MaxValue);
        if (words != 0 && (_planActions.Count & 63) != 0)
            _finalWork[words - 1] = (1UL << (_planActions.Count & 63)) - 1;
        _sleepingPrograms = 0;
    }

    [IgnoreMember]
    private void RefreshFinalWork()
    {
        var version = (ActionEvaluationStages.Version, _actionEnableVersion, Raw.KeyEvaluationVersion, _blockRank, _maskVersion);
        _canSleep = _profileFrame == null && _layout == null && _injections.Count == 0 && _injectionCuts.Count == 0 && !IsTreePaused;
        if (_sleepingPrograms != 0 && (!_canSleep || version != _sleepVersion)) ResetFinalWork();
        _sleepVersion = version;
    }

    private void WakeFinalProgram(ActionProgram program)
    {
        int slot = program.PlanIndex;
        // A BeforeEvent callback can replace the plan after this event selected its recipients.
        if (slot >= _planActions.Count || !ReferenceEquals(_planActions[slot], program)) return;
        ref ulong word = ref _finalWork[slot >> 6];
        ulong bit = 1UL << (slot & 63);
        if ((word & bit) == 0)
        {
            word |= bit;
            _sleepingPrograms--;
        }
    }

    private void SleepFinalProgram(ActionProgram program, ActionState state, bool neutralChecked = false)
    {
        if (!_canSleep || !(program.CanSleep || program.SettledSuppressed) || program.Action.Stages.Shared || program.PlanIndex >= _planActions.Count ||
            !ReferenceEquals(_planActions[program.PlanIndex], program)) return;

        // Even an edit made without RefreshBindings can change which key the source actually reads.
        if (!neutralChecked)
            foreach (var binding in program.Bindings)
                if (!IsNeutralBinding(binding)) return;

        state.SettledClock = _settledClock;
        ref ulong word = ref _finalWork[program.PlanIndex >> 6];
        ulong bit = 1UL << (program.PlanIndex & 63);
        if ((word & bit) != 0)
        {
            word &= ~bit;
            _sleepingPrograms++;
        }
    }

    [IgnoreMember]
    private void ResolveFinalPrograms()
    {
        if (!_hasSleepablePrograms)
        {
            _canSleep = false;
            for (int i = 0; i < _planActions.Count; i++) ResolveFinal(_planActions[i]);
            return;
        }

        RefreshFinalWork();
        int slot = 0;
        while (slot < _planActions.Count)
        {
            int block = slot >> 6;
            ulong remaining = _finalWork[block] & (ulong.MaxValue << (slot & 63));
            if (remaining == 0)
            {
                slot = (block + 1) << 6;
                continue;
            }

            slot = (block << 6) + System.Numerics.BitOperations.TrailingZeroCount(remaining);
            var program = _planActions[slot++];
            ResolveFinal(program);

            // Custom code can edit settings, pause the tree or inject input during evaluation.
            // Keep the original traversal order when such a change wakes the remaining slots.
            if (_sleepingPrograms != 0 && (!program.CanSettle || program.Action.Stages.Shared))
                RefreshFinalWork();
        }
        _settledClock.Tick = _tick;
    }

    [IgnoreMember]
    private void UpdateIgnoredAll()
    {
        foreach (var entry in _ordered) UpdateIgnored(entry);
    }

    [IgnoreMember]
    private void AddTickAction(EnhancedInputAction action)
    {
        if (!_programs.ContainsKey(action)) AddExtraTickAction(action);
    }

    [IgnoreMember]
    private void AddExtraTickAction(EnhancedInputAction action)
    {
        if (_extraTickActionSet.Add(action)) _extraTickActions.Add(action);
    }

    private void UpdateIgnored(ContextEntry entry)
    {
        if (entry.Ignored.Count == 0) return;
        _keyScratch.Clear();
        foreach (var key in entry.Ignored)
            if (ReadRaw(key, null) == Vector4.Zero) _keyScratch.Add(key);
        if (_keyScratch.Count == 0) return;
        foreach (var key in _keyScratch) entry.Ignored.Remove(key);
        _maskVersion++;
    }

    // ------------------------------------------------------------------
    //  Dispatch
    // ------------------------------------------------------------------

    private static readonly ActionEvents[] EventOrder =
    {
        ActionEvents.Started, ActionEvents.Ongoing, ActionEvents.Triggered, ActionEvents.Completed, ActionEvents.Canceled,
    };

    /// <summary>Where an event of this action came from: binding, exact channel and device.</summary>
    private InputProvenance Provenance(ActionState state)
    {
        bool pass = state.PassBinding != null && !_finalStep && state.Action?.Evaluation == ActionEvaluation.PassThrough;
        var binding = pass ? state.PassBinding : state.SourceBinding;
        var context = pass ? state.PassContext : state.SourceContext;
        var keys = pass ? state.PassKeys : state.SourceKeys;
        SourceKey? source = keys != null && Raw.TryStrongestChannel(keys, out var exact) ? exact : null;
        return new InputProvenance(binding, context, source, DeviceOf(source), pass);
    }

    /// <summary>The device a channel belongs to, through the host (null without one or for an unknown channel).</summary>
    internal InputDeviceInfo DeviceOf(SourceKey? source)
        => source.HasValue && _host is { } system && IsInstanceValid(system) ? system.GetDeviceForChannel(source.Value) : null;

    // The host this runtime is a child of, kept as it is parented: frame publication resolves devices for every action,
    // and asking the engine for the parent each time is a call across to native code per action per publication.
    [IgnoreMember]
    private EnhancedInput _host;

    /// <inheritdoc/>
    public override void _Notification(int what)
    {
        if (what == NotificationParented) _host = GetParent() as EnhancedInput;
        else if (what == NotificationUnparented) _host = null;
        else if (what == NotificationPredelete)
        {
            DetachProfile();   // a profile outliving the runtime keeps no listener of it
            ReleaseSignalArgs();
        }
    }

    // Set once the runtime is being freed and its states' signal arguments are released (#169).
    [IgnoreMember]
    private bool _signalArgsReleased;

    /// <summary>
    /// Releases the cached signal argument of every action state, live and dormant, on the thread freeing the runtime,
    /// so none is left for the .NET finalizer (#169). The actions are the game's and stay as they are.
    /// </summary>
    [IgnoreMember]
    private void ReleaseSignalArgs()
    {
        _signalArgsReleased = true;
        foreach (var state in GetAllStates()) state.ReleaseSignalArg();
    }

    /// <summary>The strongest channel an action's input comes from now, for its provenance (null when none).</summary>
    internal SourceKey? SourceOf(ActionState state)
        => state.SourceKeys != null && Raw.TryStrongestChannel(state.SourceKeys, out var exact) ? exact : null;

    /// <summary>
    /// The user this runtime runs for, or null for a player. A user's events carry its handle, and its action signals
    /// and sequence events are raised on the handle, not on this node.
    /// </summary>
    internal UserState OwningUser;

    /// <summary>The player's clock, in seconds, at the step being evaluated.</summary>
    [IgnoreMember]
    private double StepClock => _frameStartSeconds + (_frameDelta > 0 ? _frameTime / _frameDelta * _frameSeconds : 0.0);

    /// <summary>
    /// Raises the events of the actions evaluated in this step, in evaluation order. Phase changes (started,
    /// triggered from ongoing or idle, completed, canceled…) are raised at once; steady events of a held
    /// action (triggered again, still ongoing) only at the end of the frame, at most once per frame, so an
    /// unrelated input never makes a held action fire twice in one frame.
    /// </summary>
    [IgnoreMember]
    private void Dispatch(bool final)
    {
        _dispatching = true;
        try
        {
            for (int i = 0; i < _stepResolved.Count; i++)
            {
                var state = _stepResolved[i];
                if (state.StepId != _step || state.StepEvents == ActionEvents.None) continue;
                var action = state.Action;
                if (state.FrameDispatchTick != _tick)
                {
                    state.FrameDispatchTick = _tick;
                    state.FrameDispatched = ActionEvents.None;
                }
                bool change = state.PreviousPhase != state.Phase || state.StepReactivated
                    || (state.StepEvents & (ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled)) != 0;
                var policy = action.Evaluation;

                // Pass-through: every input event on one of its bindings is reported on its own.
                if (policy == ActionEvaluation.PassThrough && !final && state.PassBinding != null && !change
                    && (state.Phase == TriggerPhase.Triggered || state.PassValue.IsNonZero))
                {
                    state.FrameDispatched |= ActionEvents.Triggered;
                    Raise(action, state, ActionEvents.Triggered);
                    continue;
                }

                foreach (var flag in EventOrder)
                {
                    if ((state.StepEvents & flag) == 0) continue;
                    if (!change)
                    {
                        // A steady event of a held action: at most once per frame, at the frame's end, and
                        // only as the action's policy allows.
                        if (!final || (state.FrameDispatched & flag) != 0) continue;
                        if (policy == ActionEvaluation.EventDriven) continue;
                        if (policy == ActionEvaluation.PassThrough && (state.FrameDispatched & ActionEvents.Triggered) != 0) continue;
                        if (policy == ActionEvaluation.OnChange && state.ValueContentEquals(state.LastDispatchedValue)) continue;
                    }
                    state.FrameDispatched |= flag;
                    if (flag == ActionEvents.Triggered && policy == ActionEvaluation.OnChange) state.LastDispatchedValue = state.Value;   // only OnChange compares it
                    Raise(action, state, flag);
                }
            }
        }
        finally
        {
            _stepResolved.Clear();
            _dispatching = false;
            PurgeInactiveSubscriptions();
        }
        FlushSequenceMarkers();   // after the step's events, so a marker's handlers see them
        StepObserver?.StepEvaluated(this, _tick, _profileStep, _frameTime);
    }

    /// <summary>
    /// Told about every evaluation step once its events (and sequence markers) are dispatched: trace recording and
    /// validation tools. Null when nothing watches, which costs one check per step.
    /// </summary>
    internal IStepObserver StepObserver;

    private void Raise(EnhancedInputAction action, ActionState state, ActionEvents flag)
    {
        if (CallbacksSuspended) return;
        var origin = Provenance(state);
        double timestamp = StepClock;
        var endReason = flag is ActionEvents.Completed or ActionEvents.Canceled ? (InputEndReason?)state.EndReason : null;
        state.Log(_tick, new ActionEventRecord(flag, timestamp, endReason, origin));
        if (_captureFrameChanges) MarkFrameChange(state);

        _subscriptions.TryGetValue(action, out var list);
        var args = list is { Count: > 0 } || ActionEventRaised != null
            ? new ActionEventArgs(OwningUser == null ? this : null, OwningUser?.View(), action, flag, state, origin, timestamp)
            : default;
        if (list != null)
        {
            int count = list.Count;
            for (int i = 0; i < count && i < list.Count; i++)
            {
                var subscription = list[i];
                if (CallbacksSuspended) return;
                if (!subscription.Active || (subscription.EventMask & flag) == 0) continue;
                try { subscription.Callback(args); }
                catch (Exception e) { GD.PushError($"[GodotEnhancedInput] {action} {flag} callback threw: {e}"); }
            }
        }

        if (ActionEventRaised != null && !CallbacksSuspended)
        {
            try { ActionEventRaised(args); }
            catch (Exception e) { GD.PushError($"[GodotEnhancedInput] ActionEventRaised handler threw: {e}"); }
        }

        var signal = ActionSignals.Of(flag) ?? SignalName.ActionCanceled;
        if (MomentOf(flag) is { } moment && ActionEventsOf(action) is { Count: > 0 }) QueueActionMoment(action, moment);
        if (!EmitActionSignals || CallbacksSuspended) return;
        // A user's signals are its handle's: the one a script connects to (skipped when no handle is held).
        InputUser view = null;
        if (OwningUser != null && (view = OwningUser.ExistingView) == null) return;
        if (!((GodotObject)view ?? this).HasConnections(signal)) return;
        if (_signalArgsReleased)
        {
            // The runtime is being freed while this step still emits (a callback closed its user): the cached
            // arguments are gone, so this emission makes its own and releases it before returning.
            var arg = Variant.From(action);
            try
            {
                if (view != null) ActionSignals.EmitBorrowed(view, flag, arg);
                else ActionSignals.EmitBorrowed(this, flag, arg);
            }
            finally { arg.Dispose(); }
            return;
        }
        // The action's variant is reused, so emitting does not allocate.
        if (!state.SignalArgReady)
        {
            state.SignalArg = Variant.From(action);
            state.SignalArgReady = true;
        }
        if (view != null) ActionSignals.EmitBorrowed(view, flag, state.SignalArg);
        else ActionSignals.EmitBorrowed(this, flag, state.SignalArg);
    }

    /// <summary>
    /// Emit the action signals (<c>ActionStarted</c>, <c>ActionTriggered</c>…) as well as the C# callbacks.
    /// Turn off when only <see cref="Bind"/> and <see cref="ActionEventRaised"/> are used, to save the
    /// cost of a Godot signal per event.
    /// </summary>
    [Export] public bool EmitActionSignals { get; set; } = true;

    [IgnoreMember]
    private void PurgeInactiveSubscriptions()
    {
        foreach (var list in _subscriptions.Values)
            list.RemoveAll(static s => !s.Active);
    }

    [IgnoreMember]
    private void EndTick()
    {
        Raw.EndTick();
        // This tick's injections are spent; those made while it ran (callbacks, fire-action events) are the next tick's.
        _retiredActions.Clear();
        foreach (var (action, injection) in _injections)
        {
            injection.EndTick();
            if (!injection.IsHeld && !injection.HasPeak) _retiredActions.Add(action);
        }
        foreach (var action in _retiredActions) _injections.Remove(action);
        _retiredActions.Clear();
        // Cut-offs made during the tick are for the next one, as what was injected during it is.
        _handleCuts.Clear();
        if (_injectionCutsNextTick.Count != 0)
        {
            foreach (var (action, reason) in _injectionCutsNextTick)
            {
                _injectionCuts[action] = reason;
                _handleCuts.Add(action);
            }
            _injectionCutsNextTick.Clear();
        }
    }
}

/// <summary>Watches a player's evaluation steps (see <see cref="InputPlayer.StepObserver"/>).</summary>
internal interface IStepObserver
{
    /// <summary>A step of tick <paramref name="tick"/> ended, <paramref name="secondsIntoTick"/> into it.</summary>
    void StepEvaluated(InputPlayer player, ulong tick, ProfiledStepKind kind, double secondsIntoTick);
}

/// <summary>
/// Gathers what triggers, modifiers, conditions and macros read: other actions, and raw inputs of their own (a macro's
/// steps). <see cref="Known"/> turns false at anything whose reads it cannot tell — code, or a type it does not know.
/// </summary>
internal sealed class ReadCollector
{
    private static readonly HashSet<System.Type> KnownConditions = new()
    {
        typeof(ActionHeldCondition), typeof(ActionStatusCondition), typeof(ActionTriggeredCondition), typeof(ActionEventCondition), typeof(ActionValueCondition),
        typeof(AllOfCondition), typeof(AnyOfCondition), typeof(NotCondition), typeof(OptionCondition), typeof(TimeCondition),
        typeof(RuleCondition),
    };

    private static readonly HashSet<System.Type> KnownSteps = new()
    {
        typeof(StartNode), typeof(EndNode), typeof(WaitNode), typeof(EventNode), typeof(PressNode), typeof(MotionNode),
        typeof(TriggerNode), typeof(ChordNode), typeof(ConditionNode), typeof(ModifierNode),
    };

    private readonly System.Func<string, EnhancedInputAction> _findAction;
    private readonly HashSet<Resource> _visiting = new();
    private readonly List<InputCondition> _children = new();

    /// <summary>A collector; <paramref name="findAction"/> finds the actions rules name (null: what rules read is not followed).</summary>
    public ReadCollector(System.Func<string, EnhancedInputAction> findAction) => _findAction = findAction;

    public readonly List<EnhancedInputAction> Actions = new();
    public readonly List<InputSource> Inputs = new();
    public bool Known { get; private set; } = true;

    public void Clear()
    {
        Actions.Clear();
        Inputs.Clear();
        _visiting.Clear();
        _depth = 0;
        Known = true;
    }

    // A disabled trigger is still scheduled (unlike a disabled modifier): Enabled can be switched at run time without
    // a new plan, and a trigger switched back on must already be evaluated at the steps it needs.
    // How deep the walk is in macros, branches and conditions: past ReentryGuard.MaxDepth, what they read is not known
    // (the action is evaluated at every step), rather than walking as deep as they nest.
    private int _depth;

    private bool Deeper()
    {
        if (_depth >= ReentryGuard.MaxDepth)
        {
            Known = false;
            return false;
        }
        _depth++;
        return true;
    }

    public void Trigger(InputTrigger trigger)
    {
        // A group's triggers can be edited after the plan is made (adding a chord to it), which no plan would notice:
        // its action is evaluated at every step instead, whatever the group reads now.
        if (trigger is TriggerGroup)
        {
            Known = false;
            return;
        }
        if (trigger == null || !trigger.ReadsActions()) return;
        var type = trigger.GetType();
        if (type == typeof(SequenceTrigger))
        {
            if (!Deeper()) return;
            try { Sequence(((SequenceTrigger)trigger).Sequence); }
            finally { _depth--; }
        }
        else if (type == typeof(ConditionTrigger)) Condition(((ConditionTrigger)trigger).Condition);

        else Known = false;   // a cooldown's own timing, or a trigger of the project's own
    }

    public void Modifier(InputModifier modifier)
    {
        if (modifier == null || !modifier.Enabled || !modifier.ReadsActions()) return;
        var type = modifier.GetType();
        if (type == typeof(CombineModifier)) Actions.Add(((CombineModifier)modifier).Action);
        else if (type == typeof(LatchModifier)) Actions.Add(((LatchModifier)modifier).Action);
        else if (type == typeof(GyroSpaceModifier)) Actions.Add(((GyroSpaceModifier)modifier).Gravity);
        else if (type == typeof(BranchModifier))
        {
            var branch = (BranchModifier)modifier;
            if (!_visiting.Add(branch)) return;   // inside itself: walked once
            if (branch.UsesAction) Actions.Add(branch.Action);
            if (branch.Mix == BranchMix.Switch && branch.Condition == BranchCondition.Condition) Condition(branch.When);
            if (!Deeper()) return;
            try
            {
                foreach (var chain in branch.Chains())
                    if (chain != null)
                        foreach (var inner in chain) Modifier(inner);
            }
            finally { _depth--; }
        }
        else Known = false;
    }

    public void Condition(InputCondition condition)
    {
        if (condition == null || !_visiting.Add(condition)) return;
        if (!condition.ReadsActions()) return;
        if (!KnownConditions.Contains(condition.GetType()))
        {
            Known = false;   // code (Predicate), or a condition of the project's own
            return;
        }
        if (condition is RuleCondition rule)
        {
            // A rule reads only the actions it names by literal strings (a name built at run time reads nothing).
            foreach (var name in rule.ActionNames)
                if (_findAction?.Invoke(name) is { } named) Actions.Add(named);
            return;
        }
        _children.Clear();
        condition.GatherConditions(_children);
        if (_children.Count == 0)
        {
            condition.GatherActions(Actions);
            return;
        }
        var children = _children.ToArray();
        if (!Deeper()) return;
        try
        {
            foreach (var child in children) Condition(child);
        }
        finally { _depth--; }
    }

    public void Sequence(InputSequence sequence)
    {
        if (sequence == null || !_visiting.Add(sequence)) return;
        Condition(sequence.CancelWhen);
        foreach (var node in sequence.Nodes)
        {
            if (node == null) continue;
            if (!KnownSteps.Contains(node.GetType()))
            {
                Known = false;   // a step of the project's own: what it reads is not known
                return;
            }
            Condition(node.Only);
            switch (node)
            {
                case PressNode press:
                    if (press.Source == StepSource.Action) Actions.Add(press.Action);
                    else if (press.Input != null) Inputs.Add(press.Input);
                    break;
                case MotionNode motion:
                    if (motion.Source == StepSource.Action) Actions.Add(motion.Action);
                    else if (motion.Input != null) Inputs.Add(motion.Input);
                    break;
                case TriggerNode step:
                    if (step.Source == StepSource.Action) Actions.Add(step.Action);
                    else if (step.Input != null) Inputs.Add(step.Input);
                    if (step.Triggers != null)
                        foreach (var trigger in step.Triggers) Trigger(trigger);
                    break;
                case ChordNode chord:
                    if (chord.Inputs != null) foreach (var input in chord.Inputs) if (input != null) Inputs.Add(input);
                    if (chord.Actions != null) foreach (var action in chord.Actions) Actions.Add(action);
                    break;
                case ConditionNode wait:
                    Condition(wait.Condition);
                    break;
                case ModifierNode wired:
                    Modifier(wired.Modifier);
                    break;
            }
        }
    }
}
