using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's rebinding (api-proposal.md §2.3, module "Rebinding &amp; profiles"): rebind slots, conflicts, rebinding and
/// capturing a press, read and written through the one effective-binding resolver (§2.7). Rebinds are kept in the
/// user's profile (<see cref="InputUser.Profiles"/>). A handle under the lifecycle contract of the user's feature
/// objects: on a closed user, reads answer empty and changes throw <see cref="ObjectDisposedException"/>.
/// </summary>
[GlobalClass]
public sealed partial class InputUserRebinding : RefCounted, IUserFeature
{
    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserRebinding() => _a = new FeatureAccess(this, null, nameof(InputUserRebinding));

    internal InputUserRebinding(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserRebinding));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => FeatureSignals;

    internal static readonly StringName[] FeatureSignals = { SignalName.BindingsChanged, SignalName.RebindCaptured, SignalName.RebindCaptureCanceled };

    internal static void Forward(InputPlayer runtime, UserState state)
    {
        runtime.BindingsChanged += () => FeatureAccess.Signaled<InputUserRebinding>(state)?.EmitSignal(SignalName.BindingsChanged);
        runtime.RebindCaptured += (id, source) => FeatureAccess.Signaled<InputUserRebinding>(state)?.EmitSignal(SignalName.RebindCaptured, id, source);
        runtime.RebindCaptureCanceled += id => FeatureAccess.Signaled<InputUserRebinding>(state)?.EmitSignal(SignalName.RebindCaptureCanceled, id);
        runtime.RebindCompleted += result => { if (state.IsOpen) state.RebindCompleted?.Invoke(result); };
    }

    /// <summary>Raised when the user's bindings changed: a rebind, a reset, a profile loaded.</summary>
    [Signal] public delegate void BindingsChangedEventHandler();

    /// <summary>
    /// Raised when a capture turned a press into a slot's source: after the rebind was made (the slot reads it and an
    /// open session already has it as a step) and before <see cref="RebindCompleted"/>.
    /// </summary>
    [Signal] public delegate void RebindCapturedEventHandler(string rebindId, InputSource source);

    /// <summary>Raised when a capture was canceled (a cancel key, a timeout, its handle's <see cref="RebindCapture.Cancel"/>, another capture replacing it, or <see cref="ForceCancelCapture"/>).</summary>
    [Signal] public delegate void RebindCaptureCanceledEventHandler(string rebindId);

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
    public InputUser User => _a.User;

    /// <summary>
    /// Begins a rebinding session (see <see cref="InputRebindSession"/>): the rebinds made until it ends can be taken
    /// back one by one, kept, or put back all at once. With <paramref name="closeWith"/>, a settings screen, the session
    /// is canceled when that node leaves the tree, unless it was committed first.
    /// </summary>
    /// <exception cref="InvalidOperationException">A session of the user's is already open, or another user's on the
    /// profile they share.</exception>
    /// <exception cref="ObjectDisposedException">The user is closed.</exception>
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
    public InputRebindSession Session => _a.Reading != null && _a.Live.RebindSession is { IsOpen: true } session ? session : null;

    /// <summary>The rebind slots: one per rebind id in the active and registered contexts, with their default and current sources.</summary>
    [UserRead]
    public IReadOnlyList<RebindSlot> GetSlots() => _a.Reading?.GetRebindSlots() ?? new List<RebindSlot>();

    /// <summary>One slot, or null.</summary>
    [UserRead]
    public RebindSlot GetSlot(string id) => _a.Reading?.GetRebindSlot(id);

    /// <summary>The bindings a source would conflict with in a slot (within its contexts, or every known context).</summary>
    [UserRead]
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

    /// <summary>Leaves a slot without a source.</summary>
    [UserChange]
    public RebindResult Clear(string id) => _a.Changing().ClearRebind(id);

    /// <summary>Puts a slot back to its default source. False when it had none of its own.</summary>
    [UserChange]
    public bool Reset(string id) => _a.Changing().ResetRebind(id);

    /// <summary>Puts every slot back to its default.</summary>
    [UserChange]
    public void ResetAll() => _a.Changing().ResetAllRebinds();

    /// <summary>Lists a context's slots for rebinding even while it is not active (a settings menu).</summary>
    [UserChange]
    public void RegisterContext(EnhancedInputMappingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _a.Changing().RegisterRebindContext(context);
    }

    /// <summary>Stops listing a context's slots while it is not active.</summary>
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
    /// The source a binding reads for the user in <paramref name="context"/>: its rebind, else the layout's, else its own.
    /// A rebind is a copy of the profile's override (change it through <see cref="Rebind"/>); a source the game authored,
    /// the layout's or the binding's, is that resource itself. See also <see cref="InputUserLayouts.ResolveEffectiveBinding"/>.
    /// </summary>
    [UserRead]
    public InputSource GetEffectiveSource(ActionBinding binding, EnhancedInputMappingContext context)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(context);
        if (_a.Reading is not { } runtime) return binding.Source;
        // A profile's override is the profile's: a copy, so a change goes through SetOverride (or a rebind) and is seen.
        var source = runtime.GetEffectiveSource(binding, context, out bool fromProfile);
        return InputPlayer.HandOut(source, fromProfile);
    }

    /// <summary>
    /// Turns the user's next qualifying press into a slot's (or one part's) source, and returns the capture's handle:
    /// how it stands, what it captured, and its own <see cref="RebindCapture.Completed"/> and
    /// <see cref="RebindCapture.Canceled"/> signals. Null when the slot or part is unknown. A capture already running
    /// ends as <see cref="RebindCaptureStatus.Replaced"/>.
    /// </summary>
    [UserChange]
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
    [UserChange]
    public void ForceCancelCapture() => _a.Changing().CancelCapture();

    /// <summary>Whether a capture is running.</summary>
    public bool IsCapturing => _a.Reading?.IsCapturing ?? false;

    /// <summary>The slot a running capture is for, or null.</summary>
    public string CaptureId => _a.Reading?.CaptureId;

    /// <summary>The part a running capture is for, or −1 (the whole slot).</summary>
    public int CapturePart => _a.Reading?.CapturePart ?? -1;

    /// <summary>Whether the last capture ended because it timed out.</summary>
    public bool LastCaptureTimedOut => _a.Reading?.LastCaptureTimedOut ?? false;

    // ------------------------------------------------------------------
    //  GDScript: a source is an InputSource, its text path ("key:space"), or null to clear; a policy and a scope
    //  are their enum values
    // ------------------------------------------------------------------

    private bool Defined(int policy, int scope, string method)
        => _a.Defined(method, policy, out RebindConflictPolicy _) && _a.Defined(method, scope, out ConflictScope _);

    private InputSource Source(Variant source, string method, out bool ok)
    {
        ok = true;
        switch (source.VariantType)
        {
            case Variant.Type.Nil: return null;
            case Variant.Type.Object when source.AsGodotObject() is InputSource resource: return resource;
            case Variant.Type.String or Variant.Type.StringName:
                try { return InputSourcePath.Parse(source.AsString()); }
                catch (FormatException e) { _a.Error(method, e.Message); }
                break;
            default:
                _a.Error(method, "expected an InputSource, a path or null.");
                break;
        }
        ok = false;
        return null;
    }

    internal static Godot.Collections.Dictionary SlotData(RebindSlot s) => s == null ? null : new Godot.Collections.Dictionary
    {
        ["id"] = s.Id, ["display_name"] = s.DisplayName ?? string.Empty, ["category"] = s.Category ?? string.Empty, ["action"] = s.Action,
        ["default_source"] = s.DefaultSource, ["current_source"] = s.CurrentSource, ["is_overridden"] = s.IsOverridden,
    };

    private static Godot.Collections.Dictionary ConflictData(RebindConflict c) => new()
    {
        ["context"] = c.Context, ["binding"] = c.Binding, ["source"] = c.Source, ["rebind_id"] = c.RebindId ?? string.Empty,
    };

    private static Godot.Collections.Dictionary ResultData(RebindResult r)
    {
        if (r == null) return null;
        var conflicts = new Godot.Collections.Array();
        foreach (var c in r.Conflicts) conflicts.Add(ConflictData(c));
        return new Godot.Collections.Dictionary
        {
            ["id"] = r.Id, ["applied"] = r.Applied, ["source"] = r.Source, ["previous_source"] = r.PreviousSource,
            ["conflicts"] = conflicts, ["changed_slots"] = r.ChangedSlots.ToArray(), ["failure_reason"] = r.FailureReason ?? string.Empty,
        };
    }

    /// <summary>GDScript: the user.</summary>
    [UserRead]
    public InputUser get_user() => User;

    /// <summary>GDScript: begins a rebinding session (<paramref name="close_with"/>: a node whose leaving the tree cancels it, or null). Null, with an error, while one is open (the user's, or another user's on a profile they share).</summary>
    [UserChange]
    public InputRebindSession begin_session(Node close_with)
    {
        if (!_a.Open("begin_session")) return null;
        if (Session != null || InputRebindSession.OpenOn(_a.Live.Runtime.Profile) != null)
        {
            _a.Error("begin_session", "a session is already open on this user or its profile; commit or cancel it first.");
            return null;
        }
        return _a.Answer("begin_session", () => BeginSession(close_with), null);
    }

    /// <summary>GDScript: the open rebinding session, or null.</summary>
    [UserRead]
    public InputRebindSession get_session() => Session;

    /// <summary>GDScript: the slots, as Dictionaries (id, display_name, category, action, default_source, current_source, is_overridden).</summary>
    [UserRead]
    public Godot.Collections.Array<Godot.Collections.Dictionary> get_slots()
    {
        var all = new Godot.Collections.Array<Godot.Collections.Dictionary>();
        foreach (var slot in GetSlots()) all.Add(SlotData(slot));
        return all;
    }

    /// <summary>GDScript: one slot, or null.</summary>
    [UserRead]
    public Godot.Collections.Dictionary get_slot(string id) => SlotData(GetSlot(id));

    /// <summary>GDScript: the conflicts a source would have in a slot (<paramref name="scope"/>: 0 its contexts, 1 every known one).</summary>
    [UserRead]
    public Godot.Collections.Array<Godot.Collections.Dictionary> find_conflicts(string id, Variant source, int scope)
    {
        _ = _a.Live;   // a disposed handle throws first, whatever the arguments
        var all = new Godot.Collections.Array<Godot.Collections.Dictionary>();
        var s = Source(source, "find_conflicts", out bool ok);
        if (!ok || s == null || !Defined(0, scope, "find_conflicts")) return all;
        foreach (var c in FindConflicts(id, s, (ConflictScope)scope)) all.Add(ConflictData(c));
        return all;
    }

    /// <summary>GDScript: gives a slot a source (null clears it); <paramref name="policy"/> is a <see cref="RebindConflictPolicy"/>. The result as a Dictionary, or null with an error.</summary>
    [UserChange]
    public Godot.Collections.Dictionary rebind(string id, Variant source, int policy, int scope)
    {
        if (!_a.Open("rebind") || !Defined(policy, scope, "rebind")) return null;
        var s = Source(source, "rebind", out bool ok);
        return ok ? _a.Answer("rebind", () => ResultData(Rebind(id, s, (RebindConflictPolicy)policy, (ConflictScope)scope)), null) : null;
    }

    /// <summary>GDScript: gives one part of a composite slot a source.</summary>
    [UserChange]
    public Godot.Collections.Dictionary rebind_part(string id, int part, Variant source, int policy, int scope)
    {
        if (!_a.Open("rebind_part") || !Defined(policy, scope, "rebind_part")) return null;
        var s = Source(source, "rebind_part", out bool ok);
        return ok ? _a.Answer("rebind_part", () => ResultData(RebindPart(id, part, s, (RebindConflictPolicy)policy, (ConflictScope)scope)), null) : null;
    }

    /// <summary>GDScript: leaves a slot without a source.</summary>
    [UserChange]
    public Godot.Collections.Dictionary clear(string id) => _a.Answer("clear", () => ResultData(Clear(id)), null);

    /// <summary>GDScript: puts a slot back to its default.</summary>
    [UserChange]
    public bool reset(string id) => _a.Answer("reset", () => Reset(id), false);

    /// <summary>GDScript: puts every slot back to its default.</summary>
    [UserChange]
    public bool reset_all() => _a.Change("reset_all", ResetAll);

    /// <summary>GDScript: lists a context's slots while it is not active.</summary>
    [UserChange]
    public bool register_context(Variant context)
        => _a.ChangeContext("register_context", context, RegisterContext);

    /// <summary>GDScript: stops listing a context's slots while it is not active.</summary>
    [UserChange]
    public bool unregister_context(Variant context)
        => _a.ChangeContext("unregister_context", context, UnregisterContext);

    /// <summary>GDScript: the contexts whose slots are listed.</summary>
    [UserRead]
    public Godot.Collections.Array<EnhancedInputMappingContext> get_known_contexts() => new(GetKnownContexts());

    /// <summary>GDScript: the source a binding reads in a context.</summary>
    [UserRead]
    public InputSource get_effective_source(ActionBinding binding, Variant context)
        => _a.Binding(binding, context, "get_effective_source", out var c) ? GetEffectiveSource(binding, c) : null;

    /// <summary>
    /// GDScript: <see cref="BeginCapture"/>: captures the next press for a slot (<paramref name="part"/> −1: the whole slot) and returns the capture's handle. Options: null (the
    /// defaults), or a Dictionary with any of <see cref="CaptureOptions"/>' settings: keyboard, mouse, joypad, any_joypad,
    /// wait_for_release, allow_chords (bools); axis_threshold, timeout_seconds (numbers); key_match (a
    /// <see cref="KeyMatch"/>), conflict_policy (a <see cref="RebindConflictPolicy"/>), conflict_scope (a
    /// <see cref="ConflictScope"/>), as ints; cancel_keys, excluded_keys (arrays of <see cref="Key"/> ints),
    /// cancel_joy_buttons, excluded_joy_buttons (arrays of <see cref="JoyButton"/> ints); filter (a Callable taking the
    /// captured InputSource and returning whether to use it). Null when the slot or part is unknown, and, with an error,
    /// on a closed user, for another key or a value of the wrong type.
    /// </summary>
    [UserChange]
    public RebindCapture begin_capture(string id, Variant options, int part)
    {
        if (!_a.Open("begin_capture") || !CaptureOptionsFrom(options, out var o, "begin_capture")) return null;
        return _a.Answer("begin_capture", () => BeginCapture(id, o, part), null);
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

    /// <summary>GDScript: stops whichever capture is running, whoever began it (<see cref="ForceCancelCapture"/>).</summary>
    [UserChange]
    public bool force_cancel_capture() => _a.Change("force_cancel_capture", ForceCancelCapture);

    /// <summary>GDScript: whether a capture is running.</summary>
    [UserRead]
    public bool is_capturing() => IsCapturing;

    /// <summary>GDScript: the slot a running capture is for, or "".</summary>
    [UserRead]
    public string get_capture_id() => CaptureId ?? string.Empty;

    /// <summary>GDScript: the part a running capture is for, or −1.</summary>
    [UserRead]
    public int get_capture_part() => CapturePart;

    /// <summary>GDScript: whether the last capture timed out.</summary>
    [UserRead]
    public bool get_last_capture_timed_out() => LastCaptureTimedOut;
}
