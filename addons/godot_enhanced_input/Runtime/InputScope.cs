using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Subscriptions and context holds of one owner, released together (api-proposal.md §2.3), made by
/// <see cref="InputUser.CreateScope"/>. With an owner node, it is released when the node leaves the tree, so a
/// character or a screen never leaves callbacks or contexts behind. <see cref="Release"/> releases it, once; disposing
/// it in C# releases it too. Closing its user releases it.
/// </summary>
[GlobalClass]
public sealed partial class InputScope : RefCounted
{
    private readonly List<object> _items = new();
    private readonly InputPlayer _runtime;
    private readonly UserState _user;
    private readonly Node _owner;

    /// <summary>For Godot only: a scope made this way holds nothing and is not active.</summary>
    public InputScope() => IsActive = false;

    internal InputScope(InputPlayer runtime, Node owner)
    {
        _runtime = runtime;
        _user = runtime?.OwningUser;
        _owner = owner;
        if (owner != null) owner.TreeExiting += Release;
    }

    /// <summary>The user the scope belongs to, or null for a player's.</summary>
    public InputUser User => _user?.View();

    /// <summary>The player the scope belongs to, or null for a user's.</summary>
    public InputPlayer Player => _user == null ? _runtime : null;

    /// <summary>False once released.</summary>
    public bool IsActive { get; private set; } = true;

    /// <summary>Calls <paramref name="callback"/> for the given events of an action until the scope ends.</summary>
    public ActionSubscription On(EnhancedInputAction action, ActionEvents events, Action<ActionEventArgs> callback)
        => Keep(_user != null ? _user.View().On(action, events, callback) : _runtime.Bind(action, events, callback));

    /// <summary>Calls <paramref name="callback"/> each time the action fires, until the scope ends.</summary>
    public ActionSubscription OnTriggered(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Triggered, Bare(callback));

    /// <summary>Calls <paramref name="callback"/> when the action starts, until the scope ends.</summary>
    public ActionSubscription OnStarted(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Started, Bare(callback));

    /// <summary>Calls <paramref name="callback"/> when the action completes, until the scope ends.</summary>
    public ActionSubscription OnCompleted(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Completed, Bare(callback));

    /// <summary>Calls <paramref name="callback"/> when the action is canceled or cut off, until the scope ends.</summary>
    public ActionSubscription OnCanceled(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Canceled, Bare(callback));

    private static Action<ActionEventArgs> Bare(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _ => callback();
    }

    /// <summary>Holds a context until the scope ends (without a priority, at the context's <see cref="EnhancedInputMappingContext.DefaultPriority"/>).</summary>
    public ContextHandle PushContext(EnhancedInputMappingContext context, int? priority = null, ContextOptions options = default)
        => Keep(_user != null ? _user.View().PushContext(context, priority, options) : _runtime.PushContext(context, priority, options));

    /// <summary>
    /// Keeps a handle, a subscription or anything disposable in the scope: released (or disposed) with it. Kept after
    /// the scope ended, it is released at once.
    /// </summary>
    public T Keep<T>(T item) where T : class
    {
        if (item == null) return null;
        if (!IsActive)
        {
            if (End(item)) _user?.RaiseContextsChanged();
            return item;
        }
        _items.Add(item);
        return item;
    }

    /// <summary>Releases everything in the scope (once), newest first: subscriptions end, holds are released.</summary>
    public void Release()
    {
        if (!IsActive) return;
        IsActive = false;
        if (_owner != null && IsInstanceValid(_owner)) _owner.TreeExiting -= Release;
        _user?.Scopes.Remove(this);
        bool contextsChanged = false;
        for (int i = _items.Count - 1; i >= 0; i--) contextsChanged |= End(_items[i]);
        _items.Clear();
        if (contextsChanged) _user?.RaiseContextsChanged();   // one change for the whole scope
    }

    // Ends one item; true when that removed a context.
    private static bool End(object item)
    {
        switch (item)
        {
            case ContextHandle handle: return handle.ReleaseHold();
            case ActionSubscription subscription: subscription.Release(); break;
            case InputScope scope: scope.Release(); break;
            case IDisposable disposable: disposable.Dispose(); break;
        }
        return false;
    }

    /// <summary>Releases the scope, then disposes the wrapper (Godot's), so <c>using</c> releases it.</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing) Release();
        base.Dispose(disposing);
    }

    // ------------------------------------------------------------------
    //  GDScript (api-proposal.md §5): every argument is required, null for "none"
    // ------------------------------------------------------------------

    /// <summary>GDScript: calls <paramref name="callable"/> with each event of <paramref name="events"/> (as <see cref="InputUser.on"/>) until the scope ends.</summary>
    public ActionSubscription on(Variant action, Variant events, Variant callable)
        => ForUser("on", callable) is { } user ? Keep(user.on(action, events, callable)) : null;

    /// <summary>GDScript: calls <paramref name="callable"/> (no arguments) each time the action fires, until the scope ends.</summary>
    public ActionSubscription on_triggered(Variant action, Variant callable)
        => ForUser("on_triggered", callable) is { } user ? Keep(user.on_triggered(action, callable)) : null;

    /// <summary>GDScript: calls <paramref name="callable"/> when the action starts, until the scope ends.</summary>
    public ActionSubscription on_started(Variant action, Variant callable)
        => ForUser("on_started", callable) is { } user ? Keep(user.on_started(action, callable)) : null;

    /// <summary>GDScript: calls <paramref name="callable"/> when the action completes, until the scope ends.</summary>
    public ActionSubscription on_completed(Variant action, Variant callable)
        => ForUser("on_completed", callable) is { } user ? Keep(user.on_completed(action, callable)) : null;

    /// <summary>GDScript: calls <paramref name="callable"/> when the action is canceled or cut off, until the scope ends.</summary>
    public ActionSubscription on_canceled(Variant action, Variant callable)
        => ForUser("on_canceled", callable) is { } user ? Keep(user.on_canceled(action, callable)) : null;

    // The user the scope's GDScript forms go through (it disposes the callable's Variant). A player's scope has none:
    // an error, and the callable is released here.
    private InputUser ForUser(string method, Variant callable)
    {
        if (_user != null) return _user.View();
        callable.Dispose();
        GD.PushError($"[GodotEnhancedInput] {method}: a player's scope takes no script callables; use a user's.");
        return null;
    }

    /// <summary>GDScript: holds a context (the resource, its id or its name) until the scope ends (see <see cref="InputUser.push_context"/>).</summary>
    public ContextHandle push_context(Variant context) => ForUser("push_context", default) is { } user ? Keep(user.push_context(context)) : null;

    /// <summary>GDScript: holds a context at a priority, with options, until the scope ends (see <see cref="InputUser.push_context_at"/>).</summary>
    public ContextHandle push_context_at(Variant context, Variant priority, Variant options)
        => ForUser("push_context_at", default) is { } user ? Keep(user.push_context_at(context, priority, options)) : null;

    /// <summary>GDScript: releases everything in the scope (<see cref="Release"/>).</summary>
    public void release() => Release();

    /// <summary>GDScript: whether the scope is still active.</summary>
    public bool is_active() => IsActive;

    /// <summary>GDScript: the user (null for a player's scope).</summary>
    public InputUser get_user() => User;
}
