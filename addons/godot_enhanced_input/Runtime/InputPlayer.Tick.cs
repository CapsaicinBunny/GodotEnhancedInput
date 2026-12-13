using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;

namespace GodotEnhancedInput;

internal partial class InputPlayer
{
    /// <summary>True while the scene tree is paused (only when this player is inside a tree).</summary>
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
        ulong now = Raw.Clock();
        if (_lastFrameUsec == 0 || now < _lastFrameUsec) _lastFrameUsec = now;
        _tickStarts++;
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

            // Input events, one at a time.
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
                CommitPendingClaims();   // the event happens: what it starts using above is hidden below from now on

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

            // The frame: every action, with the frame's per-frame amounts.
            _frameTime = frameDelta;
            _step++;
            _profileStep = ProfiledStepKind.Frame;
            _finalStep = true;
            Raw.BeginFinalStep();
            UpdateIgnoredAll();
            if (_claimants.Count != 0 || _consumedBy.Count != 0) UpdateClaims(ClaimMoment.Frame);   // the frame's per-frame amounts, and changes no event shows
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
    public bool UseEventTimes { get; set; }

    /// <summary>The clock arrival times are taken from, in microseconds (Godot's monotonic clock by default; tests can set their own).</summary>
    public Func<ulong> Clock
    {
        get => Raw.Clock;
        set => Raw.Clock = value ?? Time.GetTicksUsec;
    }

    /// <summary>Most input events one tick evaluates one by one (more wait for the next tick).</summary>
    public const int MaxStepsPerTick = 128;

    /// <summary>The evaluation steps the last tick ran: one per input event evaluated, plus the frame itself.</summary>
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
        ClaimsAtEvent();
        for (int i = 0; i < _alwaysEvaluate.Count; i++) AddAffected(_alwaysEvaluate[i]);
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
    /// Forces the active bindings to be compiled again on the next tick. Needed only after editing a condition, a
    /// macro's steps or a trigger group's list in place; edits to actions, bindings, sources and built-in stages are
    /// noticed on their own, like adding or removing bindings and contexts, rebinding and control scheme changes.
    /// </summary>
    public void RefreshBindings()
    {
        _planDirty = true;
        InvalidatePrompts();
    }

    /// <summary>How many times the active bindings were compiled (for profiling and tests).</summary>
    public int PlanCompileCount { get; private set; }

    /// <summary>How many calls to <see cref="Tick"/> were ignored because they came from inside a tick.</summary>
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
        // A source is read live, but the channels it reads were compiled: recheck them after any source edit.
        if (_seenSourceVersion != InputSource.EditVersion)
        {
            _seenSourceVersion = InputSource.EditVersion;
            foreach (var compiled in _plan)
            {
                if (compiled.Source == null) continue;
                if (compiled.Source.Kind != compiled.SourceKind) return true;
                _keyScratch.Clear();
                compiled.Source.CollectKeys(_keyScratch);
                if (!CollectionsMarshal.AsSpan(_keyScratch).SequenceEqual(compiled.Keys)) return true;
            }
        }
        // Edits through an alias of a handed-out list cannot be counted, so the lists are compared, once a tick: such
        // an edit takes effect at the next tick (docs/ownership.md), and a check after every event step would cost
        // every event as much as the whole tick.
        if (_aliasesCheckedAt == _tickStarts) return false;
        _aliasesCheckedAt = _tickStarts;
        // A replaced or reordered binding keeps the count, so the list's hash is compared too (one native pass; the
        // Variant is kept from the compile, so hashing allocates nothing).
        foreach (var entry in _ordered)
            if (entry.Context.BindingList.Shared && entry.PlanHash != GD.Hash(entry.ItemsVariant)) return true;
        // Modifier and trigger lists handed out by their bindings: an edit through any alias shows only in a hash.
        // Each context keeps its bindings' lists in one Godot array, hashed in one native pass; lists a layout resolves
        // to instead are in the player's own array. A binding handing its lists out for the first time recompiles.
        if (_watchedListsVersion != ActionBinding.SharedListsVersion && !WatchNewlySharedLists()) return true;
        foreach (var entry in _ordered)
            if (entry.WatchedLists != null && GD.Hash(entry.WatchedLists.Value) != entry.WatchedHash) return true;
        if (_watchedCount != 0 && GD.Hash(_watchedListsVariant) != _watchedListsHash) return true;
        return false;
    }

    [IgnoreMember]
    private int _seenSourceVersion = -1;

    // Ticks started, and the one whose aliased lists were last compared (see PlanIsStale).
    [IgnoreMember]
    private long _tickStarts, _aliasesCheckedAt = -1;

    // A binding handed its lists out since the compile (rare: once in a binding's life): an edit through the new alias
    // may already have happened, so the lists are compared item by item once, then watched like the rest.
    [IgnoreMember]
    private bool WatchNewlySharedLists()
    {
        _watchedListsVersion = ActionBinding.SharedListsVersion;
        foreach (var compiled in _plan)
            if (compiled.Binding != null && compiled.Binding.ListsShared
                && (!SameItems(compiled.ModifierList, compiled.Modifiers) || !SameItems(compiled.TriggerList, compiled.Triggers))) return false;
        foreach (var entry in _ordered)
        {
            entry.WatchedLists = entry.Context.SharedListsOf(entry.PlanHash);
            entry.WatchedHash = entry.WatchedLists == null ? 0 : GD.Hash(entry.WatchedLists.Value);
        }
        _watchedLists.Clear();
        _watchedCount = 0;
        foreach (var compiled in _plan)
            if (compiled.Binding != null && compiled.Binding.ListsShared && !compiled.ListsWatchedByContext) WatchLists(compiled);
        SealWatchedLists();
        return true;
    }

    [IgnoreMember]
    private readonly Godot.Collections.Array _watchedLists = new();
    [IgnoreMember]
    private Variant _watchedListsVariant;
    [IgnoreMember]
    private int _watchedCount;
    [IgnoreMember]
    private int _watchedListsHash;

    private void WatchLists(CompiledBinding compiled)
    {
        _watchedLists.Add(compiled.ModifierList);
        _watchedLists.Add(compiled.TriggerList);
        _watchedCount += 2;
    }

    // The hash the watched lists have as compiled (they matched the plan when added).
    [IgnoreMember]
    private void SealWatchedLists()
    {
        if (_watchedCount != 0 && _watchedListsVariant.VariantType == Variant.Type.Nil) _watchedListsVariant = _watchedLists;
        _watchedListsHash = _watchedCount == 0 ? 0 : GD.Hash(_watchedListsVariant);
    }
    [IgnoreMember]
    private int _watchedListsVersion = -1;

    private static bool SameItems<[MustBeVariant] T>(Godot.Collections.Array<T> list, T[] compiled) where T : GodotObject
    {
        int count = list?.Count ?? 0;
        if (count != compiled.Length) return false;
        for (int i = 0; i < count; i++)
            if (!ReferenceEquals(list[i], compiled[i])) return false;
        return true;
    }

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
        _eventLoops.Clear();
        PlanCompileCount++;
        OrderEntries();
        _plan.Clear();
        _planActions.Clear();
        _plannedStateCount = 0;
        _hasSleepablePrograms = false;
        _sensorSources.Clear();
        _pollMouseRay = _pollTouchRay = false;
        _watchedLists.Clear();
        _watchedCount = 0;
        _watchedListsVersion = ActionBinding.SharedListsVersion;
        _seenSourceVersion = InputSource.EditVersion;
        _consumptionDirty = true;
        RecycleProgramLists(_actionsByKey);
        foreach (var program in _programs.Values) program.Bindings.Clear();

        foreach (var entry in _ordered)
        {
            var context = entry.Context;
            var bindings = context.BindingList.Items;
            entry.PlanVersion = context.Version;
            int count = bindings.Count;
            entry.PlanCount = count;
            entry.ItemsVariant = context.ItemsVariant;
            entry.PlanHash = context.BindingList.Shared ? GD.Hash(entry.ItemsVariant) : 0;
            entry.WatchedLists = context.SharedListsOf(entry.PlanHash);
            entry.WatchedHash = entry.WatchedLists == null ? 0 : GD.Hash(entry.WatchedLists.Value);
            var added = _layout?.AddedBindings(context);
            int slots = count + (added?.Count ?? 0);
            if (entry.Memories.Length < slots) Array.Resize(ref entry.Memories, slots);
            if (entry.CompiledSlots.Length < slots) Array.Resize(ref entry.CompiledSlots, slots);
            else Array.Clear(entry.CompiledSlots, slots, entry.CompiledSlots.Length - slots);

            for (int i = 0; i < count; i++)
            {
                var binding = bindings[i];
                binding?.BelongsTo(context);   // its shortcuts tell this context when they change it
                CompileBinding(entry, binding, i, ownListsWatched: true);
            }
            // Bindings the layout adds: their memories follow the context's own.
            for (int i = count; i < slots; i++) CompileBinding(entry, added[i - count], i, ownListsWatched: false);
        }

        SealWatchedLists();
        PairPointerTaps();
        CollectClaimants();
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

    // One binding into the plan, as the layout resolves it (skipped when disabled there or outside the mode's groups).
    private void CompileBinding(ContextEntry entry, ActionBinding binding, int index, bool ownListsWatched)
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
        compiled.SourceKind = source?.Kind ?? default;
        if (!CollectionsMarshal.AsSpan(_keyScratch).SequenceEqual(compiled.Keys)) compiled.Keys = _keyScratch.ToArray();
        compiled.Controllers = resolved.Controllers;
        compiled.Modifiers = Snapshot(resolved.ModifierList, compiled.Modifiers);
        compiled.Triggers = Snapshot(resolved.TriggerList, compiled.Triggers);
        compiled.ModifierList = resolved.ModifierList;
        compiled.TriggerList = resolved.TriggerList;
        // The context watches its bindings' own lists; a layout's lists in their place, or a binding the layout adds, the player does.
        compiled.ListsWatchedByContext = ownListsWatched && ReferenceEquals(compiled.ModifierList, binding.ModifierList) && ReferenceEquals(compiled.TriggerList, binding.TriggerList);
        if (binding.ListsShared && !compiled.ListsWatchedByContext) WatchLists(compiled);
        compiled.HasTriggers = HasTriggers(compiled.Triggers);
        compiled.PairedTapDistance = 0;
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
        if (memory == null || memory.Suppressed || !ReferenceEquals(memory.Binding, binding)) return;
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
            if (triggers[i] is TriggerGroup || (triggers[i] != null && triggers[i].ReadsOtherActions)) return true;
        return false;
    }

    // A disabled modifier never runs, so it reads nothing.
    private static bool ModifiersReadOtherActions(IList<InputModifier> modifiers)
    {
        if (modifiers == null) return false;
        for (int i = 0; i < modifiers.Count; i++)
            if (modifiers[i] != null && modifiers[i].Enabled && modifiers[i].ReadsOtherActions) return true;
        return false;
    }

    // 0: none, 1: a ray from the mouse, 2: a ray from a finger.
    [IgnoreMember]
    private static int PointerRayOf(EnhancedInputAction action, InputSource source)
    {
        if (source == null) return 0;
        var pointer = source.IsPointerPosition && action.ValueKind == ActionValueKind.Ray3D ? source
            : source.Kind == SourceKind.Composite && source.CompositeMode == CompositeMode.Ray && source.Parts.Count == 1 && source.Parts[0] != null && source.Parts[0].IsPointerPosition ? source.Parts[0]
            : null;
        if (pointer == null) return 0;
        return pointer.Kind == SourceKind.Touch ? 2 : 1;
    }

    [IgnoreMember]
    private static bool UsesSensors(InputSource source)
    {
        if (source.Kind is SourceKind.Motion or SourceKind.JoyTouchpad) return true;
        if (source.Kind != SourceKind.Composite || source.Parts == null || !InputSource.EnterParts()) return false;
        try
        {
            foreach (var part in source.Parts)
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
        RefreshConsumption();   // after the block: a blocked context claims nothing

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

    // Consuming bindings that can hide input from a context below theirs (not in the lowest context), in plan order:
    // the highest priority first, each with the channels it claims. Which of them claims what is decided at each
    // evaluation step: again only for those whose input (or the claims above them on it) changed (ComputeClaims).
    private readonly List<Claimant> _claimants = new();
    // Claimants by the physical channel (any device) of each channel they read: who an event, or a claim, can concern.
    private readonly Dictionary<SourceKey, List<int>> _claimantsByChannel = new();
    private readonly Stack<List<int>> _claimantLists = new();
    [IgnoreMember]
    private int _claimantsPhysicalKeys = -1;
    [IgnoreMember]
    private bool _anyFrameClaimant;
    private ulong[] _claimDirty = Array.Empty<ulong>();
    // The claims being worked out for the step about to be evaluated, the channels whose claim that changes, and scratch.
    private Dictionary<SourceKey, Claim> _pendingClaims = new();
    private readonly List<SourceKey> _claimChanges = new();
    private readonly List<int> _claimChangeRanks = new();   // per change: the highest-priority rank claiming it before or after
    private readonly List<SourceKey> _inUseScratch = new();
    [IgnoreMember]
    private bool _claimsPending;

    private sealed class Claimant
    {
        public CompiledBinding Binding;
        public List<SourceKey> Claimed = new();   // physical channels, as last put in place
        public List<SourceKey> Next = new();      // as worked out for the step about to be evaluated
        public bool HasNext;
        public bool Frame;   // reads input that can change without an event (per-frame amounts, polled or tracked input)
        public ClaimNode[] Shape;   // what it claims, compiled with the plan (InputSource.CompileInUse)
    }

    private readonly List<ClaimNode> _shapeScratch = new();

    // At the start of a tick (and after a mid-tick replan): the claims again when something they depend on besides the
    // input changed — the plan, an action's ConsumeInput, enabled actions, pause, blocking, the keyboard's physical keys.
    [IgnoreMember]
    private void RefreshConsumption()
    {
        if (!ClaimSettingsChanged()) return;
        // As the input is settled: a change still queued is claimed (or not) at its own event.
        long view = Raw.ObserveSettled();
        try { UpdateClaims(ClaimMoment.Settled); }
        finally { Raw.RestoreView(view); }
    }

    private (int Consumption, int PhysicalKeys, int Enabled, bool Paused, int BlockRank) _claimVersion;

    // Whether anything a claim depends on besides the input changed since the claims were last worked out in full.
    [IgnoreMember]
    private bool ClaimSettingsChanged()
    {
        var version = (EnhancedInputAction.ConsumptionVersion, Raw.PhysicalKeyVersion, _actionEnableVersion,
            _claimants.Count != 0 && IsTreePaused, _blockRank);
        if (!_consumptionDirty && version == _claimVersion) return false;
        _consumptionDirty = false;
        _claimVersion = version;
        return true;
    }

    [IgnoreMember]
    private void CollectClaimants()
    {
        int lowest = _ordered.Count - 1;
        var previous = _claimants.Count;
        int count = 0;
        _anyFrameClaimant = false;
        foreach (var binding in _plan)
        {
            if (binding.Entry.Rank >= lowest || binding.Source == null || binding.Source.Kind == SourceKind.None || binding.Keys.Length == 0) continue;
            Claimant claimant;
            if (count < _claimants.Count) claimant = _claimants[count];
            else _claimants.Add(claimant = new Claimant());
            count++;
            claimant.Binding = binding;
            claimant.Claimed.Clear();   // worked out afresh: the plan changed (_consumptionDirty)
            claimant.Next.Clear();
            claimant.HasNext = false;
            claimant.Frame = false;
            _shapeScratch.Clear();
            binding.Source.CompileInUse(_shapeScratch);
            claimant.Shape = _shapeScratch.ToArray();
            _shapeScratch.Clear();
            foreach (var key in binding.Keys)
                if (key.Kind is not (RawKind.PhysicalKey or RawKind.LogicalKey or RawKind.KeyLabel or RawKind.MouseButton or RawKind.JoyButton
                    or RawKind.JoyAxis or RawKind.TouchPressed or RawKind.TouchPosition or RawKind.TouchPressure or RawKind.TouchVelocity))
                    claimant.Frame = true;
            _anyFrameClaimant |= claimant.Frame;
        }
        if (count < previous) _claimants.RemoveRange(count, previous - count);
        int words = (count + 63) / 64;
        if (_claimDirty.Length < words) _claimDirty = new ulong[words];
        _claimantsPhysicalKeys = -1;   // indexed again when next needed
    }

    [IgnoreMember]
    private void IndexClaimants()
    {
        if (_claimantsPhysicalKeys == Raw.PhysicalKeyVersion) return;
        _claimantsPhysicalKeys = Raw.PhysicalKeyVersion;
        foreach (var list in _claimantsByChannel.Values)
        {
            list.Clear();
            _claimantLists.Push(list);
        }
        _claimantsByChannel.Clear();
        for (int i = 0; i < _claimants.Count; i++)
            foreach (var key in _claimants[i].Binding.Keys)
            {
                var channel = Raw.PhysicalOf(key).WithoutDevice();
                if (!_claimantsByChannel.TryGetValue(channel, out var list))
                    _claimantsByChannel[channel] = list = _claimantLists.TryPop(out var reuse) ? reuse : new List<int>(2);
                if (list.Count == 0 || list[^1] != i) list.Add(i);
            }
    }

    // A channel changed: the claimants reading it after <paramref name="after"/> work their claims out again. A finger
    // going down or up concerns every channel of that finger (they are in use while it is down).
    private void MarkClaimants(in SourceKey physical, int after)
    {
        var channel = physical.WithoutDevice();
        if (channel.Kind == RawKind.TouchPressed)
        {
            MarkClaimants(SourceKey.ForTouch(TouchChannel.Pressed), after, exact: true);
            MarkClaimants(SourceKey.ForTouch(TouchChannel.Position), after, exact: true);
            MarkClaimants(SourceKey.ForTouch(TouchChannel.Drag), after, exact: true);
            MarkClaimants(SourceKey.ForTouch(TouchChannel.Pressure), after, exact: true);
            MarkClaimants(SourceKey.ForTouch(TouchChannel.Velocity), after, exact: true);
            return;
        }
        MarkClaimants(channel, after, exact: true);
    }

    private void MarkClaimants(in SourceKey channel, int after, bool exact)
    {
        if (!_claimantsByChannel.TryGetValue(channel, out var list)) return;
        for (int i = 0; i < list.Count; i++)
            if (list[i] > after) _claimDirty[list[i] >> 6] |= 1UL << (list[i] & 63);
    }

    /// <summary>
    /// Works the claims out for the input as it is now and puts them in place; true when they changed. A consuming
    /// binding claims the channels it has in use (<see cref="InputSource.CompileInUse"/>) while its action runs (enabled,
    /// not paused) and its context is not blocked: those channels are hidden from every lower-priority context. Each
    /// binding reads through the claims made above it, so a channel goes to the highest-priority binding using it.
    /// </summary>
    [IgnoreMember]
    private bool UpdateClaims(ClaimMoment moment)
    {
        if (!ComputeClaims(moment)) return false;
        CommitClaims();
        return true;
    }

    // When claims are worked out: in full (settled), for an input event (the claimants it concerns), or at the frame's
    // final step (those reading input that changes without an event). It also tells a claim that took a held input from
    // one that began with its press.
    private enum ClaimMoment { Settled, Event, Frame }

    /// <summary>
    /// Works the claims out into <see cref="_pendingClaims"/>, each claimant's into its <c>Next</c>, with the channels
    /// whose claim changes in <see cref="_claimChanges"/>. True when anything is to be put in place.
    /// </summary>
    [IgnoreMember]
    private bool ComputeClaims(ClaimMoment moment)
    {
        _claimsPending = false;
        _claimChanges.Clear();
        _claimChangeRanks.Clear();
        var pending = _pendingClaims;
        pending.Clear();
        bool any = false;
        if (_claimants.Count != 0)
        {
            IndexClaimants();
            int words = (_claimants.Count + 63) / 64;
            bool full = moment == ClaimMoment.Settled || ClaimSettingsChanged();
            if (full) _claimDirty.AsSpan(0, words).Fill(ulong.MaxValue);
            else
            {
                _claimDirty.AsSpan(0, words).Clear();
                if (moment == ClaimMoment.Event)
                    for (int i = 0; i < _stepKeys.Count; i++) MarkClaimants(Raw.PhysicalOf(_stepKeys[i]), -1);
                else if (_anyFrameClaimant)
                    for (int i = 0; i < _claimants.Count; i++)
                        if (_claimants[i].Frame) _claimDirty[i >> 6] |= 1UL << (i & 63);
            }

            bool paused = IsTreePaused;
            var live = _consumedBy;
            var outerEntry = _readEntry;
            var outerControllers = _readControllers;
            var outerKeys = _readKeys;
            _consumedBy = pending;   // each claimant reads through what the ones above it claim
            try
            {
                for (int i = 0; i < _claimants.Count; i++)
                {
                    var claimant = _claimants[i];
                    var claimed = claimant.Claimed;
                    claimant.HasNext = false;
                    if ((_claimDirty[i >> 6] & (1UL << (i & 63))) != 0)
                    {
                        var next = claimant.Next;
                        next.Clear();
                        var binding = claimant.Binding;
                        var action = binding.Action;
                        if (action.ConsumeInput && binding.Entry.Rank <= _blockRank && !IsDisabled(action) && (!paused || action.TriggerWhenPaused))
                        {
                            BeginBindingRead(binding);
                            _inUseScratch.Clear();
                            if (ClaimShape.CollectInUse(claimant.Shape, this, _inUseScratch))
                                for (int k = 0; k < _inUseScratch.Count; k++) next.Add(Raw.PhysicalOf(_inUseScratch[k]));
                            _inUseScratch.Clear();
                        }
                        if (!CollectionsMarshal.AsSpan(next).SequenceEqual(CollectionsMarshal.AsSpan(claimed)))
                        {
                            claimant.HasNext = any = true;
                            // The claimants below reading what this one stops or starts claiming see it differently now.
                            for (int k = 0; k < claimed.Count; k++) MarkClaimants(claimed[k], i);
                            for (int k = 0; k < next.Count; k++) MarkClaimants(next[k], i);
                            claimed = next;
                        }
                    }
                    for (int k = 0; k < claimed.Count; k++)
                    {
                        var channel = claimed[k];
                        if (pending.ContainsKey(channel)) continue;
                        bool taken = live.TryGetValue(channel, out var was) ? was.Taken : !BeganNow(channel, moment);
                        pending.Add(channel, new Claim(claimant.Binding.Entry.Rank, taken));
                    }
                }
            }
            finally
            {
                _consumedBy = live;
                _readEntry = outerEntry;
                _readControllers = outerControllers;
                _readKeys = outerKeys;
            }
        }
        foreach (var (key, claim) in pending)
        {
            bool had = _consumedBy.TryGetValue(key, out var was);
            if (had && was.Rank == claim.Rank) continue;
            _claimChanges.Add(key);
            _claimChangeRanks.Add(had ? Math.Min(was.Rank, claim.Rank) : claim.Rank);
        }
        foreach (var (key, was) in _consumedBy)
        {
            if (pending.ContainsKey(key)) continue;
            _claimChanges.Add(key);
            _claimChangeRanks.Add(was.Rank);
        }
        return any || _claimChanges.Count != 0;
    }

    // Whether a channel's input began at this moment: pressed (or its finger put down) at this event; a per-frame amount
    // (motion, scrolling, a drag, a gesture) always. A claim that begins with its input takes it from nobody below.
    private bool BeganNow(in SourceKey channel, ClaimMoment moment)
    {
        if (channel.Kind is RawKind.MouseMotion or RawKind.MouseScreenMotion or RawKind.MouseWheel or RawKind.Gesture or RawKind.TouchDrag)
            return true;   // never held: each frame's amount is new
        if (moment != ClaimMoment.Event) return false;
        for (int i = 0; i < _stepKeys.Count; i++)
        {
            var changed = _stepKeys[i];
            if (channel.IsTouch && channel.Device >= 0 ? changed.Kind == RawKind.TouchPressed && changed.Device == channel.Device
                : Raw.PhysicalOf(changed) == channel) return true;
        }
        return false;
    }

    // Puts the claims worked out in place. The actions reading a channel whose claim changed are evaluated at the frame
    // again even when they had settled (an event evaluates them anyway: ClaimsAtEvent).
    [IgnoreMember]
    private void CommitClaims()
    {
        (_consumedBy, _pendingClaims) = (_pendingClaims, _consumedBy);
        _pendingClaims.Clear();
        for (int i = 0; i < _claimants.Count; i++)
        {
            var claimant = _claimants[i];
            if (!claimant.HasNext) continue;
            (claimant.Claimed, claimant.Next) = (claimant.Next, claimant.Claimed);
            claimant.HasNext = false;
        }
        if (_claimChanges.Count == 0) return;
        if (_sleepingPrograms != 0)
            foreach (var (key, programs) in _actionsByKey)
            {
                int rank = ClaimChangeRank(Raw.PhysicalOf(key));
                if (rank == int.MaxValue) continue;
                for (int i = 0; i < programs.Count; i++)
                    if (ReadsBelow(programs[i], rank)) WakeFinalProgram(programs[i]);
            }
        _claimChanges.Clear();
        _claimChangeRanks.Clear();
    }

    /// <summary>
    /// At an input event, before it is evaluated: the claims it brings. When they change, the actions reading a channel
    /// whose claim changes are evaluated at this event too, so the context below loses (or gets back) the input at the
    /// very event the binding above starts (or stops) using it: no step where both, or neither, have it. The claims are
    /// put in place once time has passed up to the event under the input as it was (<see cref="CommitPendingClaims"/>).
    /// </summary>
    [IgnoreMember]
    private void ClaimsAtEvent()
    {
        _claimsPending = false;
        if (_claimants.Count == 0 || !ComputeClaims(ClaimMoment.Event)) return;
        _claimsPending = true;
        if (_claimChanges.Count == 0) return;
        foreach (var (key, programs) in _actionsByKey)
        {
            int rank = ClaimChangeRank(Raw.PhysicalOf(key));
            if (rank == int.MaxValue) continue;
            for (int i = 0; i < programs.Count; i++)
                if (ReadsBelow(programs[i], rank)) AddAffected(programs[i]);
        }
    }

    // Whether an action has a binding in a context ranked below <paramref name="rank"/>: a claim made (or ended) there
    // hides nothing from the contexts at or above it. An action without bindings (a macro's steps) is always concerned.
    private static bool ReadsBelow(ActionProgram program, int rank)
    {
        var bindings = program.Bindings;
        if (bindings.Count == 0) return true;
        for (int i = 0; i < bindings.Count; i++)
            if (bindings[i].Entry.Rank > rank) return true;
        return false;
    }

    [IgnoreMember]
    private void CommitPendingClaims()
    {
        if (!_claimsPending) return;
        _claimsPending = false;
        CommitClaims();
    }

    // When the claim on a channel a binding reads (on any device: on one of them) changes: the highest-priority rank
    // that claimed it before or claims it now (the contexts below it see the change), or int.MaxValue.
    private int ClaimChangeRank(in SourceKey channel)
    {
        int rank = int.MaxValue;
        for (int i = 0; i < _claimChanges.Count; i++)
        {
            var changed = _claimChanges[i];
            if (changed == channel || (channel.Device == SourceKey.AnyDevice && changed.Device != SourceKey.AnyDevice && changed with { Device = SourceKey.AnyDevice } == channel))
                rank = Math.Min(rank, _claimChangeRanks[i]);
        }
        return rank;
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
                bool change = state.PreviousPhase != state.Phase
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
                catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.Callback, subscription.Callback, $"{flag} callback", e, this, action); }
            }
        }

        if (ActionEventRaised != null && !CallbacksSuspended)
        {
            try { ActionEventRaised(args); }
            catch (Exception e) { ExtensionFaults.Report(ExtensionSlot.Callback, ActionEventRaised, nameof(ActionEventRaised), e, this, action); }
        }

        var signal = ActionSignals.Of(flag) ?? SignalName.ActionCanceled;
        if (MomentOf(flag) is { } moment && ActionEventsOf(action) is { Count: > 0 }) QueueActionMoment(action, moment);
        if (!EmitActionSignals || CallbacksSuspended) return;
        // A user's signals are its handle's: the one a script connects to (skipped when no handle is held).
        GodotObject target = this;
        if (OwningUser != null)
        {
            if (OwningUser.ExistingView is not { } view) return;
            target = view;
        }
        if (!target.HasConnections(signal)) return;
        // The argument list and the action's variant are reused, so emitting does not allocate.
        if (!state.SignalArgReady)
        {
            state.SignalArg = Variant.From(action);
            state.SignalArgReady = true;
        }
        _signalArgs[0] = state.SignalArg;
        target.EmitSignal(signal, _signalArgs);
        _signalArgs[0] = default;
    }

    private readonly Variant[] _signalArgs = new Variant[1];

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
        Known = true;
    }

    // A disabled trigger is still scheduled (unlike a disabled modifier): Enabled can be switched at run time without
    // a new plan, and a trigger switched back on must already be evaluated at the steps it needs.
    public void Trigger(InputTrigger trigger)
    {
        // A group's triggers can be edited after the plan is made (adding a chord to it), which no plan would notice:
        // its action is evaluated at every step instead, whatever the group reads now.
        if (trigger is TriggerGroup)
        {
            Known = false;
            return;
        }
        if (trigger == null || !trigger.ReadsOtherActions) return;
        var type = trigger.GetType();
        if (type == typeof(SequenceTrigger)) Sequence(((SequenceTrigger)trigger).Sequence);
        else if (type == typeof(ConditionTrigger)) Condition(((ConditionTrigger)trigger).Condition);

        else Known = false;   // a cooldown's own timing, or a trigger of the project's own
    }

    public void Modifier(InputModifier modifier)
    {
        if (modifier == null || !modifier.Enabled || !modifier.ReadsOtherActions) return;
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
            foreach (var chain in branch.Chains())
                if (chain != null)
                    foreach (var inner in chain) Modifier(inner);
        }
        else Known = false;
    }

    public void Condition(InputCondition condition)
    {
        if (condition == null || !_visiting.Add(condition)) return;
        if (!condition.ReadsOtherActions) return;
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
        condition.CollectConditions(_children);
        if (_children.Count == 0)
        {
            condition.CollectActions(Actions);
            return;
        }
        var children = _children.ToArray();
        foreach (var child in children) Condition(child);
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
