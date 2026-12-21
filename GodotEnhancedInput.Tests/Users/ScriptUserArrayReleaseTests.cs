using System.Reflection;
using System.Threading;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// #169, Defect B: GDScript's four lists of users (<c>get_users</c>, <c>get_device_users</c>,
/// <c>get_reconnect_candidates</c>, <c>InputJoinAdapter.get_users</c>). Godot's glue copies a returned array and leaves
/// its C# wrapper to the .NET finalizer, whose release of the users races the engine thread raising their C# signals
/// (a typed handler missed signals; the engine aborted). The four are private adapters now, not C# API, and
/// <see cref="ScriptCollectionRelease"/> disposes each wrapper on the engine thread: at the next adapter call or at the end
/// of the frame. These tests count the users' native references with the finalizer kept from running (a no-GC region),
/// so a reference released by the finalizer instead would show.
/// </summary>
[Collection("Godot")]
public sealed class ScriptUserArrayReleaseTests(EngineFixture fixture)
{
    private const string XboxGuid = "030000005e040000e002000000007200";

    private const string Source = """
        extends RefCounted

        var kept = null
        var reentered := 0
        var counted_signals := 0

        func users(host) -> int:
            return host.get_users().size()

        func device_users(host, device) -> int:
            return host.get_device_users(device).size()

        func candidates(host, device) -> int:
            return host.get_reconnect_candidates(device).size()

        func joined(join) -> int:
            return join.get_users().size()

        func all_four(host, join, pad, back) -> int:
            return users(host) + device_users(host, pad) + candidates(host, back) + joined(join)

        func repeat(host, join, pad, back, times: int) -> int:
            var total := 0
            for i in times:
                total += all_four(host, join, pad, back)
            return total

        func ids(list) -> Array:
            var out := []
            for u in list:
                out.append(u.get_instance_id() if is_instance_valid(u) else 0)
            return out

        func keep_users(host) -> void:
            kept = host.get_users()

        func keep_device_users(host, device) -> void:
            kept = host.get_device_users(device)

        func keep_candidates(host, device) -> void:
            kept = host.get_reconnect_candidates(device)

        func keep_joined(join) -> void:
            kept = join.get_users()

        # In a variable of the declared type, as a game would keep it.
        func typed_copy() -> Array[InputUser]:
            var users: Array[InputUser] = kept
            return users

        func give(other) -> void:
            other.take(kept)

        func take(list: Array[InputUser]) -> void:
            kept = list

        func kept_ids() -> Array:
            return ids(kept)

        # [typed, typed builtin, typed class, the typed script's global name]
        func kept_type() -> Array:
            var script = kept.get_typed_script()
            return [kept.is_typed(), kept.get_typed_builtin(), kept.get_typed_class_name(), script.get_global_name() if script != null else ""]

        func change_kept() -> void:
            kept.reverse()
            kept.append(kept[0])
            kept.remove_at(0)

        func drop() -> void:
            kept = null

        func reenter(host, join, pad, back) -> void:
            reentered += all_four(host, join, pad, back)

        # Every action signal and every join calls the four lists while the host is raising it.
        func connect_reentrant(user, host, join, pad, back) -> void:
            for s in ["ActionStarted", "ActionOngoing", "ActionTriggered", "ActionCompleted", "ActionCanceled"]:
                user.connect(s, func(_a) -> void:
                    counted_signals += 1
                    reenter(host, join, pad, back))
            user.connect("Closed", func() -> void: reenter(host, join, pad, back))
            join.connect("UserJoined", func(_u, _d) -> void: reenter(host, join, pad, back))

        func from_thread(host) -> Array:
            var thread := Thread.new()
            thread.start(func() -> Array: return ids(host.get_users()))
            return thread.wait_to_finish()

        """;

    internal static GodotObject Script()
    {
        var script = new GDScript { SourceCode = Source };
        Assert.Equal(Error.Ok, script.Reload());
        var o = new RefCounted();
        o.SetScript(script);
        return o;
    }

    // A call whose arguments and result release their native references before returning (a Debug build keeps a
    // temporary Variant alive in the test's own frame).
    private static int Int(GodotObject target, StringName method, params Variant[] args)
    {
        try
        {
            using var result = target.Call(method, args);
            return result.VariantType == Variant.Type.Int ? result.AsInt32() : 0;
        }
        finally
        {
            foreach (var arg in args) arg.Dispose();
        }
    }

    private static ulong[] Ids(GodotObject target, StringName method, params Variant[] args)
    {
        try
        {
            using var result = target.Call(method, args);
            using var array = result.AsGodotArray();
            return array.Select(v => v.AsUInt64()).ToArray();
        }
        finally
        {
            foreach (var arg in args) arg.Dispose();
        }
    }

    private static ulong[] Ids(IEnumerable<InputUser> users) => users.Select(u => u.GetInstanceId()).ToArray();

    // The instance ids of a returned array of objects, its wrapper and items released before returning.
    private static ulong[] ObjectIds(in Variant list)
    {
        using var array = list.AsGodotArray();
        var ids = new ulong[array.Count];
        for (int i = 0; i < ids.Length; i++)
        {
            using var item = array[i];
            ids[i] = item.AsGodotObject()?.GetInstanceId() ?? 0;
        }
        return ids;
    }

    private static string[] Texts(in Variant list)
    {
        using var array = list.AsGodotArray();
        var texts = new string[array.Count];
        for (int i = 0; i < texts.Length; i++)
        {
            using var item = array[i];
            texts[i] = item.ToString();
        }
        return texts;
    }

    /// <summary>
    /// A host with each list non-empty and distinct: users A and B lost their pads (2 and 3, alike without serials) and
    /// pad 2 is back, so both are its reconnect candidates (Ask); C has pad 0; pad 1's press made J join the adapter.
    /// </summary>
    private sealed class World : IDisposable
    {
        public readonly EnhancedInput Host = new() { IsMainHost = false, TickMode = TickMode.Manual, ReconnectWithoutSerial = ReconnectPolicy.Ask };
        public readonly InputJoinAdapter Join;
        public readonly InputUser A, B, C, J;
        public readonly InputDeviceInfo Pad0, Back;

        public World(SceneTree tree)
        {
            Host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "Pad 0");
            Host.NotifyJoypadConnection(1, true, "guid-1", "serial-1", "Pad 1");
            Host.NotifyJoypadConnection(2, true, XboxGuid, null, "Xbox Wireless Controller");
            Host.NotifyJoypadConnection(3, true, XboxGuid, null, "Xbox Wireless Controller");
            Pad0 = Host.GetJoypadDevice(0);
            Host.JoypadReconnectAmbiguous += (_, _, _) => { };   // the game resolves it (else Ask warns)
            A = Host.CreateUser(InputRoute.ForDevices(Host.GetJoypadDevice(2)));
            B = Host.CreateUser(InputRoute.ForDevices(Host.GetJoypadDevice(3)));
            C = Host.CreateUser(InputRoute.ForDevices(Pad0));
            Host.NotifyJoypadConnection(2, false);
            Host.NotifyJoypadConnection(3, false);
            Host.NotifyJoypadConnection(2, true, XboxGuid, null, "Xbox Wireless Controller");
            Back = Host.GetJoypadDevice(2);
            Join = new InputJoinAdapter { Host = Host, Name = "join" };
            tree.Root.AddChild(Join);
            Host.FeedEvent(new InputEventJoypadButton { Device = 1, ButtonIndex = JoyButton.A, Pressed = true });
            J = Join.Users.Single();
            Assert.Equal(Ids(new[] { A, B }), Ids(Host.GetReconnectCandidates(Back)));
            Assert.Equal(Ids(new[] { C }), Ids(Host.GetDeviceUsers(Pad0)));
        }

        public InputUser[] Everyone => new[] { A, B, C, J };

        public int[] Refs() => Everyone.Select(u => u.GetReferenceCount()).ToArray();

        // Each list's call from GDScript, with the users it returns.
        public (string Name, Func<GodotObject, int> Call, InputUser[] Users)[] Lists => new (string, Func<GodotObject, int>, InputUser[])[]
        {
            ("get_users", s => Int(s, "users", Host), new[] { A, B, C, J }),
            ("get_device_users", s => Int(s, "device_users", Host, Pad0), new[] { C }),
            ("get_reconnect_candidates", s => Int(s, "candidates", Host, Back), new[] { A, B }),
            ("InputJoinAdapter.get_users", s => Int(s, "joined", Join), new[] { J }),
        };

        public Variant[] AllFourArgs() => new Variant[] { Host, Join, Pad0, Back };

        public void Dispose()
        {
            if (IsInstanceValid(Join)) Join.Free();
            if (IsInstanceValid(Host)) Host.Free();
        }

        private static bool IsInstanceValid(GodotObject o) => GodotObject.IsInstanceValid(o);
    }

    // The references each user has with a list of `held` waiting: one more for each user in it.
    private static int[] With(World w, int[] baseline, IEnumerable<InputUser> held)
        => w.Everyone.Select((u, i) => baseline[i] + (held.Contains(u) ? 1 : 0)).ToArray();

    // The users' references once every earlier list is released and the finalizers have run.
    private int[] Baseline(World w)
    {
        fixture.Frame(0);
        LifecycleBoundsTests.Collect();
        return w.Refs();
    }

    private static void NoGC(Action body)
    {
        Assert.True(GC.TryStartNoGCRegion(32 * 1024 * 1024));
        try { body(); }
        finally
        {
            if (System.Runtime.GCSettings.LatencyMode == System.Runtime.GCLatencyMode.NoGCRegion) GC.EndNoGCRegion();
        }
    }

    // ------------------------------------------------------------------
    //  Each list, on its own and together
    // ------------------------------------------------------------------

    /// <summary>
    /// Each list called from GDScript leaves its users one reference (its wrapper's) until the end of the frame, and
    /// none after it, with the finalizer kept from running: the release is the engine thread's. The script got the
    /// users it asked for.
    /// </summary>
    [Fact]
    public void EachList_ReleasesItsUsers_OnTheEngineThread_ByTheEndOfTheFrame()
    {
        using var w = new World(fixture.Tree);
        var script = Script();
        foreach (var (name, call, users) in w.Lists)
        {
            var baseline = Baseline(w);
            NoGC(() =>
            {
                Assert.Equal(users.Length, call(script));
                Assert.True(ScriptCollectionRelease.Waiting, name);
                Assert.Equal(With(w, baseline, users), w.Refs());
                fixture.Frame(0);
                Assert.False(ScriptCollectionRelease.Waiting, name);
                Assert.Equal(baseline, w.Refs());
            });
        }
    }

    /// <summary>
    /// The four together, and a thousand times in one frame: each call releases the one before it, so one wrapper waits
    /// (the last call's), and none after the frame.
    /// </summary>
    [Fact]
    public void RepeatedCalls_InOneFrame_KeepOneWrapperWaiting()
    {
        using var w = new World(fixture.Tree);
        var script = Script();
        var baseline = Baseline(w);
        NoGC(() =>
        {
            Assert.Equal(4 + 1 + 2 + 1, Int(script, "all_four", w.AllFourArgs()));
            Assert.Equal(With(w, baseline, new[] { w.J }), w.Refs());   // the last list's: the adapter's
            Assert.Equal(1000 * 8, Int(script, "repeat", [.. w.AllFourArgs(), 1000]));
            Assert.Equal(With(w, baseline, new[] { w.J }), w.Refs());
            fixture.Frame(0);
            Assert.Equal(baseline, w.Refs());
            Assert.False(ScriptCollectionRelease.Waiting);
        });
    }

    /// <summary>
    /// With no frame at all (a game that ticks its host by hand and never lets the engine iterate, or a paused tree's
    /// host), the next call releases the wrapper before it: a list that holds no user of the last one frees them at once.
    /// </summary>
    [Fact]
    public void WithoutAFrame_TheNextCall_ReleasesTheWrapperBeforeIt()
    {
        using var w = new World(fixture.Tree);
        var script = Script();
        var baseline = Baseline(w);
        NoGC(() =>
        {
            Int(script, "candidates", w.Host, w.Back);
            Assert.Equal(With(w, baseline, new[] { w.A, w.B }), w.Refs());
            Int(script, "device_users", w.Host, w.Pad0);
            Assert.Equal(With(w, baseline, new[] { w.C }), w.Refs());
            w.Host.Tick(Rig.Dt);   // a manual tick is no frame: the wrapper still waits
            Assert.Equal(With(w, baseline, new[] { w.C }), w.Refs());
        });
        fixture.Frame(0);
        Assert.Equal(baseline, w.Refs());
    }

    /// <summary>A paused tree still ends its frames: a list called while it is paused is released at its end.</summary>
    [Fact]
    public void APausedTree_StillReleasesAtTheEndOfTheFrame()
    {
        using var w = new World(fixture.Tree);
        fixture.Tree.Root.AddChild(w.Host);   // a host in the tree, paused with it
        var script = Script();
        var baseline = Baseline(w);
        fixture.Tree.Paused = true;
        try
        {
            NoGC(() =>
            {
                Assert.Equal(4, Int(script, "users", w.Host));
                Assert.Equal(With(w, baseline, w.Everyone), w.Refs());
                fixture.Frame(Rig.Dt);
                Assert.Equal(baseline, w.Refs());
            });
        }
        finally
        {
            fixture.Tree.Paused = false;
            fixture.Tree.Root.RemoveChild(w.Host);
        }
    }

    // ------------------------------------------------------------------
    //  What the script keeps
    // ------------------------------------------------------------------

    /// <summary>
    /// A list a script keeps is the script's: it stays typed (Array[InputUser]) and holds its users across frames, in a
    /// typed variable, changed, passed to another script, and after a user in it closes; then it holds only what the
    /// script holds. Changing it changes neither the host's users nor another call's list.
    /// </summary>
    [Fact]
    public void AKeptList_StaysTheScripts_AcrossFramesChangesScriptsAndClosure()
    {
        using var w = new World(fixture.Tree);
        var keeper = Script();
        var other = Script();
        var second = Script();
        var lists = new (string Keep, Func<Variant[]> Args, InputUser[] Users)[]
        {
            ("keep_users", () => new Variant[] { w.Host }, w.Everyone),
            ("keep_device_users", () => new Variant[] { w.Host, w.Pad0 }, new[] { w.C }),
            ("keep_candidates", () => new Variant[] { w.Host, w.Back }, new[] { w.A, w.B }),
            ("keep_joined", () => new Variant[] { w.Join }, new[] { w.J }),
        };
        var scripts = new[] { keeper, other, second };
        foreach (var (keep, args, users) in lists)
        {
            foreach (var s in scripts) Int(s, "drop");   // the last list's
            var baseline = Baseline(w);
            NoGC(() =>
            {
                Int(keeper, keep, args());
                Int(second, keep, args());
                for (int i = 0; i < 3; i++) fixture.Frame(Rig.Dt);
                Assert.False(ScriptCollectionRelease.Waiting);
                // Two kept lists, each the script's own reference: the wrappers' are gone.
                Assert.Equal(w.Everyone.Select((u, i) => baseline[i] + (users.Contains(u) ? 2 : 0)).ToArray(), w.Refs());

                using (var type = keeper.Call("kept_type"))
                    Assert.Equal(new[] { "true", ((int)Variant.Type.Object).ToString(), "RefCounted", "InputUser" }, Texts(type));
                using (var typed = keeper.Call("typed_copy"))
                    Assert.Equal(Ids(users), ObjectIds(typed));

                Int(keeper, "give", other);   // the other script keeps the same array
                Int(keeper, "change_kept");
                var changed = Ids(users).Reverse().ToList();
                changed.Add(changed[0]);
                changed.RemoveAt(0);
                Assert.Equal(changed, Ids(other, "kept_ids"));
                Assert.Equal(Ids(users), Ids(second, "kept_ids"));   // another call's list is its own
                Assert.Equal(Ids(w.Everyone), Ids(w.Host.Users));    // and the host's users are the host's
            });
        }

        // A closed user stays in the lists that hold it, valid, until the scripts drop them; then nothing holds it.
        foreach (var s in scripts) Int(s, "drop");
        var closedBaseline = Baseline(w);
        Int(keeper, "keep_users", w.Host);
        fixture.Frame(0);
        w.B.Close();
        for (int i = 0; i < 3; i++) fixture.Frame(Rig.Dt);
        Assert.Equal(Ids(w.Everyone), Ids(keeper, "kept_ids"));
        Assert.DoesNotContain(w.B, w.Host.Users);
        foreach (var s in scripts) Int(s, "drop");
        fixture.Frame(0);
        Assert.Equal(closedBaseline, w.Refs());
    }

    /// <summary>
    /// A user that closed is in no list's wrapper after the frame: a list called just before it closed holds it until
    /// the end of that frame, and no longer (before #169's correction, until the .NET finalizer ran).
    /// </summary>
    [Fact]
    public void AClosedUser_IsHeldByNoWrapper_AfterTheFrame()
    {
        using var w = new World(fixture.Tree);
        var script = Script();
        var baseline = Baseline(w);
        NoGC(() =>
        {
            Int(script, "users", w.Host);
            w.A.Close();
            w.B.Close();
            Assert.Equal(With(w, baseline, w.Everyone), w.Refs());
            fixture.Frame(0);
            Assert.Equal(baseline, w.Refs());
            Assert.Equal(1, w.A.GetReferenceCount());   // its managed handle's own: nothing native holds it
        });
    }

    // ------------------------------------------------------------------
    //  Reentrant calls, every listener kind
    // ------------------------------------------------------------------

    /// <summary>
    /// GDScript calls the four lists from inside the user's action signals, its Closed signal and the adapter's join,
    /// while the host raises them, with a thread running the finalizer throughout: every listener kind (typed C#
    /// events, direct Godot callables, GDScript connections) gets every event the runtime raised, the engine reports
    /// nothing, and after the frame no wrapper holds a user.
    /// </summary>
    [Fact]
    public void ReentrantCalls_FromSignalHandlers_LoseNoCallback_AndReleaseEveryList()
    {
        var errors = new EngineErrorLog();
        OS.AddLogger(errors);
        int stop = 0;
        Thread collector = null;
        using var w = new World(fixture.Tree);
        try
        {
            var user = w.Host.CreateUser(InputRoute.Manual());
            var actions = Enumerable.Range(0, 8).Select(i => Make.Action($"a{i}")).ToArray();
            using var game = user.PushContext(Make.Context("game", actions.Select(a => Make.Bind(a, Key.Space)).ToArray()));
            int raised = 0, typed = 0, direct = 0;
            user.State.Runtime.ActionEventRaised += _ => raised++;
            user.ActionStarted += _ => typed++;
            user.ActionOngoing += _ => typed++;
            user.ActionTriggered += _ => typed++;
            user.ActionCompleted += _ => typed++;
            user.ActionCanceled += _ => typed++;
            foreach (var name in new[] { "ActionStarted", "ActionOngoing", "ActionTriggered", "ActionCompleted", "ActionCanceled" })
                user.Connect(name, Callable.From<EnhancedInputAction>(_ => direct++));
            var script = Script();
            Int(script, "connect_reentrant", user, w.Host, w.Join, w.Pad0, w.Back);
            collector = new Thread(() =>
            {
                while (Volatile.Read(ref stop) == 0)
                {
                    GC.Collect(0);
                    GC.WaitForPendingFinalizers();
                    Thread.Sleep(1);
                }
            })
            { IsBackground = true };
            collector.Start();
            for (int frame = 0; frame < 200; frame++)
            {
                user.Feed(Rig.KeyEvent(Key.Space, true));
                w.Host.Tick(Rig.Dt);
                user.Feed(Rig.KeyEvent(Key.Space, false));
                w.Host.Tick(Rig.Dt);
                if (frame % 20 == 0) fixture.Frame(0);
            }
            // A join while the host feeds a press, and the user's closure (its held actions' Canceled, then Closed).
            w.Host.NotifyJoypadConnection(4, true, "guid-4", "serial-4", "Pad 4");
            user.Feed(Rig.KeyEvent(Key.Space, true));
            w.Host.Tick(Rig.Dt);
            w.Host.FeedEvent(new InputEventJoypadButton { Device = 4, ButtonIndex = JoyButton.A, Pressed = true });
            Assert.Equal(2, w.Join.Users.Count);
            user.Close();
            Volatile.Write(ref stop, 1);
            collector.Join();

            Assert.True(raised > 200 * 8 * 2, $"the actions raised their events ({raised})");
            Assert.Equal(raised, typed);
            Assert.Equal(raised, direct);
            using (var counted = script.Get("counted_signals")) Assert.Equal(raised, counted.AsInt32());
            using (var reentered = script.Get("reentered")) Assert.True(reentered.AsInt32() > 0);
            Assert.Empty(errors.Entries);
            fixture.Frame(0);
            Assert.False(ScriptCollectionRelease.Waiting);
            LifecycleBoundsTests.Collect();
            Assert.All(w.Everyone.Append(user), u => Assert.Equal(1, u.GetReferenceCount()));
        }
        finally
        {
            Volatile.Write(ref stop, 1);
            collector?.Join();
            OS.RemoveLogger(errors);
        }
    }

    // ------------------------------------------------------------------
    //  Hosts and scenes
    // ------------------------------------------------------------------

    /// <summary>
    /// Two hosts: each list is its own host's, in its order, and each call releases the wrapper before it whichever host
    /// returned it. A host freed in the frame its list was called (the list still waiting) leaves the release to end of
    /// the frame like any other, and a new host's lists work as the first's did.
    /// </summary>
    [Fact]
    public void MultipleHosts_AndAHostFreedAndRecreated_EachListReleased()
    {
        using var first = new World(fixture.Tree);
        var script = Script();
        var errors = new EngineErrorLog();
        OS.AddLogger(errors);
        try
        {
            var second = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
            var x = second.CreateUser(InputRoute.Manual());
            var y = second.CreateUser(InputRoute.Manual());
            var baseline = Baseline(first);
            int xRefs = x.GetReferenceCount();
            NoGC(() =>
            {
                using (var users = second.Call("get_users"))
                    Assert.Equal(Ids(new[] { x, y }), ObjectIds(users));
                Assert.Equal(4, Int(script, "users", first.Host));
                Assert.Equal(xRefs, x.GetReferenceCount());   // the second host's list went when the first's came
                Assert.Equal(2, Int(script, "users", second));
                Assert.Equal(xRefs + 1, x.GetReferenceCount());
                second.Free();                                 // its list still waits
                fixture.Frame(0);
                Assert.Equal(1, x.GetReferenceCount());        // closed with its host, and held by no wrapper
                Assert.Equal(baseline, first.Refs());
            });

            var recreated = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
            try
            {
                var z = recreated.CreateUser(InputRoute.Manual());
                Assert.Equal(1, Int(script, "users", recreated));
                fixture.Frame(0);
                Assert.Equal(1, z.GetReferenceCount());
            }
            finally { recreated.Free(); }
            Assert.Empty(errors.Entries);
        }
        finally { OS.RemoveLogger(errors); }
    }

    /// <summary>
    /// A scene change frees the scene whose script called the lists (its host with it) at the end of the frame: the
    /// list waiting is released all the same, and the next scene's host lists as the first did. (The test run's own
    /// scene is set aside meanwhile and put back.)
    /// </summary>
    [Fact]
    public void ASceneChange_ReleasesTheListWaiting()
    {
        var tree = fixture.Tree;
        var runScene = tree.CurrentScene;
        if (runScene != null) tree.Root.RemoveChild(runScene);
        var errors = new EngineErrorLog();
        OS.AddLogger(errors);
        try
        {
            var script = Script();
            var scene = new Node { Name = "Scene169A" };
            var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
            scene.AddChild(host);
            var users = new[] { host.CreateUser(InputRoute.Manual()), host.CreateUser(InputRoute.Manual()) };
            Assert.Equal(Error.Ok, tree.ChangeSceneToNode(scene));
            fixture.Frame(0);
            Assert.Same(scene, tree.CurrentScene);
            LifecycleBoundsTests.Collect();
            NoGC(() =>
            {
                Assert.Equal(2, Int(script, "users", host));
                Assert.True(ScriptCollectionRelease.Waiting);
                Assert.Equal(Error.Ok, tree.ChangeSceneToNode(new Node { Name = "Scene169B" }));
                fixture.Frame(0);
                fixture.Frame(0);
                Assert.False(GodotObject.IsInstanceValid(scene));
                Assert.False(ScriptCollectionRelease.Waiting);
                Assert.All(users, u => Assert.Equal(1, u.GetReferenceCount()));
            });

            var next = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
            tree.CurrentScene.AddChild(next);
            var nextUser = next.CreateUser(InputRoute.Manual());
            Assert.Equal(1, Int(script, "users", next));
            fixture.Frame(0);
            Assert.Equal(1, nextUser.GetReferenceCount());
            Assert.Empty(errors.Entries);
        }
        finally
        {
            OS.RemoveLogger(errors);
            tree.UnloadCurrentScene();
            if (runScene != null)
            {
                tree.Root.AddChild(runScene);
                tree.CurrentScene = runScene;
            }
            fixture.Frame(0);
        }
    }

    // ------------------------------------------------------------------
    //  Unsupported threads; who calls the adapters
    // ------------------------------------------------------------------

    /// <summary>
    /// A list called from another thread (unsupported: the plugin is used on the main thread) answers as on the main
    /// thread, and its wrapper is left as before #169's correction, to the finalizer: only the calling thread knows when
    /// Godot is done with it, and the engine thread must not dispose it under that thread.
    /// </summary>
    [Fact]
    public void AListFromAnotherThread_AnswersTheSame_AndIsNotKept()
    {
        using var w = new World(fixture.Tree);
        var script = Script();
        fixture.Frame(0);
        Assert.False(ScriptCollectionRelease.Waiting);
        Assert.Equal(Ids(w.Everyone), Ids(script, "from_thread", w.Host));
        Assert.False(ScriptCollectionRelease.Waiting);
        LifecycleBoundsTests.Collect();
        Assert.All(w.Everyone, u => Assert.Equal(1, u.GetReferenceCount()));
    }

    // The four adapters, and what may call them: Godot's glue alone.
    private static readonly (Type Type, string Name)[] Adapters =
    {
        (typeof(EnhancedInput), "get_users"), (typeof(EnhancedInput), "get_device_users"),
        (typeof(EnhancedInput), "get_reconnect_candidates"), (typeof(InputJoinAdapter), "get_users"),
    };

    /// <summary>
    /// The four are private (C# code uses Users, GetDeviceUsers, GetReconnectCandidates and InputJoinAdapter.Users), kept
    /// for scripts by [ScriptReachable], and no C# code in the game's assembly calls them but Godot's script glue: a
    /// caller would get an array disposed under it at the end of the frame.
    /// </summary>
    [Fact]
    public void TheAdapters_ArePrivate_AndOnlyGodotsGlueCallsThem()
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var adapters = Adapters.Select(a => a.Type.GetMethod(a.Name, All)).ToArray();
        Assert.All(adapters, m =>
        {
            Assert.NotNull(m);
            Assert.True(m.IsPrivate, m.Name);
            Assert.NotNull(m.GetCustomAttribute<ScriptReachableAttribute>());
            Assert.Equal(typeof(Godot.Collections.Array<InputUser>), m.ReturnType);
        });
        Assert.Null(typeof(EnhancedInput).GetMethod("get_users", BindingFlags.Public | BindingFlags.Instance));

        var callers = new List<string>();
        var module = typeof(EnhancedInput).Module;
        foreach (var type in typeof(EnhancedInput).Assembly.GetTypes())
            foreach (var method in type.GetMethods(All).Cast<MethodBase>().Concat(type.GetConstructors(All)))
            {
                var il = method.GetMethodBody()?.GetILAsByteArray();
                if (il == null) continue;
                for (int i = 0; i + 4 < il.Length; i++)
                {
                    bool call = il[i] is 0x28 or 0x6F or 0x73 || (il[i] == 0xFE && i + 5 < il.Length && il[i + 1] is 0x06 or 0x07);
                    if (!call) continue;
                    int at = il[i] == 0xFE ? i + 2 : i + 1;
                    MethodBase target;
                    try { target = module.ResolveMethod(BitConverter.ToInt32(il, at)); }
                    catch (Exception e) when (e is ArgumentException or BadImageFormatException) { continue; }
                    if (adapters.Any(a => a.Module == target.Module && a.MetadataToken == target.MetadataToken)) callers.Add($"{type.FullName}.{method.Name} -> {target.DeclaringType.Name}.{target.Name}");
                }
            }
        // Godot's glue for scripts: the trampoline its generator writes for each script method (Godot 4.8), in its
        // GodotInternal class, named for the method.
        static bool Glue(string caller, MethodBase adapter)
            => caller.StartsWith($"{adapter.DeclaringType.FullName}+GodotInternal.<GetGodotMethodTrampolines>g__trampoline_", StringComparison.Ordinal)
               && caller.Contains($"_{adapter.Name}|", StringComparison.Ordinal);
        var unexpected = callers.Where(c => !adapters.Any(a => c.EndsWith($" -> {a.DeclaringType.Name}.{a.Name}", StringComparison.Ordinal)
                                                                && Glue(c[..c.IndexOf(" -> ", StringComparison.Ordinal)], a)));
        Assert.Empty(unexpected);
        Assert.All(adapters, a => Assert.Contains(callers, c => c.EndsWith($" -> {a.DeclaringType.Name}.{a.Name}", StringComparison.Ordinal)));
    }

    /// <summary>The supported C# equivalents answer what the script forms answer, as typed C# lists the caller owns.</summary>
    [Fact]
    public void TheCSharpEquivalents_AnswerAsTheScriptForms()
    {
        using var w = new World(fixture.Tree);
        var script = Script();
        foreach (var (keep, args, csharp) in new (string, Variant[], IReadOnlyList<InputUser>)[]
                 {
                     ("keep_users", new Variant[] { w.Host }, w.Host.Users),
                     ("keep_device_users", new Variant[] { w.Host, w.Pad0 }, w.Host.GetDeviceUsers(w.Pad0)),
                     ("keep_candidates", new Variant[] { w.Host, w.Back }, w.Host.GetReconnectCandidates(w.Back)),
                     ("keep_joined", new Variant[] { w.Join }, w.Join.Users),
                 })
        {
            Int(script, keep, args);
            Assert.Equal(Ids(csharp), Ids(script, "kept_ids"));
        }
        Int(script, "drop");
        fixture.Frame(0);
    }
}
