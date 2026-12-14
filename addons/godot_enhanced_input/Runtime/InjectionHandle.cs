using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// One owner's continuous injection into an action, made by <see cref="InputUser.BeginInjection(EnhancedInputAction, ActionValue)"/>.
/// The action gets the handle's value on every tick until <see cref="Release"/> (its input is let go) or
/// <see cref="Cancel"/> (cut off). Each handle is its own contributor: several systems can feed one action, and one
/// ending leaves the others' input alone. Together they give the strongest numeric value, or the newest actuated
/// structured sample.
/// <para>
/// Disposing it in C# releases it, so <c>using</c> works; an <see cref="InputScope"/> can keep it. Dropping it does not
/// release it. <see cref="InputUser.ClearInput"/> and closing the user end every handle.
/// </para>
/// </summary>
[GlobalClass]
public sealed partial class InjectionHandle : RefCounted
{
    private readonly InputPlayer _runtime;
    private readonly UserState _owner;
    private readonly EnhancedInputAction _action;
    internal ActionValue HeldValue;
    internal long Sequence;   // when its value was last set, among the action's continuous contributors
    internal bool Ended;

    /// <summary>For Godot only: a handle made this way injects nothing.</summary>
    public InjectionHandle() => Ended = true;

    internal InjectionHandle(InputPlayer runtime, EnhancedInputAction action, ActionValue value)
    {
        _runtime = runtime;
        _owner = runtime?.OwningUser;
        _action = action;
        HeldValue = value;
    }

    /// <summary>The handle, checked: a disposed one is no way to the injection (every member throws).</summary>
    private InjectionHandle Live => IsInstanceValid(this)
        ? this
        : throw new ObjectDisposedException(nameof(InjectionHandle), "This injection handle was disposed (which released it).");

    /// <summary>The user the action is injected on (null only for an internal runtime's handle).</summary>
    public InputUser User => Live._owner?.View();

    /// <summary>The action injected.</summary>
    public EnhancedInputAction Action => Live._action;

    internal EnhancedInputAction InjectedAction => _action;

    /// <summary>The value this handle gives (the last one set, also once it has ended).</summary>
    public ActionValue Value => Live.HeldValue;

    /// <summary>
    /// True while the handle injects: false once released or canceled, once <see cref="InputUser.ClearInput"/> cut
    /// everything off, once its user closed, and for a handle begun while a replay played (live input is ignored then).
    /// </summary>
    public bool IsActive => Live.Injects;

    private bool Injects => !Ended && (_owner == null || _owner.IsOpen) && IsInstanceValid(_runtime);

    /// <summary>Changes the value given from the next tick on. False (and nothing changes) when the handle is not active.</summary>
    /// <remarks>A value with a number that is NaN or an infinity is refused with an error: false, and nothing changes.</remarks>
    public bool Update(ActionValue value) => Live.Injects && _runtime.UpdateInjection(this, value);

    /// <summary>
    /// Changes the value given from the next tick on (numbers as in <see cref="InputUser.Inject(EnhancedInputAction, Vector4)"/>).
    /// False when the handle is not active (checked first). A structured action other than an option takes a whole <see cref="ActionValue"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The action is a structured kind numbers cannot make.</exception>
    public bool Update(Vector4 value) => Live.Injects && Update(FromNumbers(_action, value));

    /// <inheritdoc cref="Update(Vector4)"/>
    public bool Update(bool value) => Update(Lanes.Of(value));

    /// <inheritdoc cref="Update(Vector4)"/>
    public bool Update(float value) => Update(Lanes.Of(value));

    /// <inheritdoc cref="Update(Vector4)"/>
    public bool Update(Vector2 value) => Update(Lanes.Of(value));

    /// <inheritdoc cref="Update(Vector4)"/>
    public bool Update(Vector3 value) => Update(Lanes.Of(value));

    /// <inheritdoc cref="Update(Vector4)"/>
    public bool Update(Quaternion value) => Update(Lanes.Of(value));

    /// <summary>
    /// Stops injecting (once): the action ends as when its input is let go, unless another contributor still holds it.
    /// A press that started this tick is still seen once.
    /// </summary>
    public void Release() => Live.End(null);

    /// <summary>
    /// Stops injecting (once), cut off: when nothing else holds the action, it ends canceled with
    /// <paramref name="reason"/>, so release-based triggers do not fire.
    /// </summary>
    public void Cancel(InputEndReason reason = InputEndReason.Cleared) => Live.End(reason);

    // Never throws.
    internal void End(InputEndReason? cut)
    {
        if (Ended) return;
        if (!Injects)
        {
            Ended = true;   // its user closed: the injection went with it
            return;
        }
        _runtime.EndInjection(this, cut);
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

    /// <summary>Numbers as an action's value; a structured kind other than an option cannot be made from them.</summary>
    internal static ActionValue FromNumbers(EnhancedInputAction action, Vector4 value)
    {
        var kind = action.ValueKind;
        if (kind == ActionValueKind.Enum)
            return value == Vector4.Zero ? ActionValue.Zero(kind) : ActionValue.FromOption((int)MathF.Round(value.X, MidpointRounding.AwayFromZero), actuated: true);
        if (ValueFields.IsStructured(kind))
            throw new ArgumentException($"{action} is a {kind} action: plain numbers cannot make a {kind} sample; give a whole ActionValue.", nameof(value));
        return new ActionValue(kind, value);
    }

    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    /// <summary>
    /// GDScript: changes the value given (as <see cref="InputUser.inject"/> takes it: a bool, number, vector, Quaternion,
    /// or a Dictionary for a structured sample). False with an error for a value the action cannot take; false when the
    /// handle is not active.
    /// </summary>
    public bool update(Variant value)
    {
        if (!Live.Injects) return false;
        if (!ScriptSamples.TryValue(_action, value, out var v, out var why))
        {
            GD.PushError($"[GodotEnhancedInput] update: {why}.");
            return false;
        }
        return Update(v);
    }

    /// <summary>GDScript: stops injecting (<see cref="Release"/>).</summary>
    public void release() => Release();

    /// <summary>GDScript: stops injecting, cut off (<see cref="Cancel"/> with <see cref="InputEndReason.Cleared"/>).</summary>
    public void cancel() => Cancel();

    /// <summary>
    /// GDScript: stops injecting, cut off with a reason (<see cref="Cancel"/>): an <see cref="InputEndReason"/> as an int
    /// or by name ("FocusLost"). False, with an error, for no such reason (the handle then goes on).
    /// </summary>
    public bool cancel_with_reason(Variant reason)
    {
        _ = Live;
        if (ScriptReads.EndReason(reason, "cancel_with_reason") is not { } why) return false;
        Cancel(why);
        return true;
    }

    /// <summary>GDScript: whether the handle still injects.</summary>
    public bool is_active() => IsActive;

    /// <summary>GDScript: the action.</summary>
    public EnhancedInputAction get_action() => Action;

    /// <summary>GDScript: the value the handle gives (<see cref="Value"/>, also once it ended), as <c>user.read</c> gives a value.</summary>
    public Godot.Collections.Dictionary get_value() => ScriptValues.ValueData(Value);

    /// <summary>GDScript: the user (null for a user's handle).</summary>
    public InputUser get_user() => User;

    public override string ToString()
        => $"injection into {_action?.Id ?? "(no action)"}{(!IsInstanceValid(this) ? " (disposed handle)" : Injects ? "" : " (ended)")}";
}

/// <summary>
/// Values given from code (injections, virtual controls) must be finite numbers: NaN or an infinity is an error there,
/// refused before it reaches an action or a recording, as other refused calls are: an error is reported and nothing
/// changes (no exception). A broken device sample is dropped where it comes in, without an error (RawInputState.ApplyEvent,
/// InputPlayer.Receive*): the control keeps its last valid value.
/// </summary>
internal static class FiniteInput
{
    public static bool IsFinite(Vector4 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && float.IsFinite(v.W);

    /// <summary>Every number of the value (its four lanes) is finite. A custom payload is not looked into.</summary>
    public static bool IsFinite(in ActionValue value)
        => IsFinite(value.Raw) && IsFinite(value.Lane1) && IsFinite(value.Lane2) && IsFinite(value.Lane3);

    public const string Problem = "is not a finite number (NaN or an infinity): values given from code must be finite";

    /// <summary>True, with an error naming <paramref name="method"/>, when a number of the value is NaN or an infinity.</summary>
    public static bool Refuses(Vector4 value, string method)
    {
        if (IsFinite(value)) return false;
        GD.PushError($"[GodotEnhancedInput] {method}: {value} {Problem}; nothing changes.");
        return true;
    }

    /// <inheritdoc cref="Refuses(Vector4, string)"/>
    public static bool Refuses(in ActionValue value, string method)
    {
        if (IsFinite(value)) return false;
        GD.PushError($"[GodotEnhancedInput] {method}: the {value.Kind} value {Problem}; nothing changes.");
        return true;
    }
}
