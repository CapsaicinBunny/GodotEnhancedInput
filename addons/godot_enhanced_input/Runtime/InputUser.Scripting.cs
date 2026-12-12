using System;
using Godot;

namespace GodotEnhancedInput;

// The supported GDScript names of InputUser (api-proposal.md §5). A change on a closed user reports an error and does
// nothing, where C# throws.
public sealed partial class InputUser
{
    /// <summary>GDScript: whether the user is open.</summary>
    public bool is_open() => IsOpen;

    /// <summary>GDScript: the user's id in its short form ("user 0.1@1"); equal for the same user, kept after close.</summary>
    public string get_id() => Id.ToString();

    /// <summary>GDScript: the user's label.</summary>
    public string get_name() => Name;

    /// <summary>GDScript: sets the user's label.</summary>
    public void set_name(string name) => Name = name;

    /// <summary>GDScript: the host, or null once closed.</summary>
    public EnhancedInput get_host() => Host;

    /// <summary>GDScript: how events reach the user.</summary>
    public InputRoute get_route() => Route;

    /// <summary>
    /// GDScript: takes a new route (<see cref="SetRoute"/>). False, with an error, on a conflict (nothing changes) or
    /// on a closed user.
    /// </summary>
    public bool set_route(InputRoute route)
    {
        var conflicts = TryRoute(route, "set_route");
        if (conflicts == null) return false;
        if (conflicts.Count == 0) return true;
        GD.PushError($"[GodotEnhancedInput] set_route on {this}: {string.Join("; ", conflicts)}");
        return false;
    }

    /// <summary>
    /// GDScript: takes a new route if it conflicts with nothing (<see cref="TrySetRoute"/>), and returns the
    /// conflicts: empty on success. Null, with an error, for a route that cannot be used or a closed user.
    /// </summary>
    public Godot.Collections.Array<InputRouteConflict> try_set_route(InputRoute route) => TryRoute(route, "try_set_route");

    // try_set_route's work, its reports naming the method the script called.
    private Godot.Collections.Array<InputRouteConflict> TryRoute(InputRoute route, string method)
    {
        if (!IsOpen)
        {
            GD.PushError($"[GodotEnhancedInput] {method} on {this}: the user is not open.");
            return null;
        }
        try
        {
            TrySetRoute(route, out var conflicts);
            return new Godot.Collections.Array<InputRouteConflict>(conflicts);
        }
        catch (System.ArgumentException e)
        {
            GD.PushError($"[GodotEnhancedInput] {method} on {this}: {e.Message}");
            return null;
        }
    }

    /// <summary>GDScript: whether anything gives the user input from Godot (<see cref="HasDevices"/>).</summary>
    public bool has_devices() => HasDevices;

    /// <summary>GDScript: the devices the user owns now (<see cref="GetOwnedDevices"/>).</summary>
    public Godot.Collections.Array<InputDeviceInfo> get_owned_devices() => new(GetOwnedDevices());

    /// <summary>GDScript: the connected devices the user may read now (<see cref="GetUsableDevices"/>).</summary>
    public Godot.Collections.Array<InputDeviceInfo> get_usable_devices() => new(GetUsableDevices());

    /// <summary>GDScript: ends the user (idempotent).</summary>
    public void close() => Close();

    /// <summary>
    /// GDScript: gives the user an event at the direct intake stage (<see cref="Feed"/>). True when it was given (unlike
    /// C#, not whether a rebinding capture took it); false, with an error, on a closed user or without an event.
    /// </summary>
    public bool feed(InputEvent @event) => FeedAt(@event, (int)IntakeStage.Direct, "feed");

    /// <summary>
    /// GDScript: gives the user an event at an intake stage (<see cref="Feed"/> with its <c>stage</c>): an
    /// <see cref="IntakeStage"/> as an int (0 direct, 1 early, 2 unhandled). As <see cref="feed"/>, false with an error
    /// for no event, an unknown stage or a closed user.
    /// </summary>
    public bool feed_at_stage(InputEvent @event, int stage) => FeedAt(@event, stage, "feed_at_stage");

    private bool FeedAt(InputEvent @event, int stage, string method)
    {
        if (!Open(method)) return false;
        if (@event == null)
        {
            GD.PushError($"[GodotEnhancedInput] {method} on {this}: no event.");
            return false;
        }
        if (!Enum.IsDefined((IntakeStage)stage))
        {
            GD.PushError($"[GodotEnhancedInput] {method} on {this}: no intake stage {stage} (0 direct, 1 early, 2 unhandled).");
            return false;
        }
        Feed(@event, (IntakeStage)stage);
        return true;
    }

    // ------------------------------------------------------------------
    //  Reads (an action is the resource, its id or its name)
    // ------------------------------------------------------------------

    private EnhancedInputAction A(Variant action, string method) => ScriptReads.Action(action, FindAction, method);

    private ActionFacts F(EnhancedInputAction action) => action == null ? default : ValueFacts(action);

    /// <summary>GDScript: whether the action is triggered now.</summary>
    public bool is_triggered(Variant action) => A(action, "is_triggered") is { } a && IsTriggered(a);

    /// <summary>GDScript: whether the action's input is down now.</summary>
    public bool is_input_down(Variant action) => A(action, "is_input_down") is { } a && IsInputDown(a);

    /// <summary>GDScript: the action's input went down on the latest tick.</summary>
    public bool was_pressed(Variant action) => A(action, "was_pressed") is { } a && WasPressed(a);

    /// <summary>GDScript: the action's input was let go on the latest tick.</summary>
    public bool was_released(Variant action) => A(action, "was_released") is { } a && WasReleased(a);

    /// <summary>GDScript: the action started on the latest tick.</summary>
    public bool was_started(Variant action) => A(action, "was_started") is { } a && WasStarted(a);

    /// <summary>GDScript: the action triggered on the latest tick.</summary>
    public bool was_triggered(Variant action) => A(action, "was_triggered") is { } a && WasTriggered(a);

    /// <summary>GDScript: the action completed on the latest tick.</summary>
    public bool was_completed(Variant action) => A(action, "was_completed") is { } a && WasCompleted(a);

    /// <summary>GDScript: the action was canceled or cut off on the latest tick.</summary>
    public bool was_canceled(Variant action) => A(action, "was_canceled") is { } a && WasCanceled(a);

    /// <summary>GDScript: the action became triggered within the last <paramref name="seconds"/> and was not consumed.</summary>
    public bool has_buffered_trigger(Variant action, double seconds) => A(action, "has_buffered_trigger") is { } a && HasBufferedTrigger(a, seconds);

    /// <summary>GDScript: input buffering, once per activation (<see cref="TryConsumeBufferedTrigger"/>).</summary>
    public bool try_consume_buffered_trigger(Variant action, double within_seconds) => A(action, "try_consume_buffered_trigger") is { } a && TryConsumeBufferedTrigger(a, within_seconds);

    /// <summary>GDScript: the action's phase (0 idle, 1 ongoing, 2 triggered).</summary>
    public int get_phase(Variant action) => A(action, "get_phase") is { } a ? (int)GetPhase(a) : 0;

    /// <summary>GDScript: a copy of the action's state with the latest tick's counts and event log, as a Dictionary.</summary>
    public Godot.Collections.Dictionary get_state(Variant action)
        => A(action, "get_state") is { } a ? ScriptValues.SnapshotData(GetState(a)) : null;

    /// <summary>GDScript: an immutable copy of the whole frame (<see cref="CaptureFrame"/>). Null, with an error, from a callback during a tick.</summary>
    public InputFrameCapture capture_frame()
    {
        if (Live?.Runtime is { IsBusy: true })
        {
            GD.PushError("[GodotEnhancedInput] capture_frame: a frame is captured between ticks, not from a callback during one.");
            return null;
        }
        return CaptureFrame();
    }

    /// <summary>GDScript: <see cref="get_state"/> for every action the user holds a state for.</summary>
    public Godot.Collections.Array get_all_states()
    {
        var all = new Godot.Collections.Array();
        foreach (var snapshot in GetAllStates()) all.Add(ScriptValues.SnapshotData(snapshot));
        return all;
    }

    /// <summary>
    /// GDScript: how far the action's triggers have come (<see cref="GetTriggerProgress(EnhancedInputAction)"/>), one
    /// Dictionary per trigger: trigger, binding, context, phase, elapsed, duration, remaining, fraction, count, target.
    /// </summary>
    public Godot.Collections.Array get_trigger_progress(Variant action)
    {
        var all = new Godot.Collections.Array();
        if (A(action, "get_trigger_progress") is { } a)
            foreach (var progress in GetTriggerProgress(a)) all.Add(ScriptValues.ProgressData(progress));
        return all;
    }

    /// <summary>GDScript: <c>Read&lt;bool&gt;</c>.</summary>
    public bool get_bool(Variant action) { var a = A(action, "get_bool"); return ScriptReads.Get<bool>(a, F(a), "get_bool"); }

    /// <summary>GDScript: <c>Read&lt;float&gt;</c>.</summary>
    public float get_float(Variant action) { var a = A(action, "get_float"); return ScriptReads.Get<float>(a, F(a), "get_float"); }

    /// <summary>GDScript: <c>Read&lt;int&gt;</c> (an Enum action's option index).</summary>
    public int get_int(Variant action) { var a = A(action, "get_int"); return ScriptReads.Get<int>(a, F(a), "get_int"); }

    /// <summary>GDScript: <c>Read&lt;string&gt;</c> (an Enum action's option id).</summary>
    public string get_option_id(Variant action) { var a = A(action, "get_option_id"); return ScriptReads.Get(a, F(a), "get_option_id", string.Empty); }

    /// <summary>GDScript: <c>Read&lt;Vector2&gt;</c> (named like get_vector3 and get_vector4).</summary>
    public Vector2 get_vector2(Variant action) { var a = A(action, "get_vector2"); return ScriptReads.Get<Vector2>(a, F(a), "get_vector2"); }

    /// <summary>GDScript: <c>Read&lt;Vector3&gt;</c>.</summary>
    public Vector3 get_vector3(Variant action) { var a = A(action, "get_vector3"); return ScriptReads.Get<Vector3>(a, F(a), "get_vector3"); }

    /// <summary>GDScript: <c>Read&lt;Vector4&gt;</c>.</summary>
    public Vector4 get_vector4(Variant action) { var a = A(action, "get_vector4"); return ScriptReads.Get<Vector4>(a, F(a), "get_vector4"); }

    /// <summary>GDScript: <c>Read&lt;Quaternion&gt;</c>.</summary>
    public Quaternion get_rotation(Variant action) { var a = A(action, "get_rotation"); return ScriptReads.Get(a, F(a), "get_rotation", Quaternion.Identity); }

    /// <summary>GDScript: a Pose3D action as a Dictionary (position, rotation, velocities, tracking, transform, present, valid…).</summary>
    public Godot.Collections.Dictionary get_pose(Variant action) { var a = A(action, "get_pose"); return ScriptReads.Structured(a, F(a), ActionValueKind.Pose3D, v => ScriptValues.PoseData(v), "get_pose"); }

    /// <summary>GDScript: a Pose2D action as a Dictionary.</summary>
    public Godot.Collections.Dictionary get_pose2d(Variant action) { var a = A(action, "get_pose2d"); return ScriptReads.Structured(a, F(a), ActionValueKind.Pose2D, v => ScriptValues.Pose2DData(v), "get_pose2d"); }

    /// <summary>GDScript: a Ray3D action as a Dictionary.</summary>
    public Godot.Collections.Dictionary get_ray(Variant action) { var a = A(action, "get_ray"); return ScriptReads.Structured(a, F(a), ActionValueKind.Ray3D, v => ScriptValues.RayData(v), "get_ray"); }

    /// <summary>GDScript: a TouchContact action as a Dictionary.</summary>
    public Godot.Collections.Dictionary get_touch(Variant action) { var a = A(action, "get_touch"); return ScriptReads.Structured(a, F(a), ActionValueKind.TouchContact, v => ScriptValues.TouchData(v), "get_touch"); }

    /// <summary>GDScript: a PenSample action as a Dictionary.</summary>
    public Godot.Collections.Dictionary get_pen(Variant action) { var a = A(action, "get_pen"); return ScriptReads.Structured(a, F(a), ActionValueKind.PenSample, v => ScriptValues.PenData(v), "get_pen"); }

    /// <summary>GDScript: a Skeleton action as a Dictionary (its joints in an Array).</summary>
    public Godot.Collections.Dictionary get_skeleton(Variant action) { var a = A(action, "get_skeleton"); return ScriptReads.Structured(a, F(a), ActionValueKind.Skeleton, v => ScriptValues.SkeletonData(v), "get_skeleton"); }

    /// <summary>GDScript: a Custom action as a Dictionary (type, lanes, payload).</summary>
    public Godot.Collections.Dictionary get_custom(Variant action) { var a = A(action, "get_custom"); return ScriptReads.Structured(a, F(a), ActionValueKind.Custom, v => ScriptValues.CustomData(v), "get_custom"); }

    /// <summary>GDScript: <c>Read&lt;InputSample&gt;</c>: the value with its tracking, validity and change time.</summary>
    public Godot.Collections.Dictionary get_sample(Variant action)
    {
        var a = A(action, "get_sample");
        return ScriptValues.SampleData(a == null ? default : ScriptReads.Get<InputSample>(a, F(a), "get_sample"));
    }

    /// <summary>GDScript: whether there is a usable value of the action's kind (<c>TryRead</c>'s answer).</summary>
    public bool has_value(Variant action) { var a = A(action, "has_value"); return ScriptReads.Has(a, F(a)); }

    /// <summary>
    /// GDScript: why there is or is not a usable value of the action's kind (<c>TryRead</c>'s <see cref="ReadStatus"/>
    /// as an int: 0 value, 1 no state, 2 absent, 3 invalid). 1, with an error, for an unknown action.
    /// </summary>
    public int get_read_status(Variant action) { var a = A(action, "get_read_status"); return (int)ScriptReads.Status(a, F(a)); }

    /// <summary>GDScript: the whole value (kind, flags, four lanes) as a Dictionary.</summary>
    public Godot.Collections.Dictionary read(Variant action) => A(action, "read") is { } a ? ScriptValues.ValueData(Read(a)) : null;

    /// <summary>GDScript: the process loop's view (<see cref="Process"/>); null for a user made by <c>InputUser.new()</c>.</summary>
    public InputFrame process => Live?.Frame(InputLoop.Process);

    /// <summary>GDScript: the physics loop's view (<see cref="Physics"/>); null for a user made by <c>InputUser.new()</c>.</summary>
    public InputFrame physics => Live?.Frame(InputLoop.Physics);

    // ------------------------------------------------------------------
    //  Changes: on a closed user, an error and a neutral result
    // ------------------------------------------------------------------

    private bool Open(string method)
    {
        if (IsOpen) return true;
        GD.PushError($"[GodotEnhancedInput] {method} on {this}: the user is not open.");
        return false;
    }

    private T Try<T>(string method, Func<T> work, T failed = default)
    {
        if (!Open(method)) return failed;
        try { return work(); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            GD.PushError($"[GodotEnhancedInput] {method} on {this}: {e.Message}");
            return failed;
        }
    }

    /// <summary>GDScript: loads a configuration (<see cref="LoadConfiguration"/>). False, with an error, on a closed user.</summary>
    public bool load_configuration(EnhancedInputConfig config, bool activate_startup_contexts)
        => Try("load_configuration", () => { LoadConfiguration(config, activate_startup_contexts); return true; });

    /// <summary>GDScript: the configuration.</summary>
    public EnhancedInputConfig get_configuration() => Configuration;

    /// <summary>GDScript: an action by id or name (null, with an error, for a name that matches several).</summary>
    public EnhancedInputAction find_action(string id_or_name)
    {
        try { return FindAction(id_or_name); }
        catch (ArgumentException e) { GD.PushError($"[GodotEnhancedInput] find_action: {e.Message}"); return null; }
    }

    /// <summary>GDScript: a context by id or name (null, with an error, for a name that matches several).</summary>
    public EnhancedInputMappingContext find_context(string id_or_name)
    {
        try { return FindContext(id_or_name); }
        catch (ArgumentException e) { GD.PushError($"[GodotEnhancedInput] find_context: {e.Message}"); return null; }
    }

    // A context given as the resource, its id or its name; throws ArgumentException (reported by the callers) otherwise.
    private EnhancedInputMappingContext Context(Variant context)
    {
        if (context.VariantType == Variant.Type.Object)
            return context.AsGodotObject() as EnhancedInputMappingContext
                   ?? throw new ArgumentException("expected an EnhancedInputMappingContext, its id or its name.");
        if (context.VariantType is not (Variant.Type.String or Variant.Type.StringName))
            throw new ArgumentException($"expected an EnhancedInputMappingContext, its id or its name; got {context.VariantType}.");
        var key = context.AsString();
        return FindContext(key) ?? throw new ArgumentException($"No context \"{key}\" is active or in the configuration.");
    }

    /// <summary>GDScript: holds a context (the resource, its id or its name) at its default priority (<see cref="PushContext(EnhancedInputMappingContext, int?, ContextOptions)"/>).</summary>
    public ContextHandle push_context(Variant context) => Try("push_context", () => PushContext(Context(context)));

    /// <summary>
    /// GDScript: holds a context at a priority (null: its default), with options: null, or a Dictionary with
    /// <c>ignore_held_sources_until_released</c>.
    /// </summary>
    public ContextHandle push_context_at(Variant context, Variant priority, Variant options)
        => Try("push_context_at", () => PushContext(Context(context), Priority(priority), Options(options)));

    // A priority from GDScript: null (the context's default) or a whole number; anything else is an ArgumentException.
    private static int? Priority(Variant priority) => priority.VariantType switch
    {
        Variant.Type.Nil => null,
        Variant.Type.Int when priority.AsInt64() is >= int.MinValue and <= int.MaxValue => priority.AsInt32(),
        Variant.Type.Float when priority.AsDouble() is var d && d == Math.Floor(d) && d >= int.MinValue && d <= int.MaxValue => (int)d,
        _ => throw new ArgumentException($"a priority is a whole number or null; got {priority.VariantType} {priority}."),
    };

    private const string IgnoreHeldKey = "ignore_held_sources_until_released";

    // Options from GDScript: null, or a Dictionary of known keys with bool values; anything else is an ArgumentException.
    private static ContextOptions Options(Variant options)
    {
        if (options.VariantType == Variant.Type.Nil) return default;
        if (options.VariantType != Variant.Type.Dictionary)
            throw new ArgumentException($"options are null or a Dictionary; got {options.VariantType}.");
        var result = new ContextOptions();
        foreach (var (key, value) in options.AsGodotDictionary())
        {
            if (key.AsString() != IgnoreHeldKey)
                throw new ArgumentException($"unknown context option \"{key}\" (known: {IgnoreHeldKey}).");
            if (value.VariantType != Variant.Type.Bool)
                throw new ArgumentException($"the option {IgnoreHeldKey} is a bool; got {value.VariantType}.");
            result.IgnoreHeldSourcesUntilReleased = value.AsBool();
        }
        return result;
    }

    /// <summary>
    /// GDScript: releases a <see cref="ContextHandle"/>'s hold and holds another context in one change (other holds
    /// keep the old context active). Returns the new hold.
    /// </summary>
    public ContextHandle switch_context(ContextHandle from, Variant to) => SwitchAt(from, to, default, default, "switch_context");

    /// <summary>
    /// GDScript: <see cref="switch_context"/> with the new hold's priority (null: its default) and options (null, or a
    /// Dictionary as <see cref="push_context_at"/> takes it).
    /// </summary>
    public ContextHandle switch_context_at(ContextHandle from, Variant to, Variant priority, Variant options)
        => SwitchAt(from, to, priority, options, "switch_context_at");

    private ContextHandle SwitchAt(ContextHandle from, Variant to, Variant priority, Variant options, string method)
        => Try(method, () => SwitchContext(from, Context(to), Priority(priority), Options(options)));

    /// <summary>GDScript: ends a context's activation for every holder and holds another in one change (forceful: <see cref="ForceSwitchContext"/>). Returns the new hold.</summary>
    public ContextHandle force_switch_context(Variant from, Variant to) => ForceSwitchAt(from, to, default, default, "force_switch_context");

    /// <summary>GDScript: <see cref="force_switch_context"/> with the new hold's priority and options, as <see cref="switch_context_at"/> takes them.</summary>
    public ContextHandle force_switch_context_at(Variant from, Variant to, Variant priority, Variant options)
        => ForceSwitchAt(from, to, priority, options, "force_switch_context_at");

    private ContextHandle ForceSwitchAt(Variant from, Variant to, Variant priority, Variant options, string method)
        => Try(method, () => ForceSwitchContext(Context(from), Context(to), Priority(priority), Options(options)));

    /// <summary>GDScript: ends a context's activation for every holder, whoever pushed it (forceful: release your own handle or scope to end only yours). False when it was not active.</summary>
    public bool force_remove_context(Variant context) => Try("force_remove_context", () => ForceRemoveContext(Context(context)));

    /// <summary>GDScript: ends every context's activation, for every holder (forceful: release your own handles or scope to end only yours).</summary>
    public bool clear_all_contexts() => Try("clear_all_contexts", () => { ClearAllContexts(); return true; });

    /// <summary>GDScript: changes an active context's shared priority, for every holder (<see cref="SetContextPriority"/>). False when it is not active.</summary>
    public bool set_context_priority(Variant context, Variant priority)
        => Try("set_context_priority", () => SetContextPriority(Context(context), Priority(priority) ?? throw new ArgumentException("the priority is an int; got null.")));

    /// <summary>GDScript: the active contexts, highest priority first.</summary>
    public Godot.Collections.Array<EnhancedInputMappingContext> get_contexts() => new(Contexts);

    /// <summary>GDScript: an active context's priority, or null.</summary>
    public Variant get_context_priority(Variant context)
    {
        try { return GetContextPriority(Context(context)) is { } priority ? Variant.From(priority) : default(Variant); }
        catch (ArgumentException e) { GD.PushError($"[GodotEnhancedInput] get_context_priority: {e.Message}"); return default; }
    }

    /// <summary>GDScript: a scope of subscriptions and holds released together, and when <paramref name="owner"/> (or null) leaves the tree.</summary>
    public InputScope create_scope(Node owner) => Try("create_scope", () => CreateScope(owner));

    /// <summary>GDScript: compiles the user's bindings again after an edit in place.</summary>
    public bool refresh_bindings() => Try("refresh_bindings", () => { RefreshBindings(); return true; });

    /// <summary>GDScript: turns one action off or on.</summary>
    public bool set_action_enabled(Variant action, bool enabled)
        => A(action, "set_action_enabled") is { } a && Try("set_action_enabled", () => { SetActionEnabled(a, enabled); return true; });

    /// <summary>GDScript: whether an action is enabled.</summary>
    public bool is_action_enabled(Variant action) => A(action, "is_action_enabled") is { } a && IsActionEnabled(a);

    // ------------------------------------------------------------------
    //  Events
    // ------------------------------------------------------------------

    /// <summary>
    /// GDScript: calls <paramref name="callable"/> with each event (a Dictionary: user, action, event, phase, value,
    /// end_reason, timestamp…) of <paramref name="events"/>: a name ("triggered"), an array of names, or the flags.
    /// </summary>
    public ActionSubscription on(Variant action, Variant events, Variant callable)
    {
        // The callable's Variant is released on every path, made into a subscription or not: left to the .NET
        // finalizer, a script lambda it holds is released after GDScript shut down and ends the process.
        using (callable)
        {
            var a = A(action, "on");
            if (a == null) return null;
            if (ScriptReads.Events(events) is not { } flags || flags == ActionEvents.None || (flags & ~ActionEvents.All) != 0)
            {
                GD.PushError($"[GodotEnhancedInput] on: events must be a name (started, ongoing, triggered, completed, canceled), an array of names, or flags; got {events}.");
                return null;
            }
            return Subscribe(a, flags, callable, withArgs: true, "on");
        }
    }

    /// <summary>GDScript: calls <paramref name="callable"/> (no arguments) each time the action triggers.</summary>
    public ActionSubscription on_triggered(Variant action, Variant callable) => Subscribe(action, ActionEvents.Triggered, callable, "on_triggered");

    /// <summary>GDScript: calls <paramref name="callable"/> (no arguments) each time the action starts.</summary>
    public ActionSubscription on_started(Variant action, Variant callable) => Subscribe(action, ActionEvents.Started, callable, "on_started");

    /// <summary>GDScript: subscribes to ongoing events with a callable that takes no arguments.</summary>
    public ActionSubscription on_ongoing(Variant action, Variant callable) => Subscribe(action, ActionEvents.Ongoing, callable, "on_ongoing");

    /// <summary>GDScript: calls <paramref name="callable"/> (no arguments) each time the action completes.</summary>
    public ActionSubscription on_completed(Variant action, Variant callable) => Subscribe(action, ActionEvents.Completed, callable, "on_completed");

    /// <summary>GDScript: calls <paramref name="callable"/> (no arguments) each time the action is canceled or cut off.</summary>
    public ActionSubscription on_canceled(Variant action, Variant callable) => Subscribe(action, ActionEvents.Canceled, callable, "on_canceled");

    private ActionSubscription Subscribe(Variant action, ActionEvents events, Variant callable, string method)
    {
        using (callable) return Subscribe(A(action, method), events, callable, withArgs: false, method);
    }

    // The caller disposes the callable's Variant: the connection made here keeps the engine's own reference.
    private ActionSubscription Subscribe(EnhancedInputAction action, ActionEvents events, Variant callable, bool withArgs, string method)
    {
        if (action == null || !Open(method)) return null;
        if (callable.VariantType != Variant.Type.Callable)
        {
            GD.PushError($"[GodotEnhancedInput] {method}: expected a Callable.");
            return null;
        }
        return Live.Runtime.BindScript(action, events, callable, withArgs);
    }

    /// <summary>GDScript: ends every subscription to one action, whoever made it (forceful: release your own subscription or scope to end only yours).</summary>
    public bool unbind_all(Variant action) => A(action, "unbind_all") is { } a && Try("unbind_all", () => { UnbindAll(a); return true; });

    /// <summary>GDScript: whether the action signals are emitted.</summary>
    public bool get_emit_action_signals() => EmitActionSignals;

    /// <summary>GDScript: emit the action signals or not.</summary>
    public bool set_emit_action_signals(bool emit) => Try("set_emit_action_signals", () => { EmitActionSignals = emit; return true; });

    // ------------------------------------------------------------------
    //  Input
    // ------------------------------------------------------------------

    /// <summary>
    /// GDScript: feeds a value to an action for one tick: a bool, number, Vector2/3/4 or Quaternion, or for a pose, 2D
    /// pose, ray, touch contact or pen sample a Dictionary with the keys its getter returns (get_pose…).
    /// </summary>
    public bool inject(Variant action, Variant value) => Inject(action, value, "inject", continuous: false);

    /// <summary>GDScript: feeds a value to an action on every tick until <see cref="stop_injecting"/>.</summary>
    public bool start_injecting(Variant action, Variant value) => Inject(action, value, "start_injecting", continuous: true);

    private bool Inject(Variant action, Variant value, string method, bool continuous)
    {
        var a = A(action, method);
        if (a == null || !Open(method)) return false;
        if (value.VariantType == Variant.Type.Dictionary)
        {
            if (!ScriptSamples.TryFrom(a.ValueKind, value.AsGodotDictionary(), out var sample, out var why))
            {
                GD.PushError($"[GodotEnhancedInput] {method}: {why}.");
                return false;
            }
            if (continuous) StartInjecting(a, sample);
            else Inject(a, sample);
            return true;
        }
        if (!ScriptReads.Numbers(value, out var whole, out var numbers))
        {
            GD.PushError($"[GodotEnhancedInput] {method}: expected a bool, a number, a Vector2, Vector3, Vector4, a Quaternion or a Dictionary (a structured sample); got {value.VariantType}.");
            return false;
        }
        if (whole is { } w)
        {
            if (continuous) StartInjecting(a, w);
            else Inject(a, w);
        }
        else if (continuous) StartInjecting(a, numbers);
        else Inject(a, numbers);
        return true;
    }

    /// <summary>GDScript: stops the continuous injection start_injecting started (handles go on).</summary>
    public bool stop_injecting(Variant action) => A(action, "stop_injecting") is { } a && Try("stop_injecting", () => { StopInjecting(a); return true; });

    /// <summary>
    /// GDScript: starts a continuous injection owned by the returned handle (<see cref="BeginInjection(EnhancedInputAction, ActionValue)"/>),
    /// with a value as <see cref="inject"/> takes it; <c>release()</c> or <c>cancel()</c> on the handle ends it. Null, with
    /// an error, when the action or value is wrong or the user is not open.
    /// </summary>
    public InjectionHandle begin_injection(Variant action, Variant value)
    {
        var a = A(action, "begin_injection");
        if (a == null || !Open("begin_injection")) return null;
        if (!ScriptSamples.TryValue(a, value, out var v, out var why))
        {
            GD.PushError($"[GodotEnhancedInput] begin_injection: {why}.");
            return null;
        }
        return BeginInjection(a, v);
    }

    /// <summary>GDScript: sets a named virtual control (a number, Vector2/3/4 or Quaternion).</summary>
    public bool set_virtual_control(string name, Variant value)
    {
        if (!Open("set_virtual_control")) return false;
        if (!ScriptReads.Numbers(value, out var whole, out var numbers))
        {
            GD.PushError($"[GodotEnhancedInput] set_virtual_control: expected a number, a Vector2, Vector3, Vector4 or a Quaternion; got {value.VariantType}.");
            return false;
        }
        if (whole is { } w) SetVirtualControl(name, w);
        else SetVirtualControl(name, numbers);
        return true;
    }

    /// <summary>GDScript: adds to a virtual control for this tick only (a number, Vector2/3/4).</summary>
    public bool add_to_virtual_control(string name, Variant delta)
    {
        if (!Open("add_to_virtual_control")) return false;
        if (!ScriptReads.Numbers(delta, out var whole, out var numbers) || whole != null)
        {
            GD.PushError($"[GodotEnhancedInput] add_to_virtual_control: expected a number, a Vector2, Vector3 or Vector4; got {delta.VariantType}.");
            return false;
        }
        AddToVirtualControl(name, numbers);
        return true;
    }

    /// <summary>GDScript: cuts a virtual control off (canceled with Cleared, never released).</summary>
    public bool cancel_virtual_control(string name) => Try("cancel_virtual_control", () => { CancelVirtualControl(name); return true; });

    /// <summary>
    /// GDScript: cuts a virtual control off with a reason (<see cref="CancelVirtualControl"/>): an
    /// <see cref="InputEndReason"/> as an int or by name. False, with an error, for no such reason or a closed user.
    /// </summary>
    public bool cancel_virtual_control_with_reason(string name, Variant reason)
        => Reason(reason, "cancel_virtual_control_with_reason") is { } why
           && Try("cancel_virtual_control_with_reason", () => { CancelVirtualControl(name, why); return true; });

    private static InputEndReason? Reason(Variant reason, string method)
    {
        if (InjectionHandle.TryReason(reason, out var why)) return why;
        GD.PushError($"[GodotEnhancedInput] {method}: no end reason \"{reason}\".");
        return null;
    }

    /// <summary>
    /// GDScript: holds a named virtual control (a number, Vector2/3/4 or Quaternion) through the returned handle
    /// (<see cref="HoldVirtualControl(string, Vector4)"/>); <c>release()</c> or <c>cancel()</c> on it lets go. Null, with
    /// an error, for a wrong value or a user that is not open.
    /// </summary>
    public VirtualControlHandle hold_virtual_control(string name, Variant value)
    {
        if (!Open("hold_virtual_control")) return null;
        if (!ScriptReads.Numbers(value, out var rotation, out var numbers))
        {
            GD.PushError($"[GodotEnhancedInput] hold_virtual_control: expected a number, a Vector2, Vector3, Vector4 or a Quaternion; got {value.VariantType}.");
            return null;
        }
        return HoldVirtualControl(name, rotation is { } r ? ActionValue.FromQuaternion(r) : numbers);
    }

    /// <summary>GDScript: cuts off everything the user holds (canceled with Cleared).</summary>
    public bool clear_input() => Try("clear_input", () => { ClearInput(); return true; });

    /// <summary>
    /// GDScript: cuts off everything the user holds, canceled with a reason (<see cref="ClearInput"/>): an
    /// <see cref="InputEndReason"/> as an int or by name. False, with an error, for no such reason or a closed user.
    /// </summary>
    public bool clear_input_with_reason(Variant reason)
        => Reason(reason, "clear_input_with_reason") is { } why && Try("clear_input_with_reason", () => { ClearInput(why); return true; });
}
