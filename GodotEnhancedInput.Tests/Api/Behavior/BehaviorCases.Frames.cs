using System.Collections;
using Godot;

namespace GodotEnhancedInput.Tests.Api.Behavior;

// Frames, captures, handles, scopes, subscriptions and rule scopes: each C# call against its snake_case form.
public static partial class BehaviorCases
{
    // ------------------------------------------------------------------
    //  Helpers: the world's extra objects, and C# values in the shapes GDScript gets them
    // ------------------------------------------------------------------

    private const string NoAction = "no_such_action";
    private const double Step = 1.0 / 60;

    private static string Gd(params string[] lines) => string.Join("\n", lines);

    // Key events GDScript feeds (w.space_down…), the same objects C# feeds.
    private static void Keys(ParityWorld w)
    {
        w.Add("space_down", Rig.KeyEvent(Key.Space, true)).Add("space_up", Rig.KeyEvent(Key.Space, false))
         .Add("p_down", Rig.KeyEvent(Key.P, true));
    }

    private static void Feed(ParityWorld w, Key key, bool pressed) => w.User.Feed(Rig.KeyEvent(key, pressed));

    // Space pressed, ticked, published to both loops.
    private static void PressedAndPublished(ParityWorld w)
    {
        Keys(w);
        w.Press(w.User, Key.Space, true);
        w.Host.PublishFrames(InputLoop.Process);
        w.Host.PublishFrames(InputLoop.Physics);
    }

    // A tap (down and up in one tick), published to the process loop only.
    private static void TappedOnProcess(ParityWorld w)
    {
        Keys(w);
        Feed(w, Key.Space, true);
        Feed(w, Key.Space, false);
        w.Tick();
        w.Host.PublishFrames(InputLoop.Process);
    }

    // A press cut off in the same tick (canceled), published to the process loop.
    private static void CutOffOnProcess(ParityWorld w)
    {
        Keys(w);
        w.Press(w.User, Key.Space, true);
        w.User.ClearInput(InputEndReason.FocusLost);
        w.Tick();
        w.Host.PublishFrames(InputLoop.Process);
    }

    private sealed class Badge : ICustomInputPayload
    {
        public string TypeId => "parity.badge/v1";
        public System.Text.Json.Nodes.JsonNode ToJson() => new System.Text.Json.Nodes.JsonObject { ["level"] = 3 };
        public Variant ToVariant() => new Godot.Collections.Dictionary { ["level"] = 3 };
    }

    // An action of every value kind, on virtual controls, each given a value, ticked and published (process).
    private static void Kinds(ParityWorld w) => Kinds(w, held: false);

    // With held, the values are injections that last (BeginInjection) rather than one tick's.
    private static void Kinds(ParityWorld w, bool held)
    {
        var head = Make.Action("head", ActionValueKind.Pose3D);
        var plane = Make.Action("plane", ActionValueKind.Pose2D);
        var aim = Make.Action("aim", ActionValueKind.Ray3D);
        var finger = Make.Action("finger", ActionValueKind.TouchContact);
        var stylus = Make.Action("stylus", ActionValueKind.PenSample);
        var hand = Make.Action("hand", ActionValueKind.Skeleton);
        var glove = Make.Action("glove", ActionValueKind.Custom);
        var mode = EnhancedInputAction.Enum("mode", "walk", "run", "sneak");
        var count = Make.Action("count", ActionValueKind.Integer);
        var look = Make.Action("look", ActionValueKind.Quaternion);
        var lean = Make.Action("lean", ActionValueKind.Axis3D);
        var tint = Make.Action("tint", ActionValueKind.Axis4D);
        var all = new[] { head, plane, aim, finger, stylus, hand, glove, mode, count, look, lean, tint };
        var context = EnhancedInputMappingContext.Create("kinds");
        foreach (var a in all) context.Bindings.Add(Make.Bind(a, InputSource.ForVirtual(a.Name)));
        w.User.PushContext(context);
        foreach (var a in all) w.Add(a.Name, a);
        w.Add("kinds", context);

        var builder = new InputSkeleton.Builder(SkeletonLayout.XRHand);
        builder.SetJoint("wrist", new Vector3(0, 1, 0), Quaternion.Identity, TrackingFlags.Position | TrackingFlags.Rotation, 0.02f);
        var handles = new List<InjectionHandle>();
        void Give(EnhancedInputAction a, ActionValue v)
        {
            if (held) handles.Add(w.User.BeginInjection(a, v));
            else w.User.Inject(a, v);
        }
        Give(head, ActionValue.FromPose(new InputPose
        { Position = new Vector3(0, 1.7f, 0), Rotation = Quaternion.Identity, Tracking = TrackingFlags.Position | TrackingFlags.Rotation }));
        Give(plane, ActionValue.FromPose2D(new InputPose2D { Position = new Vector2(3, 4), Heading = 0.5f, Tracking = TrackingFlags.Position }));
        Give(aim, ActionValue.FromRay(new Vector3(0, 1, 0), new Vector3(0, 0, -1)));
        Give(finger, ActionValue.FromTouch(new TouchContact { FingerId = 2, Position = new Vector2(10, 20), Pressure = 0.5f, Phase = ContactPhase.Began }));
        Give(stylus, ActionValue.FromPen(new PenSample { Position = new Vector2(5, 6), Pressure = 0.8f, InContact = true, Eraser = true }));
        Give(hand, ActionValue.FromSkeleton(builder.Build()));
        Give(glove, ActionValue.FromCustom(new Badge(), ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated, new Vector4(1, 2, 3, 4)));
        Give(mode, ActionValue.FromOption(1, actuated: true));
        Give(count, ActionValue.FromInt(7));
        Give(look, new ActionValue(Quaternion.FromEuler(new Vector3(0, 0.5f, 0))));
        Give(lean, ActionValue.From(ActionValueKind.Axis3D, new Vector3(0.1f, 0.2f, 0.3f)));
        Give(tint, ActionValue.From(ActionValueKind.Axis4D, new Vector4(0.1f, 0.2f, 0.3f, 0.4f)));
        w.Press(w.User, Key.Space, true);
        Give(w.Throttle, ActionValue.From(ActionValueKind.Axis1D, new Vector4(0.25f, 0, 0, 0)));
        Give(w.Move, ActionValue.From(ActionValueKind.Axis2D, new Vector4(0.6f, -0.8f, 0, 0)));
        w.Tick();
        w.Host.PublishFrames(InputLoop.Process);
    }

    private static EnhancedInputAction A(ParityWorld w, string name) => w.Objects[name].As<EnhancedInputAction>();

    // C# Read<T> refuses a kind that does not read as T with an InvalidCastException, which the runner does not take as
    // a refusal (it lists the argument and state exceptions). Here it is one: the script must refuse the call too.
    private static object Refused(Func<object> read)
    {
        try { return read(); }
        catch (InvalidCastException e) { throw new ArgumentException("InvalidCastException: " + e.Message, e); }
    }

    // A call C# cannot make at all (no overload takes the script's argument): the compiler refuses it, so the script
    // must refuse it too.
    private static object NoCSharpForm(string why) => throw new ArgumentException("no C# form: " + why);

    // Times on the wall clock (an event's arrival, a sample's change) differ between the two worlds, which run one after
    // the other: both sides compare whether there is one (Plain on the C# side, ScrubTimes on the script's).
    private const string ScrubTimes = "var scrub := func(v, me):\n\tif v is Dictionary:\n\t\tfor k in v.keys():\n\t\t\tif k == \"time\" or k == \"timestamp\":\n"
        + "\t\t\t\tv[k] = v[k] > 0\n\t\t\telse:\n\t\t\t\tme.call(v[k], me)\n\telif v is Array:\n\t\tfor x in v:\n\t\t\tme.call(x, me)\n\treturn v\n";

    // The script's last line, return X, returns X with its times scrubbed.
    private static BehaviorCase Timed(BehaviorCase row)
    {
        var lines = row.Gd.Split('\n');
        var last = lines[^1];
        if (!last.StartsWith("return ", StringComparison.Ordinal)) throw new InvalidOperationException($"{row.Name}: the script does not end with return");
        lines[^1] = "return scrub.call(" + last["return ".Length..] + ", scrub)";
        return row with { Gd = ScrubTimes + string.Join("\n", lines) };
    }

    // What the script gets, from the C# value: the plugin's own dictionaries (ScriptValues, whose keys and formats the
    // InputUser rows check on their own), made plain C# with their wall-clock times scrubbed as the script's are.
    private static Dictionary<string, object> Plain(Godot.Collections.Dictionary data)
    {
        var plain = new Dictionary<string, object>();
        foreach (var (key, value) in data)
        {
            string name = key.AsString();
            plain[name] = name is "time" or "timestamp" && value.VariantType is Variant.Type.Float or Variant.Type.Int ? value.AsDouble() > 0 : PlainValue(value);
        }
        return plain;
    }

    private static object PlainValue(Variant value) => value.VariantType switch
    {
        Variant.Type.Dictionary => Plain(value.AsGodotDictionary()),
        Variant.Type.Array => value.AsGodotArray().Select(PlainValue).ToList(),
        _ => value,
    };

    // A neutral value made once the engine runs (a row's neutral is built with the table, before it does).
    private sealed class Later : IDictionary
    {
        private readonly Func<IDictionary> _make;
        private IDictionary _made;
        public Later(Func<IDictionary> make) => _make = make;
        private IDictionary Made => _made ??= _make();
        public object this[object key] { get => Made[key]; set => throw new NotSupportedException(); }
        public ICollection Keys => Made.Keys;
        public ICollection Values => Made.Values;
        public bool IsReadOnly => true;
        public bool IsFixedSize => true;
        public int Count => Made.Count;
        public bool IsSynchronized => false;
        public object SyncRoot => this;
        public void Add(object key, object value) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public bool Contains(object key) => Made.Contains(key);
        public IDictionaryEnumerator GetEnumerator() => Made.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => Made.GetEnumerator();
        public void Remove(object key) => throw new NotSupportedException();
        public void CopyTo(Array array, int index) => Made.CopyTo(array, index);
    }

    private static Dictionary<string, object> ValueOf(in ActionValue v) => Plain(ScriptValues.ValueData(v));

    private static Dictionary<string, object> SampleOf(in InputSample s) => Plain(ScriptValues.SampleData(s));

    private static Dictionary<string, object> PoseOf(in ActionValue v) => Plain(ScriptValues.PoseData(v));

    private static Dictionary<string, object> Pose2DOf(in ActionValue v) => Plain(ScriptValues.Pose2DData(v));

    private static Dictionary<string, object> RayOf(in ActionValue v) => Plain(ScriptValues.RayData(v));

    private static Dictionary<string, object> TouchOf(in ActionValue v) => Plain(ScriptValues.TouchData(v));

    private static Dictionary<string, object> PenOf(in ActionValue v) => Plain(ScriptValues.PenData(v));

    private static Dictionary<string, object> SkeletonOf(in ActionValue v) => Plain(ScriptValues.SkeletonData(v));

    private static Dictionary<string, object> CustomOf(in ActionValue v) => Plain(ScriptValues.CustomData(v));

    // An ActionSnapshot under the keys get_state gives.
    private static Dictionary<string, object> StateOf(ActionSnapshot s) => s == null ? null : Plain(ScriptValues.SnapshotData(s));

    // What an `on` callable gets, from what the C# delegate gets.
    private static Dictionary<string, object> EventOf(in ActionEventArgs e) => Plain(ScriptValues.EventData(e));

    // ------------------------------------------------------------------
    //  InputFrame: reads at the publication, per loop
    // ------------------------------------------------------------------

    // One read of a frame: its member, the C# call, the script's call (with {f} the frame, {a} the action).
    private sealed record FrameRead(string Member, Func<InputFrame, EnhancedInputAction, object> CSharp, string Call, object Neutral = null);

    private static IEnumerable<FrameRead> DigitalReads() => new FrameRead[]
    {
        new("is_triggered", (f, a) => f.IsTriggered(a), "{f}.is_triggered({a})"),
        new("is_input_down", (f, a) => f.IsInputDown(a), "{f}.is_input_down({a})"),
        new("was_pressed", (f, a) => f.WasPressed(a), "{f}.was_pressed({a})"),
        new("was_started", (f, a) => f.WasStarted(a), "{f}.was_started({a})"),
        new("was_triggered", (f, a) => f.WasTriggered(a), "{f}.was_triggered({a})"),
        new("get_phase", (f, a) => f.GetPhase(a), "{f}.get_phase({a})"),
        new("get_bool", (f, a) => f.Read<bool>(a), "{f}.get_bool({a})"),
        new("get_float", (f, a) => f.Read<float>(a), "{f}.get_float({a})"),
        new("get_state", (f, a) => StateOf(f.GetState(a)), "{f}.get_state({a})"),
        new("get_sample", (f, a) => SampleOf(f.Read<InputSample>(a)), "{f}.get_sample({a})", new Later(() => SampleOf(default))),
        new("has_value", (f, a) => f.TryRead<bool>(a, out _), "{f}.has_value({a})"),
        new("get_read_status", (f, a) => { f.TryRead<bool>(a, out _, out var s); return s; }, "{f}.get_read_status({a})", (int)ReadStatus.NoState),
        new("read", (f, a) => ValueOf(f.Read(a)), "{f}.read({a})"),
        new("has_buffered_trigger", (f, a) => f.HasBufferedTrigger(a, 0.5), "{f}.has_buffered_trigger({a}, 0.5)"),
        new("try_consume_buffered_trigger", (f, a) => f.TryConsumeBufferedTrigger(a, 0.5), "{f}.try_consume_buffered_trigger({a}, 0.5)"),
    };

    private static string Call(string call, string frame, string action) => call.Replace("{f}", frame).Replace("{a}", action);

    [CaseSet]
    private static IEnumerable<BehaviorCase> FrameReads() => FrameReadsRows().Select(Timed);

    private static IEnumerable<BehaviorCase> FrameReadsRows()
    {
        foreach (var r in DigitalReads())
        {
            string covers = "InputFrame." + r.Member;
            yield return Case.Same(covers, $"frame {r.Member}: process frame, on a published press",
                w => r.CSharp(w.User.Process, w.Jump), "return " + Call(r.Call, "w.user.process", "w.jump"), PressedAndPublished);
            yield return Case.Same(covers, $"frame {r.Member}: by name, physics frame, on a published press",
                w => r.CSharp(w.User.Physics, w.Jump), "return " + Call(r.Call, "w.user.physics", "\"jump\""), PressedAndPublished);
            // The physics loop has not published the press: its frame still reads the time before it.
            yield return Case.Same(covers, $"frame {r.Member}: the physics frame before its publication",
                w => r.CSharp(w.User.Physics, w.Jump), "return " + Call(r.Call, "w.user.physics", "w.jump"), TappedOnProcess);
            // Ticks since the publication do not change it.
            yield return Case.Same(covers, $"frame {r.Member}: unchanged by ticks after the publication",
                w => { w.Press(w.User, Key.Space, false); w.Tick(); return r.CSharp(w.User.Process, w.Jump); },
                Gd("w.user.feed(w.space_up)", "w.host.tick(1.0 / 60)", "w.host.tick(1.0 / 60)", "return " + Call(r.Call, "w.user.process", "w.jump")),
                PressedAndPublished);
            yield return Case.Same(covers, $"frame {r.Member}: an unknown action name",
                w => r.CSharp(w.User.Process, w.User.FindAction(NoAction)), "return " + Call(r.Call, "w.user.process", $"\"{NoAction}\""),
                PressedAndPublished, neutral: r.Neutral);
            yield return Case.Same(covers, $"frame {r.Member}: an object that is not an action",
                w => NoCSharpForm("the action parameter is an EnhancedInputAction"), "return " + Call(r.Call, "w.user.process", "w.game"),
                PressedAndPublished, neutral: r.Neutral);
            yield return Case.Same(covers, $"frame {r.Member}: a closed user's frame",
                w => { w.User.Close(); return r.CSharp(w.User.Process, w.Jump); },
                Gd("w.user.close()", "return " + Call(r.Call, "w.user.process", "w.jump")), PressedAndPublished);
        }

        // Edges seen once per publication: never lost, never doubled.
        foreach (var (member, cs, gd) in new (string, Func<InputFrame, EnhancedInputAction, bool>, string)[]
                 {
                     ("was_released", (f, a) => f.WasReleased(a), "was_released"),
                     ("was_completed", (f, a) => f.WasCompleted(a), "was_completed"),
                     ("was_pressed", (f, a) => f.WasPressed(a), "was_pressed"),
                 })
        {
            yield return Case.Same("InputFrame." + member, $"frame {member}: a tap within one publication",
                w => new[] { cs(w.User.Process, w.Jump), cs(w.User.Physics, w.Jump) },
                $"return [w.user.process.{gd}(w.jump), w.user.physics.{gd}(w.jump)]", TappedOnProcess);
            yield return Case.Same("InputFrame." + member, $"frame {member}: a tap the physics loop publishes a frame later",
                w => { w.Tick(); w.Host.PublishFrames(InputLoop.Physics); return cs(w.User.Physics, w.Jump); },
                Gd("w.host.tick(1.0 / 60)", "w.host.publish_frames(GEI.InputLoop.PHYSICS)", $"return w.user.physics.{gd}(w.jump)"), TappedOnProcess);
            yield return Case.Same("InputFrame." + member, $"frame {member}: seen by one physics publication only",
                w => { w.Host.PublishFrames(InputLoop.Physics); var first = cs(w.User.Physics, w.Jump); w.Host.PublishFrames(InputLoop.Physics); return new[] { first, cs(w.User.Physics, w.Jump) }; },
                Gd("w.host.publish_frames(GEI.InputLoop.PHYSICS)", $"var first: bool = w.user.physics.{gd}(w.jump)",
                   "w.host.publish_frames(GEI.InputLoop.PHYSICS)", $"return [first, w.user.physics.{gd}(w.jump)]"), TappedOnProcess);
        }
        yield return Case.Same("InputFrame.was_released", "frame was_released: an unknown action name",
            w => w.User.Process.WasReleased(w.User.FindAction(NoAction)), $"return w.user.process.was_released(\"{NoAction}\")", TappedOnProcess);
        yield return Case.Same("InputFrame.was_completed", "frame was_completed: an unknown action name",
            w => w.User.Process.WasCompleted(w.User.FindAction(NoAction)), $"return w.user.process.was_completed(\"{NoAction}\")", TappedOnProcess);
        yield return Case.Same("InputFrame.was_canceled", "frame was_canceled: a press cut off",
            w => new[] { w.User.Process.WasCanceled(w.Jump), w.User.Process.WasCompleted(w.Jump) },
            "return [w.user.process.was_canceled(w.jump), w.user.process.was_completed(w.jump)]", CutOffOnProcess);
        yield return Case.Same("InputFrame.was_canceled", "frame was_canceled: an unknown action name",
            w => w.User.Process.WasCanceled(w.User.FindAction(NoAction)), $"return w.user.process.was_canceled(\"{NoAction}\")", CutOffOnProcess);
        yield return Case.Same("InputFrame.get_state", "frame get_state: a cut off press, with its end reason and log",
            w => StateOf(w.User.Process.GetState(w.Jump)), "return w.user.process.get_state(w.jump)", CutOffOnProcess);

        // Three taps between two publications count three presses.
        yield return Case.Same("InputFrame.get_state", "frame get_state: three taps in one publication",
            w =>
            {
                for (int i = 0; i < 3; i++) { w.Press(w.User, Key.Space, true); w.Press(w.User, Key.Space, false); }
                w.Host.PublishFrames(InputLoop.Process);
                return StateOf(w.User.Process.GetState(w.Jump));
            },
            Gd("for i in 3:", "\tw.user.feed(w.space_down)", "\tw.host.tick(1.0 / 60)", "\tw.user.feed(w.space_up)", "\tw.host.tick(1.0 / 60)",
               "w.host.publish_frames(GEI.InputLoop.PROCESS)", "return w.user.process.get_state(w.jump)"), Keys);

        yield return Case.Same("InputFrame.try_consume_buffered_trigger", "frame try_consume_buffered_trigger: once per activation",
            w => new[] { w.User.Process.TryConsumeBufferedTrigger(w.Jump, 0.5), w.User.Process.TryConsumeBufferedTrigger(w.Jump, 0.5) },
            "return [w.user.process.try_consume_buffered_trigger(w.jump, 0.5), w.user.process.try_consume_buffered_trigger(w.jump, 0.5)]", PressedAndPublished);
        // Buffering: consumption is shared by the user and both loops; an activation the frame has not published is kept.
        yield return Case.Same("InputFrame.try_consume_buffered_trigger", "frame try_consume_buffered_trigger: shared with the user and the other loop",
            w => new[] { w.User.Process.TryConsumeBufferedTrigger(w.Jump, 0.5), w.User.Physics.TryConsumeBufferedTrigger(w.Jump, 0.5), w.User.TryConsumeBufferedTrigger(w.Jump, 0.5) },
            "return [w.user.process.try_consume_buffered_trigger(w.jump, 0.5), w.user.physics.try_consume_buffered_trigger(w.jump, 0.5), w.user.try_consume_buffered_trigger(w.jump, 0.5)]",
            PressedAndPublished);
        yield return Case.Same("InputFrame.try_consume_buffered_trigger", "frame try_consume_buffered_trigger: an activation not published yet is kept",
            w =>
            {
                bool before = w.User.Physics.TryConsumeBufferedTrigger(w.Jump, 0.5);
                w.Host.PublishFrames(InputLoop.Physics);
                return new[] { before, w.User.Physics.TryConsumeBufferedTrigger(w.Jump, 0.5) };
            },
            Gd("var before: bool = w.user.physics.try_consume_buffered_trigger(w.jump, 0.5)", "w.host.publish_frames(GEI.InputLoop.PHYSICS)",
               "return [before, w.user.physics.try_consume_buffered_trigger(w.jump, 0.5)]"),
            w => { Keys(w); w.Press(w.User, Key.Space, true); w.Host.PublishFrames(InputLoop.Process); });
        yield return Case.Same("InputFrame.has_buffered_trigger", "frame has_buffered_trigger: windows measured from the publication",
            w =>
            {
                w.Press(w.User, Key.Space, false);
                for (int i = 0; i < 6; i++) w.Tick();
                w.Host.PublishFrames(InputLoop.Process);
                return new[] { w.User.Process.HasBufferedTrigger(w.Jump, 0.5), w.User.Process.HasBufferedTrigger(w.Jump, 0.05), w.User.Process.HasBufferedTrigger(w.Jump, -1) };
            },
            Gd("w.user.feed(w.space_up)", "w.host.tick(1.0 / 60)", "for i in 6:", "\tw.host.tick(1.0 / 60)", "w.host.publish_frames(GEI.InputLoop.PROCESS)",
               "return [w.user.process.has_buffered_trigger(w.jump, 0.5), w.user.process.has_buffered_trigger(w.jump, 0.05), w.user.process.has_buffered_trigger(w.jump, -1)]"),
            PressedAndPublished);
        yield return Case.Same("InputFrame.try_consume_buffered_trigger", "frame try_consume_buffered_trigger: a closing user's frame",
            w => { w.User.Close(); return w.User.Process.TryConsumeBufferedTrigger(w.Jump, 0.5); },
            Gd("w.user.close()", "return w.user.process.try_consume_buffered_trigger(w.jump, 0.5)"), PressedAndPublished);

        // Who and when.
        yield return Case.Many(new[] { "InputFrame.get_user", "InputFrame.get_loop", "InputFrame.get_epoch" }, "frame get_user, get_loop, get_epoch",
            w => new object[] { w.User.Process.User, w.User.Process.Loop, w.User.Process.Epoch, w.User.Physics.User, w.User.Physics.Loop, w.User.Physics.Epoch },
            "return [w.user.process.get_user(), w.user.process.get_loop(), w.user.process.get_epoch(), w.user.physics.get_user(), w.user.physics.get_loop(), w.user.physics.get_epoch()]",
            w => { PressedAndPublished(w); w.Host.PublishFrames(InputLoop.Process); });
        yield return Case.Many(new[] { "InputFrame.get_user", "InputFrame.get_epoch" }, "frame get_user, get_epoch: a closed user's",
            w => { w.User.Close(); return new object[] { w.User.Process.User, w.User.Process.Epoch }; },
            Gd("w.user.close()", "return [w.user.process.get_user(), w.user.process.get_epoch()]"), PressedAndPublished);
        yield return Case.Same("InputFrame.get_user", "frame get_user: another user's frame",
            w => w.Other.Physics.User, "return w.other.physics.get_user()", PressedAndPublished);
    }

    // ------------------------------------------------------------------
    //  InputFrame: values of every kind at the publication
    // ------------------------------------------------------------------

    private sealed record KindRead(string Member, string Action, Func<InputFrame, EnhancedInputAction, object> CSharp, string Wrong,
                                   Func<ParityWorld, object> WrongNeutral = null);

    private static IEnumerable<KindRead> KindReads() => new KindRead[]
    {
        new("get_bool", "count", (f, a) => f.Read<bool>(a), "move"),
        new("get_float", "throttle", (f, a) => f.Read<float>(a), "move"),
        new("get_int", "mode", (f, a) => f.Read<int>(a), "jump"),
        new("get_int", "count", (f, a) => f.Read<int>(a), "move"),
        new("get_option_id", "mode", (f, a) => f.Read<string>(a), "jump"),
        new("get_vector2", "move", (f, a) => f.Read<Vector2>(a), "jump"),
        new("get_vector3", "lean", (f, a) => f.Read<Vector3>(a), "jump"),
        new("get_vector4", "tint", (f, a) => f.Read<Vector4>(a), "jump"),
        new("get_rotation", "look", (f, a) => f.Read<Quaternion>(a), "jump", _ => Quaternion.Identity),
        new("get_pose", "head", (f, a) => PoseOf(f.Read(a)), "jump", _ => new Later(() => PoseOf(ActionValue.Zero(ActionValueKind.Pose3D)))),
        new("get_pose2d", "plane", (f, a) => Pose2DOf(f.Read(a)), "jump", _ => new Later(() => Pose2DOf(ActionValue.Zero(ActionValueKind.Pose2D)))),
        new("get_ray", "aim", (f, a) => RayOf(f.Read(a)), "jump", _ => new Later(() => RayOf(ActionValue.Zero(ActionValueKind.Ray3D)))),
        new("get_touch", "finger", (f, a) => TouchOf(f.Read(a)), "jump", _ => new Later(() => TouchOf(ActionValue.Zero(ActionValueKind.TouchContact)))),
        new("get_pen", "stylus", (f, a) => PenOf(f.Read(a)), "jump", _ => new Later(() => PenOf(ActionValue.Zero(ActionValueKind.PenSample)))),
        new("get_skeleton", "hand", (f, a) => SkeletonOf(f.Read(a)), "jump", _ => new Later(() => SkeletonOf(ActionValue.Zero(ActionValueKind.Skeleton)))),
        new("get_custom", "glove", (f, a) => CustomOf(f.Read(a)), "jump", _ => new Later(() => CustomOf(ActionValue.Zero(ActionValueKind.Custom)))),
    };

    // The C# typed read a wrong-kind getter stands for.
    private static object WrongRead(string member, InputFrame f, EnhancedInputAction a) => member switch
    {
        "get_bool" => f.Read<bool>(a),
        "get_float" => f.Read<float>(a),
        "get_int" => f.Read<int>(a),
        "get_option_id" => f.Read<string>(a),
        "get_vector2" => f.Read<Vector2>(a),
        "get_vector3" => f.Read<Vector3>(a),
        "get_vector4" => f.Read<Vector4>(a),
        "get_rotation" => f.Read<Quaternion>(a),
        "get_pose" => f.Read<InputPose>(a),
        "get_pose2d" => f.Read<InputPose2D>(a),
        "get_ray" => f.Read<InputRay>(a),
        "get_touch" => f.Read<TouchContact>(a),
        "get_pen" => f.Read<PenSample>(a),
        "get_skeleton" => f.Read<InputSkeleton>(a),
        "get_custom" => f.Read<ICustomInputPayload>(a),
        _ => throw new InvalidOperationException(member),
    };

    [CaseSet]
    private static IEnumerable<BehaviorCase> FrameValues() => FrameValuesRows().Select(Timed);

    private static IEnumerable<BehaviorCase> FrameValuesRows()
    {
        foreach (var r in KindReads())
        {
            string covers = "InputFrame." + r.Member;
            yield return Case.Same(covers, $"frame {r.Member}: {r.Action} at the publication",
                w => r.CSharp(w.User.Process, A2(w, r.Action)), $"return w.user.process.{r.Member}(\"{r.Action}\")", Kinds);
            // A value given after the publication is not read until the next one.
            yield return Case.Same(covers, $"frame {r.Member}: {r.Action} after a tick the frame did not publish",
                w => { w.User.ClearInput(); w.Tick(); return r.CSharp(w.User.Process, A2(w, r.Action)); },
                Gd("w.user.clear_input()", "w.host.tick(1.0 / 60)", $"return w.user.process.{r.Member}(\"{r.Action}\")"), Kinds);
            yield return Case.Same(covers, $"frame {r.Member}: {r.Action} in the physics frame, not published",
                w => r.CSharp(w.User.Physics, A2(w, r.Action)), $"return w.user.physics.{r.Member}(\"{r.Action}\")", Kinds);
            yield return Case.Same(covers, $"frame {r.Member}: a {r.Wrong} action does not read so",
                w => Refused(() => WrongRead(r.Member, w.User.Process, A2(w, r.Wrong))), $"return w.user.process.{r.Member}(\"{r.Wrong}\")",
                Kinds, neutral: r.WrongNeutral?.Invoke(null));
            yield return Case.Same(covers, $"frame {r.Member}: an unknown action name ({r.Action})",
                w => Refused(() => WrongRead(r.Member, w.User.Process, w.User.FindAction(NoAction))), $"return w.user.process.{r.Member}(\"{NoAction}\")",
                Kinds, neutral: r.WrongNeutral?.Invoke(null));
        }

        foreach (var name in new[] { "head", "plane", "aim", "finger", "stylus", "hand", "glove", "mode", "count", "look", "lean", "tint", "move", "throttle" })
        {
            yield return Case.Many(new[] { "InputFrame.read", "InputFrame.has_value", "InputFrame.get_read_status", "InputFrame.get_sample" },
                $"frame read, has_value, get_read_status, get_sample: {name}",
                w =>
                {
                    var f = w.User.Process;
                    var a = A2(w, name);
                    return new object[] { ValueOf(f.Read(a)), Has(f, a), Status(f, a), SampleOf(f.Read<InputSample>(a)) };
                },
                $"var f: InputFrame = w.user.process\nreturn [f.read(\"{name}\"), f.has_value(\"{name}\"), f.get_read_status(\"{name}\"), f.get_sample(\"{name}\")]", Kinds);
        }
        // An absent structured value: no usable value, as C#'s TryRead says.
        yield return Case.Many(new[] { "InputFrame.has_value", "InputFrame.get_read_status", "InputFrame.get_pose" }, "frame has_value, get_read_status, get_pose: an absent pose",
            w => { w.User.Inject(A2(w, "head"), ActionValue.Zero(ActionValueKind.Pose3D)); w.Tick(); w.Host.PublishFrames(InputLoop.Process); var f = w.User.Process; var a = A2(w, "head"); return new object[] { Has(f, a), Status(f, a), PoseOf(f.Read(a)) }; },
            Gd("w.user.inject(w.head, {\"present\": false})", "w.host.tick(1.0 / 60)", "w.host.publish_frames(GEI.InputLoop.PROCESS)",
               "return [w.user.process.has_value(w.head), w.user.process.get_read_status(w.head), w.user.process.get_pose(w.head)]"), Kinds);
    }

    private static EnhancedInputAction A2(ParityWorld w, string name) => name switch
    {
        "jump" => w.Jump,
        "move" => w.Move,
        "throttle" => w.Throttle,
        _ => A(w, name),
    };

    // TryRead's answer and status for the type the action's kind reads as (what has_value and get_read_status are).
    private static bool Has(InputFrame f, EnhancedInputAction a) => Status(f, a) == ReadStatus.Value;

    private static ReadStatus Status(InputFrame f, EnhancedInputAction a)
    {
        ReadStatus s;
        switch (a.ValueKind)
        {
            case ActionValueKind.Digital: f.TryRead<bool>(a, out _, out s); break;
            case ActionValueKind.Axis1D: f.TryRead<float>(a, out _, out s); break;
            case ActionValueKind.Axis2D: f.TryRead<Vector2>(a, out _, out s); break;
            case ActionValueKind.Axis3D: f.TryRead<Vector3>(a, out _, out s); break;
            case ActionValueKind.Axis4D: f.TryRead<Vector4>(a, out _, out s); break;
            case ActionValueKind.Quaternion: f.TryRead<Quaternion>(a, out _, out s); break;
            case ActionValueKind.Integer: f.TryRead<int>(a, out _, out s); break;
            case ActionValueKind.Enum: f.TryRead<string>(a, out _, out s); break;
            case ActionValueKind.Pose3D: f.TryRead<InputPose>(a, out _, out s); break;
            case ActionValueKind.Pose2D: f.TryRead<InputPose2D>(a, out _, out s); break;
            case ActionValueKind.Ray3D: f.TryRead<InputRay>(a, out _, out s); break;
            case ActionValueKind.TouchContact: f.TryRead<TouchContact>(a, out _, out s); break;
            case ActionValueKind.PenSample: f.TryRead<PenSample>(a, out _, out s); break;
            case ActionValueKind.Skeleton: f.TryRead<InputSkeleton>(a, out _, out s); break;
            case ActionValueKind.Custom: f.TryRead<ICustomInputPayload>(a, out _, out s); break;
            default: throw new InvalidOperationException(a.ValueKind.ToString());
        }
        return s;
    }

    // ------------------------------------------------------------------
    //  InputFrame.capture and InputFrameSnapshot: immutable copies
    // ------------------------------------------------------------------

    private static object Captured(InputFrameSnapshot s) => s == null ? null : new object[]
    {
        s.User, s.IsPublication, s.Loop, s.Epoch, s.Tick, s.InputTime, s.Delta, s.Actions.Select(StateOf).ToList(), s.ToText(),
    };

    private const string CapturedGd = "[s.get_user(), s.is_publication(), s.get_loop(), s.get_epoch(), s.get_tick(), s.get_input_time(), s.get_delta(), s.get_actions(), s.to_text()]";

    private static readonly string[] SnapshotMembers =
    {
        "InputFrameSnapshot.get_user", "InputFrameSnapshot.is_publication", "InputFrameSnapshot.get_loop", "InputFrameSnapshot.get_epoch",
        "InputFrameSnapshot.get_tick", "InputFrameSnapshot.get_input_time", "InputFrameSnapshot.get_delta", "InputFrameSnapshot.get_actions",
        "InputFrameSnapshot.to_text",
    };

    [CaseSet]
    private static IEnumerable<BehaviorCase> FrameSnapshots() => FrameSnapshotsRows().Select(Timed);

    private static IEnumerable<BehaviorCase> FrameSnapshotsRows()
    {
        yield return Case.Many(SnapshotMembers.Append("InputFrame.capture").ToArray(), "capture: a process publication",
            w => Captured(w.User.Process.Capture()), "var s: InputFrameSnapshot = w.user.process.capture()\nreturn " + CapturedGd, PressedAndPublished);
        yield return Case.Many(SnapshotMembers.Append("InputFrame.capture").ToArray(), "capture: the physics frame before its first publication",
            w => Captured(w.User.Physics.Capture()), "var s: InputFrameSnapshot = w.user.physics.capture()\nreturn " + CapturedGd, TappedOnProcess);
        yield return Case.Many(SnapshotMembers, "capture_tick: the latest tick, not a publication",
            w => Captured(w.User.CaptureTick()), "var s: InputFrameSnapshot = w.user.capture_tick()\nreturn " + CapturedGd, TappedOnProcess);
        yield return Case.Many(SnapshotMembers.Append("InputFrame.capture").ToArray(), "capture: a closed user's is empty",
            w => { w.User.Close(); return Captured(w.User.Process.Capture()); },
            "w.user.close()\nvar s: InputFrameSnapshot = w.user.process.capture()\nreturn " + CapturedGd, PressedAndPublished);
        yield return Case.Many(new[] { "InputFrame.capture", "InputFrameSnapshot.get_state", "InputFrameSnapshot.to_text" }, "capture: unchanged by later ticks and publications",
            w =>
            {
                var s = w.User.Process.Capture();
                w.Press(w.User, Key.Space, false);
                w.Host.PublishFrames(InputLoop.Process);
                return new object[] { StateOf(s.GetState(w.Jump)), s.ToText(), StateOf(w.User.Process.GetState(w.Jump)) };
            },
            Gd("var s: InputFrameSnapshot = w.user.process.capture()", "w.user.feed(w.space_up)", "w.host.tick(1.0 / 60)",
               "w.host.publish_frames(GEI.InputLoop.PROCESS)", "return [s.get_state(w.jump), s.to_text(), w.user.process.get_state(w.jump)]"),
            PressedAndPublished);
        yield return Case.Same("InputFrameSnapshot.get_state", "snapshot get_state by name and by id",
            w => { var s = w.User.Process.Capture(); return new[] { StateOf(s.GetState(w.Jump)), StateOf(s.GetState(w.Throttle)) }; },
            "var s: InputFrameSnapshot = w.user.process.capture()\nreturn [s.get_state(\"jump\"), s.get_state(\"throttle\")]", PressedAndPublished);
        yield return Case.Same("InputFrameSnapshot.get_state", "snapshot get_state: an action the capture does not hold",
            w => StateOf(w.User.Process.Capture().GetState(A(w, "elsewhere"))),
            "return w.user.process.capture().get_state(w.elsewhere)", w => { PressedAndPublished(w); w.Add("elsewhere", Make.Action("elsewhere")); });
        yield return Case.Same("InputFrameSnapshot.get_state", "snapshot get_state: an unknown action name",
            w => StateOf(w.User.Process.Capture().GetState(w.User.FindAction(NoAction))),
            $"return w.user.process.capture().get_state(\"{NoAction}\")", PressedAndPublished);
        yield return Case.Same("InputFrameSnapshot.get_state", "snapshot get_state: an object that is not an action",
            w => NoCSharpForm("GetState takes an EnhancedInputAction"), "return w.user.process.capture().get_state(w.game)", PressedAndPublished);
        yield return Case.Same("InputFrameSnapshot.get_actions", "snapshot get_actions: every action, in the user's order",
            w => w.User.Process.Capture().Actions.Select(StateOf).ToList(), "return w.user.process.capture().get_actions()", Kinds);
    }

    // ------------------------------------------------------------------
    //  ContextHandle
    // ------------------------------------------------------------------

    private static void Held(ParityWorld w)
    {
        w.Add("menu_hold", w.User.PushContext(w.Menu));
        w.Add("game_again", w.User.PushContext(w.Game, 5));
        w.Add("game_options", w.User.PushContext(w.Game, null, new ContextOptions { IgnoreHeldSourcesUntilReleased = true }));
    }

    private static ContextHandle H(ParityWorld w, string name) => w.Objects[name].As<ContextHandle>();

    private static readonly string[] HoldMembers = { "ContextHandle.is_active", "ContextHandle.get_context", "ContextHandle.get_conflict", "ContextHandle.get_user" };

    private static object Hold(ContextHandle h) => new object[] { h.IsActive, h.Context, h.Conflict, h.User };

    private static string HoldGd(string h) => $"[{h}.is_active(), {h}.get_context(), {h}.get_conflict(), {h}.get_user()]";

    [CaseSet]
    private static IEnumerable<BehaviorCase> ContextHandles() => ContextHandlesRows().Select(Timed);

    private static IEnumerable<BehaviorCase> ContextHandlesRows()
    {
        foreach (var name in new[] { "menu_hold", "game_again", "game_options" })
            yield return Case.Many(HoldMembers, $"context hold {name}: what it holds and asked for",
                w => Hold(H(w, name)), "return " + HoldGd("w." + name), Held);
        yield return Case.Many(HoldMembers.Append("ContextHandle.release").ToArray(), "context hold release: the context goes, once",
            w => { H(w, "menu_hold").Release(); H(w, "menu_hold").Release(); return Hold(H(w, "menu_hold")); },
            "w.menu_hold.release()\nw.menu_hold.release()\nreturn " + HoldGd("w.menu_hold"), Held, observe: w => w.User.Contexts.ToList());
        yield return Case.Many(new[] { "ContextHandle.release", "ContextHandle.is_active" }, "context hold release: another hold keeps the context",
            w => { H(w, "game_again").Release(); return new[] { H(w, "game_again").IsActive, H(w, "game_options").IsActive }; },
            "w.game_again.release()\nreturn [w.game_again.is_active(), w.game_options.is_active()]", Held, observe: w => w.User.Contexts.ToList());
        yield return Case.Many(new[] { "ContextHandle.is_active", "ContextHandle.release" }, "context hold: removed another way",
            w => { w.User.ForceRemoveContext(w.Menu); var a = H(w, "menu_hold").IsActive; H(w, "menu_hold").Release(); return a; },
            "w.user.force_remove_context(w.menu)\nvar a: bool = w.menu_hold.is_active()\nw.menu_hold.release()\nreturn a", Held,
            observe: w => w.User.Contexts.ToList());
        yield return Case.Many(HoldMembers.Append("ContextHandle.release").ToArray(), "context hold: its user closed",
            w => { w.User.Close(); H(w, "menu_hold").Release(); return Hold(H(w, "menu_hold")); },
            "w.user.close()\nw.menu_hold.release()\nreturn " + HoldGd("w.menu_hold"), Held);
        yield return Case.Many(new[] { "ContextHandle.get_conflict" }, "context hold get_conflict: fixed at the push",
            w => { w.User.SetContextPriority(w.Game, 5); return H(w, "game_again").Conflict; },
            "w.user.set_context_priority(w.game, 5)\nreturn w.game_again.get_conflict()", Held);
        yield return Case.Many(HoldMembers, "context hold made by ContextHandle.new(): holds nothing",
            w => Hold(new ContextHandle()), "return " + HoldGd("ContextHandle.new()"), Held);
    }

    // ------------------------------------------------------------------
    //  ActionSubscription: callbacks, and the handle
    // ------------------------------------------------------------------

    private static readonly ActionEvents Lifecycle = ActionEvents.Started | ActionEvents.Ongoing | ActionEvents.Triggered | ActionEvents.Completed | ActionEvents.Canceled;

    // Press, hold, release; then press and cut off: every kind of event, in order.
    private static void Drive(ParityWorld w)
    {
        w.Press(w.User, Key.Space, true);
        w.Tick();
        w.Press(w.User, Key.Space, false);
        w.Press(w.User, Key.Space, true);
        w.User.ClearInput(InputEndReason.FocusLost);
        w.Tick();
    }

    private const string DriveGd = "w.user.feed(w.space_down)\nw.host.tick(1.0 / 60)\nw.host.tick(1.0 / 60)\nw.user.feed(w.space_up)\nw.host.tick(1.0 / 60)\n"
                                   + "w.user.feed(w.space_down)\nw.host.tick(1.0 / 60)\nw.user.clear_input_with_reason(GEI.EndReason.FOCUS_LOST)\nw.host.tick(1.0 / 60)";

    private static readonly string[] SubscriptionMembers = { "ActionSubscription.is_active", "ActionSubscription.get_action", "ActionSubscription.get_events", "ActionSubscription.get_user" };

    private static object Subscription(ActionSubscription s) => new object[] { s.IsActive, s.Action, s.Events, s.User };

    private static string SubscriptionGd(string s) => $"[{s}.is_active(), {s}.get_action(), {s}.get_events(), {s}.get_user()]";

    [CaseSet]
    private static IEnumerable<BehaviorCase> Subscriptions() => SubscriptionsRows().Select(Timed);

    private static IEnumerable<BehaviorCase> SubscriptionsRows()
    {
        yield return Case.Many(SubscriptionMembers, "subscription: every event with its arguments, as the C# delegate gets them",
            w =>
            {
                var log = new List<object>();
                var s = w.User.On(w.Jump, Lifecycle, e => log.Add(EventOf(e)));
                Drive(w);
                return new object[] { log, Subscription(s) };
            },
            "var log := []\nvar s: ActionSubscription = w.user.on(w.jump, GEI.ActionEvents.ALL, func(e): log.append(e))\n" + DriveGd
            + "\nreturn [log, " + SubscriptionGd("s") + "]", Keys);
        foreach (var (member, events) in new[] { ("on_triggered", ActionEvents.Triggered), ("on_started", ActionEvents.Started), ("on_ongoing", ActionEvents.Ongoing),
                                                ("on_completed", ActionEvents.Completed), ("on_canceled", ActionEvents.Canceled) })
            yield return Case.Many(SubscriptionMembers, $"subscription {member}: called as often as the C# delegate",
                w =>
                {
                    int calls = 0;
                    var s = w.User.On(w.Jump, events, _ => calls++);
                    Drive(w);
                    return new object[] { calls, Subscription(s) };
                },
                $"var calls := [0]\nvar s: ActionSubscription = w.user.{member}(w.jump, func(): calls[0] += 1)\n" + DriveGd + "\nreturn [calls[0], " + SubscriptionGd("s") + "]",
                Keys);
        yield return Case.Many(SubscriptionMembers.Append("ActionSubscription.release").ToArray(), "subscription release: no more calls, once",
            w =>
            {
                int calls = 0;
                var s = w.User.On(w.Jump, ActionEvents.Triggered, _ => calls++);
                w.Press(w.User, Key.Space, true);
                s.Release();
                s.Release();
                w.Tick();
                return new object[] { calls, Subscription(s) };
            },
            "var calls := [0]\nvar s: ActionSubscription = w.user.on_triggered(w.jump, func(): calls[0] += 1)\nw.user.feed(w.space_down)\nw.host.tick(1.0 / 60)\n"
            + "s.release()\ns.release()\nw.host.tick(1.0 / 60)\nreturn [calls[0], " + SubscriptionGd("s") + "]", Keys);
        yield return Case.Many(new[] { "ActionSubscription.is_active", "ActionSubscription.release" }, "subscription: ended by force_unbind_all",
            w => { var s = w.User.On(w.Jump, ActionEvents.Triggered, _ => { }); w.User.ForceUnbindAll(w.Jump); var a = s.IsActive; s.Release(); return a; },
            "var s: ActionSubscription = w.user.on_triggered(w.jump, func(): pass)\nw.user.force_unbind_all(w.jump)\nvar a: bool = s.is_active()\ns.release()\nreturn a", Keys);
        yield return Case.Many(SubscriptionMembers.Append("ActionSubscription.release").ToArray(), "subscription: its user closed",
            w => { var s = w.User.On(w.Jump, ActionEvents.Triggered, _ => { }); w.User.Close(); s.Release(); return Subscription(s); },
            "var s: ActionSubscription = w.user.on_triggered(w.jump, func(): pass)\nw.user.close()\ns.release()\nreturn " + SubscriptionGd("s"), Keys);
        yield return Case.Many(SubscriptionMembers, "subscription made by ActionSubscription.new(): not active",
            w => Subscription(new ActionSubscription()), "return " + SubscriptionGd("ActionSubscription.new()"));
        // Two subscriptions on one action, one released inside the other's callback: the other still gets every call.
        yield return Case.Many(new[] { "ActionSubscription.release", "ActionSubscription.is_active" }, "subscription released from a callback",
            w =>
            {
                var log = new List<string>();
                ActionSubscription second = null;
                w.User.On(w.Jump, ActionEvents.Triggered, _ => { log.Add("first"); second?.Release(); });
                second = w.User.On(w.Jump, ActionEvents.Triggered, _ => log.Add("second"));
                w.Press(w.User, Key.Space, true);
                w.Tick();
                return new object[] { log, second.IsActive };
            },
            "var log := []\nvar holder := [null]\nw.user.on_triggered(w.jump, func():\n\tlog.append(\"first\")\n\tif holder[0] != null: holder[0].release())\n"
            + "holder[0] = w.user.on_triggered(w.jump, func(): log.append(\"second\"))\nw.user.feed(w.space_down)\nw.host.tick(1.0 / 60)\nw.host.tick(1.0 / 60)\n"
            + "return [log, holder[0].is_active()]", Keys);
    }

    // ------------------------------------------------------------------
    //  InjectionHandle
    // ------------------------------------------------------------------

    private static void Injecting(ParityWorld w)
    {
        Kinds(w);
        w.Add("inj", w.User.BeginInjection(w.Throttle, 0.5f));
        w.Add("pose_inj", w.User.BeginInjection(A(w, "head"), ActionValue.FromPose(new InputPose { Position = Vector3.One, Tracking = TrackingFlags.Position })));
        w.Tick();
    }

    private static InjectionHandle I(ParityWorld w, string name = "inj") => w.Objects[name].As<InjectionHandle>();

    private static readonly string[] InjectionMembers = { "InjectionHandle.is_active", "InjectionHandle.get_action", "InjectionHandle.get_value", "InjectionHandle.get_user" };

    private static object Injection(InjectionHandle h) => new object[] { h.IsActive, h.Action, ValueOf(h.Value), h.User };

    private static string InjectionGd(string h) => $"[{h}.is_active(), {h}.get_action(), {h}.get_value(), {h}.get_user()]";

    private static object Throttle(ParityWorld w) => new object[] { StateOf(w.User.GetState(w.Throttle)), w.User.Read<float>(w.Throttle) };

    [CaseSet]
    private static IEnumerable<BehaviorCase> Injections() => InjectionsRows().Select(Timed);

    private static IEnumerable<BehaviorCase> InjectionsRows()
    {
        yield return Case.Many(InjectionMembers, "injection: what it gives", w => Injection(I(w)), "return " + InjectionGd("w.inj"), Injecting, observe: Throttle);
        yield return Case.Many(InjectionMembers, "injection of a pose: what it gives", w => Injection(I(w, "pose_inj")), "return " + InjectionGd("w.pose_inj"), Injecting);
        yield return Case.Same("InjectionHandle.update", "injection update: a number",
            w => { var ok = I(w).Update(0.8f); w.Tick(); return ok; }, "var ok: bool = w.inj.update(0.8)\nw.host.tick(1.0 / 60)\nreturn ok", Injecting, observe: Throttle);
        yield return Case.Same("InjectionHandle.update", "injection update: a Vector2 on an axis",
            w => { var ok = I(w).Update(new Vector2(0.3f, 0.9f)); w.Tick(); return new object[] { ok, ValueOf(I(w).Value) }; },
            "var ok: bool = w.inj.update(Vector2(0.3, 0.9))\nw.host.tick(1.0 / 60)\nreturn [ok, w.inj.get_value()]", Injecting, observe: Throttle);
        yield return Case.Same("InjectionHandle.update", "injection update: a bool",
            w => { var ok = I(w).Update(true); w.Tick(); return ok; }, "var ok: bool = w.inj.update(true)\nw.host.tick(1.0 / 60)\nreturn ok", Injecting, observe: Throttle);
        yield return Case.Same("InjectionHandle.update", "injection update: a pose from a dictionary",
            w => { var ok = I(w, "pose_inj").Update(ActionValue.FromPose(new InputPose { Position = new Vector3(1, 2, 3), Tracking = TrackingFlags.Position })); w.Tick(); return new object[] { ok, PoseOf(w.User.Read(A(w, "head"))) }; },
            "var ok: bool = w.pose_inj.update({\"position\": Vector3(1, 2, 3), \"tracking\": GEI.TrackingFlags.POSITION})\nw.host.tick(1.0 / 60)\nreturn [ok, w.user.get_pose(w.head)]", Injecting);
        yield return Case.Same("InjectionHandle.update", "injection update: plain numbers into a pose",
            w => I(w, "pose_inj").Update(new Vector4(1, 0, 0, 0)), "return w.pose_inj.update(Vector4(1, 0, 0, 0))", Injecting);
        yield return Case.Same("InjectionHandle.update", "injection update: a value of no type it takes",
            w => NoCSharpForm("Update takes an ActionValue, a bool, a number, a vector or a Quaternion"), "return w.inj.update(\"loud\")", Injecting, observe: Throttle);
        yield return Case.Many(new[] { "InjectionHandle.release", "InjectionHandle.update" }, "injection release: the input is let go, once; update is then false",
            w => { I(w).Release(); I(w).Release(); w.Tick(); return new object[] { I(w).Update(0.9f), Injection(I(w)) }; },
            "w.inj.release()\nw.inj.release()\nw.host.tick(1.0 / 60)\nreturn [w.inj.update(0.9), " + InjectionGd("w.inj") + "]", Injecting, observe: Throttle);
        yield return Case.Many(new[] { "InjectionHandle.cancel" }, "injection cancel: cut off with Cleared",
            w => { I(w).Cancel(); w.Tick(); return Injection(I(w)); }, "w.inj.cancel()\nw.host.tick(1.0 / 60)\nreturn " + InjectionGd("w.inj"), Injecting, observe: Throttle);
        yield return Case.Many(new[] { "InjectionHandle.cancel_with_reason" }, "injection cancel_with_reason: by name",
            w => { I(w).Cancel(InputEndReason.FocusLost); w.Tick(); return true; }, "var ok: bool = w.inj.cancel_with_reason(\"FocusLost\")\nw.host.tick(1.0 / 60)\nreturn ok", Injecting, observe: Throttle);
        yield return Case.Many(new[] { "InjectionHandle.cancel_with_reason" }, "injection cancel_with_reason: by number",
            w => { I(w).Cancel(InputEndReason.DeviceDisconnected); w.Tick(); return true; }, "var ok: bool = w.inj.cancel_with_reason(GEI.EndReason.DEVICE_DISCONNECTED)\nw.host.tick(1.0 / 60)\nreturn ok", Injecting, observe: Throttle);
        yield return Case.Many(new[] { "InjectionHandle.cancel_with_reason" }, "injection cancel_with_reason: an undefined number",
            w => { I(w).Cancel((InputEndReason)999); return true; }, "return w.inj.cancel_with_reason(999)", Injecting, observe: Throttle);
        yield return Case.Many(new[] { "InjectionHandle.cancel_with_reason" }, "injection cancel_with_reason: an unknown name",
            w => NoCSharpForm("Cancel takes an InputEndReason"), "return w.inj.cancel_with_reason(\"Bored\")", Injecting, observe: Throttle);
        yield return Case.Many(new[] { "InjectionHandle.cancel_with_reason", "InjectionHandle.cancel" }, "injection cancel after release: nothing more",
            w => { I(w).Release(); I(w).Cancel(InputEndReason.FocusLost); I(w).Cancel(); w.Tick(); return true; },
            "w.inj.release()\nvar ok: bool = w.inj.cancel_with_reason(GEI.EndReason.FOCUS_LOST)\nw.inj.cancel()\nw.host.tick(1.0 / 60)\nreturn ok", Injecting, observe: Throttle);
        yield return Case.Many(InjectionMembers.Append("InjectionHandle.update").ToArray(), "injection: ended by clear_input",
            w => { w.User.ClearInput(); return new object[] { I(w).Update(0.1f), Injection(I(w)) }; },
            "w.user.clear_input()\nreturn [w.inj.update(0.1), " + InjectionGd("w.inj") + "]", Injecting, observe: Throttle);
        yield return Case.Many(InjectionMembers.Append("InjectionHandle.release").ToArray(), "injection: its user closed",
            w => { w.User.Close(); I(w).Release(); return Injection(I(w)); }, "w.user.close()\nw.inj.release()\nreturn " + InjectionGd("w.inj"), Injecting);
        yield return Case.Many(InjectionMembers.Append("InjectionHandle.update").ToArray(), "injection made by InjectionHandle.new(): injects nothing",
            w => { var h = new InjectionHandle(); return new object[] { h.IsActive, h.Action, ValueOf(h.Value), h.User, h.Update(1f) }; },
            "var h := InjectionHandle.new()\nreturn [h.is_active(), h.get_action(), h.get_value(), h.get_user(), h.update(1.0)]");
    }

    // ------------------------------------------------------------------
    //  VirtualControlHandle
    // ------------------------------------------------------------------

    private static void Holding(ParityWorld w)
    {
        var slider = Make.Action("slider", ActionValueKind.Axis2D);
        w.User.PushContext(Make.Context("virtual", Make.Bind(slider, InputSource.ForVirtual("slider"))));
        w.Add("slider", slider);
        w.Add("vc", w.User.HoldVirtualControl("slider", 0.5f));
        w.Add("vc2", w.User.HoldVirtualControl("slider", new Vector2(0.2f, 0.1f)));
        w.Tick();
    }

    private static VirtualControlHandle V(ParityWorld w, string name = "vc") => w.Objects[name].As<VirtualControlHandle>();

    private static readonly string[] VirtualMembers = { "VirtualControlHandle.is_active", "VirtualControlHandle.get_control_name", "VirtualControlHandle.get_value", "VirtualControlHandle.get_user" };

    private static object Virtual(VirtualControlHandle h) => new object[] { h.IsActive, h.ControlName, h.Value, h.User };

    private static string VirtualGd(string h) => $"[{h}.is_active(), {h}.get_control_name(), {h}.get_value(), {h}.get_user()]";

    private static object Slider(ParityWorld w) => StateOf(w.User.GetState(A(w, "slider")));

    [CaseSet]
    private static IEnumerable<BehaviorCase> VirtualControls() => VirtualControlsRows().Select(Timed);

    private static IEnumerable<BehaviorCase> VirtualControlsRows()
    {
        yield return Case.Many(VirtualMembers, "virtual control hold: what it gives", w => Virtual(V(w)), "return " + VirtualGd("w.vc"), Holding, observe: Slider);
        yield return Case.Same("VirtualControlHandle.set_value", "virtual control set_value: a number",
            w => { var ok = V(w).SetValue(0.9f); w.Tick(); return ok; }, "var ok: bool = w.vc.set_value(0.9)\nw.host.tick(1.0 / 60)\nreturn ok", Holding, observe: Slider);
        yield return Case.Same("VirtualControlHandle.set_value", "virtual control set_value: a Vector3",
            w => { var ok = V(w).SetValue(new Vector3(0, 1, 0)); w.Tick(); return new object[] { ok, V(w).Value }; },
            "var ok: bool = w.vc.set_value(Vector3(0, 1, 0))\nw.host.tick(1.0 / 60)\nreturn [ok, w.vc.get_value()]", Holding, observe: Slider);
        yield return Case.Same("VirtualControlHandle.set_value", "virtual control set_value: a Quaternion",
            w => { var ok = V(w).SetValue(Quaternion.FromEuler(new Vector3(0, 1, 0))); return new object[] { ok, V(w).Value }; },
            "var ok: bool = w.vc.set_value(Quaternion.from_euler(Vector3(0, 1, 0)))\nreturn [ok, w.vc.get_value()]", Holding);
        yield return Case.Same("VirtualControlHandle.set_value", "virtual control set_value: a value of no type it takes",
            w => NoCSharpForm("SetValue takes a number, a vector or a Quaternion"), "return w.vc.set_value(\"half\")", Holding, observe: Slider);
        yield return Case.Many(VirtualMembers.Concat(new[] { "VirtualControlHandle.release", "VirtualControlHandle.set_value" }).ToArray(),
            "virtual control release: the other hold stays, once; set_value is then false",
            w => { V(w).Release(); V(w).Release(); w.Tick(); return new object[] { V(w).SetValue(1f), Virtual(V(w)), Virtual(V(w, "vc2")) }; },
            "w.vc.release()\nw.vc.release()\nw.host.tick(1.0 / 60)\nreturn [w.vc.set_value(1.0), " + VirtualGd("w.vc") + ", " + VirtualGd("w.vc2") + "]",
            Holding, observe: Slider);
        yield return Case.Many(new[] { "VirtualControlHandle.cancel" }, "virtual control cancel: the last hold cut off",
            w => { V(w, "vc2").Release(); V(w).Cancel(); w.Tick(); return Virtual(V(w)); },
            "w.vc2.release()\nw.vc.cancel()\nw.host.tick(1.0 / 60)\nreturn " + VirtualGd("w.vc"), Holding, observe: Slider);
        yield return Case.Many(new[] { "VirtualControlHandle.cancel_with_reason" }, "virtual control cancel_with_reason: by name",
            w => { V(w, "vc2").Release(); V(w).Cancel(InputEndReason.FocusLost); w.Tick(); return true; },
            "w.vc2.release()\nvar ok: bool = w.vc.cancel_with_reason(\"focuslost\")\nw.host.tick(1.0 / 60)\nreturn ok", Holding, observe: Slider);
        yield return Case.Many(new[] { "VirtualControlHandle.cancel_with_reason" }, "virtual control cancel_with_reason: an undefined number",
            w => { V(w).Cancel((InputEndReason)999); return true; }, "return w.vc.cancel_with_reason(999)", Holding, observe: Slider);
        yield return Case.Many(new[] { "VirtualControlHandle.cancel_with_reason" }, "virtual control cancel_with_reason: an unknown name",
            w => NoCSharpForm("Cancel takes an InputEndReason"), "return w.vc.cancel_with_reason(\"Bored\")", Holding, observe: Slider);
        yield return Case.Many(VirtualMembers.Append("VirtualControlHandle.set_value").ToArray(), "virtual control: ended by cancel_virtual_control",
            w => { w.User.CancelVirtualControl("slider"); return new object[] { V(w).SetValue(0.3f), Virtual(V(w)), Virtual(V(w, "vc2")) }; },
            "w.user.cancel_virtual_control(\"slider\")\nreturn [w.vc.set_value(0.3), " + VirtualGd("w.vc") + ", " + VirtualGd("w.vc2") + "]", Holding, observe: Slider);
        yield return Case.Many(VirtualMembers.Append("VirtualControlHandle.release").ToArray(), "virtual control: its user closed",
            w => { w.User.Close(); V(w).Release(); return Virtual(V(w)); }, "w.user.close()\nw.vc.release()\nreturn " + VirtualGd("w.vc"), Holding);
        yield return Case.Many(VirtualMembers.Append("VirtualControlHandle.set_value").ToArray(), "virtual control hold made by VirtualControlHandle.new(): holds nothing",
            w => { var h = new VirtualControlHandle(); return new object[] { h.SetValue(1f), Virtual(h) }; },
            "var h := VirtualControlHandle.new()\nreturn [h.set_value(1.0), " + VirtualGd("h") + "]");
    }

    // ------------------------------------------------------------------
    //  InputScope
    // ------------------------------------------------------------------

    private static void Scoped(ParityWorld w)
    {
        Keys(w);
        var slider = Make.Action("slider", ActionValueKind.Axis1D);
        w.User.PushContext(Make.Context("virtual", Make.Bind(slider, InputSource.ForVirtual("slider"))));
        w.Add("slider", slider);
        w.Add("scope", w.User.CreateScope());
        w.Add("rumble", new HapticEffect { Duration = 0.5f });
        w.Add("forever", new HapticEffect { Duration = 0.5f, Loop = true });
    }

    private static InputScope S(ParityWorld w) => w.Objects["scope"].As<InputScope>();

    private static object Scope(ParityWorld w) => new object[] { w.User.Contexts.ToList(), StateOf(w.User.GetState(w.Jump)), StateOf(w.User.GetState(A(w, "slider"))) };

    [CaseSet]
    private static IEnumerable<BehaviorCase> Scopes() => ScopesRows().Select(Timed);

    private static IEnumerable<BehaviorCase> ScopesRows()
    {
        yield return Case.Many(new[] { "InputScope.is_active", "InputScope.get_user" }, "scope: active, its user",
            w => new object[] { S(w).IsActive, S(w).User }, "return [w.scope.is_active(), w.scope.get_user()]", Scoped);
        yield return Case.Many(new[] { "InputScope.on", "InputScope.release" }, "scope on: its subscription ends with it",
            w =>
            {
                var log = new List<object>();
                var s = S(w).On(w.Jump, ActionEvents.Started | ActionEvents.Triggered, e => log.Add(EventOf(e)));
                w.Press(w.User, Key.Space, true);
                S(w).Release();
                w.Tick();
                return new object[] { log, s.IsActive, S(w).IsActive };
            },
            "var log := []\nvar s: ActionSubscription = w.scope.on(w.jump, [\"started\", \"triggered\"], func(e): log.append(e))\nw.user.feed(w.space_down)\n"
            + "w.host.tick(1.0 / 60)\nw.scope.release()\nw.host.tick(1.0 / 60)\nreturn [log, s.is_active(), w.scope.is_active()]", Scoped);
        foreach (var (member, events) in new[] { ("on_triggered", ActionEvents.Triggered), ("on_started", ActionEvents.Started), ("on_ongoing", ActionEvents.Ongoing),
                                                ("on_completed", ActionEvents.Completed), ("on_canceled", ActionEvents.Canceled) })
        {
            Func<InputScope, EnhancedInputAction, Action, ActionSubscription> subscribe = member switch
            {
                "on_triggered" => (s, a, c) => s.OnTriggered(a, c),
                "on_started" => (s, a, c) => s.OnStarted(a, c),
                "on_ongoing" => (s, a, c) => s.OnOngoing(a, c),
                "on_completed" => (s, a, c) => s.OnCompleted(a, c),
                _ => (s, a, c) => s.OnCanceled(a, c),
            };
            yield return Case.Same("InputScope." + member, $"scope {member}: called as the C# callback is, until the scope ends",
                w =>
                {
                    int calls = 0;
                    var s = subscribe(S(w), w.Jump, () => calls++);
                    Drive(w);
                    S(w).Release();
                    Drive(w);
                    return new object[] { calls, s.Events, s.IsActive };
                },
                $"var calls := [0]\nvar s: ActionSubscription = w.scope.{member}(w.jump, func(): calls[0] += 1)\n" + DriveGd + "\nw.scope.release()\n" + DriveGd
                + "\nreturn [calls[0], s.get_events(), s.is_active()]", Scoped);
            yield return Case.Same("InputScope." + member, $"scope {member}: no callable",
                w => subscribe(S(w), w.Jump, null), $"return w.scope.{member}(w.jump, null)", Scoped);
            yield return Case.Same("InputScope." + member, $"scope {member}: an unknown action name",
                w => subscribe(S(w), w.User.FindAction(NoAction), () => { }), $"return w.scope.{member}(\"{NoAction}\", func(): pass)", Scoped);
            yield return Case.Same("InputScope." + member, $"scope {member}: its user closed",
                w => { w.User.Close(); return subscribe(S(w), w.Jump, () => { }); }, $"w.user.close()\nreturn w.scope.{member}(w.jump, func(): pass)", Scoped);
        }
        yield return Case.Same("InputScope.on", "scope on: no callable",
            w => S(w).On(w.Jump, ActionEvents.Triggered, null), "return w.scope.on(w.jump, \"triggered\", null)", Scoped);
        yield return Case.Same("InputScope.on", "scope on: no events",
            w => S(w).On(w.Jump, ActionEvents.None, _ => { }), "return w.scope.on(w.jump, 0, func(e): pass)", Scoped);
        yield return Case.Same("InputScope.on", "scope on: an unknown event name",
            w => NoCSharpForm("events are ActionEvents flags"), "return w.scope.on(w.jump, \"jumped\", func(e): pass)", Scoped);
        yield return Case.Same("InputScope.on", "scope on: an unknown action name",
            w => S(w).On(w.User.FindAction(NoAction), ActionEvents.Triggered, _ => { }), $"return w.scope.on(\"{NoAction}\", \"triggered\", func(e): pass)", Scoped);

        yield return Case.Many(new[] { "InputScope.push_context", "InputScope.release" }, "scope push_context: held until the scope ends",
            w => { var h = S(w).PushContext(w.Menu); var during = w.User.Contexts.ToList(); S(w).Release(); return new object[] { during, h.IsActive }; },
            "var h: ContextHandle = w.scope.push_context(w.menu)\nvar during: Array = w.user.get_contexts()\nw.scope.release()\nreturn [during, h.is_active()]",
            Scoped, observe: Scope);
        yield return Case.Same("InputScope.push_context", "scope push_context: by name",
            w => S(w).PushContext(w.User.FindContext("menu")), "return w.scope.push_context(\"menu\")", Scoped, observe: Scope);
        yield return Case.Same("InputScope.push_context", "scope push_context: an unknown name",
            w => S(w).PushContext(w.User.FindContext("no_such_context")), "return w.scope.push_context(\"no_such_context\")", Scoped, observe: Scope);
        yield return Case.Same("InputScope.push_context", "scope push_context: after the scope ended, released at once",
            w => { S(w).Release(); var h = S(w).PushContext(w.Menu); return h.IsActive; },
            "w.scope.release()\nreturn w.scope.push_context(w.menu).is_active()", Scoped, observe: Scope);
        yield return Case.Same("InputScope.push_context_at", "scope push_context_at: a priority and options",
            w => { var h = S(w).PushContext(w.Menu, 7, new ContextOptions { IgnoreHeldSourcesUntilReleased = true }); return new object[] { h.IsActive, h.Conflict, w.User.GetContextPriority(w.Menu) }; },
            "var h: ContextHandle = w.scope.push_context_at(w.menu, 7, {\"ignore_held_sources_until_released\": true})\nreturn [h.is_active(), h.get_conflict(), w.user.get_context_priority(w.menu)]",
            Scoped, observe: Scope);
        yield return Case.Same("InputScope.push_context_at", "scope push_context_at: joins the active game context, with a conflict",
            w => S(w).PushContext(w.Game, 3).Conflict, "return w.scope.push_context_at(w.game, 3, null).get_conflict()", Scoped, observe: Scope);
        yield return Case.Same("InputScope.push_context_at", "scope push_context_at: a priority that is not a whole number",
            w => NoCSharpForm("the priority is an int?"), "return w.scope.push_context_at(w.menu, 1.5, null)", Scoped, observe: Scope);
        yield return Case.Same("InputScope.push_context_at", "scope push_context_at: its user closed",
            w => { w.User.Close(); return S(w).PushContext(w.Menu, 2); }, "w.user.close()\nreturn w.scope.push_context_at(w.menu, 2, null)", Scoped);

        yield return Case.Many(new[] { "InputScope.begin_injection", "InputScope.release" }, "scope begin_injection: released when the scope ends",
            w => { var h = S(w).BeginInjection(w.Jump, true); w.Tick(); var down = w.User.IsInputDown(w.Jump); S(w).Release(); w.Tick(); return new object[] { down, h.IsActive }; },
            "var h: InjectionHandle = w.scope.begin_injection(w.jump, true)\nw.host.tick(1.0 / 60)\nvar down: bool = w.user.is_input_down(w.jump)\nw.scope.release()\nw.host.tick(1.0 / 60)\nreturn [down, h.is_active()]",
            Scoped, observe: Scope);
        yield return Case.Same("InputScope.begin_injection", "scope begin_injection: an unknown action name",
            w => S(w).BeginInjection(w.User.FindAction(NoAction), true), $"return w.scope.begin_injection(\"{NoAction}\", true)", Scoped, observe: Scope);
        yield return Case.Same("InputScope.begin_injection", "scope begin_injection: a value of no type it takes",
            w => NoCSharpForm("BeginInjection takes an ActionValue, a bool, a number, a vector or a Quaternion"), "return w.scope.begin_injection(w.jump, \"yes\")", Scoped, observe: Scope);
        yield return Case.Same("InputScope.begin_injection", "scope begin_injection: its user closed",
            w => { w.User.Close(); return S(w).BeginInjection(w.Jump, true); }, "w.user.close()\nreturn w.scope.begin_injection(w.jump, true)", Scoped);

        yield return Case.Many(new[] { "InputScope.hold_virtual_control", "InputScope.release" }, "scope hold_virtual_control: released when the scope ends",
            w => { var h = S(w).HoldVirtualControl("slider", 0.75f); w.Tick(); var v = w.User.Read<float>(A(w, "slider")); S(w).Release(); w.Tick(); return new object[] { v, h.IsActive, h.Value }; },
            "var h: VirtualControlHandle = w.scope.hold_virtual_control(\"slider\", 0.75)\nw.host.tick(1.0 / 60)\nvar v: float = w.user.get_float(w.slider)\nw.scope.release()\nw.host.tick(1.0 / 60)\nreturn [v, h.is_active(), h.get_value()]",
            Scoped, observe: Scope);
        yield return Case.Same("InputScope.hold_virtual_control", "scope hold_virtual_control: a value of no type it takes",
            w => NoCSharpForm("HoldVirtualControl takes a number, a vector or a Quaternion"), "return w.scope.hold_virtual_control(\"slider\", \"full\")", Scoped, observe: Scope);
        yield return Case.Same("InputScope.hold_virtual_control", "scope hold_virtual_control: its user closed",
            w => { w.User.Close(); return S(w).HoldVirtualControl("slider", 1f); }, "w.user.close()\nreturn w.scope.hold_virtual_control(\"slider\", 1.0)", Scoped);

        yield return Case.Many(new[] { "InputScope.play_haptic", "InputScope.release" }, "scope play_haptic: a looping effect stops with the scope",
            w => { var h = S(w).PlayHaptic(w.Objects["forever"].As<HapticEffect>(), 0.5f, true); var playing = h?.Playing; S(w).Release(); return new object[] { h != null, playing, h?.Playing, h?.Strength }; },
            "var h: HapticHandle = w.scope.play_haptic(w.forever, 0.5, true)\nvar playing = h.is_playing() if h else null\nw.scope.release()\nreturn [h != null, playing, h.is_playing() if h else null, h.get_strength() if h else null]",
            Scoped);
        yield return Case.Same("InputScope.play_haptic", "scope play_haptic: no effect",
            w => S(w).PlayHaptic(null, 1f, false), "return w.scope.play_haptic(null, 1.0, false)", Scoped);
        yield return Case.Same("InputScope.play_haptic", "scope play_haptic: an effect whose duration is not finite",
            w => S(w).PlayHaptic(new HapticEffect { Duration = float.NaN }, 1f, false), "var e: Resource = w.rumble.duplicate()\ne.Duration = NAN\nreturn w.scope.play_haptic(e, 1.0, false)", Scoped);
        yield return Case.Same("InputScope.play_haptic", "scope play_haptic: its user closed",
            w => { w.User.Close(); return S(w).PlayHaptic(w.Objects["rumble"].As<HapticEffect>(), 1f, false); },
            "w.user.close()\nreturn w.scope.play_haptic(w.rumble, 1.0, false)", Scoped);

        yield return Case.Many(new[] { "InputScope.play_haptic_on", "InputScope.release" }, "scope play_haptic_on: a looping effect on the user's pad stops with the scope",
            w => { var h = S(w).PlayHaptic(w.Pad, w.Objects["forever"].As<HapticEffect>(), 0.5f, true); var playing = h?.Playing; S(w).Release(); return new object[] { h != null, playing, h?.Playing, h?.Strength }; },
            "var h: HapticHandle = w.scope.play_haptic_on(w.pad, w.forever, 0.5, true)\nvar playing = h.is_playing() if h else null\nw.scope.release()\nreturn [h != null, playing, h.is_playing() if h else null, h.get_strength() if h else null]",
            w => { Scoped(w); w.User.SetRoute(InputRoute.ForDevices(w.Pad)); });
        yield return Case.Same("InputScope.play_haptic_on", "scope play_haptic_on: a device that is not the user's",
            w => S(w).PlayHaptic(w.Pad2, w.Objects["rumble"].As<HapticEffect>(), 1f, false), "return w.scope.play_haptic_on(w.pad2, w.rumble, 1.0, false)",
            w => { Scoped(w); w.User.SetRoute(InputRoute.ForDevices(w.Pad)); });
        yield return Case.Same("InputScope.play_haptic_on", "scope play_haptic_on: the keyboard",
            w => S(w).PlayHaptic(w.Keyboard, w.Objects["rumble"].As<HapticEffect>(), 1f, false), "return w.scope.play_haptic_on(w.keyboard, w.rumble, 1.0, false)", Scoped);
        yield return Case.Same("InputScope.play_haptic_on", "scope play_haptic_on: no device",
            w => S(w).PlayHaptic((InputDeviceInfo)null, w.Objects["rumble"].As<HapticEffect>(), 1f, false), "return w.scope.play_haptic_on(null, w.rumble, 1.0, false)", Scoped);
        yield return Case.Same("InputScope.play_haptic_on", "scope play_haptic_on: no effect",
            w => S(w).PlayHaptic(w.Pad, null, 1f, false), "return w.scope.play_haptic_on(w.pad, null, 1.0, false)", Scoped);
        yield return Case.Same("InputScope.play_haptic_on", "scope play_haptic_on: its user closed",
            w => { w.User.Close(); return S(w).PlayHaptic(w.Pad, w.Objects["rumble"].As<HapticEffect>(), 1f, false); },
            "w.user.close()\nreturn w.scope.play_haptic_on(w.pad, w.rumble, 1.0, false)", Scoped);
        yield return Case.Same("InputScope.play_haptic_on", "scope play_haptic_on: a released scope",
            w => { S(w).Release(); return S(w).PlayHaptic(w.Pad, w.Objects["rumble"].As<HapticEffect>(), 1f, false); },
            "w.scope.release()\nreturn w.scope.play_haptic_on(w.pad, w.rumble, 1.0, false)", Scoped);

        yield return Case.Many(new[] { "InputScope.keep", "InputScope.release" }, "scope keep: a context hold, a subscription, an injection and another scope",
            w =>
            {
                var s = S(w);
                var hold = s.Keep(w.User.PushContext(w.Menu));
                var sub = s.Keep(w.User.On(w.Jump, ActionEvents.Triggered, _ => { }));
                var inj = s.Keep(w.User.BeginInjection(w.Fire, true));
                var inner = s.Keep(w.User.CreateScope());
                s.Release();
                return new object[] { hold.IsActive, sub.IsActive, inj.IsActive, inner.IsActive };
            },
            "var s: InputScope = w.scope\nvar hold: ContextHandle = s.keep(w.user.push_context(w.menu))\nvar sub: ActionSubscription = s.keep(w.user.on_triggered(w.jump, func(): pass))\n"
            + "var inj: InjectionHandle = s.keep(w.user.begin_injection(w.fire, true))\nvar inner: InputScope = s.keep(w.user.create_scope(null))\ns.release()\n"
            + "return [hold.is_active(), sub.is_active(), inj.is_active(), inner.is_active()]", Scoped, observe: Scope);
        yield return Case.Same("InputScope.keep", "scope keep: after the scope ended, released at once",
            w => { S(w).Release(); return S(w).Keep(w.User.PushContext(w.Menu)).IsActive; },
            "w.scope.release()\nreturn w.scope.keep(w.user.push_context(w.menu)).is_active()", Scoped, observe: Scope);
        yield return Case.Same("InputScope.keep", "scope keep: null",
            w => S(w).Keep<GodotObject>(null), "return w.scope.keep(null)", Scoped);
        yield return Case.Many(new[] { "InputScope.release", "InputScope.is_active" }, "scope release: twice, and after its user closed",
            w => { S(w).Release(); S(w).Release(); var a = S(w).IsActive; var other = w.User.CreateScope(); w.User.Close(); other.Release(); return new[] { a, other.IsActive }; },
            "w.scope.release()\nw.scope.release()\nvar a: bool = w.scope.is_active()\nvar other: InputScope = w.user.create_scope(null)\nw.user.close()\nother.release()\nreturn [a, other.is_active()]",
            Scoped);
        yield return Case.Many(new[] { "InputScope.is_active", "InputScope.get_user" }, "scope made by InputScope.new(): not active",
            w => { var s = new InputScope(); return new object[] { s.IsActive, s.User }; }, "var s := InputScope.new()\nreturn [s.is_active(), s.get_user()]");
    }

    // ------------------------------------------------------------------
    //  RuleScope: what a GDScript PredicateCondition's callable reads, against a C# predicate's reads at the same step
    // ------------------------------------------------------------------

    // A "probe" action on P whose Condition trigger asks the world's "probe" predicate at every step; P is down, so the
    // trigger asks. The C# side sets the predicate's Evaluator, the script its Callable; one tick asks them.
    private static void Rules(ParityWorld w)
    {
        Kinds(w, held: true);
        var probe = Make.Action("probe");
        var condition = new PredicateCondition { Label = "probe" };
        w.User.PushContext(Make.Context("probing", Make.Bind(probe, Key.P, new ConditionTrigger { Condition = condition })));
        w.User.Settings.SetValue("sensitivity", 0.75);
        w.User.Settings.SetFlag("precision", true);
        w.User.Feed(Rig.KeyEvent(Key.P, true));
        // Space held a few ticks: the jump has been under way and triggered for a while.
        for (int i = 0; i < 4; i++) w.Tick();
        w.Add("probe", condition);
    }

    private static PredicateCondition Probe(ParityWorld w) => w.Objects["probe"].As<PredicateCondition>();

    // Asks the C# predicate once a step for one tick; returns what it read each time.
    private static List<object> AskCSharp(ParityWorld w, Func<ConditionContext, object> read)
    {
        var log = new List<object>();
        Probe(w).Evaluator = ctx => { log.Add(read(ctx)); return true; };
        w.Tick();
        Probe(w).Evaluator = null;
        return log;
    }

    private static string AskGd(string expression)
        => $"var log := []\nw.probe.set_callable(func(s):\n\tlog.append({expression})\n\treturn true)\nw.host.tick(1.0 / 60)\nw.probe.set_callable(null)\nreturn log";

    [CaseSet]
    private static IEnumerable<BehaviorCase> RuleScopes() => RuleScopesRows().Select(Timed);

    private static IEnumerable<BehaviorCase> RuleScopesRows()
    {
        static BehaviorCase Rule(string member, string name, Func<ParityWorld, ConditionContext, object> cs, string gd)
            => Case.Same("RuleScope." + member, "rule scope " + name, w => AskCSharp(w, ctx => cs(w, ctx)), AskGd(gd), Rules);

        yield return Rule("held", "held: a held action", (w, c) => c.IsInputDown(w.Jump), "s.held(\"jump\")");
        yield return Rule("held", "held: an action not held", (w, c) => c.IsInputDown(w.Fire), "s.held(\"fire\")");
        yield return Rule("held", "held: an unknown action", (w, c) => false, $"s.held(\"{NoAction}\")");
        yield return Rule("triggered", "triggered: by name", (w, c) => c.GetPhase(w.Jump) == TriggerPhase.Triggered, "s.triggered(\"jump\")");
        yield return Rule("triggered", "triggered: an axis", (w, c) => c.GetPhase(w.Throttle) == TriggerPhase.Triggered, "s.triggered(\"throttle\")");
        yield return Rule("value", "value: a stick's length", (w, c) => c.Read(w.Move).Magnitude, "s.value(\"move\")");
        yield return Rule("value", "value: an unknown action", (w, c) => 0f, $"s.value(\"{NoAction}\")");
        yield return Rule("axis", "axis: each component, and out of range", (w, c) => new[] { c.Read(w.Move).Raw.X, c.Read(w.Move).Raw.Y, c.Read(w.Move).Raw[3], 0f, 0f },
            "[s.axis(\"move\", 0), s.axis(\"move\", 1), s.axis(\"move\", 3), s.axis(\"move\", 4), s.axis(\"move\", -1)]");
        yield return Rule("option", "option: an Enum action's option", (w, c) => c.Read<string>(A(w, "mode")), "s.option(\"mode\")");
        yield return Rule("option", "option: not an Enum action", (w, c) => string.Empty, "s.option(\"jump\")");
        // A C# predicate has no step-local timing read (ConditionContext has no GetState): the C# side is the state the
        // step published, read after the tick, once per time the predicate was asked.
        static BehaviorCase RuleAfter(string member, string name, Func<ParityWorld, object> cs, string gd)
            => Case.Same("RuleScope." + member, "rule scope " + name,
                w => { int asked = AskCSharp(w, _ => null).Count; var answer = cs(w); return Enumerable.Repeat(answer, asked).ToList(); }, AskGd(gd), Rules);

        yield return RuleAfter("held_for", "held_for: under way", w => w.User.GetState(w.Jump) is { Phase: not TriggerPhase.Idle } s ? s.ElapsedSeconds : 0, "s.held_for(\"jump\")");
        yield return Rule("held_for", "held_for: idle", (w, c) => 0.0, "s.held_for(\"fire\")");
        yield return RuleAfter("triggered_for", "triggered_for: triggered", w => w.User.GetState(w.Jump) is { Phase: TriggerPhase.Triggered } s ? s.TriggeredSeconds : 0, "s.triggered_for(\"jump\")");
        yield return Rule("triggered_for", "triggered_for: not triggered", (w, c) => 0.0, "s.triggered_for(\"fire\")");
        yield return Rule("since_triggered", "since_triggered: triggered, and never", (w, c) => new[] { c.InputTime - c.User.GetState(w.Jump).LastTriggeredTime, double.MaxValue },
            "[s.since_triggered(\"jump\"), s.since_triggered(\"fire\")]");
        yield return Rule("has", "has: statuses of a pen and a pose", (w, c) => new[]
            {
                ActionStatusCondition.Of(A(w, "stylus"), ActionStatus.Eraser).Evaluate(c), ActionStatusCondition.Of(A(w, "stylus"), ActionStatus.Hovering).Evaluate(c),
                ActionStatusCondition.Of(A(w, "head"), ActionStatus.PositionTracked).Evaluate(c), ActionStatusCondition.Of(A(w, "head"), ActionStatus.Tracked).Evaluate(c),
            },
            "[s.has(\"stylus\", \"eraser\"), s.has(\"stylus\", \"hovering\"), s.has(\"head\", \"position_tracked\"), s.has(\"head\", \"tracked\")]");
        yield return Rule("has", "has: an unknown status, and joint_tracked", (w, c) => new[] { false, false }, "[s.has(\"stylus\", \"sparkly\"), s.has(\"hand\", \"joint_tracked\")]");
        yield return Rule("field", "field: a pen's pressure and a pose's position", (w, c) => new[] { c.Read(A(w, "stylus")).GetField(ValueField.Pressure).Length(), c.Read(A(w, "head")).GetField(ValueField.Position).Length(), 0f },
            "[s.field(\"stylus\", \"pressure\"), s.field(\"head\", \"position\"), s.field(\"head\", \"sparkle\")]");
        yield return Rule("field_axis", "field_axis: a pose's height", (w, c) => new[] { c.Read(A(w, "head")).GetField(ValueField.Position)[1], 0f },
            "[s.field_axis(\"head\", \"position\", 1), s.field_axis(\"head\", \"position\", 4)]");
        yield return Rule("joint_tracked", "joint_tracked: a tracked joint and an untracked one",
            (w, c) => new[] { ActionStatusCondition.Of(A(w, "hand"), ActionStatus.JointTracked, "wrist").Evaluate(c), ActionStatusCondition.Of(A(w, "hand"), ActionStatus.JointTracked, "index_tip").Evaluate(c) },
            "[s.joint_tracked(\"hand\", \"wrist\"), s.joint_tracked(\"hand\", \"index_tip\")]");
        yield return Rule("setting", "setting: set, and not set", (w, c) => new[] { c.GetSetting("sensitivity"), c.GetSetting("nothing") }, "[s.setting(\"sensitivity\"), s.setting(\"nothing\")]");
        yield return Rule("flag", "flag: on, and not set", (w, c) => new[] { c.User.Settings.GetFlag("precision"), c.User.Settings.GetFlag("nothing") }, "[s.flag(\"precision\"), s.flag(\"nothing\")]");
        yield return Rule("device", "device: the kind last used", (w, c) => c.User.Prompts.LastDeviceKind.ToString(), "s.device()");
        yield return Rule("family", "family: the controller in use", (w, c) => (c.User.Prompts.CurrentDevice?.Family ?? ControllerFamily.Unknown).ToString(), "s.family()");
        yield return Rule("scheme", "scheme: none active", (w, c) => c.User.ControlSchemes.Active?.Id ?? string.Empty, "s.scheme()");
        yield return Rule("context", "context: active, not active, unknown", (w, c) => new[] { c.User.Contexts.Contains(w.Game), c.User.Contexts.Contains(w.Menu), false },
            "[s.context(\"game\"), s.context(\"menu\"), s.context(\"nowhere\")]");
        yield return Rule("user", "user: the user asked about", (w, c) => c.User, "s.user()");
        yield return Rule("time", "time: the input time", (w, c) => c.InputTime, "s.time()");
    }

    // PredicateCondition.set_callable against the C# Evaluator: the probe action's phase (in the host's state) is the answer.
    [CaseSet]
    private static IEnumerable<BehaviorCase> PredicateCallables()
    {
        yield return Case.Same("PredicateCondition.set_callable", "predicate set_callable: a lambda decides",
            w => { Probe(w).Evaluator = c => c.IsInputDown(w.Jump); w.Tick(); return true; },
            "var ok: bool = w.probe.set_callable(func(s): return s.held(\"jump\"))\nw.host.tick(1.0 / 60)\nreturn ok", Rules);
        yield return Case.Same("PredicateCondition.set_callable", "predicate set_callable: null clears it",
            w => { Probe(w).Evaluator = _ => true; w.Tick(); Probe(w).Evaluator = null; w.Tick(); return true; },
            "w.probe.set_callable(func(s): return true)\nw.host.tick(1.0 / 60)\nvar ok: bool = w.probe.set_callable(null)\nw.host.tick(1.0 / 60)\nreturn ok", Rules);
        yield return Case.Same("PredicateCondition.set_callable", "predicate set_callable: not a callable",
            w => throw new ArgumentException("a C# Evaluator is a function"), "return w.probe.set_callable(42)", Rules);
    }
}
