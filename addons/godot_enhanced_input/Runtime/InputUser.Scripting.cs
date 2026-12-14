using System;
using Godot;

namespace GodotEnhancedInput;

// The supported GDScript names of InputUser (api-proposal.md §5). A change on a closed user reports an error and does
// nothing, where C# throws.
public sealed partial class InputUser : IScriptActionReader, IScriptCalls
{
    /// <summary>GDScript: the user's id in its short form ("user 0.1@1"); equal for the same user, kept after close.</summary>
    public string get_id() => Id.ToString();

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

    EnhancedInputAction IScriptActionReader.ScriptAction(Variant action, string method) => A(action, method);

    ActionFacts IScriptActionReader.ScriptFacts(EnhancedInputAction action) => ValueFacts(action);

    bool IScriptCalls.ScriptRefused(string method, Exception error)
    {
        GD.PushError($"[GodotEnhancedInput] {method} on {this}: {error.Message}");
        return true;
    }

    /// <summary>GDScript: an immutable copy of the whole frame (<see cref="CaptureTick"/>). Null, with an error, from a callback during a tick.</summary>
    public InputFrameSnapshot capture_tick()
    {
        if (Live?.Runtime is { IsBusy: true })
        {
            GD.PushError("[GodotEnhancedInput] capture_tick: a tick is captured between ticks, not from a callback during one.");
            return null;
        }
        return CaptureTick();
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

    private bool Change(string method, Action work) => Try(method, () => { work(); return true; });

    private T Try<T>(string method, Func<T> work, T failed = default)
    {
        if (!Open(method)) return failed;
        try { return work(); }
        catch (Exception e) when (UserChanges.IsCallerError(e))
        {
            GD.PushError($"[GodotEnhancedInput] {method} on {this}: {e.Message}");
            return failed;
        }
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

    /// <summary>GDScript: holds a context (the resource, its id or its name) at its default priority (<see cref="PushContext(EnhancedInputMappingContext, int?, ContextOptions?)"/>).</summary>
    public ContextHandle push_context(Variant context) => Try("push_context", () => PushContext(Context(context)));

    /// <summary>
    /// GDScript: holds a context at a priority (null: its default), with options: null asks for none, a Dictionary with
    /// <c>ignore_held_sources_until_released</c> asks for exactly those (a key left out at its default, so <c>{}</c> asks
    /// for the defaults and is reported as a conflict when joining an activation with other options).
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

    // Options from GDScript: null (none asked for), or a Dictionary of known keys with bool values (exactly those options,
    // a key left out at its default: {} asks for the defaults); anything else is an ArgumentException.
    private static ContextOptions? Options(Variant options)
    {
        if (options.VariantType == Variant.Type.Nil) return null;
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

    /// <summary>GDScript: changes an active context's shared priority, for every holder (<see cref="SetContextPriority"/>). False when it is not active.</summary>
    public bool set_context_priority(Variant context, Variant priority)
        => Try("set_context_priority", () => SetContextPriority(Context(context), Priority(priority) ?? throw new ArgumentException("the priority is an int; got null.")));

    /// <summary>GDScript: an active context's priority, or null.</summary>
    public Variant get_context_priority(Variant context)
    {
        try { return GetContextPriority(Context(context)) is { } priority ? Variant.From(priority) : default(Variant); }
        catch (ArgumentException e) { GD.PushError($"[GodotEnhancedInput] get_context_priority: {e.Message}"); return default; }
    }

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
            if (ScriptReads.Events(events) is not { } flags || flags == ActionEvents.None)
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

    // ------------------------------------------------------------------
    //  Input
    // ------------------------------------------------------------------

    /// <summary>
    /// GDScript: feeds a value to an action for one tick: a bool, number, Vector2/3/4 or Quaternion, or for a pose, 2D
    /// pose, ray, touch contact or pen sample a Dictionary with the keys its getter returns (get_pose…). False, with an
    /// error, for a value the action cannot take (plain numbers for a structured action) or a user that is not open.
    /// </summary>
    public bool inject(Variant action, Variant value) => Inject(action, value, "inject");

    private bool Inject(Variant action, Variant value, string method)
    {
        var a = A(action, method);
        if (a == null || !Open(method)) return false;
        // The same reading as begin_injection's: plain numbers for a structured action are an error, not ignored.
        if (!ScriptSamples.TryValue(a, value, out var v, out var why))
        {
            GD.PushError($"[GodotEnhancedInput] {method}: {why}.");
            return false;
        }
        Inject(a, v);
        return true;
    }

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
        if (!ScriptReads.ControlNumbers(value, "set_virtual_control", out var whole, out var numbers)) return false;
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
        if (!ScriptReads.FiniteNumbers(numbers, "add_to_virtual_control")) return false;
        AddToVirtualControl(name, numbers);
        return true;
    }

    /// <summary>GDScript: cuts a virtual control off (canceled with Cleared, never released).</summary>
    public bool cancel_virtual_control(string name) => Change("cancel_virtual_control", () => CancelVirtualControl(name));

    /// <summary>
    /// GDScript: cuts a virtual control off with a reason (<see cref="CancelVirtualControl"/>): an
    /// <see cref="InputEndReason"/> as an int or by name. False, with an error, for no such reason or a closed user.
    /// </summary>
    public bool cancel_virtual_control_with_reason(string name, Variant reason)
        => ScriptReads.EndReason(reason, "cancel_virtual_control_with_reason") is { } why
           && Change("cancel_virtual_control_with_reason", () => CancelVirtualControl(name, why));

    /// <summary>
    /// GDScript: holds a named virtual control (a number, Vector2/3/4 or Quaternion) through the returned handle
    /// (<see cref="HoldVirtualControl(string, Vector4)"/>); <c>release()</c> or <c>cancel()</c> on it lets go. Null, with
    /// an error, for a wrong value or a user that is not open.
    /// </summary>
    public VirtualControlHandle hold_virtual_control(string name, Variant value)
    {
        if (!Open("hold_virtual_control")) return null;
        if (!ScriptReads.ControlNumbers(value, "hold_virtual_control", out var rotation, out var numbers)) return null;
        return HoldVirtualControl(name, rotation is { } r ? Lanes.Of(r) : numbers);
    }

    /// <summary>GDScript: cuts off everything the user holds (canceled with Cleared).</summary>
    public bool clear_input() => Change("clear_input", () => ClearInput());

    /// <summary>
    /// GDScript: cuts off everything the user holds, canceled with a reason (<see cref="ClearInput"/>): an
    /// <see cref="InputEndReason"/> as an int or by name. False, with an error, for no such reason or a closed user.
    /// </summary>
    public bool clear_input_with_reason(Variant reason)
        => ScriptReads.EndReason(reason, "clear_input_with_reason") is { } why && Change("clear_input_with_reason", () => ClearInput(why));
}
