using Godot;

namespace GodotEnhancedInput.Tests.Api;

/// <summary>
/// The dictionaries scripts get (D5: the schemas stay as they are, documented in docs/gdscript.md), field by field:
/// each test builds a C# value whose fields all differ, then checks the dictionary's exact keys (an added or dropped
/// key fails) and that every field holds the C# field it names (a swapped or wrong field fails). The value reads go
/// through the script forms where a user can produce the value, and through the shared conversion otherwise.
/// </summary>
[Collection("Godot")]
public sealed class ScriptSchemaTests
{
    private static readonly string[] CommonKeys = { "present", "valid", "actuated", "flags", "timestamp" };

    private static void Keys(Godot.Collections.Dictionary data, params string[] own)
        => Assert.Equal(CommonKeys.Concat(own).Order(StringComparer.Ordinal), data.Keys.Select(k => k.AsString()).Order(StringComparer.Ordinal));

    private static void ExactKeys(Godot.Collections.Dictionary data, params string[] keys)
        => Assert.Equal(keys.Order(StringComparer.Ordinal), data.Keys.Select(k => k.AsString()).Order(StringComparer.Ordinal));

    private static void Common(in ActionValue value, Godot.Collections.Dictionary data)
    {
        Assert.Equal(value.IsPresent, data["present"].AsBool());
        Assert.Equal(value.IsValid, data["valid"].AsBool());
        Assert.Equal(value.IsActuated, data["actuated"].AsBool());
        Assert.Equal((int)value.Flags, data["flags"].AsInt32());
        Assert.Equal(value.Sample.TimestampSeconds, data["timestamp"].AsDouble());
    }

    private static readonly InputSampleInfo Sample = new(1_250_000, 7, 3);

    private static (EnhancedInput Host, InputUser User) Hosted(EnhancedInputAction action)
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var user = host.CreateUser(InputRoute.Manual());
        user.PushContext(Make.Context("C", Make.Bind(action, InputSource.Nothing())));
        return (host, user);
    }

    [Fact]
    public void Pose_HasItsKeys_AndEachField()
    {
        var hand = EnhancedInputAction.Create("hand", ActionValueKind.Pose3D);
        var (host, user) = Hosted(hand);
        try
        {
            user.Inject(hand, ActionValue.FromPose(new InputPose
            {
                Position = new Vector3(1, 2, 3), Rotation = new Quaternion(Vector3.Up, 0.5f), LinearVelocity = new Vector3(4, 5, 6),
                AngularVelocity = new Vector3(7, 8, 9), Tracking = TrackingFlags.Position | TrackingFlags.Rotation | TrackingFlags.AngularVelocity,
            }));
            host.Tick(Rig.Dt);
            var value = user.Read(hand);
            Assert.True(value.TryAsPose(out var pose));
            var data = user.Call("get_pose", hand).AsGodotDictionary();
            Keys(data, "position", "rotation", "linear_velocity", "angular_velocity", "tracking", "state", "transform");
            Common(value, data);
            Assert.Equal(pose.Position, data["position"].AsVector3());
            Assert.Equal(pose.Rotation, data["rotation"].AsQuaternion());
            Assert.Equal(pose.LinearVelocity, data["linear_velocity"].AsVector3());
            Assert.Equal(pose.AngularVelocity, data["angular_velocity"].AsVector3());
            Assert.Equal((int)pose.Tracking, data["tracking"].AsInt32());
            Assert.Equal(pose.State.ToString(), data["state"].AsString());
            Assert.Equal(pose.Transform, data["transform"].AsTransform3D());
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Pose2D_HasItsKeys_AndEachField()
    {
        var pose = new InputPose2D { Position = new Vector2(1, 2), Heading = 0.75f, Velocity = new Vector2(3, 4), AngularVelocity = 5f, Tracking = TrackingFlags.Position | TrackingFlags.Rotation };
        var value = ActionValue.FromPose2D(pose, Sample);
        var data = ScriptValues.Pose2DData(value);
        Keys(data, "position", "heading", "velocity", "angular_velocity", "tracking", "transform");
        Common(value, data);
        Assert.Equal(pose.Position, data["position"].AsVector2());
        Assert.Equal(pose.Heading, data["heading"].AsSingle());
        Assert.Equal(pose.Velocity, data["velocity"].AsVector2());
        Assert.Equal(pose.AngularVelocity, data["angular_velocity"].AsSingle());
        Assert.Equal((int)pose.Tracking, data["tracking"].AsInt32());
        Assert.Equal(pose.Transform, data["transform"].AsTransform2D());
    }

    [Fact]
    public void Ray_HasItsKeys_AndEachField()
    {
        var value = ActionValue.FromRay(new Vector3(1, 2, 3), new Vector3(0, 0, -1), Sample, hasOrigin: true);
        var data = ScriptValues.RayData(value);
        Keys(data, "origin", "direction", "has_origin");
        Common(value, data);
        Assert.True(value.TryAsRay(out var ray));
        Assert.Equal(ray.Origin, data["origin"].AsVector3());
        Assert.Equal(ray.Direction, data["direction"].AsVector3());
        Assert.Equal(ray.HasOrigin, data["has_origin"].AsBool());
    }

    [Fact]
    public void Touch_HasItsKeys_AndEachField()
    {
        var contact = new TouchContact
        {
            FingerId = 2, Position = new Vector2(10, 20), Delta = new Vector2(1, 2), Velocity = new Vector2(60, 120), VelocityValid = true,
            Pressure = 0.5f, Phase = ContactPhase.Moved, TimestampUsec = 1_250_000,
        };
        var value = ActionValue.FromTouch(contact);
        var data = ScriptValues.TouchData(value);
        Keys(data, "finger", "position", "delta", "velocity", "velocity_valid", "pressure", "phase");
        Common(value, data);
        Assert.True(value.TryAsTouch(out var touch));
        Assert.Equal(touch.FingerId, data["finger"].AsInt32());
        Assert.Equal(touch.Position, data["position"].AsVector2());
        Assert.Equal(touch.Delta, data["delta"].AsVector2());
        Assert.Equal(touch.Velocity, data["velocity"].AsVector2());
        Assert.Equal(touch.VelocityValid, data["velocity_valid"].AsBool());
        Assert.Equal(touch.Pressure, data["pressure"].AsSingle());
        Assert.Equal(touch.Phase.ToString(), data["phase"].AsString());
    }

    [Fact]
    public void Pen_HasItsKeys_AndEachField()
    {
        var sample = new PenSample
        {
            Position = new Vector2(10, 20), Delta = new Vector2(1, 2), Pressure = 0.25f, Tilt = new Vector2(0.1f, 0.2f), Eraser = true,
            InContact = true, Hovering = false, BarrelRotation = 0.75f, TimestampUsec = 2_000_000,
        };
        var value = ActionValue.FromPen(sample);
        var data = ScriptValues.PenData(value);
        Keys(data, "position", "delta", "pressure", "tilt", "eraser", "in_contact", "hovering", "barrel_rotation");
        Common(value, data);
        Assert.True(value.TryAsPen(out var pen));
        Assert.Equal(pen.Position, data["position"].AsVector2());
        Assert.Equal(pen.Delta, data["delta"].AsVector2());
        Assert.Equal(pen.Pressure, data["pressure"].AsSingle());
        Assert.Equal(pen.Tilt, data["tilt"].AsVector2());
        Assert.Equal(pen.Eraser, data["eraser"].AsBool());
        Assert.Equal(pen.InContact, data["in_contact"].AsBool());
        Assert.Equal(pen.Hovering, data["hovering"].AsBool());
        Assert.Equal(pen.BarrelRotation, data["barrel_rotation"].AsSingle());
    }

    [Fact]
    public void Value_AndSample_HaveTheirKeys_AndEachField()
    {
        var value = ActionValue.From(ActionValueKind.Axis2D, new Vector4(0.5f, -0.25f, 0, 0));
        var data = ScriptValues.ValueData(value);
        Keys(data, "kind", "value", "lanes");
        Common(value, data);
        Assert.Equal(value.Kind.ToString(), data["kind"].AsString());
        Assert.Equal(value.Raw, data["value"].AsVector4());
        Assert.Equal(new[] { value.Raw, value.Lane1, value.Lane2, value.Lane3 }, data["lanes"].AsGodotArray().Select(v => v.AsVector4()));

        var stick = Make.Action("stick", ActionValueKind.Axis2D);
        var (host, user) = Hosted(stick);
        try
        {
            user.Inject(stick, new Vector2(0.5f, -0.25f));
            host.Tick(Rig.Dt);
            var expected = user.Read<InputSample>(stick);
            var sample = user.Call("get_sample", stick).AsGodotDictionary();
            ExactKeys(sample, "value", "tracked", "valid", "timestamp");
            Assert.Equal(expected.IsTracked, sample["tracked"].AsBool());
            Assert.Equal(expected.IsValid, sample["valid"].AsBool());
            Assert.Equal(expected.Timestamp, sample["timestamp"].AsDouble());
            Assert.Equal(expected.Value.Raw, sample["value"].AsGodotDictionary()["value"].AsVector4());
        }
        finally { host.Free(); }
    }

    [Fact]
    public void TriggerProgress_HasItsKeys_AndEachField()
    {
        var jump = Make.Action("jump");
        var hold = new HoldTrigger { HoldSeconds = 1f };
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var context = Make.Context("C", Make.Bind(jump, Key.Space, hold));
            user.PushContext(context);
            user.Feed(Rig.KeyEvent(Key.Space, true));
            for (int i = 0; i < 10; i++) host.Tick(Rig.Dt);
            var expected = user.GetTriggerProgress(jump).Single();
            var all = user.Call("get_trigger_progress", jump).AsGodotArray();
            var data = Assert.Single(all).AsGodotDictionary();
            ExactKeys(data, "trigger", "binding", "context", "phase", "elapsed", "duration", "remaining", "fraction", "count", "target");
            Assert.Same(expected.Trigger, data["trigger"].AsGodotObject());
            Assert.Equal(expected.Binding, data["binding"].AsGodotObject());
            Assert.Equal(expected.Context, data["context"].AsGodotObject());
            Assert.Equal(expected.Phase.ToString(), data["phase"].AsString());
            Assert.Equal(expected.Elapsed, data["elapsed"].AsDouble(), 5);
            Assert.Equal(expected.Duration, data["duration"].AsDouble(), 5);
            Assert.Equal(expected.Remaining, data["remaining"].AsDouble(), 5);
            Assert.Equal(expected.Fraction, data["fraction"].AsDouble(), 5);
            Assert.Equal(expected.Count, data["count"].AsInt32());
            Assert.Equal(expected.Target, data["target"].AsInt32());
            Assert.NotEqual(expected.Elapsed, expected.Remaining);   // the fields differ, so a swap fails
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ActionSnapshot_HasItsKeys_AndEachField()
    {
        var jump = Make.Action("jump");
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("C", Make.Bind(jump, Key.Space)));
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            var s = user.GetState(jump);
            var data = user.Call("get_state", jump).AsGodotDictionary();
            ExactKeys(data, "action", "phase", "previous_phase", "value", "is_input_down", "input_edges", "events", "event_log", "press_count",
                "release_count", "started_count", "triggered_count", "completed_count", "canceled_count", "dropped_event_count",
                "event_log_truncated", "end_reason", "elapsed_seconds", "triggered_seconds", "last_triggered_time", "activation_count",
                "binding", "context", "device", "device_id", "is_tracked");
            Assert.Same(s.Action, data["action"].AsGodotObject());
            Assert.Equal(s.Phase.ToString(), data["phase"].AsString());
            Assert.Equal(s.PreviousPhase.ToString(), data["previous_phase"].AsString());
            Assert.Equal(s.IsInputDown, data["is_input_down"].AsBool());
            Assert.Equal((int)s.InputEdges, data["input_edges"].AsInt32());
            Assert.Equal((int)s.Events, data["events"].AsInt32());
            Assert.Equal(s.EventLog.Count, data["event_log"].AsGodotArray().Count);
            Assert.Equal(s.PressCount, data["press_count"].AsInt32());
            Assert.Equal(s.ReleaseCount, data["release_count"].AsInt32());
            Assert.Equal(s.StartedCount, data["started_count"].AsInt32());
            Assert.Equal(s.TriggeredCount, data["triggered_count"].AsInt32());
            Assert.Equal(s.CompletedCount, data["completed_count"].AsInt32());
            Assert.Equal(s.CanceledCount, data["canceled_count"].AsInt32());
            Assert.Equal(s.DroppedEventCount, data["dropped_event_count"].AsInt32());
            Assert.Equal(s.EventLogTruncated, data["event_log_truncated"].AsBool());
            Assert.Equal(s.EndReason.ToString(), data["end_reason"].AsString());
            Assert.Equal(s.ElapsedSeconds, data["elapsed_seconds"].AsDouble(), 6);
            Assert.Equal(s.TriggeredSeconds, data["triggered_seconds"].AsDouble(), 6);
            Assert.Equal(s.LastTriggeredTime, data["last_triggered_time"].AsDouble(), 6);
            Assert.Equal((long)s.ActivationCount, data["activation_count"].AsInt64());
            Assert.Equal(s.Provenance.Binding, data["binding"].AsGodotObject());
            Assert.Equal(s.Provenance.Context, data["context"].AsGodotObject());
            Assert.Equal(s.Provenance.Device, data["device"].AsGodotObject());
            Assert.Equal(s.Provenance.DeviceId ?? string.Empty, data["device_id"].AsString());
            Assert.Equal(s.IsTracked, data["is_tracked"].AsBool());
            Assert.Equal(s.Value.Raw, data["value"].AsGodotDictionary()["value"].AsVector4());

            var record = s.EventLog[0];
            var logged = data["event_log"].AsGodotArray()[0].AsGodotDictionary();
            ExactKeys(logged, "event", "time", "end_reason", "binding", "device", "device_id");
            Assert.Equal(record.Event.ToString(), logged["event"].AsString());
            Assert.Equal(record.Time, logged["time"].AsDouble(), 6);
            Assert.Equal(record.Provenance.Binding, logged["binding"].AsGodotObject());
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Owner_HasItsKeys_AndEachField()
    {
        var jump = Make.Action("jump");
        var (host, user) = Hosted(jump);
        try
        {
            var owner = user.Ownership.Get(jump);
            var data = user.Ownership.Call("get_owner", jump).AsGodotDictionary();
            ExactKeys(data, "kind", "context", "binding_id");
            Assert.Equal(owner.Kind.ToString().ToLowerInvariant(), data["kind"].AsString());
            Assert.Equal(owner.Binding.Context, data["context"].AsGodotObject());
            Assert.Equal(owner.Binding.BindingId ?? string.Empty, data["binding_id"].AsString());
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Prompt_HasItsKeys_AndEachField()
    {
        var jump = Make.Action("jump");
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var context = Make.Context("C", Make.Bind(jump, Key.Space));
            user.PushContext(context);
            var p = user.Prompts.List(jump, InputDeviceKind.KeyboardMouse).Single();
            var data = Assert.Single(user.Prompts.Call("list", jump, (int)InputDeviceKind.KeyboardMouse).AsGodotArray()).AsGodotDictionary();
            ExactKeys(data, "text", "source_text", "chord_text", "icon_key", "device_kind", "style", "binding", "context");
            Assert.Equal(p.Text, data["text"].AsString());
            Assert.Equal(p.SourceText, data["source_text"].AsString());
            Assert.Equal(p.ChordText, data["chord_text"].AsString());
            Assert.Equal(p.IconKey, data["icon_key"].AsString());
            Assert.Equal((int)p.DeviceKind, data["device_kind"].AsInt32());
            Assert.Equal((int)p.Style, data["style"].AsInt32());
            Assert.Same(p.Binding, data["binding"].AsGodotObject());
            Assert.Same(p.Context, data["context"].AsGodotObject());
        }
        finally { host.Free(); }
    }

    [Fact]
    public void RebindSlot_Conflict_AndResult_HaveTheirKeys_AndEachField()
    {
        var jump = Make.Action("jump");
        var fire = Make.Action("fire");
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var jumpKey = Make.Bind(jump, Key.Space);
            jumpKey.RebindId = "jump_key";
            jumpKey.RebindDisplayName = "Jump";
            var fireKey = Make.Bind(fire, Key.F);
            fireKey.RebindId = "fire_key";
            var context = Make.Context("C", jumpKey, fireKey);
            user.PushContext(context);
            var rebinding = user.Rebinding;

            var slot = rebinding.GetSlots().Single(s => s.Id == "jump_key");
            var slotData = rebinding.Call("get_slot", "jump_key").AsGodotDictionary();
            ExactKeys(slotData, "id", "display_name", "category", "action", "default_source", "current_source", "is_overridden");
            Assert.Equal(slot.Id, slotData["id"].AsString());
            Assert.Equal(slot.DisplayName ?? string.Empty, slotData["display_name"].AsString());
            Assert.Equal(slot.Category ?? string.Empty, slotData["category"].AsString());
            Assert.Same(slot.Action, slotData["action"].AsGodotObject());
            Assert.Equal(slot.DefaultSource, slotData["default_source"].AsGodotObject());
            Assert.Equal(slot.CurrentSource, slotData["current_source"].AsGodotObject());
            Assert.Equal(slot.IsOverridden, slotData["is_overridden"].AsBool());

            var f = InputSource.ForKey(Key.F);
            var conflict = rebinding.FindConflicts("jump_key", f).Single();
            var conflictData = Assert.Single(rebinding.Call("find_conflicts", "jump_key", f, (int)ConflictScope.SameContext).AsGodotArray()).AsGodotDictionary();
            ExactKeys(conflictData, "context", "binding", "source", "rebind_id");
            Assert.Same(conflict.Context, conflictData["context"].AsGodotObject());
            Assert.Same(conflict.Binding, conflictData["binding"].AsGodotObject());
            Assert.Equal(conflict.Source, conflictData["source"].AsGodotObject());
            Assert.Equal(conflict.RebindId ?? string.Empty, conflictData["rebind_id"].AsString());

            var result = rebinding.Call("rebind", "jump_key", f, (int)RebindConflictPolicy.Reject, (int)ConflictScope.SameContext).AsGodotDictionary();
            ExactKeys(result, "id", "applied", "source", "previous_source", "conflicts", "changed_slots", "failure_reason");
            Assert.Equal("jump_key", result["id"].AsString());
            Assert.False(result["applied"].AsBool());
            Assert.Single(result["conflicts"].AsGodotArray());
            Assert.Equal(slot.CurrentSource, result["previous_source"].AsGodotObject());
            Assert.NotEqual(string.Empty, result["failure_reason"].AsString());
        }
        finally { host.Free(); }
    }
}
