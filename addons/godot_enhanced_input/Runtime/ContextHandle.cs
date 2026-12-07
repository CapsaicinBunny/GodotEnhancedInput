using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// One hold on an active context (api-proposal.md §2.3), made by <see cref="InputUser.PushContext(EnhancedInputMappingContext, int?, ContextOptions)"/>.
/// The context stays active until every hold on it is released. <see cref="Release"/> releases this hold, once;
/// releasing it again, or after the context was removed another way, does nothing. Disposing it in C# releases it too,
/// so <c>using</c> works. Dropping it does not release it: a context pushed for the user's whole life can ignore its
/// handle. It keeps no state the user needs.
/// </summary>
[GlobalClass]
public sealed partial class ContextHandle : RefCounted
{
    private readonly InputPlayer _runtime;
    private readonly UserState _owner;
    private readonly object _activation;
    private bool _released;

    /// <summary>For Godot only: a handle made this way holds nothing.</summary>
    public ContextHandle() => _released = true;

    internal ContextHandle(InputPlayer runtime, EnhancedInputMappingContext context, object activation)
    {
        _runtime = runtime;
        _owner = runtime?.OwningUser;
        Context = context;
        _activation = activation;
    }

    /// <summary>The user the context is active on, or null for a player's handle.</summary>
    public InputUser User => _owner?.View();

    /// <summary>The player the context is active on, or null for a user's handle.</summary>
    public InputPlayer Player => _owner == null ? _runtime : null;

    internal UserState Owner => _owner;

    /// <summary>The context.</summary>
    public EnhancedInputMappingContext Context { get; }

    /// <summary>
    /// True while this handle holds the context: false once released, once the context was removed another way
    /// (<see cref="InputUser.RemoveContext"/>, <see cref="InputUser.ClearContexts"/>, a switch), and once its user closed.
    /// </summary>
    public bool IsActive => !_released && (_owner == null || _owner.IsOpen) && InputPlayer.IsHeld(_activation);

    /// <summary>Releases this hold (once); the context is removed when nothing else holds it.</summary>
    public void Release()
    {
        if (ReleaseHold()) _owner?.RaiseContextsChanged();
    }

    /// <summary>Releases this hold without telling anyone; true when that removed the context.</summary>
    internal bool ReleaseHold()
    {
        if (_released) return false;
        _released = true;
        if (_owner is { IsOpen: false } || !IsInstanceValid(_runtime)) return false;   // a closing user lets go of everything itself
        bool held = InputPlayer.IsHeld(_activation);
        _runtime.ReleaseHandle(_activation);
        return held && !InputPlayer.IsHeld(_activation);
    }

    /// <summary>Releases the hold, then disposes the wrapper (Godot's), so <c>using</c> releases it.</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing) Release();
        base.Dispose(disposing);
    }

    /// <summary>GDScript: releases this hold (<see cref="Release"/>).</summary>
    public void release() => Release();

    /// <summary>GDScript: whether this handle still holds the context.</summary>
    public bool is_active() => IsActive;

    /// <summary>GDScript: the context.</summary>
    public EnhancedInputMappingContext get_context() => Context;

    /// <summary>GDScript: the user (null for a player's handle).</summary>
    public InputUser get_user() => User;

    public override string ToString() => $"{Context?.Id ?? "(no context)"}{(IsActive ? "" : " (released)")}";
}
