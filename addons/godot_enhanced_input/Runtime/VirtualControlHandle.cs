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
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    [IgnoreMember]
    private readonly InputPlayer _runtime;
    private readonly UserState _owner;
    [IgnoreMember]
    private readonly string _name;
    [IgnoreMember]
    internal Vector4 HeldValue;
    [IgnoreMember]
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
    [IgnoreMember]
    private VirtualControlHandle Live => IsInstanceValid(this)
        ? this
        : throw new ObjectDisposedException(nameof(VirtualControlHandle), "This virtual control handle was disposed (which released it).");

    /// <summary>The user the control belongs to (null only for an internal runtime's handle).</summary>
    [IgnoreMember]
    public InputUser User => Live._owner?.View();

    /// <summary>The virtual control's name.</summary>
    [IgnoreMember]
    public string ControlName => Live._name;

    [IgnoreMember]
    internal string ControlKey => _name;

    /// <summary>The value this handle gives (the last one set, also once it has ended).</summary>
    [IgnoreMember]
    public Vector4 Value => Live.HeldValue;

    /// <summary>
    /// True while the handle holds the control: false once released or canceled, once the control or all input was cut
    /// off, once its user closed, and for a handle made while a replay played (live input is ignored then).
    /// </summary>
    [IgnoreMember]
    public bool IsActive => Live.Holds;

    [IgnoreMember]
    private bool Holds => !Ended && (_owner == null || _owner.IsOpen) && IsInstanceValid(_runtime);

    /// <summary>Changes the value this handle gives. False (and nothing changes) when the handle is not active.</summary>
    /// <remarks>A value with a number that is NaN or an infinity is refused with an error: false, and nothing changes.</remarks>
    [IgnoreMember]
    [ScriptBind("set_value", Via = nameof(ScriptSetValue))]
    public bool SetValue(Vector4 value) => Live.Holds && _runtime.UpdateVirtualHold(this, value);

    /// <inheritdoc cref="SetValue(Vector4)"/>
    [IgnoreMember]
    public bool SetValue(float value) => SetValue(Lanes.Of(value));

    /// <inheritdoc cref="SetValue(Vector4)"/>
    [IgnoreMember]
    public bool SetValue(Vector2 value) => SetValue(Lanes.Of(value));

    /// <inheritdoc cref="SetValue(Vector4)"/>
    [IgnoreMember]
    public bool SetValue(Vector3 value) => SetValue(Lanes.Of(value));

    /// <inheritdoc cref="SetValue(Vector4)"/>
    [IgnoreMember]
    public bool SetValue(Quaternion value) => SetValue(Lanes.Of(value));

    /// <summary>
    /// Lets go (once): the control gives what the other contributors hold, or zero (a release) when none does.
    /// </summary>
    [IgnoreMember]
    public void Release() => Live.End(null);

    /// <summary>
    /// Lets go (once), cut off: when nothing else holds the control, it ends canceled with <paramref name="reason"/>,
    /// so release-based triggers do not fire.
    /// </summary>
    [IgnoreMember]
    [ScriptBind("cancel", Via = nameof(ScriptCancel))]
    [ScriptBind("cancel_with_reason", Via = nameof(ScriptCancelWithReason))]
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
    [IgnoreMember]
    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing) End(null);
        }
        finally { base.Dispose(disposing); }
    }

    // ------------------------------------------------------------------
    //  GDScript: generated from the members above; these adapters take a script's value and an end reason as an int
    //  or by name ("FocusLost"; false, with an error, for no such reason, and the handle then goes on).
    // ------------------------------------------------------------------

    // set_value: a number, Vector2/3/4 or Quaternion; false when the handle is not active.
    [IgnoreMember]
    private bool ScriptSetValue(Variant value, string method)
    {
        if (!Live.Holds) return false;
        if (!ScriptReads.ControlNumbers(value, method, out var rotation, out var numbers)) return false;
        return SetValue(rotation is { } r ? Lanes.Of(r) : numbers);
    }

    [IgnoreMember]
    private void ScriptCancel(string method) => Cancel();

    [IgnoreMember]
    private bool ScriptCancelWithReason(Variant reason, string method)
    {
        _ = Live;
        if (ScriptReads.EndReason(reason, method) is not { } why) return false;
        Cancel(why);
        return true;
    }

    public override string ToString()
        => $"hold on virtual control \"{_name}\"{(!IsInstanceValid(this) ? " (disposed handle)" : Holds ? "" : " (ended)")}";
}
