using System;
using Godot;

namespace GodotEnhancedInput;

// The supported GDScript names of InputUser (api-proposal.md §5). A change on a closed user reports an error and does
// nothing, where C# throws.
public sealed partial class InputUser : IScriptActionReader, IScriptCalls
{
    // try_set_route (Via, D13: C# answers the conflicts through an out parameter): takes the route if it conflicts with
    // nothing and returns the conflicts, empty on success; null, with an error, for a route that cannot be used or a
    // closed user.
    [IgnoreMember]
    private Godot.Collections.Array<InputRouteConflict> ScriptTrySetRoute(InputRoute route, string method)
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

    // feed / feed_at_stage: gives the user an event at the direct intake stage, or at a stage given as an int (0 direct,
    // 1 early, 2 unhandled). True when it was given (unlike C#, not whether a rebinding capture took it); false, with an
    // error, on a closed user, without an event or for an unknown stage. Pending the owner: a recorded discrepancy.
    [IgnoreMember]
    private bool ScriptFeed(InputEvent @event, string method) => FeedAt(@event, (int)IntakeStage.Direct, method);

    [IgnoreMember]
    private bool ScriptFeedAtStage(InputEvent @event, long stage, string method) => FeedAt(@event, stage, method);

    [IgnoreMember]
    private bool FeedAt(InputEvent @event, long stage, string method)
    {
        if (!Open(method)) return false;
        if (@event == null)
        {
            GD.PushError($"[GodotEnhancedInput] {method} on {this}: no event.");
            return false;
        }
        if (stage is < (long)IntakeStage.Direct or > (long)IntakeStage.Unhandled)   // the long itself: never cut to its low bits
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

    [IgnoreMember]
    private EnhancedInputAction A(Variant action, string method) => ScriptReads.Action(action, FindAction, method);

    EnhancedInputAction IScriptActionReader.ScriptAction(Variant action, string method) => A(action, method);

    ActionFacts IScriptActionReader.ScriptFacts(EnhancedInputAction action) => ValueFacts(action);

    bool IScriptCalls.ScriptRefused(string method, Exception error)
    {
        GD.PushError($"[GodotEnhancedInput] {method} on {this}: {error.Message}");
        return true;
    }

    // process / physics: the user's frames of a loop (null for a user with no runtime; C# throws: a recorded
    // discrepancy, pending the owner).
    [IgnoreMember]
    private InputFrame ScriptProcess(string method) => Live?.Frame(InputLoop.Process);

    [IgnoreMember]
    private InputFrame ScriptPhysics(string method) => Live?.Frame(InputLoop.Physics);

    // ------------------------------------------------------------------
    //  Changes: on a closed user, an error and a neutral result
    // ------------------------------------------------------------------

    [IgnoreMember]
    private bool Open(string method)
    {
        if (IsOpen) return true;
        GD.PushError($"[GodotEnhancedInput] {method} on {this}: the user is not open.");
        return false;
    }

    // A context given as the resource, its id or its name (the converter of every context parameter, [ScriptParameter]):
    // throws ArgumentException, which the binding reports, otherwise. Every context parameter but a query's is a change,
    // refused first on a user that is not open, as the hand-written forms did.
    [IgnoreMember]
    private EnhancedInputMappingContext ScriptContext(Variant context)
    {
        if (!IsOpen) throw new InvalidOperationException("the user is not open.");
        return ScriptFindContext(context);
    }

    // get_context_priority (Via): a query, answered on a closed user as C# answers it (null), as before generation.
    [IgnoreMember]
    private int? ScriptGetContextPriority(Variant context, string method) => GetContextPriority(ScriptFindContext(context));

    [IgnoreMember]
    private EnhancedInputMappingContext ScriptFindContext(Variant context)
    {
        if (context.VariantType == Variant.Type.Object)
            return context.AsGodotObject() as EnhancedInputMappingContext
                   ?? throw new ArgumentException("expected an EnhancedInputMappingContext, its id or its name.");
        if (context.VariantType is not (Variant.Type.String or Variant.Type.StringName))
            throw new ArgumentException($"expected an EnhancedInputMappingContext, its id or its name; got {context.VariantType}.");
        var key = context.AsString();
        return FindContext(key) ?? throw new ArgumentException($"No context \"{key}\" is active or in the configuration.");
    }

    // set_context_priority (Via): the priority is a script Variant as push_context_at takes it, here a whole number
    // (null is refused), not an int a script's null or float would silently become.
    [IgnoreMember]
    private bool ScriptSetContextPriority(Variant context, Variant priority, string method)
        => SetContextPriority(ScriptContext(context), ScriptReads.Priority(priority) ?? throw new ArgumentException("the priority is an int; got null."));

    // ------------------------------------------------------------------
    //  Events (Via, D13): a script Callable is connected through the runtime's script binding (BindScript), which
    //  keeps the engine's own reference to it, not wrapped in a C# delegate.
    // ------------------------------------------------------------------

    // on: calls the callable with each event (a Dictionary: user, action, event, phase, value, end_reason, timestamp…)
    // of events: a name ("triggered"), an array of names, or the flags.
    [IgnoreMember]
    private ActionSubscription ScriptOn(Variant action, Variant events, Variant callable, string method)
    {
        // The callable's Variant is released on every path, made into a subscription or not: left to the .NET
        // finalizer, a script lambda it holds is released after GDScript shut down and ends the process.
        using (callable)
        {
            var a = A(action, method);
            if (a == null) return null;
            if (ScriptReads.Events(events) is not { } flags || flags == ActionEvents.None)
            {
                GD.PushError($"[GodotEnhancedInput] {method}: events must be a name (started, ongoing, triggered, completed, canceled), an array of names, or flags; got {events}.");
                return null;
            }
            return Subscribe(a, flags, callable, withArgs: true, method);
        }
    }

    // on_triggered, on_started…: calls the callable (no arguments) for each event of one kind.
    [IgnoreMember]
    private ActionSubscription ScriptOnTriggered(Variant action, Variant callable, string method) => Subscribe(action, ActionEvents.Triggered, callable, method);

    [IgnoreMember]
    private ActionSubscription ScriptOnStarted(Variant action, Variant callable, string method) => Subscribe(action, ActionEvents.Started, callable, method);

    [IgnoreMember]
    private ActionSubscription ScriptOnOngoing(Variant action, Variant callable, string method) => Subscribe(action, ActionEvents.Ongoing, callable, method);

    [IgnoreMember]
    private ActionSubscription ScriptOnCompleted(Variant action, Variant callable, string method) => Subscribe(action, ActionEvents.Completed, callable, method);

    [IgnoreMember]
    private ActionSubscription ScriptOnCanceled(Variant action, Variant callable, string method) => Subscribe(action, ActionEvents.Canceled, callable, method);

    [IgnoreMember]
    private ActionSubscription Subscribe(Variant action, ActionEvents events, Variant callable, string method)
    {
        using (callable) return Subscribe(A(action, method), events, callable, withArgs: false, method);
    }

    // The caller disposes the callable's Variant: the connection made here keeps the engine's own reference.
    [IgnoreMember]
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
    //  Input (Via): a script value is one Variant, read by the action's kind or as a control's numbers, where C# has
    //  one overload per value type
    // ------------------------------------------------------------------

    // inject: a bool, number, Vector2/3/4 or Quaternion, or for a pose, 2D pose, ray, touch contact or pen sample a
    // Dictionary with the keys its getter returns (get_pose…). False, with an error, for a value the action cannot take
    // (plain numbers for a structured action) or a user that is not open.
    [IgnoreMember]
    private bool ScriptInject(Variant action, Variant value, string method)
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

    // begin_injection: a value as inject takes it. Null, with an error, when the action or value is wrong or the user
    // is not open.
    [IgnoreMember]
    private InjectionHandle ScriptBeginInjection(Variant action, Variant value, string method)
    {
        var a = A(action, method);
        if (a == null || !Open(method)) return null;
        if (!ScriptSamples.TryValue(a, value, out var v, out var why))
        {
            GD.PushError($"[GodotEnhancedInput] {method}: {why}.");
            return null;
        }
        return BeginInjection(a, v);
    }

    // set_virtual_control: a number, Vector2/3/4 or Quaternion.
    [IgnoreMember]
    private bool ScriptSetVirtualControl(string name, Variant value, string method)
    {
        if (!Open(method)) return false;
        if (!ScriptReads.ControlNumbers(value, method, out var whole, out var numbers)) return false;
        if (whole is { } w) SetVirtualControl(name, w);
        else SetVirtualControl(name, numbers);
        return true;
    }

    // add_to_virtual_control: a number, Vector2/3/4, for this tick only.
    [IgnoreMember]
    private bool ScriptAddToVirtualControl(string name, Variant delta, string method)
    {
        if (!Open(method)) return false;
        if (!ScriptReads.Numbers(delta, out var whole, out var numbers) || whole != null)
        {
            GD.PushError($"[GodotEnhancedInput] {method}: expected a number, a Vector2, Vector3 or Vector4; got {delta.VariantType}.");
            return false;
        }
        if (!ScriptReads.FiniteNumbers(numbers, method)) return false;
        AddToVirtualControl(name, numbers);
        return true;
    }

    // hold_virtual_control: a number, Vector2/3/4 or Quaternion, held through the returned handle. Null, with an error,
    // for a wrong value or a user that is not open.
    [IgnoreMember]
    private VirtualControlHandle ScriptHoldVirtualControl(string name, Variant value, string method)
    {
        if (!Open(method)) return null;
        if (!ScriptReads.ControlNumbers(value, method, out var rotation, out var numbers)) return null;
        return HoldVirtualControl(name, rotation is { } r ? Lanes.Of(r) : numbers);
    }
}
