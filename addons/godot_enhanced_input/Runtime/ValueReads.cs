using System;
using System.Runtime.CompilerServices;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The one conversion behind <c>Read&lt;T&gt;</c> and <c>TryRead&lt;T&gt;</c>, for the user, its
/// frames and the GDScript getters alike. Strict: an action reads as <c>T</c> only when its kind holds
/// that meaning. No allocation for the value types it reads.
/// </summary>
internal static class ValueReads
{
    /// <summary>
    /// Converts an action's value. True when there is a usable value; false when there is none (no state, a closed
    /// user, an absent structured or option value), with <paramref name="result"/> the neutral or absent value of
    /// <typeparamref name="T"/>, or when the conversion makes no sense, with <paramref name="error"/> saying why
    /// (<see cref="NotSupportedException"/> for a <typeparamref name="T"/> not in the table,
    /// <see cref="InvalidCastException"/> for a kind that does not read as it).
    /// </summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    public static bool TryConvert<T>(EnhancedInputAction action, in ActionFacts facts, out T result, out Exception error)
    {
        bool ok = TryConvertCore(action, facts, out result, out var failure);
        error = failure == ConvertFailure.None ? null : ErrorOf<T>(action, facts, failure);
        return ok;
    }

    /// <summary>
    /// <see cref="TryConvert{T}(EnhancedInputAction, in ActionFacts, out T, out Exception)"/> for reads that do not say why:
    /// no exception is built, so nothing is allocated for value types on any path.
    /// </summary>
    public static bool TryConvert<T>(EnhancedInputAction action, in ActionFacts facts, out T result)
        => TryConvertCore(action, facts, out result, out _);

    // Why a conversion makes no sense; the exceptions are built only for the reads that throw or report them.
    private enum ConvertFailure { None, Incompatible, NotSupported, PayloadType }

    private static Exception ErrorOf<T>(EnhancedInputAction action, in ActionFacts facts, ConvertFailure failure) => failure switch
    {
        ConvertFailure.NotSupported => new NotSupportedException($"Actions are not read as {typeof(T).Name}: read a bool, float, int, string, Vector2, Vector3, Vector4, Quaternion, a structured value, an InputSample or a custom payload type."),
        ConvertFailure.PayloadType => new InvalidCastException($"{action}'s custom payload is a {facts.Value.Payload?.GetType().Name}, not a {typeof(T).Name}."),
        _ => new InvalidCastException($"{action} is a {action.ValueKind} action: it does not read as {typeof(T).Name}."),
    };

    // The conversion itself, allocating nothing for value types (and no exception for a failure).
    private static bool TryConvertCore<T>(EnhancedInputAction action, in ActionFacts facts, out T result, out ConvertFailure failure)
    {
        ArgumentNullException.ThrowIfNull(action);
        failure = ConvertFailure.None;
        var kind = action.ValueKind;
        // An action with no state reads its kind's zero: the neutral answer, made by the same conversion.
        var value = facts.Exists && facts.Value.Kind == kind ? facts.Value : ActionValue.Zero(kind);
        bool there;

        if (typeof(T) == typeof(bool))
        {
            if (!(IsNumeric(kind) || kind == ActionValueKind.Integer)) return Incompatible(out result, out failure);
            result = Put<bool, T>(kind == ActionValueKind.Integer ? value.AsInt() != 0 : value.IsNonZero);
            there = true;
        }
        else if (typeof(T) == typeof(float))
        {
            float x;
            switch (kind)
            {
                case ActionValueKind.Digital: x = value.IsNonZero ? 1f : 0f; break;
                case ActionValueKind.Axis1D: x = value.Raw.X; break;
                case ActionValueKind.Integer: x = value.AsInt(); break;
                default: return Incompatible(out result, out failure);
            }
            result = Put<float, T>(x);
            there = true;
        }
        else if (typeof(T) == typeof(int))
        {
            if (kind == ActionValueKind.Integer)
            {
                result = Put<int, T>(value.AsInt());
                there = true;
            }
            else if (kind == ActionValueKind.Enum)
            {
                there = value.IsPresent;
                result = Put<int, T>(there ? value.AsOptionIndex() : action.DefaultOptionIndex);
            }
            else return Incompatible(out result, out failure);
        }
        else if (typeof(T) == typeof(string))
        {
            if (kind != ActionValueKind.Enum) return Incompatible(out result, out failure);
            there = value.IsPresent;
            int index = there ? value.AsOptionIndex() : action.DefaultOptionIndex;
            result = (T)(object)(action.GetOption(index)?.Id ?? string.Empty);
        }
        else if (typeof(T) == typeof(Vector2))
        {
            if (kind is not (ActionValueKind.Axis1D or ActionValueKind.Axis2D)) return Incompatible(out result, out failure);
            result = Put<Vector2, T>(value.AsVector2());
            there = true;
        }
        else if (typeof(T) == typeof(Vector3))
        {
            if (kind is not (ActionValueKind.Axis1D or ActionValueKind.Axis2D or ActionValueKind.Axis3D or ActionValueKind.Euler))
                return Incompatible(out result, out failure);
            result = Put<Vector3, T>(value.AsVector3());
            there = true;
        }
        else if (typeof(T) == typeof(Vector4))
        {
            if (kind is not (ActionValueKind.Axis1D or ActionValueKind.Axis2D or ActionValueKind.Axis3D or ActionValueKind.Axis4D))
                return Incompatible(out result, out failure);
            result = Put<Vector4, T>(value.Raw);
            there = true;
        }
        else if (typeof(T) == typeof(Quaternion))
        {
            if (kind is not (ActionValueKind.Quaternion or ActionValueKind.Euler)) return Incompatible(out result, out failure);
            value.TryAsQuaternion(out var rotation);
            result = Put<Quaternion, T>(rotation);
            there = true;
        }
        else if (typeof(T) == typeof(InputPose))
        {
            if (kind != ActionValueKind.Pose3D) return Incompatible(out result, out failure);
            there = value.TryAsPose(out var pose);
            result = Put<InputPose, T>(pose);
        }
        else if (typeof(T) == typeof(InputPose2D))
        {
            if (kind != ActionValueKind.Pose2D) return Incompatible(out result, out failure);
            there = value.TryAsPose2D(out var pose);
            result = Put<InputPose2D, T>(pose);
        }
        else if (typeof(T) == typeof(InputRay))
        {
            if (kind != ActionValueKind.Ray3D) return Incompatible(out result, out failure);
            there = value.TryAsRay(out var ray);
            result = Put<InputRay, T>(ray);
        }
        else if (typeof(T) == typeof(TouchContact))
        {
            if (kind != ActionValueKind.TouchContact) return Incompatible(out result, out failure);
            there = value.TryAsTouch(out var contact);
            result = Put<TouchContact, T>(contact);
        }
        else if (typeof(T) == typeof(PenSample))
        {
            if (kind != ActionValueKind.PenSample) return Incompatible(out result, out failure);
            there = value.TryAsPen(out var pen);
            result = Put<PenSample, T>(pen);
        }
        else if (typeof(T) == typeof(InputSample))
        {
            result = Put<InputSample, T>(facts.Exists ? facts.Sample : new InputSample(value, false, false, 0));
            there = true;
        }
        else if (typeof(T) == typeof(InputSkeleton))
        {
            if (kind != ActionValueKind.Skeleton) return Incompatible(out result, out failure);
            var skeleton = value.AsSkeleton();
            result = (T)(object)skeleton;
            there = skeleton != null;
        }
        else if (!typeof(T).IsValueType)
        {
            // A custom payload: an immutable reference type, read by reference.
            if (kind != ActionValueKind.Custom) return Incompatible(out result, out failure);
            if (value.Payload != null && value.Payload is not T)
            {
                result = default;
                failure = ConvertFailure.PayloadType;
                return false;
            }
            result = value.Payload is T payload ? payload : default;
            there = result != null;
        }
        else
        {
            result = default;
            failure = ConvertFailure.NotSupported;
            return false;
        }
        return facts.Exists && there;
    }

    /// <summary>
    /// <see cref="TryConvert{T}(EnhancedInputAction, in ActionFacts, out T, out Exception)"/> with why: a usable value, no
    /// state, a value that is absent or present but not usable, or a type that does not fit. No allocation for value types,
    /// on every path (a type that does not fit builds no exception).
    /// </summary>
    public static bool TryConvertWithStatus<T>(EnhancedInputAction action, in ActionFacts facts, out T result, out ReadStatus status)
    {
        if (TryConvertCore(action, facts, out result, out var failure))
        {
            status = ReadStatus.Value;
            return true;
        }
        if (failure != ConvertFailure.None) status = failure == ConvertFailure.NotSupported ? ReadStatus.NotSupported : ReadStatus.Incompatible;
        else if (!facts.Exists) status = ReadStatus.NoState;
        else
        {
            var value = facts.Value.Kind == action.ValueKind ? facts.Value : ActionValue.Zero(action.ValueKind);
            status = ValueFields.IsStructured(action.ValueKind) && value.IsPresent ? ReadStatus.Invalid : ReadStatus.Absent;
        }
        return false;
    }

    private static bool IsNumeric(ActionValueKind kind)
        => kind is ActionValueKind.Digital or ActionValueKind.Axis1D or ActionValueKind.Axis2D or ActionValueKind.Axis3D or ActionValueKind.Axis4D;

    private static bool Incompatible<T>(out T result, out ConvertFailure failure)
    {
        result = default;
        failure = ConvertFailure.Incompatible;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static TOut Put<TIn, TOut>(TIn value) => Unsafe.As<TIn, TOut>(ref value);
}

/// <summary>
/// Values as GDScript gets them: dictionaries for structured values, samples, whole values and events. Shared by the
/// user's getters and the host's facade, so both read through one conversion.
/// </summary>
internal static class ScriptValues
{
    // The builders put every value in through ScriptData (#169): the Variants they make, and the nested collections, are
    // released before they return (SB059).
    public static Godot.Collections.Dictionary Common(in ActionValue value) => new Godot.Collections.Dictionary()
        .Put("present", value.IsPresent)
        .Put("valid", value.IsValid)
        .Put("actuated", value.IsActuated)
        .Put("flags", (int)value.Flags)
        .Put("timestamp", value.Sample.TimestampSeconds);

    /// <summary>A value's four lanes.</summary>
    private static Godot.Collections.Array Lanes(in ActionValue value)
        => new Godot.Collections.Array().Append(value.Raw).Append(value.Lane1).Append(value.Lane2).Append(value.Lane3);

    /// <summary>A whole value: its kind, flags and four lanes.</summary>
    public static Godot.Collections.Dictionary ValueData(in ActionValue value)
        => Common(value)
            .Put("kind", value.Kind.ToString())
            .Put("value", value.Raw)
            .PutOwned("lanes", Lanes(value));

    /// <summary>A sample: the value with its tracking, validity and change time.</summary>
    public static Godot.Collections.Dictionary SampleData(in InputSample sample) => new Godot.Collections.Dictionary()
        .PutOwned("value", ValueData(sample.Value))
        .Put("tracked", sample.IsTracked)
        .Put("valid", sample.IsValid)
        .Put("timestamp", sample.Timestamp);

    public static Godot.Collections.Dictionary PoseData(in ActionValue value)
    {
        value.TryAsPose(out var pose);
        return Common(value)
            .Put("position", pose.Position)
            .Put("rotation", pose.Rotation)
            .Put("linear_velocity", pose.LinearVelocity)
            .Put("angular_velocity", pose.AngularVelocity)
            .Put("tracking", (int)pose.Tracking)
            .Put("state", pose.State.ToString())
            .Put("transform", pose.Transform);
    }

    public static Godot.Collections.Dictionary Pose2DData(in ActionValue value)
    {
        value.TryAsPose2D(out var pose);
        return Common(value)
            .Put("position", pose.Position)
            .Put("heading", pose.Heading)
            .Put("velocity", pose.Velocity)
            .Put("angular_velocity", pose.AngularVelocity)
            .Put("tracking", (int)pose.Tracking)
            .Put("transform", pose.Transform);
    }

    public static Godot.Collections.Dictionary RayData(in ActionValue value)
    {
        value.TryAsRay(out var ray);
        return Common(value)
            .Put("origin", ray.Origin)
            .Put("direction", ray.Direction)
            .Put("has_origin", ray.HasOrigin);
    }

    public static Godot.Collections.Dictionary TouchData(in ActionValue value)
    {
        value.TryAsTouch(out var touch);
        return Common(value)
            .Put("finger", touch.FingerId)
            .Put("position", touch.Position)
            .Put("delta", touch.Delta)
            .Put("velocity", touch.Velocity)
            .Put("velocity_valid", touch.VelocityValid)
            .Put("pressure", touch.Pressure)
            .Put("phase", touch.Phase.ToString());
    }

    public static Godot.Collections.Dictionary PenData(in ActionValue value)
    {
        value.TryAsPen(out var pen);
        return Common(value)
            .Put("position", pen.Position)
            .Put("delta", pen.Delta)
            .Put("pressure", pen.Pressure)
            .Put("tilt", pen.Tilt)
            .Put("eraser", pen.Eraser)
            .Put("in_contact", pen.InContact)
            .Put("hovering", pen.Hovering)
            .Put("barrel_rotation", pen.BarrelRotation);
    }

    public static Godot.Collections.Dictionary SkeletonData(in ActionValue value)
    {
        var skeleton = value.AsSkeleton();
        var joints = new Godot.Collections.Array();
        if (skeleton != null)
            for (int i = 0; i < skeleton.JointCount; i++)
            {
                var joint = skeleton.GetJoint(i);
                joints.AppendOwned(new Godot.Collections.Dictionary()
                    .Put("name", joint.Name).Put("position", joint.Position).Put("rotation", joint.Rotation)
                    .Put("radius", joint.Radius).Put("tracked", joint.IsTracked));
            }
        return Common(value)
            .Put("layout", skeleton?.Layout.Name ?? string.Empty)
            .Put("root", skeleton?.RootTransform ?? Transform3D.Identity)
            .PutOwned("joints", joints);
    }

    public static Godot.Collections.Dictionary CustomData(in ActionValue value)
    {
        var payload = value.AsCustom<ICustomInputPayload>();
        string type = string.Empty;
        Variant converted = default;
        if (payload != null)
        {
            // The payload's own code, for a script: its failure refuses the script's call (the script-call convention,
            // IScriptCalls: an error and the call's neutral answer), never a value made up for it (D3 of the Step 7 closure).
            // It runs before anything is built, so a failure leaves nothing to release.
            try
            {
                type = payload.TypeId ?? string.Empty;
                converted = payload.ToVariant();
            }
            catch (System.Exception e) when (FaultRuns.Recoverable(e))
            {
                throw new System.InvalidOperationException($"the custom payload {payload.GetType().FullName} could not be given to GDScript ({e.GetType().Name}: {e.Message}).", e);
            }
        }
        return CustomData(value, type, converted);
    }

    // The payload's Variant stays the payload's: ICustomInputPayload gives a read no ownership of it (a payload may cache
    // it and return it to every read). So it comes in as a value the caller keeps: the dictionary takes its own copy and
    // the Variant is left as it was, as alpha 6 left it. A Variant made fresh for each call goes to the .NET finalizer,
    // as it did then.
    private static Godot.Collections.Dictionary CustomData(in ActionValue value, string type, Variant payload)
        => Common(value)
            .Put("type", type)
            .PutOwned("lanes", Lanes(value))
            .Put("payload", payload);

    /// <summary>A snapshot: phase, value, edges, events, counts and the ordered event log.</summary>
    public static Godot.Collections.Dictionary SnapshotData(ActionSnapshot s)
    {
        if (s == null) return null;   // no state held for the action (a frame snapshot's get_state)
        var log = new Godot.Collections.Array();
        foreach (var record in s.EventLog)
            log.AppendOwned(new Godot.Collections.Dictionary()
                .Put("event", record.Event.ToString()).Put("time", record.Time).Put("end_reason", record.EndReason?.ToString() ?? string.Empty)
                .Put("binding", record.Provenance.Binding).Put("device", record.Provenance.Device).Put("device_id", record.Provenance.DeviceId));
        return new Godot.Collections.Dictionary()
            .Put("action", s.Action)
            .Put("phase", s.Phase.ToString())
            .Put("previous_phase", s.PreviousPhase.ToString())
            .PutOwned("value", ValueData(s.Value))
            .Put("is_input_down", s.IsInputDown)
            .Put("input_edges", (int)s.InputEdges)
            .Put("events", (int)s.Events)
            .PutOwned("event_log", log)
            .Put("press_count", s.PressCount)
            .Put("release_count", s.ReleaseCount)
            .Put("started_count", s.StartedCount)
            .Put("triggered_count", s.TriggeredCount)
            .Put("completed_count", s.CompletedCount)
            .Put("canceled_count", s.CanceledCount)
            .Put("dropped_event_count", s.DroppedEventCount)
            .Put("event_log_truncated", s.EventLogTruncated)
            .Put("end_reason", s.EndReason.ToString())
            .Put("elapsed_seconds", s.ElapsedSeconds)
            .Put("triggered_seconds", s.TriggeredSeconds)
            .Put("last_triggered_time", s.LastTriggeredTime)
            .Put("activation_count", (long)s.ActivationCount)
            .Put("binding", s.Provenance.Binding)
            .Put("context", s.Provenance.Context)
            .Put("device", s.Provenance.Device)
            .Put("device_id", s.Provenance.DeviceId)
            .Put("is_tracked", s.IsTracked);
    }

    /// <summary>One trigger's progress, as GDScript reads it.</summary>
    /// <summary>A user's id in its short form ("user 0.1@1"), as scripts compare it.</summary>
    public static string IdText(InputUserId id) => id.ToString();

    /// <summary>An optional value: the value, or null.</summary>
    public static Variant OrNull(int? value) => value is { } v ? Variant.From(v) : default;

    /// <inheritdoc cref="OrNull(int?)"/>
    public static Variant OrNull(float? value) => value is { } v ? Variant.From(v) : default;

    /// <inheritdoc cref="OrNull(int?)"/>
    public static Variant OrNull(Vector2? value) => value is { } v ? Variant.From(v) : default;

    /// <inheritdoc cref="OrNull(int?)"/>
    public static Variant OrNull(Basis? value) => value is { } v ? Variant.From(v) : default;

    /// <inheritdoc cref="OrNull(int?)"/>
    public static Variant OrNull(Transform2D? value) => value is { } v ? Variant.From(v) : default;

    /// <inheritdoc cref="OrNull(int?)"/>
    public static Variant OrNull(JoypadStyle? value) => value is { } v ? Variant.From((int)v) : default;

    public static Godot.Collections.Dictionary ProgressData(in TriggerProgress p) => new Godot.Collections.Dictionary()
        .Put("trigger", p.Trigger)
        .Put("binding", p.Binding)
        .Put("context", p.Context)
        .Put("phase", p.Phase.ToString())
        .Put("elapsed", p.Elapsed)
        .Put("duration", p.Duration)
        .Put("remaining", p.Remaining)
        .Put("fraction", p.Fraction)
        .Put("count", p.Count)
        .Put("target", p.Target);

    /// <summary>One dispatched event, as a GDScript callback gets it.</summary>
    public static Godot.Collections.Dictionary EventData(in ActionEventArgs e)
    {
        var data = new Godot.Collections.Dictionary();
        SetObject(data, "user", e.User);
        SetObject(data, "action", e.Action);
        data["event"] = e.Event.ToString();
        data["phase"] = e.Phase.ToString();
        data["value"] = ValueData(e.Value);
        data["elapsed_seconds"] = e.ElapsedSeconds;
        data["triggered_seconds"] = e.TriggeredSeconds;
        data["end_reason"] = e.EndReason?.ToString() ?? string.Empty;
        data["timestamp"] = e.Timestamp;
        SetObject(data, "binding", e.Binding);
        SetObject(data, "device", e.Device);
        return data;
    }

    // An object goes in through a Variant released here, on the engine thread, the Dictionary keeping its own reference.
    // An implicit Variant would be released by the .NET finalizer, whose release can swap the user's GC handle while
    // the engine thread raises the user's typed C# events, and they then miss the signal (#169).
    private static void SetObject(Godot.Collections.Dictionary data, string key, GodotObject value)
    {
        using var item = Variant.From(value);
        data[key] = item;
    }
}
