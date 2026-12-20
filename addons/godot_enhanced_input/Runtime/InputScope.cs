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
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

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
    [IgnoreMember]
    public InputUser User => Live._user?.View();

    [IgnoreMember]
    internal InputPlayer Player => Live._user == null ? _runtime : null;

    /// <summary>How many items the scope keeps (for tests).</summary>
    [IgnoreMember]
    internal int KeptCount => _items.Count;

    /// <summary>False once released.</summary>
    [IgnoreMember]
    public bool IsActive => Live._active;

    [IgnoreMember]
    private bool _active = true;

    /// <summary>Calls <paramref name="callback"/> for the given events of an action until the scope ends.</summary>
    [ScriptBind("on", Via = nameof(ScriptOn))]
    public ActionSubscription On(EnhancedInputAction action, ActionEvents events, Action<ActionEventArgs> callback)
        => Live.Keep(_user != null ? _user.View().On(action, events, callback) : _runtime.Bind(action, events, callback));

    /// <summary>Calls <paramref name="callback"/> each time the action fires, until the scope ends.</summary>
    public ActionSubscription OnTriggered(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Triggered, Bare(callback));

    /// <summary>Calls <paramref name="callback"/> when the action starts, until the scope ends.</summary>
    public ActionSubscription OnStarted(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Started, Bare(callback));

    /// <summary>Calls <paramref name="callback"/> when the action completes, until the scope ends.</summary>
    public ActionSubscription OnCompleted(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Completed, Bare(callback));

    /// <summary>Calls <paramref name="callback"/> when the action is canceled or cut off, until the scope ends.</summary>
    public ActionSubscription OnCanceled(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Canceled, Bare(callback));

    /// <summary>Subscribes to the Triggered event with its arguments until the scope ends.</summary>
    [ScriptBind("on_triggered", Via = nameof(ScriptOnTriggered))]
    public ActionSubscription OnTriggered(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Triggered, callback);

    /// <summary>Subscribes to the Started event with its arguments until the scope ends.</summary>
    [ScriptBind("on_started", Via = nameof(ScriptOnStarted))]
    public ActionSubscription OnStarted(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Started, callback);

    /// <summary>Subscribes to the Ongoing event with its arguments until the scope ends.</summary>
    [ScriptBind("on_ongoing", Via = nameof(ScriptOnOngoing))]
    public ActionSubscription OnOngoing(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Ongoing, callback);

    /// <summary>Subscribes to the Completed event with its arguments until the scope ends.</summary>
    [ScriptBind("on_completed", Via = nameof(ScriptOnCompleted))]
    public ActionSubscription OnCompleted(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Completed, callback);

    /// <summary>Subscribes to the Canceled event with its arguments until the scope ends.</summary>
    [ScriptBind("on_canceled", Via = nameof(ScriptOnCanceled))]
    public ActionSubscription OnCanceled(EnhancedInputAction action, Action<ActionEventArgs> callback) => On(action, ActionEvents.Canceled, callback);

    /// <summary>Calls the callback for each ongoing event until the scope ends.</summary>
    public ActionSubscription OnOngoing(EnhancedInputAction action, Action callback) => On(action, ActionEvents.Ongoing, Bare(callback));

    private static Action<ActionEventArgs> Bare(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _ => callback();
    }

    /// <summary>Holds a context until the scope ends (without a priority, at the context's <see cref="EnhancedInputMappingContext.DefaultPriority"/>).</summary>
    [ScriptBind("push_context", Via = nameof(ScriptPushContext))]
    [ScriptBind("push_context_at", Via = nameof(ScriptPushContextAt))]
    public ContextHandle PushContext(EnhancedInputMappingContext context, int? priority = null, ContextOptions? options = null)
        => Live.Keep(_user != null ? _user.View().PushContext(context, priority, options) : _runtime.PushContext(context, priority, options));

    /// <summary>Starts an injection (<see cref="InputUser.BeginInjection(EnhancedInputAction, ActionValue)"/>) released when the scope ends.</summary>
    [IgnoreMember]
    [ScriptBind("begin_injection", Via = nameof(ScriptBeginInjection))]
    public InjectionHandle BeginInjection(EnhancedInputAction action, ActionValue value)
    {
        _ = Live;
        if (_user != null) return Keep(_user.View().BeginInjection(action, value));
        ArgumentNullException.ThrowIfNull(action);
        return Keep(_runtime.BeginInjection(action, value));
    }

    /// <inheritdoc cref="InputUser.BeginInjection(EnhancedInputAction, Vector4)"/>
    [IgnoreMember]
    public InjectionHandle BeginInjection(EnhancedInputAction action, Vector4 value)
    {
        ArgumentNullException.ThrowIfNull(action);
        return BeginInjection(action, InjectionHandle.FromNumbers(action, value));
    }

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    [IgnoreMember]
    public InjectionHandle BeginInjection(EnhancedInputAction action, bool value) => BeginInjection(action, Lanes.Of(value));

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    [IgnoreMember]
    public InjectionHandle BeginInjection(EnhancedInputAction action, float value) => BeginInjection(action, Lanes.Of(value));

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    [IgnoreMember]
    public InjectionHandle BeginInjection(EnhancedInputAction action, Vector2 value) => BeginInjection(action, Lanes.Of(value));

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    [IgnoreMember]
    public InjectionHandle BeginInjection(EnhancedInputAction action, Vector3 value) => BeginInjection(action, Lanes.Of(value));

    /// <inheritdoc cref="BeginInjection(EnhancedInputAction, Vector4)"/>
    [IgnoreMember]
    public InjectionHandle BeginInjection(EnhancedInputAction action, Quaternion value) => BeginInjection(action, Lanes.Of(value));

    /// <summary>Holds a virtual control (<see cref="InputUser.HoldVirtualControl(string, Vector4)"/>) until the scope ends.</summary>
    [IgnoreMember]
    [ScriptBind("hold_virtual_control", Via = nameof(ScriptHoldVirtualControl))]
    public VirtualControlHandle HoldVirtualControl(string name, Vector4 value)
        => Live.Keep(_user != null ? _user.View().HoldVirtualControl(name, value) : _runtime.HoldVirtualControl(name, value));

    /// <inheritdoc cref="HoldVirtualControl(string, Vector4)"/>
    [IgnoreMember]
    public VirtualControlHandle HoldVirtualControl(string name, float value) => HoldVirtualControl(name, Lanes.Of(value));

    /// <inheritdoc cref="HoldVirtualControl(string, Vector4)"/>
    [IgnoreMember]
    public VirtualControlHandle HoldVirtualControl(string name, Vector2 value) => HoldVirtualControl(name, Lanes.Of(value));

    /// <inheritdoc cref="HoldVirtualControl(string, Vector4)"/>
    [IgnoreMember]
    public VirtualControlHandle HoldVirtualControl(string name, Vector3 value) => HoldVirtualControl(name, Lanes.Of(value));

    /// <inheritdoc cref="HoldVirtualControl(string, Vector4)"/>
    [IgnoreMember]
    public VirtualControlHandle HoldVirtualControl(string name, Quaternion value) => HoldVirtualControl(name, Lanes.Of(value));

    /// <summary>
    /// Plays a haptic effect on every device of the user's (<see cref="InputUserHaptics.Play(HapticEffect, float, bool)"/>)
    /// and stops it when the scope ends if it still plays: a looping effect cannot outlive the node that started it.
    /// </summary>
    [IgnoreMember]
    [ScriptBind("play_haptic", Via = nameof(ScriptPlayHaptic))]
    public HapticHandle PlayHaptic(HapticEffect effect, float strength = 1f, bool loop = false)
        => Live.KeepHaptic(_user != null ? _user.View().Haptics.Play(effect, strength, loop) : _runtime.PlayHaptic(effect, strength, SourceKey.AnyDevice, loop));

    /// <summary>Plays a haptic effect on one device of the user's until it finishes or the scope ends (null when the device is skipped).</summary>
    [IgnoreMember]
    [ScriptBind("play_haptic_on", Via = nameof(ScriptPlayHapticOn))]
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
    [ScriptBind("keep", Via = nameof(ScriptKeep))]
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
    [IgnoreMember]
    [ScriptBind("release", Via = nameof(ScriptRelease))]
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
    //  GDScript (api-proposal.md §5): every argument is required, null for "none". Generated from the members above
    //  through these adapters: a script's callables, contexts and values go through the user's script forms, and what
    //  they return is kept in the scope.
    // ------------------------------------------------------------------

    // on / on_triggered / ...: calls the callable (as the user's on forms do) until the scope ends.
    [IgnoreMember]
    private ActionSubscription ScriptOn(Variant action, Variant events, Variant callable, string method)
        => ForUser(method, callable) is { } user ? Keep(UserForm<ActionSubscription>(user, InputUser.MethodName.on, action, events, callable)) : null;

    [IgnoreMember]
    private ActionSubscription ScriptOnTriggered(Variant action, Variant callable, string method)
        => ForUser(method, callable) is { } user ? Keep(UserForm<ActionSubscription>(user, InputUser.MethodName.on_triggered, action, callable)) : null;

    [IgnoreMember]
    private ActionSubscription ScriptOnStarted(Variant action, Variant callable, string method)
        => ForUser(method, callable) is { } user ? Keep(UserForm<ActionSubscription>(user, InputUser.MethodName.on_started, action, callable)) : null;

    [IgnoreMember]
    private ActionSubscription ScriptOnOngoing(Variant action, Variant callable, string method)
        => ForUser(method, callable) is { } user ? Keep(UserForm<ActionSubscription>(user, InputUser.MethodName.on_ongoing, action, callable)) : null;

    [IgnoreMember]
    private ActionSubscription ScriptOnCompleted(Variant action, Variant callable, string method)
        => ForUser(method, callable) is { } user ? Keep(UserForm<ActionSubscription>(user, InputUser.MethodName.on_completed, action, callable)) : null;

    [IgnoreMember]
    private ActionSubscription ScriptOnCanceled(Variant action, Variant callable, string method)
        => ForUser(method, callable) is { } user ? Keep(UserForm<ActionSubscription>(user, InputUser.MethodName.on_canceled, action, callable)) : null;

    // A user's script form, called by its Godot name as a script calls it (#169): the user's forms are GDScript's alone,
    // and each releases the copies Godot's glue makes of its Variant arguments; the Variant of the handle it answers is
    // released here, once the scope holds the handle.
    [IgnoreMember]
    private static T UserForm<T>(InputUser user, StringName form, params Variant[] arguments) where T : GodotObject
    {
        using Variant result = user.Call(form, arguments);
        return result.AsGodotObject() as T;
    }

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

    // push_context / push_context_at: holds a context (the resource, its id or its name) until the scope ends.
    [IgnoreMember]
    private ContextHandle ScriptPushContext(Variant context, string method)
        => ForUser(method, default) is { } user ? Keep(UserForm<ContextHandle>(user, InputUser.MethodName.push_context, context)) : null;

    [IgnoreMember]
    private ContextHandle ScriptPushContextAt(Variant context, Variant priority, Variant options, string method)
        => ForUser(method, default) is { } user ? Keep(UserForm<ContextHandle>(user, InputUser.MethodName.push_context_at, context, priority, options)) : null;

    // begin_injection: any value scripts pass to the user's begin_injection, released when the scope ends.
    [IgnoreMember]
    private InjectionHandle ScriptBeginInjection(Variant action, Variant value, string method)
        => ForUser(method, default) is { } user ? Keep(UserForm<InjectionHandle>(user, InputUser.MethodName.begin_injection, action, value)) : null;

    // hold_virtual_control: any value scripts pass to the user's hold_virtual_control, until the scope ends.
    [IgnoreMember]
    private VirtualControlHandle ScriptHoldVirtualControl(string name, Variant value, string method)
    {
        if (ForUser(method, default) is not { } user) return null;
        using Variant control = name;
        return Keep(UserForm<VirtualControlHandle>(user, InputUser.MethodName.hold_virtual_control, control, value));
    }

    // play_haptic / play_haptic_on: the user's haptics play it, a refusal (a caller error, as the generated forms
    // classify one) reported under the method the script called; null, with an error, for no effect.
    [IgnoreMember]
    private HapticHandle ScriptPlayHaptic(HapticEffect effect, float strength, bool loop, string method)
    {
        if (ForUser(method, default) is not { } user) return null;
        if (effect != null) return Played(() => user.Haptics.Play(effect, strength, loop), method);
        GD.PushError($"[GodotEnhancedInput] {method}: no effect.");
        return null;
    }

    [IgnoreMember]
    private HapticHandle ScriptPlayHapticOn(InputDeviceInfo device, HapticEffect effect, float strength, bool loop, string method)
    {
        if (ForUser(method, default) is not { } user) return null;
        if (effect != null) return Played(() => user.Haptics.Play(device, effect, strength, loop), method);
        GD.PushError($"[GodotEnhancedInput] {method}: no effect.");
        return null;
    }

    [IgnoreMember]
    private HapticHandle Played(Func<HapticHandle> play, string method)
    {
        try { return KeepHaptic(play()); }
        catch (Exception e) when (UserChanges.IsCallerError(e))
        {
            GD.PushError($"[GodotEnhancedInput] {method}: {e.Message}");
            return null;
        }
    }

    // keep: a context hold, a subscription, an injection or virtual control handle, a haptic handle or another scope;
    // the item, or null with an error for anything else.
    [IgnoreMember]
    private GodotObject ScriptKeep(GodotObject item, string method)
    {
        _ = Live;   // a disposed handle throws, as every member does
        if (item is not (ContextHandle or HapticHandle or ActionSubscription or InjectionHandle or VirtualControlHandle or InputScope) || ReferenceEquals(item, this))
        {
            GD.PushError($"[GodotEnhancedInput] {method}: expected a ContextHandle, HapticHandle, ActionSubscription, InjectionHandle, VirtualControlHandle or another InputScope; got {(item == null ? "null" : item.GetClass())}.");
            return null;
        }
        return Keep(item);
    }

    // release: what kept items threw is reported, not thrown.
    [IgnoreMember]
    private void ScriptRelease(string method)
    {
        try { Release(); }
        catch (AggregateException e) { GD.PushError($"[GodotEnhancedInput] scope.{method}: {e.Message}"); }
    }

    public override string ToString() => $"scope of {(_user != null ? _user.Id.ToString() : "a player")}{(!IsInstanceValid(this) ? " (disposed handle)" : _active ? "" : " (released)")}";
}
