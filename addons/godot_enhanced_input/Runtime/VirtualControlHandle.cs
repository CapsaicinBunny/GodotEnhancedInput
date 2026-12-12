using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// One owner's hold on a named virtual control, made by <see cref="InputUser.HoldVirtualControl(string, Vector4)"/>.
/// The control gives the handle's value until <see cref="Release"/> or <see cref="Cancel"/>. Several handles (two on-screen
/// buttons sharing a name, say) can hold one name: the control gives the strongest value (the largest length), and one
/// letting go leaves the others' input alone. <see cref="InputUser.SetVirtualControl(string, Vector4)"/> counts as one
/// more contributor; <see cref="InputUser.CancelVirtualControl"/> cuts the control off and ends every handle on it.
/// <para>
/// Disposing it in C# releases it, so <c>using</c> works; an <see cref="InputScope"/> can keep it. Dropping it does not
/// release it. <see cref="InputUser.ClearInput"/> and closing the user end every handle.
/// </para>
/// </summary>
[GlobalClass]
public sealed partial class VirtualControlHandle : RefCounted
{
    private readonly InputPlayer _runtime;
    private readonly UserState _owner;
    private readonly string _name;
    internal Vector4 HeldValue;
    internal bool Ended;

    /// <summary>For Godot only: a handle made this way holds nothing.</summary>
    public VirtualControlHandle() => Ended = true;

    internal VirtualControlHandle(InputPlayer runtime, string name, Vector4 value)
    {
        _runtime = runtime;
        _owner = runtime?.OwningUser;
        _name = name ?? string.Empty;
        HeldValue = value;
    }

    /// <summary>The handle, checked: a disposed one is no way to the hold (every member throws).</summary>
    private VirtualControlHandle Live => IsInstanceValid(this)
        ? this
        : throw new ObjectDisposedException(nameof(VirtualControlHandle), "This virtual control handle was disposed (which released it).");

    /// <summary>The user the control belongs to (null only for an internal runtime's handle).</summary>
    public InputUser User => Live._owner?.View();

    /// <summary>The virtual control's name.</summary>
    public string ControlName => Live._name;

    internal string ControlKey => _name;

    /// <summary>The value this handle gives (the last one set, also once it has ended).</summary>
    public Vector4 Value => Live.HeldValue;

    /// <summary>
    /// True while the handle holds the control: false once released or canceled, once the control or all input was cut
    /// off, once its user closed, and for a handle made while a replay played (live input is ignored then).
    /// </summary>
    public bool IsActive => Live.Holds;

    private bool Holds => !Ended && (_owner == null || _owner.IsOpen) && IsInstanceValid(_runtime);

    /// <summary>Changes the value this handle gives. False (and nothing changes) when the handle is not active.</summary>
    public bool SetValue(Vector4 value) => Live.Holds && _runtime.UpdateVirtualHold(this, value);

    /// <inheritdoc cref="SetValue(Vector4)"/>
    public bool SetValue(float value) => SetValue(new Vector4(value, 0f, 0f, 0f));

    /// <inheritdoc cref="SetValue(Vector4)"/>
    public bool SetValue(Vector2 value) => SetValue(new Vector4(value.X, value.Y, 0f, 0f));

    /// <inheritdoc cref="SetValue(Vector4)"/>
    public bool SetValue(Vector3 value) => SetValue(new Vector4(value.X, value.Y, value.Z, 0f));

    /// <inheritdoc cref="SetValue(Vector4)"/>
    public bool SetValue(Quaternion value) => SetValue(ActionValue.FromQuaternion(value));

    /// <summary>
    /// Lets go (once): the control gives what the other contributors hold, or zero (a release) when none does.
    /// </summary>
    public void Release() => Live.End(null);

    /// <summary>
    /// Lets go (once), cut off: when nothing else holds the control, it ends canceled with <paramref name="reason"/>,
    /// so release-based triggers do not fire.
    /// </summary>
    public void Cancel(InputEndReason reason = InputEndReason.Cleared) => Live.End(reason);

    // Never throws.
    internal void End(InputEndReason? cut)
    {
        if (Ended) return;
        if (!Holds)
        {
            Ended = true;   // its user closed: the control went with it
            return;
        }
        _runtime.EndVirtualHold(this, cut);
    }

    /// <summary>Releases the handle, then disposes the wrapper (Godot's) whatever happens, so <c>using</c> releases it.</summary>
    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing) End(null);
        }
        finally { base.Dispose(disposing); }
    }

    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    /// <summary>GDScript: changes the value (a number, Vector2/3/4 or Quaternion). False when the handle is not active.</summary>
    public bool set_value(Variant value)
    {
        if (!Live.Holds) return false;
        if (!ScriptReads.Numbers(value, out var rotation, out var numbers))
        {
            GD.PushError($"[GodotEnhancedInput] set_value: expected a number, a Vector2, Vector3, Vector4 or a Quaternion; got {value.VariantType}.");
            return false;
        }
        return SetValue(rotation is { } r ? ActionValue.FromQuaternion(r) : numbers);
    }

    /// <summary>GDScript: lets go (<see cref="Release"/>).</summary>
    public void release() => Release();

    /// <summary>GDScript: lets go, cut off (<see cref="Cancel"/> with <see cref="InputEndReason.Cleared"/>).</summary>
    public void cancel() => Cancel();

    /// <summary>
    /// GDScript: lets go, cut off with a reason (<see cref="Cancel"/>): an <see cref="InputEndReason"/> as an int or by
    /// name ("FocusLost"). False, with an error, for no such reason (the handle then goes on).
    /// </summary>
    public bool cancel_with_reason(Variant reason)
    {
        _ = Live;
        if (!InjectionHandle.TryReason(reason, out var why))
        {
            GD.PushError($"[GodotEnhancedInput] cancel_with_reason: no end reason \"{reason}\".");
            return false;
        }
        Cancel(why);
        return true;
    }

    /// <summary>GDScript: whether the handle still holds the control.</summary>
    public bool is_active() => IsActive;

    /// <summary>GDScript: the virtual control's name.</summary>
    public string get_control_name() => ControlName;

    /// <summary>GDScript: the value the handle holds (<see cref="Value"/>, also once it ended).</summary>
    public Vector4 get_value() => Value;

    /// <summary>GDScript: the user (null for a player's handle).</summary>
    public InputUser get_user() => User;

    public override string ToString()
        => $"hold on virtual control \"{_name}\"{(!IsInstanceValid(this) ? " (disposed handle)" : Holds ? "" : " (ended)")}";
}
