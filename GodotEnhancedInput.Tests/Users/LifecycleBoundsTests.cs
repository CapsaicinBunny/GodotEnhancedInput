using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Resource state stays bounded across repeated lifecycle operations (Step 8, item C): a host that creates a user,
/// pushes and pops contexts, plays input, records, connects and disconnects a pad and closes the user, again and again,
/// ends each cycle where it started. Measured three ways:
/// <list type="bullet">
/// <item>every closed user's runtime, state and recording, and the context handle it never released, can be collected
/// (each lifecycle leaves nothing of its own behind);</item>
/// <item>Godot's live object count does not grow;</item>
/// <item>managed memory does not climb with the number of cycles: after 2,000 cycles the lowest of several readings is
/// at most 5 MB above the lowest after 200. That catches a leak of about 3 KB or more per cycle that no user holds.</item>
/// </list>
/// A single reading of the whole process's managed memory moves by several megabytes on the macOS runner (issue #165),
/// so the memory bound compares the lowest of readings spread over a few cycles each, not two single readings.
/// </summary>
[Collection("Godot")]
public sealed class LifecycleBoundsTests
{
    private const int Readings = 5;
    private const long AllowedClimb = 5_000_000;

    // What one lifecycle made that must not outlive it.
    private readonly record struct Leftovers(WeakReference Runtime, WeakReference State, WeakReference Recording, WeakReference Handle);

    private static Leftovers Cycle(EnhancedInput host, EnhancedInputMappingContext gameplay, EnhancedInputMappingContext menu, EnhancedInputAction jump)
    {
        host.NotifyJoypadConnection(1, true, "guid-cycle", "serial-cycle", "cycle pad");
        var user = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(1)));
        var handle = user.PushContext(gameplay);   // never released: closing the user ends it
        InputRecording recording;
        using (user.PushContext(menu, 10))
        {
            user.Recording.Start();
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 1 });
            host.Tick(Rig.Dt);
            user.On(jump, ActionEvents.Completed, _ => { });
            host.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = false, Device = 1 });
            user.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(Rig.Dt);
            recording = user.Recording.Stop();
        }
        var state = user.State;
        var runtime = state.Runtime;
        host.NotifyJoypadConnection(1, false);
        host.Tick(Rig.Dt);
        user.Close();
        host.Tick(Rig.Dt);
        Assert.NotNull(runtime);
        Assert.NotNull(recording);
        return new Leftovers(new WeakReference(runtime), new WeakReference(state), new WeakReference(recording), new WeakReference(handle));
    }

    [Fact]
    public void ManyUserLifecycles_LeaveNothingBehind()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var census = new GodotEnhancedInput.Tests.Step9Probe.CollectionCensus();   // scratch diagnostic for #165
        try
        {
            var jump = Make.Action("jump");
            var confirm = Make.Action("confirm");
            var gameplay = Make.Context("gameplay", Make.Bind(jump, Key.Space), Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A)));
            var menu = Make.Context("menu", Make.Bind(confirm, Key.Space));
            for (int i = 0; i < 20; i++) Cycle(host, gameplay, menu, jump);   // warm-up: caches, pools, JIT
            Assert.Empty(host.Users);

            var leftovers = new List<Leftovers>();
            int done = 0;
            void RunTo(int cycles)
            {
                for (; done < cycles; done++)
                {
                    var left = Cycle(host, gameplay, menu, jump);
                    if (leftovers.Count < 200) leftovers.Add(left);
                    if ((done + 1) % 200 == 0)
                    {
                        Collect();
                        census.Take($"cycles={done + 1} lowLevelMemory={System.GC.GetTotalMemory(true)}", ("host", host), ("gameplay", gameplay), ("menu", menu), ("jump", jump));
                    }
                }
            }

            long baseline = LowestMemory(RunTo, 200);
            long objects = Objects();   // right after a collection: a C# wrapper keeps its Godot object until then
            long final = LowestMemory(RunTo, 2_000);

            Assert.Empty(host.Users);
            Collect();
            int kept = leftovers.Count(l => l.Runtime.IsAlive || l.State.IsAlive || l.Recording.IsAlive || l.Handle.IsAlive);
            Assert.True(kept == 0, $"{kept} of {leftovers.Count} closed users left their runtime, state, recording or context handle alive");
            long objectGrowth = Objects() - objects;
            Assert.True(objectGrowth <= 0, $"{objectGrowth} more Godot objects after {done - 200} more lifecycles");
            long climb = final - baseline;
            Assert.True(climb <= AllowedClimb, $"managed memory climbed {climb} bytes from 200 to {done} lifecycles (lowest of {Readings} readings each)");
        }
        finally
        {
            GodotEnhancedInput.Tests.Step9Probe.CollectionCensus.Write("lifecycle-census.txt", census.Report());
            host.Free();
        }
    }

    // The lowest of a few readings, each after a few more cycles: one reading of the whole process can be megabytes high.
    private static long LowestMemory(Action<int> runTo, int from)
    {
        long lowest = long.MaxValue;
        for (int r = 0; r < Readings; r++)
        {
            runTo(from + r * 10);
            lowest = Math.Min(lowest, Memory());
        }
        return lowest;
    }

    private static long Objects() => (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);

    private static void Collect()
    {
        for (int i = 0; i < 3; i++)
        {
            System.GC.Collect();
            System.GC.WaitForPendingFinalizers();
        }
    }

    private static long Memory()
    {
        Collect();
        return System.GC.GetTotalMemory(forceFullCollection: true);
    }
}
