using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Godot;

// An engine-only reproduction of godotengine/godot#109711: nothing but Godot and one C# RefCounted class (Probe), no
// add-on, no script held by anyone but the Probe instances. Each iteration drops the only Probe, starts a collection so
// its finalizer releases it on the .NET finalizer thread, and constructs a new Probe on the main thread at once. While
// the defect is present, Godot aborts within a few thousand iterations:
//   FATAL: Condition "script.is_null()" is true. (tie_user_managed_to_unmanaged)
// Usage: godot --headless --path . -- [iterations]
public partial class Main : Node
{
    public override void _Ready() => Callable.From(Run).CallDeferred();

    private void Run()
    {
        string[] args = OS.GetCmdlineUserArgs();
        int iterations = args.Length > 0 ? int.Parse(args[0]) : 50_000;
        var random = new Random(1);
        Console.WriteLine($"MRP start iterations={iterations} godot={Engine.GetVersionInfo()["string"]} dotnet={System.Environment.Version}");
        int i = 0;
        for (; i < iterations; i++)
        {
            MakeAndDrop();
            GC.Collect(0, GCCollectionMode.Forced, blocking: true);   // the finalizer runs concurrently with what follows
            Thread.SpinWait(random.Next(0, 400));
            MakeAndDrop();
            if (i % 1000 == 0) Console.WriteLine($"MRP progress {i}");
        }
        Console.WriteLine($"MRP DONE iterations={i}");
        GetTree().Quit();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void MakeAndDrop() => _ = new Probe();
}
