using System.Threading;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// #169, Defect B, under load (explicit: run by hand, under the suite lock, for the before-and-after measurement): a
/// GDScript HUD calls one of the four lists of users every frame while the host raises the listed user's action
/// signals and a thread runs the finalizer throughout. Before the correction, the finalizer's release of a list's
/// wrapper raced the engine thread: typed C# handlers missed signals ("Handle is not initialized"), and the engine could
/// abort (<c>!is_released()</c>). Every typed handler must get every signal the runtime raised. GEI_LIFETIME_FRAMES
/// sets the frames (default 17000); GEI_LISTS limits the lists run (comma-separated).
/// </summary>
[Collection("Godot")]
public sealed class ScriptUserArrayStressTests(EngineFixture fixture)
{
    private const string XboxGuid = "030000005e040000e002000000007200";

    private const string Hud = """
        extends RefCounted
        var seen := 0
        func poll(list: String, host, join, pad, back) -> void:
            match list:
                "get_users": seen += host.get_users().size()
                "get_device_users": seen += host.get_device_users(pad).size()
                "get_reconnect_candidates": seen += host.get_reconnect_candidates(back).size()
                "join_get_users": seen += join.get_users().size()

        """;

    public static readonly TheoryData<string> Lists = new() { "get_users", "get_device_users", "get_reconnect_candidates", "join_get_users" };

    [Theory(Explicit = true)]
    [MemberData(nameof(Lists))]
    public void UserLists_UnderConcurrentFinalization_LoseNoTypedCallback(string list) => Run(list, fixture.Tree, () => fixture.Frame(0));

    /// <summary>
    /// The run, in <paramref name="tree"/>, with <paramref name="frame"/> running an engine frame every 64 of the HUD's
    /// (null where the caller cannot: the official player's runner, where only the next call releases a list).
    /// </summary>
    internal static void Run(string list, SceneTree tree, Action frame)
    {
        int frames = int.TryParse(System.Environment.GetEnvironmentVariable("GEI_LIFETIME_FRAMES"), out int f) ? f : 17000;
        string only = System.Environment.GetEnvironmentVariable("GEI_LISTS");
        if (!string.IsNullOrEmpty(only) && !only.Split(',').Contains(list)) return;
        Console.WriteLine($"GEI169-LIST-START {list}");
        var errors = new EngineErrorLog();
        OS.AddLogger(errors);
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual, ReconnectWithoutSerial = ReconnectPolicy.Ask };
        var join = new InputJoinAdapter { Host = host, Name = "join" };
        int stop = 0;
        Thread collector = null;
        try
        {
            host.JoypadReconnectAmbiguous += (_, _, _) => { };
            host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "Pad 0");
            host.NotifyJoypadConnection(1, true, "guid-1", "serial-1", "Pad 1");
            host.NotifyJoypadConnection(2, true, XboxGuid, null, "Xbox Wireless Controller");
            host.NotifyJoypadConnection(3, true, XboxGuid, null, "Xbox Wireless Controller");
            var pad = host.GetJoypadDevice(0);
            var lost = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(2)));
            host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(3)));
            var padUser = host.CreateUser(InputRoute.ForDevices(pad));
            host.NotifyJoypadConnection(2, false);
            host.NotifyJoypadConnection(3, false);
            host.NotifyJoypadConnection(2, true, XboxGuid, null, "Xbox Wireless Controller");
            var back = host.GetJoypadDevice(2);
            tree.Root.AddChild(join);
            host.FeedEvent(new InputEventJoypadButton { Device = 1, ButtonIndex = JoyButton.A, Pressed = true });
            var joined = join.Users.Single();
            // The user the polled list holds, whose signals the host raises.
            var user = list switch { "get_device_users" => padUser, "join_get_users" => joined, _ => lost };

            var actions = Enumerable.Range(0, 32).Select(i => Make.Action($"a{i}")).ToArray();
            using var game = user.PushContext(Make.Context("game", actions.Select(a => Make.Bind(a, Key.Space)).ToArray()));
            int raised = 0, typed = 0, direct = 0;
            user.State.Runtime.ActionEventRaised += _ => raised++;
            user.ActionStarted += _ => typed++;
            user.ActionTriggered += _ => typed++;
            user.ActionCompleted += _ => typed++;
            foreach (var name in new[] { "ActionStarted", "ActionTriggered", "ActionCompleted" })
                user.Connect(name, Callable.From<EnhancedInputAction>(_ => direct++));
            var script = new GDScript { SourceCode = Hud };
            Assert.Equal(Error.Ok, script.Reload());
            var hud = new RefCounted();
            hud.SetScript(script);
            using var listArg = Variant.From(list);
            using var hostArg = Variant.From(host);
            using var joinArg = Variant.From(join);
            using var padArg = Variant.From(pad);
            using var backArg = Variant.From(back);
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
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int index = 0; index < frames; index++)
            {
                hud.Call("poll", listArg, hostArg, joinArg, padArg, backArg).Dispose();
                for (int i = 0; i < 4; i++)
                {
                    user.Feed(Rig.KeyEvent(Key.Space, true));
                    host.Tick(Rig.Dt);
                    user.Feed(Rig.KeyEvent(Key.Space, false));
                    host.Tick(Rig.Dt);
                }
                if (index % 64 == 0) frame?.Invoke();   // the engine's frames, as a game's would come
            }
            Volatile.Write(ref stop, 1);
            collector.Join();
            int handles = errors.Entries.Count(e => e.Message.Contains("Handle is not initialized", StringComparison.Ordinal));
            Console.WriteLine($"GEI169-LIST-STRESS {list}: frames={frames} seconds={clock.Elapsed.TotalSeconds:F1} raised={raised} typed={typed} "
                              + $"direct={direct} lost={raised - typed} handle-errors={handles} errors={errors.Entries.Count} "
                              + $"managed-MB={GC.GetTotalMemory(false) / (1024 * 1024)} objects={Performance.GetMonitor(Performance.Monitor.ObjectCount)} "
                              + $"peak-working-set-MB={System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 / (1024 * 1024)}");
            Assert.True(raised > 0);
            Assert.Equal(raised, typed);
            Assert.Equal(raised, direct);
            Assert.Empty(errors.Entries);
        }
        finally
        {
            Volatile.Write(ref stop, 1);
            collector?.Join();
            OS.RemoveLogger(errors);
            join.Free();
            host.Free();
        }
    }
}
