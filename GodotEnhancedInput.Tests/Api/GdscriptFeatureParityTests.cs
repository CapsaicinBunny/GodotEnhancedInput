using System.Reflection;
using System.Text;
using Godot;

namespace GodotEnhancedInput.Tests.Api;

/// <summary>
/// GDScript parity of the user's feature objects (docs/gdscript.md: "every C# member has a snake_case form"): each public
/// C# member has its snake_case form or is listed here as C# only, with why; the forms added for parity answer as their
/// C# member does when a GDScript compiled at run time calls them; and every form validates as FeatureAccess does: a
/// closed user, a wrong type, an unknown name or key reports an error and answers the neutral value, never throwing.
/// </summary>
[Collection("Godot")]
public sealed class GdscriptFeatureParityTests
{
    // ------------------------------------------------------------------
    //  Every C# member has a snake_case form, or a reason not to
    // ------------------------------------------------------------------

    private static readonly Type[] Features =
    {
        typeof(InputUserLayouts), typeof(InputUserPrompts), typeof(InputUserModes), typeof(InputUserView), typeof(InputUserSensors),
        typeof(InputUserRebinding), typeof(InputRebindSession), typeof(InputUserProfiles), typeof(InputUserOwnership),
        typeof(InputUserHaptics), typeof(InputUserRecording), typeof(InputUserDiagnostics),
    };

    // A C# member whose GDScript form has another name than the rule gives (a property P is get_p/set_p, or is_p for IsP).
    private static readonly Dictionary<string, string[]> Renamed = new()
    {
        ["InputUserLayouts.Set"] = new[] { "set_layout" },          // a script method named set hides Object.set
        ["InputUserOwnership.Get"] = new[] { "get_owner" },         // a script method named get hides Object.get
        ["InputUserPrompts.BBCode"] = new[] { "bbcode", "bbcode_for" },
    };

    // C# only, each with why: GDScript reaches the same through the form named, or the type cannot cross into GDScript.
    private static readonly Dictionary<string, string> CSharpOnly = new()
    {
        ["InputUserView.PointerRayProjector"] = "a C# delegate; GDScript sets the camera (set_camera) or overrides (set_basis_override…)",
        ["InputUserProfiles.Current"] = "InputProfile is a plain C# object; GDScript saves, loads and applies profiles by path or name",
        ["InputUserHaptics.Output"] = "IHapticsOutput is a C# interface (tests and tools capture output in C#)",
        ["InputUserRecording.StartReplay"] = "InputRecording is a plain C# object; GDScript replays files (replay_file)",
        ["InputUserDiagnostics.GetModifierMemory"] = "ModifierMemory is a plain C# object",
        ["InputUserDiagnostics.HardwareMonitor"] = "InputChannelMonitor is a plain C# object; GDScript starts and stops it",
        ["InputUserDiagnostics.Profiler"] = "InputProfiler is a plain C# object; GDScript saves its profile (stop_profiling(path))",
        ["InputUserDiagnostics.ReadRaw"] = "SourceKey is a C# struct",
    };

    private static string Snake(string pascal)
    {
        var b = new StringBuilder();
        for (int i = 0; i < pascal.Length; i++)
        {
            char c = pascal[i];
            bool boundary = i > 0 && char.IsUpper(c) && (char.IsLower(pascal[i - 1]) || char.IsDigit(pascal[i - 1])
                                                         || (i + 1 < pascal.Length && char.IsLower(pascal[i + 1]) && char.IsUpper(pascal[i - 1])));
            if (boundary) b.Append('_');
            b.Append(char.ToLowerInvariant(c));
        }
        return b.ToString();
    }

    // The snake_case forms a C# member promises.
    private static IEnumerable<string> FormsOf(MemberInfo member)
    {
        if (Renamed.TryGetValue($"{member.DeclaringType!.Name}.{member.Name}", out var renamed)) return renamed;
        var name = Snake(member.Name);
        if (member is MethodInfo) return new[] { name };
        var property = (PropertyInfo)member;
        var forms = new List<string>();
        forms.Add(name.StartsWith("is_") || name.StartsWith("has_") ? name : "get_" + name);
        if (property.SetMethod is { IsPublic: true }) forms.Add("set_" + name);
        return forms;
    }

    [Fact]
    public void EveryCSharpMember_HasItsSnakeCaseForm_OrIsCSharpOnlyForAReason()
    {
        var missing = new List<string>();
        foreach (var type in Features)
        {
            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(m => m.Name).ToHashSet();
            var members = type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m is PropertyInfo || (m is MethodInfo method && !method.IsSpecialName))
                .Where(m => char.IsUpper(m.Name[0]) && !m.Name.StartsWith("EmitSignal", StringComparison.Ordinal));
            foreach (var member in members)
            {
                string key = $"{type.Name}.{member.Name}";
                if (CSharpOnly.ContainsKey(key)) continue;
                foreach (var form in FormsOf(member))
                    if (!methods.Contains(form)) missing.Add($"{key}: {form}");
            }
        }
        Assert.Empty(missing);
        // The C#-only list names members that exist (a rename is noticed).
        foreach (var key in CSharpOnly.Keys)
        {
            var parts = key.Split('.');
            Assert.NotEmpty(Features.Single(t => t.Name == parts[0]).GetMember(parts[1]));
        }
    }

    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    private const string Source = """
        extends RefCounted

        var filtered := 0

        func refuse(_source) -> bool:
            filtered += 1
            return false

        func prompts(user, action) -> Dictionary:
            var p = user.prompts
            var out := {}
            out["text_kbm"] = p.text_for(action, 1, " | ")
            out["text_pad"] = p.text_for(action, 2, " + ")
            out["text_last"] = p.text_for(action, -1, " / ")
            out["text_short"] = p.text(action)
            out["icon_kbm"] = p.icon_for(action, 1)
            out["bbcode_pad"] = p.bbcode_for(action, 2, " + ", 16)
            out["bbcode_short"] = p.bbcode(action, 16)
            var listed := []
            for prompt in p.list_for(action, 2, 2):
                listed.append(prompt["text"])
            out["list_ps"] = listed
            out["list_size"] = p.list(action, 1).size()
            # validation: undefined kinds and styles, unknown actions
            out["bad_kind_text"] = p.text_for(action, 99, " / ")
            out["bad_kind_icon"] = p.icon_for(action, 42)
            out["bad_kind_bbcode"] = p.bbcode_for(action, 7, " / ", 0)
            out["bad_style_list"] = p.list_for(action, 2, 42).size()
            out["bad_kind_list"] = p.list(action, 99).size()
            out["unknown_action"] = p.text_for("no_such_action", 1, " / ")
            out["wrong_type"] = p.text_for(RefCounted.new(), 1, " / ")
            return out

        func joypad_style(user) -> Dictionary:
            var p = user.prompts
            var out := {}
            out["set_ps"] = p.set_joypad_style_override(2)
            out["get_ps"] = p.get_joypad_style_override()
            out["style"] = p.get_joypad_style()
            out["set_name"] = p.set_joypad_style_override("Xbox")
            out["set_undefined"] = p.set_joypad_style_override(99)
            out["after_bad"] = p.get_joypad_style_override()
            out["set_null"] = p.set_joypad_style_override(null)
            out["get_null"] = p.get_joypad_style_override()
            return out

        func view(user) -> Dictionary:
            var v = user.view
            var out := {}
            out["unset"] = [v.get_basis_override(), v.get_fov_override(), v.get_screen_dpi_override(),
                v.get_viewport_size_override(), v.get_canvas_transform_override(), v.resolve_fov()]
            out["set_fov"] = v.set_fov_override(70)
            out["set_size"] = v.set_viewport_size_override(Vector2(320, 240))
            out["set_basis"] = v.set_basis_override(Basis.from_euler(Vector3(0, 1, 0)))
            out["set_wrong"] = v.set_fov_override("wide")
            out["fov"] = v.get_fov_override()
            out["size"] = v.get_viewport_size_override()
            out["resolved_size"] = v.resolve_viewport_size()
            out["basis"] = v.get_basis_override()
            out["clear"] = v.set_fov_override(null)
            out["cleared"] = v.get_fov_override()
            return out

        func layouts(user, binding, context) -> Dictionary:
            var l = user.layouts
            var out := {}
            out["set_int"] = l.set_layout(42)
            out["set_object"] = l.set_layout(binding)
            out["set_alt"] = l.set_layout("alt")
            out["id_alt"] = l.get_id()
            out["set_null"] = l.set_layout(null)
            out["id_null"] = l.get_id()
            out["resolve_no_binding"] = l.resolve_binding(null, context)
            out["resolve_no_context"] = l.resolve_binding(binding, "no_such_context")
            out["groups_no_binding"] = l.get_effective_groups(null, context)
            return out

        func modes(user) -> Dictionary:
            var m = user.modes
            var out := {}
            out["required_null"] = m.required_devices_available(null)
            out["remove_none"] = m.remove_setting("sensitivity")
            out["set"] = m.set_setting("sensitivity", 2.5)
            out["read"] = m.get_setting("sensitivity", 0.0)
            out["remove_it"] = m.remove_setting("sensitivity")
            out["set_empty"] = m.set_setting("", 1.0)
            out["flag_empty"] = m.set_flag("", true)
            out["remove_empty"] = m.remove_setting("")
            out["toggle_unknown"] = m.set_hold_to_toggle("no_such_action", true)
            return out

        func capture_with_lambda(user, id) -> bool:
            var seen := []
            var started: bool = user.rebinding.start_capture(id, {"wait_for_release": false, "filter": func(source) -> bool:
                seen.append(source)
                filtered = seen.size()
                return source.Key != KEY_L}, -1)
            return started

        func capture(user, id) -> Dictionary:
            var r = user.rebinding
            var out := {}
            out["unknown_key"] = r.start_capture(id, {"keybaord": false}, -1)
            out["wrong_type"] = r.start_capture(id, {"keyboard": "yes"}, -1)
            out["bad_key_match"] = r.start_capture(id, {"key_match": 9}, -1)
            out["bad_policy"] = r.start_capture(id, {"conflict_policy": 9}, -1)
            out["bad_codes"] = r.start_capture(id, {"cancel_keys": ["Q"]}, -1)
            out["not_a_dictionary"] = r.start_capture(id, 5, -1)
            out["capturing_after_bad"] = r.is_capturing()
            out["unknown_slot"] = r.start_capture("no_such_slot", null, -1)
            out["started"] = r.start_capture(id, {
                "keyboard": true, "mouse": false, "joypad": false, "any_joypad": true, "wait_for_release": false,
                "allow_chords": false, "axis_threshold": 0.4, "timeout_seconds": 0, "key_match": 0, "conflict_policy": 0,
                "conflict_scope": 0, "cancel_keys": [KEY_Q], "cancel_joy_buttons": [JOY_BUTTON_B], "excluded_keys": [KEY_TAB],
                "excluded_joy_buttons": [], "filter": refuse,
            }, -1)
            out["capturing"] = r.is_capturing()
            out["capture_id"] = r.get_capture_id()
            return out

        func haptics(user) -> Dictionary:
            var h = user.haptics
            var out := {}
            out["resistance_ok"] = h.set_trigger_resistance(1, {"mode": 2, "start": 0.2, "end": 0.6, "strength": 1}, -1)
            out["resistance_off"] = h.set_trigger_resistance(0, null, -1)
            out["resistance_key"] = h.set_trigger_resistance(1, {"strenght": 1.0}, -1)
            out["resistance_type"] = h.set_trigger_resistance(1, {"start": "half"}, -1)
            out["resistance_mode"] = h.set_trigger_resistance(1, {"mode": 9}, -1)
            out["resistance_side"] = h.set_trigger_resistance(5, null, -1)
            out["resistance_value"] = h.set_trigger_resistance(1, 0.5, -1)
            out["force_ok"] = h.set_force_feedback({"spring": 0.5, "damper": 0.2}, -1)
            out["force_key"] = h.set_force_feedback({"springy": 0.5}, -1)
            out["force_type"] = h.set_force_feedback({"spring": Vector2.ONE}, -1)
            out["force_null_device"] = h.set_force_feedback(null, null)
            out["play_null"] = h.play(null, 1.0, -1, false)
            return out

        func profiles(user) -> Dictionary:
            var p = user.profiles
            return {
                "export_empty": p.export(""),
                "import_empty": p.import_preset("", false),
                "apply_empty": p.apply_preset("", false),
                "load_named_bad": p.load_named("../x"),
            }

        func ownership(user, action, context) -> Dictionary:
            var o = user.ownership
            return {
                "empty_id": o.select_binding(action, context, ""),
                "not_explicit": o.select_injection(action),
                "unknown_action": o.clear("no_such_action"),
                "owner_unknown": o.get_owner("no_such_action")["kind"],
            }

        func session(s, method: String):
            return s.call(method)

        # Every change on a closed user: false (or null, or ERR_UNAVAILABLE), never an exception.
        func closed_changes(user, action, context, binding, effect) -> Array:
            return [
                user.layouts.set_layout("alt"), user.layouts.use_base(),
                user.prompts.refresh(), user.prompts.set_icon_set(null), user.prompts.set_joypad_style_override(1),
                user.prompts.set_mouse_motion_threshold(3.0), user.prompts.set_joy_axis_threshold(0.3),
                user.modes.set_active(null), user.modes.set_auto_switch(false), user.modes.lock(null), user.modes.unlock(),
                user.modes.set_setting("s", 1.0), user.modes.set_flag("f", true), user.modes.remove_setting("s"),
                user.modes.set_hold_to_toggle(action, true),
                user.view.set_camera(null), user.view.set_basis_override(null), user.view.set_fov_override(70.0),
                user.view.set_screen_dpi_override(null), user.view.set_pointer_viewport(null),
                user.view.set_viewport_size_override(Vector2(4, 3)), user.view.set_canvas_transform_override(null),
                user.sensors.set_poll(true), user.sensors.set_orientation_gravity_rate(1.0), user.sensors.reset_orientation(-1),
                user.rebinding.begin_session(null), user.rebinding.rebind("x", null, 0, 0), user.rebinding.rebind_part("x", 0, null, 0, 0),
                user.rebinding.clear("x"), user.rebinding.reset("x"), user.rebinding.reset_all(), user.rebinding.register_context(context),
                user.rebinding.unregister_context(context), user.rebinding.start_capture("x", null, -1), user.rebinding.cancel_capture(),
                user.profiles.load(""), user.profiles.load_named("a"), user.profiles.delete("a"), user.profiles.import_preset("a", false),
                user.profiles.apply_preset("a", false),
                user.ownership.select_binding(action, context, "b"), user.ownership.select_injection(action), user.ownership.clear(action),
                user.haptics.play(effect, 1.0, -1, false), user.haptics.play_on("d", effect, 1.0, false),
                user.haptics.bind(action, "triggered", effect, 1.0), user.haptics.stop(effect), user.haptics.stop_all(),
                user.haptics.rumble(1.0, 1.0, 0.1, -1), user.haptics.stop_rumble(-1), user.haptics.stop_rumble_on("d"),
                user.haptics.set_light(Color.RED, -1), user.haptics.set_trigger_resistance(0, null, -1), user.haptics.vibrate_handheld(10, -1.0),
                user.haptics.set_force_feedback(null, -1), user.haptics.set_vibration_strength_setting("v"),
                user.haptics.set_force_feedback_strength_setting("f"), user.haptics.set_refresh_seconds(0.1),
                user.recording.start(""), user.recording.replay_file("user://none.json"), user.recording.stop_replay(),
                user.diagnostics.start_profiling(10), user.diagnostics.start_hardware_monitor(), user.diagnostics.stop_hardware_monitor(),
            ]

        func closed_codes(user) -> Array:
            return [user.profiles.save(""), user.profiles.save_as("a"), user.profiles.export("user://x.json"),
                user.recording.stop(""), user.diagnostics.stop_profiling("")]

        # Reads on a closed user answer idle.
        func closed_reads(user, action, context, binding) -> Dictionary:
            return {
                "layout_id": user.layouts.get_id(), "resolve_source": user.layouts.resolve_binding(binding, context)["source"],
                "text": user.prompts.text_for(action, 1, " / "), "list": user.prompts.list_for(action, 1, -1).size(),
                "style_override": user.prompts.get_joypad_style_override(), "version": user.prompts.get_version(),
                "active": user.modes.get_active(), "setting": user.modes.get_setting("s", 4.0),
                "fov": user.view.get_fov_override(), "poll": user.sensors.get_poll(), "slots": user.rebinding.get_slots().size(),
                "capturing": user.rebinding.is_capturing(), "profile_list": user.profiles.list().size(),
                "owner": user.ownership.get_owner(action)["kind"], "playing": user.haptics.get_playing().size(),
                "recording": user.recording.is_recording(), "ticks": user.diagnostics.get_tick_count(),
            }
        """;

    private static GodotObject Script()
    {
        var script = new GDScript { SourceCode = Source };
        Assert.Equal(Error.Ok, script.Reload());
        var runner = new RefCounted();
        runner.SetScript(script);
        return runner;
    }

    private static Godot.Collections.Dictionary Run(GodotObject runner, string method, params Variant[] args)
        => runner.Call(method, args).AsGodotDictionary();

    [Fact]
    public void PromptForms_TakeEveryArgument_AndMatchCSharp()
    {
        using var rig = new UserRig();
        var jump = Make.Action("parity_jump");
        var context = Make.Context("parity_game", Make.Bind(jump, Key.Space), Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A)),
            Make.Bind(jump, Key.Enter));
        rig.Add(context).Tick();
        var prompts = rig.User.Prompts;
        var r = Run(Script(), "prompts", rig.User, jump);

        Assert.Equal(prompts.Text(jump, InputDeviceKind.KeyboardMouse, " | "), r["text_kbm"].AsString());
        Assert.Contains(" | ", r["text_kbm"].AsString());   // two keys, the separator given
        Assert.Equal(prompts.Text(jump, InputDeviceKind.Joypad, " + "), r["text_pad"].AsString());
        Assert.NotEqual("", r["text_pad"].AsString());
        Assert.Equal(prompts.Text(jump), r["text_last"].AsString());
        Assert.Equal(r["text_short"].AsString(), r["text_last"].AsString());
        Assert.Same(prompts.Icon(jump, InputDeviceKind.KeyboardMouse), r["icon_kbm"].AsGodotObject());
        Assert.Equal(prompts.BBCode(jump, InputDeviceKind.Joypad, " + ", 16), r["bbcode_pad"].AsString());
        Assert.Equal(prompts.BBCode(jump, null, " / ", 16), r["bbcode_short"].AsString());
        Assert.Equal(prompts.List(jump, InputDeviceKind.Joypad, JoypadStyle.PlayStation).Select(p => p.Text),
            r["list_ps"].AsGodotArray().Select(v => v.AsString()));
        Assert.Equal(prompts.List(jump, InputDeviceKind.KeyboardMouse).Count, r["list_size"].AsInt32());

        Assert.Equal("", r["bad_kind_text"].AsString());
        Assert.Null(r["bad_kind_icon"].AsGodotObject());
        Assert.Equal("", r["bad_kind_bbcode"].AsString());
        Assert.Equal(0, r["bad_style_list"].AsInt32());
        Assert.Equal(0, r["bad_kind_list"].AsInt32());
        Assert.Equal("", r["unknown_action"].AsString());
        Assert.Equal("", r["wrong_type"].AsString());
    }

    [Fact]
    public void JoypadStyleOverride_TakesAStyleOrNull_AndRefusesAnythingElse()
    {
        using var rig = new UserRig();
        var r = Run(Script(), "joypad_style", rig.User);
        Assert.True(r["set_ps"].AsBool());
        Assert.Equal((int)JoypadStyle.PlayStation, r["get_ps"].AsInt32());
        Assert.Equal((int)JoypadStyle.PlayStation, r["style"].AsInt32());
        Assert.False(r["set_name"].AsBool());
        Assert.False(r["set_undefined"].AsBool());
        Assert.Equal((int)JoypadStyle.PlayStation, r["after_bad"].AsInt32());   // a refused value changes nothing
        Assert.True(r["set_null"].AsBool());
        Assert.Equal(Variant.Type.Nil, r["get_null"].VariantType);
        Assert.Null(rig.User.Prompts.JoypadStyleOverride);
    }

    [Fact]
    public void ViewOverrides_AreNullWhenUnset_AndMatchCSharpWhenSet()
    {
        using var rig = new UserRig();
        var view = rig.User.View;
        var r = Run(Script(), "view", rig.User);
        Assert.All(r["unset"].AsGodotArray(), v => Assert.Equal(Variant.Type.Nil, v.VariantType));   // not a zero Basis, 0.0…
        Assert.True(r["set_fov"].AsBool());   // an int is a number
        Assert.True(r["set_size"].AsBool());
        Assert.True(r["set_basis"].AsBool());
        Assert.False(r["set_wrong"].AsBool());
        Assert.Equal(70.0, r["fov"].AsDouble());
        Assert.Equal(view.ViewportSizeOverride, r["size"].AsVector2());
        Assert.Equal(view.ResolveViewportSize(), r["resolved_size"].AsVector2());
        Assert.Equal(new Vector2(320, 240), r["resolved_size"].AsVector2());
        Assert.Equal(view.BasisOverride, r["basis"].AsBasis());
        Assert.True(r["clear"].AsBool());
        Assert.Equal(Variant.Type.Nil, r["cleared"].VariantType);
        Assert.Null(view.FovOverride);
    }

    [Fact]
    public void Layouts_ValidateTheLayoutArgument_AndClosedReadsAnswerTheBaseBinding()
    {
        using var rig = new UserRig();
        var jump = Make.Action("parity_jump");
        var binding = Make.Bind(jump, Key.Space);
        binding.EnsureId();
        var context = Make.Context("parity_game", binding);
        var alt = new InputBindingLayout { Id = "alt" };
        alt.ContextOverride(context, true).Bindings.Add(new BindingLayoutOverride
            { BindingId = binding.Id, Fields = BindingOverrideFields.Source, Source = InputSource.ForKey(Key.J) });
        var config = new EnhancedInputConfig();
        config.Actions.Add(jump);
        config.Contexts.Add(context);
        config.Layouts.Add(alt);
        var user = rig.Host.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = config });
        user.PushContext(context);
        var runner = Script();

        var r = Run(runner, "layouts", user, binding, context);
        Assert.False(r["set_int"].AsBool());
        Assert.False(r["set_object"].AsBool());   // a binding is no layout
        Assert.True(r["set_alt"].AsBool());
        Assert.Equal("alt", r["id_alt"].AsString());
        Assert.True(r["set_null"].AsBool());
        Assert.Equal("", r["id_null"].AsString());
        Assert.Equal(Variant.Type.Nil, r["resolve_no_binding"].VariantType);
        Assert.Equal(Variant.Type.Nil, r["resolve_no_context"].VariantType);
        Assert.Empty(r["groups_no_binding"].AsStringArray());

        user.Layouts.Set("alt");
        Assert.Equal(Key.J, user.Layouts.ResolveBinding(binding, context).Source.Key);
        user.Close();
        // Closed: the base binding, as the class says, in C# and in GDScript.
        var closed = user.Layouts.ResolveBinding(binding, context);
        Assert.Same(binding, closed.Binding);
        Assert.Same(binding.Source, closed.Source);
        Assert.Same(jump.Modifiers, user.Layouts.GetEffectiveActionSettings(jump).Modifiers);
        var reads = Run(runner, "closed_reads", user, jump, context, binding);
        Assert.Same(binding.Source, reads["resolve_source"].AsGodotObject());
    }

    [Fact]
    public void Modes_ValidateNamesAndModes_AndRemoveSettingAnswersWhetherItHadOne()
    {
        using var rig = new UserRig();
        var r = Run(Script(), "modes", rig.User);
        Assert.False(r["required_null"].AsBool());
        Assert.False(r["remove_none"].AsBool());   // as C#: false when it had none
        Assert.True(r["set"].AsBool());
        Assert.Equal(2.5, r["read"].AsDouble());
        Assert.True(r["remove_it"].AsBool());
        Assert.False(r["set_empty"].AsBool());
        Assert.False(r["flag_empty"].AsBool());
        Assert.False(r["remove_empty"].AsBool());
        Assert.False(r["toggle_unknown"].AsBool());
        Assert.False(rig.User.Profiles.Current.HasSetting("sensitivity"));
    }

    [Fact]
    public void StartCapture_TakesEveryCaptureOption_AndRefusesTyposAndWrongTypes()
    {
        using var rig = new UserRig();
        var jump = Make.Action("parity_jump");
        var context = Make.Context("parity_game");
        context.Add(jump, InputSource.ForKey(Key.Space)).Rebindable("jump_key");
        rig.Add(context).Tick();
        var rebinding = rig.User.Rebinding;
        var canceled = new List<string>();
        rebinding.RebindCaptureCanceled += id => canceled.Add(id);
        var runner = Script();

        var r = Run(runner, "capture", rig.User, "jump_key");
        foreach (var refused in new[] { "unknown_key", "wrong_type", "bad_key_match", "bad_policy", "bad_codes", "not_a_dictionary", "unknown_slot" })
            Assert.False(r[refused].AsBool(), refused);
        Assert.False(r["capturing_after_bad"].AsBool());
        Assert.True(r["started"].AsBool());
        Assert.True(r["capturing"].AsBool());
        Assert.Equal("jump_key", r["capture_id"].AsString());

        // The filter is GDScript's: it refuses K, so the capture goes on; Q is a cancel key from the options.
        rig.User.Feed(Rig.KeyEvent(Key.K, true));
        rig.Tick();
        Assert.True(runner.Get("filtered").AsInt32() > 0, "the filter callable was asked");
        Assert.True(rebinding.IsCapturing);
        Assert.Equal(Key.Space, rebinding.GetSlot("jump_key").CurrentSource.Key);
        rig.User.Feed(Rig.KeyEvent(Key.Q, true));
        rig.Tick();
        Assert.False(rebinding.IsCapturing);
        Assert.Equal(new[] { "jump_key" }, canceled);
        Assert.Equal(Key.Space, rebinding.GetSlot("jump_key").CurrentSource.Key);

        // A script lambda is a filter too: it refuses L and takes M.
        runner.Set("filtered", 0);
        Assert.True(runner.Call("capture_with_lambda", rig.User, "jump_key").AsBool());
        rig.User.Feed(Rig.KeyEvent(Key.L, true));
        rig.Tick();
        Assert.Equal(1, runner.Get("filtered").AsInt32());
        Assert.True(rebinding.IsCapturing);
        rig.User.Feed(Rig.KeyEvent(Key.M, true));
        rig.Tick();
        Assert.Equal(2, runner.Get("filtered").AsInt32());
        Assert.False(rebinding.IsCapturing);
        Assert.Equal(Key.M, rebinding.GetSlot("jump_key").CurrentSource.Key);
    }

    [Fact]
    public void Haptics_ValidateResistanceAndForceDictionaries()
    {
        using var rig = new UserRig();
        var r = Run(Script(), "haptics", rig.User);
        Assert.True(r["resistance_ok"].AsBool());
        Assert.True(r["resistance_off"].AsBool());
        Assert.True(r["force_ok"].AsBool());
        foreach (var refused in new[] { "resistance_key", "resistance_type", "resistance_mode", "resistance_side", "resistance_value",
                                        "force_key", "force_type", "force_null_device", "play_null" })
            Assert.False(r[refused].AsBool(), refused);
    }

    [Fact]
    public void Profiles_AndOwnership_RefuseEmptyNames()
    {
        using var rig = new UserRig();
        var jump = Make.Action("parity_jump");
        var context = Make.Context("parity_game", Make.Bind(jump, Key.Space));
        rig.Add(context).Tick();
        var runner = Script();
        var p = Run(runner, "profiles", rig.User);
        Assert.Equal((int)Error.InvalidParameter, p["export_empty"].AsInt32());
        Assert.False(p["import_empty"].AsBool());
        Assert.False(p["apply_empty"].AsBool());
        Assert.False(p["load_named_bad"].AsBool());
        Assert.Equal(ProfileLoadStatus.InvalidName, rig.User.Profiles.LastLoadStatus);

        var o = Run(runner, "ownership", rig.User, jump, context);
        Assert.False(o["empty_id"].AsBool());
        Assert.False(o["not_explicit"].AsBool());   // C# throws InvalidOperationException: reported, not thrown
        Assert.False(o["unknown_action"].AsBool());
        Assert.Equal("none", o["owner_unknown"].AsString());
    }

    [Fact]
    public void RebindSession_FromAProfileChangedHandler_IsRefusedNotThrown()
    {
        using var rig = new UserRig();
        var jump = Make.Action("parity_jump");
        var context = Make.Context("parity_game");
        context.Add(jump, InputSource.ForKey(Key.Space)).Rebindable("jump_key");
        rig.Add(context).Tick();
        var session = rig.User.Rebinding.BeginSession();
        rig.User.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J));
        var runner = Script();
        var answers = new List<bool>();
        var profile = rig.User.Profiles.Current;
        void During()
        {
            foreach (var method in new[] { "undo", "commit", "cancel" })
                answers.Add(runner.Call("session", session, method).AsBool());
            Assert.Throws<InvalidOperationException>(() => session.Commit());   // C# throws there, as documented
        }
        profile.Changed += During;
        Assert.True(session.Undo());   // puts J back to Space: the handler runs while rebinds are put back
        profile.Changed -= During;
        Assert.Equal(new[] { false, false, false }, answers);
        Assert.True(session.IsOpen);
        Assert.True(runner.Call("session", session, "commit").AsBool());
    }

    [Fact]
    public void OnAClosedUser_EveryChangeIsRefused_AndReadsAnswerIdle_FromGDScriptAndCSharp()
    {
        using var rig = new UserRig();
        var jump = Make.Action("parity_jump");
        var binding = Make.Bind(jump, Key.Space);
        var context = Make.Context("parity_game", binding);
        var user = rig.Host.CreateUser(InputRoute.Manual());
        user.PushContext(context);
        rig.Host.Tick(Rig.Dt);
        var features = new GodotObject[] { user.Layouts, user.Prompts, user.Modes, user.View, user.Sensors, user.Rebinding,
                                           user.Profiles, user.Ownership, user.Haptics, user.Recording, user.Diagnostics };
        user.Close();
        var runner = Script();

        var changes = runner.Call("closed_changes", user, jump, context, binding, new HapticEffect()).AsGodotArray();
        Assert.Equal(64, changes.Count);
        for (int i = 0; i < changes.Count; i++)
            Assert.True(changes[i].VariantType == Variant.Type.Nil || (changes[i].VariantType == Variant.Type.Bool && !changes[i].AsBool()),
                $"change {i} answered {changes[i]} on a closed user");
        Assert.All(runner.Call("closed_codes", user).AsGodotArray(), code => Assert.Equal((int)Error.Unavailable, code.AsInt32()));

        var reads = Run(runner, "closed_reads", user, jump, context, binding);
        Assert.Equal("", reads["layout_id"].AsString());
        Assert.Equal("", reads["text"].AsString());
        Assert.Equal(0, reads["list"].AsInt32());
        Assert.Equal(Variant.Type.Nil, reads["style_override"].VariantType);
        Assert.Equal(0, reads["version"].AsInt32());
        Assert.Null(reads["active"].AsGodotObject());
        Assert.Equal(4.0, reads["setting"].AsDouble());
        Assert.Equal(Variant.Type.Nil, reads["fov"].VariantType);
        Assert.False(reads["poll"].AsBool());
        Assert.Equal(0, reads["slots"].AsInt32());
        Assert.False(reads["capturing"].AsBool());
        Assert.Equal(0, reads["profile_list"].AsInt32());
        Assert.Equal("none", reads["owner"].AsString());
        Assert.Equal(0, reads["playing"].AsInt32());
        Assert.False(reads["recording"].AsBool());
        Assert.Equal(0, reads["ticks"].AsInt32());

        // The same forms called from C# do not throw either: the validation is FeatureAccess's, not Godot's interop.
        Assert.False(user.Prompts.set_joypad_style_override(1));
        Assert.False(user.Modes.set_setting("s", 1));
        Assert.False(user.Ownership.select_injection(jump));
        Assert.Null(user.Rebinding.begin_session(null));
        Assert.False(user.Haptics.set_force_feedback(new Godot.Collections.Dictionary { ["spring"] = 1 }, -1));
        Assert.Equal((int)Error.Unavailable, user.Profiles.export(""));
        Assert.All(features, f => Assert.Equal(user.Id, Assert.IsType<InputUser>(f.Call("get_user").AsGodotObject()).Id));
    }
}
