using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// GDScript's getters, shared by <see cref="InputUser"/> and <see cref="InputFrame"/>: one getter
/// per type <c>Read&lt;T&gt;</c> reads, through the same conversion. GDScript never throws: an unknown action, an
/// incompatible kind or an unsupported type reports an error and returns the neutral value.
/// </summary>
internal static class ScriptReads
{
    /// <summary>An action given as the resource, its id or its name, through <paramref name="find"/> (null, with an error, when unknown or ambiguous).</summary>
    public static EnhancedInputAction Action(Variant action, Func<string, EnhancedInputAction> find, string method)
    {
        if (action.VariantType == Variant.Type.Object)
        {
            if (action.AsGodotObject() is EnhancedInputAction resource) return resource;
            GD.PushError($"[GodotEnhancedInput] {method}: expected an EnhancedInputAction, its id or its name.");
            return null;
        }
        var key = action.AsString();
        try
        {
            if (!string.IsNullOrEmpty(key) && find?.Invoke(key) is { } found) return found;
            GD.PushError($"[GodotEnhancedInput] {method}: no action \"{key}\".");
        }
        catch (ArgumentException e) { GD.PushError($"[GodotEnhancedInput] {method}: {e.Message}"); }
        return null;
    }

    /// <summary>A typed read (see <see cref="ValueReads.TryConvert{T}(EnhancedInputAction, in ActionFacts, out T, out Exception)"/>): the neutral value, with an error, when it makes no sense.</summary>
    public static T Get<T>(EnhancedInputAction action, in ActionFacts facts, string method, T neutral = default)
    {
        if (action == null) return neutral;
        if (ValueReads.TryConvert(action, facts, out T value, out var error) || error == null) return value;
        GD.PushError($"[GodotEnhancedInput] {method}: {error.Message}");
        return neutral;
    }

    /// <summary>Whether there is a usable value of the action's own kind (TryRead's answer).</summary>
    public static bool Has(EnhancedInputAction action, in ActionFacts facts) => Status(action, facts) == ReadStatus.Value;

    /// <summary>
    /// Why there is or is not a usable value of the action's own kind (TryRead's status for the type the action reads
    /// as): <see cref="ReadStatus.NoState"/> for no action (unknown to the caller) or no state.
    /// </summary>
    public static ReadStatus Status(EnhancedInputAction action, in ActionFacts facts)
    {
        if (action == null || !facts.Exists) return ReadStatus.NoState;
        var value = facts.Value;
        return action.ValueKind switch
        {
            ActionValueKind.Enum => value.IsPresent ? ReadStatus.Value : ReadStatus.Absent,
            ActionValueKind.Pose3D or ActionValueKind.Pose2D or ActionValueKind.Ray3D or ActionValueKind.TouchContact
                or ActionValueKind.PenSample or ActionValueKind.Skeleton or ActionValueKind.Custom
                => !value.IsPresent ? ReadStatus.Absent : value.IsValid ? ReadStatus.Value : ReadStatus.Invalid,
            _ => ReadStatus.Value,
        };
    }

    /// <summary>A structured value as a Dictionary: an absent one of <paramref name="kind"/>, with an error, for an action of another kind.</summary>
    public static Godot.Collections.Dictionary Structured(EnhancedInputAction action, in ActionFacts facts, ActionValueKind kind,
                                                          Func<ActionValue, Godot.Collections.Dictionary> build, string method)
    {
        if (action == null) return build(ActionValue.Zero(kind));
        if (action.ValueKind != kind)
        {
            GD.PushError($"[GodotEnhancedInput] {method}: {action} is a {action.ValueKind} action, not {kind}.");
            return build(ActionValue.Zero(kind));
        }
        return build(facts.Exists ? facts.Value : ActionValue.Zero(kind));
    }

    /// <summary>A value GDScript gives (bool, int, float, Vector2, Vector3, Vector4, Quaternion) as the numbers it injects.</summary>
    public static bool Numbers(Variant value, out Quaternion? rotation, out Vector4 numbers)
    {
        rotation = null;
        numbers = Vector4.Zero;
        switch (value.VariantType)
        {
            case Variant.Type.Bool: numbers = Lanes.Of(value.AsBool()); return true;
            case Variant.Type.Int:
            case Variant.Type.Float: numbers = Lanes.Of((float)value.AsDouble()); return true;
            case Variant.Type.Vector2: numbers = Lanes.Of(value.AsVector2()); return true;
            case Variant.Type.Vector3: numbers = Lanes.Of(value.AsVector3()); return true;
            case Variant.Type.Vector4: numbers = value.AsVector4(); return true;
            case Variant.Type.Quaternion: rotation = value.AsQuaternion(); return true;
            default: return false;
        }
    }

    /// <summary>
    /// A virtual control's value (<see cref="Numbers"/>); false, with an error, for anything else and for a number that is
    /// NaN or an infinity (as C# refuses it).
    /// </summary>
    public static bool ControlNumbers(Variant value, string method, out Quaternion? rotation, out Vector4 numbers)
    {
        if (!Numbers(value, out rotation, out numbers))
        {
            GD.PushError($"[GodotEnhancedInput] {method}: expected a number, a Vector2, Vector3, Vector4 or a Quaternion; got {value.VariantType}.");
            return false;
        }
        return FiniteNumbers(rotation is { } r ? Lanes.Of(r) : numbers, method);
    }

    /// <summary>True for finite numbers; false, with an error, for NaN or an infinity.</summary>
    public static bool FiniteNumbers(Vector4 numbers, string method)
    {
        if (FiniteInput.IsFinite(numbers)) return true;
        GD.PushError($"[GodotEnhancedInput] {method}: {numbers} {FiniteInput.Problem}.");
        return false;
    }

    /// <summary>
    /// An end reason from GDScript: its int, or its name in any case (a number written as a string is no name). Null,
    /// with an error, for anything else.
    /// </summary>
    public static InputEndReason? EndReason(Variant value, string method)
    {
        if (value.VariantType == Variant.Type.Int && value.AsInt64() is >= int.MinValue and <= int.MaxValue
            && (InputEndReason)value.AsInt32() is var numbered && Enum.IsDefined(numbered)) return numbered;
        if (value.VariantType is Variant.Type.String or Variant.Type.StringName)
            foreach (var defined in Enum.GetValues<InputEndReason>())
                if (string.Equals(defined.ToString(), value.AsString(), StringComparison.OrdinalIgnoreCase)) return defined;
        GD.PushError($"[GodotEnhancedInput] {method}: no end reason \"{value}\".");
        return null;
    }

    /// <summary>An end reason from GDScript, as <see cref="EndReason"/> reads it: an ArgumentException (reported by the binding) for anything else.</summary>
    public static InputEndReason EndReasonOf(Variant value)
    {
        if (value.VariantType == Variant.Type.Int && value.AsInt64() is >= int.MinValue and <= int.MaxValue
            && (InputEndReason)value.AsInt32() is var numbered && Enum.IsDefined(numbered)) return numbered;
        if (value.VariantType is Variant.Type.String or Variant.Type.StringName)
            foreach (var defined in Enum.GetValues<InputEndReason>())
                if (string.Equals(defined.ToString(), value.AsString(), StringComparison.OrdinalIgnoreCase)) return defined;
        throw new ArgumentException($"no end reason \"{value}\".");
    }

    /// <summary>A priority from GDScript: null (the context's default) or a whole number; anything else is an ArgumentException.</summary>
    public static int? Priority(Variant priority) => priority.VariantType switch
    {
        Variant.Type.Nil => null,
        Variant.Type.Int when priority.AsInt64() is >= int.MinValue and <= int.MaxValue => priority.AsInt32(),
        Variant.Type.Float when priority.AsDouble() is var d && d == Math.Floor(d) && d >= int.MinValue && d <= int.MaxValue => (int)d,
        _ => throw new ArgumentException($"a priority is a whole number or null; got {priority.VariantType} {priority}."),
    };

    private const string IgnoreHeldKey = "ignore_held_sources_until_released";

    /// <summary>
    /// Context options from GDScript: null (none asked for), or a Dictionary of known keys with bool values (exactly those
    /// options, a key left out at its default: {} asks for the defaults); anything else is an ArgumentException.
    /// </summary>
    public static ContextOptions? Options(Variant options)
    {
        if (options.VariantType == Variant.Type.Nil) return null;
        if (options.VariantType != Variant.Type.Dictionary)
            throw new ArgumentException($"options are null or a Dictionary; got {options.VariantType}.");
        var result = new ContextOptions();
        foreach (var (key, value) in options.AsGodotDictionary())
        {
            if (key.AsString() != IgnoreHeldKey)
                throw new ArgumentException($"unknown context option \"{key}\" (known: {IgnoreHeldKey}).");
            if (value.VariantType != Variant.Type.Bool)
                throw new ArgumentException($"the option {IgnoreHeldKey} is a bool; got {value.VariantType}.");
            result.IgnoreHeldSourcesUntilReleased = value.AsBool();
        }
        return result;
    }

    /// <summary>An optional value from GDScript: null, or a value of the type (an int for a float); anything else is an ArgumentException.</summary>
    public static float? OptionalFloat(Variant value) => value.VariantType switch
    {
        Variant.Type.Nil => null,
        Variant.Type.Float or Variant.Type.Int => (float)value.AsDouble(),
        _ => throw Expected(Variant.Type.Float, value),
    };

    /// <inheritdoc cref="OptionalFloat"/>
    public static Vector2? OptionalVector2(Variant value)
        => value.VariantType == Variant.Type.Nil ? null : value.VariantType == Variant.Type.Vector2 ? value.AsVector2() : throw Expected(Variant.Type.Vector2, value);

    /// <inheritdoc cref="OptionalFloat"/>
    public static Basis? OptionalBasis(Variant value)
        => value.VariantType == Variant.Type.Nil ? null : value.VariantType == Variant.Type.Basis ? value.AsBasis() : throw Expected(Variant.Type.Basis, value);

    /// <inheritdoc cref="OptionalFloat"/>
    public static Transform2D? OptionalTransform2D(Variant value)
        => value.VariantType == Variant.Type.Nil ? null : value.VariantType == Variant.Type.Transform2D ? value.AsTransform2D() : throw Expected(Variant.Type.Transform2D, value);

    /// <summary>A device kind from GDScript as an int (64-bit, never cut to its low bits), −1 (any negative) for the last used one; an ArgumentException for an undefined one.</summary>
    public static InputDeviceKind? DeviceKindOrLast(long kind) => kind < 0 ? null : Defined<InputDeviceKind>(kind);

    /// <summary>A joypad style from GDScript as an int (64-bit, never cut to its low bits), −1 (any negative) for the detected one; an ArgumentException for an undefined one.</summary>
    public static JoypadStyle? StyleOrDetected(long style) => style < 0 ? null : Defined<JoypadStyle>(style);

    /// <summary>A forced joypad style from GDScript: null (detected) or a defined style as an int; anything else is an ArgumentException.</summary>
    public static JoypadStyle? OptionalJoypadStyle(Variant style) => style.VariantType switch
    {
        Variant.Type.Nil => null,
        Variant.Type.Int => Defined<JoypadStyle>(style.AsInt64()),
        _ => throw new ArgumentException($"expected null or a JoypadStyle as an int, got {style.VariantType}."),
    };

    private static T Defined<T>(long value) where T : struct, Enum
    {
        foreach (var defined in Enum.GetValues<T>())
            if (Convert.ToInt64(defined) == value) return defined;
        throw new ArgumentException($"no {typeof(T).Name} {value} ({string.Join(", ", Enum.GetNames<T>())}, by their number).");
    }

    private static ArgumentException Expected(Variant.Type type, Variant value) => new($"expected null or a {type}, got {value.VariantType}.");

    /// <summary>
    /// Event flags from GDScript: an int of <see cref="ActionEvents"/>, or a name ("triggered") or an array of names. Null
    /// for an int with a bit that is no event (a 64-bit int is never cut to its low bits).
    /// </summary>
    public static ActionEvents? Events(Variant events)
    {
        switch (events.VariantType)
        {
            case Variant.Type.Int:
                long flags = events.AsInt64();
                return (flags & ~(long)ActionEvents.All) == 0 ? (ActionEvents)flags : null;
            case Variant.Type.String:
            case Variant.Type.StringName: return Event(events.AsString());
            case Variant.Type.Array:
                var all = ActionEvents.None;
                foreach (var item in events.AsGodotArray())
                {
                    if (Event(item.AsString()) is not { } one) return null;
                    all |= one;
                }
                return all;
            default: return null;
        }
    }

    private static ActionEvents? Event(string name) => name?.ToLowerInvariant() switch
    {
        "started" => ActionEvents.Started,
        "ongoing" => ActionEvents.Ongoing,
        "triggered" => ActionEvents.Triggered,
        "completed" => ActionEvents.Completed,
        "canceled" => ActionEvents.Canceled,
        _ => null,
    };
}
