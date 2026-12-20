using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's rebinding: rebind slots, conflicts, rebinding and
/// capturing a press, read and written through the one effective-binding resolver (§2.7). Rebinds are kept in the
/// user's profile (<see cref="InputUser.Profiles"/>). A handle under the lifecycle contract of the user's feature
/// objects: on a closed user, reads answer empty and changes throw <see cref="ObjectDisposedException"/>.
/// </summary>
[GlobalClass]
public sealed partial class InputUserRebinding : RefCounted, IUserFeature
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserRebinding() => _a = new FeatureAccess(this, null, nameof(InputUserRebinding));

    internal InputUserRebinding(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserRebinding));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => FeatureSignals;

    internal static readonly StringName[] FeatureSignals = { SignalName.BindingsChanged, SignalName.RebindCaptured, SignalName.RebindCaptureCanceled };

    internal static void Forward(InputPlayer runtime, UserState state)
    {
        runtime.BindingsChanged += () => FeatureAccess.Signaled<InputUserRebinding>(state)?.EmitBindingsChangedSignal();
        runtime.RebindCaptured += (id, source) => FeatureAccess.Signaled<InputUserRebinding>(state)?.EmitRebindCapturedSignal(id, source);
        runtime.RebindCaptureCanceled += (id, reason) => FeatureAccess.Signaled<InputUserRebinding>(state)?.EmitRebindCaptureCanceledSignal(id, reason);
        runtime.RebindCompleted += result => { if (state.IsOpen) state.RebindCompleted?.Invoke(result); };
    }

    /// <summary>Raised when the user's bindings changed: a rebind, a reset, a profile loaded.</summary>
    [Signal] public delegate void BindingsChangedEventHandler();

    /// <summary>
    /// Raised when a capture took a press for a slot: after the rebind was tried (the slot reads the press and an open
    /// session already has it as a step, unless the conflict policy refused it) and before <see cref="RebindCompleted"/>,
    /// whose result says whether it was applied. A refused press still ends the capture.
    /// </summary>
    [Signal] public delegate void RebindCapturedEventHandler(string rebindId, InputSource source);

    /// <summary>
    /// Raised when a capture ended without a press, with the status it ended with, the handle's
    /// <see cref="RebindCapture.Status"/>: <see cref="RebindCaptureStatus.Canceled"/> for a cancel key or button, its
    /// handle's <see cref="RebindCapture.Cancel"/>, <see cref="ForceCancelCapture"/> or the session it ran in ending;
    /// <see cref="RebindCaptureStatus.TimedOut"/> for its timeout; <see cref="RebindCaptureStatus.Replaced"/> for another
    /// capture beginning. The capture is already over (<see cref="CurrentCapture"/> is null, also when another capture
    /// replaces it) and its handle's status is final; the handle's own <see cref="RebindCapture.Canceled"/> follows. Not raised
    /// when the user closes (the handle's signal still is, as Canceled).
    /// </summary>
    [Signal] public delegate void RebindCaptureCanceledEventHandler(string rebindId, RebindCaptureStatus reason);

    /// <summary>Raised after every rebind, applied or not, with its result. Kept with the user; let go when it closes.</summary>
    public event Action<RebindResult> RebindCompleted
    {
        add
        {
            _a.Changing();
            _a.Live.RebindCompleted += value;
        }
        remove
        {
            if (_a.Live is { } state) state.RebindCompleted -= value;
        }
    }

    /// <summary>The user (its tombstone once closed).</summary>
    [IgnoreMember]
    public InputUser User => _a.User;

    /// <summary>
    /// Begins a rebinding session (see <see cref="InputRebindSession"/>): the rebinds made until it ends can be taken
    /// back one by one, kept, or put back all at once. With <paramref name="closeWith"/>, a settings screen, the session
    /// is canceled when that node leaves the tree, unless it was committed first.
    /// </summary>
    /// <exception cref="InvalidOperationException">A session of the user's is already open, or another user's on the
    /// profile they share.</exception>
    /// <exception cref="ObjectDisposedException">The user is closed.</exception>
    [IgnoreMember]
    [UserChange]
    public InputRebindSession BeginSession(Node closeWith = null)
    {
        _a.Changing();
        var state = _a.Live;
        if (state.RebindSession is { IsOpen: true }) throw new InvalidOperationException("A rebinding session of this user is already open: commit or cancel it first.");
        if (InputRebindSession.OpenOn(state.Runtime.Profile) is { } other)
            throw new InvalidOperationException($"Another user's rebinding session ({other.User?.Name}) is open on this user's profile, which they share: commit or cancel it first.");
        return state.RebindSession = new InputRebindSession(state, closeWith);
    }

    /// <summary>The user's open rebinding session, or null.</summary>
    [IgnoreMember]
    public InputRebindSession Session => _a.Reading != null && _a.Live.RebindSession is { IsOpen: true } session ? session : null;

    /// <summary>The rebind slots: one per rebind id in the active and registered contexts, with their default and current sources.</summary>
    [UserRead]
    [ScriptBind("get_slots", Via = nameof(ScriptGetSlots))]
    public IReadOnlyList<RebindSlot> GetSlots() => _a.Reading?.GetRebindSlots() ?? new List<RebindSlot>();

    /// <summary>One slot, or null.</summary>
    [UserRead]
    public RebindSlot GetSlot(string id) => _a.Reading?.GetRebindSlot(id);

    /// <summary>
    /// The bindings a source would conflict with in a slot (within its contexts, or every known context): those whose
    /// source is the same input, or that one press would fire together with it. A chord's main input is its last part:
    /// S and Ctrl + S conflict (pressing Ctrl + S fires S too), Ctrl alone and Ctrl + S do not, nor do Ctrl + S and
    /// Shift + S. <see cref="Rebind"/>, <see cref="RebindPart"/> and captures judge conflicts the same way.
    /// </summary>
    [UserRead]
    [ScriptBind("find_conflicts", Via = nameof(ScriptFindConflicts))]
    public IReadOnlyList<RebindConflict> FindConflicts(string id, InputSource source, ConflictScope scope = ConflictScope.SameContext)
    {
        Defined(scope, nameof(scope));
        return _a.Reading?.FindConflicts(id, source, scope) ?? new List<RebindConflict>();
    }

    /// <summary>
    /// Gives a slot a source (null clears it), handling conflicts by <paramref name="policy"/> (by default <see cref="RebindConflictPolicy.Reject"/>: a source another slot uses is not bound, and the result names the conflicts; pass <see cref="RebindConflictPolicy.Allow"/> for controls a game shares on purpose). An undefined
    /// <paramref name="policy"/> or <paramref name="scope"/> throws <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    [UserChange]
    [ScriptBind("rebind", Via = nameof(ScriptRebind))]
    public RebindResult Rebind(string id, InputSource source, RebindConflictPolicy policy = RebindConflictPolicy.Reject, ConflictScope scope = ConflictScope.SameContext)
    {
        var runtime = _a.Changing();
        Defined(policy, nameof(policy));
        Defined(scope, nameof(scope));
        return runtime.Rebind(id, source, policy, scope);
    }

    /// <summary>
    /// Gives one part of a composite slot a source (an undefined policy or scope throws, as for <see cref="Rebind"/>). The
    /// policy applies to the new part's conflicts, not to those the slot's other parts already had; a swap gives the other
    /// slot the part this one had.
    /// </summary>
    [UserChange]
    [ScriptBind("rebind_part", Via = nameof(ScriptRebindPart))]
    public RebindResult RebindPart(string id, int part, InputSource source, RebindConflictPolicy policy = RebindConflictPolicy.Reject, ConflictScope scope = ConflictScope.SameContext)
    {
        var runtime = _a.Changing();
        Defined(policy, nameof(policy));
        Defined(scope, nameof(scope));
        return runtime.RebindPart(id, part, source, policy, scope);
    }

    // An enum value cast from a number it does not name would be taken for some other choice (or for none).
    private static void Defined<T>(T value, string name) where T : struct, Enum
    {
        if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(name, value, $"Not a {typeof(T).Name}.");
    }

    // A script's number as the enum, refused as C# refuses an undefined value (the same exception and message) when the
    // enum does not define it: a number the enum cannot hold is never cut to its low bits first.
    private static T Defined<T>(long value, string name) where T : struct, Enum
    {
        foreach (var defined in Enum.GetValues<T>())
            if (Convert.ToInt64(defined, System.Globalization.CultureInfo.InvariantCulture) == value) return defined;
        throw new ArgumentOutOfRangeException(name, value, $"Not a {typeof(T).Name}.");
    }

    /// <summary>Leaves a slot without a source.</summary>
    [UserChange]
    public RebindResult Clear(string id) => _a.Changing().ClearRebind(id);

    /// <summary>Puts a slot back to its default source. False when it had none of its own.</summary>
    [IgnoreMember]
    [UserChange]
    public bool Reset(string id) => _a.Changing().ResetRebind(id);

    /// <summary>Puts every slot back to its default.</summary>
    [IgnoreMember]
    [UserChange]
    public void ResetAll() => _a.Changing().ResetAllRebinds();

    /// <summary>Lists a context's slots for rebinding even while it is not active (a settings menu).</summary>
    [IgnoreMember]
    [UserChange]
    public void RegisterContext(EnhancedInputMappingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _a.Changing().RegisterRebindContext(context);
    }

    /// <summary>Stops listing a context's slots while it is not active.</summary>
    [IgnoreMember]
    [UserChange]
    public void UnregisterContext(EnhancedInputMappingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _a.Changing().UnregisterRebindContext(context);
    }

    /// <summary>The contexts whose slots are listed: the active ones and the registered ones.</summary>
    [UserRead]
    public IReadOnlyList<EnhancedInputMappingContext> GetKnownContexts() => _a.Reading?.GetKnownContexts() ?? new List<EnhancedInputMappingContext>();

    /// <summary>
    /// Turns the user's next qualifying press into a slot's (or one part's) source, and returns the capture's handle:
    /// how it stands, what it captured, and its own <see cref="RebindCapture.Completed"/> and
    /// <see cref="RebindCapture.Canceled"/> signals. Null when the slot or part is unknown. A capture already running
    /// ends as <see cref="RebindCaptureStatus.Replaced"/>.
    /// </summary>
    [UserChange]
    [ScriptBind("begin_capture", Via = nameof(ScriptBeginCapture))]
    public RebindCapture BeginCapture(string id, CaptureOptions options = null, int part = -1)
    {
        var runtime = _a.Changing();
        if (options != null)
        {
            Defined(options.KeyMatch, nameof(options));
            Defined(options.ConflictPolicy, nameof(options));
            Defined(options.ConflictScope, nameof(options));
        }
        return runtime.BeginCapture(id, options, part);
    }

    // Like BeginCapture, without the handle: false when the slot or part is unknown. Internal since alpha 6 (tests and the
    // demo): a caller that owns no handle cannot tell its capture from a newer one.
    [UserChange]
    internal bool StartCapture(string id, CaptureOptions options = null, int part = -1) => BeginCapture(id, options, part) != null;

    /// <summary>
    /// Stops whichever capture is running, whoever began it (raises <see cref="RebindCaptureCanceled"/>). An administrative
    /// operation, for closing every settings screen at once: a screen cancels its own capture with
    /// <see cref="RebindCapture.Cancel"/> on the handle <see cref="BeginCapture"/> gave it, which never ends a newer one.
    /// </summary>
    [IgnoreMember]
    [UserChange]
    public void ForceCancelCapture() => _a.Changing().CancelCapture(RebindCaptureStatus.Canceled);

    /// <summary>
    /// The capture running now (its slot, part, countdown and status), or null when none is: the same handle
    /// <see cref="BeginCapture"/> returned to whoever began it.
    /// </summary>
    [IgnoreMember]
    public RebindCapture CurrentCapture => _a.Reading?.RunningCapture;

    // ------------------------------------------------------------------
    //  GDScript: a source is an InputSource, its text path ("key:space"), or null to clear; a policy and a scope
    //  are their enum values. Generated from the members above; the forms that take a source, the slot list and
    //  capture options go through these adapters.
    // ------------------------------------------------------------------

    // A source from GDScript: null, the resource, or its text path; an ArgumentException for anything else.
    [IgnoreMember]
    private static InputSource SourceOf(Variant source)
    {
        switch (source.VariantType)
        {
            case Variant.Type.Nil: return null;
            case Variant.Type.Object when source.AsGodotObject() is InputSource resource: return resource;
            case Variant.Type.String or Variant.Type.StringName:
                try { return InputSourcePath.Parse(source.AsString()); }
                catch (FormatException e) { throw new ArgumentException(e.Message, nameof(source), e); }
            default: throw new ArgumentException("expected an InputSource, a path or null.", nameof(source));
        }
    }

    // The slots' dictionary schema (D5): id, display_name, category, action, default_source, current_source, is_overridden.
    // Built through ScriptData (#169): the Variants it makes, and its nested collections, released before it returns (SB059).
    internal static Godot.Collections.Dictionary SlotData(RebindSlot s) => s == null ? null : new Godot.Collections.Dictionary()
        .Put("id", s.Id).Put("display_name", s.DisplayName ?? string.Empty).Put("category", s.Category ?? string.Empty).Put("action", s.Action)
        .Put("default_source", s.DefaultSource).Put("current_source", s.CurrentSource).Put("is_overridden", s.IsOverridden);

    // A conflict's schema (D5): context, binding, source, rebind_id.
    private static Godot.Collections.Dictionary ConflictData(RebindConflict c) => new Godot.Collections.Dictionary()
        .Put("context", c.Context).Put("binding", c.Binding).Put("source", c.Source).Put("rebind_id", c.RebindId ?? string.Empty);

    // A result's schema (D5): id, applied, source, previous_source, conflicts, changed_slots, failure_reason.
    internal static Godot.Collections.Dictionary ResultData(RebindResult r)
    {
        if (r == null) return null;
        var conflicts = new Godot.Collections.Array();
        foreach (var c in r.Conflicts) conflicts.AppendOwned(ConflictData(c));
        return new Godot.Collections.Dictionary()
            .Put("id", r.Id).Put("applied", r.Applied).Put("source", r.Source).Put("previous_source", r.PreviousSource)
            .PutOwned("conflicts", conflicts).Put("changed_slots", r.ChangedSlots.ToArray()).Put("failure_reason", r.FailureReason ?? string.Empty);
    }

    // get_slots: the slots as Dictionaries (SlotData).
    [IgnoreMember]
    private Godot.Collections.Array<Godot.Collections.Dictionary> ScriptGetSlots(string method)
    {
        var all = new Godot.Collections.Array<Godot.Collections.Dictionary>();
        foreach (var slot in GetSlots()) all.AppendOwned(SlotData(slot));
        return all;
    }

    // find_conflicts: the conflicts as Dictionaries (ConflictData); none for a null source.
    [IgnoreMember]
    private Godot.Collections.Array<Godot.Collections.Dictionary> ScriptFindConflicts(string id, Variant source, long scope, string method)
    {
        _ = _a.Live;   // a disposed handle throws first, whatever the arguments
        var all = new Godot.Collections.Array<Godot.Collections.Dictionary>();
        if (SourceOf(source) is not { } s)
        {
            Defined<ConflictScope>(scope, nameof(scope));   // with no source too, an undefined scope is refused as C# refuses it
            return all;
        }
        foreach (var c in FindConflicts(id, s, Defined<ConflictScope>(scope, nameof(scope)))) all.AppendOwned(ConflictData(c));
        return all;
    }

    // rebind / rebind_part: the result as a Dictionary (ResultData).
    [IgnoreMember]
    private Godot.Collections.Dictionary ScriptRebind(string id, Variant source, long policy, long scope, string method)
    {
        // As before generation: a closed user, then an undefined policy or scope, then the source path.
        _a.Changing();
        var p = Defined<RebindConflictPolicy>(policy, nameof(policy));
        var sc = Defined<ConflictScope>(scope, nameof(scope));
        return ResultData(Rebind(id, SourceOf(source), p, sc));
    }

    [IgnoreMember]
    private Godot.Collections.Dictionary ScriptRebindPart(string id, int part, Variant source, long policy, long scope, string method)
    {
        _a.Changing();
        var p = Defined<RebindConflictPolicy>(policy, nameof(policy));
        var sc = Defined<ConflictScope>(scope, nameof(scope));
        return ResultData(RebindPart(id, part, SourceOf(source), p, sc));
    }

    // begin_capture: options are null (the defaults) or a Dictionary of CaptureOptions' settings (CaptureOptionsFrom).
    [IgnoreMember]
    private RebindCapture ScriptBeginCapture(string id, Variant options, int part, string method)
    {
        if (!_a.Open(method) || !CaptureOptionsFrom(options, out var o, method)) return null;
        return BeginCapture(id, o, part);
    }

    // A GDScript callable as a capture filter. Called through the engine, as the Variant it came in: a C# Callable
    // cannot hold a script lambda, which would never be called.
    private Func<InputSource, bool> ScriptFilter(Variant callable)
    {
        var call = new Expression();
        call.Parse("filter.call(source)", new[] { "filter", "source" });
        return source =>
        {
            using var inputs = new Godot.Collections.Array { callable, source };
            var answer = call.Execute(inputs);
            if (call.HasExecuteFailed() || answer.VariantType != Variant.Type.Bool)
            {
                _a.Error("begin_capture", $"the filter must return a bool ({call.GetErrorText()}); the press is ignored.");
                return false;
            }
            return answer.AsBool();
        };
    }

    private static readonly string[] CaptureKeys =
    {
        "keyboard", "mouse", "joypad", "any_joypad", "wait_for_release", "allow_chords", "axis_threshold", "timeout_seconds",
        "key_match", "conflict_policy", "conflict_scope", "cancel_keys", "cancel_joy_buttons", "excluded_keys", "excluded_joy_buttons", "filter",
    };

    // CaptureOptions from GDScript: null for the defaults; every field checked, the first wrong one reported.
    private bool CaptureOptionsFrom(Variant options, out CaptureOptions result, string method = "begin_capture")
    {
        result = null;
        if (!_a.Options(method, options, CaptureKeys, out var d)) return false;
        if (d == null) return true;
        var o = new CaptureOptions();
        o.Keyboard = d.Bool("keyboard", o.Keyboard);
        o.Mouse = d.Bool("mouse", o.Mouse);
        o.Joypad = d.Bool("joypad", o.Joypad);
        o.AnyJoypad = d.Bool("any_joypad", o.AnyJoypad);
        o.WaitForRelease = d.Bool("wait_for_release", o.WaitForRelease);
        o.AllowChords = d.Bool("allow_chords", o.AllowChords);
        o.AxisThreshold = (float)d.Number("axis_threshold", o.AxisThreshold);
        o.TimeoutSeconds = d.Number("timeout_seconds", o.TimeoutSeconds);
        int keyMatch = d.Integer("key_match", (int)o.KeyMatch), policy = d.Integer("conflict_policy", (int)o.ConflictPolicy);
        int scope = d.Integer("conflict_scope", (int)o.ConflictScope);
        var cancelKeys = d.Get("cancel_keys", (Godot.Collections.Array)null, Variant.Type.Array);
        var cancelButtons = d.Get("cancel_joy_buttons", (Godot.Collections.Array)null, Variant.Type.Array);
        var excludedKeys = d.Get("excluded_keys", (Godot.Collections.Array)null, Variant.Type.Array);
        var excludedButtons = d.Get("excluded_joy_buttons", (Godot.Collections.Array)null, Variant.Type.Array);
        d.Get("filter", default(Callable), Variant.Type.Callable);   // checks its type
        options.AsGodotDictionary().TryGetValue("filter", out var filter);
        if (!_a.Done(method, d)) return false;
        if (!_a.Defined(method, keyMatch, out KeyMatch match) || !_a.Defined(method, policy, out RebindConflictPolicy conflictPolicy)
            || !_a.Defined(method, scope, out ConflictScope conflictScope)) return false;
        o.KeyMatch = match;
        o.ConflictPolicy = conflictPolicy;
        o.ConflictScope = conflictScope;
        if (!Codes(cancelKeys, "cancel_keys", o.CancelKeys, out var ck) || !Codes(cancelButtons, "cancel_joy_buttons", o.CancelJoyButtons, out var cb)
            || !Codes(excludedKeys, "excluded_keys", o.ExcludedKeys, out var ek) || !Codes(excludedButtons, "excluded_joy_buttons", o.ExcludedJoyButtons, out var eb))
            return false;
        o.CancelKeys = ck;
        o.CancelJoyButtons = cb;
        o.ExcludedKeys = ek;
        o.ExcludedJoyButtons = eb;
        if (filter.VariantType == Variant.Type.Callable) o.Filter = ScriptFilter(filter);
        result = o;
        return true;

        // An array of key or button codes (ints); the fallback without one.
        bool Codes<T>(Godot.Collections.Array array, string key, T[] fallback, out T[] codes) where T : struct, Enum
        {
            codes = fallback;
            if (array == null) return true;
            codes = new T[array.Count];
            for (int i = 0; i < array.Count; i++)
            {
                if (array[i].VariantType != Variant.Type.Int)
                {
                    _a.Error(method, $"\"{key}\" must be an array of {typeof(T).Name} ints, not one holding a {array[i].VariantType}.");
                    return false;
                }
                codes[i] = (T)Enum.ToObject(typeof(T), array[i].AsInt64());
            }
            return true;
        }
    }

    // The capture state read piece by piece, for the tests (CurrentCapture is the public form).
    [IgnoreMember]
    internal bool IsCapturing => _a.Reading?.IsCapturing ?? false;
    [IgnoreMember]
    internal string CaptureId => _a.Reading?.CaptureId;
    [IgnoreMember]
    internal int CapturePart => _a.Reading?.CapturePart ?? -1;
    [IgnoreMember]
    internal bool LastCaptureTimedOut => _a.Reading?.LastCaptureTimedOut ?? false;
}
