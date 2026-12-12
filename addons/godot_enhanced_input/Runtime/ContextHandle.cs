using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// One hold on an active context (api-proposal.md §2.3), made by <see cref="InputUser.PushContext(EnhancedInputMappingContext, int?, ContextOptions?)"/>.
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

    internal ContextHandle(InputPlayer runtime, EnhancedInputMappingContext context, object activation,
                           ContextConflict conflict = ContextConflict.None)
    {
        _runtime = runtime;
        _conflict = conflict;
        _owner = runtime?.OwningUser;
        _context = context;
        _activation = activation;
    }

    /// <summary>The handle, checked: a disposed one is no way to the hold (every member throws).</summary>
    private ContextHandle Live => IsInstanceValid(this)
        ? this
        : throw new ObjectDisposedException(nameof(ContextHandle), "This context handle was disposed (which released its hold).");

    /// <summary>The user the context is active on (null only for an internal runtime's handle).</summary>
    public InputUser User => Live._owner?.View();

    internal InputPlayer Player => Live._owner == null ? _runtime : null;

    internal UserState Owner => _owner;

    /// <summary>The context.</summary>
    public EnhancedInputMappingContext Context => Live._context;

    private readonly EnhancedInputMappingContext _context;
    private readonly ContextConflict _conflict;

    /// <summary>
    /// What this hold asked for and did not get, because it joined an activation that was already in place: an
    /// explicit priority other than the activation's, or options other than its options. <see cref="ContextConflict.None"/>
    /// when the push started the activation or asked for nothing it lacks (a priority or options left out ask for
    /// nothing; options given, even the defaults, ask for exactly those). Fixed at the push: it is the push's result, not
    /// the activation's state, so settling a priority conflict with <see cref="InputUser.SetContextPriority"/> (or any later
    /// change) leaves it as it was.
    /// </summary>
    public ContextConflict Conflict => Live._conflict;

    /// <summary>
    /// True while this handle holds the context: false once released, once the context was removed another way
    /// (<see cref="InputUser.ForceRemoveContext"/>, <see cref="InputUser.ClearAllContexts"/>, a forced switch), and once its user closed.
    /// </summary>
    public bool IsActive => Live.Holds;

    internal bool Holds => !_released && (_owner == null || _owner.IsOpen) && InputPlayer.IsHeld(_activation);

    /// <summary>Releases this hold (once); the context is removed when nothing else holds it.</summary>
    public void Release()
    {
        if (Live.ReleaseHold()) _owner?.RaiseContextsChanged();
    }

    /// <summary>Releases this hold without telling anyone; true when that removed the context. Never throws.</summary>
    internal bool ReleaseHold()
    {
        if (_released) return false;
        _released = true;
        if (_owner is { IsOpen: false } || !IsInstanceValid(_runtime)) return false;   // a closing user lets go of everything itself
        bool held = InputPlayer.IsHeld(_activation);
        _runtime.ReleaseHandle(_activation);
        return held && !InputPlayer.IsHeld(_activation);
    }

    /// <summary>Releases the hold, then disposes the wrapper (Godot's) whatever happens, so <c>using</c> releases it.</summary>
    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing && ReleaseHold()) _owner?.RaiseContextsChanged();
        }
        finally { base.Dispose(disposing); }
    }

    /// <summary>GDScript: releases this hold (<see cref="Release"/>).</summary>
    public void release() => Release();

    /// <summary>GDScript: whether this handle still holds the context.</summary>
    public bool is_active() => IsActive;

    /// <summary>GDScript: the context.</summary>
    public EnhancedInputMappingContext get_context() => Context;

    /// <summary>GDScript: what this hold asked for and did not get (<see cref="Conflict"/>), as <see cref="ContextConflict"/> flags.</summary>
    public int get_conflict() => (int)Conflict;

    /// <summary>GDScript: the user (null for a player's handle).</summary>
    public InputUser get_user() => User;

    public override string ToString()
        => $"{_context?.Id ?? "(no context)"}{(!IsInstanceValid(this) ? " (disposed handle)" : Holds ? "" : " (released)")}";
}

/// <summary>
/// What a <see cref="InputUser.PushContext(EnhancedInputMappingContext, int?, ContextOptions?)"/> asked for and did not get
/// because the context was active already and its activation is shared (see <see cref="ContextHandle.Conflict"/>).
/// </summary>
[Flags]
public enum ContextConflict
{
    /// <summary>The hold got what it asked for.</summary>
    None = 0,
    /// <summary>An explicit priority other than the activation's: the activation kept its priority.</summary>
    Priority = 1,
    /// <summary>Options other than the activation's: the activation kept its options.</summary>
    Options = 2,
}
