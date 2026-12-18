using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Which evaluation step of a tick a profiled action belongs to (see <see cref="EnhancedInput.Tick"/>).</summary>
public enum ProfiledStepKind
{
    /// <summary>Time passing up to an input event, under the input as it was before it.</summary>
    BeforeEvent,
    /// <summary>An input event, with its changes applied.</summary>
    Event,
    /// <summary>The end of the frame: settled values plus the frame's per-frame amounts.</summary>
    Frame,
}

/// <summary>Whether a binding was evaluated, and if not, what kept it out.</summary>
public enum BindingTraceStatus
{
    /// <summary>Read, modified and triggered.</summary>
    Evaluated,
    /// <summary>Its context is below a context with <see cref="EnhancedInputMappingContext.BlockLowerPriority"/>.</summary>
    Blocked,
    /// <summary>Every channel it reads is consumed by a higher-priority context.</summary>
    Consumed,
    /// <summary>Every channel it reads is ignored until released (a context was added while it was held).</summary>
    IgnoredUntilReleased,
    /// <summary>The tree is paused and the action does not run while paused.</summary>
    Paused,
    /// <summary>The action is disabled (by the active control scheme, or explicitly).</summary>
    Disabled,
}

/// <summary>One modifier's output in a profiled pipeline.</summary>
public sealed class ProfiledModifierStage
{
    /// <summary>The modifier's type ("DeadzoneModifier"), or its resource name when it has one.</summary>
    public string Modifier { get; set; } = string.Empty;
    /// <summary>The value after this modifier.</summary>
    public Vector4 Output { get; set; }

    /// <summary>The field the modifier changed (structured values; <see cref="ValueField.None"/> for numeric ones).</summary>
    public ValueField Field { get; set; }

    /// <summary>True when the modifier did not run: it does not support the field or the value's kind (the value passes through).</summary>
    public bool Skipped { get; set; }
}

/// <summary>One trigger's phase in a profiled pipeline.</summary>
public sealed class ProfiledTriggerResult
{
    /// <summary>The trigger's type ("HoldTrigger"), or its resource name when it has one.</summary>
    public string Trigger { get; set; } = string.Empty;
    /// <summary>What it decided this step.</summary>
    public TriggerPhase Phase { get; set; }
}

/// <summary>One binding of a profiled action: where its value came from and what each stage made of it.</summary>
public sealed class ProfiledBinding
{
    /// <summary>The binding's mapping context (resource name or file).</summary>
    public string Context { get; set; } = string.Empty;
    /// <summary>The context's priority on the user.</summary>
    public int ContextPriority { get; set; }
    /// <summary>The binding's index in its context.</summary>
    public int Index { get; set; }
    /// <summary>The source path it reads (see <see cref="InputSourcePath"/>), after rebinding.</summary>
    public string Source { get; set; } = string.Empty;
    /// <summary>Whether it was evaluated or what kept it out.</summary>
    public BindingTraceStatus Status { get; set; }
    /// <summary>For <see cref="BindingTraceStatus.Blocked"/> and <see cref="BindingTraceStatus.Consumed"/>: the context responsible.</summary>
    public string SuppressedBy { get; set; } = string.Empty;
    /// <summary>The value read from the source, before any modifier.</summary>
    public Vector4 RawValue { get; set; }
    /// <summary>The value after each modifier, in order.</summary>
    public List<ProfiledModifierStage> Modifiers => LazyInitializer.EnsureInitialized(ref ModifierStages);
    internal List<ProfiledModifierStage> ModifierStages;
    /// <summary>Each trigger's own phase, in order.</summary>
    public List<ProfiledTriggerResult> Triggers => LazyInitializer.EnsureInitialized(ref TriggerResults);
    internal List<ProfiledTriggerResult> TriggerResults;
    /// <summary>The binding's value after its modifiers.</summary>
    public Vector4 Value { get; set; }
    /// <summary>The phase of its triggers combined (without triggers: triggered while non-zero).</summary>
    public TriggerPhase Phase { get; set; }
    /// <summary>Whether it contributed to the action's value.</summary>
    public bool Fires { get; set; }
    /// <summary>
    /// Why a structured reading is not coherent ("parts on different devices", "parts from different samples"), or
    /// empty.
    /// </summary>
    public string Note { get; set; } = string.Empty;
    /// <summary>For structured actions: the binding's whole sample after its modifiers (every field, flags, phase, sample information).</summary>
    public ActionValue Sample
    {
        get => _sample?.Value ?? new ActionValue(ActionValueKind.Axis4D, Value);
        set => _sample = ValueFields.IsStructured(value.Kind) ? new SampleBox { Value = value } : null;
    }

    private SampleBox _sample;   // only structured actions pay for a whole sample
}

/// <summary>One evaluation of one action in one step of a profiled tick.</summary>
public sealed class ProfiledAction
{
    /// <summary>The action's name.</summary>
    public string Action { get; set; } = string.Empty;
    /// <summary>The shape of its value.</summary>
    public ActionValueKind Kind { get; set; }
    /// <summary>Which step of the tick this evaluation belongs to.</summary>
    public ProfiledStepKind Step { get; set; }
    /// <summary>Seconds into the tick at which the step was evaluated (follows the tick's delta).</summary>
    public double TimeInTick { get; set; }
    /// <summary>The user's clock at the step, in seconds (event arrival times placed within the frame).</summary>
    public double Clock { get; set; }
    /// <summary>Whether the action consumes the channels it reads (see <see cref="EnhancedInputAction.ConsumeInput"/>).</summary>
    public bool ConsumesInput { get; set; }
    /// <summary>The bindings, in context order.</summary>
    public List<ProfiledBinding> Bindings { get; } = new();
    /// <summary>The value of the firing bindings combined, before the action's own modifiers.</summary>
    public Vector4 Combined { get; set; }
    /// <summary>The value after each of the action's own modifiers.</summary>
    public List<ProfiledModifierStage> Modifiers => LazyInitializer.EnsureInitialized(ref ModifierStages);
    internal List<ProfiledModifierStage> ModifierStages;
    /// <summary>Each of the action's own triggers' phases.</summary>
    public List<ProfiledTriggerResult> Triggers => LazyInitializer.EnsureInitialized(ref TriggerResults);
    internal List<ProfiledTriggerResult> TriggerResults;
    /// <summary>Whether an injection (<c>InjectInput</c>, <c>InputEventAction</c>) contributed.</summary>
    public bool Injected { get; set; }
    /// <summary>The final action value.</summary>
    public Vector4 Value { get; set; }
    /// <summary>The value before triggers decided (every evaluated binding, modified).</summary>
    public Vector4 RawValue { get; set; }
    /// <summary>The value read from the sources, before any modifier.</summary>
    public Vector4 InputValue { get; set; }
    /// <summary>The final phase.</summary>
    public TriggerPhase Phase { get; set; }
    /// <summary>The events this step raised.</summary>
    public ActionEvents Events { get; set; }
    /// <summary>Why the input ended, when it was cut off rather than released.</summary>
    public InputEndReason? EndReason { get; set; }
    /// <summary>The final value with every lane, its flags, phase and sample information (structured actions show their fields here).</summary>
    public ActionValue Sample
    {
        get => _sample?.Value ?? new ActionValue(Kind, Value);
        set => _sample = ValueFields.IsStructured(value.Kind) ? new SampleBox { Value = value } : null;
    }

    private SampleBox _sample;   // only structured actions pay for a whole sample

    /// <summary>
    /// The binding that decided the value: the strongest firing one (by value length), else the strongest evaluated
    /// one, else the first listed; null when there are none. Ties keep the earlier binding.
    /// </summary>
    internal ProfiledBinding DecidingBinding()
    {
        ProfiledBinding best = null, any = null;
        float bestMagnitude = -1f, anyMagnitude = -1f;
        foreach (var b in Bindings)
        {
            if (b.Status != BindingTraceStatus.Evaluated) continue;
            float m = b.Value.Length();
            if (b.Fires && m > bestMagnitude) { best = b; bestMagnitude = m; }
            if (m > anyMagnitude) { any = b; anyMagnitude = m; }
        }
        return best ?? any ?? (Bindings.Count > 0 ? Bindings[0] : null);
    }
}

/// <summary>An input event evaluated on its own within a profiled tick.</summary>
public sealed class ProfiledEventStep
{
    /// <summary>When it reached the user, in microseconds on the user's clock (0 when unknown).</summary>
    public ulong ArrivalUsec { get; set; }
    /// <summary>Where in the tick it was placed (0 = start, 1 = end).</summary>
    public double Fraction { get; set; }
    /// <summary>Seconds into the tick at which it was evaluated.</summary>
    public double TimeInTick { get; set; }
    /// <summary>The channels it changed.</summary>
    public List<string> Channels { get; } = new();
}

/// <summary>One profiled tick of one user.</summary>
public sealed class ProfiledFrame
{
    /// <summary>The id of the user profiled, as text.</summary>
    public string User { get; set; } = string.Empty;
    /// <summary>The name of the user profiled.</summary>
    public string UserName { get; set; } = string.Empty;
    /// <summary>The user's tick number.</summary>
    public ulong Tick { get; set; }
    /// <summary>The tick's time step, in seconds.</summary>
    public double Delta { get; set; }
    /// <summary>The user's input time at the start of the tick (sum of deltas so far).</summary>
    public double InputTime { get; set; }
    /// <summary>Start of the span the tick covers, in microseconds on the user's clock.</summary>
    public ulong StartUsec { get; set; }
    /// <summary>End of the span the tick covers, in microseconds on the user's clock.</summary>
    public ulong EndUsec { get; set; }
    /// <summary>How many evaluation steps the tick ran (one per input event, plus the frame).</summary>
    public int Steps { get; set; }
    /// <summary>How long the tick took to process, in microseconds (measured while profiling; 0 when unknown).</summary>
    public double ProcessUsec { get; set; }
    internal long BeganTicks;

    /// <summary>
    /// The longest an input event of this tick waited before its actions were evaluated: from when it reached the
    /// user to the end of the tick that processed it (microseconds; 0 without events). The time the game then
    /// takes to show the result is not included.
    /// </summary>
    public double InputToActionUsec()
    {
        double worst = 0;
        foreach (var e in Events)
            if (e.ArrivalUsec > 0 && EndUsec >= e.ArrivalUsec) worst = Math.Max(worst, EndUsec - e.ArrivalUsec + ProcessUsec);
        return worst;
    }
    /// <summary>The input events evaluated on their own, in order.</summary>
    public List<ProfiledEventStep> Events { get; } = new();
    /// <summary>Every recorded action evaluation, in evaluation order.</summary>
    public List<ProfiledAction> Actions { get; } = new();

    /// <summary>The last evaluation of an action in this tick (its state at the end of the tick), or null.</summary>
    public ProfiledAction Final(string action)
    {
        for (int i = Actions.Count - 1; i >= 0; i--)
            if (Actions[i].Action == action) return Actions[i];
        return null;
    }
}

/// <summary>A point of an action's timeline (see <see cref="InputProfiler.GetTimeline"/>).</summary>
public readonly struct ProfilerSample
{
    /// <summary>Creates a sample.</summary>
    public ProfilerSample(double time, Vector4 input, Vector4 value, TriggerPhase phase, ActionEvents events, ulong tick)
    {
        Time = time;
        Input = input;
        Value = value;
        Phase = phase;
        Events = events;
        Tick = tick;
    }

    /// <summary>Input time in seconds (the user's <see cref="InputUserDiagnostics.InputTime"/> at the step).</summary>
    public double Time { get; }
    /// <summary>The value read from the sources, before modifiers.</summary>
    public Vector4 Input { get; }
    /// <summary>The final (modified, triggered) value.</summary>
    public Vector4 Value { get; }
    /// <summary>The phase.</summary>
    public TriggerPhase Phase { get; }
    /// <summary>Events raised at this point.</summary>
    public ActionEvents Events { get; }
    /// <summary>The tick the point belongs to.</summary>
    public ulong Tick { get; }
}

/// <summary>
/// How often input events from one device reached a user, measured from their arrival times. This is
/// the rate Godot delivered events at — not the device's hardware polling rate (Godot sends a joypad axis
/// only when it changes, and coalesces events per frame unless agile event flushing is on), and not
/// end-to-end latency (nothing in Godot's event stream tells when the hardware sampled the input).
/// </summary>
public sealed class EventArrivalStats
{
    private readonly ulong[] _recent = new ulong[256];
    private int _recentCount, _recentHead;

    /// <summary>Creates stats for one device.</summary>
    public EventArrivalStats(string device) => Device = device;

    /// <summary>The device ("keyboard", "mouse", "joypad 0", "touch", "pen", "action events").</summary>
    public string Device { get; }
    /// <summary>Events counted.</summary>
    public long Count { get; private set; }
    /// <summary>Arrival time of the first counted event (microseconds).</summary>
    public ulong FirstUsec { get; private set; }
    /// <summary>Arrival time of the last counted event (microseconds).</summary>
    public ulong LastUsec { get; private set; }
    /// <summary>The shortest gap seen between two events (microseconds; 0 when two arrived together).</summary>
    public ulong MinIntervalUsec { get; private set; } = ulong.MaxValue;

    /// <summary>Average events per second over the whole span measured.</summary>
    public double AverageRate => _readRate ?? (Count < 2 || LastUsec <= FirstUsec ? 0.0 : (Count - 1) * 1_000_000.0 / (LastUsec - FirstUsec));

    // A trace holds a device's count and average rate, not its times: what a read trace reports until it counts more.
    private double? _readRate;

    /// <summary>Stats read from a trace (<see cref="InputProfiler.FromJson"/>): its count and average rate, no times.</summary>
    internal static EventArrivalStats Read(string device, long count, double averagePerSecond)
        => new(device) { Count = count, _readRate = averagePerSecond };

    /// <summary>Events per second over the last second before <paramref name="nowUsec"/>.</summary>
    public double RecentRate(ulong nowUsec)
    {
        int n = 0;
        for (int i = 0; i < _recentCount; i++)
        {
            ulong t = _recent[(_recentHead - 1 - i + _recent.Length) % _recent.Length];
            if (nowUsec >= t && nowUsec - t <= 1_000_000) n++;
            else break;
        }
        return n;
    }

    /// <summary>Counts one event that arrived at <paramref name="usec"/>.</summary>
    public void Add(ulong usec)
    {
        _readRate = null;
        if (Count == 0) FirstUsec = usec;
        else if (usec >= LastUsec) MinIntervalUsec = Math.Min(MinIntervalUsec, usec - LastUsec);
        LastUsec = usec;
        Count++;
        _recent[_recentHead] = usec;
        _recentHead = (_recentHead + 1) % _recent.Length;
        if (_recentCount < _recent.Length) _recentCount++;
    }

    /// <inheritdoc/>
    public override string ToString()
        => string.Create(CultureInfo.InvariantCulture, $"{Device}: {Count} events, {AverageRate:0.#}/s average (measured arrival)");
}

/// <summary>
/// An opt-in recorder of a user's whole input pipeline, tick by tick: the input events evaluated on
/// their own (with their arrival times), and for each action every binding's raw source value, its value
/// after each modifier, each trigger's phase, why a binding was left out (blocked, consumed, ignored,
/// paused), the context and its priority, the action's own modifiers and triggers, its final value, phase
/// and events. Attach with <see cref="InputUserDiagnostics.StartProfiling"/>; while no profiler is attached the
/// pipeline does no tracing work and allocates nothing for it. Keeps the last <see cref="Capacity"/> ticks.
/// <para>Times are what the user can know: when events <i>reached</i> it on its clock, and the tick
/// deltas. Hardware polling rates and end-to-end latency are not visible to Godot's event delivery; see
/// <see cref="EventArrivalStats"/>.</para>
/// </summary>
public sealed class InputProfiler
{
    private const int KeyPathCacheLimit = 256;
    private readonly Dictionary<(Key, KeyMatch, KeyLocation), string> _keyPaths = new();
    private readonly ProfiledFrame[] _ring;
    private int _head, _count;
    private readonly Dictionary<string, EventArrivalStats> _arrivals = new(StringComparer.Ordinal);

    /// <summary>Creates a profiler keeping the last <paramref name="capacity"/> ticks.</summary>
    public InputProfiler(int capacity = 600)
    {
        Capacity = Math.Max(1, capacity);
        _ring = new ProfiledFrame[Capacity];
    }

    /// <summary>How many ticks are kept.</summary>
    public int Capacity { get; }

    /// <summary>While false, nothing is recorded (what was recorded is kept).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Record only these actions (by name); null or empty records every action that is not idle, had
    /// non-zero input or raised an event in the step (see <see cref="IncludeIdle"/>).
    /// </summary>
    public HashSet<string> Actions { get; set; }

    /// <summary>Also record actions that were idle, at zero and raised nothing (verbose).</summary>
    public bool IncludeIdle { get; set; }

    /// <summary>Also record bindings that were left out (blocked, consumed, ignored, paused). On by default.</summary>
    public bool IncludeSuppressedBindings { get; set; } = true;

    /// <summary>Event arrival counts per device (see <see cref="EventArrivalStats"/>).</summary>
    public IReadOnlyDictionary<string, EventArrivalStats> Arrivals => _arrivals;

    /// <summary>Raised after each recorded tick.</summary>
    /// <remarks>
    /// Raised inside the user's tick: a handler that throws is logged (once while it keeps failing, and once when it
    /// works again) and does not stop the tick; the frame is recorded all the same, and so are the next ones. As for any
    /// C# event, the handlers added after it are not called for that frame. Raised by <see cref="AddFrame"/>, a handler
    /// that throws reaches that call.
    /// </remarks>
    public event Action<ProfiledFrame> FrameRecorded;

    // A FrameRecorded handler that throws inside the tick, logged as a run of failures (created at the first one).
    private FaultRuns _handlerFaults;
    private const string FrameRecordedHandler = "a FrameRecorded handler";

    // Tests: the lines logged for a failing FrameRecorded handler and its recoveries.
    internal int HandlerFaultsLogged => _handlerFaults?.Logged ?? 0;
    internal int HandlerRecoveriesLogged => _handlerFaults?.Recoveries ?? 0;

    /// <summary>The recorded ticks, oldest first.</summary>
    public IReadOnlyList<ProfiledFrame> Frames
    {
        get
        {
            var list = new List<ProfiledFrame>(_count);
            for (int i = 0; i < _count; i++) list.Add(_ring[(_head - _count + i + Capacity) % Capacity]);
            return list;
        }
    }

    /// <summary>How many ticks are held now.</summary>
    public int FrameCount => _count;

    /// <summary>The most recent tick, or null.</summary>
    public ProfiledFrame Latest => _count == 0 ? null : _ring[(_head - 1 + Capacity) % Capacity];

    /// <summary>Forgets every recorded tick and the arrival counts.</summary>
    public void Clear()
    {
        Array.Clear(_ring);
        _head = _count = 0;
        _arrivals.Clear();
    }

    /// <summary>Adds a frame recorded elsewhere (e.g. received from a running game).</summary>
    public void AddFrame(ProfiledFrame frame)
    {
        if (frame == null) return;
        Store(frame);
        FrameRecorded?.Invoke(frame);
    }

    private void Store(ProfiledFrame frame)
    {
        _ring[_head] = frame;
        _head = (_head + 1) % Capacity;
        if (_count < Capacity) _count++;
    }

    /// <summary>Names of every action seen in the recorded ticks, sorted.</summary>
    public List<string> ActionNames()
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var frame in Frames)
            foreach (var a in frame.Actions) names.Add(a.Action);
        return new List<string>(names);
    }

    /// <summary>
    /// An action's evaluations over the recorded ticks, in time order: one sample per step it was
    /// evaluated in, timed on the user's input time.
    /// </summary>
    public List<ProfilerSample> GetTimeline(string action)
    {
        var samples = new List<ProfilerSample>();
        foreach (var frame in Frames)
            foreach (var a in frame.Actions)
                if (a.Action == action) samples.Add(new ProfilerSample(frame.InputTime + a.TimeInTick, a.InputValue, a.Value, a.Phase, a.Events, frame.Tick));
        return samples;
    }

    // ------------------------------------------------------------------
    //  Recording (called by InputPlayer while attached)
    // ------------------------------------------------------------------

    internal void CountArrival(InputEvent @event, ulong usec)
    {
        CountArrival(InputEvents.DeviceClass(@event, gestures: "touch gestures"), usec);
    }

    internal void CountArrival(string device, ulong usec)
    {
        if (!_arrivals.TryGetValue(device, out var stats)) _arrivals[device] = stats = new EventArrivalStats(device);
        stats.Add(usec);
    }

    internal ProfiledFrame BeginFrame(string user, string userName, ulong tick, double delta, double inputTime, ulong start, ulong end)
        => new() { User = user, UserName = userName, Tick = tick, Delta = delta, InputTime = inputTime, StartUsec = start, EndUsec = end, BeganTicks = System.Diagnostics.Stopwatch.GetTimestamp() };

    internal void EndFrame(ProfiledFrame frame, int steps)
    {
        frame.Steps = steps;
        // Measured only while profiling: how long the tick took to process (including recording it).
        if (frame.BeganTicks != 0)
            frame.ProcessUsec = (System.Diagnostics.Stopwatch.GetTimestamp() - frame.BeganTicks) * 1_000_000.0 / System.Diagnostics.Stopwatch.Frequency;
        Store(frame);
        // Inside the tick: a handler's failure is the game's, not the tick's (owner decision D2 of the Step 7 closure, #147).
        var handlers = FrameRecorded;
        if (handlers == null) return;
        try
        {
            handlers(frame);
            _handlerFaults?.Succeeded(this, FrameRecordedHandler);
        }
        catch (Exception e) when (FaultRuns.Recoverable(e)) { (_handlerFaults ??= new FaultRuns()).Failed(this, FrameRecordedHandler, e); }
    }

    internal bool Wants(EnhancedInputAction action)
        => Actions == null || Actions.Count == 0 || Actions.Contains(action.Name ?? string.Empty);

    internal bool Keep(ProfiledAction a)
    {
        if (IncludeIdle || (Actions != null && Actions.Count > 0)) return true;
        if (a.Phase != TriggerPhase.Idle || a.Events != ActionEvents.None || a.Injected) return true;
        if (a.InputValue != Vector4.Zero || a.Value != Vector4.Zero) return true;
        foreach (var b in a.Bindings)
            if (b.RawValue != Vector4.Zero) return true;
        return false;
    }

    internal string SourceName(ActionBinding binding, InputSource source)
    {
        if (binding == null) return string.Empty;
        if (source == null) return "(none)";
        if (source.Kind != SourceKind.Key) return InputSourcePath.Format(source);

        // Index by the live settings used by Format so edits show up in the next trace.
        var key = (source.Key, source.KeyMatch, source.KeySide);
        if (_keyPaths.TryGetValue(key, out var path)) return path;
        path = InputSourcePath.Format(source);
        if (_keyPaths.Count < KeyPathCacheLimit) _keyPaths.Add(key, path);
        return path;
    }

    internal static string NameOf(Resource resource)
    {
        if (resource == null) return string.Empty;
        var name = resource.ResourceName;
        return string.IsNullOrEmpty(name) ? resource.GetType().Name : name;
    }

    internal static string ContextName(EnhancedInputMappingContext context)
        => context == null ? string.Empty : context.ToString();

    // ------------------------------------------------------------------
    //  Text and JSON
    // ------------------------------------------------------------------

    /// <summary>A value as text, with as many components as its kind has.</summary>
    public static string FormatValue(ActionValueKind kind, Vector4 v) => Fmt.Vec(v, ValueKinds.ComponentCount(kind), Fmt.Brief);

    /// <summary>
    /// A structured value as text: its fields by name, its flags, a contact's phase and the sample's time,
    /// sequence and source (numeric values: as <see cref="FormatValue"/>).
    /// </summary>
    public static string FormatSample(in ActionValue value)
    {
        if (!ValueFields.IsStructured(value.Kind)) return FormatValue(value.Kind, value.Raw);
        if (!value.IsPresent && value.Kind != ActionValueKind.Enum) return "(not present)";
        if (value.Kind == ActionValueKind.Skeleton && value.AsSkeleton() is { } skeleton)
            return $"{skeleton} [{value.Flags}] seq={value.Sample.Sequence} src={value.Sample.SourceId}";
        var text = new StringBuilder();
        var fields = ValueFields.Of(value.Kind) & ~ValueField.Primary;
        bool first = true;
        foreach (ValueField field in System.Enum.GetValues(typeof(ValueField)))
        {
            if (field == ValueField.None || field == ValueField.Primary || (fields & field) == 0) continue;
            var (_, _, count) = ValueFields.Slot(value.Kind, field);
            var v = value.GetField(field);
            if (!first) text.Append(' ');
            first = false;
            text.Append(field.ToString().ToLowerInvariant()).Append('=').Append(Fmt.Vec(v, count, Fmt.Brief));
        }
        if (value.Kind == ActionValueKind.Enum) text.Append("option=").Append(value.AsOptionIndex());
        if (value.Kind == ActionValueKind.Custom)
            text.Append(" type=").Append((value.Payload as ICustomInputPayload)?.TypeId ?? value.Payload?.GetType().Name ?? "-");
        text.Append(" [").Append(value.Flags.ToString()).Append(']');
        if (value.Phase != ContactPhase.None) text.Append(' ').Append(value.Phase);
        if (value.Sample.TimestampUsec != 0 || value.Sample.Sequence != 0)
            text.Append(CultureInfo.InvariantCulture, $" t={value.Sample.TimestampUsec}µs seq={value.Sample.Sequence} src={value.Sample.SourceId}");
        return text.ToString();
    }

    /// <summary>One action evaluation as readable lines: bindings, each stage, triggers, the result.</summary>
    public static string Describe(ProfiledAction a)
    {
        var text = new StringBuilder();
        bool structured = ValueFields.IsStructured(a.Kind);
        text.Append(CultureInfo.InvariantCulture, $"{a.Action} [{a.Step} @ {a.TimeInTick * 1000.0:0.##} ms]  {a.Phase} {(structured ? FormatSample(a.Sample) : FormatValue(a.Kind, a.Value))}");
        if (a.Events != ActionEvents.None) text.Append(CultureInfo.InvariantCulture, $"  events: {a.Events}");
        if (a.EndReason.HasValue) text.Append(CultureInfo.InvariantCulture, $"  ended: {a.EndReason}");
        if (a.ConsumesInput) text.Append("  (consumes input)");
        text.AppendLine();
        foreach (var b in a.Bindings)
        {
            text.Append(CultureInfo.InvariantCulture, $"  {b.Context} (priority {b.ContextPriority}) #{b.Index} {b.Source}: ");
            if (b.Status != BindingTraceStatus.Evaluated)
            {
                text.Append(b.Status.ToString());
                if (!string.IsNullOrEmpty(b.SuppressedBy)) text.Append(" by ").Append(b.SuppressedBy);
                text.AppendLine();
                continue;
            }
            text.Append("raw ").Append(FormatValue(a.Kind, b.RawValue));
            foreach (var m in b.Modifiers)
            {
                text.Append(" → ").Append(m.Modifier).Append(m.Field != ValueField.None ? $" ({m.Field})" : string.Empty);
                if (m.Skipped) text.Append(" (skipped: unsupported field)");
                else text.Append(' ').Append(FormatValue(a.Kind, m.Output));
            }
            if (structured) text.Append("  sample ").Append(FormatSample(b.Sample));
            if (!string.IsNullOrEmpty(b.Note)) text.Append("  (not coherent: ").Append(b.Note).Append(')');
            foreach (var t in b.Triggers) text.Append(" | ").Append(t.Trigger).Append(": ").Append(t.Phase);
            text.Append(CultureInfo.InvariantCulture, $"  ⇒ {b.Phase}{(b.Fires ? " (fires)" : "")}");
            text.AppendLine();
        }
        if (a.Injected) text.AppendLine("  + injected input");
        if (a.Modifiers.Count > 0 || a.Triggers.Count > 0)
        {
            text.Append("  action: ").Append(FormatValue(a.Kind, a.Combined));
            foreach (var m in a.Modifiers) text.Append(" → ").Append(m.Modifier).Append(' ').Append(FormatValue(a.Kind, m.Output));
            foreach (var t in a.Triggers) text.Append(" | ").Append(t.Trigger).Append(": ").Append(t.Phase);
            text.AppendLine();
        }
        return text.ToString();
    }

    /// <summary>The recorded ticks as readable text (newest last), optionally only one action.</summary>
    public string ToText(string onlyAction = null)
    {
        var text = new StringBuilder();
        text.AppendLine("Enhanced Input profile — times are arrival times at the player and tick deltas; hardware polling rates and end-to-end latency are not measured.");
        foreach (var stats in _arrivals.Values) text.AppendLine("  " + stats);
        foreach (var frame in Frames)
        {
            text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"tick {frame.Tick} ({frame.UserName})  dt {frame.Delta * 1000.0:0.###} ms  steps {frame.Steps}"));
            foreach (var e in frame.Events)
                text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"  event at {e.Fraction:0.###} of the tick: {string.Join(", ", e.Channels)}"));
            foreach (var a in frame.Actions)
                if (onlyAction == null || a.Action == onlyAction) text.Append(Describe(a));
        }
        return text.ToString();
    }

    private static JsonArray Stages(List<ProfiledModifierStage> stages)
    {
        var array = new JsonArray();
        foreach (var s in stages)
        {
            var stage = new JsonObject { ["m"] = s.Modifier, ["v"] = JsonIO.ToArray(s.Output) };
            if (s.Field != ValueField.None) stage["f"] = s.Field.ToString();
            if (s.Skipped) stage["skip"] = true;
            array.Add(stage);
        }
        return array;
    }

    private static JsonArray TriggerList(List<ProfiledTriggerResult> triggers)
    {
        var array = new JsonArray();
        foreach (var t in triggers) array.Add(new JsonObject { ["t"] = t.Trigger, ["p"] = t.Phase.ToString() });
        return array;
    }

    /// <summary>A frame as a JSON object (for sending to the editor or saving).</summary>
    public static JsonObject FrameToJson(ProfiledFrame frame)
    {
        var events = new JsonArray();
        foreach (var e in frame.Events)
        {
            var channels = new JsonArray();
            foreach (var c in e.Channels) channels.Add(c);
            events.Add(new JsonObject { ["usec"] = e.ArrivalUsec, ["f"] = e.Fraction, ["t"] = e.TimeInTick, ["ch"] = channels });
        }
        var actions = new JsonArray();
        foreach (var a in frame.Actions)
        {
            var bindings = new JsonArray();
            foreach (var b in a.Bindings)
                bindings.Add(new JsonObject
                {
                    ["ctx"] = b.Context, ["prio"] = b.ContextPriority, ["i"] = b.Index, ["src"] = b.Source,
                    ["st"] = b.Status.ToString(), ["by"] = b.SuppressedBy, ["raw"] = JsonIO.ToArray(b.RawValue),
                    ["mods"] = Stages(b.Modifiers), ["trig"] = TriggerList(b.Triggers), ["v"] = JsonIO.ToArray(b.Value),
                    ["p"] = b.Phase.ToString(), ["fires"] = b.Fires, ["sample"] = SampleToJson(b.Sample),
                    ["note"] = string.IsNullOrEmpty(b.Note) ? null : b.Note,
                });
            var node = new JsonObject
            {
                ["a"] = a.Action, ["k"] = a.Kind.ToString(), ["s"] = a.Step.ToString(), ["t"] = a.TimeInTick, ["clock"] = a.Clock,
                ["consume"] = a.ConsumesInput, ["b"] = bindings, ["comb"] = JsonIO.ToArray(a.Combined), ["mods"] = Stages(a.Modifiers),
                ["trig"] = TriggerList(a.Triggers), ["inj"] = a.Injected, ["v"] = JsonIO.ToArray(a.Value), ["raw"] = JsonIO.ToArray(a.RawValue),
                ["in"] = JsonIO.ToArray(a.InputValue), ["p"] = a.Phase.ToString(), ["ev"] = (int)a.Events,
            };
            if (a.EndReason.HasValue) node["end"] = a.EndReason.Value.ToString();
            if (ValueFields.IsStructured(a.Kind)) node["sample"] = SampleToJson(a.Sample);
            actions.Add(node);
        }
        return new JsonObject
        {
            ["user"] = frame.User, ["user_name"] = frame.UserName, ["tick"] = frame.Tick, ["dt"] = frame.Delta, ["time"] = frame.InputTime,
            ["start"] = frame.StartUsec, ["end"] = frame.EndUsec, ["steps"] = frame.Steps, ["process_us"] = frame.ProcessUsec, ["events"] = events, ["actions"] = actions,
        };
    }

    /// <summary>Reads a frame written by <see cref="FrameToJson"/>.</summary>
    public static ProfiledFrame FrameFromJson(JsonObject node)
    {
        var frame = new ProfiledFrame
        {
            User = (string)node["user"] ?? string.Empty, UserName = (string)node["user_name"] ?? string.Empty, Tick = JsonIO.ULong(node["tick"]) ?? 0, Delta = JsonIO.FiniteDouble(node["dt"]) ?? 0,
            InputTime = JsonIO.FiniteDouble(node["time"]) ?? 0, StartUsec = JsonIO.ULong(node["start"]) ?? 0, EndUsec = JsonIO.ULong(node["end"]) ?? 0,
            Steps = JsonIO.Int(node["steps"]) ?? 0, ProcessUsec = JsonIO.FiniteDouble(node["process_us"]) ?? 0,
        };
        if (node["events"] is JsonArray events)
            foreach (var en in events)
            {
                if (en is not JsonObject e) continue;
                var step = new ProfiledEventStep { ArrivalUsec = JsonIO.ULong(e["usec"]) ?? 0, Fraction = JsonIO.FiniteDouble(e["f"]) ?? 0, TimeInTick = JsonIO.FiniteDouble(e["t"]) ?? 0 };
                if (e["ch"] is JsonArray ch) foreach (var c in ch) step.Channels.Add((string)c);
                frame.Events.Add(step);
            }
        if (node["actions"] is JsonArray actions)
            foreach (var an in actions)
            {
                if (an is not JsonObject a) continue;
                var action = new ProfiledAction
                {
                    Action = (string)a["a"] ?? string.Empty, Kind = JsonIO.EnumOr(a["k"], ActionValueKind.Digital), Step = JsonIO.EnumOr(a["s"], ProfiledStepKind.Frame),
                    TimeInTick = JsonIO.FiniteDouble(a["t"]) ?? 0, Clock = JsonIO.FiniteDouble(a["clock"]) ?? 0, ConsumesInput = (bool?)a["consume"] ?? false,
                    Combined = JsonIO.ToVector4(a["comb"]), Injected = (bool?)a["inj"] ?? false, Value = JsonIO.ToVector4(a["v"]), RawValue = JsonIO.ToVector4(a["raw"]),
                    InputValue = JsonIO.ToVector4(a["in"]), Phase = JsonIO.EnumOr(a["p"], TriggerPhase.Idle), Events = (ActionEvents)(JsonIO.Int(a["ev"]) ?? 0),
                    EndReason = a["end"] != null ? JsonIO.EnumOr(a["end"], InputEndReason.Released) : null,
                    Sample = SampleFromJson(a["sample"], JsonIO.EnumOr(a["k"], ActionValueKind.Digital)),
                };
                ReadStages(a["mods"], action.Modifiers);
                ReadTriggers(a["trig"], action.Triggers);
                if (a["b"] is JsonArray bindings)
                    foreach (var bn in bindings)
                    {
                        if (bn is not JsonObject b) continue;
                        var binding = new ProfiledBinding
                        {
                            Context = (string)b["ctx"] ?? string.Empty, ContextPriority = JsonIO.Int(b["prio"]) ?? 0, Index = JsonIO.Int(b["i"]) ?? 0,
                            Source = (string)b["src"] ?? string.Empty, Status = JsonIO.EnumOr(b["st"], BindingTraceStatus.Evaluated),
                            SuppressedBy = (string)b["by"] ?? string.Empty, RawValue = JsonIO.ToVector4(b["raw"]), Value = JsonIO.ToVector4(b["v"]),
                            Phase = JsonIO.EnumOr(b["p"], TriggerPhase.Idle), Fires = (bool?)b["fires"] ?? false,
                            Sample = SampleFromJson(b["sample"], action.Kind), Note = (string)b["note"] ?? string.Empty,
                        };
                        ReadStages(b["mods"], binding.Modifiers);
                        ReadTriggers(b["trig"], binding.Triggers);
                        action.Bindings.Add(binding);
                    }
                frame.Actions.Add(action);
            }
        return frame;
    }

    // A structured value with every lane, its flags, phase and sample information (null for numeric values).
    private static JsonNode SampleToJson(in ActionValue value)
    {
        if (!ValueFields.IsStructured(value.Kind)) return null;
        return new JsonObject
        {
            ["k"] = value.Kind.ToString(), ["l0"] = JsonIO.ToArray(value.Raw), ["l1"] = JsonIO.ToArray(value.Lane1), ["l2"] = JsonIO.ToArray(value.Lane2), ["l3"] = JsonIO.ToArray(value.Lane3),
            ["flags"] = (int)value.Flags, ["phase"] = value.Phase.ToString(), ["usec"] = value.Sample.TimestampUsec,
            ["seq"] = value.Sample.Sequence, ["src"] = value.Sample.SourceId, ["payload"] = CustomPayloads.Write(value.Payload),
        };
    }

    private static ActionValue SampleFromJson(JsonNode node, ActionValueKind kind)
    {
        if (node is not JsonObject o) return ActionValue.Zero(kind);
        return new ActionValue(JsonIO.EnumOr(o["k"], kind), JsonIO.ToVector4(o["l0"]), JsonIO.ToVector4(o["l1"]), JsonIO.ToVector4(o["l2"]), JsonIO.ToVector4(o["l3"]), (ActionValueFlags)(JsonIO.Int(o["flags"]) ?? 0),
            JsonIO.EnumOr(o["phase"], ContactPhase.None), new InputSampleInfo(JsonIO.ULong(o["usec"]) ?? 0, JsonIO.UInt(o["seq"]) ?? 0, JsonIO.Int(o["src"]) ?? 0),
            o["payload"] != null ? CustomPayloads.Read(o["payload"], out _) : null);
    }

    private static void ReadStages(JsonNode node, List<ProfiledModifierStage> into)
    {
        if (node is not JsonArray array) return;
        foreach (var s in array)
            if (s is JsonObject o)
                into.Add(new ProfiledModifierStage
                {
                    Modifier = (string)o["m"] ?? string.Empty, Output = JsonIO.ToVector4(o["v"]), Field = JsonIO.EnumOr(o["f"], ValueField.None), Skipped = (bool?)o["skip"] ?? false,
                });
    }

    private static void ReadTriggers(JsonNode node, List<ProfiledTriggerResult> into)
    {
        if (node is not JsonArray array) return;
        foreach (var t in array)
            if (t is JsonObject o) into.Add(new ProfiledTriggerResult { Trigger = (string)o["t"] ?? string.Empty, Phase = JsonIO.EnumOr(o["p"], TriggerPhase.Idle) });
    }

    /// <summary>Every recorded tick and the arrival counts as JSON (a shareable trace).</summary>
    public string ToJson()
    {
        var frames = new JsonArray();
        foreach (var frame in Frames) frames.Add(FrameToJson(frame));
        var arrivals = new JsonArray();
        foreach (var s in _arrivals.Values)
            arrivals.Add(new JsonObject { ["device"] = s.Device, ["count"] = s.Count, ["average_per_second"] = Math.Round(s.AverageRate, 2), ["kind"] = "measured_event_arrival" });
        return new JsonObject
        {
            ["format"] = FormatVersion,
            ["note"] = "Arrival times are when events reached the user; hardware polling rate and end-to-end latency are not measured.",
            ["arrivals"] = arrivals,
            ["frames"] = frames,
        }.ToJsonString(JsonIO.Compact);
    }

    /// <summary>The format number of the trace <see cref="ToJson"/> writes, and the only one <see cref="FromJson"/> reads (2: a frame names its user, "user" and "user_name", instead of a player index).</summary>
    internal const int FormatVersion = 2;

    /// <summary>Reads a trace written by <see cref="ToJson"/> into a new profiler, or returns null (also for a trace of another format, or without one).</summary>
    public static InputProfiler FromJson(string text, int capacity = 0)
    {
        try
        {
            // The envelope (JSON object, no repeated key, a format number this version reads, a "frames" key) is checked
            // as every saved format's is.
            if (SavedJsonFormats.ProfilerTrace.Open(text, out var root, out _, out _) != SavedJsonStatus.Ok
                || root["frames"] is not JsonArray frames) return null;
            var profiler = new InputProfiler(capacity > 0 ? capacity : Math.Max(1, frames.Count));
            foreach (var f in frames)
                if (f is JsonObject o) profiler.AddFrame(FrameFromJson(o));
            // The arrival counts too, so a trace read and written again says what it said (they were dropped before).
            if (root["arrivals"] is JsonArray arrivals)
                foreach (var a in arrivals)
                    if (a is JsonObject o && o["device"] is JsonValue name && name.TryGetValue(out string device) && device.Length > 0)
                        profiler._arrivals[device] = EventArrivalStats.Read(device, Math.Max(0, JsonIO.Long(o["count"]) ?? 0),
                            Math.Max(0, JsonIO.FiniteDouble(o["average_per_second"]) ?? 0));
            return profiler;
        }
        // ArgumentException: an object that repeats a key throws it when first read, not when the text is parsed.
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            return null;
        }
    }
}
