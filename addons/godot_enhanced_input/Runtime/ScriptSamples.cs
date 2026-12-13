using System;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Structured samples from GDScript dictionaries, for <c>inject</c> and <c>begin_injection</c>: the same keys the
/// getters return (<c>get_pose</c>, <c>get_pose2d</c>, <c>get_ray</c>, <c>get_touch</c>, <c>get_pen</c>), so a value read
/// can be injected back as it is. Missing keys take the field's neutral value; <c>"present": false</c> gives the absent
/// value; <c>"timestamp"</c> (seconds) sets the sample's time. Skeletons and custom payloads come from C# only.
/// </summary>
internal static class ScriptSamples
{
    /// <summary>
    /// A whole value for <paramref name="action"/> from what GDScript gives: a Dictionary (a structured sample), or a bool,
    /// number, vector or Quaternion (numbers; for a structured kind other than an option, an error). A number that is NaN
    /// or an infinity is an error too.
    /// </summary>
    public static bool TryValue(EnhancedInputAction action, Variant value, out ActionValue result, out string error)
    {
        if (!TryValueOf(action, value, out result, out error)) return false;
        if (FiniteInput.IsFinite(result)) return true;
        error = $"the value {FiniteInput.Problem}";   // as C# refuses it (ArgumentException)
        result = default;
        return false;
    }

    private static bool TryValueOf(EnhancedInputAction action, Variant value, out ActionValue result, out string error)
    {
        result = default;
        error = null;
        var kind = action.ValueKind;
        if (value.VariantType == Variant.Type.Dictionary) return TryFrom(kind, value.AsGodotDictionary(), out result, out error);
        if (!ScriptReads.Numbers(value, out var rotation, out var numbers))
        {
            error = $"expected a bool, a number, a Vector2, Vector3, Vector4, a Quaternion or a Dictionary (a structured sample); got {value.VariantType}";
            return false;
        }
        if (rotation is { } r) numbers = ActionValue.FromQuaternion(r);
        if (kind != ActionValueKind.Enum && ValueFields.IsStructured(kind))
        {
            error = $"{action} is a {kind} action: give a Dictionary with its sample's keys, not plain numbers";
            return false;
        }
        result = InjectionHandle.FromNumbers(action, numbers);
        return true;
    }

    /// <summary>
    /// The sample for <paramref name="kind"/> from a dictionary; false, with why, for a kind built otherwise or a field
    /// given with the wrong type or an impossible value (a missing field takes its neutral value; a field set to null
    /// counts as missing).
    /// </summary>
    public static bool TryFrom(ActionValueKind kind, Godot.Collections.Dictionary data, out ActionValue value, out string error)
    {
        value = default;
        bool sampled = kind is ActionValueKind.Pose3D or ActionValueKind.Pose2D or ActionValueKind.Ray3D or ActionValueKind.TouchContact or ActionValueKind.PenSample;
        if (!sampled)
        {
            error = kind is ActionValueKind.Skeleton or ActionValueKind.Custom
                ? $"a {kind} sample comes from C# (ActionValue.From{kind}): GDScript injects poses, 2D poses, rays, touch contacts and pen samples as dictionaries"
                : $"a {kind} action takes a bool, a number, a Vector2, Vector3, Vector4 or a Quaternion, not a dictionary";
            return false;
        }
        var f = new Fields(data);
        if (!f.Bool("present", true))
        {
            value = ActionValue.Zero(kind);
            return f.Done(out error);
        }
        double seconds = f.Number("timestamp", 0.0);
        if (f.Error == null && seconds < 0.0) f.Fail("\"timestamp\" must be a number of seconds, 0 or more");
        var info = data.ContainsKey("timestamp") && f.Error == null ? new InputSampleInfo((ulong)(seconds * 1_000_000.0), 0, 0) : default;
        switch (kind)
        {
            case ActionValueKind.Pose3D:
                value = ActionValue.FromPose(new InputPose
                {
                    Position = f.Get("position", Vector3.Zero, Variant.Type.Vector3),
                    Rotation = f.Get("rotation", Quaternion.Identity, Variant.Type.Quaternion),
                    LinearVelocity = f.Get("linear_velocity", Vector3.Zero, Variant.Type.Vector3),
                    AngularVelocity = f.Get("angular_velocity", Vector3.Zero, Variant.Type.Vector3),
                    Tracking = f.Tracking(),
                }, info);
                break;
            case ActionValueKind.Pose2D:
                value = ActionValue.FromPose2D(new InputPose2D
                {
                    Position = f.Get("position", Vector2.Zero, Variant.Type.Vector2),
                    Heading = (float)f.Number("heading", 0.0),
                    Velocity = f.Get("velocity", Vector2.Zero, Variant.Type.Vector2),
                    AngularVelocity = (float)f.Number("angular_velocity", 0.0),
                    Tracking = f.Tracking(),
                }, info);
                break;
            case ActionValueKind.Ray3D:
                value = ActionValue.FromRay(f.Get("origin", Vector3.Zero, Variant.Type.Vector3), f.Get("direction", Vector3.Zero, Variant.Type.Vector3), info,
                    hasOrigin: f.Bool("has_origin", true));
                break;
            case ActionValueKind.TouchContact:
                value = ActionValue.FromTouch(new TouchContact
                {
                    FingerId = f.Integer("finger", 0),
                    Position = f.Get("position", Vector2.Zero, Variant.Type.Vector2),
                    Delta = f.Get("delta", Vector2.Zero, Variant.Type.Vector2),
                    Velocity = f.Get("velocity", Vector2.Zero, Variant.Type.Vector2),
                    VelocityValid = f.Bool("velocity_valid", data.ContainsKey("velocity")),
                    Pressure = (float)f.Number("pressure", 1.0),
                    Phase = f.Phase(),
                    TimestampUsec = info.TimestampUsec,
                });
                break;
            case ActionValueKind.PenSample:
                value = ActionValue.FromPen(new PenSample
                {
                    Position = f.Get("position", Vector2.Zero, Variant.Type.Vector2),
                    Delta = f.Get("delta", Vector2.Zero, Variant.Type.Vector2),
                    Pressure = (float)f.Number("pressure", 0.0),
                    Tilt = f.Get("tilt", Vector2.Zero, Variant.Type.Vector2),
                    Eraser = f.Bool("eraser", false),
                    InContact = f.Bool("in_contact", false),
                    Hovering = f.Bool("hovering", false),
                    BarrelRotation = (float)f.Number("barrel_rotation", 0.0),
                    TimestampUsec = info.TimestampUsec,
                });
                break;
        }
        if (f.Done(out error)) return true;
        value = default;
        return false;
    }

    private static readonly TrackingFlags AllTracking = AllFlags();

    private static TrackingFlags AllFlags()
    {
        TrackingFlags all = 0;
        foreach (TrackingFlags flag in Enum.GetValues<TrackingFlags>()) all |= flag;
        return all;
    }

    // A dictionary's fields, read with their types checked: the first wrong one is the error. Also read options
    // dictionaries (FeatureAccess.Options).
    internal sealed class Fields(Godot.Collections.Dictionary data)
    {
        public string Error { get; private set; }

        public void Fail(string why) => Error ??= why;

        public bool Done(out string error)
        {
            error = Error;
            return Error == null;
        }

        private bool Has(string key, out Variant v) => data.TryGetValue(key, out v) && v.VariantType != Variant.Type.Nil;

        public T Get<[MustBeVariant] T>(string key, T fallback, Variant.Type type)
        {
            if (!Has(key, out var v)) return fallback;
            if (v.VariantType == type) return v.As<T>();
            Fail($"\"{key}\" must be a {type}, not {v.VariantType}");
            return fallback;
        }

        public double Number(string key, double fallback)
        {
            if (!Has(key, out var v)) return fallback;
            if (v.VariantType is Variant.Type.Int or Variant.Type.Float && double.IsFinite(v.AsDouble())) return v.AsDouble();
            Fail($"\"{key}\" must be a finite number, not {(v.VariantType == Variant.Type.Float ? v.AsDouble().ToString(CultureInfo.InvariantCulture) : v.VariantType.ToString())}");
            return fallback;
        }

        public int Integer(string key, int fallback)
        {
            if (!Has(key, out var v)) return fallback;
            if (v.VariantType == Variant.Type.Int && v.AsInt64() is >= int.MinValue and <= int.MaxValue) return v.AsInt32();
            Fail($"\"{key}\" must be an int, not {(v.VariantType == Variant.Type.Int ? v.AsInt64().ToString(System.Globalization.CultureInfo.InvariantCulture) : v.VariantType.ToString())}");
            return fallback;
        }

        public bool Bool(string key, bool fallback)
        {
            if (!Has(key, out var v)) return fallback;
            if (v.VariantType == Variant.Type.Bool) return v.AsBool();
            Fail($"\"{key}\" must be a bool, not {v.VariantType}");
            return fallback;
        }

        // A pose's tracking: the "tracking" flags as get_pose gives them; without them, position and rotation tracked.
        public TrackingFlags Tracking()
        {
            const TrackingFlags fallback = TrackingFlags.Position | TrackingFlags.Rotation;
            if (!Has("tracking", out var v)) return fallback;
            long bits = v.VariantType == Variant.Type.Int ? v.AsInt64() : -1;
            if (bits >= 0 && (bits & ~(long)AllTracking) == 0) return (TrackingFlags)bits;
            Fail($"\"tracking\" must be TrackingFlags as an int (0 to {(int)AllTracking}), not {v}");
            return fallback;
        }

        // A contact phase: its name (any case) or its number; a number written as a string is no name.
        public ContactPhase Phase()
        {
            if (!Has("phase", out var p)) return ContactPhase.Stationary;
            if (p.VariantType == Variant.Type.Int && p.AsInt64() is >= int.MinValue and <= int.MaxValue && Enum.IsDefined(typeof(ContactPhase), p.AsInt32())) return (ContactPhase)p.AsInt32();
            if (p.VariantType is Variant.Type.String or Variant.Type.StringName)
            {
                string name = p.AsString();
                foreach (var defined in Enum.GetNames<ContactPhase>())
                    if (string.Equals(defined, name, StringComparison.OrdinalIgnoreCase)) return Enum.Parse<ContactPhase>(defined);
            }
            Fail($"no contact phase \"{p}\" (Began, Moved, Stationary, Ended or Canceled, or their number)");
            return ContactPhase.Stationary;
        }
    }
}
