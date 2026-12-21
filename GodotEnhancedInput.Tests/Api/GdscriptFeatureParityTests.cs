using Godot;

namespace GodotEnhancedInput.Tests.Api;

/// <summary>
/// GDScript parity of the user's feature objects (docs/gdscript.md; which members have forms is GdscriptMemberParityTests'
/// check): the forms added for parity answer as their C# member does when a GDScript compiled at run time calls them,
/// and every form validates as FeatureAccess does: a closed user, a wrong type, an unknown name or key reports an error
/// and answers the neutral value, never throwing.
/// </summary>
[Collection("Godot")]
public sealed class GdscriptFeatureParityTests
{
    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    private const string Source = """
        extends RefCounted

        var filtered := 0
        var cancel_log := []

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
            out["resolve_no_binding"] = l.resolve(context, null)
            out["resolve_no_context"] = l.resolve("no_such_context", binding)
            out["action_unknown"] = l.resolve_action("no_such_action")
            return out

        func modes(user) -> Dictionary:
            var m = user.control_schemes
            var s = user.settings
            var out := {}
            out["required_null"] = m.required_devices_available(null)
            out["remove_none"] = s.remove("sensitivity")
            out["set"] = s.set_value("sensitivity", 2.5)
            out["read"] = s.get_value("sensitivity", 0.0)
            out["remove_it"] = s.remove("sensitivity")
            out["set_empty"] = s.set_value("", 1.0)
            out["flag_empty"] = s.set_flag("", true)
            out["remove_empty"] = s.remove("")
            out["toggle_unknown"] = s.set_hold_to_toggle("no_such_action", true)
            return out

        func capture_with_lambda(user, id) -> bool:
            var seen := []
            var started: bool = user.rebinding.begin_capture(id, {"wait_for_release": false, "filter": func(source) -> bool:
                seen.append(source)
                filtered = seen.size()
                return source.Key != KEY_L}, -1) != null
            return started

        func capture(user, id) -> Dictionary:
            var r = user.rebinding
            var out := {}
            out["unknown_key"] = r.begin_capture(id, {"keybaord": false}, -1) != null
            out["wrong_type"] = r.begin_capture(id, {"keyboard": "yes"}, -1) != null
            out["bad_key_match"] = r.begin_capture(id, {"key_match": 9}, -1) != null
            out["bad_policy"] = r.begin_capture(id, {"conflict_policy": 9}, -1) != null
            out["bad_codes"] = r.begin_capture(id, {"cancel_keys": ["Q"]}, -1) != null
            out["not_a_dictionary"] = r.begin_capture(id, 5, -1) != null
            out["capturing_after_bad"] = r.get_current_capture() != null
            out["unknown_slot"] = r.begin_capture("no_such_slot", null, -1) != null
            r.RebindCaptureCanceled.connect(func(rebind_id, reason): cancel_log.append("user %s %d" % [rebind_id, reason]))
            var handle = r.begin_capture(id, {
                "keyboard": true, "mouse": false, "joypad": false, "any_joypad": true, "wait_for_release": false,
                "allow_chords": false, "axis_threshold": 0.4, "timeout_seconds": 0, "key_match": 0, "conflict_policy": 0,
                "conflict_scope": 0, "cancel_keys": [KEY_Q], "cancel_joy_buttons": [JOY_BUTTON_B], "excluded_keys": [KEY_TAB],
                "excluded_joy_buttons": [], "filter": refuse,
            }, -1)
            out["started"] = handle != null
            handle.Canceled.connect(func(reason): cancel_log.append("handle %d %d" % [reason, handle.get_status()]))
            out["capturing"] = r.get_current_capture() != null
            out["capture_id"] = r.get_current_capture().get_id()
            return out

        func haptics(user) -> Dictionary:
            var h = user.haptics
            var out := {}
            out["resistance_ok"] = h.set_trigger_resistance(1, {"mode": 2, "start": 0.2, "end": 0.6, "strength": 1})
            out["resistance_off"] = h.set_trigger_resistance(0, null)
            out["resistance_key"] = h.set_trigger_resistance(1, {"strenght": 1.0})
            out["resistance_type"] = h.set_trigger_resistance(1, {"start": "half"})
            out["resistance_mode"] = h.set_trigger_resistance(1, {"mode": 9})
            out["resistance_side"] = h.set_trigger_resistance(5, null)
            out["resistance_value"] = h.set_trigger_resistance(1, 0.5)
            out["force_ok"] = h.set_force_feedback({"spring": 0.5, "damper": 0.2})
            out["force_key"] = h.set_force_feedback({"springy": 0.5})
            out["force_type"] = h.set_force_feedback({"spring": Vector2.ONE})
            out["force_null_device"] = h.set_force_feedback_on(null, null)
            out["play_null"] = h.play(null, 1.0, false)
            return out

        func profiles(user) -> Dictionary:
            var p = user.profiles
            return {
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
                user.control_schemes.set_active(null), user.control_schemes.set_auto_switch(false), user.control_schemes.lock(null), user.control_schemes.unlock(),
                user.settings.set_value("s", 1.0), user.settings.set_flag("f", true), user.settings.remove("s"),
                user.settings.set_hold_to_toggle(action, true),
                user.view.set_camera(null), user.view.set_basis_override(null), user.view.set_fov_override(70.0),
                user.view.set_screen_dpi_override(null), user.view.set_pointer_viewport(null),
                user.view.set_viewport_size_override(Vector2(4, 3)), user.view.set_canvas_transform_override(null),
                user.sensors.set_poll(true), user.sensors.set_orientation_gravity_rate(1.0), user.sensors.reset_orientation(-1),
                user.rebinding.begin_session(null), user.rebinding.rebind("x", null, 0, 0), user.rebinding.rebind_part("x", 0, null, 0, 0),
                user.rebinding.clear("x"), user.rebinding.reset("x"), user.rebinding.reset_all(), user.rebinding.register_context(context),
                user.rebinding.unregister_context(context), user.rebinding.begin_capture("x", null, -1), user.rebinding.force_cancel_capture(),
                user.ownership.select_binding(action, context, "b"), user.ownership.select_injection(action), user.ownership.clear(action),
                user.haptics.play(effect, 1.0, false), user.haptics.play_on(null, effect, 1.0, false),
                user.haptics.bind(action, "triggered", effect, 1.0), user.haptics.stop(null), user.haptics.stop_effect(effect), user.haptics.stop_all(),
                user.haptics.rumble(1.0, 1.0, 0.1), user.haptics.rumble_on(null, 1.0, 1.0, 0.1), user.haptics.stop_rumble(), user.haptics.stop_rumble_on(null),
                user.haptics.set_light(Color.RED), user.haptics.set_light_on(null, Color.RED), user.haptics.set_trigger_resistance(0, null),
                user.haptics.set_trigger_resistance_on(null, 0, null), user.haptics.vibrate_handheld(10, -1.0),
                user.haptics.set_force_feedback(null), user.haptics.set_force_feedback_on(null, null), user.haptics.set_vibration_strength_setting("v"),
                user.haptics.set_force_feedback_strength_setting("f"), user.haptics.set_refresh_seconds(0.1),
                user.recording.start(""), user.recording.replay_file("user://none.json"), user.recording.stop_replay(),
                user.diagnostics.start_profiling(10), user.diagnostics.start_hardware_monitor(), user.diagnostics.stop_hardware_monitor(),
            ]

        func closed_statuses(user) -> Array:
            return [user.profiles.load(""), user.profiles.load_named("a"), user.profiles.apply_preset("a", false)]

        func closed_codes(user) -> Array:
            return [user.profiles.save(""), user.profiles.delete("a"), user.profiles.save_as("a"), user.profiles.save("user://x.json"),
                user.recording.stop(""), user.diagnostics.stop_profiling("")]

        # Reads on a closed user answer idle.
        func closed_reads(user, action, context, binding) -> Dictionary:
            return {
                "layout_id": user.layouts.get_id(), "resolve_source": user.layouts.resolve(context, binding)["source"],
                "text": user.prompts.text_for(action, 1, " / "), "list": user.prompts.list_for(action, 1, -1).size(),
                "style_override": user.prompts.get_joypad_style_override(), "version": user.prompts.get_version(),
                "active": user.control_schemes.get_active(), "setting": user.settings.get_value("s", 4.0),
                "fov": user.view.get_fov_override(), "poll": user.sensors.get_poll(), "slots": user.rebinding.get_slots().size(),
                "capturing": user.rebinding.get_current_capture() != null, "profile_list": user.profiles.list().size(),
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
        Assert.Equal(Variant.Type.Nil, r["action_unknown"].VariantType);

        user.Layouts.Set("alt");
        Assert.Equal(Key.J, user.Layouts.Resolve(context, binding).Source.Key);
        user.Close();
        // Closed: the base binding, as the class says, in C# and in GDScript.
        var closed = user.Layouts.Resolve(context, binding);
        Assert.Same(binding, closed.Binding);
        Assert.Same(binding.Source, closed.Source);
        Assert.Equal(jump.Modifiers, user.Layouts.ResolveAction(jump).Modifiers);   // the action's own (a read-only copy)
        var reads = Run(runner, "closed_reads", user, jump, context, binding);
        Assert.Same(binding.Source, reads["resolve_source"].AsGodotObject());
    }

    [Fact]
    public void ControlSchemesAndSettings_ValidateNames_AndRemoveAnswersWhetherItHadOne()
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
        rebinding.RebindCaptureCanceled += (id, _) => canceled.Add(id);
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
        // Both signals carry the status it ended with to GDScript (a cancel key: Canceled), and the handle's status is
        // final in its handler.
        Assert.Equal(new[] { $"user jump_key {(int)RebindCaptureStatus.Canceled}", $"handle {(int)RebindCaptureStatus.Canceled} {(int)RebindCaptureStatus.Canceled}" },
            runner.Get("cancel_log").AsGodotArray().Select(v => v.AsString()).ToArray());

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
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        Godot.Collections.Dictionary r;
        try { r = Run(Script(), "haptics", rig.User); }
        finally { OS.RemoveLogger(log); }
        // A valid command is accepted without an error; it returns false here only because no pad of the user's has
        // adaptive triggers or force feedback (the result says whether it went to a device: docs/sources-and-devices.md,
        // "What a command's result means").
        Assert.False(r["resistance_ok"].AsBool());
        Assert.False(r["resistance_off"].AsBool());
        Assert.False(r["force_ok"].AsBool());
        Assert.Equal(5, log.Entries.Count(e => e.Message.Contains("set_trigger_resistance", StringComparison.Ordinal)));
        Assert.Equal(3, log.Entries.Count(e => e.Message.Contains("set_force_feedback", StringComparison.Ordinal)));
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
        Assert.Equal((int)ProfileLoadStatus.InvalidName, p["apply_empty"].AsInt32());
        Assert.Equal((int)ProfileLoadStatus.InvalidName, p["load_named_bad"].AsInt32());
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
        var features = new GodotObject[] { user.Layouts, user.Prompts, user.ControlSchemes, user.View, user.Sensors, user.Rebinding,
                                           user.Profiles, user.Ownership, user.Haptics, user.Recording, user.Diagnostics };
        user.Close();
        var runner = Script();

        var changes = runner.Call("closed_changes", user, jump, context, binding, new HapticEffect()).AsGodotArray();
        Assert.Equal(64, changes.Count);
        for (int i = 0; i < changes.Count; i++)
            Assert.True(changes[i].VariantType == Variant.Type.Nil || (changes[i].VariantType == Variant.Type.Bool && !changes[i].AsBool()),
                $"change {i} answered {changes[i]} on a closed user");
        Assert.All(runner.Call("closed_codes", user).AsGodotArray(), code => Assert.Equal((int)Error.Unavailable, code.AsInt32()));
        Assert.All(runner.Call("closed_statuses", user).AsGodotArray(), status => Assert.Equal((int)ProfileLoadStatus.None, status.AsInt32()));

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
        Assert.False(user.Prompts.ScriptCall<bool>("set_joypad_style_override", 1));
        Assert.False(user.Settings.set_value("s", 1));
        Assert.False(user.Ownership.ScriptCall<bool>("select_injection", jump));
        Assert.Null(user.Rebinding.begin_session(null));
        Assert.False(user.Haptics.ScriptCall<bool>("set_force_feedback", new Godot.Collections.Dictionary { ["spring"] = 1 }));
        Assert.Equal(Error.Unavailable, user.Profiles.save(""));
        Assert.All(features, f => Assert.Equal(user.Id, Assert.IsType<InputUser>(f.Call("get_user").AsGodotObject()).Id));
    }
}
