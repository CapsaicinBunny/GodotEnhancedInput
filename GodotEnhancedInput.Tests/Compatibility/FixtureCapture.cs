using System.Globalization;
using System.Reflection;
using System.Text;
using Godot;

namespace GodotEnhancedInput.Tests.Compatibility;

/// <summary>
/// Writes the compatibility fixtures of the version it is built with: its saved schema
/// (<see cref="SavedSchema"/>), one resource file per saved resource type and one scene per saved node type, every
/// stored property set to a value that is not its default, the values each file holds (values.txt), and one file of
/// each JSON format. tools/compat/capture-fixtures.sh copies this file and <see cref="SavedSchema"/> into the test
/// project of a tagged version and runs <see cref="Capture"/> there, so the fixtures are what that version really saved.
/// </summary>
/// <remarks>
/// Only Godot, reflection and the test helpers every version has (Rig, Make) may be used here: nothing of the plugin's
/// API but the few calls in <see cref="CaptureJson"/>, which every captured version shares.
/// </remarks>
[Collection("Godot")]
public class FixtureCapture
{
    /// <summary>Writes the fixtures into the folder named by GEI_CAPTURE_DIR; does nothing without it.</summary>
    [Fact]
    public void Capture()
    {
        string folder = System.Environment.GetEnvironmentVariable("GEI_CAPTURE_DIR");
        if (!string.IsNullOrEmpty(folder)) CaptureInto(folder);
    }

    /// <summary>Writes the fixtures of the code it runs in into <paramref name="folder"/> (an absolute path).</summary>
    internal static void CaptureInto(string folder)
    {
        System.IO.Directory.CreateDirectory(folder);
        System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "schema.txt"), SavedSchema.Write(SavedSchema.Read()));

        var values = new StringBuilder();
        foreach (var type in SavedSchema.SavedTypes())
        {
            var obj = Filled(type);
            try
            {
                bool node = obj is Node;
                string file = System.IO.Path.Combine(folder, node ? "scenes" : "resources", type.Name + (node ? ".tscn" : ".tres"));
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
                Error saved;
                if (obj is Node n)
                {
                    using var scene = new PackedScene();
                    var packed = scene.Pack(n);
                    saved = packed != Error.Ok ? packed : ResourceSaver.Save(scene, file);
                }
                else saved = ResourceSaver.Save((Resource)obj, file);
                if (saved != Error.Ok)
                {
                    Console.WriteLine($"[FixtureCapture] {type.Name} was not saved: {saved}");
                    continue;
                }
                foreach (var line in SavedValues.Of(obj)) values.Append(type.Name).Append('.').Append(line).Append('\n');
            }
            finally { SavedSchema.Free(obj); }
        }
        System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "values.txt"), values.ToString());
        CaptureScenarios(System.IO.Path.Combine(folder, "scenarios"));
        CaptureJson(System.IO.Path.Combine(folder, "json"));
    }

    /// <summary>A new <paramref name="type"/> as its fixture saves it: every stored property and every exported list filled.</summary>
    internal static GodotObject Filled(Type type)
    {
        var obj = (GodotObject)Activator.CreateInstance(type);
        FillWithValues(obj);
        FillListsStoredWhenNotEmpty(obj);
        return obj;
    }

    // ---- scenarios: resources as a game puts them together ------------------------------------------------------------

    /// <summary>
    /// The resources a game really saves are graphs, not one object each: a configuration holding contexts, their
    /// bindings holding actions (shared with the configuration), sources nesting composites, modifiers and triggers
    /// nesting others, a sequence of nodes. Each scenario is saved as one file with its sub-resources inside, and its
    /// whole tree of values is written beside it (&lt;name&gt;.txt) for <see cref="ReleasedCompatibilityTests"/> to compare.
    /// </summary>
    private static void CaptureScenarios(string folder)
    {
        System.IO.Directory.CreateDirectory(folder);
        foreach (var (name, resource) in Scenarios())
        {
            string file = System.IO.Path.Combine(folder, name + ".tres");
            var saved = ResourceSaver.Save(resource, file);
            if (saved != Error.Ok) throw new InvalidOperationException($"scenario {name} was not saved: {saved}");
            System.IO.File.WriteAllText(System.IO.Path.Combine(folder, name + ".txt"), string.Join("\n", SavedTree.Of(resource)) + "\n");
            System.IO.File.WriteAllText(System.IO.Path.Combine(folder, name + ".shared.txt"), string.Join("\n", SavedTree.Shared(resource)) + "\n");
        }
    }

    internal static IEnumerable<(string Name, Resource Resource)> Scenarios()
    {
        // An action of every value kind, each bound to a virtual control of its name.
        var everyKind = EnhancedInputMappingContext.Create("every_kind");
        var actions = new List<EnhancedInputAction>();
        foreach (ActionValueKind kind in Enum.GetValues<ActionValueKind>())
        {
            var action = kind == ActionValueKind.Enum
                ? EnhancedInputAction.Enum("kind_enum", "walk", "run", "sneak")
                : EnhancedInputAction.Create("kind_" + kind.ToString().ToLowerInvariant(), kind);
            actions.Add(action);
            everyKind.Bindings.Add(ActionBinding.Create(action, InputSource.ForVirtual(action.Name)));
        }

        // A context of bindings that carry modifiers and triggers, nested where they nest.
        var move = EnhancedInputAction.Create("move", ActionValueKind.Axis2D);
        var jump = EnhancedInputAction.Create("jump");
        var fire = EnhancedInputAction.Create("fire");
        var dash = EnhancedInputAction.Create("dash");
        actions.AddRange(new[] { move, jump, fire, dash });
        var keys = InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D);
        var stick = InputSource.ForJoyStick(JoyStickSide.Left);
        var either = new InputSource { Kind = SourceKind.Composite, CompositeMode = CompositeMode.AnyOf };
        either.Parts.Add(keys);
        either.Parts.Add(stick);
        var shifted = new InputSource { Kind = SourceKind.Composite, CompositeMode = CompositeMode.WithModifiers };
        shifted.Parts.Add(InputSource.ForKey(Key.Shift));
        shifted.Parts.Add(either);   // a composite inside a composite
        var gameplay = EnhancedInputMappingContext.Create("gameplay");
        gameplay.DefaultPriority = 5;
        gameplay.Bindings.Add(ActionBinding.Create(move, either, new DeadzoneModifier(), new ScaleModifier { Scale = new Vector3(2, 0.5f, 1) }));
        gameplay.Bindings.Add(ActionBinding.Create(dash, shifted, new HoldTrigger { HoldSeconds = 0.3f, OneShot = true }));
        gameplay.Bindings.Add(ActionBinding.Create(jump, InputSource.ForKey(Key.Space),
            TriggerGroup.Of(TriggerGroupMode.Any, new TapTrigger(), new HoldTrigger { HoldSeconds = 0.8f })));
        var branch = new BranchModifier { Action = dash };
        branch.Then.Add(new NegateModifier());
        branch.Else.Add(new ScaleModifier { Scale = new Vector3(0.5f, 0.5f, 0.5f) });
        gameplay.Bindings.Add(ActionBinding.Create(fire, InputSource.ForMouseButton(MouseButton.Left), branch, new PressedTrigger()));

        // A macro: jump, then fire within half a second, as a sequence trigger on its own action.
        var combo = EnhancedInputAction.Create("combo");
        actions.Add(combo);
        var first = PressNode.Of(jump, ActionStepMoment.Started);
        var second = PressNode.Of(fire, ActionStepMoment.Started);
        second.MaxSeconds = 0.5f;
        var sequence = InputSequence.Chain(first, second);
        sequence.ToleranceSeconds = 0.05f;
        gameplay.Bindings.Add(ActionBinding.Create(combo, InputSource.ForVirtual("combo"), new SequenceTrigger { Sequence = sequence }));

        // A configuration holding all of it, with control schemes and settings.
        var config = new EnhancedInputConfig { Name = "fixture_game", Description = "Every scenario together" };
        foreach (var action in actions) config.Actions.Add(action);
        config.Contexts.Add(everyKind);
        config.Contexts.Add(gameplay);
        config.StartupContexts.Add(gameplay);
        var keyboard = InputControlScheme.Create("keyboard", DeviceKinds.KeyboardMouse, new[] { "kbm" }, DeviceKinds.KeyboardMouse);
        keyboard.SettingDefaults["look_sensitivity"] = 1.5;
        var pad = InputControlScheme.Create("pad", DeviceKinds.Joypad, new[] { "pad" }, DeviceKinds.Joypad);
        config.ControlSchemes.Add(keyboard);
        config.ControlSchemes.Add(pad);
        config.DefaultControlScheme = keyboard;
        config.DefaultSettings["look_sensitivity"] = 1.0;
        config.DefaultSettings["invert_y"] = 0.0;
        yield return ("config", config);
        yield return ("gameplay_context", gameplay);
        yield return ("nested_source", shifted);
        yield return ("stage_lists", StageLists());
    }

    /// <summary>
    /// Every kind of stage list populated, at every level: an action's own modifiers and triggers (left out of a file
    /// while empty, so a new object never shows them), a binding's, composite parts. Elements are shared inside a list
    /// and between owners, in orders that are not palindromes, so a lost reference or a reversed list shows. Conditions
    /// nest in a trigger and cancel a three-step sequence, and values are not the defaults.
    /// </summary>
    internal static EnhancedInputMappingContext StageLists()
    {
        var aim = EnhancedInputAction.Create("aim", ActionValueKind.Axis2D);
        var block = EnhancedInputAction.Create("block");
        var scale = new ScaleModifier { Scale = new Vector3(1.5f, 2.5f, 1) };
        var hold = new HoldTrigger { HoldSeconds = 0.4f, OneShot = true };
        var pressed = new PressedTrigger { ActuationThreshold = 0.3f };
        aim.Modifiers = new() { new DeadzoneModifier { RescaleRadial = false }, scale };
        aim.Triggers = new() { hold, pressed, hold, pressed };

        var stick = InputSource.ForJoyStick(JoyStickSide.Right);
        var withShift = InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.Shift), stick);
        var withCtrl = InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.Ctrl), stick);   // a part both share

        var notBlocking = NotCondition.Of(ActionHeldCondition.Of(block));
        var guard = new ConditionTrigger { Condition = AllOfCondition.Of(notBlocking, ActionHeldCondition.Of(aim)) };
        var steps = InputSequence.Chain(
            PressNode.Of(aim, ActionStepMoment.Started),
            TriggerNode.Of(InputSource.ForKey(Key.E), new PressedTrigger()),
            PressNode.Of(block, ActionStepMoment.Triggered));
        steps.ToleranceSeconds = 0.08f;
        steps.CancelWhen = notBlocking;   // the same condition as the guard's

        var context = EnhancedInputMappingContext.Create("stage_lists");
        context.DefaultPriority = 3;
        var first = ActionBinding.Create(aim, withShift, new NegateModifier(), scale);   // the action's scale modifier too
        first.Triggers = new() { guard, hold };
        context.Bindings.Add(first);
        context.Bindings.Add(ActionBinding.Create(aim, withCtrl, new SwizzleModifier()));
        context.Bindings.Add(ActionBinding.Create(block, InputSource.ForKey(Key.Q), new SequenceTrigger { Sequence = steps }));
        return context;
    }

    /// <summary>
    /// Gives an element to each list that Godot leaves out of a file while it is empty, so the file holds it:
    /// <see cref="FillWithValues"/> sees only what a new object stores. A list that stays unstored with an element in it
    /// is put back as it was.
    /// </summary>
    internal static void FillListsStoredWhenNotEmpty(GodotObject obj)
    {
        var stored = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in SavedSchema.StoredProperties(obj)) stored.Add((string)p["name"]);
        var native = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in ClassDB.ClassGetPropertyList(obj.GetClass())) native.Add((string)p["name"]);
        var lists = new List<Godot.Collections.Dictionary>();
        foreach (var p in obj.GetPropertyList())
        {
            string name = (string)p["name"];
            if (stored.Contains(name) || native.Contains(name) || name == "script" || name.Contains('/')) continue;
            // [Export]ed lists only: the script's other members are registered too but never meant to be saved.
            if ((Variant.Type)(int)p["type"] == Variant.Type.Array
                && obj.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)?.GetCustomAttribute<ExportAttribute>() != null) lists.Add(p);
        }
        foreach (var info in lists)
        {
            string name = (string)info["name"];
            var before = obj.Get(name);
            var value = ValueFor(before, Variant.Type.Array, (PropertyHint)(int)info["hint"], (string)info["hint_string"], name,
                                 SavedSchema.HeldType(obj.GetType(), name));
            if (value.VariantType == Variant.Type.Nil) continue;
            try { obj.Set(name, value); }
            catch (Exception e)
            {
                Console.WriteLine($"[FixtureCapture] {obj.GetType().Name}.{name} kept its default: {e.Message}");
                continue;
            }
            bool nowStored = false;
            foreach (var p in SavedSchema.StoredProperties(obj)) nowStored |= (string)p["name"] == name;
            if (!nowStored) obj.Set(name, before);
        }
    }

    // One file of each JSON format, through the API every captured version has; the formats only written (an input
    // capture, a diagnostics report) from fixed input, so <see cref="SavedJsonFixtureTests"/> can write them again.
    private static void CaptureJson(string folder)
    {
        System.IO.Directory.CreateDirectory(folder);
        void Write(string name, string text) => System.IO.File.WriteAllText(System.IO.Path.Combine(folder, name), text);
        var profile = new InputProfile { Name = "fixture" };
        profile.SetOverride("act_jump", InputSource.ForKey(Key.J));
        profile.SetOverride("act_fire", InputSource.ForMouseButton(MouseButton.Right));
        profile.SetOverride("act_crouch", null);
        profile.SetSetting("look_sensitivity", 1.75);
        profile.SetFlag("invert_y", true);
        profile.Layout = "fx_layout";
        // One override of every kind of source, every stored property set: JSON stores enum members by name (unlike
        // resources, which store numbers), so renaming any member a profile can hold must show up as a fixture that
        // no longer writes back the same.
        foreach (SourceKind kind in Enum.GetValues<SourceKind>())
        {
            var source = new InputSource();
            FillWithValues(source);
            source.Set("Kind", (int)kind);
            source.Set("RawIndex", -1);   // a raw index replaces the named joypad axis or button: keep the names in play
            profile.SetOverride("kind_" + kind.ToString().ToLowerInvariant(), source);
        }
        // A composite override with a composite inside it.
        var inner = new InputSource { Kind = SourceKind.Composite, CompositeMode = CompositeMode.AnyOf };
        inner.Parts.Add(InputSource.ForKeyAxis2D(Key.Up, Key.Down, Key.Left, Key.Right));
        inner.Parts.Add(InputSource.ForJoyStick(JoyStickSide.Right));
        var outer = new InputSource { Kind = SourceKind.Composite, CompositeMode = CompositeMode.WithModifiers };
        outer.Parts.Add(InputSource.ForKey(Key.Ctrl));
        outer.Parts.Add(inner);
        profile.SetOverride("nested_composite", outer);
        Write("profile.json", profile.ToJson());

        var layout = new TouchLayout { Scale = 1.25f, Opacity = 0.6f };
        layout.Rects["jump"] = new Rect2(10, 20, 64, 48);
        layout.Rects["stick"] = new Rect2(-5.5f, 300, 128, 128);
        Write("touch_layout.json", layout.ToJson());

        var jump = Make.Action("jump");
        var move = Make.Action("move", ActionValueKind.Axis2D);
        var context = Make.Context("fixture", Make.Bind(jump, Key.Space), Make.Bind(move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D)));
        // An action of every structured kind, each given a value by an injection (one tick's, or held).
        var kinds = new Dictionary<ActionValueKind, EnhancedInputAction>();
        foreach (ActionValueKind kind in Enum.GetValues<ActionValueKind>())
        {
            var action = kind == ActionValueKind.Enum ? EnhancedInputAction.Enum("kind_enum", "walk", "run", "sneak") : Make.Action("kind_" + kind.ToString().ToLowerInvariant(), kind);
            kinds[kind] = action;
            context.Bindings.Add(Make.Bind(action, InputSource.ForVirtual(action.Name)));
        }
        using var rig = new Rig().Add(context);
        rig.Tick();
        rig.Player.StartRecording();
        rig.Player.StartProfiling();
        rig.Press(Key.Space).Tick().Press(Key.W).Press(Key.D).Tick(2).Release(Key.Space).Tick().Release(Key.W).Tick(1, 0.05);
        rig.Player.SetVirtualControl("kind_axis3d", new Vector3(0.1f, 0.2f, 0.3f));
        foreach (var (kind, value) in StructuredValues()) rig.Player.InjectInput(kinds[kind], value);
        rig.Tick();
        rig.Player.StartInjecting(kinds[ActionValueKind.TouchContact],
            ActionValue.FromTouch(new TouchContact { FingerId = 1, Position = new Vector2(4, 5), Pressure = 0.25f, Phase = ContactPhase.Moved }));
        rig.Tick(2);
        rig.Player.StopInjecting(kinds[ActionValueKind.TouchContact]);
        rig.Player.ClearRawInput(InputEndReason.FocusLost);
        rig.Tick();
        var recording = rig.Player.StopRecording();
        recording.Notes = "fixture";
        Write("recording.json", recording.ToJson());
        Write("profiler_trace.json", rig.Player.StopProfiling().ToJson());
        Write("recording-every-entry.json", EveryEntryRecording().ToJson());

        Write("input_capture.json", CaptureScenario().ToJson());
        Write("diagnostics_report.json", ReportScenario().ToJson());
    }

    // A value of every structured kind but Custom (a custom payload needs a reader the game registers).
    internal static IEnumerable<(ActionValueKind Kind, ActionValue Value)> StructuredValues()
    {
        var hand = new InputSkeleton.Builder(SkeletonLayout.XRHand);
        hand.SetJoint("wrist", new Vector3(0, 1, 0), Quaternion.Identity, TrackingFlags.Position | TrackingFlags.Rotation, 0.02f);
        yield return (ActionValueKind.Pose3D, ActionValue.FromPose(new InputPose
        { Position = new Vector3(0, 1.7f, 0), Rotation = Quaternion.Identity, Tracking = TrackingFlags.Position | TrackingFlags.Rotation }));
        yield return (ActionValueKind.Pose2D, ActionValue.FromPose2D(new InputPose2D { Position = new Vector2(3, 4), Heading = 0.5f, Tracking = TrackingFlags.Position }));
        yield return (ActionValueKind.Ray3D, ActionValue.FromRay(new Vector3(0, 1, 0), new Vector3(0, 0, -1)));
        yield return (ActionValueKind.TouchContact, ActionValue.FromTouch(new TouchContact { FingerId = 2, Position = new Vector2(10, 20), Pressure = 0.5f, Phase = ContactPhase.Began }));
        yield return (ActionValueKind.PenSample, ActionValue.FromPen(new PenSample { Position = new Vector2(5, 6), Pressure = 0.8f, InContact = true, Eraser = true }));
        yield return (ActionValueKind.Skeleton, ActionValue.FromSkeleton(hand.Build()));
        yield return (ActionValueKind.Enum, ActionValue.FromOption(1, actuated: true));
        yield return (ActionValueKind.Integer, ActionValue.FromInt(7));
        yield return (ActionValueKind.Quaternion, new ActionValue(Quaternion.FromEuler(new Vector3(0, 0.5f, 0))));
        yield return (ActionValueKind.Euler, ActionValue.From(ActionValueKind.Euler, new Vector3(0.1f, 0.5f, 0)));
        yield return (ActionValueKind.Axis4D, ActionValue.From(ActionValueKind.Axis4D, new Vector4(0.1f, 0.2f, 0.3f, 0.4f)));
        yield return (ActionValueKind.Axis1D, ActionValue.From(ActionValueKind.Axis1D, new Vector4(0.25f, 0, 0, 0)));
    }

    // A recording holding one entry of every kind, every field it stores set (the fields RecordingFormatCoverageTests
    // checks one by one).
    private static InputRecording EveryEntryRecording()
    {
        var v = new Vector4(0.1f, -0.2f, 0.3f, 0f);
        var w = new Vector4(1f, 2f, 3f, 0f);
        var hand = new InputSkeleton.Builder(SkeletonLayout.XRHand);
        hand.SetJoint("wrist", new Vector3(0, 1, 0), Quaternion.Identity, TrackingFlags.Position | TrackingFlags.Rotation, 0.02f);
        var recording = new InputRecording { Notes = "every entry" };
        var tick = new RecordedTick { Delta = 0.02 };
        tick.Inputs.AddRange(new[]
        {
            new RecordedInput { Kind = RecordedInputKind.Event, Event = new InputEventKey { PhysicalKeycode = Key.A, Keycode = Key.Q, Pressed = true, Location = KeyLocation.Left } },
            new RecordedInput { Kind = RecordedInputKind.Event, Event = new InputEventJoypadMotion { Axis = JoyAxis.TriggerRight, AxisValue = -0.75f, Device = 1 }, Stage = IntakeStage.Unhandled },
            new RecordedInput { Kind = RecordedInputKind.Event, Event = new InputEventScreenDrag { Index = 1, Position = new Vector2(1, 1), Relative = new Vector2(2, 2), Pressure = 0.4f } },
            new RecordedInput { Kind = RecordedInputKind.Virtual, Name = "stick", Value = w },
            new RecordedInput { Kind = RecordedInputKind.VirtualDelta, Name = "wheel", Value = v },
            new RecordedInput { Kind = RecordedInputKind.Inject, Name = "jump", Value = new Vector4(1, 0, 0, 0) },
            new RecordedInput
            {
                Kind = RecordedInputKind.InjectHold, Name = "touch", Value = new Vector4(1, 2, 0, 0), ValueKind = (int)ActionValueKind.TouchContact,
                Lane1 = new Vector4(0, 1, 0, 0), Lane2 = new Vector4(0.5f, 0, 0, 0), Flags = 7, Phase = ContactPhase.Moved, Sequence = 9, SourceId = 11,
            },
            new RecordedInput { Kind = RecordedInputKind.InjectStart, Name = "aim", Value = v },
            new RecordedInput { Kind = RecordedInputKind.InjectStop, Name = "aim" },
            new RecordedInput { Kind = RecordedInputKind.InjectCut, Name = "touch", Reason = InputEndReason.TakenOver },
            new RecordedInput { Kind = RecordedInputKind.DeviceControl, Name = "steering", Device = 2, Value = v, Tracked = true },
            new RecordedInput { Kind = RecordedInputKind.Sensor, Sensor = MotionSensor.Accelerometer, Device = 1, Value = v },
            new RecordedInput { Kind = RecordedInputKind.Cancel, ChannelKind = RawKind.JoyAxis, Code = 5, Device = 3, Name = "n", Reason = InputEndReason.DeviceDisconnected },
            new RecordedInput { Kind = RecordedInputKind.Channel, ChannelKind = RawKind.MouseWheel, Code = 0, Device = -1, Name = "", Value = v },
            new RecordedInput
            {
                Kind = RecordedInputKind.Pose, Name = "aim", Device = 1, Value = v, Lane1 = w, Lane2 = new Vector4(5, 6, 7, 0), Lane3 = new Vector4(8, 9, 10, 0), Flags = 3, Sequence = 42,
            },
            new RecordedInput { Kind = RecordedInputKind.EnumInitial, Name = "gear", ValueKind = 2 },
            new RecordedInput { Kind = RecordedInputKind.Skeleton, Name = "hand", Device = 1, Sequence = 4, Payload = hand.Build() },
            new RecordedInput { Kind = RecordedInputKind.Skeleton, Name = "hand", Device = 1, Sequence = 5 },
            new RecordedInput { Kind = RecordedInputKind.Custom, Name = "glove", Device = 0, Value = v, Lane1 = w, Flags = 1, Sequence = 2 },
            new RecordedInput { Kind = RecordedInputKind.ClearAll, Reason = InputEndReason.FocusLost },
        });
        recording.Ticks.Add(tick);
        return recording;
    }

    /// <summary>An input capture of fixed samples (a button, a stick, a sensor), at fixed moments.</summary>
    internal static InputCapture CaptureScenario()
    {
        var capture = new InputCapture(64);
        capture.Record("pad 0", "a", CaptureKind.Button, 1, "", new Vector3(1, 0, 0), 1_000_000);
        capture.Record("pad 0", "left stick", CaptureKind.Axis, 2, "", new Vector3(0.5f, -0.25f, 0), 1_016_000);
        capture.Record("pad 0", "left stick", CaptureKind.Axis, 2, "", new Vector3(0.75f, -0.5f, 0), 1_033_000);
        capture.Record("pad 0", "a", CaptureKind.Button, 1, "", Vector3.Zero, 1_050_000);
        capture.Record("phone", "accelerometer", CaptureKind.Sensor, 3, "m/s²", new Vector3(0, 9.8f, 0.1f), 1_060_000);
        return capture;
    }

    /// <summary>A diagnostics report with fixed contents: the keyboard and mouse (with their controls), a pad, a user.</summary>
    internal static DiagnosticsReport ReportScenario()
    {
        var report = DiagnosticsReport.Capture();
        report.Devices.RemoveAll(d => d.Kind != InputDeviceKind.KeyboardMouse);   // whatever joypads this machine has
        report.Created = "2026-01-01T00:00:00Z";
        report.Engine = "fixture engine";
        report.OperatingSystem = "fixture os";
        report.PluginVersion = "fixture";
        report.Notes = "fixture";
        report.Devices.Add(new DeviceReportEntry
        {
            Id = "joypad:0", Name = "Fixture Pad", DisplayName = "Fixture Pad", Kind = InputDeviceKind.Joypad, Role = DeviceRole.Gamepad,
            Index = 0, Connected = true, VendorId = 0x054c, ProductId = 0x0ce6, Guid = "fixture-guid", CanVibrate = true, HasLight = true,
        });
        report.Devices[^1].Users.Add("player 1");
        var user = new UserReportEntry { Id = "user:1", Name = "player 1", Route = "devices", Mode = "keyboard", LastDeviceKind = InputDeviceKind.Joypad };
        user.Devices.Add("joypad:0");
        user.Contexts.Add(("gameplay", 5));
        report.Users.Add(user);
        return report;
    }

    // ---- values that are not the defaults -----------------------------------------------------------------------------

    /// <summary>Sets every stored property of <paramref name="obj"/> to a value unlike its default, where one can be made.</summary>
    internal static void FillWithValues(GodotObject obj)
    {
        foreach (var info in SavedSchema.StoredProperties(obj))
        {
            string name = (string)info["name"];
            var value = ValueFor(obj.Get(name), (Variant.Type)(int)info["type"], (PropertyHint)(int)info["hint"], (string)info["hint_string"], name,
                                 SavedSchema.HeldType(obj.GetType(), name));
            if (value.VariantType == Variant.Type.Nil) continue;
            try { obj.Set(name, value); }
            catch (Exception e) { Console.WriteLine($"[FixtureCapture] {obj.GetType().Name}.{name} kept its default: {e.Message}"); }
        }
    }

    private static Variant ValueFor(Variant current, Variant.Type type, PropertyHint hint, string hintString, string name, Type held)
    {
        switch (type)
        {
            case Variant.Type.Bool: return !current.AsBool();
            case Variant.Type.Int:
                if (hint == PropertyHint.Enum)
                {
                    // A name without a number takes the one after the previous name's. A closing "Max" or "SdlMax" (Godot's
                    // JoyAxis and JoyButton end with one) is a count, not a value: the member before it is used.
                    long last = current.AsInt64(), next = 0;
                    foreach (var part in hintString.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var pieces = part.Split(':');
                        long value = pieces.Length > 1 && long.TryParse(pieces[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) ? n : next;
                        next = value + 1;
                        if (!pieces[0].Trim().EndsWith("Max", StringComparison.Ordinal)) last = value;
                    }
                    return last == current.AsInt64() ? current : last;   // the last value listed
                }
                if (hint == PropertyHint.Flags) return current.AsInt64() == 3 ? 1 : 3;
                return Ranged(current.AsInt64() + 3, hint, hintString, current.AsInt64() - 1);
            case Variant.Type.Float:
                return Ranged(current.AsDouble() + 0.25, hint, hintString, current.AsDouble() - 0.25);
            case Variant.Type.String: return "fx_" + name.ToLowerInvariant();
            case Variant.Type.StringName: return new StringName("fx_" + name.ToLowerInvariant());
            case Variant.Type.Vector2: return new Vector2(1.5f, -2f);
            case Variant.Type.Vector2I: return new Vector2I(3, -4);
            case Variant.Type.Vector3: return new Vector3(0.5f, 1.5f, -2.5f);
            case Variant.Type.Vector3I: return new Vector3I(1, 2, 3);
            case Variant.Type.Vector4: return new Vector4(0.25f, 0.5f, 0.75f, 1f);
            case Variant.Type.Rect2: return new Rect2(4, 8, 16, 32);
            case Variant.Type.Color: return new Color(0.2f, 0.4f, 0.6f, 0.8f);
            case Variant.Type.PackedStringArray: return new[] { "fx_a", "fx_b" };
            case Variant.Type.PackedFloat32Array: return new[] { 0.5f, 1.5f };
            case Variant.Type.PackedInt32Array: return new[] { 2, 5 };
            case Variant.Type.PackedVector2Array: return new[] { new Vector2(0, 0.25f), new Vector2(1, 0.75f) };
            case Variant.Type.Object:
                return held != null ? (Variant)Instance(held) : hint == PropertyHint.ResourceType && Instance(hintString) is { } made ? made : default;
            case Variant.Type.Array:
            {
                if (hint != PropertyHint.TypeString && hint != PropertyHint.ArrayType) return default;
                var array = current.AsGodotArray().Duplicate();
                int colon = hintString.LastIndexOf(':');
                string element = colon >= 0 ? hintString[(colon + 1)..] : hintString;
                if (held != null)
                {
                    if (Instance(held) is not { } typed) return default;
                    array.Add(typed);
                }
                else if (element.Length > 0 && Instance(element) is { } item) array.Add(item);
                else if (hintString.StartsWith("4", StringComparison.Ordinal)) array.Add("fx_item");
                else return default;
                return array;
            }
            default: return default;
        }
    }

    // Inside a "min,max[,step]" range when the property has one.
    private static Variant Ranged(double wanted, PropertyHint hint, string hintString, double otherwise)
    {
        if (hint != PropertyHint.Range) return wanted;
        var parts = hintString.Split(',');
        if (parts.Length < 2 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double min)
            || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double max)) return wanted;
        if (wanted >= min && wanted <= max) return wanted;
        if (otherwise >= min && otherwise <= max) return otherwise;
        return (min + max) / 2;
    }

    // A new resource of the C# class: the class itself when a saved type, else its first saved subclass by name.
    private static Resource Instance(Type type)
    {
        if (!typeof(Resource).IsAssignableFrom(type)) return null;
        foreach (var saved in SavedSchema.SavedTypes())
            if (type.IsAssignableFrom(saved)) return (Resource)Activator.CreateInstance(saved);
        return type.Assembly == typeof(Resource).Assembly && !type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null ? Instance(type.Name) : null;
    }

    // A new resource of the named class: a concrete class of the plugin that is or derives from it (the first by
    // name), or an engine class (a Curve with a point, so it is not empty).
    private static Resource Instance(string className)
    {
        Type found = null;
        foreach (var type in SavedSchema.SavedTypes())
            if (typeof(Resource).IsAssignableFrom(type) && (type.Name == className || InheritsFrom(type, className)))
            {
                found = type;
                break;
            }
        if (found != null) return (Resource)Activator.CreateInstance(found);
        if (className == "Curve")
        {
            var curve = new Curve();
            curve.AddPoint(new Vector2(0, 0.1f));
            curve.AddPoint(new Vector2(1, 0.9f));
            return curve;
        }
        return null;
    }

    private static bool InheritsFrom(Type type, string name)
    {
        for (var t = type.BaseType; t != null; t = t.BaseType) if (t.Name == name) return true;
        return false;
    }
}

/// <summary>The stored values of an object as text, one "Property = value" line each, sorted: what values.txt holds.</summary>
internal static class SavedValues
{
    internal static List<string> Of(GodotObject obj)
    {
        var lines = new List<string>();
        foreach (var info in SavedSchema.StoredProperties(obj))
        {
            string name = (string)info["name"];
            lines.Add($"{name} = {Text(obj.Get(name))}");
        }
        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    /// <summary>
    /// A value as text that does not change from one run to the next: an object by its class (a resource's own values
    /// are checked as its own fixture), an array item by item, anything else as Godot writes it.
    /// </summary>
    internal static string Text(Variant value)
    {
        switch (value.VariantType)
        {
            case Variant.Type.Nil: return "null";
            case Variant.Type.Object:
                var obj = value.AsGodotObject();
                return obj == null ? "null" : "<" + ClassOf(obj) + ">";
            case Variant.Type.Array:
                var items = new List<string>();
                foreach (var item in value.AsGodotArray()) items.Add(Text(item));
                return "[" + string.Join(", ", items) + "]";
            case Variant.Type.Dictionary:
                var pairs = new List<string>();
                foreach (var pair in value.AsGodotDictionary()) pairs.Add(Text(pair.Key) + ": " + Text(pair.Value));
                pairs.Sort(StringComparer.Ordinal);
                return "{" + string.Join(", ", pairs) + "}";
            default: return GD.VarToStr(value);
        }
    }

    private static string ClassOf(GodotObject obj)
        => obj.GetType().Assembly == SavedSchema.Plugin ? obj.GetType().Name : obj.GetClass();
}

/// <summary>
/// The whole tree of stored values under a resource, one "path = value" line each: a plugin object's stored properties
/// by name, its sub-resources and the items of its arrays and dictionaries followed down. An object met again on the
/// way down from itself (a cycle) is named, not followed. What a scenario file must still hold once loaded.
/// </summary>
internal static class SavedTree
{
    private const int MaxDepth = 24;

    internal static List<string> Of(GodotObject root)
    {
        var lines = new List<string>();
        Walk(root, "", lines, new List<GodotObject>());
        return lines;
    }

    /// <summary>
    /// The objects of <see cref="Of"/>'s tree that more than one path reaches, one line each: its paths in tree order,
    /// joined by " = ". A shared resource saved once must load as one object again, not as copies.
    /// </summary>
    internal static List<string> Shared(GodotObject root)
    {
        var paths = new Dictionary<GodotObject, List<string>>(ReferenceEqualityComparer.Instance);
        var order = new List<GodotObject>();
        Collect(root, "", paths, order, new List<GodotObject>());
        var lines = new List<string>();
        foreach (var obj in order)
            if (paths[obj].Count > 1) lines.Add(string.Join(" = ", paths[obj]));
        return lines;
    }

    private static void Collect(GodotObject obj, string path, Dictionary<GodotObject, List<string>> paths, List<GodotObject> order, List<GodotObject> above)
    {
        if (above.Contains(obj)) return;
        above.Add(obj);
        try
        {
            var names = new List<string>();
            foreach (var info in SavedSchema.StoredProperties(obj)) names.Add((string)info["name"]);
            names.Sort(StringComparer.Ordinal);
            foreach (var name in names) CollectValue(obj.Get(name), path.Length == 0 ? name : path + "." + name, paths, order, above);
        }
        finally { above.RemoveAt(above.Count - 1); }
    }

    private static void CollectValue(Variant value, string path, Dictionary<GodotObject, List<string>> paths, List<GodotObject> order, List<GodotObject> above)
    {
        switch (value.VariantType)
        {
            case Variant.Type.Object when value.AsGodotObject() is { } obj && obj.GetType().Assembly == SavedSchema.Plugin:
                if (!paths.TryGetValue(obj, out var list))
                {
                    paths[obj] = list = new List<string>();
                    order.Add(obj);
                }
                list.Add(path);
                Collect(obj, path, paths, order, above);
                return;
            case Variant.Type.Array:
            {
                var array = value.AsGodotArray();
                for (int i = 0; i < array.Count; i++) CollectValue(array[i], $"{path}[{i}]", paths, order, above);
                return;
            }
            case Variant.Type.Dictionary:
            {
                var pairs = new List<(string Key, Variant Value)>();
                foreach (var pair in value.AsGodotDictionary()) pairs.Add((SavedValues.Text(pair.Key), pair.Value));
                pairs.Sort((a, b) => StringComparer.Ordinal.Compare(a.Key, b.Key));
                foreach (var (key, item) in pairs) CollectValue(item, $"{path}[{key}]", paths, order, above);
                return;
            }
        }
    }

    private static void Walk(GodotObject obj, string path, List<string> lines, List<GodotObject> above)
    {
        if (above.Count > MaxDepth) throw new InvalidOperationException($"{path}: deeper than {MaxDepth}");
        above.Add(obj);
        try
        {
            var names = new List<string>();
            foreach (var info in SavedSchema.StoredProperties(obj)) names.Add((string)info["name"]);
            names.Sort(StringComparer.Ordinal);
            foreach (var name in names) Value(obj.Get(name), path.Length == 0 ? name : path + "." + name, lines, above);
        }
        finally { above.RemoveAt(above.Count - 1); }
    }

    private static void Value(Variant value, string path, List<string> lines, List<GodotObject> above)
    {
        switch (value.VariantType)
        {
            case Variant.Type.Object when value.AsGodotObject() is { } obj && obj.GetType().Assembly == SavedSchema.Plugin:
                lines.Add($"{path} = <{obj.GetType().Name}>");
                if (above.Contains(obj)) lines.Add($"{path} (cycle: held above)");
                else Walk(obj, path, lines, above);
                return;
            case Variant.Type.Array:
            {
                var array = value.AsGodotArray();
                lines.Add($"{path} = [{array.Count}]");
                for (int i = 0; i < array.Count; i++) Value(array[i], $"{path}[{i}]", lines, above);
                return;
            }
            case Variant.Type.Dictionary:
            {
                var pairs = new List<(string Key, Variant Value)>();
                foreach (var pair in value.AsGodotDictionary()) pairs.Add((SavedValues.Text(pair.Key), pair.Value));
                pairs.Sort((a, b) => StringComparer.Ordinal.Compare(a.Key, b.Key));
                lines.Add($"{path} = {{{pairs.Count}}}");
                foreach (var (key, item) in pairs) Value(item, $"{path}[{key}]", lines, above);
                return;
            }
            default:
                lines.Add($"{path} = {SavedValues.Text(value)}");
                return;
        }
    }
}
