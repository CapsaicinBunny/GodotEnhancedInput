namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// The whole-process managed-memory side of <see cref="LifecycleBoundsTests"/>: a resource investigation, not a
/// correctness test. Run it alone, in a fresh test process:
/// <c>-- --explicit only --filter-class "*LifecycleMemoryDiagnostic"</c>. In the full suite the process already holds
/// what earlier tests left (hundreds of megabytes on the macOS runner, rising and falling on their own: issue #165), so
/// no whole-process bound means anything there; the default suite checks retained collections instead.
/// <para>
/// It runs <see cref="LifecycleBoundsTests"/>' lifecycle 2,000 times after a warm-up and fails if managed memory
/// climbs: the lowest of five readings, ten cycles apart, after 2,000 cycles may be at most 5 MB above the lowest after
/// 200, which catches a retention of about 3 KB or more per cycle wherever it is held. It refuses to measure in a
/// process that already holds more than 256 MB, a sign that other tests ran before it.
/// </para>
/// </summary>
[Collection("Godot")]
public sealed class LifecycleMemoryDiagnostic
{
    private const int Readings = 5;
    private const long AllowedClimb = 5_000_000;
    private const long FreshProcess = 256_000_000;

    [Fact(Explicit = true)]
    public void ManyUserLifecycles_DoNotClimbInManagedMemory()
    {
        long before = Memory();
        Assert.True(before <= FreshProcess,
            $"the process already holds {before} bytes of managed memory: run this diagnostic alone, in a fresh process (-- --explicit only --filter-class \"*LifecycleMemoryDiagnostic\")");
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var (gameplay, menu, jump) = LifecycleBoundsTests.Configuration();
            for (int i = 0; i < 20; i++) LifecycleBoundsTests.Cycle(host, gameplay, menu, jump);   // warm-up
            int done = 0;
            void RunTo(int cycles)
            {
                for (; done < cycles; done++) LifecycleBoundsTests.Cycle(host, gameplay, menu, jump);
            }
            long baseline = LowestMemory(RunTo, 200);
            long final = LowestMemory(RunTo, 2_000);
            Assert.Empty(host.Users);
            long climb = final - baseline;
            Assert.True(climb <= AllowedClimb, $"managed memory climbed {climb} bytes from 200 to {done} lifecycles (lowest of {Readings} readings each)");
        }
        finally { host.Free(); }
    }

    // The lowest of a few readings, each after a few more cycles.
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

    private static long Memory()
    {
        LifecycleBoundsTests.Collect();
        return System.GC.GetTotalMemory(forceFullCollection: true);
    }
}
