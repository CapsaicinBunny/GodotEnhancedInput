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
        InputUserRebinding Open() => state.IsOpen ? state.ExistingFeature<InputUserRebinding>() : null;
        runtime.BindingsChanged += () => Open()?.EmitSignal(SignalName.BindingsChanged);
        runtime.RebindCaptured += (id, source) => Open()?.EmitSignal(SignalName.RebindCaptured, id, source);
        runtime.RebindCaptureCanceled += id => Open()?.EmitSignal(SignalName.RebindCaptureCanceled, id);
        runtime.RebindCompleted += result => { if (state.IsOpen) state.RebindCompleted?.Invoke(result); };
    }

    /// <summary>Raised when the user's bindings changed: a rebind, a reset, a profile loaded.</summary>
    [Signal] public delegate void BindingsChangedEventHandler();

    /// <summary>Raised when a capture turned a press into a slot's source.</summary>
    [Signal] public delegate void RebindCapturedEventHandler(string rebindId, InputSource source);

    /// <summary>Raised when a capture was canceled (a cancel key, a timeout, <see cref="CancelCapture"/>).</summary>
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
        => _a.Reading?.FindConflicts(id, source, scope) ?? new List<RebindConflict>();

    /// <summary>Gives a slot a source (null clears it), handling conflicts by <paramref name="policy"/>.</summary>
    [UserChange]
    public RebindResult Rebind(string id, InputSource source, RebindConflictPolicy policy = RebindConflictPolicy.Allow, ConflictScope scope = ConflictScope.SameContext)
        => _a.Changing().Rebind(id, source, policy, scope);

    /// <summary>Gives one part of a composite slot a source.</summary>
    [UserChange]
    public RebindResult RebindPart(string id, int part, InputSource source, RebindConflictPolicy policy = RebindConflictPolicy.Allow, ConflictScope scope = ConflictScope.SameContext)
        => _a.Changing().RebindPart(id, part, source, policy, scope);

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

    /// <summary>The source a binding reads for the user in <paramref name="context"/>: its rebind, else the layout's, else its own.</summary>
    [UserRead]
    public InputSource GetEffectiveSource(ActionBinding binding, EnhancedInputMappingContext context)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(context);
        if (_a.Reading is not { } runtime) return binding.Source;
        var source = runtime.GetEffectiveSource(binding, context);
        // A profile's override is the profile's: a copy, so a change goes through SetOverride (or a rebind) and is seen.
        return source == null || ReferenceEquals(source, binding.Source) ? source : (InputSource)source.Duplicate();
    }

    /// <summary>Turns the user's next qualifying press into a slot's (or one part's) source. False when the slot is unknown.</summary>
    [UserChange]
    public bool StartCapture(string id, CaptureOptions options = null, int part = -1) => _a.Changing().StartCapture(id, options, part);

    /// <summary>Stops a running capture (raises <see cref="RebindCaptureCanceled"/>).</summary>
    [UserChange]
    public void CancelCapture() => _a.Changing().CancelCapture();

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

    private static bool Defined(int policy, int scope, string method)
    {
        if (Enum.IsDefined(typeof(RebindConflictPolicy), policy) && Enum.IsDefined(typeof(ConflictScope), scope)) return true;
        GD.PushError($"[GodotEnhancedInput] rebinding.{method}: no conflict policy {policy} or conflict scope {scope}.");
        return false;
    }

    private static InputSource Source(Variant source, string method, out bool ok)
    {
        ok = true;
        switch (source.VariantType)
        {
            case Variant.Type.Nil: return null;
            case Variant.Type.Object when source.AsGodotObject() is InputSource resource: return resource;
            case Variant.Type.String or Variant.Type.StringName:
                try { return InputSourcePath.Parse(source.AsString()); }
                catch (FormatException e) { GD.PushError($"[GodotEnhancedInput] rebinding.{method}: {e.Message}"); }
                break;
            default:
                GD.PushError($"[GodotEnhancedInput] rebinding.{method}: expected an InputSource, a path or null.");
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
            GD.PushError("[GodotEnhancedInput] rebinding.begin_session: a session is already open on this user or its profile; commit or cancel it first.");
            return null;
        }
        return BeginSession(close_with);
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
        return ok ? ResultData(Rebind(id, s, (RebindConflictPolicy)policy, (ConflictScope)scope)) : null;
    }

    /// <summary>GDScript: gives one part of a composite slot a source.</summary>
    [UserChange]
    public Godot.Collections.Dictionary rebind_part(string id, int part, Variant source, int policy, int scope)
    {
        if (!_a.Open("rebind_part") || !Defined(policy, scope, "rebind_part")) return null;
        var s = Source(source, "rebind_part", out bool ok);
        return ok ? ResultData(RebindPart(id, part, s, (RebindConflictPolicy)policy, (ConflictScope)scope)) : null;
    }

    /// <summary>GDScript: leaves a slot without a source.</summary>
    [UserChange]
    public Godot.Collections.Dictionary clear(string id) => _a.Open("clear") ? ResultData(Clear(id)) : null;

    /// <summary>GDScript: puts a slot back to its default.</summary>
    [UserChange]
    public bool reset(string id) => _a.Open("reset") && Reset(id);

    /// <summary>GDScript: puts every slot back to its default.</summary>
    [UserChange]
    public bool reset_all()
    {
        if (!_a.Open("reset_all")) return false;
        ResetAll();
        return true;
    }

    /// <summary>GDScript: lists a context's slots while it is not active.</summary>
    [UserChange]
    public bool register_context(Variant context)
    {
        if (!_a.Open("register_context") || _a.Context(context, "register_context") is not { } c) return false;
        RegisterContext(c);
        return true;
    }

    /// <summary>GDScript: stops listing a context's slots while it is not active.</summary>
    [UserChange]
    public bool unregister_context(Variant context)
    {
        if (!_a.Open("unregister_context") || _a.Context(context, "unregister_context") is not { } c) return false;
        UnregisterContext(c);
        return true;
    }

    /// <summary>GDScript: the contexts whose slots are listed.</summary>
    [UserRead]
    public Godot.Collections.Array<EnhancedInputMappingContext> get_known_contexts() => new(GetKnownContexts());

    /// <summary>GDScript: the source a binding reads in a context.</summary>
    [UserRead]
    public InputSource get_effective_source(ActionBinding binding, Variant context)
    {
        var c = _a.Context(context, "get_effective_source");
        if (binding == null) GD.PushError("[GodotEnhancedInput] rebinding.get_effective_source: no binding.");
        return binding != null && c != null ? GetEffectiveSource(binding, c) : null;
    }

    /// <summary>
    /// GDScript: captures the next press for a slot (<paramref name="part"/> −1: the whole slot). Options: null, or a
    /// Dictionary with keyboard, mouse, joypad, any_joypad (bools) and axis_threshold.
    /// </summary>
    [UserChange]
    public bool start_capture(string id, Variant options, int part)
    {
        if (!_a.Open("start_capture")) return false;
        CaptureOptions o = null;
        if (options.VariantType == Variant.Type.Dictionary)
        {
            var d = options.AsGodotDictionary();
            o = new CaptureOptions();
            if (d.TryGetValue("keyboard", out var v)) o.Keyboard = v.AsBool();
            if (d.TryGetValue("mouse", out v)) o.Mouse = v.AsBool();
            if (d.TryGetValue("joypad", out v)) o.Joypad = v.AsBool();
            if (d.TryGetValue("any_joypad", out v)) o.AnyJoypad = v.AsBool();
            if (d.TryGetValue("axis_threshold", out v)) o.AxisThreshold = (float)v.AsDouble();
        }
        return StartCapture(id, o, part);
    }

    /// <summary>GDScript: stops a running capture.</summary>
    [UserChange]
    public bool cancel_capture()
    {
        if (!_a.Open("cancel_capture")) return false;
        CancelCapture();
        return true;
    }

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
