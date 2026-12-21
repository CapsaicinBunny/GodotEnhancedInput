using Godot;

namespace GodotEnhancedInput.Tests.Api;

/// <summary>
/// GDScript parity of the user's objects (users, frames, holds, scopes, subscriptions, handles, the tester): a GDScript
/// compiled at run time calls the snake_case forms, which must answer as their C# members do, and must never let an
/// exception reach the script: a wrong argument, a closed user or a closed tester gives the neutral value (false, null,
/// or the documented neutral int). A result that is not of its type (null for a bool) would mean an exception escaped.
/// </summary>
[Collection("Godot")]
public sealed class GdscriptUserParityTests
{
    private const string Source = """
        extends RefCounted

        func reads(user, actions: Dictionary) -> Dictionary:
            var out := {}
            for n in actions:
                var a = actions[n]
                out[n + ":user"] = user.get_read_status(a)
                out[n + ":process"] = user.process.get_read_status(a)
                out[n + ":has_value"] = user.has_value(a)
            out["unknown:user"] = user.get_read_status("no_such_action")
            out["unknown:process"] = user.process.get_read_status("no_such_action")
            out["wrong_type:user"] = user.get_read_status(RefCounted.new())
            return out

        func feeds(user, event) -> Dictionary:
            return {
                "direct": user.feed_at_stage(event, 0),
                "bad_stage": user.feed_at_stage(event, 9),
                "negative_stage": user.feed_at_stage(event, -1),
                "no_event": user.feed_at_stage(null, 0),
                "feed_no_event": user.feed(null),
            }

        func switches(user, from_handle, menu, pause) -> Dictionary:
            var out := {}
            var hold = user.switch_context_at(from_handle, menu, 7, {"ignore_held_sources_until_released": true})
            out["hold"] = hold
            out["hold_active"] = hold.is_active()
            out["menu_priority"] = user.get_context_priority(menu)
            out["bad_priority"] = user.force_switch_context_at(menu, pause, "high", null)
            out["float_priority"] = user.force_switch_context_at(menu, pause, 2.5, null)
            out["bad_options"] = user.force_switch_context_at(menu, pause, null, 3)
            out["unknown_option"] = user.force_switch_context_at(menu, pause, null, {"ignore": true})
            out["bad_option_value"] = user.force_switch_context_at(menu, pause, null, {"ignore_held_sources_until_released": "yes"})
            out["bad_to"] = user.force_switch_context_at(menu, RefCounted.new(), null, null)
            out["unknown_to"] = user.force_switch_context_at(menu, "no_such_context", null, null)
            out["bad_from"] = user.force_switch_context_at(12, pause, null, null)
            out["push_bad_priority"] = user.push_context_at(pause, "5", null)
            out["push_bad_context"] = user.push_context_at(RefCounted.new(), null, null)
            out["by_name"] = user.force_switch_context_at("menu", pause, 3, null)
            return out

        func clears(user) -> Dictionary:
            return {
                "bad_reason": user.clear_input_with_reason("NoSuchReason"),
                "bad_reason_type": user.clear_input_with_reason(1.5),
                "cancel_bad_reason": user.cancel_virtual_control_with_reason("stick", "NoSuchReason"),
                "cancel": user.cancel_virtual_control_with_reason("stick", "TrackingLost"),
                "clear": user.clear_input_with_reason("FocusLost"),
            }

        func handles(user, action) -> Dictionary:
            var out := {}
            var sub = user.on(action, ["started", "triggered"], func(_e): pass)
            out["sub"] = sub
            out["events"] = sub.get_events()
            out["bad_events"] = user.on(action, 1 << 9, func(_e): pass)
            var injection = user.begin_injection(action, true)
            out["injection"] = injection
            out["injection_value"] = injection.get_value()
            var hold = user.hold_virtual_control("stick", Vector2(0.5, -0.25))
            out["hold"] = hold
            out["hold_value"] = hold.get_value()
            hold.set_value(0.75)
            out["hold_value_after"] = hold.get_value()
            return out

        func event_flags(user, action, effect) -> Dictionary:
            return {
                "on_unknown": user.on(action, 1 << 9, func(_e): pass),
                "on_unknown_and_started": user.on(action, (1 << 9) | 1, func(_e): pass),
                "on_past_32_bits": user.on(action, (1 << 32) | 1, func(_e): pass),
                "on_negative": user.on(action, -1, func(_e): pass),
                "bind_unknown": user.haptics.bind(action, 1 << 9, effect, 1.0),
                "bind_unknown_and_started": user.haptics.bind(action, (1 << 9) | 1, effect, 1.0),
                "bind_past_32_bits": user.haptics.bind(action, (1 << 32) | 1, effect, 1.0),
                "bind_negative": user.haptics.bind(action, -1, effect, 1.0),
                "on_started": user.on(action, 1, func(_e): pass),
                "bind_started": user.haptics.bind(action, 1, effect, 1.0),
                "bind_all": user.haptics.bind(action, 31, effect, 1.0),
            }

        func keeps(scope, items: Array) -> Dictionary:
            var out := {}
            var kept := []
            for item in items:
                kept.append(scope.keep(item))
            out["kept"] = kept
            out["null"] = scope.keep(null)
            out["other"] = scope.keep(RefCounted.new())
            out["self"] = scope.keep(scope)
            return out

        func closed(user, action, context, hold) -> Dictionary:
            return {
                "feed_at_stage": user.feed_at_stage(InputEventKey.new(), 0),
                "switch_context_at": user.switch_context_at(hold, context, null, null),
                "clear_input_with_reason": user.clear_input_with_reason("Cleared"),
                "cancel_virtual_control_with_reason": user.cancel_virtual_control_with_reason("stick", "Cleared"),
                "get_read_status": user.get_read_status(action),
                "process_get_read_status": user.process.get_read_status(action),
            }

        func tester_misuse(t) -> Dictionary:
            var device = t.add_device("wheel", "", "")
            return {
                "tick_negative": t.tick(-1),
                "tick_for_negative": t.tick_for(-1.0),
                "tick_for_infinite": t.tick_for(INF),
                "step_negative": t.set_step_seconds(-0.5),
                "step_after": t.get_step_seconds(),
                "feed_null": t.feed(null),
                "add_device_untyped": t.add_device("", "", ""),
                "set_control_no_device": t.set_control(null, "steer", 1.0),
                "set_control_no_name": t.set_control(device, "", 1.0),
                "set_control_wrong_value": t.set_control(device, "steer", "left"),
                "set_control": t.set_control(device, "steer", 0.5),
                "remove_device": t.remove_device(device),
            }

        func tester_drive(t) -> Dictionary:
            var out := {}
            out["press"] = t.press_key(KEY_SPACE)
            out["tick"] = t.tick(1)
            out["down"] = t.get_user().is_input_down("jump")
            out["release"] = t.release_key(KEY_SPACE)
            out["tick_for"] = t.tick_for(0.05)
            out["up"] = not t.get_user().is_input_down("jump")
            out["tap"] = t.tap_key(KEY_SPACE)
            out["taps"] = t.get_user().process.get_state("jump")["release_count"]
            out["mouse"] = t.press_mouse(MOUSE_BUTTON_LEFT) and t.release_mouse(MOUSE_BUTTON_LEFT) and t.move_mouse(Vector2(3, 4))
            out["pad"] = t.press_button(JOY_BUTTON_A, 0) and t.release_button(JOY_BUTTON_A, 0) and t.set_axis(JOY_AXIS_LEFT_X, 0.5, 0)
            out["step"] = t.set_step_seconds(0.02)
            out["load"] = t.load_configuration(null)
            return out

        func tester_closed(t) -> Dictionary:
            t.close()
            return {
                "tick": t.tick(1),
                "tick_for": t.tick_for(1.0),
                "press_key": t.press_key(KEY_SPACE),
                "release_key": t.release_key(KEY_SPACE),
                "tap_key": t.tap_key(KEY_SPACE),
                "press_mouse": t.press_mouse(MOUSE_BUTTON_LEFT),
                "move_mouse": t.move_mouse(Vector2.ONE),
                "press_button": t.press_button(JOY_BUTTON_A, 0),
                "set_axis": t.set_axis(JOY_AXIS_LEFT_X, 1.0, 0),
                "feed": t.feed(InputEventKey.new()),
                "load_configuration": t.load_configuration(null),
                "set_control": t.set_control(null, "steer", 1.0),
                "remove_device": t.remove_device(null),
                "add_device": t.add_device("wheel", "", ""),
                "get_user": t.get_user(),
                "get_host": t.get_host(),
                "captures": t.get_captures().size(),
            }
        """;

    private static GodotObject Script()
    {
        var script = new GDScript { SourceCode = Source };
        Assert.Equal(Error.Ok, script.Reload());
        var reader = new RefCounted();
        reader.SetScript(script);
        return reader;
    }

    private static void IsFalse(Godot.Collections.Dictionary result, string key)
    {
        Assert.True(result.ContainsKey(key), key);
        Assert.True(result[key].VariantType == Variant.Type.Bool, $"{key} is {result[key].VariantType}, not a bool: an exception escaped");
        Assert.False(result[key].AsBool(), key);
    }

    private static void IsTrue(Godot.Collections.Dictionary result, string key)
    {
        Assert.True(result[key].VariantType == Variant.Type.Bool, $"{key} is {result[key].VariantType}, not a bool");
        Assert.True(result[key].AsBool(), key);
    }

    private static void IsNull(Godot.Collections.Dictionary result, string key)
    {
        Assert.True(result.ContainsKey(key), key);
        Assert.Null(result[key].AsGodotObject());
    }

    private static int StatusOf<T>(InputUser user, EnhancedInputAction action)
    {
        user.TryRead<T>(action, out _, out var status);
        return (int)status;
    }

    private static int FrameStatusOf<T>(InputFrame frame, EnhancedInputAction action)
    {
        frame.TryRead<T>(action, out _, out var status);
        return (int)status;
    }

    [Fact]
    public void ReadStatus_MatchesTryRead_OnTheUserAndItsFrames()
    {
        var jump = Make.Action("jump");
        var head = Make.Action("head", ActionValueKind.Pose3D);
        var idle = Make.Action("idle");
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space), Make.Bind(head, InputSource.ForVirtual("head"))));
            var script = Script();
            var actions = new Godot.Collections.Dictionary { ["jump"] = jump, ["head"] = head, ["idle"] = idle };
            for (int f = 0; f < 3; f++)
            {
                if (f == 1)
                {
                    user.Feed(Rig.KeyEvent(Key.Space, true));
                    user.Inject(head, ActionValue.FromPose(new InputPose
                    { Position = Vector3.Up, Rotation = Quaternion.Identity, Tracking = TrackingFlags.Position | TrackingFlags.Rotation }));
                }
                host.Tick(Rig.Dt);
                host.PublishFrames(InputLoop.Process);
                var read = script.Call("reads", user, actions).AsGodotDictionary();
                Assert.Equal(StatusOf<bool>(user, jump), read["jump:user"].AsInt32());
                Assert.Equal(StatusOf<InputPose>(user, head), read["head:user"].AsInt32());
                Assert.Equal(StatusOf<bool>(user, idle), read["idle:user"].AsInt32());
                Assert.Equal(FrameStatusOf<bool>(user.Process, jump), read["jump:process"].AsInt32());
                Assert.Equal(FrameStatusOf<InputPose>(user.Process, head), read["head:process"].AsInt32());
                Assert.Equal(FrameStatusOf<bool>(user.Process, idle), read["idle:process"].AsInt32());
                // has_value is get_read_status == 0.
                foreach (var a in new[] { "jump", "head", "idle" })
                    Assert.Equal(read[a + ":user"].AsInt32() == (int)ReadStatus.Value, read[a + ":has_value"].AsBool());
                Assert.Equal((int)ReadStatus.NoState, read["unknown:user"].AsInt32());
                Assert.Equal((int)ReadStatus.NoState, read["unknown:process"].AsInt32());
                Assert.Equal((int)ReadStatus.NoState, read["wrong_type:user"].AsInt32());
            }
            // The statuses did move: an idle action has no state, a tracked pose a value, an untracked one is absent.
            Assert.Equal((int)ReadStatus.NoState, StatusOf<bool>(user, idle));
            Assert.Equal((int)ReadStatus.Value, StatusOf<bool>(user, jump));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void FeedAtStage_FeedsLikeCSharp_AndRejectsWhatCSharpCannotTake()
    {
        var jump = Make.Action("jump");
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            var result = Script().Call("feeds", user, Rig.KeyEvent(Key.Space, true)).AsGodotDictionary();
            IsTrue(result, "direct");
            IsFalse(result, "bad_stage");
            IsFalse(result, "negative_stage");
            IsFalse(result, "no_event");
            IsFalse(result, "feed_no_event");
            host.Tick(Rig.Dt);
            Assert.True(user.IsInputDown(jump), "the event fed at the direct stage reached the action");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void SwitchContextAt_TakesPriorityAndOptions_AndValidatesThem()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var game = Make.Context("game");
            var menu = Make.Context("menu");
            var pause = Make.Context("pause");
            var from = user.PushContext(game);
            var result = Script().Call("switches", user, from, menu, pause).AsGodotDictionary();

            var hold = Assert.IsType<ContextHandle>(result["hold"].AsGodotObject());
            IsTrue(result, "hold_active");
            Assert.Equal(7, result["menu_priority"].AsInt32());
            Assert.False(from.IsActive);
            Assert.Same(menu, hold.Context);
            Assert.Null(user.GetContextPriority(game));
            foreach (var bad in new[] { "bad_priority", "float_priority", "bad_options", "unknown_option", "bad_option_value", "bad_to", "unknown_to", "bad_from", "push_bad_priority", "push_bad_context" })
                IsNull(result, bad);
            // A failed switch changes nothing: menu stayed at 7 until the last, valid switch (menu by name) replaced it with pause at 3.
            var byName = Assert.IsType<ContextHandle>(result["by_name"].AsGodotObject());
            Assert.Same(pause, byName.Context);
            Assert.Null(user.GetContextPriority(menu));
            Assert.False(hold.IsActive);   // switching from a context removes it for every holder
            Assert.Equal(3, user.GetContextPriority(pause));
            Assert.Equal(new[] { pause }, user.Contexts);

            // The same switch in C#: the priority is the one given.
            var csharp = user.ForceSwitchContext(pause, menu, 7);
            Assert.Equal(7, user.GetContextPriority(menu));
            Assert.True(csharp.IsActive);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ClearAndCancelWithReason_EndInputWithThatReason()
    {
        var jump = Make.Action("jump");
        var steer = Make.Action("steer", ActionValueKind.Axis1D);
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space), Make.Bind(steer, InputSource.ForVirtual("stick"))));
            user.Feed(Rig.KeyEvent(Key.Space, true));
            user.SetVirtualControl("stick", 1f);
            host.Tick(Rig.Dt);
            Assert.True(user.IsInputDown(jump));
            Assert.True(user.IsInputDown(steer));

            var result = Script().Call("clears", user).AsGodotDictionary();
            IsFalse(result, "bad_reason");
            IsFalse(result, "bad_reason_type");
            IsFalse(result, "cancel_bad_reason");
            IsTrue(result, "cancel");
            IsTrue(result, "clear");
            host.Tick(Rig.Dt);
            Assert.False(user.IsInputDown(jump));
            Assert.False(user.IsInputDown(steer));
            Assert.Equal(InputEndReason.FocusLost, user.GetState(jump).EndReason);
            Assert.Equal(InputEndReason.TrackingLost, user.GetState(steer).EndReason);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void HandleValuesAndSubscriptionEvents_MatchTheirCSharpMembers()
    {
        var jump = Make.Action("jump");
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            var result = Script().Call("handles", user, jump).AsGodotDictionary();

            var sub = Assert.IsType<ActionSubscription>(result["sub"].AsGodotObject());
            Assert.Equal(ActionEvents.Started | ActionEvents.Triggered, sub.Events);
            Assert.Equal((int)sub.Events, result["events"].AsInt32());
            IsNull(result, "bad_events");

            var injection = Assert.IsType<InjectionHandle>(result["injection"].AsGodotObject());
            var value = result["injection_value"].AsGodotDictionary();
            Assert.Equal(injection.Value.Kind.ToString(), value["kind"].AsString());
            Assert.Equal(injection.Value.Raw, value["value"].AsVector4());
            Assert.Equal(injection.Value.IsPresent, value["present"].AsBool());
            Assert.Equal(new Vector4(1, 0, 0, 0), value["value"].AsVector4());

            var hold = Assert.IsType<VirtualControlHandle>(result["hold"].AsGodotObject());
            Assert.Equal(new Vector4(0.5f, -0.25f, 0, 0), result["hold_value"].AsVector4());
            Assert.Equal(hold.Value, result["hold_value_after"].AsVector4());
            Assert.Equal(new Vector4(0.75f, 0, 0, 0), hold.Value);

            // Ended handles keep their last value, as in C#.
            injection.Release();
            hold.Release();
            Assert.Equal(new Vector4(1, 0, 0, 0), injection.ScriptDictionary("get_value")["value"].AsVector4());
            Assert.Equal(hold.Value, hold.get_value());
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ScopeKeep_ReleasesKeptHandles_AndRejectsOtherObjects()
    {
        var jump = Make.Action("jump");
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var context = Make.Context("game", Make.Bind(jump, Key.Space));
            var scope = user.CreateScope();
            var inner = user.CreateScope();
            var hold = user.PushContext(context);
            var sub = user.On(jump, ActionEvents.Triggered, _ => { });
            var injection = user.BeginInjection(jump, true);
            var stick = user.HoldVirtualControl("stick", 1f);
            var items = new Godot.Collections.Array { hold, sub, injection, stick, inner };
            var result = Script().Call("keeps", scope, items).AsGodotDictionary();

            var kept = result["kept"].AsGodotArray();
            for (int i = 0; i < items.Count; i++) Assert.Same(items[i].AsGodotObject(), kept[i].AsGodotObject());
            IsNull(result, "null");
            IsNull(result, "other");
            IsNull(result, "self");
            Assert.True(hold.IsActive && sub.IsActive && injection.IsActive && stick.IsActive && inner.IsActive);

            scope.release();
            Assert.False(hold.IsActive || sub.IsActive || injection.IsActive || stick.IsActive || inner.IsActive);
            Assert.Empty(user.Contexts);

            // Kept after the scope ended, it is released at once, as Keep does in C#.
            var late = user.PushContext(context);
            Assert.Same(late, scope.keep(late));
            Assert.False(late.IsActive);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void NewForms_OnAClosedUser_ReportAndReturnTheNeutralValue()
    {
        var jump = Make.Action("jump");
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var context = Make.Context("game", Make.Bind(jump, Key.Space));
            var hold = user.PushContext(context);
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            host.PublishFrames(InputLoop.Process);
            user.Close();
            // The hold the user had: switch_context_at takes a ContextHandle, so a context here would be refused by the
            // engine's argument conversion before the closed user is ever asked.
            var log = new EngineErrorLog();
            OS.AddLogger(log);
            Godot.Collections.Dictionary result;
            try { result = Script().Call("closed", user, jump, context, hold).AsGodotDictionary(); }
            finally { OS.RemoveLogger(log); }
            IsFalse(result, "feed_at_stage");
            IsNull(result, "switch_context_at");
            IsFalse(result, "clear_input_with_reason");
            IsFalse(result, "cancel_virtual_control_with_reason");
            // Each change is refused by the closed user, once, with its name; nothing else is reported.
            var errors = log.Entries.Where(e => e.OnMainThread).Select(e => e.Message).ToList();
            foreach (var method in new[] { "feed_at_stage", "switch_context_at", "clear_input_with_reason", "cancel_virtual_control_with_reason" })
                Assert.Single(errors, m => m.StartsWith($"[GodotEnhancedInput] {method} on {user}: ", StringComparison.Ordinal));
            Assert.Equal(4, errors.Count);
            Assert.Equal(StatusOf<bool>(user, jump), result["get_read_status"].AsInt32());
            Assert.Equal((int)ReadStatus.NoState, result["get_read_status"].AsInt32());
            Assert.Equal(FrameStatusOf<bool>(user.Process, jump), result["process_get_read_status"].AsInt32());
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Tester_DrivesInputFromGDScript_AsItsCSharpMembersDo()
    {
        var jump = Make.Action("jump");
        var tester = new InputTester();
        try
        {
            tester.User.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            var result = Script().Call("tester_drive", tester).AsGodotDictionary();
            foreach (var key in new[] { "press", "tick", "down", "release", "tick_for", "up", "tap", "mouse", "pad", "step", "load" })
                IsTrue(result, key);
            Assert.Equal(1, result["taps"].AsInt32());
            Assert.Equal(0.02, tester.StepSeconds);
        }
        finally { tester.Close(); }
    }

    [Fact]
    public void Tester_WrongArguments_AndAClosedTester_NeverThrowIntoGDScript()
    {
        var tester = new InputTester();
        try
        {
            var result = Script().Call("tester_misuse", tester).AsGodotDictionary();
            foreach (var key in new[] { "tick_negative", "tick_for_negative", "tick_for_infinite", "step_negative", "feed_null", "set_control_no_device", "set_control_no_name", "set_control_wrong_value" })
                IsFalse(result, key);
            Assert.Equal(1.0 / 60.0, result["step_after"].AsDouble());
            IsNull(result, "add_device_untyped");
            IsTrue(result, "set_control");
            IsTrue(result, "remove_device");

            var closed = Script().Call("tester_closed", tester).AsGodotDictionary();
            foreach (var key in new[] { "tick", "tick_for", "press_key", "release_key", "tap_key", "press_mouse", "move_mouse", "press_button", "set_axis", "feed", "load_configuration", "set_control", "remove_device" })
                IsFalse(closed, key);
            IsNull(closed, "add_device");
            IsNull(closed, "get_user");
            IsNull(closed, "get_host");
            Assert.Equal(0, closed["captures"].AsInt32());
            Assert.Throws<ObjectDisposedException>(() => tester.Tick());   // C# still throws
        }
        finally { tester.Close(); }
    }
    [Fact]
    public void EventFlags_TheSameForOnAndHapticsBind_UnknownBitsAreAnError()
    {
        var jump = Make.Action("jump");
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
            var result = Script().Call("event_flags", user, jump, new HapticEffect()).AsGodotDictionary();
            foreach (var bad in new[] { "on_unknown", "on_unknown_and_started", "on_past_32_bits", "on_negative",
                                         "bind_unknown", "bind_unknown_and_started", "bind_past_32_bits", "bind_negative" })
                IsNull(result, bad);
            foreach (var good in new[] { "on_started", "bind_started", "bind_all" })
                Assert.IsType<ActionSubscription>(result[good].AsGodotObject());
        }
        finally { host.Free(); }
    }
}
