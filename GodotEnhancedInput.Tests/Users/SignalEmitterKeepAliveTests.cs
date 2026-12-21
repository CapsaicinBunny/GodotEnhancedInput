using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// #169, the generated signal emitters keep every Godot wrapper argument reachable until the emission and the release of
/// its variant are done (GC.KeepAlive in the generated finally). Without it, an object only the emitter holds, such as
/// RebindCapture.Completed's fresh Duplicate(), has a weak handle until Godot's count reaches 2. In optimized builds a
/// collection inside Variant.From could then clear it, and every C# listener would hear null while GDScript heard the
/// object (seen in exported release games under forced collection).
///
/// The race itself can't be forced in this host, so the first test checks the built emitters: a keep-alive for each
/// wrapper argument, inside a finally, after the emission. Removing the generator's keep-alive fails it. The others check
/// what listeners hear through the real capture path.
/// </summary>
[Collection("Godot")]
public sealed class SignalEmitterKeepAliveTests
{
    private static readonly MethodInfo KeepAlive = typeof(GC).GetMethod(nameof(GC.KeepAlive))!;

    private static bool IsWrapper(Type type)
        => !type.IsValueType && type != typeof(string)
           && (typeof(GodotObject).IsAssignableFrom(type) || typeof(IDisposable).IsAssignableFrom(type));

    private static IEnumerable<MethodInfo> Emitters()
        => typeof(EnhancedInput).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(m => m.Name.StartsWith("Emit", StringComparison.Ordinal) && m.Name.EndsWith("Signal", StringComparison.Ordinal)
                        && m.ReturnType == typeof(Error));

    // The argument each call to GC.KeepAlive loads (1-based: argument 0 is `this`), with the call's IL offset.
    private static List<(int Arg, int Offset)> KeepAlives(MethodInfo method)
    {
        var il = method.GetMethodBody()!.GetILAsByteArray()!;
        var found = new List<(int, int)>();
        for (int i = 0; i + 4 < il.Length; i++)
        {
            if (il[i] != 0x28) continue;   // call <token>
            MethodBase target;
            try { target = method.Module.ResolveMethod(BitConverter.ToInt32(il, i + 1)); }
            catch (ArgumentException) { continue; }
            if (target != KeepAlive) continue;
            int arg = i >= 2 && il[i - 2] == 0x0E ? il[i - 1]   // ldarg.s n
                : i >= 1 && il[i - 1] is >= 0x03 and <= 0x05 ? il[i - 1] - 0x02   // ldarg.1 .. ldarg.3
                : -1;
            found.Add((arg, i));
        }
        return found;
    }

    [Fact]
    public void TheBuiltEmitters_KeepEveryWrapperArgumentAlive_InAFinally()
    {
        var emitters = Emitters().ToList();
        int kept = 0;
        var wrong = new List<string>();
        foreach (var method in emitters)
        {
            var ps = method.GetParameters();
            var expected = ps.Select((p, i) => (p, i)).Where(x => IsWrapper(x.p.ParameterType)).Select(x => x.i + 1).ToHashSet();
            var calls = KeepAlives(method);
            var finallies = method.GetMethodBody()!.ExceptionHandlingClauses.Where(c => c.Flags == ExceptionHandlingClauseOptions.Finally).ToList();
            var name = $"{method.DeclaringType!.Name}.{method.Name}";
            if (!calls.Select(c => c.Arg).ToHashSet().SetEquals(expected) || calls.Count != expected.Count)
                wrong.Add($"{name}: keeps {string.Join(",", calls.Select(c => c.Arg))}, should keep {string.Join(",", expected)}");
            foreach (var (arg, offset) in calls)
                if (!finallies.Any(f => offset >= f.HandlerOffset && offset < f.HandlerOffset + f.HandlerLength))
                    wrong.Add($"{name}: the keep-alive of argument {arg} is not in a finally");
            kept += calls.Count;
        }
        Assert.Empty(wrong);
        // Not vacuous: the emitters exist, and the one that passes a fresh copy keeps it.
        Assert.True(emitters.Count >= 50, $"{emitters.Count} emitters found");
        Assert.True(kept >= 40, $"{kept} keep-alives found");
        var completed = typeof(RebindCapture).GetMethod("EmitCompletedSignal", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.Equal(new[] { 1 }, KeepAlives(completed).Select(c => c.Arg));
        // A value argument is never boxed for it, and a borrowed emitter, whose variants are the caller's, keeps nothing.
        var calibration = Emitters().Single(m => m.Name == "EmitCalibrationFinishedSignal");
        Assert.Empty(KeepAlives(calibration));
        Assert.All(typeof(InputUser).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic).Where(m => m.Name.EndsWith("SignalBorrowed", StringComparison.Ordinal)),
            m => Assert.Empty(KeepAlives(m)));
    }

    // ------------------------------------------------------------------ the capture path

    private const string ListenerSource = """
        extends RefCounted
        var heard: Array = []
        func on_completed(source) -> void:
            heard.append(-1 if source == null else source.get_instance_id())
        """;

    private static RefCounted GdListener()
    {
        var script = new GDScript { SourceCode = ListenerSource };
        Assert.Equal(Error.Ok, script.Reload());
        var listener = new RefCounted();
        listener.SetScript(script);
        return listener;
    }

    private static List<long> HeardBy(RefCounted listener)
        => listener.Get("heard").AsGodotArray().Select(v => v.AsInt64()).ToList();

    private sealed class Setup : IDisposable
    {
        public readonly UserRig Rig = new();

        public Setup()
        {
            var context = Make.Context("keepalive_gameplay");
            context.Add(Make.Action("keepalive_jump"), InputSource.ForKey(Key.Space)).Rebindable("jump_key");
            Rig.Add(context).Tick();
        }

        public InputUser User => Rig.User;

        public void Dispose() => Rig.Dispose();
    }

    [Fact]
    public void ACapture_ReachesEveryListener_AsOneLiveCopy_InConnectionOrder()
    {
        using var s = new Setup();
        var gd = GdListener();
        var order = new List<string>();
        var objects = new List<InputSource>();
        var handle = s.User.Rebinding.BeginCapture("jump_key");
        handle.Completed += source => { order.Add("typed"); objects.Add(source); };
        handle.Connect(RebindCapture.SignalName.Completed, Callable.From((InputSource source) => { order.Add("lambda"); objects.Add(source); }));
        handle.Connect(RebindCapture.SignalName.Completed, new Callable(gd, "on_completed"));
        handle.Connect(RebindCapture.SignalName.Completed, Callable.From((InputSource source) => { order.Add("last"); objects.Add(source); }));

        Assert.True(s.User.Feed(Rig.KeyEvent(Key.K, true)));

        Assert.Equal(new[] { "typed", "lambda", "last" }, order);
        Assert.All(objects, o => Assert.NotNull(o));
        Assert.All(objects, o => Assert.Same(objects[0], o));   // one wrapper, the same object for every C# listener
        Assert.Equal(Key.K, objects[0].Key);
        Assert.Equal(new[] { (long)objects[0].GetInstanceId() }, HeardBy(gd));   // GDScript hears that same object
        Assert.True(GodotObject.IsInstanceValid(objects[0]));
    }

    [Fact]
    public void AReentrantCompletion_GivesEachEmissionItsOwnLiveCopy()
    {
        using var s = new Setup();
        var gd = GdListener();
        var heard = new List<InputSource>();
        var handle = s.User.Rebinding.BeginCapture("jump_key");
        handle.Completed += source =>
        {
            heard.Add(source);
            if (heard.Count == 1) handle.RaiseCompleted();   // the same signal again, inside its own delivery
        };
        handle.Connect(RebindCapture.SignalName.Completed, new Callable(gd, "on_completed"));

        Assert.True(s.User.Feed(Rig.KeyEvent(Key.K, true)));

        Assert.Equal(2, heard.Count);
        Assert.All(heard, o => Assert.Equal(Key.K, Assert.IsType<InputSource>(o).Key));
        Assert.NotSame(heard[0], heard[1]);
        // GDScript heard the inner emission first (it is connected after the reentrant listener), then the outer one.
        Assert.Equal(new[] { (long)heard[1].GetInstanceId(), (long)heard[0].GetInstanceId() }, HeardBy(gd));
    }

    [Fact]
    public void AListenerThatClosesItsOwnUser_LeavesTheOthersALiveCopy()
    {
        using var s = new Setup();
        var gd = GdListener();
        var after = new List<InputSource>();
        var handle = s.User.Rebinding.BeginCapture("jump_key");
        var user = s.User;
        handle.Completed += _ => user.Close();
        handle.Connect(RebindCapture.SignalName.Completed, Callable.From((InputSource source) => after.Add(source)));
        handle.Connect(RebindCapture.SignalName.Completed, new Callable(gd, "on_completed"));

        s.User.Feed(Rig.KeyEvent(Key.K, true));

        Assert.False(user.IsOpen);
        var source = Assert.Single(after);
        Assert.NotNull(source);
        Assert.Equal(Key.K, source.Key);
        Assert.Equal(new[] { (long)source.GetInstanceId() }, HeardBy(gd));
    }

    [Fact]
    public void AListenerThatThrows_LeavesTheOthersALiveCopy()
    {
        using var s = new Setup();
        var errors = new EngineErrorLog();
        OS.AddLogger(errors);
        try
        {
            var gd = GdListener();
            var after = new List<InputSource>();
            var handle = s.User.Rebinding.BeginCapture("jump_key");
            handle.Completed += _ => throw new InvalidOperationException("handler fails (#169 keep-alive test)");
            handle.Connect(RebindCapture.SignalName.Completed, Callable.From((InputSource source) => after.Add(source)));
            handle.Connect(RebindCapture.SignalName.Completed, new Callable(gd, "on_completed"));

            s.User.Feed(Rig.KeyEvent(Key.K, true));

            var source = Assert.Single(after);
            Assert.NotNull(source);
            Assert.Equal(Key.K, source.Key);
            Assert.Equal(new[] { (long)source.GetInstanceId() }, HeardBy(gd));
        }
        finally { OS.RemoveLogger(errors); }
    }
}
