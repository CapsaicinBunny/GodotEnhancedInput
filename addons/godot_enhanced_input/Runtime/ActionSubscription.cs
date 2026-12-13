using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A callback for some events of one action (api-proposal.md §2.3), made by <see cref="InputUser.On"/> and the like.
/// <see cref="Release"/> ends it, once; releasing it again does nothing. Disposing it in C# releases it too, so
/// <c>using</c> works. Dropping every reference to it does not end it: the callback stays until it is released, its
/// scope ends or its user closes. It keeps no state the user needs.
/// </summary>
[GlobalClass]
public sealed partial class ActionSubscription : RefCounted
{
    // A GDScript callable is connected to this user signal rather than kept in C#: a script's lambda has no C# form,
    // and one left to the .NET finalizer crashes the process at exit. Its connections end on release.
    private static readonly StringName Fired = "fired";

    private readonly InputPlayer _runtime;
    private readonly UserState _owner;

    /// <summary>For Godot only: a subscription made this way belongs to nothing and is not active.</summary>
    public ActionSubscription() => Active = false;

    internal ActionSubscription(InputPlayer runtime, EnhancedInputAction action, ActionEvents events, Action<ActionEventArgs> callback)
    {
        _runtime = runtime;
        _owner = runtime?.OwningUser;
        ActionKey = action;
        EventMask = events;
        Callback = callback;
    }

    // What the runtime reads while dispatching: unchecked, so a handle disposed during a dispatch never throws there.
    internal readonly EnhancedInputAction ActionKey;
    internal readonly ActionEvents EventMask;
    internal bool Active = true;

    /// <summary>The handle, checked: a disposed one is no way to the subscription (every member throws).</summary>
    private ActionSubscription Live => IsInstanceValid(this)
        ? this
        : throw new ObjectDisposedException(nameof(ActionSubscription), "This subscription handle was disposed (which released it).");

    /// <summary>The user the callback is registered with (null only for an internal runtime's).</summary>
    public InputUser User => Live._owner?.View();

    internal InputPlayer Player => Live._owner == null ? _runtime : null;

    /// <summary>The action it listens to.</summary>
    public EnhancedInputAction Action => Live.ActionKey;

    /// <summary>The events it is called for.</summary>
    public ActionEvents Events => Live.EventMask;

    internal Action<ActionEventArgs> Callback { get; private set; }

    /// <summary>False once released (also when its user closed or its scope ended).</summary>
    public bool IsActive => Live.Active;

    /// <summary>Ends the subscription (once).</summary>
    public void Release()
    {
        _ = Live;
        ReleaseCore();
    }

    internal void ReleaseCore()
    {
        if (!Active) return;
        if (IsInstanceValid(_runtime)) _runtime.Unbind(this);
        Active = false;
        EndScriptCallable();
    }

    /// <summary>Releases the subscription, then disposes the wrapper (Godot's) whatever happens, so <c>using</c> ends it.</summary>
    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing && IsInstanceValid(this)) ReleaseCore();
        }
        finally { base.Dispose(disposing); }
    }

    // ------------------------------------------------------------------
    //  GDScript callables
    // ------------------------------------------------------------------

    private bool _scripted;

    /// <summary>
    /// Makes a subscription whose callback is a GDScript callable, kept engine-side as a connection of a signal of
    /// this object: called with the event as a Dictionary, or with nothing when <paramref name="withArgs"/> is false.
    /// </summary>
    internal static ActionSubscription ForScript(InputPlayer runtime, EnhancedInputAction action, ActionEvents events, Variant callable, bool withArgs)
    {
        var subscription = new ActionSubscription(runtime, action, events, null);
        subscription._scripted = true;
        subscription.AddUserSignal(Fired);
        subscription.Call(GodotObject.MethodName.Connect, Fired, callable);   // the caller disposes its copy
        subscription.Callback = withArgs ? subscription.FireWithArgs : subscription.FireBare;
        return subscription;
    }

    private void FireWithArgs(ActionEventArgs args)
    {
        using var data = ScriptValues.EventData(args);
        using var arg = Variant.From(data);   // the engine copy is released at once, not by the finalizer
        EmitSignal(Fired, arg);
    }

    private void FireBare(ActionEventArgs _) => EmitSignal(Fired);

    // Ends the script callable's connection at once, with every engine copy released.
    internal void EndScriptCallable()
    {
        if (!_scripted || !IsInstanceValid(this)) return;
        _scripted = false;
        EnhancedInput.EndScriptConnections(this, Fired);
    }

    /// <summary>GDScript: ends the subscription (<see cref="Release"/>).</summary>
    public void release() => Release();

    /// <summary>GDScript: whether it is still active.</summary>
    public bool is_active() => IsActive;

    /// <summary>GDScript: the action it listens to.</summary>
    public EnhancedInputAction get_action() => Action;

    /// <summary>GDScript: the events it is called for (<see cref="Events"/>, the <see cref="ActionEvents"/> flags as an int).</summary>
    public int get_events() => (int)Events;

    /// <summary>GDScript: the user it belongs to (null for a player's).</summary>
    public InputUser get_user() => User;

    public override string ToString()
        => $"{ActionKey} {EventMask}{(!IsInstanceValid(this) ? " (disposed handle)" : Active ? "" : " (released)")}";
}
