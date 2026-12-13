using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Subscriptions, context holds and injection or virtual-control handles of one owner, released together, made by
/// <see cref="InputUser.CreateScope"/>. With an owner node, it is released when the node leaves the tree, so a
/// character or a screen never leaves callbacks or contexts behind. <see cref="Release"/> releases it, once; disposing
/// it in C# releases it too. Closing its user releases it.
/// </summary>
[GlobalClass]
public sealed partial class InputScope : RefCounted
{
    private readonly List<object> _items = new();
    [IgnoreMember]
    private readonly InputPlayer _runtime;
    private readonly UserState _user;
    [IgnoreMember]
    private readonly Node _owner;

    /// <summary>For Godot only: a scope made this way holds nothing and is not active.</summary>
    public InputScope() => _active = false;

    internal InputScope(InputPlayer runtime, Node owner)
    {
        _runtime = runtime;
        _user = runtime?.OwningUser;
        _owner = owner;
        if (owner != null) owner.TreeExiting += OwnerExiting;
    }

    /// <summary>The handle, checked: a disposed one is no way to the scope (every member throws).</summary>
    [IgnoreMember]
    private InputScope Live => IsInstanceValid(this)
        ? this
        : throw new ObjectDisposedException(nameof(InputScope), "This scope handle was disposed (which released it).");

    /// <summary>The user the scope belongs to (null only for an internal runtime's scope).</summary>
    public InputUser User => Live._user?.View();

    [IgnoreMember]
    internal InputPlayer Player => Live._user == null ? _runtime : null;

    /// <summary>How many items the scope keeps (for tests).</summary>
    [IgnoreMember]
    internal int KeptCount => _items.Count;

    /// <summary>False once released.</summary>
    public bool IsActive => Live._active;

    [IgnoreMember]
    private bool _active = true;

    /// <summary>Calls <paramref name="callback"/> for the given events of an action until the scope ends.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="events"/> is <see cref="ActionEvents.None"/> or holds a bit that is no event.</exception>
    public ActionSubscription On(EnhancedInputAction action, ActionEvents events, Action<ActionEventArgs> callback)
    {
        _ = Live;
        if (events == ActionEvents.None || (events & ~ActionEvents.All) != 0)
            throw new ArgumentOutOfRangeException(nameof(events), events, "Not a set of action events (Started, Ongoing, Triggered, Completed, Canceled).");
        return Keep(_user != null ? _user.View().On(action, events, callback) : _runtime.Bind(action, events, callback));
    }

    /// <summary>Calls <paramref name="callback"/> each time the action fires, until the scope ends.</summary>
    public ActionSubscription OnTriggered(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Triggered, Bare(callback));

    /// <summary>Calls <paramref name="callback"/> when the action starts, until the scope ends.</summary>
    public ActionSubscription OnStarted(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Started, Bare(callback));

    /// <summary>Calls <paramref name="callback"/> when the action completes, until the scope ends.</summary>
    public ActionSubscription OnCompleted(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Completed, Bare(callback));

    /// <summary>Calls <paramref name="callback"/> when the action is canceled or cut off, until the scope ends.</summary>
    public ActionSubscription OnCanceled(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Canceled, Bare(callback));

    /// <summary>Subscribes to the Triggered event with its arguments until the scope ends.</summary>
    public ActionSubscription OnTriggered(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Triggered, callback);

    /// <summary>Subscribes to the Started event with its arguments until the scope ends.</summary>
    public ActionSubscription OnStarted(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Started, callback);

    /// <summary>Subscribes to the Ongoing event with its arguments until the scope ends.</summary>
    public ActionSubscription OnOngoing(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Ongoing, callback);

    /// <summary>Subscribes to the Completed event with its arguments until the scope ends.</summary>
    public ActionSubscription OnCompleted(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Completed, callback);

    /// <summary>Subscribes to the Canceled event with its arguments until the scope ends.</summary>
    public ActionSubscription OnCanceled(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Canceled, callback);

    /// <summary>Calls the callback for each ongoing event until the scope ends.</summary>
    public ActionSubscription OnOngoing(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Ongoing, Bare(callback));

    private static Action<ActionEventArgs> Bare(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _ => callback();
    }

    /// <summary>Holds a context until the scope ends (without a priority, at the context's <see cref="EnhancedInputMappingContext.DefaultPriority"/>).</summary>
    public ContextHandle PushContext(EnhancedInputMappingContext context, int? priority = null, ContextOptions? options = null)
        => Live.Keep(_user != null ? _user.View().PushContext(context, priority, options) : _runtime.PushContext(context, priority, options));

    /// <summary>Starts an injection (<see cref="InputUser.BeginInjection(EnhancedInputAction, ActionValue)"/>) released when the scope ends.</summary>
    public InjectionHandle BeginInjection(EnhancedInputAction action, ActionValue value)
    {
        _ = Live;
        if (_user != null) return Keep(_user.View().BeginInjection(action, value));
        ArgumentNullException.ThrowIfNull(action);
        return Keep(_runtime.BeginInjection(action, value));
    }

    /// <inheritdoc cref="InputUser.BeginInjection(EnhancedInputAction, Vector4)"/>
    public InjectionHandle BeginInjection(EnhancedInputAction action, Vector4 value)
    {
        ArgumentNullException.ThrowIfNull(action);
        return BeginInjection(action, InjectionHandle.FromNumbers(action, value));
    }

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    public InjectionHandle BeginInjection(EnhancedInputAction action, bool value) => BeginInjection(action, Lanes.Of(value));

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    public InjectionHandle BeginInjection(EnhancedInputAction action, float value) => BeginInjection(action, Lanes.Of(value));

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    public InjectionHandle BeginInjection(EnhancedInputAction action, Vector2 value) => BeginInjection(action, Lanes.Of(value));

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    public InjectionHandle BeginInjection(EnhancedInputAction action, Vector3 value) => BeginInjection(action, Lanes.Of(value));

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    public InjectionHandle BeginInjection(EnhancedInputAction action, Quaternion value) => BeginInjection(action, Lanes.Of(value));

    /// <summary>Holds a virtual control (<see cref="InputUser.HoldVirtualControl(string, Vector4)"/>) until the scope ends.</summary>
    public VirtualControlHandle HoldVirtualControl(string name, Vector4 value)
        => Live.Keep(_user != null ? _user.View().HoldVirtualControl(name, value) : _runtime.HoldVirtualControl(name, value));

    /// <inheritdoc cref="HoldVirtualControl(string, Vector4)"/>
    public VirtualControlHandle HoldVirtualControl(string name, float value) => HoldVirtualControl(name, Lanes.Of(value));

    /// <inheritdoc cref="HoldVirtualControl(string, Vector4)"/>
    public VirtualControlHandle HoldVirtualControl(string name, Vector2 value) => HoldVirtualControl(name, Lanes.Of(value));

    /// <inheritdoc cref="HoldVirtualControl(string, Vector4)"/>
    public VirtualControlHandle HoldVirtualControl(string name, Vector3 value) => HoldVirtualControl(name, Lanes.Of(value));

    /// <inheritdoc cref="HoldVirtualControl(string, Vector4)"/>
    public VirtualControlHandle HoldVirtualControl(string name, Quaternion value) => HoldVirtualControl(name, Lanes.Of(value));

    /// <summary>
    /// Plays a haptic effect on every device of the user's (<see cref="InputUserHaptics.Play(HapticEffect, float, bool)"/>)
    /// and stops it when the scope ends if it still plays: a looping effect cannot outlive the node that started it.
    /// </summary>
    public HapticHandle PlayHaptic(HapticEffect effect, float strength = 1f, bool loop = false)
        => Live.KeepHaptic(_user != null ? _user.View().Haptics.Play(effect, strength, loop) : _runtime.PlayHaptic(effect, strength, SourceKey.AnyDevice, loop));

    /// <summary>Plays a haptic effect on one device of the user's until it finishes or the scope ends (null when the device is skipped).</summary>
    public HapticHandle PlayHaptic(InputDeviceInfo device, HapticEffect effect, float strength = 1f, bool loop = false)
    {
        _ = Live;
        if (_user == null) throw new InvalidOperationException("A player's scope plays on its devices: pass no device.");
        return KeepHaptic(_user.View().Haptics.Play(device, effect, strength, loop));
    }

    // Keeps a haptic handle, first dropping the ones that finished: a scope that plays a one-shot per footstep or shot
    // would otherwise keep every handle it ever played until it ends.
    [IgnoreMember]
    private HapticHandle KeepHaptic(HapticHandle handle)
    {
        if (_active && handle != null) _items.RemoveAll(static item => item is HapticHandle { Playing: false });
        return Keep(handle);
    }

    /// <summary>
    /// Keeps a handle, a subscription or anything disposable in the scope: released (or disposed) with it. Kept after
    /// the scope ended, it is released at once.
    /// </summary>
    public T Keep<T>(T item) where T : class
    {
        _ = Live;
        if (item == null) return null;
        if (!_active)
        {
            if (End(item)) _user?.RaiseContextsChanged();
            return item;
        }
        _items.Add(item);
        return item;
    }

    /// <summary>
    /// Releases everything in the scope (once), newest first: subscriptions end, holds are released. Every item is
    /// released even when one throws; the errors are thrown together afterwards (an <see cref="AggregateException"/>).
    /// </summary>
    public void Release()
    {
        _ = Live;
        ReleaseCore();
    }

    [IgnoreMember]
    private void ReleaseCore()
    {
        if (!_active) return;
        _active = false;
        if (_owner != null && IsInstanceValid(_owner)) _owner.TreeExiting -= OwnerExiting;
        _user?.Scopes.Remove(this);
        bool contextsChanged = false;
        List<Exception> errors = null;
        for (int i = _items.Count - 1; i >= 0; i--)
        {
            try { contextsChanged |= End(_items[i]); }
            catch (Exception e) { (errors ??= new()).Add(e); }
        }
        _items.Clear();
        if (contextsChanged) _user?.RaiseContextsChanged();   // one change for the whole scope
        if (errors != null) throw new AggregateException("Releasing the scope: some kept items threw; every item was released.", errors);
    }

    // The owner node left the tree. Errors are reported here: a signal handler has no caller to throw to.
    [IgnoreMember]
    private void OwnerExiting()
    {
        try { ReleaseCore(); }
        catch (AggregateException e) { GD.PushError($"[GodotEnhancedInput] Releasing a scope when its node left the tree: {e}"); }
    }

    /// <summary>Releases everything a closing user's scope holds, without throwing (the user's close reports nothing).</summary>
    [IgnoreMember]
    internal void ReleaseForClose()
    {
        try { ReleaseCore(); }
        catch (AggregateException e) { GD.PushError($"[GodotEnhancedInput] Releasing a scope of a closing user: {e}"); }
    }

    // Ends one item; true when that removed a context.
    private static bool End(object item)
    {
        switch (item)
        {
            case ContextHandle handle: return handle.ReleaseHold();
            case ActionSubscription subscription: subscription.ReleaseCore(); break;
            case InputScope scope: scope.ReleaseCore(); break;
            case InjectionHandle injection: injection.End(null); break;     // released, the wrapper kept
            case VirtualControlHandle hold: hold.End(null); break;
            case HapticHandle haptic: haptic.End(); break;            // stopped, the wrapper kept
            case IDisposable disposable: disposable.Dispose(); break;
        }
        return false;
    }

    /// <summary>Releases the scope, then disposes the wrapper (Godot's) whatever happens, so <c>using</c> releases it.</summary>
    [IgnoreMember]
    protected override void Dispose(bool disposing)
    {
        try
        {
            // Dispose does not throw: what kept items threw is reported (Release() throws it instead).
            if (disposing && IsInstanceValid(this)) ReleaseCore();
        }
        catch (AggregateException e) { GD.PushError($"[GodotEnhancedInput] Disposing a scope: {e}"); }
        finally { base.Dispose(disposing); }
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

    /// <summary>GDScript: subscribes to ongoing events until the scope ends.</summary>
    public ActionSubscription on_ongoing(Variant action, Variant callable)
        => ForUser("on_ongoing", callable) is { } user ? Keep(user.on_ongoing(action, callable)) : null;

    /// <summary>GDScript: calls <paramref name="callable"/> when the action completes, until the scope ends.</summary>
    public ActionSubscription on_completed(Variant action, Variant callable)
        => ForUser("on_completed", callable) is { } user ? Keep(user.on_completed(action, callable)) : null;

    /// <summary>GDScript: calls <paramref name="callable"/> when the action is canceled or cut off, until the scope ends.</summary>
    public ActionSubscription on_canceled(Variant action, Variant callable)
        => ForUser("on_canceled", callable) is { } user ? Keep(user.on_canceled(action, callable)) : null;

    // The user the scope's GDScript forms go through (it disposes the callable's Variant). A player's scope has none:
    // an error, and the callable is released here.
    [IgnoreMember]
    private InputUser ForUser(string method, Variant callable)
    {
        if (!IsInstanceValid(this)) callable.Dispose();   // released before the disposed handle throws
        if (Live._user != null) return _user.View();
        callable.Dispose();
        GD.PushError($"[GodotEnhancedInput] {method}: a player's scope takes no script callables; use a user's.");
        return null;
    }

    /// <summary>GDScript: holds a context (the resource, its id or its name) until the scope ends (see <see cref="InputUser.push_context"/>).</summary>
    public ContextHandle push_context(Variant context) => ForUser("push_context", default) is { } user ? Keep(user.push_context(context)) : null;

    /// <summary>GDScript: holds a context at a priority, with options, until the scope ends (see <see cref="InputUser.push_context_at"/>).</summary>
    public ContextHandle push_context_at(Variant context, Variant priority, Variant options)
        => ForUser("push_context_at", default) is { } user ? Keep(user.push_context_at(context, priority, options)) : null;

    /// <summary>GDScript: starts an injection (see <see cref="InputUser.begin_injection"/>) released when the scope ends.</summary>
    public InjectionHandle begin_injection(Variant action, Variant value)
        => ForUser("begin_injection", default) is { } user ? Keep(user.begin_injection(action, value)) : null;

    /// <summary>GDScript: holds a virtual control (see <see cref="InputUser.hold_virtual_control"/>) until the scope ends.</summary>
    public VirtualControlHandle hold_virtual_control(string name, Variant value)
        => ForUser("hold_virtual_control", default) is { } user ? Keep(user.hold_virtual_control(name, value)) : null;

    /// <summary>GDScript: plays a haptic effect on every device of the user's until it finishes or the scope ends (see <see cref="InputUserHaptics.play"/>).</summary>
    public HapticHandle play_haptic(HapticEffect effect, float strength, bool loop)
    {
        if (ForUser("play_haptic", default) is null) return null;
        if (effect == null)
        {
            GD.PushError("[GodotEnhancedInput] play_haptic: no effect.");
            return null;
        }
        try { return PlayHaptic(effect, strength, loop); }
        catch (Exception e) when (UserChanges.IsCallerError(e))
        {
            GD.PushError($"[GodotEnhancedInput] play_haptic: {e.Message}");
            return null;
        }
    }

    /// <summary>GDScript: plays an effect on one device of the user's until it finishes or the scope ends (<see cref="PlayHaptic(InputDeviceInfo, HapticEffect, float, bool)"/>); null when the device is skipped, and with an error for no device or no effect.</summary>
    public HapticHandle play_haptic_on(InputDeviceInfo device, HapticEffect effect, float strength, bool loop)
    {
        if (ForUser("play_haptic_on", default) is null) return null;
        if (device == null || effect == null)
        {
            GD.PushError($"[GodotEnhancedInput] play_haptic_on: no {(device == null ? "device (null); play_haptic reaches every device of the user's" : "effect")}.");
            return null;
        }
        try { return PlayHaptic(device, effect, strength, loop); }
        catch (Exception e) when (UserChanges.IsCallerError(e))
        {
            GD.PushError($"[GodotEnhancedInput] play_haptic_on: {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// GDScript: keeps a handle in the scope (<see cref="Keep{T}"/>): a context hold, a subscription, an injection or
    /// virtual control handle, or another scope, released with it (at once when the scope has ended). Returns the
    /// item; null for null (nothing kept, as <see cref="Keep{T}"/>); null, with an error, for anything else.
    /// </summary>
    public GodotObject keep(GodotObject item)
    {
        _ = Live;   // a disposed handle throws, as every member does
        if (item == null) return null;
        if (item is not (ContextHandle or HapticHandle or ActionSubscription or InjectionHandle or VirtualControlHandle or InputScope) || ReferenceEquals(item, this))
        {
            GD.PushError($"[GodotEnhancedInput] keep: expected a ContextHandle, HapticHandle, ActionSubscription, InjectionHandle, VirtualControlHandle or another InputScope; got {(item == null ? "null" : item.GetClass())}.");
            return null;
        }
        return Keep(item);
    }

    /// <summary>GDScript: releases everything in the scope (<see cref="Release"/>).</summary>
    public void release()
    {
        try { Release(); }
        catch (AggregateException e) { GD.PushError($"[GodotEnhancedInput] scope.release: {e.Message}"); }
    }

    public override string ToString() => $"scope of {(_user != null ? _user.Id.ToString() : "a player")}{(!IsInstanceValid(this) ? " (disposed handle)" : _active ? "" : " (released)")}";
}
