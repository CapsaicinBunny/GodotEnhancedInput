using Godot;
using GodotEnhancedInput.Tests.Api.Behavior;
using static GodotEnhancedInput.Tests.Users.ScriptCollectionReleaseTests;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// #169, option B: a generated form that takes a <c>Variant</c> disposes, when it returns, the copy of each such
/// argument Godot's glue made for the call, on every path: a refusal, an early return, an exception inside the call, a
/// call made from inside another. Only that copy is released: what the argument names (an action, a context, a value)
/// stays the game's, and what a form keeps from it (a pushed context, a subscription's callable) stays valid. The
/// measure is <see cref="ScriptCollectionReleaseTests"/>': the native reference counts of the world's objects after the
/// calls, in a no-GC region, against the counts once the finalizers have run.
/// </summary>
[Collection("Godot")]
public sealed class ScriptArgumentReleaseTests(EngineFixture fixture)
{
    private const string Source = """
        extends RefCounted
        var log := []
        var handles := []
        func note(tag: String) -> void:
            log.append(tag)
        # Refused arguments: the wrong kind of object, a wrong value, a name nobody has.
        func refused(w) -> Array:
            return [
                w.user.is_input_down(w.game), w.user.was_pressed(w.menu), w.user.push_context(w.jump),
                w.user.set_context_priority(w.game, "high"), w.user.push_context_at(w.menu, 5, {"bogus": 1}),
                w.user.inject(w.jump, "text"), w.host.find_action(w.game), w.user.get_state(w.game),
                w.user.get_vector2(w.pad), w.user.on_triggered(w.jump, 12), w.user.is_input_down(null),
            ]
        # A closed user refuses a change before it looks the action or context up.
        func closed(w) -> Array:
            return [w.other.push_context(w.menu), w.other.set_context_priority(w.game, 1), w.other.inject(w.jump, true),
                    w.other.is_input_down(w.jump), w.other.on_triggered(w.jump, func() -> void: pass)]
        # Accepted arguments, and what the forms keep from them.
        func accepted(w) -> Array:
            var handle = w.user.push_context_at(w.menu, 3, {"ignore_held_sources_until_released": true})
            handles.append(handle)
            return [handle != null, w.user.is_input_down(w.jump), w.user.get_state(w.jump).size(), w.host.find_action(w.jump) == w.jump]
        func release_handles() -> void:
            for h in handles:
                h.release()
            handles.clear()
        # Subscriptions through the user's forms and a scope's (which call the user's by name).
        func subscribe(w, owner: Node) -> void:
            handles.append(w.user.on_triggered(w.jump, func() -> void: log.append("gd")))
            var scope = w.user.create_scope(owner)
            handles.append(scope)
            scope.on_triggered(w.jump, func() -> void: log.append("scope"))
        # A callback that calls forms with the objects while the plugin is raising the event (reentrant).
        func subscribe_nested(w) -> void:
            handles.append(w.user.on_triggered(w.jump, func() -> void:
                log.append([w.user.is_input_down(w.jump), w.user.get_state(w.jump).size() > 0, w.user.set_context_priority(w.game, 2)])))
        func custom(user, action):
            return user.get_custom(action)
        # Collections the script keeps, passed to the forms that take a typed collection, then used and passed again.
        var kept_devices := []
        var kept_pose := {}
        func collections(w) -> Array:
            kept_devices = [w.pad]
            var route = w.host.device_route([w.pad2]).with_devices(kept_devices)
            kept_devices.append(w.pad2)
            var narrowed = route.without_devices(kept_devices)
            kept_pose = {"position": Vector3(1, 2, 3), "rotation": Quaternion.IDENTITY, "tracking": 3}
            var posed = w.host.set_device_pose("parity", 0, "grip", kept_pose)
            var posed_again = w.host.set_device_pose("parity", 0, "grip", kept_pose)
            # A temporary pose that also holds a device (a key the pose ignores): freed with the call, not by the finalizer.
            var posed_holding = w.host.set_device_pose("parity", 0, "grip", {"position": Vector3(1, 2, 3), "note": w.pad})
            return [route.get_devices().size(), narrowed.get_devices().size(), kept_devices.size(),
                    kept_devices[0] == w.pad and kept_devices[1] == w.pad2, kept_pose["position"] == Vector3(1, 2, 3),
                    posed and posed_again and posed_holding, route.with_devices([1]) == null]
        func kept() -> Array:
            return [kept_devices.size(), kept_devices[0], kept_devices[1], kept_pose.size(), kept_pose["position"]]
        """;

    private (ParityWorld w, RefCounted calls, List<RefCounted> watched) Setup(bool menuHeld = true)
    {
        var w = new ParityWorld();
        if (menuHeld) w.User.PushContext(w.Menu, 1);
        var calls = Script(Source);
        fixture.Frame(0);
        return (w, calls, Watched(w).Append(w.Menu).Distinct().ToList());
    }

    // Runs the calls once (what they create settles), then again in a no-GC region, and returns what the finalizers changed.
    private List<string> LeftForTheFinalizer(List<RefCounted> watched, Action calls)
    {
        calls();
        fixture.Frame(0);
        LifecycleBoundsTests.Collect();
        int[] inside = null;
        NoGC(() =>
        {
            calls();
            fixture.Frame(0);
            Assert.False(ScriptCollectionRelease.Waiting);
            inside = Refs(watched);
        });
        LifecycleBoundsTests.Collect();
        var after = Refs(watched);
        return watched.Select((o, i) => (o, i)).Where(x => inside[x.i] != after[x.i])
            .Select(x => $"{Describe(x.o)}: {inside[x.i]} after the frame, {after[x.i]} once the finalizers ran").ToList();
    }

    [Fact]
    public void RefusedArguments_AreReleased_AndChangeNothing()
    {
        var (w, calls, watched) = Setup();
        using (w)
        {
            var priority = w.User.GetContextPriority(w.Game);
            var contexts = w.User.Contexts.ToList();
            var left = LeftForTheFinalizer(watched, () => Do(calls, "refused", w.Objects));
            Assert.True(left.Count == 0, string.Join("\n", left));
            Assert.Equal(priority, w.User.GetContextPriority(w.Game));
            Assert.Equal(contexts, w.User.Contexts.ToList());
            Assert.Equal(0, w.User.GetState(w.Jump).PressCount);
        }
    }

    [Fact]
    public void AClosedUser_RefusesBeforeTheLookup_AndReleasesTheArguments()
    {
        var (w, calls, watched) = Setup();
        using (w)
        {
            w.Other.Close();
            var left = LeftForTheFinalizer(watched, () => Do(calls, "closed", w.Objects));
            Assert.True(left.Count == 0, string.Join("\n", left));
            Assert.DoesNotContain(w.Menu, w.Other.Contexts);
        }
    }

    [Fact]
    public void WhatAFormKeepsFromItsArguments_StaysTheGames_AfterTheCopiesAreReleased()
    {
        var (w, calls, watched) = Setup(menuHeld: false);
        using (w)
        {
            var left = LeftForTheFinalizer(watched, () =>
            {
                using var result = calls.Call("accepted", w.Objects);
                using var answers = result.AsGodotArray();
                using (var pushed = answers[0]) Assert.True(pushed.AsBool());
                using (var found = answers[3]) Assert.True(found.AsBool(), "find_action answers the very action passed");
                Assert.Contains(w.Menu, w.User.Contexts);
                Assert.Equal(3, w.User.GetContextPriority(w.Menu));
                Do(calls, "release_handles");
            });
            Assert.True(left.Count == 0, string.Join("\n", left));
            // The menu the script pushed and released is the game's still: valid, named, bound as before.
            Assert.True(GodotObject.IsInstanceValid(w.Menu));
            Assert.Equal("menu", w.Menu.Name);
            Assert.NotEmpty(w.Menu.Bindings);
        }
    }

    [Fact]
    public void MixedLanguageCallbacks_EachArriveOnce_InSubscriptionOrder_AndTheArgumentsAreReleased()
    {
        var (w, calls, watched) = Setup();
        using (w)
        {
            w.User.OnTriggered(w.Jump, () => Do(calls, "note", "cs"));
            var left = LeftForTheFinalizer(watched, () =>
            {
                Do(calls, "subscribe", w.Objects, w.Host);
                w.Press(w.User, Key.Space, true);
                w.Press(w.User, Key.Space, false);
                Do(calls, "release_handles");   // the scope's release ends its subscription; the user's subscription ends too
            });
            Assert.True(left.Count == 0, string.Join("\n", left));
            // Two runs (the settling one and the measured one): each listener once a press, C# first as it subscribed first.
            Assert.Equal(new[] { "cs", "gd", "scope", "cs", "gd", "scope" }, Strings(calls, "get", "log"));

            Do(calls, "set", "log", new Godot.Collections.Array());
            w.Press(w.User, Key.Space, true);
            w.Press(w.User, Key.Space, false);
            Assert.Equal(new[] { "cs" }, Strings(calls, "get", "log"));
        }
    }

    [Fact]
    public void FormsCalledFromACallbackTheyRaise_ReleaseEveryLevel()
    {
        var (w, calls, watched) = Setup();
        using (w)
        {
            Do(calls, "subscribe_nested", w.Objects);
            var left = LeftForTheFinalizer(watched, () =>
            {
                w.Press(w.User, Key.Space, true);
                w.Press(w.User, Key.Space, false);
            });
            Assert.True(left.Count == 0, string.Join("\n", left));
            Assert.Equal(new[] { "[true, true, true]", "[true, true, true]" }, Strings(calls, "get", "log"));
            Assert.Equal(2, w.User.GetContextPriority(w.Game));
        }
    }

    [Fact]
    public void AnExceptionInsideTheCall_StillReleasesTheArguments()
    {
        var (w, calls, watched) = Setup();
        using (w)
        {
            var glove = Make.Action("glove", ActionValueKind.Custom);
            w.User.PushContext(Make.Context("gloves", Make.Bind(glove, Key.G)));
            w.User.BeginInjection(glove, ActionValue.FromCustom(new ThrowingPayload(), ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated));
            w.Tick();
            watched.Add(glove);
            var left = LeftForTheFinalizer(watched, () =>
            {
                using Variant user = w.User, action = glove;
                using var answer = calls.Call("custom", user, action);
                Assert.Equal(Variant.Type.Nil, answer.VariantType);   // the payload threw: the read is refused
            });
            Assert.True(left.Count == 0, string.Join("\n", left));
        }
    }

    /// <summary>
    /// The forms that take a typed collection (<c>with_devices</c>, <c>without_devices</c>, <c>set_device_pose</c>) dispose
    /// the wrapper Godot's glue made for the script's collection, and only that: the array and dictionary the script keeps
    /// hold the same devices and values afterwards, can be changed and passed again, and stay valid across frames; a
    /// refused array (an element that is no device) is released too. Nothing is left for the finalizer, the devices included,
    /// also a device held only by a temporary pose dictionary (the control for <c>set_device_pose</c>, whose pose values
    /// are otherwise plain values a reference count cannot see).
    /// </summary>
    [Fact]
    public void ACollectionTheScriptPasses_StaysTheScripts_AfterItsWrapperIsReleased()
    {
        var (w, calls, watched) = Setup();
        using (w)
        {
            watched.AddRange(new RefCounted[] { w.Pad, w.Pad2 });
            var left = LeftForTheFinalizer(watched.Distinct().ToList(), () =>
            {
                using var result = calls.Call("collections", w.Objects);
                using var answers = result.AsGodotArray();
                Assert.Equal(new[] { "2", "0", "2", "true", "true", "true", "true" }, answers.Select(a => { using (a) return a.ToString().ToLowerInvariant(); }));
            });
            Assert.True(left.Count == 0, string.Join("\n", left));
            fixture.Frame(0);
            fixture.Frame(0);
            using var kept = calls.Call("kept");
            using var values = kept.AsGodotArray();
            using (var count = values[0]) Assert.Equal(2, count.AsInt32());
            using (var first = values[1]) Assert.Same(w.Pad, first.AsGodotObject());
            using (var second = values[2]) Assert.Same(w.Pad2, second.AsGodotObject());
            using (var poseKeys = values[3]) Assert.Equal(3, poseKeys.AsInt32());
            using (var position = values[4]) Assert.Equal(new Vector3(1, 2, 3), position.AsVector3());
        }
    }
}
