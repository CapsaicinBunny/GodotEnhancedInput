using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>The update loops game code reads input in.</summary>
public enum InputLoop
{
    /// <summary><c>_PhysicsProcess</c>: fixed steps, zero, one or several per rendered frame.</summary>
    Physics,
    /// <summary><c>_Process</c>: once per rendered frame.</summary>
    Process,
}

/// <summary>
/// One update loop's view of a user's input (api-proposal.md §2.5): <see cref="InputUser.Process"/> and
/// <see cref="InputUser.Physics"/>. A reusable live view of the <b>latest publication</b> of its loop: holding it does
/// not freeze it. It shows what happened between two publications: edges and events that happened at least once
/// (<see cref="WasPressed"/> and the others), their counts and order (<see cref="GetState"/>), and the values as they
/// were at the publication (<see cref="Read"/>). The host publishes <c>Process</c> once per rendered frame, after it
/// ticks, and <c>Physics</c> at the start of every physics step, so a short press in a frame without a physics step is
/// seen by the next one (never lost), and a press is seen by one physics step only (never doubled). With manual
/// ticking the game publishes (<see cref="EnhancedInput.PublishFrames"/>). <see cref="Epoch"/> counts publications.
/// </summary>
[GlobalClass]
public sealed partial class InputFrame : RefCounted, IScriptActionReader
{
    private readonly FrameData _data;
    private readonly InputPlayer _runtime;
    private readonly UserState _owner;

    /// <summary>For Godot only: a frame made this way belongs to nothing and reads as empty.</summary>
    public InputFrame() => _data = new FrameData(InputLoop.Process);

    internal InputFrame(FrameData data, InputPlayer runtime, UserState owner)
    {
        _data = data;
        _runtime = runtime;
        _owner = owner;
    }

    internal FrameData Data => _data;

    private FrameData Live => IsInstanceValid(this)
        ? _data
        : throw new ObjectDisposedException(nameof(InputFrame), "This frame handle was disposed: get it again from its user (Process, Physics).");

    // A closed user's frame reads as empty: its last publication is not an answer about the user any more. While it is
    // closing it reads as before, like the user's other reads (api-proposal.md §2.3 rule 2).
    private bool Reads => _owner == null || _owner.Lifecycle != UserLifecycle.Closed;

    /// <summary>The user this frame reads (null only for an internal runtime's frame).</summary>
    public InputUser User => Live != null && _owner != null ? _owner.View() : null;

    internal InputPlayer Player => Live != null && _owner == null ? _runtime : null;

    /// <summary>The loop this frame is for.</summary>
    public InputLoop Loop => Live.Loop;

    /// <summary>How many publications there have been (0: none yet, and the frame is empty).</summary>
    public ulong Epoch => Live.Epoch;

    private FrameData.Entry Entry(EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var data = Live;
        return Reads ? data.Find(action) : null;
    }

    private ActionEvents Events(EnhancedInputAction action) => Entry(action)?.Events ?? ActionEvents.None;

    private InputEdges Edges(EnhancedInputAction action) => Entry(action)?.Edges ?? InputEdges.None;

    /// <summary>The action's input went down at least once since the previous publication, whatever its triggers do.</summary>
    public bool WasPressed(EnhancedInputAction action) => (Edges(action) & InputEdges.Pressed) != 0;

    /// <summary>The action's input was let go at least once since the previous publication (taken away is not let go).</summary>
    public bool WasReleased(EnhancedInputAction action) => (Edges(action) & InputEdges.Released) != 0;

    /// <summary>The action started at least once since the previous publication.</summary>
    public bool WasStarted(EnhancedInputAction action) => (Events(action) & ActionEvents.Started) != 0;

    /// <summary>The action fired at least once since the previous publication.</summary>
    public bool WasTriggered(EnhancedInputAction action) => (Events(action) & ActionEvents.Triggered) != 0;

    /// <summary>The action completed at least once since the previous publication.</summary>
    public bool WasCompleted(EnhancedInputAction action) => (Events(action) & ActionEvents.Completed) != 0;

    /// <summary>The action was canceled or cut off at least once since the previous publication.</summary>
    public bool WasCanceled(EnhancedInputAction action) => (Events(action) & ActionEvents.Canceled) != 0;

    /// <summary>The action was triggered at the publication.</summary>
    public bool IsTriggered(EnhancedInputAction action) => GetPhase(action) == TriggerPhase.Triggered;

    /// <summary>The action's input was down at the publication.</summary>
    public bool IsInputDown(EnhancedInputAction action) => Facts(action).IsInputDown;

    /// <summary>The action's phase at the publication.</summary>
    public TriggerPhase GetPhase(EnhancedInputAction action) => Facts(action).Phase;

    /// <summary>The action's value at the publication (the zero value of its kind when there is none).</summary>
    public ActionValue Read(EnhancedInputAction action) => Facts(action).Value;

    /// <summary>The action's value at the publication, converted (api-proposal.md §2.4; see <see cref="InputUser.Read{T}"/>).</summary>
    public T Read<T>(EnhancedInputAction action) => FactReads.Read<T>(action, Facts(action));

    /// <summary>Like <see cref="Read{T}"/>, but false instead of an exception, and false when there is no usable value.</summary>
    public bool TryRead<T>(EnhancedInputAction action, out T value)
        => ValueReads.TryConvert(action, Facts(action), out value);

    /// <summary>Like <see cref="TryRead{T}(EnhancedInputAction, out T)"/>, also saying why there is no usable value (see <see cref="ReadStatus"/>).</summary>
    public bool TryRead<T>(EnhancedInputAction action, out T value, out ReadStatus status)
        => ValueReads.TryConvertWithStatus(action, Facts(action), out value, out status);

    private ActionFacts Facts(EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var data = Live;
        return Reads ? data.FactsOf(action) : ActionFacts.None(action);
    }

    /// <summary>
    /// An immutable copy of the action's state at the publication, with the counts (presses, releases, starts…) and the
    /// ordered event log since the previous publication. Three taps in one frame read as three presses.
    /// </summary>
    public ActionSnapshot GetState(EnhancedInputAction action)
    {
        var entry = Entry(action);
        // Every field, provenance included, is as it was at the publication.
        var facts = Facts(action);
        if (entry == null) return new ActionSnapshot(action, facts, ActionEvents.None, InputEdges.None, 0, 0, null, facts.Provenance);
        return new ActionSnapshot(action, facts, entry.Events, entry.Edges, entry.Presses, entry.Releases, entry.Log, facts.Provenance,
            entry.Counts);
    }

    /// <summary>
    /// An immutable copy of this loop's latest publication (<see cref="InputFrameCapture.IsPublication"/>): the
    /// <see cref="GetState"/> of every action the user held a state for at the publication (before the first one: when
    /// the frame was made), as this frame reads it, with the publication's tick, input time and <see cref="Epoch"/>.
    /// An action the publication did not hold is left out, and this frame reads it as having no state. The frame itself is a live view that the next publication changes; the capture does not
    /// change. <see cref="InputUser.CaptureFrame"/> captures the latest tick instead, which a loop may not have
    /// published yet. Opt-in and allocating; a closed user's capture is empty.
    /// </summary>
    public InputFrameCapture Capture()
    {
        var data = Live;
        if (!Reads) return new InputFrameCapture(_owner, 0, 0, 0, null, true, data.Loop, data.Epoch);
        // The actions the publication held, not the runtime's now: a tick since (a context pushed or removed, an
        // action retired) changes neither the list nor a value until this loop publishes again.
        var members = data.Members(_runtime);
        var actions = new List<ActionSnapshot>(members.Count);
        foreach (var action in members) actions.Add(GetState(action));
        double time = double.IsNegativeInfinity(data.InputTime) ? 0 : data.InputTime;
        return new InputFrameCapture(_owner, data.Tick, time, data.Delta, actions, true, data.Loop, data.Epoch);
    }

    // ------------------------------------------------------------------
    //  Input buffering, as of the publication
    // ------------------------------------------------------------------

    /// <summary>
    /// Input buffering as this frame saw it: whether the action became triggered within <paramref name="seconds"/> of
    /// input time before the publication (or was triggered at it), and that activation has not been consumed. The
    /// consumption is the user's, shared with <see cref="InputUser.TryConsumeBufferedTrigger"/> and the other loop's frame.
    /// </summary>
    public bool HasBufferedTrigger(EnhancedInputAction action, double seconds) => Buffered(action, seconds, out _, out _);

    /// <summary>
    /// Input buffering, once per activation, as this frame saw it: true when <see cref="HasBufferedTrigger"/>, and that
    /// activation is then used up for the user (both loops and <see cref="InputUser.TryConsumeBufferedTrigger"/>). Only what the
    /// frame published is used up: an activation that came after the publication is still there for the next one, so a
    /// physics step never takes a press its frame has not shown yet. False for a closed or closing user.
    /// </summary>
    public bool TryConsumeBufferedTrigger(EnhancedInputAction action, double withinSeconds = 0.0)
    {
        if (!Buffered(action, withinSeconds, out var state, out ulong activation) || _owner is { IsOpen: false }) return false;
        if (state.ConsumedActivation < activation) state.ConsumedActivation = activation;
        return true;
    }

    // The published activation of the action that buffering may use, and the live state that keeps its consumption.
    private bool Buffered(EnhancedInputAction action, double seconds, out ActionState state, out ulong activation)
    {
        state = null;
        var facts = Facts(action);
        activation = facts.ActivationCount;
        if (activation == 0 || !IsInstanceValid(_runtime) || !_runtime.TryPeekState(action, out state)) return false;
        // Consumed up to it or past it (a newer activation used live, or a cut-off forgot it): not again.
        if (state.ConsumedActivation >= activation) return false;
        return facts.Phase == TriggerPhase.Triggered
               || Live.InputTime - facts.LastTriggeredTime <= Math.Max(0.0, seconds) + 1e-9;
    }

    // ------------------------------------------------------------------
    //  GDScript (api-proposal.md §5): the user's readers, for this frame. An action is the resource, its id or its name.
    // ------------------------------------------------------------------

    EnhancedInputAction IScriptActionReader.ScriptAction(Variant action, string method)
        => ScriptReads.Action(action, key => _owner != null ? _owner.View().FindAction(key) : IsInstanceValid(_runtime) ? _runtime.FindAction(key) : null, method);

    ActionFacts IScriptActionReader.ScriptFacts(EnhancedInputAction action) => Facts(action);

    /// <summary>GDScript: the action was triggered at the publication.</summary>
    public bool is_triggered(Variant action) => ScriptActionReads.IsTriggered(this, action);

    /// <summary>GDScript: the action's input was down at the publication.</summary>
    public bool is_input_down(Variant action) => ScriptActionReads.IsInputDown(this, action);

    /// <summary>GDScript: the input went down since the previous publication.</summary>
    public bool was_pressed(Variant action) => ScriptActionReads.WasPressed(this, action);

    /// <summary>GDScript: the input was let go since the previous publication.</summary>
    public bool was_released(Variant action) => ScriptActionReads.WasReleased(this, action);

    /// <summary>GDScript: the action started since the previous publication.</summary>
    public bool was_started(Variant action) => ScriptActionReads.WasStarted(this, action);

    /// <summary>GDScript: the action triggered since the previous publication.</summary>
    public bool was_triggered(Variant action) => ScriptActionReads.WasTriggered(this, action);

    /// <summary>GDScript: the action completed since the previous publication.</summary>
    public bool was_completed(Variant action) => ScriptActionReads.WasCompleted(this, action);

    /// <summary>GDScript: the action was canceled or cut off since the previous publication.</summary>
    public bool was_canceled(Variant action) => ScriptActionReads.WasCanceled(this, action);

    /// <summary>GDScript: input buffering as of the publication (<see cref="HasBufferedTrigger"/>).</summary>
    public bool has_buffered_trigger(Variant action, double seconds) => ScriptActionReads.HasBufferedTrigger(this, action, seconds);

    /// <summary>GDScript: input buffering, once per activation, as of the publication (<see cref="TryConsumeBufferedTrigger"/>).</summary>
    public bool try_consume_buffered_trigger(Variant action, double within_seconds) => ScriptActionReads.TryConsumeBufferedTrigger(this, action, within_seconds);

    /// <summary>GDScript: the action's phase at the publication (0 idle, 1 ongoing, 2 triggered).</summary>
    public int get_phase(Variant action) => ScriptActionReads.Phase(this, action);

    /// <summary>GDScript: the action's state at the publication, with the frame's counts and event log, as a Dictionary.</summary>
    public Godot.Collections.Dictionary get_state(Variant action) => ScriptActionReads.State(this, action);

    /// <summary>GDScript: an immutable copy of this loop's latest publication (<see cref="Capture"/>).</summary>
    public InputFrameCapture capture() => Capture();

    /// <summary>GDScript: <c>Read&lt;bool&gt;</c> at the publication.</summary>
    public bool get_bool(Variant action) => ScriptActionReads.Get<bool>(this, action);

    /// <summary>GDScript: <c>Read&lt;float&gt;</c> at the publication.</summary>
    public float get_float(Variant action) => ScriptActionReads.Get<float>(this, action);

    /// <summary>GDScript: <c>Read&lt;int&gt;</c> at the publication.</summary>
    public int get_int(Variant action) => ScriptActionReads.Get<int>(this, action);

    /// <summary>GDScript: <c>Read&lt;string&gt;</c> at the publication.</summary>
    public string get_option_id(Variant action) => ScriptActionReads.Get(this, action, string.Empty);

    /// <summary>GDScript: <c>Read&lt;Vector2&gt;</c> at the publication (named like get_vector3 and get_vector4).</summary>
    public Vector2 get_vector2(Variant action) => ScriptActionReads.Get<Vector2>(this, action);

    /// <summary>GDScript: <c>Read&lt;Vector3&gt;</c> at the publication.</summary>
    public Vector3 get_vector3(Variant action) => ScriptActionReads.Get<Vector3>(this, action);

    /// <summary>GDScript: <c>Read&lt;Vector4&gt;</c> at the publication.</summary>
    public Vector4 get_vector4(Variant action) => ScriptActionReads.Get<Vector4>(this, action);

    /// <summary>GDScript: <c>Read&lt;Quaternion&gt;</c> at the publication.</summary>
    public Quaternion get_rotation(Variant action) => ScriptActionReads.Get(this, action, Quaternion.Identity);

    /// <summary>GDScript: a Pose3D action at the publication, as a Dictionary.</summary>
    public Godot.Collections.Dictionary get_pose(Variant action) => ScriptActionReads.Structured(this, action, ActionValueKind.Pose3D, v => ScriptValues.PoseData(v));

    /// <summary>GDScript: a Pose2D action at the publication, as a Dictionary.</summary>
    public Godot.Collections.Dictionary get_pose2d(Variant action) => ScriptActionReads.Structured(this, action, ActionValueKind.Pose2D, v => ScriptValues.Pose2DData(v));

    /// <summary>GDScript: a Ray3D action at the publication, as a Dictionary.</summary>
    public Godot.Collections.Dictionary get_ray(Variant action) => ScriptActionReads.Structured(this, action, ActionValueKind.Ray3D, v => ScriptValues.RayData(v));

    /// <summary>GDScript: a TouchContact action at the publication, as a Dictionary.</summary>
    public Godot.Collections.Dictionary get_touch(Variant action) => ScriptActionReads.Structured(this, action, ActionValueKind.TouchContact, v => ScriptValues.TouchData(v));

    /// <summary>GDScript: a PenSample action at the publication, as a Dictionary.</summary>
    public Godot.Collections.Dictionary get_pen(Variant action) => ScriptActionReads.Structured(this, action, ActionValueKind.PenSample, v => ScriptValues.PenData(v));

    /// <summary>GDScript: a Skeleton action at the publication, as a Dictionary.</summary>
    public Godot.Collections.Dictionary get_skeleton(Variant action) => ScriptActionReads.Structured(this, action, ActionValueKind.Skeleton, v => ScriptValues.SkeletonData(v));

    /// <summary>GDScript: a Custom action at the publication, as a Dictionary.</summary>
    public Godot.Collections.Dictionary get_custom(Variant action) => ScriptActionReads.Structured(this, action, ActionValueKind.Custom, v => ScriptValues.CustomData(v));

    /// <summary>GDScript: <c>Read&lt;InputSample&gt;</c> at the publication.</summary>
    public Godot.Collections.Dictionary get_sample(Variant action) => ScriptActionReads.Sample(this, action);

    /// <summary>GDScript: whether there was a usable value of the action's kind at the publication.</summary>
    public bool has_value(Variant action) => ScriptActionReads.HasValue(this, action);

    /// <summary>
    /// GDScript: why there was or was not a usable value of the action's kind at the publication (<c>TryRead</c>'s
    /// <see cref="ReadStatus"/> as an int, as <see cref="InputUser.get_read_status"/>).
    /// </summary>
    public int get_read_status(Variant action) => ScriptActionReads.ReadStatus(this, action);

    /// <summary>GDScript: the whole value at the publication, as a Dictionary.</summary>
    public Godot.Collections.Dictionary read(Variant action) => ScriptActionReads.Value(this, action);

    /// <summary>GDScript: the user this frame reads (null for a player's frame).</summary>
    public InputUser get_user() => User;

    /// <summary>GDScript: the loop (0 physics, 1 process).</summary>
    public int get_loop() => (int)Loop;

    /// <summary>GDScript: how many publications there have been.</summary>
    public long get_epoch() => (long)Epoch;

    public override string ToString() => $"{_data.Loop} frame {_data.Epoch}";
}

/// <summary>
/// The data of one loop's frame, kept apart from its <see cref="InputFrame"/> wrapper (a disposed wrapper is replaced
/// by a fresh one over the same data). Entries are pooled, so publishing in steady state allocates nothing.
/// </summary>
internal sealed class FrameData
{
    internal sealed class Entry
    {
        public ActionEvents Events;
        public InputEdges Edges;
        public int Presses, Releases;
        public EventCounts Counts;   // exact, whatever the log keeps
        public readonly EventRing Log = new(MaxPendingEvents);

        public void Clear()
        {
            Events = ActionEvents.None;
            Edges = InputEdges.None;
            Presses = Releases = 0;
            Counts = default;
            Log.Clear();
        }

        public void Add(in ActionEventRecord record)
        {
            Counts.Add(record.Event);
            if (Log.Add(record)) Counts.Dropped++;
        }
    }

    private Dictionary<EnhancedInputAction, Entry> _pending = new(), _published = new();
    private readonly Stack<Entry> _pool = new();
    private readonly Dictionary<EnhancedInputAction, PublishedFacts> _facts = new();
    private readonly HashSet<EnhancedInputAction> _retireAtPublish = new();

    internal sealed class PublishedFacts
    {
        private ActionStateFacts _status;
        private InputProvenance _provenance;
        private StructuredValue _structured;

        private sealed class StructuredValue
        {
            public ActionValue Value;
        }

        public ActionFacts Facts => new(_status, _structured is { } sample ? sample.Value : new ActionValue(_status.Kind, _status.NumericValue), _provenance);

        public void Capture(ActionState state, SourceKey? source, InputDeviceInfo device)
        {
            _status = state.FrameFacts;
            _provenance = new InputProvenance(state.SourceBinding, state.SourceContext, source, device, false);
            if (state.HasStructuredValue)
            {
                (_structured ??= new StructuredValue()).Value = state.Value;
                return;
            }
            _structured = null;
        }

        public void Clear()
        {
            _provenance = default;
            _status = default;
            _structured = null;
            Registered = false;
            CapturedSettled = false;
        }

        public bool Registered;
        public bool CapturedSettled;
        public ulong Step;
    }

    // Updated in place when the action retires again (a context switched every tick retires the same actions each time).
    private sealed class RetiredFacts
    {
        public ActionState State;
        public ActionFacts Facts;
    }

    public FrameData(InputLoop loop) => Loop = loop;

    public InputLoop Loop { get; }

    public ulong Epoch { get; private set; }

    /// <summary>The player's tick count at the publication.</summary>
    public ulong Tick { get; set; }

    /// <summary>The player's latest tick delta at the publication.</summary>
    public double Delta { get; set; }

    /// <summary>The player's input time at the publication (input buffering measures windows from it).</summary>
    public double InputTime { get; set; } = double.NegativeInfinity;

    // The facts of actions whose state the runtime retired (#27), taken once when they retired: a retired state is idle
    // and is never evaluated, so its facts stay as they were until it is brought back, and then a publication captures
    // it again (and shadows this). Kept weakly, as the runtime keeps the retired state.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<EnhancedInputAction, RetiredFacts> _retired = new();

    public Entry Find(EnhancedInputAction action) => _published.GetValueOrDefault(action);

    /// <summary>
    /// The action's facts at the publication: captured if it was live then, else as it was when it retired (a
    /// publication may hold its last events without facts, collected before it retired).
    /// </summary>
    public ActionFacts FactsOf(EnhancedInputAction action)
    {
        if (_facts.TryGetValue(action, out var facts)) return facts.Facts;
        // An action that retired before the publication held it (made and retired since) has no state in it yet.
        return _retired.TryGetValue(action, out var retired) && IsMember(retired.State) ? retired.Facts : ActionFacts.None(action);
    }

    // ------------------------------------------------------------------
    //  Membership: the actions the runtime held a state for at the publication (active and retired), in its order
    // ------------------------------------------------------------------

    // Each state the publication held carries its stamp and its place in the runtime's order then; nothing else is kept,
    // so a publication keeps no action alive and recording allocates nothing. A state only moves between live and
    // dormant or is collected with its action, so the states with the current stamp are the publication's that remain.
    private int _memberCount, _memberVersion = -1;
    private ulong _memberStamp;

    private bool IsMember(ActionState state)
        => (Loop == InputLoop.Physics ? state.PhysicsMemberStamp : state.ProcessMemberStamp) == _memberStamp;

    /// <summary>Records the runtime's states as this publication's (or, before the first, the frame's start's).</summary>
    public void RecordMembers(InputPlayer runtime)
    {
        if (runtime.StateSetVersion == _memberVersion) return;
        _memberVersion = runtime.StateSetVersion;
        _memberStamp++;
        int count = 0;
        foreach (var state in runtime.ActiveStates) RecordMember(state, ref count);
        for (int i = 0; i < runtime.DormantStateCount; i++)
            if (runtime.DormantStateAt(i) is { } dormant) RecordMember(dormant, ref count);
        _memberCount = count;
    }

    private void RecordMember(ActionState state, ref int count)
    {
        if (Loop == InputLoop.Physics)
        {
            state.PhysicsMemberStamp = _memberStamp;
            state.PhysicsMemberIndex = count;
        }
        else
        {
            state.ProcessMemberStamp = _memberStamp;
            state.ProcessMemberIndex = count;
        }
        count++;
    }

    /// <summary>The actions the publication held that are still alive, in the runtime's order at the publication (allocates).</summary>
    public List<EnhancedInputAction> Members(InputPlayer runtime)
    {
        var held = new List<ActionState>(_memberCount);
        if (runtime != null && GodotObject.IsInstanceValid(runtime))
        {
            foreach (var state in runtime.ActiveStates) if (IsMember(state)) held.Add(state);
            for (int i = 0; i < runtime.DormantStateCount; i++)
                if (runtime.DormantStateAt(i) is { } dormant && IsMember(dormant)) held.Add(dormant);
        }
        bool physics = Loop == InputLoop.Physics;
        held.Sort((a, b) => physics ? a.PhysicsMemberIndex.CompareTo(b.PhysicsMemberIndex) : a.ProcessMemberIndex.CompareTo(b.ProcessMemberIndex));
        var actions = new List<EnhancedInputAction>(held.Count);
        foreach (var state in held) actions.Add(state.Action);
        return actions;
    }

    /// <summary>Keeps the facts of an action whose state was retired, for every publication until it is captured again.</summary>
    public void Retire(ActionState state, in ActionFacts facts)
    {
        var action = state.Action;
        if (!_retired.TryGetValue(action, out var retired)) _retired.Add(action, retired = new RetiredFacts());
        retired.State = state;
        retired.Facts = facts;
        if (_facts.ContainsKey(action)) _retireAtPublish.Add(action);
    }

    private Entry Rent(Dictionary<EnhancedInputAction, Entry> into, EnhancedInputAction action)
    {
        if (into.TryGetValue(action, out var entry)) return entry;
        entry = _pool.Count > 0 ? _pool.Pop() : new Entry();
        into[action] = entry;
        return entry;
    }

    /// <summary>Adds an action's latest tick (its edges, counts and dispatched events) to what the next publication shows.</summary>
    public void Collect(EnhancedInputAction action, ActionState state, ulong tick)
    {
        bool evaluated = state.LastTick == tick && (state.Events != ActionEvents.None || state.InputEdges != InputEdges.None);
        bool logged = state.LogTick == tick && state.TickLog is { Count: > 0 };
        if (!evaluated && !logged) return;
        var entry = Rent(_pending, action);
        if (evaluated)
        {
            entry.Events |= state.Events;
            entry.Edges |= state.InputEdges;
            entry.Presses += state.TickPresses;
            entry.Releases += state.TickReleases;
        }
        if (logged)
        {
            // Frames no one publishes (a host out of the tree, ticked by hand) keep only the latest events (bounded);
            // the counts stay exact.
            var log = state.TickLog;
            for (int i = 0; i < log.Count; i++) entry.Add(log[i]);
        }
    }

    /// <summary>
    /// The most events of one action a publication holds: the latest, when more came since the last one. Past it, the
    /// oldest are dropped (<see cref="ActionSnapshot.DroppedEventCount"/>); every count stays exact.
    /// </summary>
    internal const int MaxPendingEvents = 256;

    /// <summary>A view made after a tick starts with that tick, so its first read is not empty (players only).</summary>
    public void Seed(EnhancedInputAction action, ActionState state, ulong tick, InputPlayer runtime)
    {
        Collect(action, state, tick);
        if (_pending.Remove(action, out var entry))
        {
            var source = runtime.SourceOf(state);
            FactsSlot(state).Capture(state, source, runtime.DeviceOf(source));
            _published[action] = entry;
        }
    }

    /// <summary>Starts a publication: what was collected becomes visible; the facts of each action follow.</summary>
    private void BeginPublish()
    {
        foreach (var entry in _published.Values)
        {
            entry.Clear();
            _pool.Push(entry);
        }
        _published.Clear();
        (_published, _pending) = (_pending, _published);
        foreach (var action in _retireAtPublish)
            if (_facts.Remove(action, out var retired)) retired.Clear();
        _retireAtPublish.Clear();
        Epoch++;
    }

    /// <summary>Publishes the frame's events and facts together.</summary>
    public void Publish(Dictionary<EnhancedInputAction, ActionState>.ValueCollection states, RawInputState raw, EnhancedInput host, double inputTime,
        ulong tick, double delta)
    {
        BeginPublish();
        InputTime = inputTime;
        Tick = tick;
        Delta = delta;
        bool physics = Loop == InputLoop.Physics;
        bool fixedChannels = !raw.HasUnorderedKeyboardMouseValue;
        InputDeviceInfo keyboardMouse = null;
        foreach (var state in states)
        {
            var slot = physics ? state.PhysicsFacts : state.ProcessFacts;
            if (slot == null || !slot.Registered) slot = FactsSlot(state);

            var keys = state.SourceKeys;
            // Source-less settled actions have nothing to resolve until the next state or owner change.
            bool settled = keys == null && state.SettledClock != null;
            if (settled && slot.CapturedSettled && slot.Step == state.ResolvedTick) continue;

            SourceKey? source = null;
            InputDeviceInfo device = null;
            if (fixedChannels && keys is { Length: 1 } && keys[0].IsKeyboardMouse)
            {
                source = keys[0];
                device = keyboardMouse ??= host?.GetDeviceForChannel(keys[0]);
            }
            else if (keys != null && raw.TryStrongestChannel(keys, out var key))
            {
                source = key;
                if (host is not null)
                    device = key.IsKeyboardMouse
                        ? keyboardMouse ??= host.GetDeviceForChannel(key)
                        : host.GetDeviceForChannel(key);
            }
            slot.Capture(state, source, device);
            slot.CapturedSettled = settled;
            if (settled) slot.Step = state.ResolvedTick;
        }
    }

    private PublishedFacts FactsSlot(ActionState state)
    {
        // Lookups by action use the dictionary. Publication writes through the cached slot;
        // registering again is needed only on the first publication or after state retirement.
        ref var slot = ref (Loop == InputLoop.Physics ? ref state.PhysicsFacts : ref state.ProcessFacts);
        slot ??= new PublishedFacts();
        if (!slot.Registered)
        {
            _facts[state.Action] = slot;
            slot.Registered = true;
        }
        return slot;
    }
}

/// <summary>
/// The latest events of one action, oldest first, up to a fixed capacity: past it, each new event overwrites the oldest
/// in place (no shifting, and no allocation once the capacity is reached).
/// </summary>
internal sealed class EventRing : IReadOnlyList<ActionEventRecord>
{
    private readonly int _capacity;
    private readonly List<ActionEventRecord> _items = new();
    private int _start;   // the oldest, once full

    public EventRing(int capacity) => _capacity = capacity;

    public int Count => _items.Count;

    public ActionEventRecord this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_items.Count) throw new ArgumentOutOfRangeException(nameof(index));
            return _items[(_start + index) % _items.Count];
        }
    }

    /// <summary>Adds an event; true when the oldest had to make room.</summary>
    public bool Add(in ActionEventRecord record)
    {
        if (_items.Count < _capacity)
        {
            _items.Add(record);
            return false;
        }
        _items[_start] = record;
        _start = (_start + 1) % _capacity;
        return true;
    }

    public void Clear()
    {
        _items.Clear();
        _start = 0;
    }

    public IEnumerator<ActionEventRecord> GetEnumerator()
    {
        for (int i = 0; i < _items.Count; i++) yield return this[i];
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
