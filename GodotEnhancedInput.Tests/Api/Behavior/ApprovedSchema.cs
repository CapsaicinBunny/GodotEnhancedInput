using Godot;

namespace GodotEnhancedInput.Tests.Api.Behavior;

/// <summary>
/// What a GDScript dictionary must hold for a C# value, written out by hand from the approved schema (the
/// "Dictionaries" table in docs/gdscript.md, kept as it is by the owner's decision D5): the parity rows compare the
/// script's dictionary with this projection of the C# result. Nothing here calls the production converters
/// (ScriptValues and the features' own dictionary helpers) that the rows test, so a converter that drops, swaps or
/// misnames a field shows as a difference. <see cref="ApprovedSchemaTests"/> checks every projection's keys against the
/// documented table. Where the table does not spell a conversion out, the C# type's own form is used: an enum the table
/// calls a String is its name, other enums and flags are their numbers, and a null C# string is "" (Godot has no null
/// String).
/// </summary>
internal static class ApprovedSchema
{
    // every structured value: present, valid, actuated, flags (int), timestamp (seconds)
    private static Dictionary<string, object> Common(in ActionValue v) => new()
    {
        ["present"] = v.IsPresent, ["valid"] = v.IsValid, ["actuated"] = v.IsActuated, ["flags"] = (int)v.Flags,
        ["timestamp"] = v.Sample.TimestampSeconds,
    };

    private static List<object> Lanes(in ActionValue v) => new() { v.Raw, v.Lane1, v.Lane2, v.Lane3 };

    private static string Name(Enum e) => e.ToString();

    private static string Text(string s) => s ?? "";

    /// <summary>A value (read, a sample's or a state's value, an event's value): kind (String), value, lanes.</summary>
    public static Dictionary<string, object> Value(in ActionValue v)
    {
        var d = Common(v);
        d["kind"] = Name(v.Kind); d["value"] = v.Raw; d["lanes"] = Lanes(v);
        return d;
    }

    /// <summary>get_pose: position, rotation, linear_velocity, angular_velocity, tracking (int flags), state (String), transform.</summary>
    public static Dictionary<string, object> Pose(in ActionValue v)
    {
        v.TryAsPose(out var p);
        var d = Common(v);
        d["position"] = p.Position; d["rotation"] = p.Rotation; d["linear_velocity"] = p.LinearVelocity; d["angular_velocity"] = p.AngularVelocity;
        d["tracking"] = (int)p.Tracking; d["state"] = Name(p.State); d["transform"] = p.Transform;
        return d;
    }

    /// <summary>get_pose2d: position, heading, velocity, angular_velocity, tracking (int flags), transform.</summary>
    public static Dictionary<string, object> Pose2D(in ActionValue v)
    {
        v.TryAsPose2D(out var p);
        var d = Common(v);
        d["position"] = p.Position; d["heading"] = p.Heading; d["velocity"] = p.Velocity; d["angular_velocity"] = p.AngularVelocity;
        d["tracking"] = (int)p.Tracking; d["transform"] = p.Transform;
        return d;
    }

    /// <summary>get_ray: origin, direction, has_origin.</summary>
    public static Dictionary<string, object> Ray(in ActionValue v)
    {
        v.TryAsRay(out var r);
        var d = Common(v);
        d["origin"] = r.Origin; d["direction"] = r.Direction; d["has_origin"] = r.HasOrigin;
        return d;
    }

    /// <summary>get_touch: finger, position, delta, velocity, velocity_valid, pressure, phase (String).</summary>
    public static Dictionary<string, object> Touch(in ActionValue v)
    {
        v.TryAsTouch(out var t);
        var d = Common(v);
        d["finger"] = t.FingerId; d["position"] = t.Position; d["delta"] = t.Delta; d["velocity"] = t.Velocity;
        d["velocity_valid"] = t.VelocityValid; d["pressure"] = t.Pressure; d["phase"] = Name(t.Phase);
        return d;
    }

    /// <summary>get_pen: position, delta, pressure, tilt, eraser, in_contact, hovering, barrel_rotation.</summary>
    public static Dictionary<string, object> Pen(in ActionValue v)
    {
        v.TryAsPen(out var p);
        var d = Common(v);
        d["position"] = p.Position; d["delta"] = p.Delta; d["pressure"] = p.Pressure; d["tilt"] = p.Tilt; d["eraser"] = p.Eraser;
        d["in_contact"] = p.InContact; d["hovering"] = p.Hovering; d["barrel_rotation"] = p.BarrelRotation;
        return d;
    }

    /// <summary>get_skeleton: layout (String), root (Transform3D), joints (each name, position, rotation, radius, tracked).</summary>
    public static Dictionary<string, object> Skeleton(in ActionValue v)
    {
        var s = v.AsSkeleton();
        var joints = new List<object>();
        for (int i = 0; s != null && i < s.JointCount; i++)
        {
            var j = s.GetJoint(i);
            joints.Add(new Dictionary<string, object>
            {
                ["name"] = Text(j.Name), ["position"] = j.Position, ["rotation"] = j.Rotation, ["radius"] = j.Radius, ["tracked"] = j.IsTracked,
            });
        }
        var d = Common(v);
        d["layout"] = Text(s?.Layout.Name); d["root"] = s?.RootTransform ?? Transform3D.Identity; d["joints"] = joints;
        return d;
    }

    /// <summary>get_custom: type (String), lanes, payload.</summary>
    public static Dictionary<string, object> Custom(in ActionValue v)
    {
        var payload = v.AsCustom<ICustomInputPayload>();
        var d = Common(v);
        d["type"] = Text(payload?.TypeId); d["lanes"] = Lanes(v); d["payload"] = payload?.ToVariant();
        return d;
    }

    /// <summary>get_sample: value (a value), tracked, valid, timestamp.</summary>
    public static Dictionary<string, object> Sample(in InputSample s) => new()
    {
        ["value"] = Value(s.Value), ["tracked"] = s.IsTracked, ["valid"] = s.IsValid, ["timestamp"] = s.Timestamp,
    };

    /// <summary>One entry of a state's event_log: event, time, end_reason (Strings but time), binding, device, device_id.</summary>
    public static Dictionary<string, object> Logged(ActionEventRecord r) => new()
    {
        ["event"] = Name(r.Event), ["time"] = r.Time, ["end_reason"] = r.EndReason is { } e ? Name(e) : "",
        ["binding"] = r.Provenance.Binding, ["device"] = r.Provenance.Device, ["device_id"] = Text(r.Provenance.DeviceId),
    };

    /// <summary>get_state: the documented 26 keys; phase, previous_phase and end_reason Strings, input_edges and events int flags.</summary>
    public static Dictionary<string, object> State(ActionSnapshot s) => s == null ? null : new()
    {
        ["action"] = s.Action, ["phase"] = Name(s.Phase), ["previous_phase"] = Name(s.PreviousPhase), ["end_reason"] = Name(s.EndReason),
        ["value"] = Value(s.Value), ["is_input_down"] = s.IsInputDown, ["input_edges"] = (int)s.InputEdges, ["events"] = (int)s.Events,
        ["event_log"] = s.EventLog.Select(r => (object)Logged(r)).ToList(),
        ["press_count"] = s.PressCount, ["release_count"] = s.ReleaseCount, ["started_count"] = s.StartedCount,
        ["triggered_count"] = s.TriggeredCount, ["completed_count"] = s.CompletedCount, ["canceled_count"] = s.CanceledCount,
        ["dropped_event_count"] = s.DroppedEventCount, ["event_log_truncated"] = s.EventLogTruncated,
        ["elapsed_seconds"] = s.ElapsedSeconds, ["triggered_seconds"] = s.TriggeredSeconds, ["last_triggered_time"] = s.LastTriggeredTime,
        ["activation_count"] = (long)s.ActivationCount, ["binding"] = s.Provenance.Binding, ["context"] = s.Provenance.Context,
        ["device"] = s.Provenance.Device, ["device_id"] = Text(s.Provenance.DeviceId), ["is_tracked"] = s.IsTracked,
    };

    /// <summary>get_trigger_progress: trigger, binding, context, phase (String), elapsed, duration, remaining, fraction, count, target.</summary>
    public static Dictionary<string, object> Progress(in TriggerProgress p) => new()
    {
        ["trigger"] = p.Trigger, ["binding"] = p.Binding, ["context"] = p.Context, ["phase"] = Name(p.Phase), ["elapsed"] = p.Elapsed,
        ["duration"] = p.Duration, ["remaining"] = p.Remaining, ["fraction"] = p.Fraction, ["count"] = p.Count, ["target"] = p.Target,
    };

    /// <summary>An `on` callback's event: user, action, event, phase, end_reason (Strings), value, elapsed_seconds, triggered_seconds, timestamp, binding, device.</summary>
    public static Dictionary<string, object> Event(in ActionEventArgs e) => new()
    {
        ["user"] = e.User, ["action"] = e.Action, ["event"] = Name(e.Event), ["phase"] = Name(e.Phase),
        ["end_reason"] = e.EndReason is { } r ? Name(r) : "", ["value"] = Value(e.Value), ["elapsed_seconds"] = e.ElapsedSeconds,
        ["triggered_seconds"] = e.TriggeredSeconds, ["timestamp"] = e.Timestamp, ["binding"] = e.Binding, ["device"] = e.Device,
    };

    /// <summary>ownership.get_owner: kind ("none", "binding", "injection"), context, binding_id.</summary>
    public static Dictionary<string, object> Owner(ExplicitOwner o) => new()
    {
        ["kind"] = o.Kind switch { ExplicitOwnerKind.None => "none", ExplicitOwnerKind.Binding => "binding", ExplicitOwnerKind.Injection => "injection", var k => Name(k) },
        ["context"] = o.Binding.Context, ["binding_id"] = Text(o.Binding.BindingId),
    };

    /// <summary>prompts.list, list_for: text, source_text, chord_text, icon_key, device_kind (int), style (int), binding, context.</summary>
    public static Dictionary<string, object> Prompt(ActionPrompt p) => new()
    {
        ["text"] = Text(p.Text), ["source_text"] = Text(p.SourceText), ["chord_text"] = Text(p.ChordText), ["icon_key"] = Text(p.IconKey),
        ["device_kind"] = (int)p.DeviceKind, ["style"] = (int)p.Style, ["binding"] = p.Binding, ["context"] = p.Context,
    };

    /// <summary>rebinding.get_slots, get_slot: id, display_name, category, action, default_source, current_source, is_overridden.</summary>
    public static Dictionary<string, object> Slot(RebindSlot s) => s == null ? null : new()
    {
        ["id"] = Text(s.Id), ["display_name"] = Text(s.DisplayName), ["category"] = Text(s.Category), ["action"] = s.Action,
        ["default_source"] = s.DefaultSource, ["current_source"] = s.CurrentSource, ["is_overridden"] = s.IsOverridden,
    };

    /// <summary>find_conflicts, a result's conflicts: context, binding, source, rebind_id.</summary>
    public static Dictionary<string, object> Conflict(RebindConflict c) => new()
    {
        ["context"] = c.Context, ["binding"] = c.Binding, ["source"] = c.Source, ["rebind_id"] = Text(c.RebindId),
    };

    /// <summary>rebind, rebind_part: id, applied, source, previous_source, conflicts, changed_slots, failure_reason.</summary>
    public static Dictionary<string, object> Result(RebindResult r) => r == null ? null : new()
    {
        ["id"] = Text(r.Id), ["applied"] = r.Applied, ["source"] = r.Source, ["previous_source"] = r.PreviousSource,
        ["conflicts"] = r.Conflicts.Select(c => (object)Conflict(c)).ToList(), ["changed_slots"] = r.ChangedSlots.ToList(),
        ["failure_reason"] = Text(r.FailureReason),
    };
}
