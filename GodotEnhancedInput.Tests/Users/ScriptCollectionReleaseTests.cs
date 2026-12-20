using System.Reflection;
using Godot;
using GodotEnhancedInput.Tests.Api;
using GodotEnhancedInput.Tests.Api.Behavior;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// #169, options A and B: every generated script form that returns a Godot collection or takes a <c>Variant</c> is
/// GDScript's alone (private, kept for scripts by its approved [ScriptReachable] entry). A collection form hands its
/// collection to <see cref="ScriptCollectionRelease"/>, and its builder releases every Variant and nested collection it
/// made (<see cref="ScriptData"/>); a form that takes a Variant disposes, when it returns, the copy of each such argument
/// Godot's glue made for the call. Godot's glue leaves the returned wrapper and the argument copies to the .NET finalizer
/// otherwise, and the finalizer's release of an object only C# holds (a device, a route, an action or context built in
/// code) swaps that object's GC handle off the engine thread ("Handle is not initialized").
/// <para>
/// The measure is the one <see cref="SignalEmitterLifetimeTests"/> uses: the native reference count of every object a
/// world holds right after the script's calls and the end of their frame, with the finalizer kept from running (a
/// no-GC region), against the count once the finalizers have run. Any reference left for the finalizer shows as a
/// difference. Each behavior row (<see cref="BehaviorCases"/>) that calls such a form is run so: the rows give every form
/// real arguments (objects, names, nulls, wrong types), and the parity rows themselves compare what the forms return
/// with the C# members.
/// </para>
/// </summary>
[Collection("Godot")]
public sealed class ScriptCollectionReleaseTests(EngineFixture fixture)
{
    private const string Reason = "GDScript's form, not C# API: its collection is released on the engine thread once Godot holds it (#169)";
    private const string ArgumentsReason = "GDScript's form, not C# API: the Variant arguments Godot's glue copies for it are released when it returns (#169)";
    private const string BothReason = "GDScript's form, not C# API: its collection is released on the engine thread once Godot holds it, and the Variant arguments Godot's glue copies for it when it returns (#169)";
    private const string CollectionArgumentsReason = "GDScript's form, not C# API: the collection wrappers Godot's glue makes for its arguments are released when it returns (#169)";

    private static bool IsCollection(Type t)
        => t == typeof(Godot.Collections.Array) || t == typeof(Godot.Collections.Dictionary)
           || (t.IsGenericType && (t.GetGenericTypeDefinition() == typeof(Godot.Collections.Array<>)
                                   || t.GetGenericTypeDefinition() == typeof(Godot.Collections.Dictionary<,>)));

    /// <summary>Every script form returning a Godot collection, as <c>Type.form</c>.</summary>
    internal static List<MethodInfo> CollectionForms()
        => GdscriptValidationTests.GdscriptTypes()
            .SelectMany(GdscriptValidationTests.SnakeCase)
            .Where(m => IsCollection(m.ReturnType))
            .ToList();

    /// <summary>Every script form that takes a Variant (an action or context by name or object, a value; option B).</summary>
    internal static List<MethodInfo> ArgumentForms()
        => GdscriptValidationTests.GdscriptTypes()
            .SelectMany(GdscriptValidationTests.SnakeCase)
            .Where(TakesVariant)
            .ToList();

    private static bool TakesVariant(MethodInfo m) => m.GetParameters().Any(p => p.ParameterType == typeof(Variant));

    private static string FormKey(MethodInfo m) => $"{m.DeclaringType!.Name}.{m.Name}";

    // ------------------------------------------------------------------
    //  The surface
    // ------------------------------------------------------------------

    /// <summary>
    /// The 52 collection forms (the four user lists of Alpha 6 and the 48 of option A) are each private, kept for
    /// scripts with the #169 reason, and no public method of the plugin returns a Godot collection to scripts.
    /// </summary>
    [Fact]
    public void EveryCollectionForm_IsPrivate_AndKeptForScriptsWithTheReleaseReason()
    {
        var forms = CollectionForms();
        Assert.Equal(52, forms.Select(FormKey).Distinct().Count());
        var wrong = forms.Where(m => m.IsPublic || m.GetCustomAttribute<ScriptReachableAttribute>()?.Reason != (TakesVariant(m) ? BothReason : Reason))
            .Select(FormKey).ToList();
        Assert.Empty(wrong);
        // And no form that returns something else is private by this rule.
        var others = GdscriptValidationTests.GdscriptTypes().SelectMany(GdscriptValidationTests.SnakeCase)
            .Where(m => !IsCollection(m.ReturnType) && m.GetCustomAttribute<ScriptReachableAttribute>()?.Reason is Reason or BothReason)
            .Select(FormKey).ToList();
        Assert.Empty(others);
    }

    /// <summary>
    /// Option B's inventory: the 145 forms that take a Variant, 31 of them collection forms and 114 not, are each private,
    /// kept for scripts with the reason that names what they release; no form without a Variant carries that reason.
    /// </summary>
    [Fact]
    public void EveryFormTakingAVariant_IsPrivate_AndKeptForScriptsWithTheArgumentReason()
    {
        var forms = ArgumentForms();
        Assert.Equal(145, forms.Select(FormKey).Distinct().Count());
        Assert.Equal(31, forms.Where(m => IsCollection(m.ReturnType)).Select(FormKey).Distinct().Count());
        var wrong = forms.Where(m => m.IsPublic || m.GetCustomAttribute<ScriptReachableAttribute>()?.Reason != (IsCollection(m.ReturnType) ? BothReason : ArgumentsReason))
            .Select(FormKey).ToList();
        Assert.Empty(wrong);
        var others = GdscriptValidationTests.GdscriptTypes().SelectMany(GdscriptValidationTests.SnakeCase)
            .Where(m => !TakesVariant(m) && m.GetCustomAttribute<ScriptReachableAttribute>()?.Reason is ArgumentsReason or BothReason)
            .Select(FormKey).ToList();
        Assert.Empty(others);
    }

    /// <summary>Each form that takes a Variant has a behavior row run below.</summary>
    [Fact]
    public void EveryFormTakingAVariant_HasARowMeasuredHere()
    {
        var measured = Rows().Select(r => r.Data).ToHashSet();
        var covered = BehaviorCases.All.Where(r => measured.Contains(r.Name)).SelectMany(r => r.Covers).ToHashSet();
        var missing = ArgumentForms().Select(FormKey).Distinct().Where(k => !covered.Contains(k)).Order(StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0, "forms taking a Variant no row measures: " + string.Join(", ", missing));
    }

    /// <summary>Each collection form has a behavior row run below, so none escapes the measure.</summary>
    [Fact]
    public void EveryCollectionForm_HasARowMeasuredHere()
    {
        var measured = Rows().Select(r => r.Data).ToHashSet();
        var covered = BehaviorCases.All.Where(r => measured.Contains(r.Name)).SelectMany(r => r.Covers).ToHashSet();
        var missing = CollectionForms().Select(FormKey).Distinct().Where(k => !covered.Contains(k)).Order(StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0, "collection forms no row measures: " + string.Join(", ", missing));
    }

    // ------------------------------------------------------------------
    //  Nothing left for the finalizer
    // ------------------------------------------------------------------

    public static TheoryData<string> Rows()
    {
        var forms = CollectionForms().Concat(ArgumentForms()).Concat(CollectionArgumentForms()).Select(FormKey).ToHashSet();
        var data = new TheoryData<string>();
        foreach (var row in BehaviorCases.All)
            if (row.Covers.Any(forms.Contains)) data.Add(row.Name);
        return data;
    }

    /// <summary>
    /// The forms that take a typed Godot collection (an Array of devices, a pose Dictionary): Godot's glue makes that
    /// parameter's C# wrapper for the call, which the generated form disposes when it returns (#169, the owner's
    /// 2026-12-20 decision on the residual of options A and B); the collection and its elements stay the script's.
    /// </summary>
    internal static List<MethodInfo> CollectionArgumentForms()
        => GdscriptValidationTests.GdscriptTypes()
            .SelectMany(GdscriptValidationTests.SnakeCase)
            .Where(m => m.GetParameters().Any(p => IsCollection(p.ParameterType)))
            .ToList();

    /// <summary>
    /// The three forms that take a typed collection are each private, kept for scripts with the reason that names what
    /// they release, and no other form carries that reason.
    /// </summary>
    [Fact]
    public void EveryFormTakingACollection_IsPrivate_AndKeptForScriptsWithTheCollectionArgumentReason()
    {
        var forms = CollectionArgumentForms();
        Assert.Equal(new[] { "EnhancedInput.set_device_pose", "InputRoute.with_devices", "InputRoute.without_devices" },
            forms.Select(FormKey).Distinct().Order(StringComparer.Ordinal));
        var wrong = forms.Where(m => m.IsPublic || m.GetCustomAttribute<ScriptReachableAttribute>()?.Reason != CollectionArgumentsReason)
            .Select(FormKey).ToList();
        Assert.Empty(wrong);
        var others = GdscriptValidationTests.GdscriptTypes().SelectMany(GdscriptValidationTests.SnakeCase)
            .Where(m => !forms.Contains(m) && m.GetCustomAttribute<ScriptReachableAttribute>()?.Reason is CollectionArgumentsReason)
            .Select(FormKey).ToList();
        Assert.Empty(others);
    }

    /// <summary>Each form that takes a typed collection has a behavior row run below, and no row is left out.</summary>
    [Fact]
    public void EveryFormTakingACollection_HasARowMeasuredHere()
    {
        var measured = Rows().Select(r => r.Data).ToHashSet();
        var covered = BehaviorCases.All.Where(r => measured.Contains(r.Name)).SelectMany(r => r.Covers).ToHashSet();
        var missing = CollectionArgumentForms().Select(FormKey).Distinct().Where(k => !covered.Contains(k)).Order(StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0, "forms taking a collection no row measures: " + string.Join(", ", missing));
        var forms = CollectionForms().Concat(ArgumentForms()).Concat(CollectionArgumentForms()).Select(FormKey).ToHashSet();
        Assert.Empty(BehaviorCases.All.Where(r => r.Covers.Any(forms.Contains) && !measured.Contains(r.Name)).Select(r => r.Name));
    }

    /// <summary>
    /// A row's script, run once to settle what it creates, then again in a no-GC region: by the end of its frame no
    /// wrapper waits, and the finalizers, once run, change the reference count of no object the world holds, the
    /// actions, contexts and values the script passed included (option B).
    /// </summary>
    [Theory]
    [MemberData(nameof(Rows))]
    public void AReleasedFormRow_LeavesNothingForTheFinalizer(string name)
    {
        var row = BehaviorCases.All.Single(r => r.Name == name);
        using var w = new ParityWorld();
        row.Arrange?.Invoke(w);
        var runner = Runner(row);
        Run(runner, w);   // what the row creates on its first run (a capture, a playing effect) settles
        var watched = Watched(w).ToList();
        fixture.Frame(0);
        LifecycleBoundsTests.Collect();

        int[] inside = null;
        NoGC(() =>
        {
            Run(runner, w);
            fixture.Frame(0);
            Assert.False(ScriptCollectionRelease.Waiting, "a wrapper still waits after the frame");
            inside = Refs(watched);
        });
        LifecycleBoundsTests.Collect();
        var after = Refs(watched);
        var left = watched.Select((o, i) => (o, i)).Where(x => after[x.i] != inside[x.i])
            .Select(x => $"{Describe(x.o)}: {inside[x.i]} after the frame, {after[x.i]} once the finalizers ran").ToList();
        Assert.True(left.Count == 0, $"{name} ({string.Join(", ", row.Covers)}) left references for the finalizer:\n" + string.Join("\n", left));
    }

    // ------------------------------------------------------------------
    //  The script's collection
    // ------------------------------------------------------------------

    private const string KeeperSource = """
        extends RefCounted
        var kept := {}
        var parts := {}
        func keep(w) -> void:
            var u = w.user
            kept["state"] = u.get_state("jump")
            kept["all"] = u.get_all_states()
            kept["devices"] = w.host.get_devices()
            kept["usable"] = u.get_usable_devices()
            kept["contexts"] = u.get_contexts()
            kept["slots"] = u.rebinding.get_slots()
            kept["prompts"] = u.prompts.list("jump", -1)
            kept["resolved"] = u.layouts.resolve_action("jump")
            kept["value"] = u.read("move")
            parts["log"] = kept["state"]["event_log"]
            parts["lanes"] = kept["value"]["lanes"]
            parts["slot"] = kept["slots"][0]
            parts["device"] = kept["devices"][0]
        # The results again, and whether each is a new collection, not the one kept.
        func fresh(w) -> Dictionary:
            var u = w.user
            var again = {
                "state": u.get_state("jump"), "all": u.get_all_states(), "devices": w.host.get_devices(),
                "usable": u.get_usable_devices(), "contexts": u.get_contexts(), "slots": u.rebinding.get_slots(),
                "prompts": u.prompts.list("jump", -1), "resolved": u.layouts.resolve_action("jump"), "value": u.read("move"),
            }
            var same := []
            for k in again:
                if is_same(again[k], kept[k]): same.append(k)
            return {"same": same, "again": again}
        # The script changes what it keeps, nested parts included.
        func change() -> void:
            kept["state"]["press_count"] = -1
            kept["state"]["event_log"].clear()
            kept["all"].clear()
            kept["devices"].reverse()
            kept["devices"].append(null)
            kept["usable"].clear()
            kept["contexts"].clear()
            kept["slots"][0]["id"] = "changed"
            kept["prompts"].clear()
            kept["resolved"].clear()
            kept["value"]["lanes"].clear()
        func drop_parents() -> void:
            kept.clear()
        func read_parts() -> Array:
            return [parts["log"].size(), parts["lanes"].size(), parts["slot"]["id"], parts["device"].get_id()]
        func summary() -> Array:
            return [kept["state"]["press_count"], kept["state"]["event_log"].size(), kept["all"].size(), kept["devices"].size(),
                kept["devices"].back(), kept["usable"].size(), kept["contexts"].size(), kept["slots"][0]["id"], kept["prompts"].size(),
                kept["resolved"].size(), kept["value"]["lanes"].size()]
        """;

    internal static ParityWorld Pressed()
    {
        var w = new ParityWorld();
        // A rebindable binding, so the user has a slot.
        var key = w.Game.Add(w.Jump, InputSource.ForKey(Key.J));
        key.RebindId = "jump_key";
        w.Game.NotifyBindingsChanged();
        w.Press(w.User, Key.Space, true);
        w.Press(w.User, Key.D, true);
        return w;
    }

    /// <summary>
    /// What a script keeps is its own: across frames and collections, changed by the script, with nested parts kept
    /// after their parent is dropped; another call returns new collections the change does not reach.
    /// </summary>
    [Fact]
    public void WhatAScriptKeeps_IsItsOwn_AcrossFrames_ChangedOrTakenApart()
    {
        using var w = Pressed();
        var keeper = Script(KeeperSource);
        Do(keeper, "keep", w.Objects);
        var kept = Strings(keeper, "summary");
        fixture.Frame(0);
        LifecycleBoundsTests.Collect();
        fixture.Frame(0);
        Assert.Equal(kept, Strings(keeper, "summary"));   // unchanged by the release and the finalizers
        Assert.Equal(w.User.GetState(w.Jump).PressCount.ToString(), kept[0]);

        using (var fresh = keeper.Call("fresh", w.Objects))
        using (var data = fresh.AsGodotDictionary())
        using (var same = data["same"])
            Assert.Empty(same.AsGodotArray());              // every call answers a new collection

        Do(keeper, "change");
        fixture.Frame(0);
        LifecycleBoundsTests.Collect();
        var changed = Strings(keeper, "summary");
        Assert.Equal(new[] { "-1", "0", "0" }, changed[..3]);
        Assert.Equal("<null>", changed[4]);
        Assert.Equal("changed", changed[7]);

        // The change reached neither the plugin nor a new call.
        Assert.NotEqual(-1, w.User.GetState(w.Jump).PressCount);
        using (var fresh = keeper.Call("fresh", w.Objects))
        using (var data = fresh.AsGodotDictionary())
        using (var again = data["again"])
        using (var d = again.AsGodotDictionary())
        {
            Assert.Equal(w.User.GetState(w.Jump).PressCount, d["state"].AsGodotDictionary()["press_count"].AsInt32());
            Assert.Equal(w.Host.Devices.Count, d["devices"].AsGodotArray().Count);
            Assert.Equal("jump_key", d["slots"].AsGodotArray<Godot.Collections.Dictionary>()[0]["id"].AsString());
        }

        var parts = Strings(keeper, "read_parts");
        Do(keeper, "drop_parents");
        fixture.Frame(0);
        LifecycleBoundsTests.Collect();
        Assert.Equal(parts, Strings(keeper, "read_parts"));   // nested parts outlive the collections they came in
    }

    // ------------------------------------------------------------------
    //  Calls the release has to get right
    // ------------------------------------------------------------------

    private const string CallsSource = """
        extends RefCounted
        var nested := []
        var counted := 0
        func many(w, times: int) -> int:
            var total := 0
            for i in times:
                total += w.user.get_all_states().size() + w.host.get_devices().size() + w.user.get_state("jump").size()
            return total
        # A form called from a handler the plugin raises while another form is running (rebind raises Rebound).
        func connect_nested(w) -> void:
            w.user.rebinding.connect("BindingsChanged", func() -> void:
                counted += 1
                nested.append([w.user.rebinding.get_slots().size(), w.user.get_state("jump").size(), w.host.get_devices().size()]))
        func rebind(w, path: String) -> Dictionary:
            return w.user.rebinding.rebind("jump_key", path, 0, 0)
        func from_thread(w) -> Array:
            var thread := Thread.new()
            thread.start(func() -> Array: return [w.host.get_devices().size(), w.user.get_state("jump").size()])
            return thread.wait_to_finish()
        func on_main(w) -> Array:
            return [w.host.get_devices().size(), w.user.get_state("jump").size()]
        func closed(user) -> Array:
            return [user.get_state("jump"), user.get_all_states(), user.get_usable_devices(), user.rebinding.get_slots()]
        func custom(user) -> Variant:
            return user.get_custom("glove")
        func route_devices(route) -> Array:
            return route.get_devices()
        """;

    /// <summary>A thousand calls in one frame keep one wrapper waiting, and the frame's end releases it.</summary>
    [Fact]
    public void ManyCallsInAFrame_KeepOneWrapperWaiting_UntilItsEnd()
    {
        using var w = Pressed();
        var calls = Script(CallsSource);
        var watched = Watched(w);
        fixture.Frame(0);
        LifecycleBoundsTests.Collect();
        var baseline = Refs(watched);
        NoGC(() =>
        {
            Assert.True(Int(calls, "many", w.Objects, 1000) > 0);
            Assert.True(ScriptCollectionRelease.Waiting);
            fixture.Frame(0);
            Assert.False(ScriptCollectionRelease.Waiting);
            Assert.Equal(baseline, Refs(watched));
        });
    }

    /// <summary>
    /// Forms called by a script's handler while the plugin runs another form
    /// (rebind raises BindingsChanged before it returns) answer whole, each releasing the one before it once Godot has it,
    /// and the outer form's result is intact.
    /// </summary>
    [Fact]
    public void FormsCalledWhileAnotherFormRuns_AnswerWhole_AndTheOuterResultIsIntact()
    {
        using var w = Pressed();
        var calls = Script(CallsSource);
        Do(calls, "connect_nested", w.Objects);
        var watched = Watched(w);
        fixture.Frame(0);
        LifecycleBoundsTests.Collect();
        int[] inside = null;
        NoGC(() =>
        {
            using (var result = calls.Call("rebind", w.Objects, "key:k"))
            using (var data = result.AsGodotDictionary())
            {
                Assert.True(data["applied"].AsBool());
                Assert.Equal("jump_key", data["id"].AsString());
                Assert.Equal(Key.K, data["source"].As<InputSource>().Key);
            }
            fixture.Frame(0);
            inside = Refs(watched);
        });
        LifecycleBoundsTests.Collect();
        Assert.Equal(inside, Refs(watched));
        Assert.True(calls.Get("counted").AsInt32() >= 1);
        using var nested = calls.Get("nested");
        var answer = nested.AsGodotArray()[0].AsGodotArray();
        Assert.Equal(w.User.Rebinding.GetSlots().Count, answer[0].AsInt32());
        Assert.True(answer[1].AsInt32() > 0);
        Assert.Equal(w.Host.Devices.Count, answer[2].AsInt32());
        Assert.Equal(Key.K, w.User.Rebinding.GetSlot("jump_key").CurrentSource.Key);   // the rebind's side effect
    }

    /// <summary>
    /// A form called on another thread (unsupported: the plugin is used on the main thread) answers the same, and is
    /// not kept: only that thread knows when Godot is done with its wrapper, which is left to the finalizer as before.
    /// This is the one call path still exposed to the finalizer's release (a limitation, reported in the docs).
    /// </summary>
    [Fact]
    public void AFormOnAnotherThread_AnswersTheSame_AndIsNotKept()
    {
        using var w = Pressed();
        var calls = Script(CallsSource);
        fixture.Frame(0);
        var main = Strings(calls, "on_main", w.Objects);
        fixture.Frame(0);
        Assert.False(ScriptCollectionRelease.Waiting);
        var other = Strings(calls, "from_thread", w.Objects);
        Assert.Equal(main, other);
        Assert.False(ScriptCollectionRelease.Waiting);
    }

    /// <summary>
    /// A route's devices before any host has a user of it, and a closed user's collections after its host is freed:
    /// the refusal's neutral answers (empty lists, null) are released the same way.
    /// </summary>
    [Fact]
    public void BeforeAHostAndAfterItIsFreed_TheAnswersAreReleasedAlike()
    {
        var route = InputRoute.Manual();
        var calls = Script(CallsSource);
        fixture.Frame(0);
        using (var devices = calls.Call("route_devices", route))
            Assert.Empty(devices.AsGodotArray());
        Assert.True(ScriptCollectionRelease.Waiting);
        fixture.Frame(0);
        Assert.False(ScriptCollectionRelease.Waiting);

        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var user = host.CreateUser(InputRoute.Manual());
        user.PushContext(Make.Context("game", Make.Bind(Make.Action("jump"), Key.Space)));
        host.Tick(Rig.Dt);
        host.Free();   // the user closes with its host
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            using var answers = calls.Call("closed", user);
            var a = answers.AsGodotArray();
            Assert.Equal(Variant.Type.Nil, a[0].VariantType);
            Assert.Empty(a[1].AsGodotArray());
            Assert.Empty(a[2].AsGodotArray());
            Assert.Empty(a[3].AsGodotArray());
            Assert.NotEmpty(log.Entries);   // each refusal says why
        }
        finally { OS.RemoveLogger(log); }
        Assert.True(ScriptCollectionRelease.Waiting);
        fixture.Frame(0);
        Assert.False(ScriptCollectionRelease.Waiting);
    }

    /// <summary>
    /// Two hosts, each with users, and users created and closed again and again: every form's wrapper released,
    /// nothing left for the finalizer on either host's objects.
    /// </summary>
    [Fact]
    public void TwoHosts_AndUsersCreatedAndClosedRepeatedly_LeaveNothingForTheFinalizer()
    {
        using var a = Pressed();
        using var b = Pressed();
        var calls = Script(CallsSource);
        var watched = Watched(a).Concat(Watched(b)).ToList();
        using var objects = new Godot.Collections.Dictionary();
        using (Variant h = a.Host) objects["host"] = h;
        fixture.Frame(0);
        LifecycleBoundsTests.Collect();
        int[] inside = null;
        NoGC(() =>
        {
            for (int i = 0; i < 20; i++)
            {
                var extra = a.NewUser($"extra{i}");
                using (Variant u = extra) objects["user"] = u;
                Assert.True(Int(calls, "many", objects, 3) > 0);
                Assert.True(Int(calls, "many", b.Objects, 3) > 0);
                extra.Close();
            }
            fixture.Frame(0);
            inside = Refs(watched);
        });
        LifecycleBoundsTests.Collect();
        Assert.Equal(inside, Refs(watched));
    }

    /// <summary>
    /// A custom payload that cannot give itself to GDScript makes get_custom refuse with an error and null: nothing was
    /// built before the payload was converted, so nothing is left, and the next call answers normally.
    /// </summary>
    [Fact]
    public void APayloadThatThrows_RefusesTheRead_AndLeavesNothingHalfBuilt()
    {
        using var w = new ParityWorld();
        var glove = Make.Action("glove", ActionValueKind.Custom);
        w.User.PushContext(Make.Context("gloves", Make.Bind(glove, Key.G)));
        var injection = w.User.BeginInjection(glove, ActionValue.FromCustom(new ThrowingPayload(), ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated));
        w.Tick();
        Assert.True(injection.IsActive);
        var calls = Script(CallsSource);
        var watched = Watched(w).Append(glove).ToList();
        fixture.Frame(0);
        LifecycleBoundsTests.Collect();
        using Variant user = w.User;
        // The error, with a logger, first: a logger's call gets the script's backtrace, whose locals (the user) its
        // Godot array leaves to the finalizer, so the measure below runs without one.
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            using (var answer = calls.Call("custom", user))
                Assert.True(answer.VariantType == Variant.Type.Nil, answer.ToString());
            Assert.Contains(log.Entries, e => e.Message.Contains("could not be given to GDScript", StringComparison.Ordinal));
        }
        finally { OS.RemoveLogger(log); }
        fixture.Frame(0);
        LifecycleBoundsTests.Collect();
        int[] inside = null;
        NoGC(() =>
        {
            using (var answer = calls.Call("custom", user))
                Assert.Equal(Variant.Type.Nil, answer.VariantType);
            fixture.Frame(0);
            Assert.False(ScriptCollectionRelease.Waiting);
            inside = Refs(watched);
        });
        LifecycleBoundsTests.Collect();
        var after = Refs(watched);
        Assert.True(inside.SequenceEqual(after), string.Join("\n", watched.Select((o, i) => (o, i)).Where(x => inside[x.i] != after[x.i])
            .Select(x => $"{Describe(x.o)}: {inside[x.i]} after the frame, {after[x.i]} once the finalizers ran")));
        using (var states = calls.Call("many", w.Objects, 1))
            Assert.True(states.AsInt32() > 0);   // the next calls answer normally
    }

    internal sealed class ThrowingPayload : ICustomInputPayload
    {
        public string TypeId => "test.throwing/v1";
        public System.Text.Json.Nodes.JsonNode ToJson() => new System.Text.Json.Nodes.JsonObject();
        public Variant ToVariant() => throw new InvalidOperationException("no script form");
    }

    // ------------------------------------------------------------------

    private static RefCounted Runner(BehaviorCase row)
    {
        var source = new System.Text.StringBuilder("extends RefCounted\n\nfunc run(w: Dictionary):\n");
        foreach (var line in row.Gd.Replace("\r", "").Split('\n')) source.Append('\t').Append(line).Append('\n');
        return Script(source.ToString());
    }

    internal static RefCounted Script(string source)
    {
        var script = new GDScript { SourceCode = source };
        Assert.Equal(Error.Ok, script.Reload());
        var runner = new RefCounted();
        runner.SetScript(script);
        return runner;
    }

    private static void Run(RefCounted runner, ParityWorld w)
    {
        using var objects = (Variant)w.Objects;
        var log = new EngineErrorLog();   // a row may log the refusal it checks
        OS.AddLogger(log);
        try { using var result = runner.Call("run", objects); }
        finally { OS.RemoveLogger(log); }
    }

    internal static void Do(GodotObject target, StringName method, params Variant[] args)
    {
        try { using var result = target.Call(method, args); }
        finally { foreach (var arg in args) arg.Dispose(); }
    }

    private static int Int(GodotObject target, StringName method, params Variant[] args)
    {
        try
        {
            using var result = target.Call(method, args);
            return result.AsInt32();
        }
        finally { foreach (var arg in args) arg.Dispose(); }
    }

    internal static string[] Strings(GodotObject target, StringName method, params Variant[] args)
    {
        try
        {
            using var result = target.Call(method, args);
            using var array = result.AsGodotArray();
            var texts = new string[array.Count];
            for (int i = 0; i < texts.Length; i++)
            {
                using var item = array[i];
                texts[i] = item.VariantType == Variant.Type.Nil ? "<null>" : item.ToString();
            }
            return texts;
        }
        finally { foreach (var arg in args) arg.Dispose(); }
    }

    // Every RefCounted a world holds: its objects by name, the host's devices, each user's route, devices, contexts and
    // their bindings, actions and sources. Read once, before the measure.
    internal static List<RefCounted> Watched(ParityWorld w)
    {
        var seen = new HashSet<ulong>();
        var list = new List<RefCounted>();
        void Add(GodotObject o)
        {
            if (o is RefCounted r && GodotObject.IsInstanceValid(r) && seen.Add(r.GetInstanceId())) list.Add(r);
        }
        foreach (var key in w.Objects.Keys)
        {
            using var value = w.Objects[key];
            if (value.VariantType == Variant.Type.Object) Add(value.AsGodotObject());
        }
        foreach (var d in w.Host.Devices) Add(d);
        foreach (var user in w.Host.Users)
        {
            Add(user);
            Add(user.Route);
            foreach (var d in user.GetUsableDevices()) Add(d);
            foreach (var c in user.Contexts.Concat(user.Rebinding.GetKnownContexts()))
            {
                Add(c);
                foreach (var b in c.Bindings)
                {
                    Add(b);
                    Add(b.Action);
                    Add(b.Source);
                }
            }
        }
        return list;
    }

    internal static int[] Refs(List<RefCounted> watched) => watched.Select(o => o.GetReferenceCount()).ToArray();

    internal static string Describe(RefCounted o) => o switch
    {
        InputDeviceInfo d => $"device {d.Id}",
        InputUser u => $"user {u.Name}",
        EnhancedInputAction a => $"action {a.Name}",
        _ => $"{o.GetType().Name} {o.GetInstanceId()}",
    };

    internal static void NoGC(Action body)
    {
        Assert.True(GC.TryStartNoGCRegion(64 * 1024 * 1024));
        try { body(); }
        finally
        {
            if (System.Runtime.GCSettings.LatencyMode == System.Runtime.GCLatencyMode.NoGCRegion) GC.EndNoGCRegion();
        }
    }
}
