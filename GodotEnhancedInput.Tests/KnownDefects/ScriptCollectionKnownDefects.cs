using Godot;

namespace GodotEnhancedInput.Tests.KnownDefects;

/// <summary>
/// #169, the collections the other generated script forms return. docs/gdscript.md ("Lists of users") gives the
/// reason the four user lists release their C# wrapper on the main thread since Alpha 6: a release left to the .NET
/// finalizer can make an object's C# handlers miss signals or abort the engine. The other 48 collection forms still
/// leave their wrapper, and the dictionaries also leave every value they were built with, to the finalizer. The
/// measure is the one SignalEmitterLifetimeTests use: each object's native count right after the calls, against the
/// count once the finalizers have run, in a no-GC region. See KnownDefects/README.md.
/// </summary>
[Collection("Godot")]
public sealed class ScriptCollectionKnownDefects
{
    private const string PollSource = """
        extends RefCounted
        func poll(user):
            user.get_state("jump")
            user.get_usable_devices()
        """;

    [Fact(Explicit = true)]
    [Trait("KnownDefect", "#169")]
    public void APolledStateAndDeviceList_LeaveNothingForTheFinalizer()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-kd169", "kd169", "Pad");
            var pad = host.GetJoypadDevice(0);
            var jump = Make.Action("jump");
            var bind = Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A));
            var game = Make.Context("game", bind);
            var user = host.CreateUser(InputRoute.ForDevices(pad));
            user.PushContext(game);
            host.Tick(Rig.Dt);
            var script = new GDScript { SourceCode = PollSource };
            Assert.Equal(Error.Ok, script.Reload());
            var runner = new RefCounted();
            runner.SetScript(script);
            GodotObject[] watched = [pad, jump, game];

            runner.Call("poll", user);
            Users.LifecycleBoundsTests.Collect();
            int[] inside;
            Assert.True(GC.TryStartNoGCRegion(16 * 1024 * 1024));
            try
            {
                runner.Call("poll", user);
                inside = watched.Select(o => ((RefCounted)o).GetReferenceCount()).ToArray();
            }
            finally { GC.EndNoGCRegion(); }
            Users.LifecycleBoundsTests.Collect();
            var left = watched.Select((o, i) => (o, i)).Where(x => ((RefCounted)x.o).GetReferenceCount() != inside[x.i])
                .Select(x => $"{x.o.GetType().Name}: {inside[x.i]} right after, {((RefCounted)x.o).GetReferenceCount()} once the finalizers ran")
                .ToList();
            Assert.Empty(left);
        }
        finally { host.Free(); }
    }
}
