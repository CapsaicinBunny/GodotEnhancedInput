using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The one way a user's feature object reaches the user (api-proposal.md §2.3, "One lifecycle contract for every
/// feature object"). Each feature holds one, and none implements its own lookup, lifetime checks or error handling:
/// <list type="bullet">
/// <item>A feature is a handle over the user's state, never over the runtime: keeping one past close keeps nothing
/// alive and never reaches a later user of the same slot.</item>
/// <item>A disposed handle throws on every member (<see cref="Live"/>); the user hands out a fresh one.</item>
/// <item>Reads go through <see cref="Reading"/>: null once the user is closed, so they answer idle or absent.</item>
/// <item>Changes go through <see cref="Changing"/>: <see cref="ObjectDisposedException"/> unless the user is open; the
/// GDScript forms check <see cref="Open"/> instead and report an error.</item>
/// </list>
/// Internal composition, not a base class, so none of it is public API.
/// </summary>
internal sealed class FeatureAccess
{
    private readonly GodotObject _handle;
    private readonly UserState _state;
    private readonly string _name;

    public FeatureAccess(GodotObject handle, UserState state, string name)
    {
        _handle = handle;
        _state = state;
        _name = name;
    }

    /// <summary>The user's state, without the handle check (the host's own bookkeeping).</summary>
    public UserState State => _state;

    /// <summary>The user's state through a valid handle: a disposed one throws on every member.</summary>
    public UserState Live => GodotObject.IsInstanceValid(_handle)
        ? _state
        : throw new ObjectDisposedException(_name, "This feature handle was disposed: get it again from its user.");

    /// <summary>The user (its tombstone once closed), or null for a feature made by Godot.</summary>
    public InputUser User => Live?.View();

    /// <summary>The runtime to read through: null once the user is closed.</summary>
    public InputPlayer Reading => Live?.Runtime;

    /// <summary>The runtime to change, once the user is checked to be open.</summary>
    public InputPlayer Changing()
    {
        var state = Live;
        if (state is not { IsOpen: true }) throw UserChanges.NotOpen(_name, state);
        return state.Runtime;
    }

    /// <summary>GDScript: whether a change may go ahead; an error when the user is not open.</summary>
    public bool Open(string method)
    {
        if (Live is { IsOpen: true }) return true;
        GD.PushError($"[GodotEnhancedInput] {_name}.{method}: the user is not open.");
        return false;
    }

    /// <summary>GDScript: makes a change once <see cref="Open"/> lets it go ahead; false, with an error, when it does not.</summary>
    public bool Change(string method, Action work)
    {
        if (!Open(method)) return false;
        work();
        return true;
    }

    /// <summary>
    /// GDScript: <see cref="Change"/>, with the caller's mistakes (<see cref="UserChanges.IsCallerError"/>) reported as
    /// errors under <paramref name="label"/> instead of thrown: false then.
    /// </summary>
    public bool TryChange(string method, string label, Action work)
    {
        if (!Open(method)) return false;
        try
        {
            work();
            return true;
        }
        catch (Exception e) when (UserChanges.IsCallerError(e))
        {
            GD.PushError($"[GodotEnhancedInput] {label}.{method}: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// The feature of type <typeparamref name="T"/> handed out for an open user, which its runtime's events are forwarded
    /// to as signals: null once the user is closing or closed, or while no valid one was handed out.
    /// </summary>
    public static T Signaled<T>(UserState state) where T : GodotObject, IUserFeature => state.IsOpen ? state.ExistingFeature<T>() : null;

    /// <summary>GDScript: an action as the resource, its id or its name, looked up as the user looks it up.</summary>
    public EnhancedInputAction Action(Variant action, string method)
    {
        var state = Live;   // a disposed handle throws first, whatever the argument
        return ScriptReads.Action(action, key => state?.View().FindAction(key), method);
    }

    /// <summary>GDScript: a context as the resource, its id or its name (null, with an error, when unknown).</summary>
    public EnhancedInputMappingContext Context(Variant context, string method)
    {
        var state = Live;
        if (context.VariantType == Variant.Type.Object)
        {
            if (context.AsGodotObject() is EnhancedInputMappingContext resource) return resource;
            GD.PushError($"[GodotEnhancedInput] {_name}.{method}: expected a mapping context, its id or its name.");
            return null;
        }
        try
        {
            if (state?.View().FindContext(context.AsString()) is { } found) return found;
            GD.PushError($"[GodotEnhancedInput] {_name}.{method}: no context \"{context.AsString()}\".");
        }
        catch (ArgumentException e) { GD.PushError($"[GodotEnhancedInput] {_name}.{method}: {e.Message}"); }
        return null;
    }
}

/// <summary>What the host needs of every feature object: its state and the signals whose connections end at close.</summary>
internal interface IUserFeature
{
    FeatureAccess Access { get; }

    /// <summary>The signals this feature declares; their connections end when the user closes.</summary>
    StringName[] Signals { get; }
}

/// <summary>Marks a feature member that reads (it answers idle or absent on a closed user).</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class UserReadAttribute : Attribute { }

/// <summary>Marks a feature member that changes the user (C#: throws on a closed user; GDScript: an error and false or null).</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class UserChangeAttribute : Attribute { }
