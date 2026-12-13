using System;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The one way a user's feature object reaches the user: one lifecycle contract for every
/// feature object. Each feature holds one, and none implements its own lookup, lifetime checks or error handling:
/// <list type="bullet">
/// <item>A feature is a handle over the user's state, never over the runtime: keeping one past close keeps nothing
/// alive and never reaches a later user of the same slot.</item>
/// <item>A disposed handle throws on every member (<see cref="Live"/>); the user hands out a fresh one.</item>
/// <item>Reads go through <see cref="Reading"/>: null once the user is closed, so they answer idle or absent.</item>
/// <item>Changes go through <see cref="Changing"/>: <see cref="ObjectDisposedException"/> unless the user is open; the
/// GDScript forms check <see cref="Open"/> (or run through <see cref="Change(string, System.Action)"/>) instead and report an error.</item>
/// <item>GDScript forms never let an exception reach the script: an argument is checked with the helpers below
/// (<see cref="Action"/>, <see cref="Context"/>, <see cref="Binding"/>, <see cref="Named"/>, <see cref="Present"/>,
/// <see cref="Defined{TEnum}"/>, <see cref="Options"/>), and a refusal is reported by <see cref="Error"/> under the
/// feature's script name ("settings.set_flag: …") and answered with the neutral value.</item>
/// </list>
/// Internal composition, not a base class, so none of it is public API.
/// </summary>
internal sealed class FeatureAccess
{
    private readonly GodotObject _handle;
    private readonly UserState _state;
    private readonly string _name;
    private readonly string _script;

    public FeatureAccess(GodotObject handle, UserState state, string name)
    {
        _handle = handle;
        _state = state;
        _name = name;
        _script = ScriptNameOf(name);
    }

    // The name GDScript reaches the feature by: InputUserControlSchemes is user.control_schemes.
    private static string ScriptNameOf(string name)
    {
        if (!name.StartsWith(nameof(InputUser), StringComparison.Ordinal) || name.Length <= nameof(InputUser).Length) return name;
        var script = new System.Text.StringBuilder();
        foreach (char c in name.AsSpan(nameof(InputUser).Length))
        {
            if (char.IsUpper(c) && script.Length > 0) script.Append('_');
            script.Append(char.ToLowerInvariant(c));
        }
        return script.ToString();   // InputUserControlSchemes is user.control_schemes
    }

    /// <summary>The name GDScript reaches the feature by ("settings"), which its errors start with.</summary>
    public string ScriptName => _script;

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

    /// <summary>GDScript: reports a refused call as "[GodotEnhancedInput] settings.set_flag: reason".</summary>
    public void Error(string method, string reason) => GD.PushError($"[GodotEnhancedInput] {_script}.{method}: {reason}");

    /// <summary>GDScript: reports a refused call with its stable code (<see cref="InputDiagnosticCodes.Reported"/>).</summary>
    public void Error(InputDiagnosticCode code, string method, string reason, string subject = null)
        => InputDiagnosticCodes.Error(code, $"{_script}.{method}", reason, action: subject);

    /// <summary>GDScript: whether a change may go ahead; an error when the user is not open.</summary>
    public bool Open(string method)
    {
        if (Live is { IsOpen: true }) return true;
        Error(InputDiagnosticCode.Closed, method, "the user is not open.");
        return false;
    }

    /// <summary>
    /// GDScript: runs a change once the user is open. False, with an error, when it is not, or when the change refuses
    /// its arguments (an <see cref="ArgumentException"/> or <see cref="InvalidOperationException"/>, reported, never
    /// thrown into the script).
    /// </summary>
    public bool Change(string method, System.Action work)
    {
        if (!Open(method)) return false;
        try
        {
            work();
            return true;
        }
        catch (Exception e) when (UserChanges.IsCallerError(e))
        {
            Error(method, e.Message);
            return false;
        }
    }

    /// <summary>GDScript: a change with a result, run as <see cref="Change(string, System.Action)"/> runs one: <paramref name="refused"/> when it cannot run.</summary>
    public T Answer<T>(string method, Func<T> work, T refused)
    {
        T result = refused;
        return Change(method, () => result = work()) ? result : refused;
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
        return ScriptReads.Action(action, key => state?.View().FindAction(key), $"{_script}.{method}");
    }

    /// <summary>GDScript: a change to one action (the resource, its id or its name), run as <see cref="Change(string, System.Action)"/> once the user is open and the action found.</summary>
    public bool ChangeAction(string method, Variant action, Action<EnhancedInputAction> work)
        => Open(method) && Action(action, method) is { } a && Change(method, () => work(a));

    /// <summary>GDScript: a change to one context (the resource, its id or its name), as <see cref="ChangeAction"/>.</summary>
    public bool ChangeContext(string method, Variant context, Action<EnhancedInputMappingContext> work)
        => Open(method) && Context(context, method) is { } c && Change(method, () => work(c));

    /// <summary>GDScript: a binding and the context it is read in (the resource, its id or its name); false, with an error, without either.</summary>
    public bool Binding(ActionBinding binding, Variant context, string method, out EnhancedInputMappingContext resolved)
    {
        resolved = Context(context, method);
        if (binding == null) Error(InputDiagnosticCode.InvalidArgument, method, "no binding.");
        return binding != null && resolved != null;
    }

    /// <summary>GDScript: whether a name is given (not empty); an error, naming <paramref name="what"/>, when it is not.</summary>
    public bool Named(string method, string name, string what)
    {
        _ = Live;
        if (!string.IsNullOrEmpty(name)) return true;
        Error(method, $"no {what}.");
        return false;
    }

    /// <summary>GDScript: whether a name or path is given (not empty, not only white space); an error, naming <paramref name="what"/>, when it is not.</summary>
    public bool NotBlank(string method, string name, string what)
    {
        _ = Live;
        if (!string.IsNullOrWhiteSpace(name)) return true;
        Error(method, $"no {what}.");
        return false;
    }

    /// <summary>GDScript: whether an object argument is given; an error, naming <paramref name="what"/>, when it is null.</summary>
    public bool Present(string method, GodotObject value, string what)
    {
        _ = Live;
        if (value != null) return true;
        Error(method, $"no {what}.");
        return false;
    }

    /// <summary>GDScript: an enum given as its int value; false, with an error naming the values, for an undefined one.</summary>
    public bool Defined<TEnum>(string method, long value, out TEnum result) where TEnum : struct, Enum
    {
        _ = Live;
        foreach (var defined in Enum.GetValues<TEnum>())
            if (Convert.ToInt64(defined, CultureInfo.InvariantCulture) == value)
            {
                result = defined;
                return true;
            }
        result = default;
        Error(method, $"no {typeof(TEnum).Name} {value} ({string.Join(", ", Enum.GetNames<TEnum>())}, by their number).");
        return false;
    }

    /// <summary>GDScript: <see cref="Defined{TEnum}"/>, where a negative value means none (null, and no error).</summary>
    public bool DefinedOrNone<TEnum>(string method, long value, out TEnum? result) where TEnum : struct, Enum
    {
        result = null;
        if (value < 0) return true;
        if (!Defined(method, value, out TEnum defined)) return false;
        result = defined;
        return true;
    }

    /// <summary>
    /// GDScript: an options argument: null (none, <paramref name="fields"/> null) or a Dictionary whose keys are all among
    /// <paramref name="keys"/>. False, with an error, for another type or an unknown key (a typo is never silently ignored).
    /// Read the fields with <see cref="ScriptSamples.Fields"/>, then call <see cref="Done"/>.
    /// </summary>
    public bool Options(string method, Variant options, string[] keys, out ScriptSamples.Fields fields)
    {
        _ = Live;
        fields = null;
        if (options.VariantType == Variant.Type.Nil) return true;
        if (options.VariantType != Variant.Type.Dictionary)
        {
            Error(method, $"expected null or a Dictionary, got {options.VariantType}.");
            return false;
        }
        var data = options.AsGodotDictionary();
        foreach (var key in data.Keys)
            if (key.VariantType is not (Variant.Type.String or Variant.Type.StringName) || Array.IndexOf(keys, key.AsString()) < 0)
            {
                Error(method, $"unknown key \"{key}\" (expected {string.Join(", ", keys)}).");
                return false;
            }
        fields = new ScriptSamples.Fields(data);
        return true;
    }

    /// <summary>GDScript: whether the fields read from an options Dictionary were all of the right type; an error when not.</summary>
    public bool Done(string method, ScriptSamples.Fields fields)
    {
        if (fields == null || fields.Done(out var why)) return true;
        Error(method, why + ".");
        return false;
    }

    /// <summary>GDScript: a context as the resource, its id or its name (null, with an error, when unknown).</summary>
    public EnhancedInputMappingContext Context(Variant context, string method)
    {
        var state = Live;
        if (context.VariantType == Variant.Type.Object)
        {
            if (context.AsGodotObject() is EnhancedInputMappingContext resource) return resource;
            Error(InputDiagnosticCode.InvalidArgument, method, "expected a mapping context, its id or its name.");
            return null;
        }
        try
        {
            if (state?.View().FindContext(context.AsString()) is { } found) return found;
            Error(InputDiagnosticCode.UnknownContext, method, $"no context \"{context.AsString()}\".", context.AsString());
        }
        catch (ArgumentException e) { Error(InputDiagnosticCode.UnknownContext, method, e.Message, context.AsString()); }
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
