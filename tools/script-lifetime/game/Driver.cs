using System;
using Godot;
using GodotEnhancedInput;

// Ordinary gameplay, a few operations per frame from _Process on the main thread, with the add-on exactly as shipped:
// nothing here loads or holds a script. While the add-on's workaround for godotengine/godot#109711 is missing, these
// workloads end in Godot's FATAL "script.is_null()" abort within a few thousand operations, mostly on Linux.
// Usage: godot --headless --path . -- <workload> <gc> [operations]
//   workload: users | profiles | contexts | mapping-contexts | custom | hosts | mixed | scenes
//             prehost (run.sh starts it with no EnhancedInput autoload: no host ever exists)
//             nohost  (the autoload host is freed first: no host exists any more)
//   gc      : alloc   (about 1 MB of short-lived arrays per operation: the collector runs often, on its own)
//             collect (GC.Collect after each operation; finalizers run concurrently with the next one)
public partial class Driver : Node
{
    private string _workload = "users", _gc = "alloc";
    private int _operations = 20000, _done;
    private InputUser _user;
    private readonly Random _random = new(7);
    private readonly byte[][] _ring = new byte[64][];
    private int _ringAt;
    private byte[] _sink;
    private readonly System.Diagnostics.Stopwatch _clock = new();

    public override void _Ready()
    {
        string[] args = OS.GetCmdlineUserArgs();
        if (args.Length > 0) _workload = args[0];
        if (args.Length > 1) _gc = args[1];
        if (args.Length > 2) _operations = int.Parse(args[2]);
        // Not Free(): the root is still adding its children (the autoloads). Deleted at the end of this frame, so the
        // workload starts once the host is gone.
        if (_workload == "nohost") EnhancedInput.Instance.QueueFree();
        Console.WriteLine($"GAME start workload={_workload} gc={_gc} operations={_operations} {Retention()} {Memory()} godot={Engine.GetVersionInfo()["string"]} dotnet={System.Environment.Version}");
        _clock.Start();
    }

    // Godot's own memory and object counts, and the managed heap: for comparing versions, not checked here.
    private static string Memory() =>
        $"staticMemory={OS.GetStaticMemoryUsage()} objects={Performance.GetMonitor(Performance.Monitor.ObjectCount)} " +
        $"resources={Performance.GetMonitor(Performance.Monitor.ObjectResourceCount)} managedHeap={GC.GetTotalMemory(false)}";

    // The add-on's own retention, read by reflection (internal, and absent from versions without the workaround).
    private static string Retention()
    {
        var type = typeof(EnhancedInput).Assembly.GetType("GodotEnhancedInput.ScriptRetention");
        if (type == null) return "retention=absent";
        var shared = type.GetField("Shared", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)?.GetValue(null);
        object Get(string name) => type.GetProperty(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(shared);
        var paths = (System.Collections.ICollection)type.GetProperty("Paths", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)?.GetValue(null);
        return $"retention=present held={Get("HeldCount")} paths={paths?.Count} own={Get("OwnScriptCount")}";
    }

    private InputUser User
    {
        get
        {
            if (_user == null || !_user.IsOpen) _user = EnhancedInput.Instance.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = GameInput.Config });
            return _user;
        }
    }

    public override void _Process(double delta)
    {
        if (_done < 0) return;
        if (_workload == "nohost" && EnhancedInput.Instance != null) return;   // still being deleted
        if (_workload == "scenes")
        {
            GetTree().ChangeSceneToFile("res://Level.tscn");
            Step();
        }
        else
            for (int k = 0; k < 50 && _done < _operations; k++)
            {
                Operation(_workload == "mixed" ? Mixed[_done % Mixed.Length] : _workload);
                Step();
            }
        if (_done < _operations) return;
        Console.WriteLine($"GAME DONE workload={_workload} gc={_gc} operations={_done} elapsedMs={_clock.ElapsedMilliseconds} levels={Level.Loaded} gen0Collections={GC.CollectionCount(0)} {Retention()} {Memory()}");
        _done = -1;
        GetTree().Quit();
    }

    private static readonly string[] Mixed = { "contexts", "mapping-contexts", "users", "profiles", "hosts" };

    private void Step()
    {
        _done++;
        _sink = new byte[_random.Next(1, 64) * 1024];
        if (_gc == "alloc")
            for (int k = 0; k < 32; k++) _ring[_ringAt++ & 63] = new byte[32 * 1024];
        else if (_gc == "collect") GC.Collect();
        if (_done % 1000 == 0) Console.WriteLine($"GAME progress {_done} gen0Collections={GC.CollectionCount(0)}");
    }

    private void Operation(string workload)
    {
        switch (workload)
        {
            case "users":              // a player joins, opens and closes a menu, reads the profile, leaves
            {
                var user = EnhancedInput.Instance.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = GameInput.Config });
                user.PushContext(GameInput.PauseMenu).Release();
                _ = user.Profiles.Current;
                user.Close();
                break;
            }
            case "profiles":           // the profile of a new user
            {
                var user = EnhancedInput.Instance.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = GameInput.Config });
                _ = user.Profiles.Current;
                user.Close();
                break;
            }
            case "contexts":           // open and close a menu: the handle is released and dropped
                User.PushContext(GameInput.PauseMenu).Release();
                break;
            case "mapping-contexts":   // a context built in code, pushed then released
                User.PushContext(GameInput.MakeLevelContext(_done)).Release();
                break;
            case "prehost":            // settings built before any host exists (a loading screen), or after the last one
            case "nohost":             // is gone (input torn down while the game goes on): made, then dropped
            {
                if (EnhancedInput.Instance != null) throw new InvalidOperationException("a host exists");
                _ = new InputUserOptions { Name = "player", Configuration = GameInput.Config };
                _ = InputRoute.Manual();
                _ = GameInput.MakeLevelContext(_done);
                break;
            }
            case "custom":             // a level context using the game's own trigger, plus its own modifier and condition
            {
                var context = EnhancedInputMappingContext.Create($"custom_{_done % 8}");
                context.Add(GameInput.Jump, InputSource.ForKey(Key.W), new GameTapTrigger());
                _ = new GameHalfModifier();
                _ = new GameAlwaysCondition();
                User.PushContext(context).Release();
                break;
            }
            case "hosts":              // a second host (a split-screen lobby, a tool) made, used and freed
            {
                var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
                AddChild(host);
                var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = GameInput.Config });
                _ = user.Profiles.Current;
                host.Tick(1.0 / 60);
                host.Free();
                break;
            }
        }
    }
}
