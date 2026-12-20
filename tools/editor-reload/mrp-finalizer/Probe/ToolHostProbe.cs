#if TOOLS
using System;
using Godot;

/// <summary>Godot-only reproduction (no add-on): a [Tool] node that keeps dropping C# RefCounted script objects without
/// disposing them, so the .NET finalizer thread is disposing them while a C# reload saves script state on the main
/// thread. Start(n) drops n objects per frame.</summary>
[Tool]
public partial class ToolHostProbe : Node
{
    private static readonly string AssemblyStamp = Guid.NewGuid().ToString("N").Substring(0, 8);
    private int _perFrame;
    private long _made;

    /// <summary>DIAGNOSTIC ONLY: runs every pending .NET finalizer now, on the main thread's request, so a following
    /// reload starts with none outstanding. Used to test a hypothesis, never as a fix.</summary>
    public string DrainFinalizers()
    {
        long before = GC.GetTotalMemory(false);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        return $"ms={sw.ElapsedMilliseconds} bytes_before={before} bytes_after={GC.GetTotalMemory(false)}";
    }

    public string GetStamp() => AssemblyStamp;

    public void Start(int users, bool join) => _perFrame = Math.Max(1, users);

    public override void _Process(double delta)
    {
        for (int i = 0; i < _perFrame; i++) { _ = new Junk { Value = i }; _made++; }
    }

    public void Hotplug(int pad, bool connected) { }

    public string Report() => $"stamp={AssemblyStamp} per_frame={_perFrame} made={_made} junk_alive_est={Junk.Live}";

    public void Stop() => _perFrame = 0;
}

/// <summary>A C# script class deriving from RefCounted, like every Resource the add-on defines.</summary>
public partial class Junk : RefCounted
{
    public static long Live;
    public int Value { get; set; }
    public Junk() => System.Threading.Interlocked.Increment(ref Live);
    ~Junk() => System.Threading.Interlocked.Decrement(ref Live);
}
#endif
