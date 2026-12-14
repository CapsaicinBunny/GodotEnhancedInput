using Godot;

namespace GodotEnhancedInput.Tests.Api.Behavior;

// The GDScript forms of members whose C# type cannot cross (GdscriptMemberParityTests.Renamed): a profile as JSON
// text, a haptics output as an object of the script's, backends by kind, the hardware monitor's report, a capture's
// result, and TouchLayoutRoot's methods. Each row does the C# member's work from C# and compares.
public static partial class BehaviorCases
{
    [CaseSet]
    private static IEnumerable<BehaviorCase> CSharpOnlyForms()
        => CSharpOnlyRows.Profiles().Concat(CSharpOnlyRows.HapticsOutput()).Concat(CSharpOnlyRows.Backends())
            .Concat(CSharpOnlyRows.Monitor()).Concat(CSharpOnlyRows.CaptureResult()).Concat(CSharpOnlyRows.TouchRoot());
}

// Helpers of the rows above, kept out of BehaviorCases so their names never meet another area's.
internal static class CSharpOnlyRows
{
    private static T Obj<T>(ParityWorld w, string name) where T : GodotObject => (T)w.Objects[name].AsGodotObject();

    private static object Throws(string why) => throw new ArgumentException(why);

    // ------------------------------------------------------------------
    //  profiles: get_current_json / set_current_json (Current)
    // ------------------------------------------------------------------

    // jump_key (Space) is rebindable; the user rebinds it to X, the other user to K (its profile as w.json).
    private static void Rebound(ParityWorld w)
    {
        w.Game.Bindings[0].Rebindable("jump_key", "Jump", "Keyboard");
        w.Tick();
        w.User.Rebinding.Rebind("jump_key", InputSourcePath.Parse("key:x"));
        w.Other.Rebinding.Rebind("jump_key", InputSourcePath.Parse("key:k"));
        w.Tick();
        w.Add("json", w.Other.Profiles.Current.ToJson());
    }

    private static object Profile(ParityWorld w)
        => new object[] { w.User.Profiles.Current?.ToJson() ?? "", w.User.Rebinding.GetSlot("jump_key")?.CurrentSource?.ToString() ?? "" };

    internal static IEnumerable<BehaviorCase> Profiles()
    {
        const string P = "InputUserProfiles.";
        yield return Case.Same(P + "get_current_json", "profiles.get_current_json after a rebind",
            w => w.User.Profiles.Current.ToJson(), "return w.user.profiles.get_current_json()", Rebound);
        yield return Case.Same(P + "get_current_json", "profiles.get_current_json on a closed user",
            w => w.User.Profiles.Current == null ? "" : "a profile",
            "return w.user.profiles.get_current_json()", w => { Rebound(w); w.User.Close(); });
        yield return Case.Same(P + "set_current_json", "profiles.set_current_json of another user's profile",
            w =>
            {
                var profile = InputProfile.FromJson(w.Objects["json"].AsString(), null, out var status);
                w.User.Profiles.Current = profile;
                return status;
            },
            "return w.user.profiles.set_current_json(w.json)", Rebound, observe: Profile);
        yield return Case.Same(P + "set_current_json", "profiles.set_current_json round trip of its own text",
            w =>
            {
                var profile = InputProfile.FromJson(w.User.Profiles.Current.ToJson(), null, out var status);
                w.User.Profiles.Current = profile;
                return status;
            },
            "return w.user.profiles.set_current_json(w.user.profiles.get_current_json())", Rebound, observe: Profile);
        yield return Case.Same(P + "set_current_json", "profiles.set_current_json of text that is not a profile keeps the current one",
            w =>
            {
                var profile = InputProfile.FromJson("{\"nope\": 1}", null, out var status);
                if (profile != null) w.User.Profiles.Current = profile;
                return status;
            },
            "return w.user.profiles.set_current_json(\"{\\\"nope\\\": 1}\")", Rebound, observe: Profile);
        yield return Case.Same(P + "set_current_json", "profiles.set_current_json of empty text",
            w =>
            {
                var profile = InputProfile.FromJson("", null, out var status);
                if (profile != null) w.User.Profiles.Current = profile;
                return status;
            },
            "return w.user.profiles.set_current_json(\"\")", Rebound, observe: Profile);
        yield return Case.Same(P + "set_current_json", "profiles.set_current_json on a closed user",
            w =>
            {
                w.User.Profiles.Current = InputProfile.FromJson(w.Objects["json"].AsString());
                return 1;
            },
            "return w.user.profiles.set_current_json(w.json)", w => { Rebound(w); w.User.Close(); }, observe: Profile);
    }

    // ------------------------------------------------------------------
    //  haptics: set_output / get_output (Output)
    // ------------------------------------------------------------------

    // What a C# output receives, as the same arrays the script's output below records.
    private class CsOutput : IHapticsOutput
    {
        public readonly Godot.Collections.Array Calls = new();
        protected void Add(params Variant[] call) => Calls.Add(new Godot.Collections.Array(call));
        public void StartJoypad(int device, float weak, float strong, float seconds) => Add("start_joypad", device, weak, strong, seconds);
        public void StopJoypad(int device) => Add("stop_joypad", device);
        public void SetJoypadLight(int device, Color color) => Add("set_joypad_light", device, color);
        public void VibrateHandheld(int milliseconds, float amplitude) => Add("vibrate_handheld", milliseconds, amplitude);
        public void StartTriggers(int device, float left, float right, float seconds) => Add("start_triggers", device, left, right, seconds);
    }

    // A C# output that also drives adaptive triggers and force feedback.
    private sealed class CsFullOutput : CsOutput, IAdaptiveTriggerOutput, IForceFeedbackOutput
    {
        public void SetTriggerResistance(int device, TriggerSide side, TriggerResistance r)
            => Add("set_trigger_resistance", device, (int)side, new Godot.Collections.Dictionary
            {
                ["mode"] = (int)r.Mode, ["start"] = r.Start, ["end"] = r.End, ["strength"] = r.Strength, ["frequency"] = r.Frequency,
            });

        public void SetForceFeedback(int device, ForceFeedback f)
            => Add("set_force_feedback", device, new Godot.Collections.Dictionary
            {
                ["constant"] = f.Constant, ["spring"] = f.Spring, ["damper"] = f.Damper, ["friction"] = f.Friction, ["center"] = f.Center, ["jolt"] = f.Jolt,
            });
    }

    // The script outputs a game would write: the four required methods, and the full one with the optional three.
    private const string ScriptOutputBase = """
        extends RefCounted
        var calls: Array = []
        func start_joypad(device: int, weak: float, strong: float, seconds: float) -> void:
            calls.append(["start_joypad", device, weak, strong, seconds])
        func stop_joypad(device: int) -> void:
            calls.append(["stop_joypad", device])
        func set_joypad_light(device: int, color: Color) -> void:
            calls.append(["set_joypad_light", device, color])
        func vibrate_handheld(milliseconds: int, amplitude: float) -> void:
            calls.append(["vibrate_handheld", milliseconds, amplitude])
        """;

    private const string ScriptOutputExtra = """

        func start_triggers(device: int, left: float, right: float, seconds: float) -> void:
            calls.append(["start_triggers", device, left, right, seconds])
        func set_trigger_resistance(device: int, side: int, resistance: Dictionary) -> void:
            calls.append(["set_trigger_resistance", device, side, resistance])
        func set_force_feedback(device: int, force: Dictionary) -> void:
            calls.append(["set_force_feedback", device, force])
        """;

    private static GDScript Compile(string source)
    {
        var script = new GDScript { SourceCode = source };
        if (script.Reload() != Error.Ok) throw new InvalidOperationException("the output script did not compile");
        return script;
    }

    // The user drives a DualSense (index 2: motors, light, adaptive triggers); w.basic_output and w.full_output are the
    // script outputs' classes, w.not_an_output an object without their methods.
    private static void Haptic(ParityWorld w)
    {
        w.Host.NotifyJoypadConnection(2, true, "guid-ds", "serial-ds", "DualSense Wireless Controller");
        w.User.SetRoute(InputRoute.ForDevices(w.Host.GetJoypadDevice(2)));
        w.Add("basic_output", Compile(ScriptOutputBase)).Add("full_output", Compile(ScriptOutputBase + ScriptOutputExtra))
            .Add("not_an_output", Compile("extends RefCounted\nfunc start_joypad(a, b, c, d) -> void:\n\tpass\n"));
        w.Tick();
    }

    // What the user's effects send, in both languages: a rumble, a light, trigger resistance, force feedback, a
    // handheld vibration, then stop_all.
    private static object Drive(ParityWorld w)
    {
        var h = w.User.Haptics;
        h.Rumble(0.25f, 0.5f, 1f);
        w.Tick();
        h.SetLight(new Color(1, 0, 0));
        h.SetTriggerResistance(TriggerSide.Right, TriggerResistance.Weapon(0.2f, 0.6f, 0.8f));
        h.SetForceFeedback(ForceFeedback.Centering(0.4f, 0.1f));
        h.VibrateHandheld(50, 0.5f);
        h.StopAll();
        w.Tick();
        return Case.Void;
    }

    private const string DriveGd = """
        var h = w.user.haptics
        h.rumble(0.25, 0.5, 1.0)
        w.host.tick(1.0 / 60)
        h.set_light(Color(1, 0, 0))
        h.set_trigger_resistance(GEI.TriggerSide.RIGHT, {"mode": GEI.TriggerResistanceMode.WEAPON, "start": 0.2, "end": 0.6, "strength": 0.8})
        h.set_force_feedback({"spring": 0.4, "damper": 0.1})
        h.vibrate_handheld(50, 0.5)
        h.stop_all()
        w.host.tick(1.0 / 60)
        """;

    private static string OutputName(ParityWorld w) => w.User.Haptics.Output?.GetType().Name switch
    {
        null => "none",
        nameof(GodotHapticsOutput) => "godot",
        _ => "other",
    };

    internal static IEnumerable<BehaviorCase> HapticsOutput()
    {
        const string H = "InputUserHaptics.";
        yield return Case.Same(H + "set_output", "haptics.set_output receives what a C# output with triggers and forces receives",
            w =>
            {
                var output = new CsFullOutput();
                w.User.Haptics.Output = output;
                Drive(w);
                return new object[] { true, output.Calls };
            },
            "var out = w.full_output.new()\nvar ok = w.user.haptics.set_output(out)\n" + DriveGd + "\nreturn [ok, out.calls]", Haptic);
        yield return Case.Same(H + "set_output", "haptics.set_output without the optional methods receives what a plain C# output receives",
            w =>
            {
                var output = new CsOutput();
                w.User.Haptics.Output = output;
                Drive(w);
                return new object[] { true, output.Calls };
            },
            "var out = w.basic_output.new()\nvar ok = w.user.haptics.set_output(out)\n" + DriveGd + "\nreturn [ok, out.calls]", Haptic);
        yield return Case.Same(H + "set_output", "haptics.set_output, the results of the commands",
            w =>
            {
                var h = w.User.Haptics;
                h.Output = new CsOutput();
                return new object[] { h.SetLight(new Color(0, 1, 0)), h.SetTriggerResistance(TriggerSide.Left, TriggerResistance.Feedback(0.1f, 0.5f)) };
            },
            "w.user.haptics.set_output(w.basic_output.new())\nreturn [w.user.haptics.set_light(Color(0, 1, 0)), w.user.haptics.set_trigger_resistance(GEI.TriggerSide.LEFT, {\"mode\": GEI.TriggerResistanceMode.FEEDBACK, \"start\": 0.1, \"end\": 1.0, \"strength\": 0.5})]",
            Haptic);
        yield return Case.Same(H + "set_output", "haptics.set_output(null) goes back to Godot's joypad vibration",
            w =>
            {
                w.User.Haptics.Output = new GodotHapticsOutput();
                return true;
            },
            "return w.user.haptics.set_output(null)", w => { Haptic(w); w.User.Haptics.Output = new CsOutput(); }, observe: OutputName);
        yield return Case.Same(H + "set_output", "haptics.set_output of an object without the output's methods",
            w => Throws("not an IHapticsOutput: C# does not compile it"),
            "return w.user.haptics.set_output(w.not_an_output.new())", Haptic, observe: OutputName);
        yield return Case.Same(H + "set_output", "haptics.set_output on a closed user",
            w =>
            {
                w.User.Haptics.Output = new CsOutput();
                return true;
            },
            "return w.user.haptics.set_output(w.basic_output.new())", w => { Haptic(w); w.User.Close(); }, observe: OutputName);
        yield return Case.Same(H + "get_output", "haptics.get_output is the object set_output took",
            w =>
            {
                var output = new CsOutput();
                w.User.Haptics.Output = output;
                return ReferenceEquals(w.User.Haptics.Output, output);
            },
            "var out = w.basic_output.new()\nw.user.haptics.set_output(out)\nreturn w.user.haptics.get_output() == out", Haptic);
        // C#'s Output is then Godot's output, which a script cannot hold: get_output() answers null.
        yield return Case.Same(H + "get_output", "haptics.get_output of the default output",
            w => w.User.Haptics.Output is GodotHapticsOutput ? null : "another output", "return w.user.haptics.get_output()", Haptic);
        yield return Case.Same(H + "get_output", "haptics.get_output on a closed user",
            w => w.User.Haptics.Output, "return w.user.haptics.get_output()", w => { Haptic(w); w.User.Close(); });
    }

    // ------------------------------------------------------------------
    //  host: add_backend / remove_backend / get_backends (AddBackend, RemoveBackend, Backends)
    // ------------------------------------------------------------------

    private static object Backends(ParityWorld w) => w.Host.Backends.Select(b => b.Name).ToList();

    // XR only: attaching a MIDI backend opens the system's MIDI inputs, which crashes this headless test host.
    private static void WithXr(ParityWorld w)
    {
        w.Host.AddBackend(new XRInputBackend());
        w.Tick();
    }

    internal static IEnumerable<BehaviorCase> Backends()
    {
        const string E = "EnhancedInput.";
        yield return Case.Same(E + "add_backend", "add_backend(\"xr\")",
            w => Case.Do(() => w.Host.AddBackend(new XRInputBackend())) == Case.Void, "return w.host.add_backend(\"xr\")", observe: Backends);
        yield return Case.Same(E + "add_backend", "add_backend twice adds another, as AddBackend of a new one does",
            w => Case.Do(() => w.Host.AddBackend(new XRInputBackend())) == Case.Void, "return w.host.add_backend(\"xr\")", WithXr, observe: Backends);
        yield return Case.Same(E + "add_backend", "add_backend of an unknown kind",
            w => Throws("C# names a backend by its class"), "return w.host.add_backend(\"nope\")", observe: Backends);
        yield return Case.Same(E + "add_backend", "add_backend of an empty kind",
            w => Throws("C# names a backend by its class"), "return w.host.add_backend(\"\")", observe: Backends);
        yield return Case.Same(E + "add_backend", "add_backend is case-sensitive, as source paths are",
            w => Throws("C# names a backend by its class"), "return w.host.add_backend(\"XR\")", observe: Backends);
        yield return Case.Same(E + "remove_backend", "remove_backend(\"xr\") removes every XR backend",
            w =>
            {
                var xr = w.Host.Backends.OfType<XRInputBackend>().ToList();
                foreach (var b in xr) w.Host.RemoveBackend(b);
                return xr.Count > 0;
            },
            "return w.host.remove_backend(\"xr\")", w => { WithXr(w); WithXr(w); }, observe: Backends);
        yield return Case.Same(E + "remove_backend", "remove_backend of a kind not added",
            w =>
            {
                var midi = w.Host.Backends.OfType<MidiInputBackend>().ToList();
                foreach (var b in midi) w.Host.RemoveBackend(b);
                return midi.Count > 0;
            },
            "return w.host.remove_backend(\"midi\")", WithXr, observe: Backends);
        yield return Case.Same(E + "remove_backend", "remove_backend of an unknown kind",
            w => Throws("C# names a backend by its class"), "return w.host.remove_backend(\"nope\")", WithXr, observe: Backends);
        yield return Case.Same(E + "get_backends", "get_backends with two added",
            w => w.Host.Backends.Select(b => b.Name).ToList(), "return w.host.get_backends()", w => { WithXr(w); WithXr(w); });
        yield return Case.Same(E + "get_backends", "get_backends with none added",
            w => w.Host.Backends.Select(b => b.Name).ToList(), "return w.host.get_backends()");
    }

    // ------------------------------------------------------------------
    //  diagnostics: get_hardware_monitor_text (HardwareMonitor)
    // ------------------------------------------------------------------

    internal static IEnumerable<BehaviorCase> Monitor()
    {
        const string D = "InputUserDiagnostics.";
        static void Monitoring(ParityWorld w)
        {
            w.User.Diagnostics.StartHardwareMonitor();
            foreach (var x in new[] { 0.2f, 0.9f, -0.5f, 0.05f })
            {
                w.User.Feed(new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.LeftX, AxisValue = x });
                w.User.Feed(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = x > 0 });
                w.Tick();
            }
            w.Press(w.User, Key.Space, true);
        }

        // The measured arrival rates are wall-clock rates, different in every run: both sides compare the text without them.
        yield return Case.Same(D + "get_hardware_monitor_text", "diagnostics.get_hardware_monitor_text while it measures",
            w => System.Text.RegularExpressions.Regex.Replace(w.User.Diagnostics.HardwareMonitor.ToText(), "[0-9.]+/s measured", "N/s measured"),
            "var text = w.user.diagnostics.get_hardware_monitor_text()\nreturn RegEx.create_from_string(\"[0-9.]+/s measured\").sub(text, \"N/s measured\", true)",
            Monitoring);
        yield return Case.Same(D + "get_hardware_monitor_text", "diagnostics.get_hardware_monitor_text while none runs",
            w => w.User.Diagnostics.HardwareMonitor == null ? "" : "a monitor", "return w.user.diagnostics.get_hardware_monitor_text()");
        yield return Case.Same(D + "get_hardware_monitor_text", "diagnostics.get_hardware_monitor_text on a closed user",
            w => w.User.Diagnostics.HardwareMonitor == null ? "" : "a monitor", "return w.user.diagnostics.get_hardware_monitor_text()",
            w => { Monitoring(w); w.User.Close(); });
    }

    // ------------------------------------------------------------------
    //  RebindCapture.get_result (Result)
    // ------------------------------------------------------------------

    // The fields of a rebind result, by the names rebind's dictionary uses.
    private static object Fields(RebindResult r) => r == null ? null : new Godot.Collections.Dictionary
    {
        ["id"] = r.Id, ["applied"] = r.Applied, ["source"] = r.Source, ["previous_source"] = r.PreviousSource,
        ["conflicts"] = new Godot.Collections.Array(r.Conflicts.Select(c => (Variant)new Godot.Collections.Dictionary
        {
            ["action"] = c.Action, ["context"] = c.Context, ["binding"] = c.Binding, ["source"] = c.Source, ["rebind_id"] = c.RebindId ?? "",
        })),
        ["changed_slots"] = r.ChangedSlots.ToArray(), ["failure_reason"] = r.FailureReason ?? "",
    };

    private static void Slots(ParityWorld w)
    {
        w.Game.Bindings[0].Rebindable("jump_key", "Jump", "Keyboard");
        w.Game.Bindings[2].Rebindable("fire_key");
        w.Tick();
    }

    private static void Captured(ParityWorld w, string id, Key key, CaptureOptions options = null)
    {
        Slots(w);
        w.Add("capture", w.User.Rebinding.BeginCapture(id, options));
        w.Tick();
        w.User.Feed(Rig.KeyEvent(key, true));
        w.Tick();
        w.User.Feed(Rig.KeyEvent(key, false));
        w.Tick();
    }

    internal static IEnumerable<BehaviorCase> CaptureResult()
    {
        const string R = "RebindCapture.get_result";
        yield return Case.Same(R, "capture.get_result of a captured press",
            w => Fields(Obj<RebindCapture>(w, "capture").Result), "return w.capture.get_result()", w => Captured(w, "jump_key", Key.J));
        yield return Case.Same(R, "capture.get_result of a press refused by a conflict",
            w => Fields(Obj<RebindCapture>(w, "capture").Result), "return w.capture.get_result()", w => Captured(w, "fire_key", Key.Space));
        yield return Case.Same(R, "capture.get_result of a press that swapped on a conflict",
            w => Fields(Obj<RebindCapture>(w, "capture").Result), "return w.capture.get_result()",
            w => Captured(w, "fire_key", Key.Space, new CaptureOptions { ConflictPolicy = RebindConflictPolicy.Swap }));
        yield return Case.Same(R, "capture.get_result while it waits",
            w => Fields(Obj<RebindCapture>(w, "capture").Result), "return w.capture.get_result()",
            w => { Slots(w); w.Add("capture", w.User.Rebinding.BeginCapture("jump_key")); w.Tick(); });
        yield return Case.Same(R, "capture.get_result of a canceled capture",
            w => Fields(Obj<RebindCapture>(w, "capture").Result), "return w.capture.get_result()",
            w => { Slots(w); var c = w.User.Rebinding.BeginCapture("jump_key"); c.Cancel(); w.Add("capture", c); w.Tick(); });
        yield return Case.Same(R, "capture.get_result after the user closed",
            w => Fields(Obj<RebindCapture>(w, "capture").Result), "return w.capture.get_result()",
            w => { Captured(w, "jump_key", Key.J); w.User.Close(); });
    }

    // ------------------------------------------------------------------
    //  TouchLayoutRoot: controls / apply / capture / handle_edit_event
    // ------------------------------------------------------------------

    // A 200×100 root in the tree with two buttons, a (at 10,10, 40×20) and b (at 100,50, 20×20), as w.touch_root.
    private static void Touch(ParityWorld w)
    {
        var root = w.Own(new TouchLayoutRoot { Name = "touch_root" });
        ((SceneTree)Engine.GetMainLoop()).Root.AddChild(root);
        root.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        root.Position = Vector2.Zero;
        root.Size = new Vector2(200, 100);
        foreach (var (name, at, size) in new[] { ("a", new Vector2(10, 10), new Vector2(40, 20)), ("b", new Vector2(100, 50), new Vector2(20, 20)) })
        {
            var button = new VirtualButton { Name = name, KeepInSafeArea = false };
            root.AddChild(button);
            button.Position = at;
            button.Size = size;
        }
        w.Add("touch_root", root).Add("not_a_control", new Node { Name = "plain" });
        w.Own(w.Objects["not_a_control"].As<Node>());
        root.AddChild(w.Objects["not_a_control"].As<Node>());
    }

    private static void TouchLaidOut(ParityWorld w)
    {
        Touch(w);
        var layout = new TouchLayout { Scale = 1f, Opacity = 0.5f };
        layout.Rects["a"] = new Rect2(0.5f, 0.5f, 0.25f, 0.25f);
        Obj<TouchLayoutRoot>(w, "touch_root").Layout = layout;
    }

    private static void TouchEditing(ParityWorld w)
    {
        Touch(w);
        Obj<TouchLayoutRoot>(w, "touch_root").EditMode = true;
        w.Add("press_on_a", new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(20, 15) })
            .Add("press_on_nothing", new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(190, 5) })
            .Add("drag", new InputEventMouseMotion { Relative = new Vector2(30, 5) })
            .Add("release", new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = new Vector2(50, 20) });
    }

    private static object Placement(ParityWorld w)
    {
        var root = Obj<TouchLayoutRoot>(w, "touch_root");
        return new object[]
        {
            root.Controls().Select(c => new object[] { c.Name.ToString(), c.Position, c.Size, c.Modulate.A }).ToList(),
            root.Layout == null ? null : root.Layout.Rects.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => new object[] { r.Key, r.Value }).ToList(),
        };
    }

    internal static IEnumerable<BehaviorCase> TouchRoot()
    {
        const string T = "TouchLayoutRoot.";
        yield return Case.Same(T + "controls", "touch_root.controls lists its touch controls only",
            w => Obj<TouchLayoutRoot>(w, "touch_root").Controls().Select(c => c.Name.ToString()).ToList(),
            "var names = []\nfor c in w.touch_root.controls():\n\tnames.append(String(c.name))\nreturn names", Touch);
        yield return Case.Same(T + "apply", "touch_root.apply places what its layout names",
            w => Case.Do(() => Obj<TouchLayoutRoot>(w, "touch_root").Apply()), "return w.touch_root.apply()", TouchLaidOut, observe: Placement);
        yield return Case.Same(T + "apply", "touch_root.apply without a layout",
            w => Case.Do(() => Obj<TouchLayoutRoot>(w, "touch_root").Apply()), "return w.touch_root.apply()", Touch, observe: Placement);
        yield return Case.Same(T + "capture", "touch_root.capture makes a layout of where the controls are",
            w => Obj<TouchLayoutRoot>(w, "touch_root").Capture() == Obj<TouchLayoutRoot>(w, "touch_root").Layout,
            "return w.touch_root.capture() == w.touch_root.Layout", Touch, observe: Placement);
        yield return Case.Same(T + "capture", "touch_root.capture into its own layout",
            w => Obj<TouchLayoutRoot>(w, "touch_root").Capture() == Obj<TouchLayoutRoot>(w, "touch_root").Layout,
            "return w.touch_root.capture() == w.touch_root.Layout", TouchLaidOut, observe: Placement);
        yield return Case.Same(T + "capture", "touch_root.capture out of the tree, with no size, captures nothing",
            w => Obj<TouchLayoutRoot>(w, "touch_root").Capture() == Obj<TouchLayoutRoot>(w, "touch_root").Layout,
            "return w.touch_root.capture() == w.touch_root.Layout",
            w =>
            {
                var root = w.Own(new TouchLayoutRoot());
                root.AddChild(new VirtualButton { Name = "a", KeepInSafeArea = false });
                w.Add("touch_root", root);
            },
            observe: Placement);
        yield return Case.Same(T + "handle_edit_event", "touch_root.handle_edit_event drags a control",
            w =>
            {
                var root = Obj<TouchLayoutRoot>(w, "touch_root");
                return new[] { "press_on_a", "drag", "release", "drag" }.Select(e => root.HandleEditEvent(w.Objects[e].As<InputEvent>())).ToList();
            },
            "var root = w.touch_root\nreturn [root.handle_edit_event(w.press_on_a), root.handle_edit_event(w.drag), root.handle_edit_event(w.release), root.handle_edit_event(w.drag)]",
            TouchEditing, observe: Placement);
        yield return Case.Same(T + "handle_edit_event", "touch_root.handle_edit_event of a press on no control",
            w => Obj<TouchLayoutRoot>(w, "touch_root").HandleEditEvent(w.Objects["press_on_nothing"].As<InputEvent>()),
            "return w.touch_root.handle_edit_event(w.press_on_nothing)", TouchEditing, observe: Placement);
        yield return Case.Same(T + "handle_edit_event", "touch_root.handle_edit_event out of edit mode",
            w => Obj<TouchLayoutRoot>(w, "touch_root").HandleEditEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(20, 15) }),
            "var e := InputEventMouseButton.new()\ne.button_index = MOUSE_BUTTON_LEFT\ne.pressed = true\ne.position = Vector2(20, 15)\nreturn w.touch_root.handle_edit_event(e)",
            Touch, observe: Placement);
        yield return Case.Same(T + "handle_edit_event", "touch_root.handle_edit_event(null)",
            w => Obj<TouchLayoutRoot>(w, "touch_root").HandleEditEvent(null), "return w.touch_root.handle_edit_event(null)", TouchEditing, observe: Placement);
    }
}
