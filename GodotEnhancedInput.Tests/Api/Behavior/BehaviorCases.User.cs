using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests.Api.Behavior;

// InputUser's own snake_case members (Runtime/InputUser.Scripting.cs, InputUser.Features.cs): reads with the action as
// the resource, its id, its name, an unknown name and a wrong type; every change on a closed user; the dictionaries
// against every field of the C# value they copy; subscriptions, routes, feed and the feature properties.
public static partial class BehaviorCases
{
    // ------------------------------------------------------------------
    //  Shared arranges and helpers
    // ------------------------------------------------------------------

    private static void Down(ParityWorld w) => w.Press(w.User, Key.Space, true);

    private static void Tap(ParityWorld w)
    {
        w.Press(w.User, Key.Space, true);
        w.Press(w.User, Key.Space, false);
    }

    private static void ClosedAfterDown(ParityWorld w)
    {
        Down(w);
        w.User.Close();
    }

    private static void JumpHasId(ParityWorld w)
    {
        w.Jump.Id = "act.jump";
        Down(w);
    }

    // C#'s strict Read<T> throws InvalidCastException, which the runner does not take as a refusal: the same refusal as
    // an ArgumentException (GDScript must answer neutral, with an error).
    private static object Strict(Func<object> read)
    {
        try { return read(); }
        catch (InvalidCastException e) { throw new ArgumentException(e.Message, e); }
    }

    // Every public instance property of a C# value a dictionary copies must be one this file maps: a property added to
    // the C# type fails here until the GDScript dictionary carries it too.
    private static void Mapped(Type type, params string[] mapped)
    {
        var missing = type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).Except(mapped).ToList();
        Assert.True(missing.Count == 0, $"{type.Name} has fields the GDScript dictionary does not carry: {string.Join(", ", missing)}");
    }

    private static Dictionary<string, object> Source(SourceKey? source)
        => source is { } s ? new() { ["kind"] = s.Kind, ["code"] = s.Code, ["device"] = s.Device, ["name"] = s.Name ?? "" } : null;

    // What get_state's dictionary must hold: every field of the C# ActionSnapshot, enums as their numbers.
    private static Dictionary<string, object> Snapshot(ActionSnapshot s)
    {
        Mapped(typeof(ActionSnapshot), "Action", "Phase", "PreviousPhase", "Value", "IsInputDown", "InputEdges", "Events", "EventLog",
               "PressCount", "ReleaseCount", "StartedCount", "TriggeredCount", "CompletedCount", "CanceledCount", "DroppedEventCount",
               "EventLogTruncated", "EndReason", "ElapsedSeconds", "TriggeredSeconds", "LastTriggeredTime", "ActivationCount",
               "Provenance", "IsTracked", "ExplicitOwner");
        Mapped(typeof(ActionEventRecord), "Event", "Time", "EndReason", "Provenance");
        Mapped(typeof(ExplicitOwner), "Kind", "Binding");
        var data = new Dictionary<string, object>
        {
            ["action"] = s.Action, ["phase"] = s.Phase, ["previous_phase"] = s.PreviousPhase, ["value"] = Value(s.Value),
            ["is_input_down"] = s.IsInputDown, ["input_edges"] = s.InputEdges, ["events"] = s.Events,
            ["event_log"] = s.EventLog.Select(r => Provenance(new Dictionary<string, object>
            { ["event"] = r.Event, ["time"] = Clock(r.Time), ["end_reason"] = r.EndReason }, r.Provenance)).ToList(),
            ["press_count"] = s.PressCount, ["release_count"] = s.ReleaseCount, ["started_count"] = s.StartedCount,
            ["triggered_count"] = s.TriggeredCount, ["completed_count"] = s.CompletedCount, ["canceled_count"] = s.CanceledCount,
            ["dropped_event_count"] = s.DroppedEventCount, ["event_log_truncated"] = s.EventLogTruncated, ["end_reason"] = s.EndReason,
            ["elapsed_seconds"] = s.ElapsedSeconds, ["triggered_seconds"] = s.TriggeredSeconds, ["last_triggered_time"] = s.LastTriggeredTime,
            ["activation_count"] = (long)s.ActivationCount, ["is_tracked"] = s.IsTracked,
            ["explicit_owner"] = new Dictionary<string, object>
            {
                ["kind"] = s.ExplicitOwner.Kind, ["context"] = s.ExplicitOwner.Binding.Context, ["binding_id"] = s.ExplicitOwner.Binding.BindingId ?? "",
            },
        };
        return Provenance(data, s.Provenance);
    }

    private static Dictionary<string, object> Provenance(Dictionary<string, object> into, InputProvenance p)
    {
        Mapped(typeof(InputProvenance), "Binding", "Context", "Address", "Source", "Device", "DeviceId", "PassThrough");
        into["binding"] = p.Binding;
        into["context"] = p.Context;
        into["binding_id"] = p.Address.BindingId ?? "";
        into["source"] = Source(p.Source);
        into["device"] = p.Device;
        into["device_id"] = p.DeviceId;
        into["pass_through"] = p.PassThrough;
        return into;
    }

    // What read's dictionary must hold: every field of ActionValue but its payload (get_skeleton, get_custom read that).
    private static Dictionary<string, object> Value(ActionValue v)
    {
        Mapped(typeof(ActionValue), "Kind", "Flags", "Phase", "Raw", "Lane1", "Lane2", "Lane3", "Sample", "Payload", "IsNonZero",
               "Magnitude", "Strength", "IsPresent", "IsValid", "IsActuated");
        Mapped(typeof(InputSampleInfo), "TimestampUsec", "TimestampSeconds", "Sequence", "SourceId");
        return new()
        {
            ["kind"] = v.Kind, ["flags"] = v.Flags, ["phase"] = v.Phase, ["value"] = v.Raw,
            ["lanes"] = new List<object> { v.Raw, v.Lane1, v.Lane2, v.Lane3 },
            ["present"] = v.IsPresent, ["valid"] = v.IsValid, ["actuated"] = v.IsActuated, ["magnitude"] = v.Magnitude, ["strength"] = v.Strength,
            ["timestamp"] = v.Sample.TimestampSeconds, ["sequence"] = (long)v.Sample.Sequence, ["source_id"] = v.Sample.SourceId,
        };
    }

    // The keys every structured getter starts from.
    private static Dictionary<string, object> Common(ActionValue v) => new()
    {
        ["present"] = v.IsPresent, ["valid"] = v.IsValid, ["actuated"] = v.IsActuated, ["flags"] = v.Flags, ["timestamp"] = v.Sample.TimestampSeconds,
    };

    // The structured getters' dictionaries, from the C# struct each reads as (every field of it).
    private static Dictionary<string, object> Pose(ActionValue v)
    {
        Mapped(typeof(InputPose), "Position", "Rotation", "LinearVelocity", "AngularVelocity", "Tracking", "State", "Transform");
        v.TryAsPose(out var p);
        var d = Common(v);
        d["position"] = p.Position; d["rotation"] = p.Rotation; d["linear_velocity"] = p.LinearVelocity; d["angular_velocity"] = p.AngularVelocity;
        d["tracking"] = p.Tracking; d["state"] = p.State; d["transform"] = p.Transform;
        return d;
    }

    private static Dictionary<string, object> Pose2D(ActionValue v)
    {
        Mapped(typeof(InputPose2D), "Position", "Heading", "Velocity", "AngularVelocity", "Tracking", "Transform");
        v.TryAsPose2D(out var p);
        var d = Common(v);
        d["position"] = p.Position; d["heading"] = p.Heading; d["velocity"] = p.Velocity; d["angular_velocity"] = p.AngularVelocity;
        d["tracking"] = p.Tracking; d["transform"] = p.Transform;
        return d;
    }

    private static Dictionary<string, object> Ray(ActionValue v)
    {
        Mapped(typeof(InputRay), "Origin", "Direction", "IsValid", "HasOrigin", "HasDirection");
        v.TryAsRay(out var r);
        var d = Common(v);
        d["origin"] = r.Origin; d["direction"] = r.Direction; d["has_origin"] = r.HasOrigin; d["has_direction"] = r.HasDirection; d["valid"] = r.IsValid;
        return d;
    }

    private static Dictionary<string, object> Touch(ActionValue v)
    {
        Mapped(typeof(TouchContact), "FingerId", "Position", "Delta", "Velocity", "VelocityValid", "Pressure", "Phase", "TimestampUsec", "IsDown");
        v.TryAsTouch(out var t);
        var d = Common(v);
        d["finger"] = t.FingerId; d["position"] = t.Position; d["delta"] = t.Delta; d["velocity"] = t.Velocity; d["velocity_valid"] = t.VelocityValid;
        d["pressure"] = t.Pressure; d["phase"] = t.Phase; d["is_down"] = t.IsDown; d["timestamp"] = t.TimestampUsec / 1_000_000.0;
        return d;
    }

    private static Dictionary<string, object> Pen(ActionValue v)
    {
        Mapped(typeof(PenSample), "Position", "Delta", "Pressure", "Tilt", "Eraser", "InContact", "Hovering", "BarrelRotation", "TimestampUsec");
        v.TryAsPen(out var p);
        var d = Common(v);
        d["position"] = p.Position; d["delta"] = p.Delta; d["pressure"] = p.Pressure; d["tilt"] = p.Tilt; d["eraser"] = p.Eraser;
        d["in_contact"] = p.InContact; d["hovering"] = p.Hovering; d["barrel_rotation"] = p.BarrelRotation; d["timestamp"] = p.TimestampUsec / 1_000_000.0;
        return d;
    }

    private static Dictionary<string, object> Skeleton(ActionValue v)
    {
        var d = Common(v);
        var s = v.AsSkeleton();
        d["layout"] = s?.Layout.Name ?? ""; d["root"] = s?.RootTransform ?? Transform3D.Identity; d["joints"] = new List<object>();
        return d;
    }

    private static Dictionary<string, object> CustomValue(ActionValue v)
    {
        var d = Common(v);
        d["type"] = ""; d["lanes"] = new List<object> { v.Raw, v.Lane1, v.Lane2, v.Lane3 }; d["payload"] = null;
        return d;
    }

    private static Dictionary<string, object> Sample(InputSample s)
    {
        Mapped(typeof(InputSample), "Value", "IsTracked", "IsValid", "Timestamp");
        return new() { ["value"] = Value(s.Value), ["tracked"] = s.IsTracked, ["valid"] = s.IsValid, ["timestamp"] = Clock(s.Timestamp) };
    }

    private static Dictionary<string, object> Progress(TriggerProgress p)
    {
        Mapped(typeof(TriggerProgress), "Trigger", "Binding", "Context", "Phase", "Elapsed", "Duration", "Count", "Target", "Remaining", "Fraction");
        return new()
        {
            ["trigger"] = p.Trigger, ["binding"] = p.Binding, ["context"] = p.Context, ["phase"] = p.Phase, ["elapsed"] = p.Elapsed,
            ["duration"] = p.Duration, ["remaining"] = p.Remaining, ["fraction"] = p.Fraction, ["count"] = p.Count, ["target"] = p.Target,
        };
    }

    // What on's callback dictionary must hold: every field of ActionEventArgs.
    private static Dictionary<string, object> Event(ActionEventArgs e)
    {
        Mapped(typeof(ActionEventArgs), "Binding", "BindingAddress", "Source", "Device", "Timestamp", "EndReason", "User", "Action", "Event",
               "Value", "Phase", "ElapsedSeconds", "TriggeredSeconds");
        return new()
        {
            ["user"] = e.User, ["action"] = e.Action, ["event"] = e.Event, ["phase"] = e.Phase, ["value"] = Value(e.Value),
            ["elapsed_seconds"] = e.ElapsedSeconds, ["triggered_seconds"] = e.TriggeredSeconds, ["end_reason"] = e.EndReason,
            ["timestamp"] = e.Timestamp, ["binding"] = e.Binding, ["context"] = e.BindingAddress.Context,
            ["binding_id"] = e.BindingAddress.BindingId ?? "", ["source"] = Source(e.Source), ["device"] = e.Device,
        };
    }

    // Event times are the engine's clock when the event arrived, which differs between the two worlds: both sides compare
    // a time after the start as "clock" (and an unset time as itself).
    private static object Clock(double time) => time > 0 ? "clock" : time;

    // GDScript's side of Clock, over get_state dictionaries: "var s = clock.call(<state>)".
    private const string GdClock = "var clock = func(s):\n\tif s != null:\n\t\tfor r in s[\"event_log\"]:\n\t\t\tr[\"time\"] = \"clock\" if r[\"time\"] > 0.0 else r[\"time\"]\n\treturn s\n";

    // A key press and a tick, from GDScript.
    private const string GdDown = "var e := InputEventKey.new()\ne.physical_keycode = KEY_SPACE\ne.pressed = true\nw.user.feed(e)\nw.host.tick(1.0 / 60)";

    // ------------------------------------------------------------------
    //  Boolean reads: resource, id, name, unknown name, wrong type, closed user
    // ------------------------------------------------------------------

    [CaseSet]
    private static IEnumerable<BehaviorCase> UserBoolReads()
    {
        var reads = new (string Member, Func<InputUser, EnhancedInputAction, object> Cs, Action<ParityWorld> Arrange)[]
        {
            ("is_input_down", (u, a) => u.IsInputDown(a), Down),
            ("was_released", (u, a) => u.WasReleased(a), Tap),
            ("was_started", (u, a) => u.WasStarted(a), Down),
            ("was_triggered", (u, a) => u.WasTriggered(a), Down),
            ("was_completed", (u, a) => u.WasCompleted(a), Tap),
            ("was_canceled", (u, a) => u.WasCanceled(a), w => { Down(w); w.User.ClearInput(); w.Tick(); }),
            ("is_action_enabled", (u, a) => u.IsActionEnabled(a), null),
            ("get_phase", (u, a) => u.GetPhase(a), Down),
        };
        foreach (var (m, cs, arrange) in reads)
        {
            string covers = "InputUser." + m;
            yield return Case.Same(covers, $"{m} by resource", w => cs(w.User, w.Jump), $"return w.user.{m}(w.jump)", arrange);
            yield return Case.Same(covers, $"{m} by name", w => cs(w.User, w.User.FindAction("jump")), $"return w.user.{m}(\"jump\")", arrange);
            yield return Case.Same(covers, $"{m} by id", w => cs(w.User, w.User.FindAction("act.jump")), $"return w.user.{m}(\"act.jump\")",
                w => { w.Jump.Id = "act.jump"; arrange?.Invoke(w); });
            yield return Case.Same(covers, $"{m} of an unknown name", w => cs(w.User, w.User.FindAction("no_such")), $"return w.user.{m}(\"no_such\")", arrange);
            yield return Case.Same(covers, $"{m} of a context, not an action", w => cs(w.User, w.Game as GodotObject as EnhancedInputAction),
                $"return w.user.{m}(w.game)", arrange);
            yield return Case.Same(covers, $"{m} of null", w => cs(w.User, null), $"return w.user.{m}(null)", arrange);
            yield return Case.Same(covers, $"{m} on a closed user", w => cs(w.User, w.Jump), $"return w.user.{m}(w.jump)",
                w => { arrange?.Invoke(w); w.User.Close(); });
            yield return Case.Same(covers, $"{m} by name on a closed user", w => cs(w.User, w.User.FindAction("jump")), $"return w.user.{m}(\"jump\")",
                w => { arrange?.Invoke(w); w.User.Close(); });
        }
        yield return Case.Same("InputUser.is_action_enabled", "is_action_enabled of a disabled action", w => w.User.IsActionEnabled(w.Jump),
            "return w.user.is_action_enabled(w.jump)", w => w.User.SetActionEnabled(w.Jump, false));
        yield return Case.Same("InputUser.get_phase", "get_phase of an ongoing hold", w => w.User.GetPhase(w.Jump), "return w.user.get_phase(w.jump)",
            w => { w.Jump.Triggers.Add(new HoldTrigger { HoldSeconds = 1f }); Down(w); });

        // Buffered triggers: within the window after the press was let go.
        static void Buffered(ParityWorld w) => Tap(w);
        yield return Case.Same("InputUser.has_buffered_trigger", "has_buffered_trigger within the window", w => w.User.HasBufferedTrigger(w.Jump, 0.5),
            "return w.user.has_buffered_trigger(w.jump, 0.5)", Buffered);
        yield return Case.Same("InputUser.has_buffered_trigger", "has_buffered_trigger by name", w => w.User.HasBufferedTrigger(w.Jump, 0.5),
            "return w.user.has_buffered_trigger(\"jump\", 0.5)", Buffered);
        yield return Case.Same("InputUser.has_buffered_trigger", "has_buffered_trigger outside the window", w => w.User.HasBufferedTrigger(w.Jump, 0.001),
            "return w.user.has_buffered_trigger(w.jump, 0.001)", Buffered);
        yield return Case.Same("InputUser.has_buffered_trigger", "has_buffered_trigger of an unknown name", w => w.User.HasBufferedTrigger(null, 0.5),
            "return w.user.has_buffered_trigger(\"no_such\", 0.5)", Buffered);
        yield return Case.Same("InputUser.has_buffered_trigger", "has_buffered_trigger on a closed user", w => w.User.HasBufferedTrigger(w.Jump, 0.5),
            "return w.user.has_buffered_trigger(w.jump, 0.5)", w => { Buffered(w); w.User.Close(); });
        yield return Case.Same("InputUser.try_consume_buffered_trigger", "try_consume_buffered_trigger consumes once",
            w => new object[] { w.User.TryConsumeBufferedTrigger(w.Jump, 0.5), w.User.TryConsumeBufferedTrigger(w.Jump, 0.5) },
            "return [w.user.try_consume_buffered_trigger(w.jump, 0.5), w.user.try_consume_buffered_trigger(w.jump, 0.5)]", Buffered,
            observe: w => w.User.HasBufferedTrigger(w.Jump, 0.5));
        yield return Case.Same("InputUser.try_consume_buffered_trigger", "try_consume_buffered_trigger by name",
            w => w.User.TryConsumeBufferedTrigger(w.Jump, 0.5), "return w.user.try_consume_buffered_trigger(\"jump\", 0.5)", Buffered,
            observe: w => w.User.HasBufferedTrigger(w.Jump, 0.5));
        yield return Case.Same("InputUser.try_consume_buffered_trigger", "try_consume_buffered_trigger of an unknown name",
            w => w.User.TryConsumeBufferedTrigger(null, 0.5), "return w.user.try_consume_buffered_trigger(\"no_such\", 0.5)", Buffered,
            observe: w => w.User.HasBufferedTrigger(w.Jump, 0.5));
        yield return Case.Same("InputUser.try_consume_buffered_trigger", "try_consume_buffered_trigger on a closed user",
            w => w.User.TryConsumeBufferedTrigger(w.Jump, 0.5), "return w.user.try_consume_buffered_trigger(w.jump, 0.5)",
            w => { Buffered(w); w.User.Close(); });
    }

    // ------------------------------------------------------------------
    //  Typed and structured values
    // ------------------------------------------------------------------

    [CaseSet]
    private static IEnumerable<BehaviorCase> UserValues()
    {
        static void Throttled(ParityWorld w) { w.User.Feed(Rig.KeyEvent(Key.E, true)); Down(w); }
        static void Moved(ParityWorld w) { w.User.Feed(Rig.KeyEvent(Key.D, true)); w.User.Feed(Rig.KeyEvent(Key.W, true)); w.Tick(); }

        yield return Case.Same("InputUser.get_bool", "get_bool on a press", w => w.User.Read<bool>(w.Jump), "return w.user.get_bool(w.jump)", Down);
        yield return Case.Same("InputUser.get_bool", "get_bool by name", w => w.User.Read<bool>(w.Jump), "return w.user.get_bool(\"jump\")", Down);
        yield return Case.Same("InputUser.get_bool", "get_bool of an unknown name", w => w.User.Read<bool>(null), "return w.user.get_bool(\"no_such\")", Down);
        yield return Case.Same("InputUser.get_bool", "get_bool on a closed user", w => w.User.Read<bool>(w.Jump), "return w.user.get_bool(w.jump)", ClosedAfterDown);
        yield return Case.Same("InputUser.get_float", "get_float of an axis", w => w.User.Read<float>(w.Throttle), "return w.user.get_float(w.throttle)", Throttled);
        yield return Case.Same("InputUser.get_float", "get_float of a button", w => w.User.Read<float>(w.Jump), "return w.user.get_float(w.jump)", Down);
        yield return Case.Same("InputUser.get_float", "get_float of a 2D axis", w => Strict(() => w.User.Read<float>(w.Move)), "return w.user.get_float(w.move)", Moved);
        yield return Case.Same("InputUser.get_float", "get_float of an unknown name", w => w.User.Read<float>(null), "return w.user.get_float(\"no_such\")", Down);
        yield return Case.Same("InputUser.get_vector2", "get_vector2 of a 2D axis", w => w.User.Read<Vector2>(w.Move), "return w.user.get_vector2(w.move)", Moved);
        yield return Case.Same("InputUser.get_vector2", "get_vector2 of a button", w => Strict(() => w.User.Read<Vector2>(w.Jump)), "return w.user.get_vector2(w.jump)", Down);
        yield return Case.Same("InputUser.get_vector2", "get_vector2 on a closed user", w => w.User.Read<Vector2>(w.Move), "return w.user.get_vector2(w.move)",
            w => { Moved(w); w.User.Close(); });
        yield return Case.Same("InputUser.get_vector3", "get_vector3 of a 2D axis", w => Strict(() => w.User.Read<Vector3>(w.Move)), "return w.user.get_vector3(w.move)", Moved);
        yield return Case.Same("InputUser.get_vector3", "get_vector3 of a button", w => Strict(() => w.User.Read<Vector3>(w.Jump)), "return w.user.get_vector3(w.jump)", Down);
        yield return Case.Same("InputUser.get_vector4", "get_vector4 of a 2D axis", w => Strict(() => w.User.Read<Vector4>(w.Move)), "return w.user.get_vector4(w.move)", Moved);
        yield return Case.Same("InputUser.get_vector4", "get_vector4 of an unknown name", w => w.User.Read<Vector4>(null), "return w.user.get_vector4(\"no_such\")", Moved);
        yield return Case.Same("InputUser.get_int", "get_int of a button", w => Strict(() => w.User.Read<int>(w.Jump)), "return w.user.get_int(w.jump)", Down);
        yield return Case.Same("InputUser.get_int", "get_int of an unknown name", w => w.User.Read<int>(null), "return w.user.get_int(\"no_such\")", Down);
        yield return Case.Same("InputUser.get_option_id", "get_option_id of a button", w => Strict(() => w.User.Read<string>(w.Jump)), "return w.user.get_option_id(w.jump)", Down);
        yield return Case.Same("InputUser.get_option_id", "get_option_id of an unknown name", w => w.User.Read<string>(null), "return w.user.get_option_id(\"no_such\")", Down);
        yield return Case.Same("InputUser.get_rotation", "get_rotation of a 2D axis", w => Strict(() => w.User.Read<Quaternion>(w.Move)), "return w.user.get_rotation(w.move)", Moved,
            neutral: Quaternion.Identity);
        yield return Case.Same("InputUser.get_rotation", "get_rotation of an unknown name", w => w.User.Read<Quaternion>(null), "return w.user.get_rotation(\"no_such\")", Moved,
            neutral: Quaternion.Identity);

        // An Enum action: its option index and id.
        static void Options(ParityWorld w)
        {
            var mode = Make.Action("mode", ActionValueKind.Enum);
            mode.Options = new Godot.Collections.Array<InputEnumOption> { InputEnumOption.Create("walk"), InputEnumOption.Create("run"), InputEnumOption.Create("fly") };
            w.Add("mode", mode);
            w.User.PushContext(Make.Context("modes", Make.Bind(mode, Key.R)));
            w.User.Inject(mode, ActionValue.FromOption(2, true));
            w.Tick();
        }
        yield return Case.Same("InputUser.get_int", "get_int of an option", w => w.User.Read<int>(w.User.FindAction("mode")), "return w.user.get_int(w.mode)", Options);
        yield return Case.Same("InputUser.get_option_id", "get_option_id of an option", w => w.User.Read<string>(w.User.FindAction("mode")),
            "return w.user.get_option_id(\"mode\")", Options);
        yield return Case.Same("InputUser.get_option_id", "get_option_id on a closed user", w => w.User.Read<string>(w.User.FindAction("mode") ?? (EnhancedInputAction)w.Objects["mode"]),
            "return w.user.get_option_id(w.mode)", w => { Options(w); w.User.Close(); });

        // Structured kinds, injected, against every field of the C# struct.
        static void Head(ParityWorld w)
        {
            var head = Make.Action("head", ActionValueKind.Pose3D);
            w.Add("head", head);
            w.User.PushContext(Make.Context("xr", Make.Bind(head, InputSource.ForVirtual("head"))));
            w.User.Inject(head, ActionValue.FromPose(new InputPose
            {
                Position = new Vector3(0, 1.7f, 0.25f), Rotation = new Quaternion(0, 0.6f, 0, 0.8f), LinearVelocity = new Vector3(1, 0, 0),
                AngularVelocity = new Vector3(0, 2, 0), Tracking = TrackingFlags.Position | TrackingFlags.Rotation,
            }));
            w.Tick();
        }
        static EnhancedInputAction Obj(ParityWorld w, string name) => (EnhancedInputAction)w.Objects[name];
        yield return Case.Same("InputUser.get_pose", "get_pose of a pose", w => Pose(w.User.Read(Obj(w, "head"))), "return w.user.get_pose(w.head)", Head);
        yield return Case.Same("InputUser.get_pose", "get_pose of an absent pose", w => Pose(w.User.Read(Obj(w, "head"))), "return w.user.get_pose(\"head\")",
            w => { Head(w); w.Tick(); });
        yield return Case.Same("InputUser.get_pose", "get_pose of a button", w => Strict(() => w.User.Read<InputPose>(w.Jump)), "return w.user.get_pose(w.jump)", Down,
            neutral: Pose(ActionValue.Zero(ActionValueKind.Pose3D)));
        yield return Case.Same("InputUser.get_pose", "get_pose of an unknown name", w => w.User.Read<InputPose>(null), "return w.user.get_pose(\"no_such\")", Down,
            neutral: Pose(ActionValue.Zero(ActionValueKind.Pose3D)));
        yield return Case.Same("InputUser.get_pose", "get_pose on a closed user", w => Pose(w.User.Read(Obj(w, "head"))), "return w.user.get_pose(w.head)",
            w => { Head(w); w.User.Close(); });
        yield return Case.Same("InputUser.get_sample", "get_sample of a pose", w => Sample(w.User.Read<InputSample>(Obj(w, "head"))), "var s = w.user.get_sample(\"head\")\ns[\"timestamp\"] = \"clock\" if s[\"timestamp\"] > 0.0 else s[\"timestamp\"]\nreturn s", Head);
        yield return Case.Same("InputUser.get_sample", "get_sample of a button", w => Sample(w.User.Read<InputSample>(w.Jump)), "var s = w.user.get_sample(w.jump)\ns[\"timestamp\"] = \"clock\" if s[\"timestamp\"] > 0.0 else s[\"timestamp\"]\nreturn s", Down);
        yield return Case.Same("InputUser.get_sample", "get_sample on a closed user", w => Sample(w.User.Read<InputSample>(w.Jump)), "var s = w.user.get_sample(w.jump)\ns[\"timestamp\"] = \"clock\" if s[\"timestamp\"] > 0.0 else s[\"timestamp\"]\nreturn s", ClosedAfterDown);
        yield return Case.Same("InputUser.get_sample", "get_sample of an unknown name", w => w.User.Read<InputSample>(null), "return w.user.get_sample(\"no_such\")", Down,
            neutral: Sample(default));

        static void Planar(ParityWorld w)
        {
            var body = Make.Action("body", ActionValueKind.Pose2D);
            w.Add("body", body);
            w.User.PushContext(Make.Context("plane", Make.Bind(body, InputSource.ForVirtual("body"))));
            w.User.Inject(body, ActionValue.FromPose2D(new InputPose2D
            { Position = new Vector2(3, 4), Heading = 0.5f, Velocity = new Vector2(1, 1), AngularVelocity = 0.25f, Tracking = TrackingFlags.Position }));
            w.Tick();
        }
        yield return Case.Same("InputUser.get_pose2d", "get_pose2d of a 2D pose", w => Pose2D(w.User.Read(Obj(w, "body"))), "return w.user.get_pose2d(w.body)", Planar);
        yield return Case.Same("InputUser.get_pose2d", "get_pose2d of a button", w => Strict(() => w.User.Read<InputPose2D>(w.Jump)), "return w.user.get_pose2d(w.jump)", Down,
            neutral: Pose2D(ActionValue.Zero(ActionValueKind.Pose2D)));

        static void Pointer(ParityWorld w)
        {
            var aim = Make.Action("aim", ActionValueKind.Ray3D);
            w.Add("aim", aim);
            w.User.PushContext(Make.Context("rays", Make.Bind(aim, InputSource.ForVirtual("aim"))));
            w.User.Inject(aim, ActionValue.FromRay(new Vector3(1, 2, 3), new Vector3(0, 0, -1)));
            w.Tick();
        }
        yield return Case.Same("InputUser.get_ray", "get_ray of a ray", w => Ray(w.User.Read(Obj(w, "aim"))), "return w.user.get_ray(w.aim)", Pointer);
        yield return Case.Same("InputUser.get_ray", "get_ray of a button", w => Strict(() => w.User.Read<InputRay>(w.Jump)), "return w.user.get_ray(w.jump)", Down,
            neutral: Ray(ActionValue.Zero(ActionValueKind.Ray3D)));

        static void Finger(ParityWorld w)
        {
            var touch = Make.Action("touch", ActionValueKind.TouchContact);
            w.Add("touch", touch);
            w.User.PushContext(Make.Context("touches", Make.Bind(touch, InputSource.ForVirtual("touch"))));
            w.User.Inject(touch, ActionValue.FromTouch(new TouchContact
            {
                FingerId = 2, Position = new Vector2(10, 20), Delta = new Vector2(1, 2), Velocity = new Vector2(60, 120), VelocityValid = true,
                Pressure = 0.5f, Phase = ContactPhase.Moved, TimestampUsec = 1_250_000,
            }));
            w.Tick();
        }
        yield return Case.Same("InputUser.get_touch", "get_touch of a contact", w => Touch(w.User.Read(Obj(w, "touch"))), "return w.user.get_touch(w.touch)", Finger);
        yield return Case.Same("InputUser.get_touch", "get_touch of a button", w => Strict(() => w.User.Read<TouchContact>(w.Jump)), "return w.user.get_touch(w.jump)", Down,
            neutral: Touch(ActionValue.Zero(ActionValueKind.TouchContact)));

        static void Stylus(ParityWorld w)
        {
            var pen = Make.Action("pen", ActionValueKind.PenSample);
            w.Add("pen", pen);
            w.User.PushContext(Make.Context("pens", Make.Bind(pen, InputSource.ForVirtual("pen"))));
            w.User.Inject(pen, ActionValue.FromPen(new PenSample
            {
                Position = new Vector2(5, 6), Delta = new Vector2(1, 0), Pressure = 0.75f, Tilt = new Vector2(0.1f, 0.2f), Eraser = true,
                InContact = true, Hovering = false, BarrelRotation = 0.3f, TimestampUsec = 2_000_000,
            }));
            w.Tick();
        }
        yield return Case.Same("InputUser.get_pen", "get_pen of a pen", w => Pen(w.User.Read(Obj(w, "pen"))), "return w.user.get_pen(w.pen)", Stylus);
        yield return Case.Same("InputUser.get_pen", "get_pen of a button", w => Strict(() => w.User.Read<PenSample>(w.Jump)), "return w.user.get_pen(w.jump)", Down,
            neutral: Pen(ActionValue.Zero(ActionValueKind.PenSample)));

        static void Bones(ParityWorld w)
        {
            var hand = Make.Action("hand", ActionValueKind.Skeleton);
            w.Add("hand", hand);
            w.User.PushContext(Make.Context("hands", Make.Bind(hand, InputSource.ForVirtual("hand"))));
        }
        yield return Case.Same("InputUser.get_skeleton", "get_skeleton with no skeleton", w => Skeleton(w.User.Read(Obj(w, "hand"))),
            "return w.user.get_skeleton(w.hand)", Bones);
        yield return Case.Same("InputUser.get_skeleton", "get_skeleton of a button", w => Strict(() => w.User.Read<InputSkeleton>(w.Jump)),
            "return w.user.get_skeleton(w.jump)", Down, neutral: Skeleton(ActionValue.Zero(ActionValueKind.Skeleton)));
        static void Custom(ParityWorld w)
        {
            var gesture = Make.Action("gesture", ActionValueKind.Custom);
            w.Add("gesture", gesture);
            w.User.PushContext(Make.Context("gestures", Make.Bind(gesture, InputSource.ForVirtual("gesture"))));
        }
        yield return Case.Same("InputUser.get_custom", "get_custom with no payload", w => CustomValue(w.User.Read(Obj(w, "gesture"))),
            "return w.user.get_custom(w.gesture)", Custom);
        yield return Case.Same("InputUser.get_custom", "get_custom of a button", w => Strict(() => w.User.Read<ICustomInputPayload>(w.Jump)),
            "return w.user.get_custom(w.jump)", Down, neutral: CustomValue(ActionValue.Zero(ActionValueKind.Custom)));

        // has_value, get_read_status, read
        yield return Case.Same("InputUser.has_value", "has_value of a pose", w => w.User.TryRead<InputPose>(Obj(w, "head"), out _), "return w.user.has_value(w.head)", Head);
        yield return Case.Same("InputUser.has_value", "has_value of an absent pose", w => w.User.TryRead<InputPose>(Obj(w, "head"), out _), "return w.user.has_value(w.head)",
            w => { Head(w); w.Tick(); });
        yield return Case.Same("InputUser.has_value", "has_value of an unknown name", w => w.User.TryRead<bool>(null, out _), "return w.user.has_value(\"no_such\")", Down);
        yield return Case.Same("InputUser.has_value", "has_value on a closed user", w => w.User.TryRead<bool>(w.Jump, out _), "return w.user.has_value(w.jump)", ClosedAfterDown);
        yield return Case.Same("InputUser.get_read_status", "get_read_status of a pose", w => { w.User.TryRead<InputPose>(Obj(w, "head"), out _, out var s); return s; },
            "return w.user.get_read_status(w.head)", Head);
        yield return Case.Same("InputUser.get_read_status", "get_read_status of an absent pose", w => { w.User.TryRead<InputPose>(Obj(w, "head"), out _, out var s); return s; },
            "return w.user.get_read_status(\"head\")", w => { Head(w); w.Tick(); });
        yield return Case.Same("InputUser.get_read_status", "get_read_status on a closed user", w => { w.User.TryRead<bool>(w.Jump, out _, out var s); return s; },
            "return w.user.get_read_status(w.jump)", ClosedAfterDown);
        yield return Case.Same("InputUser.get_read_status", "get_read_status of an unknown name", w => { w.User.TryRead<bool>(null, out _, out var s); return s; },
            "return w.user.get_read_status(\"no_such\")", Down, neutral: (int)ReadStatus.NoState);
        yield return Case.Same("InputUser.read", "read of a 2D axis", w => Value(w.User.Read(w.Move)), "return w.user.read(w.move)", Moved);
        yield return Case.Same("InputUser.read", "read of a touch", w => Value(w.User.Read(Obj(w, "touch"))), "return w.user.read(\"touch\")", Finger);
        yield return Case.Same("InputUser.read", "read on a closed user", w => Value(w.User.Read(w.Jump)), "return w.user.read(w.jump)", ClosedAfterDown);
        yield return Case.Same("InputUser.read", "read of an unknown name", w => Value(w.User.Read(null)), "return w.user.read(\"no_such\")", Down);
    }

    // ------------------------------------------------------------------
    //  States, every state, trigger progress, capture
    // ------------------------------------------------------------------

    [CaseSet]
    private static IEnumerable<BehaviorCase> UserStates()
    {
        yield return Case.Same("InputUser.get_state", "get_state on a press", w => Snapshot(w.User.GetState(w.Jump)), GdClock + "return clock.call(w.user.get_state(w.jump))", Down);
        yield return Case.Same("InputUser.get_state", "get_state after a tap, by name", w => Snapshot(w.User.GetState(w.Jump)), GdClock + "return clock.call(w.user.get_state(\"jump\"))",
            w => { w.User.Feed(Rig.KeyEvent(Key.Space, true)); w.User.Feed(Rig.KeyEvent(Key.Space, false)); w.Tick(); });
        yield return Case.Same("InputUser.get_state", "get_state after a cut off", w => Snapshot(w.User.GetState(w.Jump)), GdClock + "return clock.call(w.user.get_state(w.jump))",
            w => { Down(w); w.User.ClearInput(InputEndReason.DeviceDisconnected); w.Tick(); });
        yield return Case.Same("InputUser.get_state", "get_state of an injection", w => Snapshot(w.User.GetState(w.Move)), GdClock + "return clock.call(w.user.get_state(w.move))",
            w => { w.User.Inject(w.Move, new Vector2(0.5f, 0)); w.Tick(); });
        yield return Case.Same("InputUser.get_state", "get_state on a closed user", w => Snapshot(w.User.GetState(w.Jump)), GdClock + "return clock.call(w.user.get_state(w.jump))", ClosedAfterDown);
        yield return Case.Same("InputUser.get_state", "get_state of an unknown name", w => Snapshot(w.User.GetState(null)), GdClock + "return clock.call(w.user.get_state(\"no_such\"))", Down);
        yield return Case.Same("InputUser.get_all_states", "get_all_states after a press", w => w.User.GetAllStates().Select(Snapshot).ToList(),
            GdClock + "return w.user.get_all_states().map(clock)", w => { w.User.Feed(Rig.KeyEvent(Key.D, true)); Down(w); });
        yield return Case.Same("InputUser.get_all_states", "get_all_states on a closed user", w => w.User.GetAllStates().Select(Snapshot).ToList(),
            GdClock + "return w.user.get_all_states().map(clock)", ClosedAfterDown);

        static void Held(ParityWorld w)
        {
            w.Jump.Triggers.Add(new HoldTrigger { HoldSeconds = 1f });
            w.Press(w.User, Key.Space, true);
            w.Tick(0.25);
        }
        yield return Case.Same("InputUser.get_trigger_progress", "get_trigger_progress of a hold", w => w.User.GetTriggerProgress(w.Jump).Select(Progress).ToList(),
            "return w.user.get_trigger_progress(w.jump)", Held);
        yield return Case.Same("InputUser.get_trigger_progress", "get_trigger_progress by name", w => w.User.GetTriggerProgress(w.Jump).Select(Progress).ToList(),
            "return w.user.get_trigger_progress(\"jump\")", Held);
        yield return Case.Same("InputUser.get_trigger_progress", "get_trigger_progress of an unknown name", w => w.User.GetTriggerProgress(null).Select(Progress).ToList(),
            "return w.user.get_trigger_progress(\"no_such\")", Held);
        yield return Case.Same("InputUser.get_trigger_progress", "get_trigger_progress on a closed user", w => w.User.GetTriggerProgress(w.Jump).Select(Progress).ToList(),
            "return w.user.get_trigger_progress(w.jump)", w => { Held(w); w.User.Close(); });

        yield return Case.Same("InputUser.capture_tick", "capture_tick after a press", w =>
        {
            var c = w.User.CaptureTick();
            return new object[] { c.Tick, c.InputTime, c.Delta, c.GetState(w.Jump).PressCount };
        }, "var c = w.user.capture_tick()\nreturn [c.get_tick(), c.get_input_time(), c.get_delta(), c.get_state(w.jump)[\"press_count\"]]", Down);
        yield return Case.Same("InputUser.capture_tick", "capture_tick on a closed user", w =>
        {
            var c = w.User.CaptureTick();
            return new object[] { c.Tick, c.Actions.Count };
        }, "var c = w.user.capture_tick()\nreturn [c.get_tick(), c.get_actions().size()]", ClosedAfterDown);
    }

    // ------------------------------------------------------------------
    //  Identity, routes, devices, feed, close, loop views, feature objects
    // ------------------------------------------------------------------

    // A change C# answers with nothing: GDScript answers true when it was made (docs/gdscript.md: "a change reports an
    // error and returns false"), so the C# side of a success is true.
    private static object UserDone(Action change)
    {
        change();
        return true;
    }

    private static void PadRoute(ParityWorld w) => w.Add("pad_route", InputRoute.ForDevices(w.Pad)).Add("empty_route", new InputRoute());

    [CaseSet]
    private static IEnumerable<BehaviorCase> UserIdentity()
    {
        static void Closed(ParityWorld w) => w.User.Close();
        static InputRoute R(ParityWorld w, string name) => (InputRoute)w.Objects[name];

        yield return Case.Same("InputUser.is_open", "is_open of an open user", w => w.User.IsOpen, "return w.user.is_open()");
        yield return Case.Same("InputUser.is_open", "is_open of a closed user", w => w.User.IsOpen, "return w.user.is_open()", Closed);
        yield return Case.Same("InputUser.is_open", "is_open of a user made by new()", w => new InputUser().IsOpen, "return InputUser.new().is_open()");
        yield return Case.Same("InputUser.get_id", "get_id of an open user", w => w.User.Id.ToString(), "return w.user.get_id()");
        yield return Case.Same("InputUser.get_id", "get_id of a closed user", w => w.User.Id.ToString(), "return w.user.get_id()", Closed);
        yield return Case.Same("InputUser.get_id", "get_id of a user made by new()", w => new InputUser().Id.ToString(), "return InputUser.new().get_id()");
        yield return Case.Same("InputUser.get_name", "get_name", w => w.User.Name, "return w.user.get_name()");
        yield return Case.Same("InputUser.get_name", "get_name of a closed user", w => w.User.Name, "return w.user.get_name()", Closed);
        yield return Case.Same("InputUser.set_name", "set_name", w => Case.Do(() => w.User.Name = "hero"), "return w.user.set_name(\"hero\")", observe: w => w.User.Name);
        yield return Case.Same("InputUser.set_name", "set_name to empty", w => Case.Do(() => w.User.Name = ""), "return w.user.set_name(\"\")", observe: w => w.User.Name);
        yield return Case.Same("InputUser.set_name", "set_name on a closed user (allowed)", w => Case.Do(() => w.User.Name = "gone"), "return w.user.set_name(\"gone\")", Closed,
            observe: w => w.User.Name);
        yield return Case.Same("InputUser.get_host", "get_host", w => w.User.Host, "return w.user.get_host()");
        yield return Case.Same("InputUser.get_host", "get_host of a closed user", w => w.User.Host, "return w.user.get_host()", Closed);

        yield return Case.Same("InputUser.get_route", "get_route of a manual user", w => w.User.Route, "return w.user.get_route()");
        yield return Case.Same("InputUser.get_route", "get_route after a route change", w => w.User.Route, "return w.user.get_route()",
            w => { PadRoute(w); w.User.SetRoute(R(w, "pad_route")); });
        yield return Case.Same("InputUser.get_route", "get_route of a closed user", w => w.User.Route, "return w.user.get_route()", w => { PadRoute(w); w.User.SetRoute(R(w, "pad_route")); w.User.Close(); });
        yield return Case.Same("InputUser.set_route", "set_route to a pad", w => UserDone(() => w.User.SetRoute(R(w, "pad_route"))), "return w.user.set_route(w.pad_route)", PadRoute,
            observe: w => new object[] { w.User.Route, w.User.HasDevices });
        yield return Case.Same("InputUser.set_route", "set_route to a pad another user claims", w => UserDone(() => w.User.SetRoute(R(w, "pad_route"))), "return w.user.set_route(w.pad_route)",
            w => { PadRoute(w); w.Other.SetRoute(InputRoute.ForDevices(w.Pad)); }, observe: w => w.User.Route);
        yield return Case.Same("InputUser.set_route", "set_route to an empty route", w => UserDone(() => w.User.SetRoute(R(w, "empty_route"))), "return w.user.set_route(w.empty_route)", PadRoute,
            observe: w => w.User.Route);
        yield return Case.Same("InputUser.set_route", "set_route to null", w => UserDone(() => w.User.SetRoute(null)), "return w.user.set_route(null)", observe: w => w.User.Route);
        yield return Case.Same("InputUser.set_route", "set_route on a closed user", w => UserDone(() => w.User.SetRoute(R(w, "pad_route"))), "return w.user.set_route(w.pad_route)",
            w => { PadRoute(w); w.User.Close(); }, observe: w => w.User.Route);
        yield return Case.Same("InputUser.try_set_route", "try_set_route to a pad", w => { w.User.TrySetRoute(R(w, "pad_route"), out var c); return c; },
            "return w.user.try_set_route(w.pad_route)", PadRoute, observe: w => w.User.Route);
        yield return Case.Same("InputUser.try_set_route", "try_set_route to a pad another user claims", w => { w.User.TrySetRoute(R(w, "pad_route"), out var c); return c; },
            "return w.user.try_set_route(w.pad_route)", w => { PadRoute(w); w.Other.SetRoute(InputRoute.ForDevices(w.Pad)); }, observe: w => w.User.Route);
        yield return Case.Same("InputUser.try_set_route", "try_set_route to an empty route", w => { w.User.TrySetRoute(R(w, "empty_route"), out var c); return c; },
            "return w.user.try_set_route(w.empty_route)", PadRoute);
        yield return Case.Same("InputUser.try_set_route", "try_set_route on a closed user", w => { w.User.TrySetRoute(R(w, "pad_route"), out var c); return c; },
            "return w.user.try_set_route(w.pad_route)", w => { PadRoute(w); w.User.Close(); });

        static void OnPad(ParityWorld w) => w.User.SetRoute(InputRoute.ForDevices(w.Pad));
        yield return Case.Same("InputUser.has_devices", "has_devices of a manual user", w => w.User.HasDevices, "return w.user.has_devices()");
        yield return Case.Same("InputUser.has_devices", "has_devices of a pad user", w => w.User.HasDevices, "return w.user.has_devices()", OnPad);
        yield return Case.Same("InputUser.has_devices", "has_devices of a closed pad user", w => w.User.HasDevices, "return w.user.has_devices()", w => { OnPad(w); w.User.Close(); });
        yield return Case.Same("InputUser.get_owned_devices", "get_owned_devices of a pad user", w => w.User.GetOwnedDevices(), "return w.user.get_owned_devices()", OnPad);
        yield return Case.Same("InputUser.get_owned_devices", "get_owned_devices of a shared pad", w => w.User.GetOwnedDevices(), "return w.user.get_owned_devices()",
            w => w.User.SetRoute(InputRoute.ForDevices(w.Pad).Shared()));
        yield return Case.Same("InputUser.get_owned_devices", "get_owned_devices of a closed user", w => w.User.GetOwnedDevices(), "return w.user.get_owned_devices()", w => { OnPad(w); w.User.Close(); });
        yield return Case.Same("InputUser.get_usable_devices", "get_usable_devices of a pad user", w => w.User.GetUsableDevices(), "return w.user.get_usable_devices()", OnPad);
        yield return Case.Same("InputUser.get_usable_devices", "get_usable_devices of a closed user", w => w.User.GetUsableDevices(), "return w.user.get_usable_devices()", w => { OnPad(w); w.User.Close(); });

        yield return Case.Same("InputUser.close", "close", w => Case.Do(w.User.Close), "return w.user.close()", Down,
            observe: w => new object[] { w.User.IsOpen, w.User.Host, w.User.Contexts.Count });
        yield return Case.Same("InputUser.close", "close twice", w => Case.Do(w.User.Close), "return w.user.close()", Closed, observe: w => w.User.IsOpen);
        yield return Case.Same("InputUser.close", "close of a user made by new()", w => Case.Do(new InputUser().Close), "InputUser.new().close()\nreturn null");

        // feed: C#'s answer, whether a running rebinding capture took the event.
        yield return Case.Same("InputUser.feed", "feed a press", w => w.User.Feed(Rig.KeyEvent(Key.Space, true)), GdDown.Replace("w.user.feed(e)\nw.host.tick(1.0 / 60)", "return w.user.feed(e)"),
            observe: w => { w.Tick(); return w.User.WasPressed(w.Jump); });
        yield return Case.Same("InputUser.feed", "feed null", w => w.User.Feed(null), "return w.user.feed(null)");
        yield return Case.Same("InputUser.feed", "feed on a closed user", w => w.User.Feed(Rig.KeyEvent(Key.Space, true)), GdDown.Replace("w.user.feed(e)\nw.host.tick(1.0 / 60)", "return w.user.feed(e)"),
            Closed);
        yield return Case.Same("InputUser.feed", "feed during a rebinding capture", w => w.User.Feed(Rig.KeyEvent(Key.J, true)),
            "var e := InputEventKey.new()\ne.physical_keycode = KEY_J\ne.pressed = true\nreturn w.user.feed(e)",
            w =>
            {
                w.Game.Bindings[0].RebindId = "jump_key";
                w.User.RefreshBindings();
                Assert.NotNull(w.User.Rebinding.BeginCapture("jump_key"));
            }, observe: w => w.User.Rebinding.IsCapturing);
        yield return Case.Same("InputUser.feed_at_stage", "feed_at_stage early", w => w.User.Feed(Rig.KeyEvent(Key.Space, true), IntakeStage.Early),
            GdDown.Replace("w.user.feed(e)\nw.host.tick(1.0 / 60)", "return w.user.feed_at_stage(e, 1)"), observe: w => { w.Tick(); return w.User.WasPressed(w.Jump); });
        yield return Case.Same("InputUser.feed_at_stage", "feed_at_stage unhandled", w => w.User.Feed(Rig.KeyEvent(Key.Space, true), IntakeStage.Unhandled),
            GdDown.Replace("w.user.feed(e)\nw.host.tick(1.0 / 60)", "return w.user.feed_at_stage(e, 2)"), observe: w => { w.Tick(); return w.User.WasPressed(w.Jump); });
        yield return Case.Same("InputUser.feed_at_stage", "feed_at_stage of an unknown stage", w => w.User.Feed(Rig.KeyEvent(Key.Space, true), (IntakeStage)7),
            GdDown.Replace("w.user.feed(e)\nw.host.tick(1.0 / 60)", "return w.user.feed_at_stage(e, 7)"), observe: w => { w.Tick(); return w.User.WasPressed(w.Jump); });
        yield return Case.Same("InputUser.feed_at_stage", "feed_at_stage on a closed user", w => w.User.Feed(Rig.KeyEvent(Key.Space, true), IntakeStage.Early),
            GdDown.Replace("w.user.feed(e)\nw.host.tick(1.0 / 60)", "return w.user.feed_at_stage(e, 1)"), Closed);

        static void Published(ParityWorld w) { Down(w); w.Host.PublishFrames(InputLoop.Process); w.Host.PublishFrames(InputLoop.Physics); }
        yield return Case.Same("InputUser.process", "process reads its publication", w => new object[] { w.User.Process, w.User.Process.WasPressed(w.Jump), w.User.Process.Loop },
            "return [w.user.process, w.user.process.was_pressed(w.jump), w.user.process.get_loop()]", Published);
        yield return Case.Same("InputUser.physics", "physics reads its publication", w => new object[] { w.User.Physics, w.User.Physics.WasPressed(w.Jump), w.User.Physics.Loop },
            "return [w.user.physics, w.user.physics.was_pressed(w.jump), w.user.physics.get_loop()]", Published);
        yield return Case.Same("InputUser.process", "process of a closed user", w => new object[] { w.User.Process, w.User.Process.WasPressed(w.Jump) },
            "return [w.user.process, w.user.process.was_pressed(w.jump)]", w => { Published(w); w.User.Close(); });
        yield return Case.Same("InputUser.physics", "physics of a closed user", w => new object[] { w.User.Physics, w.User.Physics.IsTriggered(w.Jump) },
            "return [w.user.physics, w.user.physics.is_triggered(w.jump)]", w => { Published(w); w.User.Close(); });
        yield return Case.Same("InputUser.process", "process of a user made by new()", w => new InputUser().Process, "return InputUser.new().process");
        yield return Case.Same("InputUser.physics", "physics of a user made by new()", w => new InputUser().Physics, "return InputUser.new().physics");

        var features = new (string Gd, Func<InputUser, GodotObject> Cs)[]
        {
            ("layouts", u => u.Layouts), ("prompts", u => u.Prompts), ("control_schemes", u => u.ControlSchemes), ("settings", u => u.Settings),
            ("view", u => u.View), ("sensors", u => u.Sensors), ("rebinding", u => u.Rebinding), ("profiles", u => u.Profiles),
            ("ownership", u => u.Ownership), ("haptics", u => u.Haptics), ("recording", u => u.Recording), ("diagnostics", u => u.Diagnostics),
        };
        foreach (var (gd, cs) in features)
        {
            yield return Case.Same("InputUser." + gd, $"{gd}: the same object, of its user",
                w => new object[] { cs(w.User), ReferenceEquals(cs(w.User), cs(w.User)), cs(w.User).Call("get_user"), ReferenceEquals(cs(w.User), cs(w.Other)) },
                $"return [w.user.{gd}, w.user.{gd} == w.user.{gd}, w.user.{gd}.get_user(), w.user.{gd} == w.other.{gd}]");
            yield return Case.Same("InputUser." + gd, $"{gd} of a closed user", w => new object[] { cs(w.User), cs(w.User).Call("get_user") },
                $"return [w.user.{gd}, w.user.{gd}.get_user()]", Closed);
            yield return Case.Same("InputUser." + gd, $"{gd} of a user made by new()", w => cs(new InputUser()), $"return InputUser.new().{gd}");
        }
    }

    // ------------------------------------------------------------------
    //  Configuration, lookups, contexts, scopes
    // ------------------------------------------------------------------

    private static EnhancedInputConfig Config(ParityWorld w)
    {
        var config = new EnhancedInputConfig { ResourceName = "cfg" };
        config.Actions.Add(w.Jump);
        config.Actions.Add(w.Fire);
        config.Contexts.Add(w.Game);
        config.Contexts.Add(w.Menu);
        config.StartupContexts.Add(w.Menu);
        w.Add("config", config);
        return config;
    }

    private static object UserHold(ContextHandle h) => h == null ? null : new object[] { h, h.IsActive, h.Conflict, h.Context };

    private const string GdHold = "var hold = func(h): return null if h == null else [h, h.is_active(), h.get_conflict(), h.get_context()]\n";

    [CaseSet]
    private static IEnumerable<BehaviorCase> UserContexts()
    {
        static void Closed(ParityWorld w) => w.User.Close();
        static EnhancedInputConfig Cfg(ParityWorld w) => (EnhancedInputConfig)w.Objects["config"];
        static void Configured(ParityWorld w) => w.User.LoadConfiguration(Config(w));
        static object Contexts(ParityWorld w) => w.User.Contexts.Select(c => new object[] { c, w.User.GetContextPriority(c) }).ToList();

        // load_configuration / get_configuration
        yield return Case.Same("InputUser.load_configuration", "load_configuration with its startup contexts", w => UserDone(() => w.User.LoadConfiguration(Cfg(w), true)),
            "return w.user.load_configuration(w.config, true)", w => Config(w), observe: Contexts);
        yield return Case.Same("InputUser.load_configuration", "load_configuration without its startup contexts", w => UserDone(() => w.User.LoadConfiguration(Cfg(w), false)),
            "return w.user.load_configuration(w.config, false)", w => Config(w), observe: Contexts);
        yield return Case.Same("InputUser.load_configuration", "load_configuration of null", w => UserDone(() => w.User.LoadConfiguration(null, true)),
            "return w.user.load_configuration(null, true)", Configured, observe: Contexts);
        yield return Case.Same("InputUser.load_configuration", "load_configuration on a closed user", w => UserDone(() => w.User.LoadConfiguration(Cfg(w), true)),
            "return w.user.load_configuration(w.config, true)", w => { Config(w); w.User.Close(); }, observe: w => w.User.Configuration);
        yield return Case.Same("InputUser.get_configuration", "get_configuration of none", w => w.User.Configuration, "return w.user.get_configuration()");
        yield return Case.Same("InputUser.get_configuration", "get_configuration", w => w.User.Configuration, "return w.user.get_configuration()", Configured);
        yield return Case.Same("InputUser.get_configuration", "get_configuration of a closed user (kept)", w => w.User.Configuration, "return w.user.get_configuration()",
            w => { Configured(w); w.User.Close(); });

        // find_action / find_context
        static void Twins(ParityWorld w)
        {
            w.User.PushContext(Make.Context("game", Make.Bind(Make.Action("jump"), Key.J)));
            w.Tick();
        }
        yield return Case.Same("InputUser.find_action", "find_action by name", w => w.User.FindAction("jump"), "return w.user.find_action(\"jump\")");
        yield return Case.Same("InputUser.find_action", "find_action by id", w => w.User.FindAction("act.jump"), "return w.user.find_action(\"act.jump\")", w => w.Jump.Id = "act.jump");
        yield return Case.Same("InputUser.find_action", "find_action of an unknown name", w => w.User.FindAction("no_such"), "return w.user.find_action(\"no_such\")");
        yield return Case.Same("InputUser.find_action", "find_action of an empty name", w => w.User.FindAction(""), "return w.user.find_action(\"\")");
        yield return Case.Same("InputUser.find_action", "find_action of a name two actions have", w => w.User.FindAction("jump"), "return w.user.find_action(\"jump\")", Twins);
        yield return Case.Same("InputUser.find_action", "find_action on a closed user (its configuration)", w => w.User.FindAction("fire"), "return w.user.find_action(\"fire\")",
            w => { Configured(w); w.User.Close(); });
        yield return Case.Same("InputUser.find_context", "find_context by name", w => w.User.FindContext("game"), "return w.user.find_context(\"game\")");
        yield return Case.Same("InputUser.find_context", "find_context of the configuration", w => w.User.FindContext("menu"), "return w.user.find_context(\"menu\")",
            w => w.User.LoadConfiguration(Config(w), false));
        yield return Case.Same("InputUser.find_context", "find_context of an unknown name", w => w.User.FindContext("no_such"), "return w.user.find_context(\"no_such\")");
        yield return Case.Same("InputUser.find_context", "find_context of a name two contexts have", w => w.User.FindContext("game"), "return w.user.find_context(\"game\")", Twins);
        yield return Case.Same("InputUser.find_context", "find_context on a closed user", w => w.User.FindContext("menu"), "return w.user.find_context(\"menu\")",
            w => { Configured(w); w.User.Close(); });

        // push_context / push_context_at
        yield return Case.Same("InputUser.push_context", "push_context by resource", w => UserHold(w.User.PushContext(w.Menu)), GdHold + "return hold.call(w.user.push_context(w.menu))",
            observe: Contexts);
        yield return Case.Same("InputUser.push_context", "push_context of an active context, by name", w => UserHold(w.User.PushContext("game")),
            GdHold + "return hold.call(w.user.push_context(\"game\"))", observe: Contexts);
        yield return Case.Same("InputUser.push_context", "push_context by id, from the configuration", w => UserHold(w.User.PushContext("ctx.menu")),
            GdHold + "return hold.call(w.user.push_context(\"ctx.menu\"))", w => { w.Menu.Id = "ctx.menu"; w.User.LoadConfiguration(Config(w), false); }, observe: Contexts);
        yield return Case.Same("InputUser.push_context", "push_context of an unknown name", w => UserHold(w.User.PushContext("menu")),
            GdHold + "return hold.call(w.user.push_context(\"menu\"))", observe: Contexts);
        yield return Case.Same("InputUser.push_context", "push_context of an action, not a context", w => UserHold(w.User.PushContext(w.Jump as GodotObject as EnhancedInputMappingContext)),
            GdHold + "return hold.call(w.user.push_context(w.jump))", observe: Contexts);
        yield return Case.Same("InputUser.push_context", "push_context of null", w => UserHold(w.User.PushContext((EnhancedInputMappingContext)null)),
            GdHold + "return hold.call(w.user.push_context(null))", observe: Contexts);
        yield return Case.Same("InputUser.push_context", "push_context on a closed user", w => UserHold(w.User.PushContext(w.Menu)), GdHold + "return hold.call(w.user.push_context(w.menu))",
            Closed, observe: Contexts);
        yield return Case.Same("InputUser.push_context_at", "push_context_at a priority with options",
            w => UserHold(w.User.PushContext(w.Menu, 5, new ContextOptions { IgnoreHeldSourcesUntilReleased = true })),
            GdHold + "return hold.call(w.user.push_context_at(w.menu, 5, {\"ignore_held_sources_until_released\": true}))", observe: Contexts);
        yield return Case.Same("InputUser.push_context_at", "push_context_at its default (null, null)", w => UserHold(w.User.PushContext(w.Menu, null, null)),
            GdHold + "return hold.call(w.user.push_context_at(\"menu\", null, null))", w => w.User.LoadConfiguration(Config(w), false), observe: Contexts);
        yield return Case.Same("InputUser.push_context_at", "push_context_at a priority as a whole float", w => UserHold(w.User.PushContext(w.Menu, 3)),
            GdHold + "return hold.call(w.user.push_context_at(w.menu, 3.0, null))", observe: Contexts);
        yield return Case.Same("InputUser.push_context_at", "push_context_at joins an activation: a priority conflict", w => UserHold(w.User.PushContext(w.Game, 7)),
            GdHold + "return hold.call(w.user.push_context_at(w.game, 7, null))", observe: Contexts);
        yield return Case.Same("InputUser.push_context_at", "push_context_at joins an activation: an options conflict", w => UserHold(w.User.PushContext(w.Game, null, new ContextOptions())),
            GdHold + "return hold.call(w.user.push_context_at(w.game, null, {}))", w => { w.User.ForceRemoveContext(w.Game); w.User.PushContext(w.Game, null, new ContextOptions { IgnoreHeldSourcesUntilReleased = true }); },
            observe: Contexts);
        yield return Case.Same("InputUser.push_context_at", "push_context_at a fractional priority", w => throw new ArgumentException("a priority is a whole number"),
            GdHold + "return hold.call(w.user.push_context_at(w.menu, 1.5, null))", observe: Contexts);
        yield return Case.Same("InputUser.push_context_at", "push_context_at a text priority", w => throw new ArgumentException("a priority is a whole number"),
            GdHold + "return hold.call(w.user.push_context_at(w.menu, \"5\", null))", observe: Contexts);
        yield return Case.Same("InputUser.push_context_at", "push_context_at an unknown option", w => throw new ArgumentException("unknown option"),
            GdHold + "return hold.call(w.user.push_context_at(w.menu, null, {\"no_such\": true}))", observe: Contexts);
        yield return Case.Same("InputUser.push_context_at", "push_context_at an option that is no bool", w => throw new ArgumentException("not a bool"),
            GdHold + "return hold.call(w.user.push_context_at(w.menu, null, {\"ignore_held_sources_until_released\": 1}))", observe: Contexts);
        yield return Case.Same("InputUser.push_context_at", "push_context_at options that are no Dictionary", w => throw new ArgumentException("not a Dictionary"),
            GdHold + "return hold.call(w.user.push_context_at(w.menu, null, [true]))", observe: Contexts);
        yield return Case.Same("InputUser.push_context_at", "push_context_at on a closed user", w => UserHold(w.User.PushContext(w.Menu, 5)),
            GdHold + "return hold.call(w.user.push_context_at(w.menu, 5, null))", Closed, observe: Contexts);

        // switch_context / switch_context_at
        static void Held(ParityWorld w)
        {
            w.Add("pause", Make.Context("pause", Make.Bind(w.Fire, Key.P)));
            w.Add("hold", w.User.PushContext(w.Menu));
            w.Add("theirs", w.Other.PushContext(w.Menu));
        }
        static ContextHandle H(ParityWorld w, string name) => (ContextHandle)w.Objects[name];
        static EnhancedInputMappingContext Pause(ParityWorld w) => (EnhancedInputMappingContext)w.Objects["pause"];
        yield return Case.Same("InputUser.switch_context", "switch_context from a hold", w => new[] { UserHold(w.User.SwitchContext(H(w, "hold"), Pause(w))), H(w, "hold").IsActive },
            GdHold + "return [hold.call(w.user.switch_context(w.hold, w.pause)), w.hold.is_active()]", Held, observe: Contexts);
        yield return Case.Same("InputUser.switch_context", "switch_context to a context by name", w => UserHold(w.User.SwitchContext(H(w, "hold"), w.User.FindContext("game"))),
            GdHold + "return hold.call(w.user.switch_context(w.hold, \"game\"))", Held, observe: Contexts);
        yield return Case.Same("InputUser.switch_context", "switch_context from a released hold", w => UserHold(w.User.SwitchContext(H(w, "hold"), Pause(w))),
            GdHold + "return hold.call(w.user.switch_context(w.hold, w.pause))", w => { Held(w); H(w, "hold").Release(); }, observe: Contexts);
        yield return Case.Same("InputUser.switch_context", "switch_context from another user's hold", w => UserHold(w.User.SwitchContext(H(w, "theirs"), Pause(w))),
            GdHold + "return hold.call(w.user.switch_context(w.theirs, w.pause))", Held, observe: Contexts);
        yield return Case.Same("InputUser.switch_context", "switch_context from null", w => UserHold(w.User.SwitchContext(null, Pause(w))),
            GdHold + "return hold.call(w.user.switch_context(null, w.pause))", Held, observe: Contexts);
        yield return Case.Same("InputUser.switch_context", "switch_context to an unknown name", w => UserHold(w.User.SwitchContext(H(w, "hold"), w.User.FindContext("no_such"))),
            GdHold + "return hold.call(w.user.switch_context(w.hold, \"no_such\"))", Held, observe: w => new[] { Contexts(w), H(w, "hold").IsActive });
        yield return Case.Same("InputUser.switch_context", "switch_context on a closed user", w => UserHold(w.User.SwitchContext(H(w, "hold"), Pause(w))),
            GdHold + "return hold.call(w.user.switch_context(w.hold, w.pause))", w => { Held(w); w.User.Close(); });
        yield return Case.Same("InputUser.switch_context_at", "switch_context_at a priority with options",
            w => UserHold(w.User.SwitchContext(H(w, "hold"), Pause(w), 9, new ContextOptions { IgnoreHeldSourcesUntilReleased = true })),
            GdHold + "return hold.call(w.user.switch_context_at(w.hold, w.pause, 9, {\"ignore_held_sources_until_released\": true}))", Held, observe: Contexts);
        yield return Case.Same("InputUser.switch_context_at", "switch_context_at a fractional priority", w => throw new ArgumentException("a priority is a whole number"),
            GdHold + "return hold.call(w.user.switch_context_at(w.hold, w.pause, 0.5, null))", Held, observe: w => new[] { Contexts(w), H(w, "hold").IsActive });
        yield return Case.Same("InputUser.switch_context_at", "switch_context_at on a closed user", w => UserHold(w.User.SwitchContext(H(w, "hold"), Pause(w), 1)),
            GdHold + "return hold.call(w.user.switch_context_at(w.hold, w.pause, 1, null))", w => { Held(w); w.User.Close(); });

        // force_switch_context / force_switch_context_at / force_remove_context / clear_all_contexts
        yield return Case.Same("InputUser.force_switch_context", "force_switch_context", w => new[] { UserHold(w.User.ForceSwitchContext(w.Menu, Pause(w))), H(w, "hold").IsActive },
            GdHold + "return [hold.call(w.user.force_switch_context(w.menu, w.pause)), w.hold.is_active()]", Held, observe: Contexts);
        yield return Case.Same("InputUser.force_switch_context", "force_switch_context by names", w => UserHold(w.User.ForceSwitchContext(w.User.FindContext("menu"), w.User.FindContext("game"))),
            GdHold + "return hold.call(w.user.force_switch_context(\"menu\", \"game\"))", Held, observe: Contexts);
        yield return Case.Same("InputUser.force_switch_context", "force_switch_context restarts a context", w => new[] { UserHold(w.User.ForceSwitchContext(w.Menu, w.Menu)), H(w, "hold").IsActive },
            GdHold + "return [hold.call(w.user.force_switch_context(w.menu, w.menu)), w.hold.is_active()]", Held, observe: Contexts);
        yield return Case.Same("InputUser.force_switch_context", "force_switch_context from an unknown name", w => UserHold(w.User.ForceSwitchContext(w.User.FindContext("no_such"), Pause(w))),
            GdHold + "return hold.call(w.user.force_switch_context(\"no_such\", w.pause))", Held, observe: Contexts);
        yield return Case.Same("InputUser.force_switch_context", "force_switch_context on a closed user", w => UserHold(w.User.ForceSwitchContext(w.Menu, Pause(w))),
            GdHold + "return hold.call(w.user.force_switch_context(w.menu, w.pause))", w => { Held(w); w.User.Close(); });
        yield return Case.Same("InputUser.force_switch_context_at", "force_switch_context_at a priority", w => UserHold(w.User.ForceSwitchContext(w.Menu, Pause(w), -2, new ContextOptions())),
            GdHold + "return hold.call(w.user.force_switch_context_at(w.menu, w.pause, -2, {}))", Held, observe: Contexts);
        yield return Case.Same("InputUser.force_switch_context_at", "force_switch_context_at an unknown option", w => throw new ArgumentException("unknown option"),
            GdHold + "return hold.call(w.user.force_switch_context_at(w.menu, w.pause, null, {\"x\": true}))", Held, observe: Contexts);
        yield return Case.Same("InputUser.force_switch_context_at", "force_switch_context_at on a closed user", w => UserHold(w.User.ForceSwitchContext(w.Menu, Pause(w), 1)),
            GdHold + "return hold.call(w.user.force_switch_context_at(w.menu, w.pause, 1, null))", w => { Held(w); w.User.Close(); });
        yield return Case.Same("InputUser.force_remove_context", "force_remove_context of an active context", w => new object[] { w.User.ForceRemoveContext(w.Menu), H(w, "hold").IsActive },
            "return [w.user.force_remove_context(w.menu), w.hold.is_active()]", Held, observe: Contexts);
        yield return Case.Same("InputUser.force_remove_context", "force_remove_context of an inactive context", w => w.User.ForceRemoveContext(w.Menu),
            "return w.user.force_remove_context(w.menu)", observe: Contexts);
        yield return Case.Same("InputUser.force_remove_context", "force_remove_context by name", w => w.User.ForceRemoveContext(w.User.FindContext("game")),
            "return w.user.force_remove_context(\"game\")", observe: Contexts);
        yield return Case.Same("InputUser.force_remove_context", "force_remove_context of an unknown name", w => w.User.ForceRemoveContext(w.User.FindContext("no_such")),
            "return w.user.force_remove_context(\"no_such\")", observe: Contexts);
        yield return Case.Same("InputUser.force_remove_context", "force_remove_context of a number", w => w.User.ForceRemoveContext(w.User.FindContext("3")),
            "return w.user.force_remove_context(3)", observe: Contexts);
        yield return Case.Same("InputUser.force_remove_context", "force_remove_context on a closed user", w => w.User.ForceRemoveContext(w.Game),
            "return w.user.force_remove_context(w.game)", Closed);
        yield return Case.Same("InputUser.clear_all_contexts", "clear_all_contexts", w => UserDone(w.User.ClearAllContexts), "return w.user.clear_all_contexts()", Held, observe: Contexts);
        yield return Case.Same("InputUser.clear_all_contexts", "clear_all_contexts of none", w => UserDone(w.User.ClearAllContexts), "return w.user.clear_all_contexts()",
            w => w.User.ClearAllContexts(), observe: Contexts);
        yield return Case.Same("InputUser.clear_all_contexts", "clear_all_contexts on a closed user", w => UserDone(w.User.ClearAllContexts), "return w.user.clear_all_contexts()", Closed);

        // set_context_priority / get_context_priority / get_contexts
        yield return Case.Same("InputUser.set_context_priority", "set_context_priority of an active context", w => w.User.SetContextPriority(w.Game, 4),
            "return w.user.set_context_priority(w.game, 4)", observe: Contexts);
        yield return Case.Same("InputUser.set_context_priority", "set_context_priority to the same priority", w => w.User.SetContextPriority(w.Game, 0),
            "return w.user.set_context_priority(\"game\", 0)", observe: Contexts);
        yield return Case.Same("InputUser.set_context_priority", "set_context_priority of an inactive context", w => w.User.SetContextPriority(w.Menu, 4),
            "return w.user.set_context_priority(w.menu, 4)", observe: Contexts);
        yield return Case.Same("InputUser.set_context_priority", "set_context_priority to null", w => throw new ArgumentException("the priority is an int"),
            "return w.user.set_context_priority(w.game, null)", observe: Contexts);
        yield return Case.Same("InputUser.set_context_priority", "set_context_priority of an unknown name", w => w.User.SetContextPriority(w.User.FindContext("no_such"), 4),
            "return w.user.set_context_priority(\"no_such\", 4)", observe: Contexts);
        yield return Case.Same("InputUser.set_context_priority", "set_context_priority on a closed user", w => w.User.SetContextPriority(w.Game, 4),
            "return w.user.set_context_priority(w.game, 4)", Closed);
        yield return Case.Same("InputUser.get_context_priority", "get_context_priority of an active context", w => w.User.GetContextPriority(w.Menu),
            "return w.user.get_context_priority(w.menu)", w => w.User.PushContext(w.Menu, 6));
        yield return Case.Same("InputUser.get_context_priority", "get_context_priority of an inactive context", w => w.User.GetContextPriority(w.Menu),
            "return w.user.get_context_priority(w.menu)");
        yield return Case.Same("InputUser.get_context_priority", "get_context_priority by name", w => w.User.GetContextPriority(w.Game),
            "return w.user.get_context_priority(\"game\")", w => w.User.SetContextPriority(w.Game, -3));
        yield return Case.Same("InputUser.get_context_priority", "get_context_priority of an unknown name", w => w.User.GetContextPriority(w.User.FindContext("no_such")),
            "return w.user.get_context_priority(\"no_such\")");
        yield return Case.Same("InputUser.get_context_priority", "get_context_priority on a closed user", w => w.User.GetContextPriority(w.Game),
            "return w.user.get_context_priority(w.game)", Closed);
        yield return Case.Same("InputUser.get_contexts", "get_contexts, highest priority first", w => w.User.Contexts, "return w.user.get_contexts()",
            w => { w.User.PushContext(w.Menu, 5); w.User.PushContext(Make.Context("low"), -1); });
        yield return Case.Same("InputUser.get_contexts", "get_contexts of a closed user", w => w.User.Contexts, "return w.user.get_contexts()", Closed);

        // create_scope / refresh_bindings
        yield return Case.Same("InputUser.create_scope", "create_scope", w => { var s = w.User.CreateScope(null); return new object[] { s, s.IsActive, s.User }; },
            "var s = w.user.create_scope(null)\nreturn [s, s.is_active(), s.get_user()]");
        yield return Case.Same("InputUser.create_scope", "create_scope of a node", w => { var s = w.User.CreateScope((Node)w.Objects["node"]); return new object[] { s, s.IsActive }; },
            "var s = w.user.create_scope(w.node)\nreturn [s, s.is_active()]", w => w.Add("node", w.Own(new Node())));
        yield return Case.Same("InputUser.create_scope", "create_scope on a closed user", w => w.User.CreateScope(null), "return w.user.create_scope(null)", Closed);
        yield return Case.Same("InputUser.refresh_bindings", "refresh_bindings after an edit in place", w => UserDone(w.User.RefreshBindings), "return w.user.refresh_bindings()",
            w => { w.Game.Bindings.Add(Make.Bind(w.Fire, Key.F)); },
            observe: w => { w.Press(w.User, Key.F, true); return w.User.IsTriggered(w.Fire); });
        yield return Case.Same("InputUser.refresh_bindings", "refresh_bindings on a closed user", w => UserDone(w.User.RefreshBindings), "return w.user.refresh_bindings()", Closed);
    }


    // ------------------------------------------------------------------
    //  Subscriptions, action switches, action signals
    // ------------------------------------------------------------------

    // What on()'s dictionary must hold: every field of the C# ActionEventArgs, enums as numbers, the time as Clock.
    private static Dictionary<string, object> EventData(ActionEventArgs e)
    {
        Mapped(typeof(ActionEventArgs), "Binding", "BindingAddress", "Source", "Device", "Timestamp", "EndReason", "User", "Action", "Event",
               "Value", "Phase", "ElapsedSeconds", "TriggeredSeconds");
        Mapped(typeof(BindingAddress), "Context", "BindingId", "IsValid");
        return new()
        {
            ["user"] = e.User, ["action"] = e.Action, ["event"] = e.Event, ["phase"] = e.Phase, ["value"] = Value(e.Value),
            ["elapsed_seconds"] = e.ElapsedSeconds, ["triggered_seconds"] = e.TriggeredSeconds, ["end_reason"] = e.EndReason,
            ["timestamp"] = Clock(e.Timestamp), ["binding"] = e.Binding, ["context"] = e.BindingAddress.Context,
            ["binding_id"] = e.BindingAddress.BindingId ?? "", ["source"] = Source(e.Source), ["device"] = e.Device,
        };
    }

    // GDScript's side of EventData's Clock: "log.append(ev.call(e))".
    private const string GdEvent = "var ev = func(e):\n\te[\"timestamp\"] = \"clock\" if e[\"timestamp\"] > 0.0 else e[\"timestamp\"]\n\treturn e\n";

    // A key going down or up and a tick, from GDScript: "key.call(KEY_SPACE, true)".
    private const string GdKey = "var key = func(code, down):\n\tvar e := InputEventKey.new()\n\te.physical_keycode = code\n\te.pressed = down\n\tw.user.feed(e)\n\tw.host.tick(1.0 / 60)\n";

    // A callback row must see its events: a row where neither side is called proves nothing.
    private static T Called<T>(T seen, int count)
    {
        Assert.True(count > 0, "the C# callback was never called: the row would compare nothing");
        return seen;
    }

    private static void HoldJump(ParityWorld w) => w.Jump.Triggers.Add(new HoldTrigger { HoldSeconds = 1f });

    private static void PressRelease(ParityWorld w)
    {
        w.Press(w.User, Key.Space, true);
        w.Press(w.User, Key.Space, false);
    }

    [CaseSet]
    private static IEnumerable<BehaviorCase> UserSubscriptions()
    {
        static void Closed(ParityWorld w) => w.User.Close();
        static ActionSubscription Sub(ParityWorld w, string name) => (ActionSubscription)w.Objects[name];

        // on: the event dictionary against every field of ActionEventArgs
        yield return Case.Same("InputUser.on", "on started and triggered, by names", w =>
        {
            var log = new List<object>();
            var s = w.User.On(w.Jump, ActionEvents.Started | ActionEvents.Triggered, e => log.Add(EventData(e)));
            w.Press(w.User, Key.Space, true);
            return Called(new object[] { log, s.IsActive, s.Events, s.Action, s.User }, log.Count);
        }, GdEvent + GdKey + "var log = []\nvar s = w.user.on(w.jump, [\"started\", \"triggered\"], func(e): log.append(ev.call(e)))\nkey.call(KEY_SPACE, true)\n"
           + "return [log, s.is_active(), s.get_events(), s.get_action(), s.get_user()]");
        yield return Case.Same("InputUser.on", "on completed and canceled, as flags, by the action's name", w =>
        {
            var log = new List<object>();
            var s = w.User.On(w.Jump, ActionEvents.Completed | ActionEvents.Canceled, e => log.Add(EventData(e)));
            PressRelease(w);
            return Called(new object[] { log, s.Events }, log.Count);
        }, GdEvent + GdKey + $"var log = []\nvar s = w.user.on(\"jump\", {(int)(ActionEvents.Completed | ActionEvents.Canceled)}, func(e): log.append(ev.call(e)))\n"
           + "key.call(KEY_SPACE, true)\nkey.call(KEY_SPACE, false)\nreturn [log, s.get_events()]");
        yield return Case.Same("InputUser.on", "on one event name, cut off with a reason", w =>
        {
            var log = new List<object>();
            w.User.On(w.Jump, ActionEvents.Canceled | ActionEvents.Completed, e => log.Add(EventData(e)));
            w.Press(w.User, Key.Space, true);
            w.User.ClearInput(InputEndReason.FocusLost);
            w.Tick();
            return Called(log, log.Count);
        }, GdEvent + GdKey + "var log = []\nw.user.on(w.jump, [\"canceled\", \"completed\"], func(e): log.append(ev.call(e)))\nkey.call(KEY_SPACE, true)\n"
           + "w.user.clear_input_with_reason(\"FocusLost\")\nw.host.tick(1.0 / 60)\nreturn log");
        yield return Case.Same("InputUser.on", "on no events (0)", w => w.User.On(w.Jump, ActionEvents.None, _ => { }),
            "return w.user.on(w.jump, 0, func(e): pass)");
        yield return Case.Same("InputUser.on", "on no events (an empty array)", w => w.User.On(w.Jump, ActionEvents.None, _ => { }),
            "return w.user.on(w.jump, [], func(e): pass)");
        yield return Case.Same("InputUser.on", "on flags that are no events", w => w.User.On(w.Jump, (ActionEvents)64, _ => { }),
            "return w.user.on(w.jump, 64, func(e): pass)");
        yield return Case.Same("InputUser.on", "on an unknown event name", w => throw new ArgumentException("C# takes ActionEvents flags: no event \"nonsense\""),
            "return w.user.on(w.jump, \"nonsense\", func(e): pass)");
        yield return Case.Same("InputUser.on", "on events given as a float", w => throw new ArgumentException("C# takes ActionEvents flags, not a float"),
            "return w.user.on(w.jump, 4.0, func(e): pass)");
        yield return Case.Same("InputUser.on", "on an unknown action", w => w.User.On(w.User.FindAction("no_such"), ActionEvents.All, _ => { }),
            "return w.user.on(\"no_such\", \"triggered\", func(e): pass)");
        yield return Case.Same("InputUser.on", "on with no callable", w => w.User.On(w.Jump, ActionEvents.Triggered, null),
            "return w.user.on(w.jump, \"triggered\", 5)");
        yield return Case.Same("InputUser.on", "on a closed user", w => w.User.On(w.Jump, ActionEvents.Triggered, _ => { }),
            "return w.user.on(w.jump, \"triggered\", func(e): pass)", Closed);

        // on_*: bare callbacks
        yield return Case.Same("InputUser.on_triggered", "on_triggered", w =>
        {
            int n = 0;
            var s = w.User.OnTriggered(w.Jump, () => n++);
            w.Press(w.User, Key.Space, true);
            w.Tick();
            return Called(new object[] { n, s.IsActive, s.Events }, n);
        }, GdKey + "var n = [0]\nvar s = w.user.on_triggered(w.jump, func(): n[0] += 1)\nkey.call(KEY_SPACE, true)\nw.host.tick(1.0 / 60)\nreturn [n[0], s.is_active(), s.get_events()]");
        yield return Case.Same("InputUser.on_started", "on_started, by name", w =>
        {
            int n = 0;
            var s = w.User.OnStarted(w.Jump, () => n++);
            PressRelease(w);
            w.Press(w.User, Key.Space, true);
            return Called(new object[] { n, s.Events }, n);
        }, GdKey + "var n = [0]\nvar s = w.user.on_started(\"jump\", func(): n[0] += 1)\nkey.call(KEY_SPACE, true)\nkey.call(KEY_SPACE, false)\nkey.call(KEY_SPACE, true)\nreturn [n[0], s.get_events()]");
        yield return Case.Same("InputUser.on_ongoing", "on_ongoing of a hold", w =>
        {
            int n = 0;
            var s = w.User.OnOngoing(w.Jump, () => n++);
            w.Press(w.User, Key.Space, true);
            w.Tick();
            return Called(new object[] { n, s.Events }, n);
        }, GdKey + "var n = [0]\nvar s = w.user.on_ongoing(w.jump, func(): n[0] += 1)\nkey.call(KEY_SPACE, true)\nw.host.tick(1.0 / 60)\nreturn [n[0], s.get_events()]", HoldJump);
        yield return Case.Same("InputUser.on_completed", "on_completed", w =>
        {
            int n = 0;
            var s = w.User.OnCompleted(w.Jump, () => n++);
            PressRelease(w);
            return Called(new object[] { n, s.Events }, n);
        }, GdKey + "var n = [0]\nvar s = w.user.on_completed(w.jump, func(): n[0] += 1)\nkey.call(KEY_SPACE, true)\nkey.call(KEY_SPACE, false)\nreturn [n[0], s.get_events()]");
        yield return Case.Same("InputUser.on_canceled", "on_canceled of a hold let go early", w =>
        {
            int n = 0;
            var s = w.User.OnCanceled(w.Jump, () => n++);
            PressRelease(w);
            return Called(new object[] { n, s.Events }, n);
        }, GdKey + "var n = [0]\nvar s = w.user.on_canceled(w.jump, func(): n[0] += 1)\nkey.call(KEY_SPACE, true)\nkey.call(KEY_SPACE, false)\nreturn [n[0], s.get_events()]", HoldJump);
        foreach (var (gd, cs) in new (string, Func<InputUser, EnhancedInputAction, Action, ActionSubscription>)[]
                 {
                     ("on_triggered", (u, a, c) => u.OnTriggered(a, c)), ("on_started", (u, a, c) => u.OnStarted(a, c)),
                     ("on_ongoing", (u, a, c) => u.OnOngoing(a, c)), ("on_completed", (u, a, c) => u.OnCompleted(a, c)),
                     ("on_canceled", (u, a, c) => u.OnCanceled(a, c)),
                 })
        {
            yield return Case.Same("InputUser." + gd, $"{gd} of an unknown action", w => cs(w.User, w.User.FindAction("no_such"), () => { }),
                $"return w.user.{gd}(\"no_such\", func(): pass)");
            yield return Case.Same("InputUser." + gd, $"{gd} of a wrong type", w => cs(w.User, w.User.FindAction("3"), () => { }),
                $"return w.user.{gd}(3, func(): pass)");
            yield return Case.Same("InputUser." + gd, $"{gd} with no callable", w => cs(w.User, w.Jump, null), $"return w.user.{gd}(w.jump, null)");
            yield return Case.Same("InputUser." + gd, $"{gd} on a closed user", w => cs(w.User, w.Jump, () => { }), $"return w.user.{gd}(w.jump, func(): pass)", Closed);
        }

        // force_unbind_all
        static void Subscribed(ParityWorld w)
        {
            w.Add("sub", w.User.OnTriggered(w.Jump, () => { }));
            w.Add("sub2", w.User.On(w.Jump, ActionEvents.All, _ => { }));
            w.Add("fire_sub", w.User.OnTriggered(w.Fire, () => { }));
            w.Add("theirs", w.Other.OnTriggered(w.Jump, () => { }));
        }
        static object Subs(ParityWorld w) => new[] { "sub", "sub2", "fire_sub", "theirs" }.Select(n => Sub(w, n).IsActive).ToList();
        yield return Case.Same("InputUser.force_unbind_all", "force_unbind_all", w => UserDone(() => w.User.ForceUnbindAll(w.Jump)),
            "return w.user.force_unbind_all(w.jump)", Subscribed, observe: Subs);
        yield return Case.Same("InputUser.force_unbind_all", "force_unbind_all by name", w => UserDone(() => w.User.ForceUnbindAll(w.Jump)),
            "return w.user.force_unbind_all(\"jump\")", Subscribed, observe: Subs);
        yield return Case.Same("InputUser.force_unbind_all", "force_unbind_all of an action nobody subscribed to", w => UserDone(() => w.User.ForceUnbindAll(w.Throttle)),
            "return w.user.force_unbind_all(w.throttle)", Subscribed, observe: Subs);
        yield return Case.Same("InputUser.force_unbind_all", "force_unbind_all of an unknown action", w => UserDone(() => w.User.ForceUnbindAll(w.User.FindAction("no_such"))),
            "return w.user.force_unbind_all(\"no_such\")", Subscribed, observe: Subs);
        yield return Case.Same("InputUser.force_unbind_all", "force_unbind_all of null", w => UserDone(() => w.User.ForceUnbindAll(null)),
            "return w.user.force_unbind_all(null)", Subscribed, observe: Subs);
        yield return Case.Same("InputUser.force_unbind_all", "force_unbind_all on a closed user", w => UserDone(() => w.User.ForceUnbindAll(w.Jump)),
            "return w.user.force_unbind_all(w.jump)", w => { Subscribed(w); w.User.Close(); }, observe: Subs);

        // set_action_enabled
        static object Enabled(ParityWorld w) => new object[] { w.User.IsActionEnabled(w.Jump), w.User.IsActionEnabled(w.Fire), w.User.GetState(w.Jump)?.EndReason };
        yield return Case.Same("InputUser.set_action_enabled", "set_action_enabled off, while held", w => UserDone(() => { w.User.SetActionEnabled(w.Jump, false); w.Tick(); }),
            "var r = w.user.set_action_enabled(w.jump, false)\nw.host.tick(1.0 / 60)\nreturn r", Down, observe: Enabled);
        yield return Case.Same("InputUser.set_action_enabled", "set_action_enabled on again, by name", w => UserDone(() => { w.User.SetActionEnabled(w.Jump, true); w.Press(w.User, Key.Space, true); }),
            GdKey + "var r = w.user.set_action_enabled(\"jump\", true)\nkey.call(KEY_SPACE, true)\nreturn r", w => w.User.SetActionEnabled(w.Jump, false), observe: Enabled);
        yield return Case.Same("InputUser.set_action_enabled", "set_action_enabled off, then pressed", w => UserDone(() => { w.User.SetActionEnabled(w.Jump, false); w.Press(w.User, Key.Space, true); }),
            GdKey + "var r = w.user.set_action_enabled(w.jump, false)\nkey.call(KEY_SPACE, true)\nreturn r", observe: Enabled);
        yield return Case.Same("InputUser.set_action_enabled", "set_action_enabled of an unknown action", w => UserDone(() => w.User.SetActionEnabled(w.User.FindAction("no_such"), false)),
            "return w.user.set_action_enabled(\"no_such\", false)", Down, observe: Enabled);
        yield return Case.Same("InputUser.set_action_enabled", "set_action_enabled of a wrong type", w => UserDone(() => w.User.SetActionEnabled(w.User.FindAction("3"), false)),
            "return w.user.set_action_enabled(3, false)", Down, observe: Enabled);
        yield return Case.Same("InputUser.set_action_enabled", "set_action_enabled on a closed user", w => UserDone(() => w.User.SetActionEnabled(w.Jump, false)),
            "return w.user.set_action_enabled(w.jump, false)", ClosedAfterDown, observe: Enabled);

        // get_emit_action_signals / set_emit_action_signals: the tap sees the user's action signals, or none
        yield return Case.Same("InputUser.get_emit_action_signals", "get_emit_action_signals by default", w => w.User.EmitActionSignals,
            "return w.user.get_emit_action_signals()");
        yield return Case.Same("InputUser.get_emit_action_signals", "get_emit_action_signals once off", w => w.User.EmitActionSignals,
            "return w.user.get_emit_action_signals()", w => w.User.EmitActionSignals = false);
        yield return Case.Same("InputUser.get_emit_action_signals", "get_emit_action_signals of a closed user", w => w.User.EmitActionSignals,
            "return w.user.get_emit_action_signals()", Closed);
        yield return Case.Same("InputUser.set_emit_action_signals", "set_emit_action_signals off, then a press", w => UserDone(() => { w.User.EmitActionSignals = false; PressRelease(w); }),
            GdKey + "var r = w.user.set_emit_action_signals(false)\nkey.call(KEY_SPACE, true)\nkey.call(KEY_SPACE, false)\nreturn r", observe: w => w.User.EmitActionSignals);
        yield return Case.Same("InputUser.set_emit_action_signals", "set_emit_action_signals on again, then a press", w => UserDone(() => { w.User.EmitActionSignals = true; PressRelease(w); }),
            GdKey + "var r = w.user.set_emit_action_signals(true)\nkey.call(KEY_SPACE, true)\nkey.call(KEY_SPACE, false)\nreturn r", w => w.User.EmitActionSignals = false,
            observe: w => w.User.EmitActionSignals);
        yield return Case.Same("InputUser.set_emit_action_signals", "set_emit_action_signals on a closed user", w => UserDone(() => w.User.EmitActionSignals = false),
            "return w.user.set_emit_action_signals(false)", Closed, observe: w => w.User.EmitActionSignals);
    }

    // ------------------------------------------------------------------
    //  Input from code: inject, injection handles, virtual controls, clear
    // ------------------------------------------------------------------

    // A pose action and two virtual controls: "stick" drives throttle, "stick2" drives move.
    private static void Virtuals(ParityWorld w)
    {
        var aim = Make.Action("aim", ActionValueKind.Pose3D);
        w.Add("aim", aim);
        w.User.PushContext(Make.Context("virt",
            Make.Bind(w.Throttle, InputSource.ForVirtual("stick")), Make.Bind(w.Move, InputSource.ForVirtual("stick2")),
            Make.Bind(aim, InputSource.ForVirtual("aim"))));
    }

    private static EnhancedInputAction Aim(ParityWorld w) => (EnhancedInputAction)w.Objects["aim"];

    private static readonly InputPose AimPose = new() { Position = new Vector3(0, 1.5f, -2), Rotation = Quaternion.Identity, Tracking = TrackingFlags.Position | TrackingFlags.Rotation };
    private static readonly string GdAimPose = $"{{\"position\": Vector3(0, 1.5, -2), \"rotation\": Quaternion.IDENTITY, \"tracking\": {(int)(TrackingFlags.Position | TrackingFlags.Rotation)}}}";

    private const string GdTick = "w.host.tick(1.0 / 60)\n";

    [CaseSet]
    private static IEnumerable<BehaviorCase> UserInput()
    {
        static void Closed(ParityWorld w) { Virtuals(w); w.User.Close(); }
        static object Ends(ParityWorld w) => new object[] { w.User.GetState(w.Jump)?.EndReason, w.User.GetState(w.Throttle)?.EndReason, w.User.GetState(w.Move)?.EndReason };

        // inject
        yield return Case.Same("InputUser.inject", "inject a bool", w => UserDone(() => { w.User.Inject(w.Jump, true); w.Tick(); }),
            "var r = w.user.inject(w.jump, true)\n" + GdTick + "return r", Virtuals);
        yield return Case.Same("InputUser.inject", "inject a whole number", w => UserDone(() => { w.User.Inject(w.Jump, 1f); w.Tick(); }),
            "var r = w.user.inject(w.jump, 1)\n" + GdTick + "return r", Virtuals);
        yield return Case.Same("InputUser.inject", "inject a float, by name", w => UserDone(() => { w.User.Inject(w.Throttle, -0.5f); w.Tick(); }),
            "var r = w.user.inject(\"throttle\", -0.5)\n" + GdTick + "return r", Virtuals, observe: w => Value(w.User.Read(w.Throttle)));
        yield return Case.Same("InputUser.inject", "inject a Vector2", w => UserDone(() => { w.User.Inject(w.Move, new Vector2(0.5f, -1)); w.Tick(); }),
            "var r = w.user.inject(w.move, Vector2(0.5, -1))\n" + GdTick + "return r", Virtuals, observe: w => Value(w.User.Read(w.Move)));
        yield return Case.Same("InputUser.inject", "inject a Vector4 into a 2D action", w => UserDone(() => { w.User.Inject(w.Move, new Vector4(0.25f, 0.5f, 0.75f, 1)); w.Tick(); }),
            "var r = w.user.inject(w.move, Vector4(0.25, 0.5, 0.75, 1))\n" + GdTick + "return r", Virtuals, observe: w => Value(w.User.Read(w.Move)));
        yield return Case.Same("InputUser.inject", "inject a pose as a dictionary", w => UserDone(() => { w.User.Inject(Aim(w), ActionValue.FromPose(AimPose)); w.Tick(); }),
            $"var r = w.user.inject(w.aim, {GdAimPose})\n" + GdTick + "return r", Virtuals, observe: w => Pose(w.User.Read(Aim(w))));
        yield return Case.Same("InputUser.inject", "inject plain numbers into a pose (refused)", w => UserDone(() => w.User.Inject(Aim(w), 1f)),
            "return w.user.inject(w.aim, 1.0)", Virtuals, observe: w => Pose(w.User.Read(Aim(w))));
        yield return Case.Same("InputUser.inject", "inject a dictionary into a button", w => throw new ArgumentException("C# injects a button's value as a bool or numbers"),
            "return w.user.inject(w.jump, {\"value\": 1})", Virtuals);
        yield return Case.Same("InputUser.inject", "inject a pose field of the wrong type", w => throw new ArgumentException("an InputPose's Position is a Vector3"),
            "return w.user.inject(w.aim, {\"position\": \"up\"})", Virtuals, observe: w => Pose(w.User.Read(Aim(w))));
        yield return Case.Same("InputUser.inject", "inject a string", w => throw new ArgumentException("C# injects no string"),
            "return w.user.inject(w.jump, \"yes\")", Virtuals);
        yield return Case.Same("InputUser.inject", "inject into an unknown action", w => UserDone(() => w.User.Inject(w.User.FindAction("no_such"), true)),
            "return w.user.inject(\"no_such\", true)", Virtuals);
        yield return Case.Same("InputUser.inject", "inject on a closed user", w => UserDone(() => w.User.Inject(w.Jump, true)),
            "return w.user.inject(w.jump, true)", Closed);

        // begin_injection: the handle's state and value, and what the action holds a tick later
        static object Handle(InjectionHandle h) => h == null ? null : new object[] { h.IsActive, Value(h.Value), h.Action, h.User };
        const string GdHandle = "var handle = func(h): return null if h == null else [h.is_active(), h.get_value(), h.get_action(), h.get_user()]\n";
        yield return Case.Same("InputUser.begin_injection", "begin_injection of a bool", w => { var h = w.User.BeginInjection(w.Jump, true); w.Tick(); return Handle(h); },
            GdHandle + "var h = w.user.begin_injection(w.jump, true)\n" + GdTick + "return handle.call(h)", Virtuals);
        yield return Case.Same("InputUser.begin_injection", "begin_injection of a Vector2, by name", w => { var h = w.User.BeginInjection(w.Move, new Vector2(1, 0)); w.Tick(); w.Tick(); return Handle(h); },
            GdHandle + "var h = w.user.begin_injection(\"move\", Vector2(1, 0))\n" + GdTick + GdTick + "return handle.call(h)", Virtuals);
        yield return Case.Same("InputUser.begin_injection", "begin_injection of a pose", w => { var h = w.User.BeginInjection(Aim(w), ActionValue.FromPose(AimPose)); w.Tick(); return Handle(h); },
            GdHandle + $"var h = w.user.begin_injection(w.aim, {GdAimPose})\n" + GdTick + "return handle.call(h)", Virtuals, observe: w => Pose(w.User.Read(Aim(w))));
        yield return Case.Same("InputUser.begin_injection", "begin_injection of plain numbers into a pose", w => Handle(w.User.BeginInjection(Aim(w), 1f)),
            GdHandle + "return handle.call(w.user.begin_injection(w.aim, 1.0))", Virtuals);
        yield return Case.Same("InputUser.begin_injection", "begin_injection of a string", w => throw new ArgumentException("C# injects no string"),
            GdHandle + "return handle.call(w.user.begin_injection(w.jump, \"yes\"))", Virtuals);
        yield return Case.Same("InputUser.begin_injection", "begin_injection into an unknown action", w => Handle(w.User.BeginInjection(w.User.FindAction("no_such"), true)),
            GdHandle + "return handle.call(w.user.begin_injection(\"no_such\", true))", Virtuals);
        yield return Case.Same("InputUser.begin_injection", "begin_injection on a closed user", w => Handle(w.User.BeginInjection(w.Jump, true)),
            GdHandle + "return handle.call(w.user.begin_injection(w.jump, true))", Closed);

        // set_virtual_control
        static object Values(ParityWorld w) => new object[] { Value(w.User.Read(w.Throttle)), Value(w.User.Read(w.Move)) };
        yield return Case.Same("InputUser.set_virtual_control", "set_virtual_control a float", w => UserDone(() => { w.User.SetVirtualControl("stick", 0.5f); w.Tick(); }),
            "var r = w.user.set_virtual_control(\"stick\", 0.5)\n" + GdTick + "return r", Virtuals, observe: Values);
        yield return Case.Same("InputUser.set_virtual_control", "set_virtual_control a whole number", w => UserDone(() => { w.User.SetVirtualControl("stick", -1f); w.Tick(); }),
            "var r = w.user.set_virtual_control(\"stick\", -1)\n" + GdTick + "return r", Virtuals, observe: Values);
        yield return Case.Same("InputUser.set_virtual_control", "set_virtual_control a bool (C#: 1f)", w => UserDone(() => { w.User.SetVirtualControl("stick", 1f); w.Tick(); }),
            "var r = w.user.set_virtual_control(\"stick\", true)\n" + GdTick + "return r", Virtuals, observe: Values);
        yield return Case.Same("InputUser.set_virtual_control", "set_virtual_control a Vector2", w => UserDone(() => { w.User.SetVirtualControl("stick2", new Vector2(0.25f, 0.75f)); w.Tick(); }),
            "var r = w.user.set_virtual_control(\"stick2\", Vector2(0.25, 0.75))\n" + GdTick + "return r", Virtuals, observe: Values);
        yield return Case.Same("InputUser.set_virtual_control", "set_virtual_control a Vector3", w => UserDone(() => { w.User.SetVirtualControl("stick2", new Vector3(0.25f, 0.75f, 1)); w.Tick(); }),
            "var r = w.user.set_virtual_control(\"stick2\", Vector3(0.25, 0.75, 1))\n" + GdTick + "return r", Virtuals, observe: Values);
        yield return Case.Same("InputUser.set_virtual_control", "set_virtual_control a Quaternion", w => UserDone(() => { w.User.SetVirtualControl("stick2", new Quaternion(0.5f, 0.5f, 0.5f, 0.5f)); w.Tick(); }),
            "var r = w.user.set_virtual_control(\"stick2\", Quaternion(0.5, 0.5, 0.5, 0.5))\n" + GdTick + "return r", Virtuals, observe: Values);
        yield return Case.Same("InputUser.set_virtual_control", "set_virtual_control a name nothing binds", w => UserDone(() => { w.User.SetVirtualControl("nothing", 1f); w.Tick(); }),
            "var r = w.user.set_virtual_control(\"nothing\", 1.0)\n" + GdTick + "return r", Virtuals, observe: Values);
        yield return Case.Same("InputUser.set_virtual_control", "set_virtual_control a string", w => throw new ArgumentException("C# sets no string"),
            "return w.user.set_virtual_control(\"stick\", \"full\")", Virtuals, observe: Values);
        yield return Case.Same("InputUser.set_virtual_control", "set_virtual_control on a closed user", w => UserDone(() => w.User.SetVirtualControl("stick", 1f)),
            "return w.user.set_virtual_control(\"stick\", 1.0)", Closed);

        // add_to_virtual_control: for this tick, on top of the held value
        static void Held2(ParityWorld w) { Virtuals(w); w.User.SetVirtualControl("stick2", new Vector2(0.25f, 0)); w.User.SetVirtualControl("stick", 0.25f); w.Tick(); }
        static object Later(ParityWorld w) { var now = Values(w); w.Tick(); return new[] { now, Values(w) }; }
        yield return Case.Same("InputUser.add_to_virtual_control", "add_to_virtual_control a Vector2", w => UserDone(() => { w.User.AddToVirtualControl("stick2", new Vector2(0.5f, 0.5f)); w.Tick(); }),
            "var r = w.user.add_to_virtual_control(\"stick2\", Vector2(0.5, 0.5))\n" + GdTick + "return r", Held2, observe: Later);
        yield return Case.Same("InputUser.add_to_virtual_control", "add_to_virtual_control a Vector3", w => UserDone(() => { w.User.AddToVirtualControl("stick2", new Vector3(0.5f, 0.5f, 1)); w.Tick(); }),
            "var r = w.user.add_to_virtual_control(\"stick2\", Vector3(0.5, 0.5, 1))\n" + GdTick + "return r", Held2, observe: Later);
        yield return Case.Same("InputUser.add_to_virtual_control", "add_to_virtual_control a float (C#: a Vector4)", w => UserDone(() => { w.User.AddToVirtualControl("stick", new Vector4(0.5f, 0, 0, 0)); w.Tick(); }),
            "var r = w.user.add_to_virtual_control(\"stick\", 0.5)\n" + GdTick + "return r", Held2, observe: Later);
        yield return Case.Same("InputUser.add_to_virtual_control", "add_to_virtual_control a Quaternion", w => throw new ArgumentException("C# adds no Quaternion"),
            "return w.user.add_to_virtual_control(\"stick2\", Quaternion(0.5, 0.5, 0.5, 0.5))", Held2, observe: Later);
        yield return Case.Same("InputUser.add_to_virtual_control", "add_to_virtual_control a string", w => throw new ArgumentException("C# adds no string"),
            "return w.user.add_to_virtual_control(\"stick2\", \"more\")", Held2, observe: Later);
        yield return Case.Same("InputUser.add_to_virtual_control", "add_to_virtual_control on a closed user", w => UserDone(() => w.User.AddToVirtualControl("stick2", Vector2.One)),
            "return w.user.add_to_virtual_control(\"stick2\", Vector2.ONE)", Closed);

        // cancel_virtual_control / cancel_virtual_control_with_reason: canceled with the reason, handles on it end
        static void Pushed(ParityWorld w)
        {
            Virtuals(w);
            w.User.SetVirtualControl("stick", 1f);
            w.Add("vh", w.User.HoldVirtualControl("stick", 0.5f));
            w.Add("vh2", w.User.HoldVirtualControl("stick2", Vector2.One));
            w.Tick();
        }
        static object Cut(ParityWorld w) => new object[] { Ends(w), ((VirtualControlHandle)w.Objects["vh"]).IsActive, ((VirtualControlHandle)w.Objects["vh2"]).IsActive };
        yield return Case.Same("InputUser.cancel_virtual_control", "cancel_virtual_control", w => UserDone(() => { w.User.CancelVirtualControl("stick"); w.Tick(); }),
            "var r = w.user.cancel_virtual_control(\"stick\")\n" + GdTick + "return r", Pushed, observe: Cut);
        yield return Case.Same("InputUser.cancel_virtual_control", "cancel_virtual_control of a name nothing holds", w => UserDone(() => { w.User.CancelVirtualControl("nothing"); w.Tick(); }),
            "var r = w.user.cancel_virtual_control(\"nothing\")\n" + GdTick + "return r", Pushed, observe: Cut);
        yield return Case.Same("InputUser.cancel_virtual_control", "cancel_virtual_control on a closed user", w => UserDone(() => w.User.CancelVirtualControl("stick")),
            "return w.user.cancel_virtual_control(\"stick\")", w => { Pushed(w); w.User.Close(); }, observe: Cut);
        yield return Case.Same("InputUser.cancel_virtual_control_with_reason", "cancel_virtual_control_with_reason by name",
            w => UserDone(() => { w.User.CancelVirtualControl("stick", InputEndReason.TrackingLost); w.Tick(); }),
            "var r = w.user.cancel_virtual_control_with_reason(\"stick\", \"TrackingLost\")\n" + GdTick + "return r", Pushed, observe: Cut);
        yield return Case.Same("InputUser.cancel_virtual_control_with_reason", "cancel_virtual_control_with_reason by a lowercase name",
            w => UserDone(() => { w.User.CancelVirtualControl("stick2", InputEndReason.FocusLost); w.Tick(); }),
            "var r = w.user.cancel_virtual_control_with_reason(\"stick2\", \"focuslost\")\n" + GdTick + "return r", Pushed, observe: Cut);
        yield return Case.Same("InputUser.cancel_virtual_control_with_reason", "cancel_virtual_control_with_reason by number",
            w => UserDone(() => { w.User.CancelVirtualControl("stick", InputEndReason.DeviceDisconnected); w.Tick(); }),
            $"var r = w.user.cancel_virtual_control_with_reason(\"stick\", {(int)InputEndReason.DeviceDisconnected})\n" + GdTick + "return r", Pushed, observe: Cut);
        yield return Case.Same("InputUser.cancel_virtual_control_with_reason", "cancel_virtual_control_with_reason of a number that is no reason",
            w => UserDone(() => w.User.CancelVirtualControl("stick", (InputEndReason)99)),
            "return w.user.cancel_virtual_control_with_reason(\"stick\", 99)", Pushed, observe: Cut);
        yield return Case.Same("InputUser.cancel_virtual_control_with_reason", "cancel_virtual_control_with_reason of an unknown name",
            w => throw new ArgumentException("C# takes an InputEndReason: no reason \"NoSuchReason\""),
            "return w.user.cancel_virtual_control_with_reason(\"stick\", \"NoSuchReason\")", Pushed, observe: Cut);
        yield return Case.Same("InputUser.cancel_virtual_control_with_reason", "cancel_virtual_control_with_reason of a number as text",
            w => throw new ArgumentException("C# takes an InputEndReason, not text"),
            $"return w.user.cancel_virtual_control_with_reason(\"stick\", \"{(int)InputEndReason.FocusLost}\")", Pushed, observe: Cut);
        yield return Case.Same("InputUser.cancel_virtual_control_with_reason", "cancel_virtual_control_with_reason on a closed user",
            w => UserDone(() => w.User.CancelVirtualControl("stick", InputEndReason.FocusLost)),
            "return w.user.cancel_virtual_control_with_reason(\"stick\", \"FocusLost\")", w => { Pushed(w); w.User.Close(); }, observe: Cut);

        // hold_virtual_control
        static object VHandle(VirtualControlHandle h) => h == null ? null : new object[] { h.IsActive, h.ControlName, h.Value, h.User };
        const string GdVHandle = "var handle = func(h): return null if h == null else [h.is_active(), h.get_control_name(), h.get_value(), h.get_user()]\n";
        yield return Case.Same("InputUser.hold_virtual_control", "hold_virtual_control a float", w => { var h = w.User.HoldVirtualControl("stick", 0.75f); w.Tick(); return VHandle(h); },
            GdVHandle + "var h = w.user.hold_virtual_control(\"stick\", 0.75)\n" + GdTick + "return handle.call(h)", Virtuals, observe: Values);
        yield return Case.Same("InputUser.hold_virtual_control", "hold_virtual_control a Vector2, under a stronger hold", w => { var h = w.User.HoldVirtualControl("stick2", new Vector2(0.5f, 0)); w.Tick(); return VHandle(h); },
            GdVHandle + "var h = w.user.hold_virtual_control(\"stick2\", Vector2(0.5, 0))\n" + GdTick + "return handle.call(h)", Pushed, observe: Values);
        yield return Case.Same("InputUser.hold_virtual_control", "hold_virtual_control a Quaternion", w => { var h = w.User.HoldVirtualControl("stick2", new Quaternion(0, 0, 0.6f, 0.8f)); w.Tick(); return VHandle(h); },
            GdVHandle + "var h = w.user.hold_virtual_control(\"stick2\", Quaternion(0, 0, 0.6, 0.8))\n" + GdTick + "return handle.call(h)", Virtuals, observe: Values);
        yield return Case.Same("InputUser.hold_virtual_control", "hold_virtual_control a string", w => throw new ArgumentException("C# holds no string"),
            GdVHandle + "return handle.call(w.user.hold_virtual_control(\"stick\", \"full\"))", Virtuals, observe: Values);
        yield return Case.Same("InputUser.hold_virtual_control", "hold_virtual_control on a closed user", w => VHandle(w.User.HoldVirtualControl("stick", 1f)),
            GdVHandle + "return handle.call(w.user.hold_virtual_control(\"stick\", 1.0))", Closed);

        // clear_input / clear_input_with_reason: everything held ends canceled, with the reason
        static void Holding(ParityWorld w)
        {
            Pushed(w);
            w.Add("ih", w.User.BeginInjection(w.Fire, true));
            w.Press(w.User, Key.Space, true);
        }
        static object Cleared(ParityWorld w) => new object[] { Cut(w), ((InjectionHandle)w.Objects["ih"]).IsActive, w.User.GetState(w.Fire)?.EndReason };
        yield return Case.Same("InputUser.clear_input", "clear_input", w => UserDone(() => { w.User.ClearInput(); w.Tick(); }),
            "var r = w.user.clear_input()\n" + GdTick + "return r", Holding, observe: Cleared);
        yield return Case.Same("InputUser.clear_input", "clear_input of nothing held", w => UserDone(() => { w.User.ClearInput(); w.Tick(); }),
            "var r = w.user.clear_input()\n" + GdTick + "return r", Virtuals, observe: Ends);
        yield return Case.Same("InputUser.clear_input", "clear_input on a closed user", w => UserDone(() => w.User.ClearInput()),
            "return w.user.clear_input()", w => { Holding(w); w.User.Close(); }, observe: Cleared);
        yield return Case.Same("InputUser.clear_input_with_reason", "clear_input_with_reason by name", w => UserDone(() => { w.User.ClearInput(InputEndReason.FocusLost); w.Tick(); }),
            "var r = w.user.clear_input_with_reason(\"FocusLost\")\n" + GdTick + "return r", Holding, observe: Cleared);
        yield return Case.Same("InputUser.clear_input_with_reason", "clear_input_with_reason by number", w => UserDone(() => { w.User.ClearInput(InputEndReason.Paused); w.Tick(); }),
            $"var r = w.user.clear_input_with_reason({(int)InputEndReason.Paused})\n" + GdTick + "return r", Holding, observe: Cleared);
        yield return Case.Same("InputUser.clear_input_with_reason", "clear_input_with_reason of a number that is no reason", w => UserDone(() => w.User.ClearInput((InputEndReason)99)),
            "return w.user.clear_input_with_reason(99)", Holding, observe: Cleared);
        yield return Case.Same("InputUser.clear_input_with_reason", "clear_input_with_reason of an unknown name", w => throw new ArgumentException("C# takes an InputEndReason: no reason \"Gone\""),
            "return w.user.clear_input_with_reason(\"Gone\")", Holding, observe: Cleared);
        yield return Case.Same("InputUser.clear_input_with_reason", "clear_input_with_reason of a float", w => throw new ArgumentException("C# takes an InputEndReason, not a float"),
            "return w.user.clear_input_with_reason(2.0)", Holding, observe: Cleared);
        yield return Case.Same("InputUser.clear_input_with_reason", "clear_input_with_reason on a closed user", w => UserDone(() => w.User.ClearInput(InputEndReason.FocusLost)),
            "return w.user.clear_input_with_reason(\"FocusLost\")", w => { Holding(w); w.User.Close(); }, observe: Cleared);
    }
}
