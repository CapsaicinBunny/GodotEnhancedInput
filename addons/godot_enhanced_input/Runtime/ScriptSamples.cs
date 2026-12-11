using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Structured samples from GDScript dictionaries, for <c>inject</c> and <c>start_injecting</c>: the same keys the
/// getters return (<c>get_pose</c>, <c>get_pose2d</c>, <c>get_ray</c>, <c>get_touch</c>, <c>get_pen</c>), so a value read
/// can be injected back as it is. Missing keys take the field's neutral value; <c>"present": false</c> gives the absent
/// value; <c>"timestamp"</c> (seconds) sets the sample's time. Skeletons and custom payloads come from C# only.
/// </summary>
internal static class ScriptSamples
{
    /// <summary>
    /// A whole value for <paramref name="action"/> from what GDScript gives: a Dictionary (a structured sample), or a bool,
    /// number, vector or Quaternion (numbers; for a structured kind other than an option, an error).
    /// </summary>
    public static bool TryValue(EnhancedInputAction action, Variant value, out ActionValue result, out string error)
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

    /// <summary>The sample for <paramref name="kind"/> from a dictionary; false, with why, for a kind built otherwise.</summary>
    public static bool TryFrom(ActionValueKind kind, Godot.Collections.Dictionary data, out ActionValue value, out string error)
    {
        error = null;
        value = default;
        bool sampled = kind is ActionValueKind.Pose3D or ActionValueKind.Pose2D or ActionValueKind.Ray3D or ActionValueKind.TouchContact or ActionValueKind.PenSample;
        if (sampled && data.TryGetValue("present", out var present) && !present.AsBool())
        {
            value = ActionValue.Zero(kind);
            return true;
        }
        var info = data.TryGetValue("timestamp", out var t) ? new InputSampleInfo((ulong)Math.Max(0, t.AsDouble() * 1_000_000.0), 0, 0) : default;
        switch (kind)
        {
            case ActionValueKind.Pose3D:
                value = ActionValue.FromPose(new InputPose
                {
                    Position = Get(data, "position", Vector3.Zero),
                    Rotation = Get(data, "rotation", Quaternion.Identity),
                    LinearVelocity = Get(data, "linear_velocity", Vector3.Zero),
                    AngularVelocity = Get(data, "angular_velocity", Vector3.Zero),
                    Tracking = Tracking(data),
                }, info);
                return true;
            case ActionValueKind.Pose2D:
                value = ActionValue.FromPose2D(new InputPose2D
                {
                    Position = Get(data, "position", Vector2.Zero),
                    Heading = Get(data, "heading", 0f),
                    Velocity = Get(data, "velocity", Vector2.Zero),
                    AngularVelocity = Get(data, "angular_velocity", 0f),
                    Tracking = Tracking(data),
                }, info);
                return true;
            case ActionValueKind.Ray3D:
                value = ActionValue.FromRay(Get(data, "origin", Vector3.Zero), Get(data, "direction", Vector3.Zero), info,
                    hasOrigin: !data.TryGetValue("has_origin", out var hasOrigin) || hasOrigin.AsBool());
                return true;
            case ActionValueKind.TouchContact:
                if (!TryPhase(data, out var phase, out error)) return false;
                value = ActionValue.FromTouch(new TouchContact
                {
                    FingerId = Get(data, "finger", 0),
                    Position = Get(data, "position", Vector2.Zero),
                    Delta = Get(data, "delta", Vector2.Zero),
                    Velocity = Get(data, "velocity", Vector2.Zero),
                    VelocityValid = data.TryGetValue("velocity_valid", out var velocityValid) ? velocityValid.AsBool() : data.ContainsKey("velocity"),
                    Pressure = Get(data, "pressure", 1f),
                    Phase = phase,
                    TimestampUsec = info.TimestampUsec,
                });
                return true;
            case ActionValueKind.PenSample:
                value = ActionValue.FromPen(new PenSample
                {
                    Position = Get(data, "position", Vector2.Zero),
                    Delta = Get(data, "delta", Vector2.Zero),
                    Pressure = Get(data, "pressure", 0f),
                    Tilt = Get(data, "tilt", Vector2.Zero),
                    Eraser = Get(data, "eraser", false),
                    InContact = Get(data, "in_contact", false),
                    Hovering = Get(data, "hovering", false),
                    BarrelRotation = Get(data, "barrel_rotation", 0f),
                    TimestampUsec = info.TimestampUsec,
                });
                return true;
            default:
                error = kind is ActionValueKind.Skeleton or ActionValueKind.Custom
                    ? $"a {kind} sample comes from C# (ActionValue.From{kind}): GDScript injects poses, 2D poses, rays, touch contacts and pen samples as dictionaries"
                    : $"a {kind} action takes a bool, a number, a Vector2, Vector3, Vector4 or a Quaternion, not a dictionary";
                return false;
        }
    }

    // A pose's tracking: the "tracking" flags as get_pose gives them; without them, position and rotation tracked.
    private static TrackingFlags Tracking(Godot.Collections.Dictionary data)
        => data.TryGetValue("tracking", out var t) ? (TrackingFlags)t.AsInt32() : TrackingFlags.Position | TrackingFlags.Rotation;

    private static bool TryPhase(Godot.Collections.Dictionary data, out ContactPhase phase, out string error)
    {
        error = null;
        phase = ContactPhase.Stationary;
        if (!data.TryGetValue("phase", out var p)) return true;
        if (p.VariantType == Variant.Type.Int && Enum.IsDefined(typeof(ContactPhase), p.AsInt32())) phase = (ContactPhase)p.AsInt32();
        else if (p.VariantType is Variant.Type.String or Variant.Type.StringName && Enum.TryParse(p.AsString(), true, out ContactPhase named) && Enum.IsDefined(named)) phase = named;
        else
        {
            error = $"no contact phase \"{p}\" (Began, Moved, Stationary, Ended or Canceled)";
            return false;
        }
        return true;
    }

    private static T Get<[MustBeVariant] T>(Godot.Collections.Dictionary data, string key, T fallback)
        => data.TryGetValue(key, out var v) && v.VariantType != Variant.Type.Nil ? v.As<T>() : fallback;
}
