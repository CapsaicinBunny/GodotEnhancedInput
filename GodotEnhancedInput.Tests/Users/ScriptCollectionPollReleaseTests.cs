using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// #169, the known-defect test of the 48 collection forms (KnownDefects until option A), now an ordinary test: a
/// state and a device list GDScript polls leave nothing for the .NET finalizer. The measure is the one
/// SignalEmitterLifetimeTests use: each object's native count right after the calls, against the count once the
/// finalizers have run, in a no-GC region. ScriptCollectionReleaseTests measures every collection form so.
/// </summary>
[Collection("Godot")]
public sealed class ScriptCollectionPollReleaseTests
{
    private const string PollSource = """
        extends RefCounted
        func poll(user):
            user.get_state("jump")
            user.get_usable_devices()
        """;

    [Fact]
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
            LifecycleBoundsTests.Collect();
            int[] inside;
            Assert.True(GC.TryStartNoGCRegion(16 * 1024 * 1024));
            try
            {
                runner.Call("poll", user);
                inside = watched.Select(o => ((RefCounted)o).GetReferenceCount()).ToArray();
            }
            finally { GC.EndNoGCRegion(); }
            LifecycleBoundsTests.Collect();
            var left = watched.Select((o, i) => (o, i)).Where(x => ((RefCounted)x.o).GetReferenceCount() != inside[x.i])
                .Select(x => $"{x.o.GetType().Name}: {inside[x.i]} right after, {((RefCounted)x.o).GetReferenceCount()} once the finalizers ran")
                .ToList();
            Assert.Empty(left);
        }
        finally { host.Free(); }
    }
}
