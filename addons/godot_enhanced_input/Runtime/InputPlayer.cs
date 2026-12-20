using System;
using System.Collections.Generic;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>
/// One local player's input: which devices it listens to, its active binding contexts, its raw input
/// state and the state of every action it has seen. Created and ticked by <see cref="EnhancedInput"/>;
/// can also be used on its own (feed events with <see cref="FeedEvent(InputEvent)"/> and call
/// <see cref="Tick"/>), which is how the tests drive it.
/// </summary>
internal partial class InputPlayer : Node, ISourceReader
{
    /// <summary>Raised when an action starts (leaves idle).</summary>
    [Signal] public delegate void ActionStartedEventHandler(EnhancedInputAction action);

    /// <summary>Raised every tick an action is ongoing.</summary>
    [Signal] public delegate void ActionOngoingEventHandler(EnhancedInputAction action);

    /// <summary>Raised every tick an action is triggered.</summary>
    [Signal] public delegate void ActionTriggeredEventHandler(EnhancedInputAction action);

    /// <summary>Raised when an action goes from triggered back to idle.</summary>
    [Signal] public delegate void ActionCompletedEventHandler(EnhancedInputAction action);

    /// <summary>Raised when an action goes from ongoing back to idle without triggering.</summary>
    [Signal] public delegate void ActionCanceledEventHandler(EnhancedInputAction action);

    /// <summary>Raised when a context is added (or re-added with a new priority).</summary>
    [Signal] public delegate void ContextAddedEventHandler(EnhancedInputMappingContext context, int priority);

    /// <summary>Raised when a context is removed.</summary>
    [Signal] public delegate void ContextRemovedEventHandler(EnhancedInputMappingContext context);

    /// <summary>Every action event of this player, in the order they are raised.</summary>
    /// <remarks>A handler that throws is logged; the handlers added after it are not called for that event.</remarks>
    public event Action<ActionEventArgs> ActionEventRaised;

    // ------------------------------------------------------------------
    //  Settings
    // ------------------------------------------------------------------

    /// <summary>This player's index, for diagnostics and warnings.</summary>
    [IgnoreMember]
    public int PlayerIndex { get; internal set; }

    /// <summary>Whether keyboard and mouse events reach this player.</summary>
    [Export] public bool AcceptKeyboardMouse { get; set; } = true;

    /// <summary>
    /// Joypad device indices this player owns. Empty: the player receives the joypads no other player
    /// owns (with <see cref="ReceivesUnownedJoypads"/>). A user's runtime gets them from its <see cref="InputRoute"/>.
    /// </summary>
    [Export] public Array<int> JoypadDevices { get; set; } = new();

    /// <summary>Whether touchscreen events reach this player.</summary>
    [Export] public bool AcceptTouch { get; set; } = true;

    /// <summary>
    /// When on and <see cref="JoypadDevices"/> is empty, the player receives joypads nobody owns. On for a standalone
    /// player; off for a user's runtime, whose pads come from its route, so an unowned pad never drives several users.
    /// </summary>
    [Export] public bool ReceivesUnownedJoypads { get; set; } = true;

    /// <summary>Whether <see cref="InputEventAction"/> events reach this player.</summary>
    [Export] public bool AcceptActionEvents { get; set; } = true;

    /// <summary>
    /// When on, InputMap sources also poll <c>Input.GetActionRawStrength</c>, so
    /// <c>Input.ActionPress</c> and InputMap-bound devices drive them even without events. That is
    /// Godot's global input state: it ignores this player's device filter and what the GUI accepted.
    /// On for a standalone player, off for a user's runtime; turn it off to read InputMap actions only from
    /// the <see cref="InputEventAction"/> events this player receives.
    /// </summary>
    [Export] public bool PollInputMap { get; set; } = true;

    /// <summary>
    /// When on, an <see cref="InputEventAction"/> whose action name equals the <see cref="EnhancedInputAction.Name"/>
    /// of an action in an active context drives that action directly, as injected input.
    /// </summary>
    [Export] public bool RouteGameActionEvents { get; set; } = true;

    /// <summary>Camera used by view-dependent modifiers. When null, the viewport's current 3D camera is used.</summary>
    [Export] public Camera3D ViewCamera { get; set; }

    /// <summary>Overrides the view basis for view-dependent modifiers (handy for 2D games and tests).</summary>
    public Basis? ViewBasisOverride { get; set; }

    /// <summary>Overrides the vertical field of view, in degrees, for <see cref="ScaleModifier.ByFieldOfView"/>.</summary>
    public float? ViewFovOverride { get; set; }

    /// <summary>Overrides the screen DPI for <see cref="ScaleModifier.ByScreenDpi"/> (tests, custom displays).</summary>
    public float? ScreenDpiOverride { get; set; }

    /// <summary>The raw input this player has received.</summary>
    public RawInputState Raw { get; } = new();

    /// <summary>How analog input between ticks is sampled (see <see cref="RawInputState.AnalogSampling"/>).</summary>
    [IgnoreMember]
    public AnalogSampling AnalogSampling
    {
        get => Raw.AnalogSampling;
        set => Raw.AnalogSampling = value;
    }

    /// <summary>Creates a player: a standalone one, or a user's runtime (the host creates those).</summary>
    public InputPlayer()
    {
        Raw.CutOff += RecordCutOff;
    }

    /// <summary>Number of ticks so far.</summary>
    [IgnoreMember]
    public ulong TickCount => _tick;

    /// <summary>Seconds passed to the current (or last) tick.</summary>
    [IgnoreMember]
    public double LastDelta => _delta;

    // ------------------------------------------------------------------
    //  State
    // ------------------------------------------------------------------

    private sealed class ContextEntry
    {
        public EnhancedInputMappingContext Context;
        public int Priority;
        public ulong Sequence;
        public ContextOptions Options;
        public int Rank;
        public readonly HashSet<SourceKey> Ignored = new();
        public bool ClaimsAbove;   // a consuming binding is in a context above it (InputPlayer.Consumption.cs)

        // Who holds the activation: handles from PushContext, and AddContext called directly. The
        // context stays active while any holder remains; Removed ends the activation for every holder.
        public int Handles;
        public bool Direct;
        public bool Removed;
        public BindingMemory[] Memories = System.Array.Empty<BindingMemory>();
        public CompiledBinding[] CompiledSlots = System.Array.Empty<CompiledBinding>();

        // What the compiled plan saw of the context.
        public int PlanVersion = -1;
        public int PlanCount = -1;
        public Godot.Collections.Array<ActionBinding> PlanItems;   // a copy of the handed-out list as compiled

        /// <summary>
        /// The binding's memory; a fresh one when the binding, its effective source, or its modifier or
        /// trigger lists changed (so a half-done hold or smoothing history never survives a rebind).
        /// </summary>
        public BindingMemory GetMemory(CompiledBinding compiled, out bool replaced)
        {
            int index = compiled.Index;
            var memory = Memories[index];
            replaced = false;
            if (memory == null || !memory.Matches(compiled))
            {
                replaced = memory != null;
                Memories[index] = memory = new BindingMemory
                {
                    Binding = compiled.Binding, Source = compiled.Source, ModifierRefs = compiled.Modifiers, TriggerRefs = compiled.Triggers,
                };
                memory.Ensure(compiled.Modifiers.Length, compiled.Triggers.Length);
            }
            return memory;
        }
    }

    /// <summary>One active binding, read once from its resources when the plan is compiled.</summary>
    private sealed class CompiledBinding
    {
        public ContextEntry Entry;
        public int Index;
        public ActionBinding Binding;
        public EnhancedInputAction Action;
        public InputSource Source;
        public SourceKey[] Keys;
        public ControllerFamilies Controllers;   // the controllers it reads, as the layout has them
        public InputModifier[] Modifiers;
        public InputTrigger[] Triggers;
        public bool HasTriggers;
        public float PairedTapDistance;
        public bool ClaimAbove;   // a consuming binding in a context above reads one of its channels (InputPlayer.Consumption.cs)
        public Claimant Claimant;        // as a consuming binding: its claim, or null
        public Claimant ClaimantCache;   // kept for the next build of the claimants
        public InputSource[] SourceNodes = System.Array.Empty<InputSource>();   // every source read, parts included
        public int[] SourceVersions = System.Array.Empty<int>();                // their edit counts as compiled
        public bool ListsWatched;                                               // its modifier and trigger lists are compared once a tick
    }

    private sealed class BindingMemory
    {
        public ActionBinding Binding;
        public InputSource Source;
        public InputModifier[] ModifierRefs;
        public InputTrigger[] TriggerRefs;
        public ModifierMemory[] Modifiers = System.Array.Empty<ModifierMemory>();

        public bool Matches(CompiledBinding compiled)
        {
            if (!ReferenceEquals(Binding, compiled.Binding) || !ReferenceEquals(Source, compiled.Source)) return false;
            if (ReferenceEquals(ModifierRefs, compiled.Modifiers) && ReferenceEquals(TriggerRefs, compiled.Triggers)) return true;
            if (!SameItems(ModifierRefs, compiled.Modifiers) || !SameItems(TriggerRefs, compiled.Triggers)) return false;
            ModifierRefs = compiled.Modifiers;   // same items, recompiled array
            TriggerRefs = compiled.Triggers;
            return true;
        }

        private static bool SameItems<T>(T[] a, T[] b) where T : class
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (!ReferenceEquals(a[i], b[i])) return false;
            return true;
        }
        public TriggerMemory[] Triggers = System.Array.Empty<TriggerMemory>();

        public void Ensure(int modifiers, int triggers)
        {
            EnsureArray(ref Modifiers, modifiers);
            EnsureArray(ref Triggers, triggers);
        }

        /// <summary>Forgets timers, counters and smoothing (used when the binding is suppressed).</summary>
        public void Reset()
        {
            foreach (var m in Modifiers) m?.Reset();
            foreach (var t in Triggers) t?.ResetKeepingSpent();   // an idle one-shot stays spent (TriggerMemory.Spent)
        }

        /// <summary>
        /// Set while the binding is hidden (blocked, consumed, paused). When it is shown again, input held then was held
        /// all along: its triggers start as actuated (InputPlayer.PrimeResumed), so a held key does not look freshly pressed.
        /// </summary>
        public bool Suppressed;

        /// <summary>
        /// Set while the binding's stages are cut for their nesting (InputPlayer.CutTooDeep): when they run again, input
        /// held then was held all along, as for a hidden binding shown again (no press edge, triggers primed as held).
        /// </summary>
        public bool CutForNesting;

        /// <summary>
        /// Set while the binding is refused because a stage of its failed (InputPlayer.KeepOnlyHeldClaims): it claims only
        /// the channels (exact) in <see cref="HeldClaims"/>, what it held when the failure began and still holds.
        /// </summary>
        public bool ClaimsOnlyHeld;
        public List<SourceKey> HeldClaims;

        /// <summary>Whether the binding's input was non-zero when it was last read (numeric bindings).</summary>
        public bool Held;

        /// <summary>
        /// The channels (exact) the binding had in use when last evaluated with claims above it: one claimed later was
        /// taken from it; one claimed from its press never was its own (<see cref="HadTracked"/>: known).
        /// </summary>
        public List<SourceKey> Had;
        public bool HadTracked;

        /// <summary>What a structured reading follows (a device, a finger); created on first use.</summary>
        public StructuredReadMemory Structured;

        /// <summary>The tick (plus one) the binding's structured value became actuated, 0 while it is not (<see cref="BindingOwnership.Latest"/>).</summary>
        public ulong ActuatedSince;

        /// <summary>The binding's current structured value, as its triggers see it (created on first use).</summary>
        public SampleBox Box;
    }

    private sealed class Injection
    {
        // The plain StartInjecting's continuous value (one per action, with no owner) and when it was last set.
        public bool Continuous;
        public ActionValue ContinuousValue;
        public long ContinuousSequence;
        // Handles that inject continuously (BeginInjection); null until the first.
        public List<InjectionHandle> Handles;
        // The batch the coming (or current) tick reads.
        public bool HasPeak;
        public ActionValue Peak;
        // Injected during a tick (a callback, a fire-action event): for the next tick, never cleared with this one's.
        public bool HasPending;
        public ActionValue Pending;
        // What the handles gave when the tick started: a handle begun, changed or ended during a tick counts from the next.
        private bool _tickHandles;
        private ActionValue _tickHandlesValue;
        private long _tickHandlesSequence;
        // A handle's cut-off was waiting when the tick started, its action still active: the tick sees no injected input,
        // so the activation ends canceled, and what was injected after the cut waits for the next tick (a new activation).
        private bool _heldOff;

        public bool HasHandles => Handles is { Count: > 0 };

        /// <summary>Whether something injects continuously now: the plain continuous injection or a handle.</summary>
        public bool IsHeld => Continuous || HasHandles;

        /// <summary>The tick starts: takes what the handles give for it, and holds everything off behind a handle's waiting cut.</summary>
        public void BeginTick(bool cutWaiting)
        {
            _heldOff = cutWaiting;
            _tickHandles = HasHandles;
            if (!_tickHandles) return;
            bool has = false;
            _tickHandlesValue = default;
            _tickHandlesSequence = 0;
            foreach (var handle in Handles) Combine(ref has, ref _tickHandlesValue, ref _tickHandlesSequence, handle.HeldValue, handle.Sequence);
        }

        public bool TryRead(out ActionValue value)
        {
            value = default;
            if (_heldOff) return false;
            if (Continuous || _tickHandles)
            {
                if (!_tickHandles) value = ContinuousValue;
                else if (!Continuous) value = _tickHandlesValue;
                else
                {
                    bool has = false;
                    long sequence = 0;
                    Combine(ref has, ref value, ref sequence, ContinuousValue, ContinuousSequence);
                    Combine(ref has, ref value, ref sequence, _tickHandlesValue, _tickHandlesSequence);
                }
                return true;
            }
            if (HasPeak) { value = Peak; return true; }
            return false;
        }

        /// <summary>
        /// What the continuous contributors give together now: the strongest numeric value, or the actuated structured
        /// sample set most recently (by update, not by when its contributor began; the plain injection counts too).
        /// </summary>
        public ActionValue Held()
        {
            if (!HasHandles) return ContinuousValue;
            bool has = false;
            long sequence = 0;
            ActionValue kept = default;
            if (Continuous) Combine(ref has, ref kept, ref sequence, ContinuousValue, ContinuousSequence);
            foreach (var handle in Handles) Combine(ref has, ref kept, ref sequence, handle.HeldValue, handle.Sequence);
            return kept;
        }

        /// <summary>Whether the continuous contributors give any input now.</summary>
        public bool HeldActuated => IsHeld && Held().IsActuated;

        /// <summary>Keeps the strongest numeric value of the tick, or the latest actuated structured sample.</summary>
        public void AddPeak(in ActionValue value) => Keep(ref HasPeak, ref Peak, value);

        /// <summary>Like <see cref="AddPeak"/>, for the tick after the one under way.</summary>
        public void AddPending(in ActionValue value) => Keep(ref HasPending, ref Pending, value);

        /// <summary>
        /// A cut-off made during a held-off tick with nothing left holding: this tick's batch (never read, held off) is
        /// forgotten instead of carried to the next tick, so it does not come back after the cut as a press.
        /// </summary>
        public void DropHeldOffPeak()
        {
            if (!_heldOff) return;
            HasPeak = false;
            Peak = default;
        }

        /// <summary>The tick is over: its batch is spent (unless held off), and what was injected during it is the next tick's.</summary>
        public void EndTick()
        {
            if (_heldOff && HasPeak)
            {
                // Held off: this tick's batch waits for the next, before what was injected during the tick.
                var merged = Peak;
                bool has = true;
                if (HasPending) Keep(ref has, ref merged, Pending);
                Pending = merged;
                HasPending = true;
            }
            _heldOff = false;
            HasPeak = HasPending;
            Peak = Pending;
            HasPending = false;
            Pending = default;
        }

        /// <summary>
        /// Forgets everything injected (cut off); every handle ends, and what they gave the tick under way goes too: a cut-off
        /// of everything is seen at once, not on the next tick like a handle's own change.
        /// </summary>
        public void Clear()
        {
            ClearUnowned();
            _tickHandles = false;
            _tickHandlesValue = default;
            _tickHandlesSequence = 0;
            _heldOff = false;
            if (Handles == null) return;
            foreach (var handle in Handles) handle.Ended = true;
            Handles.Clear();
        }

        /// <summary>Forgets what no handle owns: the plain continuous injection and this tick's and the next's.</summary>
        public void ClearUnowned()
        {
            Continuous = false;
            HasPeak = HasPending = false;
            Peak = Pending = default;
        }

        private static void Keep(ref bool has, ref ActionValue kept, in ActionValue value)
        {
            bool replace = !has
                || (ValueFields.IsStructured(value.Kind)
                    ? value.IsActuated || !kept.IsActuated
                    : value.Raw.LengthSquared() > kept.Raw.LengthSquared());
            if (replace) kept = value;
            has = true;
        }

        // Continuous contributors: the strongest numeric value (the later update on a tie); for a structured kind, an
        // actuated sample over one that is not, then the later update.
        private static void Combine(ref bool has, ref ActionValue kept, ref long keptSequence, in ActionValue value, long sequence)
        {
            bool replace;
            if (!has) replace = true;
            else if (ValueFields.IsStructured(value.Kind))
                replace = value.IsActuated != kept.IsActuated ? value.IsActuated : sequence > keptSequence;
            else
            {
                float a = value.Raw.LengthSquared(), b = kept.Raw.LengthSquared();
                replace = a > b || (a == b && sequence > keptSequence);
            }
            if (replace)
            {
                kept = value;
                keptSequence = sequence;
            }
            has = true;
        }
    }

    // Orders the updates of continuous contributors (newest wins among structured samples).
    [IgnoreMember]
    private long _injectionSequence;
    private readonly List<ContextEntry> _entries = new();
    private readonly List<ContextEntry> _ordered = new();
    private readonly System.Collections.Generic.Dictionary<EnhancedInputAction, ActionState> _states = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<EnhancedInputAction, ActionState> _dormantStates = new();
    private readonly List<EnhancedInputAction> _retiredActions = new();
    private readonly System.Collections.Generic.Dictionary<EnhancedInputAction, ActionProgram> _programs = new();
    private readonly List<CompiledBinding> _plan = new();
    private readonly List<ActionProgram> _planActions = new();
    [IgnoreMember]
    private int _plannedStateCount;

    private sealed class ActionProgram(EnhancedInputAction action)
    {
        public EnhancedInputAction Action { get; } = action;
        public readonly List<CompiledBinding> Bindings = new();
        public List<ActionProgram> Readers;
        public ActionState State;
        public ulong AffectedAt;
        public int PlanIndex;
        public bool CanSleep;
        public bool CanSettle;
        public bool SettledIdle;
        public bool SettledSuppressed;
        public ActionValueKind SettledKind;
    }
    [IgnoreMember]
    private bool _planDirty = true;
    [IgnoreMember]
    private InputEndReason _planChangeReason = InputEndReason.ContextRemoved;
    // Why a binding that is still bound but compiled differently (its memory replaced) is cut off: the layout switch
    // that caused the compile, else a binding change (a rebind, an edit). Set when the plan compiles.
    [IgnoreMember]
    private InputEndReason _replacedReason = InputEndReason.BindingChanged;
    // Actions a binding giving them input left the plan through (its groups are off with the control scheme, the layout
    // disables it now, its context was removed): cut off with that reason (ControlSchemeChanged, LayoutChanged,
    // BindingChanged, ContextRemoved) when they are next evaluated, unless another binding still gives them input. Never
    // a release: the input was not let go. Recorded when the plan compiles, forgotten at the end of the tick.
    private readonly System.Collections.Generic.Dictionary<EnhancedInputAction, InputEndReason> _planCuts = new();
    // Actions a removed context's binding was giving input: moved into _planCuts when the plan next compiles.
    private readonly System.Collections.Generic.Dictionary<EnhancedInputAction, InputEndReason> _removedCuts = new();
    [IgnoreMember]
    private bool _layoutSwitched;
    [IgnoreMember]
    private ulong _step;
    private readonly System.Collections.Generic.Dictionary<string, EnhancedInputAction> _actionsByName = new(StringComparer.Ordinal);
    private readonly System.Collections.Generic.Dictionary<EnhancedInputAction, Injection> _injections = new();
    private readonly System.Collections.Generic.Dictionary<EnhancedInputAction, List<ActionSubscription>> _subscriptions = new();
    private readonly System.Collections.Generic.Dictionary<string, StringName> _inputMapNames = new(StringComparer.Ordinal);
    private readonly List<EnhancedInputAction> _extraTickActions = new();
    private readonly HashSet<EnhancedInputAction> _extraTickActionSet = new();
    private readonly List<SourceKey> _keyScratch = new();

    [IgnoreMember]
    private ulong _sequence;
    [IgnoreMember]
    private ulong _tick;
    [IgnoreMember]
    private double _delta;
    [IgnoreMember]
    private bool _ticking;

    /// <summary>In its tick or dispatching its events: a change from a callback lands here.</summary>
    [IgnoreMember]
    internal bool IsBusy => _ticking || _dispatching;

    /// <summary>No action callbacks are raised (an <see cref="InputUser"/> closing from its own callback).</summary>
    [IgnoreMember]
    internal bool CallbacksSuspended;

    private List<Action> _afterStep;

    /// <summary>
    /// Runs work when the current evaluation step ends (at once when the runtime is not in a tick): a routing change
    /// made from a callback commits there, so the step in progress is never re-routed and the next step already sees it.
    /// </summary>
    internal void AfterStep(Action work)
    {
        if (!IsBusy)
        {
            work();
            return;
        }
        (_afterStep ??= new()).Add(work);
    }

    [IgnoreMember]
    private void RunAfterStep()
    {
        while (_afterStep is { Count: > 0 })
        {
            var work = _afterStep.ToArray();
            _afterStep.Clear();
            foreach (var item in work) item();
        }
    }
    [IgnoreMember]
    private bool _dispatching;
    [IgnoreMember]
    private int _blockRank = int.MaxValue;

    // Reader masking for the binding being read: its context entry, and the controllers it is limited to.
    private ContextEntry _readEntry;
    [IgnoreMember]
    private ControllerFamilies _readControllers;
    private SourceKey[] _readKeys;   // the channels of the binding being evaluated (where its press came from)
    private SourceKey[] _actionKeys; // at an action's own stage: the channels of the binding its input came from

    // ------------------------------------------------------------------
    //  Contexts
    // ------------------------------------------------------------------

    /// <summary>
    /// Activates a context with a priority (higher is evaluated first; ties go to the most recently
    /// added); without one, at the context's <see cref="EnhancedInputMappingContext.DefaultPriority"/>, as
    /// activating it by name does (an explicit 0 stays 0). Adding a context that is already active updates its
    /// priority and options (without options, to the defaults). A context added this way stays active until <see cref="ForceRemoveContext"/>, even when
    /// handles from <see cref="PushContext(EnhancedInputMappingContext, int?, ContextOptions?)"/> that share it are disposed.
    /// </summary>
    public void AddContext(EnhancedInputMappingContext context, int? priority = null, ContextOptions? options = null)
        => AddContextCore(context, PriorityOf(context, priority), options ?? default, direct: true);

    /// <summary>The priority a context is activated at: the one given, else the context's default.</summary>
    internal static int PriorityOf(EnhancedInputMappingContext context, int? priority) => priority ?? context?.DefaultPriority ?? 0;

    private ContextEntry AddContextCore(EnhancedInputMappingContext context, int priority, ContextOptions options, bool direct)
    {
        if (context == null) return null;

        var entry = FindEntry(context);
        if (entry == null)
        {
            entry = new ContextEntry { Context = context };
            _entries.Add(entry);
        }
        else
        {
            if (entry.Ignored.Count != 0)
            {
                entry.Ignored.Clear();
                _maskVersion++;
            }
        }

        entry.Priority = priority;
        entry.Options = options;
        entry.Sequence = ++_sequence;
        if (_unboundBuffers.Count != 0) KeepBuffersBoundAgain(context);
        if (direct) entry.Direct = true;
        if (_profile?.Count > 0) MigrateFormerRebindIds(new[] { context });   // former rebind ids move when the profile meets the context

        if (options.IgnoreHeldSourcesUntilReleased)
        {
            // What each binding reads: its source, and the raw inputs its triggers read themselves (a macro's steps).
            var read = new List<InputSource>();
            var visiting = new HashSet<InputSequence>();
            foreach (var binding in GetBindings(context))
            {
                read.Clear();
                visiting.Clear();
                if (GetEffectiveSource(binding, context) is { } source) read.Add(source);
                if (GetEffectiveTriggers(binding, context) is { } triggers)
                    foreach (var trigger in triggers) trigger?.CollectInputs(read, visiting);
                foreach (var input in read)
                {
                    _keyScratch.Clear();
                    input.CollectKeys(_keyScratch);
                    foreach (var key in _keyScratch)
                    {
                        var channel = Raw.PhysicalOf(key);
                        if (ReadRaw(channel, null) != Vector4.Zero && entry.Ignored.Add(channel)) _maskVersion++;
                    }
                }
            }
        }

        _planDirty = true;
        InvalidatePrompts();
        _planChangeReason = InputEndReason.ContextRemoved;
        RebuildNameIndex();
        this.EmitAndRelease(SignalName.ContextAdded, context, priority);
        return entry;
    }

    /// <summary>
    /// Deactivates a context, whoever activated it: handles from <see cref="PushContext(EnhancedInputMappingContext, int?, ContextOptions?)"/> that held it
    /// become inactive (disposing them later does nothing). Its actions finish normally on the next
    /// tick. Returns false if it was not active.
    /// </summary>
    [IgnoreMember]
    public bool ForceRemoveContext(EnhancedInputMappingContext context)
    {
        var entry = FindEntry(context);
        if (entry == null) return false;
        entry.Removed = true;
        _entries.Remove(entry);
        // A binding of it giving its action input is cut off with it (ContextRemoved), also when the action is still
        // bound in another active context and goes on being evaluated there: the input was not let go, so it is no
        // release. Applied once the change takes effect (the plan compiles).
        foreach (var memory in entry.Memories)
            if (memory is { Suppressed: false, Binding.Action: { } held } && GivesInput(memory, held))
                _removedCuts.TryAdd(held, InputEndReason.ContextRemoved);
        // The context's actions are cut off with it, and their buffered activations with them: those still bound in another
        // active context are not cut (they go on there), so their buffered activations stay.
        CollectContextBindings(context, _bindingScratch);
        if (_bindingScratch.Count != 0)
        {
            var removed = new HashSet<EnhancedInputAction>();
            foreach (var binding in _bindingScratch)
                if (binding?.Action is { } action) removed.Add(action);
            foreach (var other in _entries)
            {
                if (removed.Count == 0) break;
                CollectContextBindings(other.Context, _bindingScratch);
                foreach (var binding in _bindingScratch)
                    if (binding?.Action is { } action) removed.Remove(action);
            }
            foreach (var action in removed) ForgetBufferedWithContext(action, context);
        }
        _bindingScratch.Clear();
        _planDirty = true;
        InvalidatePrompts();
        _planChangeReason = InputEndReason.ContextRemoved;
        RebuildNameIndex();
        this.EmitAndRelease(SignalName.ContextRemoved, context);
        return true;
    }

    // Buffered activations a context removal forgot, until the change takes effect (the plan compiles): a context added
    // before then that binds the action again keeps it, as a switch (the old context out, the new one in, in one change)
    // never leaves the action unbound. The removed context added back (a restart) does not: its actions are cut off.
    private readonly System.Collections.Generic.Dictionary<EnhancedInputAction, (EnhancedInputMappingContext From, ulong Consumed, ulong Count)> _unboundBuffers = new();

    [IgnoreMember]
    private void ForgetBufferedWithContext(EnhancedInputAction action, EnhancedInputMappingContext context)
    {
        if (action == null || action.KeepBufferedWhenCanceled || !TryPeekState(action, out var state)) return;
        if (state.ConsumedActivation != state.TriggerCount) _unboundBuffers.TryAdd(action, (context, state.ConsumedActivation, state.TriggerCount));
        state.ConsumedActivation = state.TriggerCount;
    }

    [IgnoreMember]
    private void KeepBuffersBoundAgain(EnhancedInputMappingContext context)
    {
        var bindings = new List<ActionBinding>();
        CollectContextBindings(context, bindings);
        foreach (var binding in bindings)
        {
            if (binding?.Action is not { } action || !_unboundBuffers.TryGetValue(action, out var forgotten)) continue;
            if (ReferenceEquals(forgotten.From, context)) continue;
            _unboundBuffers.Remove(action);
            if (TryPeekState(action, out var state) && state.TriggerCount == forgotten.Count && state.ConsumedActivation == forgotten.Count)
                state.ConsumedActivation = forgotten.Consumed;
        }
    }

    /// <summary>Removes every context.</summary>
    [IgnoreMember]
    public void ClearAllContexts()
    {
        // A ContextRemoved handler may remove (or add) other contexts: re-check the index every time.
        for (int i = _entries.Count - 1; i >= 0; i = Math.Min(i - 1, _entries.Count - 1)) ForceRemoveContext(_entries[i].Context);
    }

    /// <summary>Whether a context is active.</summary>
    [IgnoreMember]
    public bool HasContext(EnhancedInputMappingContext context) => FindEntry(context) != null;

    /// <summary>The priority of an active context, or null.</summary>
    public int? GetContextPriority(EnhancedInputMappingContext context) => FindEntry(context)?.Priority;

    /// <summary>The active contexts in evaluation order (highest priority first).</summary>
    public List<EnhancedInputMappingContext> GetContexts()
    {
        // A separate list: this may be called from callbacks while a tick walks _ordered.
        var entries = new List<ContextEntry>(_entries);
        entries.Sort(CompareEntries);
        var result = new List<EnhancedInputMappingContext>(entries.Count);
        foreach (var entry in entries) result.Add(entry.Context);
        return result;
    }

    private static int CompareEntries(ContextEntry a, ContextEntry b)
        => a.Priority != b.Priority ? b.Priority.CompareTo(a.Priority) : b.Sequence.CompareTo(a.Sequence);

    private ContextEntry FindEntry(EnhancedInputMappingContext context)
    {
        if (context == null) return null;
        foreach (var entry in _entries)
            if (ReferenceEquals(entry.Context, context)) return entry;
        return null;
    }

    [IgnoreMember]
    private void OrderEntries()
    {
        _ordered.Clear();
        _ordered.AddRange(_entries);
        _ordered.Sort(CompareEntries);
        for (int i = 0; i < _ordered.Count; i++) _ordered[i].Rank = i;
    }

    private readonly List<ActionBinding> _bindingScratch = new();
    private readonly HashSet<EnhancedInputAction> _indexedActions = new();

    [IgnoreMember]
    private void RebuildNameIndex()
    {
        _actionsByName.Clear();
        _actionsById.Clear();
        _actionsByFormerId.Clear();
        _actionsByOwnName.Clear();
        _ambiguousActionNames.Clear();
        foreach (var entry in _entries)
        {
            CollectContextBindings(entry.Context, _bindingScratch);
            foreach (var binding in _bindingScratch) IndexAction(binding?.Action);
        }
        if (Configuration != null)
            foreach (var action in Configuration.Actions) IndexAction(action);
        _bindingScratch.Clear();
        _indexedActions.Clear();
    }

    // A user's lookup (api-proposal.md §2.3): an exact id (or former id) first, then a name; a name two actions share is
    // ambiguous. Kept beside the players' index, which takes the first match of any of them.
    private readonly System.Collections.Generic.Dictionary<string, EnhancedInputAction> _actionsById = new(StringComparer.Ordinal);
    private readonly System.Collections.Generic.Dictionary<string, EnhancedInputAction> _actionsByFormerId = new(StringComparer.Ordinal);
    private readonly System.Collections.Generic.Dictionary<string, EnhancedInputAction> _actionsByOwnName = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ambiguousActionNames = new(StringComparer.Ordinal);

    /// <summary>An action by exact id or former id, else by name; <paramref name="ambiguous"/> when that name names several.</summary>
    internal EnhancedInputAction FindActionStrict(string key, out bool ambiguous)
    {
        ambiguous = false;
        if (string.IsNullOrEmpty(key)) return null;
        // An exact id wins over a former id wherever either was indexed (InputUser.Lookup's order).
        if (_actionsById.TryGetValue(key, out var byId) || _actionsByFormerId.TryGetValue(key, out byId)) return byId;
        ambiguous = _ambiguousActionNames.Contains(key);
        return !ambiguous && _actionsByOwnName.TryGetValue(key, out var byName) ? byName : null;
    }

    [IgnoreMember]
    private void IndexAction(EnhancedInputAction action)
    {
        if (action == null || !_indexedActions.Add(action)) return;
        var id = action.Id;
        if (!string.IsNullOrEmpty(id)) _actionsById.TryAdd(id, action);
        var name = action.Name;
        if (!string.IsNullOrEmpty(name) && !_actionsByOwnName.TryAdd(name, action) && !ReferenceEquals(_actionsByOwnName[name], action))
            _ambiguousActionNames.Add(name);
        if (!string.IsNullOrEmpty(id)) _actionsByName.TryAdd(id, action);
        if (!string.IsNullOrEmpty(name) && name != id) _actionsByName.TryAdd(name, action);
        foreach (var former in action.FormerIds)
        {
            if (string.IsNullOrEmpty(former)) continue;
            _actionsByFormerId.TryAdd(former, action);
            _actionsByName.TryAdd(former, action);
        }
    }

    /// <summary>Finds an action by id, name or former id among the active contexts and the loaded configuration.</summary>
    [IgnoreMember]
    public EnhancedInputAction FindAction(string idOrName)
        => idOrName != null && _actionsByName.TryGetValue(idOrName, out var action) ? action : null;

    // ------------------------------------------------------------------
    //  Raw input
    // ------------------------------------------------------------------

    /// <summary>Whether this player listens to the device that produced <paramref name="event"/>.</summary>
    [IgnoreMember]
    public bool Accepts(InputEvent @event) => @event switch
    {
        InputEventKey or InputEventMouse => AcceptKeyboardMouse,
        InputEventJoypadButton or InputEventJoypadMotion => JoypadDevices.Count == 0 || JoypadDevices.Contains(@event.Device),
        InputEventAction => AcceptActionEvents,
        InputEventScreenTouch or InputEventScreenDrag => AcceptTouch,
        _ => false,
    };

    /// <summary>
    /// Applies an event to this player's raw state right away (tests, replays, custom routing).
    /// Returns true when a running capture took the event instead.
    /// </summary>
    [IgnoreMember]
    public bool FeedEvent(InputEvent @event) => FeedEvent(@event, IntakeStage.Direct);

    /// <summary>
    /// Applies an event as offered from one stage of Godot's input propagation. Returns true when a
    /// running capture took the event instead (it then does not reach any action).
    /// </summary>
    [IgnoreMember]
    public bool FeedEvent(InputEvent @event, IntakeStage stage)
    {
        if (@event == null || LiveInputBlocked) return false;
        if (TryCapture(@event, stage)) return true;
        RecordEvent(@event, stage);
        if (stage != IntakeStage.Unhandled)
        {
            TrackDevice(@event);
            if (_profiler != null && _profiler.Enabled && !_replayFeeding) _profiler.CountArrival(@event, Raw.Clock());
        }

        if (@event is InputEventAction actionEvent && RouteGameActionEvents)
        {
            var action = FindAction(actionEvent.Action);
            if (action != null)
            {
                bool allowed = stage switch
                {
                    IntakeStage.Early => !actionEvent.Pressed,
                    IntakeStage.Unhandled => actionEvent.Pressed,
                    _ => true,
                };
                if (allowed)
                {
                    if (!actionEvent.Pressed)
                    {
                        StopInjectingCore(action);
                        _heldByActionEvents.Remove(action);
                    }
                    else if (FromNumbers(action, Lanes.Of(actionEvent.Strength)) is { } injected)
                    {
                        StartInjectingCore(action, injected);
                        _heldByActionEvents.Add(action);
                    }
                    // The event shares the plain continuous slot, which a replay also fills with what handles held: keep
                    // what they all give together after it, so the replayed event does not end the handles' input.
                    if (IsRecording && _injections.TryGetValue(action, out var shared) && shared.HasHandles) RecordShared(action, null);
                }
            }
        }

        Raw.Apply(@event, stage);
        return false;
    }

    /// <summary>
    /// Sets a named virtual control (on-screen sticks, touch, tests). With handles holding the name
    /// (<see cref="HoldVirtualControl"/>), this is one more contributor: the control gives the strongest of them.
    /// </summary>
    [IgnoreMember]
    public void SetVirtualControl(string name, Vector4 value)
    {
        if (LiveInputBlocked || Refused(value, "SetVirtualControl")) return;
        name ??= string.Empty;
        if (_virtualHolds.Count != 0 && _virtualHolds.TryGetValue(name, out var hold))
        {
            hold.Plain = value;
            value = hold.Combined();
        }
        if (IsRecording) Record(new RecordedInput { Kind = RecordedInputKind.Virtual, Name = name, Value = value });
        Raw.Set(SourceKey.ForVirtual(name), value);
    }

    // The contributors of a virtual control that handles hold (none listed: SetVirtualControl alone writes it).
    private sealed class VirtualHold
    {
        public Vector4 Plain;   // SetVirtualControl's value, or what the control held when the first handle came
        public readonly List<VirtualControlHandle> Handles = new();

        /// <summary>The strongest contributor's value (the largest length; the earlier one on a tie).</summary>
        public Vector4 Combined()
        {
            var kept = Plain;
            foreach (var handle in Handles)
                if (handle.HeldValue.LengthSquared() > kept.LengthSquared()) kept = handle.HeldValue;
            return kept;
        }
    }

    private readonly System.Collections.Generic.Dictionary<string, VirtualHold> _virtualHolds = new();

    /// <summary>
    /// Holds a named virtual control at <paramref name="value"/> through the returned handle, until it is released or
    /// canceled. Several handles (and <see cref="SetVirtualControl(string, Vector4)"/>) can hold one name: the control gives
    /// the strongest, and one letting go leaves the others' input alone. While a replay plays, the handle comes back inactive.
    /// </summary>
    [IgnoreMember]
    internal VirtualControlHandle HoldVirtualControl(string name, Vector4 value)
    {
        name ??= string.Empty;
        var handle = new VirtualControlHandle(this, name, value);
        if (LiveInputBlocked || FiniteInput.Refuses(value, "HoldVirtualControl"))
        {
            handle.Ended = true;
            return handle;
        }
        if (!_virtualHolds.TryGetValue(name, out var hold))
            _virtualHolds[name] = hold = new VirtualHold { Plain = Raw.GetCurrent(SourceKey.ForVirtual(name)) };
        hold.Handles.Add(handle);
        WriteVirtual(name, hold.Combined());
        return handle;
    }

    /// <summary>A handle's new value; false (and nothing changes) when it no longer holds the control.</summary>
    [IgnoreMember]
    internal bool UpdateVirtualHold(VirtualControlHandle handle, Vector4 value)
    {
        if (handle.Ended || LiveInputBlocked || !_virtualHolds.TryGetValue(handle.ControlKey, out var hold)) return false;
        if (FiniteInput.Refuses(value, "VirtualControlHandle.SetValue")) return false;
        handle.HeldValue = value;
        WriteVirtual(handle.ControlKey, hold.Combined());
        return true;
    }

    /// <summary>
    /// Ends a handle's hold. The control then gives what the others (and the plain value) hold — or, when
    /// <paramref name="cut"/> is given and that is zero, it is cut off (release-based triggers do not fire).
    /// </summary>
    internal void EndVirtualHold(VirtualControlHandle handle, InputEndReason? cut)
    {
        if (handle.Ended) return;
        handle.Ended = true;
        var name = handle.ControlKey;
        if (!_virtualHolds.TryGetValue(name, out var hold)) return;
        var before = hold.Combined();
        if (!hold.Handles.Remove(handle)) return;
        if (hold.Handles.Count == 0) _virtualHolds.Remove(name);
        if (LiveInputBlocked) return;
        var left = hold.Combined();
        // Cut off when the control gave something and gives nothing now (another holder at zero does not turn the cut
        // into a release); canceling a hold that changes nothing leaves the control alone.
        if (cut is { } reason && before != Vector4.Zero && left == Vector4.Zero) Raw.Cancel(SourceKey.ForVirtual(name), reason);
        else if (left != before) WriteVirtual(name, left);
    }

    [IgnoreMember]
    private void WriteVirtual(string name, Vector4 value)
    {
        if (IsRecording) Record(new RecordedInput { Kind = RecordedInputKind.Virtual, Name = name, Value = value });
        Raw.Set(SourceKey.ForVirtual(name), value);
    }

    // Every handle on the virtual controls ends (the raw input they wrote is being cut off).
    [IgnoreMember]
    private void EndVirtualHolds(string name = null)
    {
        if (_virtualHolds.Count == 0) return;
        if (name != null)
        {
            if (_virtualHolds.Remove(name, out var one)) EndAll(one);
            return;
        }
        foreach (var hold in _virtualHolds.Values) EndAll(hold);
        _virtualHolds.Clear();

        static void EndAll(VirtualHold hold)
        {
            foreach (var handle in hold.Handles) handle.Ended = true;
            hold.Handles.Clear();
        }
    }

    /// <summary>Sets a named virtual control.</summary>
    [IgnoreMember]
    public void SetVirtualControl(string name, Vector3 value) => SetVirtualControl(name, Lanes.Of(value));

    /// <summary>Sets a named virtual control to a rotation (stored as x, y, z, w).</summary>
    [IgnoreMember]
    public void SetVirtualControl(string name, Quaternion value) => SetVirtualControl(name, Lanes.Of(value));

    /// <summary>Sets a named virtual control.</summary>
    [IgnoreMember]
    public void SetVirtualControl(string name, Vector2 value) => SetVirtualControl(name, Lanes.Of(value));

    /// <summary>Sets a named virtual control.</summary>
    [IgnoreMember]
    public void SetVirtualControl(string name, float value) => SetVirtualControl(name, Lanes.Of(value));

    /// <summary>
    /// Sets a virtual control to zero as cut off (not released): release-based triggers do not fire. Every handle holding
    /// it ends too (to let one contributor go, cancel its handle instead).
    /// </summary>
    [IgnoreMember]
    public void CancelVirtualControl(string name, InputEndReason reason = InputEndReason.Cleared)
    {
        if (LiveInputBlocked) return;
        EndVirtualHolds(name ?? string.Empty);
        Raw.Cancel(SourceKey.ForVirtual(name), reason);
    }

    /// <summary>Adds to a named virtual control for the next tick only, on top of its held value (drags, flicks).</summary>
    [IgnoreMember]
    public void AddToVirtualControl(string name, Vector4 delta)
    {
        if (LiveInputBlocked || Refused(delta, "AddToVirtualControl")) return;
        if (IsRecording) Record(new RecordedInput { Kind = RecordedInputKind.VirtualDelta, Name = name ?? string.Empty, Value = delta });
        Raw.AddVirtualDelta(name, delta);
    }

    /// <summary>Adds to a named virtual control for the next tick only.</summary>
    [IgnoreMember]
    public void AddToVirtualControl(string name, Vector3 delta) => AddToVirtualControl(name, Lanes.Of(delta));

    /// <summary>Adds to a named virtual control for the next tick only.</summary>
    [IgnoreMember]
    public void AddToVirtualControl(string name, Vector2 delta) => AddToVirtualControl(name, Lanes.Of(delta));

    /// <summary>
    /// Forgets all raw input. Held actions end on the next tick as cut off (<see cref="ActionEvents.Canceled"/>
    /// with <paramref name="reason"/>), so release-based triggers do not fire.
    /// </summary>
    [IgnoreMember]
    public void ClearRawInput(InputEndReason reason = InputEndReason.Cleared)
    {
        bool replayOwnsIt = _replay != null && !_replayFeeding && reason != InputEndReason.Replay;
        if (replayOwnsIt) return;   // live cut-offs (focus loss…) do not reach a replay
        Raw.Clear(reason, force: true);
        _heldByActionEvents.Clear();
        // Everything is cut now: a handle's cut-off still waiting for the next tick is made now with the rest (with its own
        // reason when this cut-off finds nothing else on the action to cut), and none holds input off afterwards.
        foreach (var (action, why) in _injectionCutsNextTick) _injectionCuts.TryAdd(action, why);
        _injectionCutsNextTick.Clear();
        _handleCuts.Clear();
        foreach (var state in GetAllStates()) ForgetBuffered(state.Action);
        foreach (var pair in _injections)
        {
            // Injected input is cut off like any other: its action ends canceled, with the reason.
            if (pair.Value.IsHeld || pair.Value.HasPeak || pair.Value.HasPending) _injectionCuts[pair.Key] = reason;
            pair.Value.Clear();
        }
        EndVirtualHolds();
    }

    private readonly System.Collections.Generic.Dictionary<EnhancedInputAction, InputEndReason> _injectionCuts = new();

    // Actions held by InputEventAction events (a window's game action events), so a window's input can be cut alone.
    private readonly System.Collections.Generic.HashSet<EnhancedInputAction> _heldByActionEvents = new();

    /// <summary>
    /// Cuts off what is held through polling Godot's InputMap, then stops polling (a user whose route no longer
    /// polls it).
    /// </summary>
    [IgnoreMember]
    internal void StopPollingInputMap(InputEndReason reason)
    {
        // A polled action is not in the raw state: put each one held now there (held already: no input event), then
        // cut it, so the action ends canceled rather than released when polling stops. The cuts are one input event
        // (one loss): no step sees part of a chord of polled actions let go first.
        Raw.BeginEventGroup();
        try
        {
            foreach (var (key, name) in _inputMapNames)
            {
                if (!InputMap.HasAction(name)) continue;
                float held = Input.GetActionRawStrength(name);
                if (held <= 0f) continue;
                var channel = SourceKey.ForInputMapAction(key);
                if (Raw.GetCurrent(channel).X < held && !Raw.Adopt(channel, new Vector4(held, 0f, 0f, 0f))) Raw.Set(channel, held);
                Raw.Cancel(channel, reason);
            }
        }
        finally { Raw.EndEventGroup(); }
        PollInputMap = false;
    }

    /// <summary>
    /// Cuts off what a window gave: keyboard, mouse, pen, touch and its game action events (raw and injected), as for
    /// <see cref="ClearRawInput"/> but leaving joypads, backend devices, virtual controls and the game's own injections.
    /// Game action channels are shared with InputMap polling, so a user that loses its window while polling the
    /// InputMap has polled actions cut too.
    /// </summary>
    [IgnoreMember]
    internal void ClearWindowInput(InputEndReason reason)
    {
        // The window's whole input is one loss: one input event, so no step sees its keys gone while its touches or game
        // actions are still held (a chord of a key and a game action let go of one part first).
        Raw.BeginEventGroup();
        try
        {
            Raw.ClearKeyboardMouse(reason);
            Raw.ClearTouch(reason);
            Raw.ClearInputMapActions(reason);
        }
        finally { Raw.EndEventGroup(); }
        foreach (var action in _heldByActionEvents)
        {
            if (!_injections.TryGetValue(action, out var injection)) continue;
            // The game's own handles go on holding the action: it is cut only when what is left gives no input.
            bool had = injection.Continuous || injection.HasPeak || injection.HasPending;
            injection.ClearUnowned();
            if (had && !injection.HeldActuated) _injectionCuts[action] = reason;
        }
        _heldByActionEvents.Clear();
    }

    // ------------------------------------------------------------------
    //  View helpers for modifiers
    // ------------------------------------------------------------------

    /// <summary>
    /// The viewport whose pixels pointer positions are in (for <see cref="PointerSpaceModifier"/>).
    /// Defaults to this player's own viewport; set it for split screen or a SubViewport.
    /// </summary>
    [IgnoreMember]
    public Viewport PointerViewport { get; set; }

    /// <summary>Overrides the pointer viewport's size, in pixels (tests, custom layouts).</summary>
    public Vector2? ViewportSizeOverride { get; set; }

    /// <summary>Overrides the pointer viewport's canvas transform (tests, custom layouts).</summary>
    public Transform2D? CanvasTransformOverride { get; set; }

    // ------------------------------------------------------------------
    //  Helpers
    // ------------------------------------------------------------------

    private static void EnsureArray<T>(ref T[] array, int count) where T : class, new()
    {
        if (array.Length != count)
        {
            int old = array.Length;
            System.Array.Resize(ref array, count);
            for (int i = old; i < count; i++) array[i] = new T();
        }
    }

    /// <inheritdoc/>
    public override string ToString() => $"InputPlayer {PlayerIndex}";
}
