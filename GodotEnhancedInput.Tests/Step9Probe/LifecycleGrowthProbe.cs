using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Step9Probe;

// Step 9 diagnostic probe (scratch branch only, never on recovery/alpha-6; issue #165): how managed memory grows with
// the number of lifecycles of LifecycleBoundsTests' cycle. Writes its numbers to test-results/lifecycle-probe.txt in CI.
[Collection("Godot")]
public sealed class LifecycleGrowthProbe
{
    private readonly ITestOutputHelper _out;
    public LifecycleGrowthProbe(ITestOutputHelper output) => _out = output;

    private static void Cycle(EnhancedInput host, EnhancedInputMappingContext gameplay, EnhancedInputMappingContext menu, EnhancedInputAction jump, bool record, bool pad)
    {
        if (pad) host.NotifyJoypadConnection(1, true, "guid-cycle", "serial-cycle", "cycle pad");
        var user = pad ? host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(1))) : host.CreateUser(InputRoute.Manual());
        user.PushContext(gameplay);
        using (user.PushContext(menu, 10))
        {
            if (record) user.Recording.Start();
            user.Feed(Rig.KeyEvent(Key.Space, true));
            if (pad) host.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 1 });
            host.Tick(Rig.Dt);
            user.On(jump, ActionEvents.Completed, _ => { });
            if (pad) host.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = false, Device = 1 });
            user.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(Rig.Dt);
            if (record) user.Recording.Stop();
        }
        if (pad) host.NotifyJoypadConnection(1, false);
        host.Tick(Rig.Dt);
        user.Close();
        host.Tick(Rig.Dt);
    }

    private static long Memory()
    {
        for (int i = 0; i < 3; i++) { System.GC.Collect(); System.GC.WaitForPendingFinalizers(); }
        return System.GC.GetTotalMemory(forceFullCollection: true);
    }

    private static void Report(string line)
    {
        string workspace = System.Environment.GetEnvironmentVariable("GITHUB_WORKSPACE");
        if (string.IsNullOrEmpty(workspace)) return;
        string dir = System.IO.Path.Combine(workspace, "test-results");
        System.IO.Directory.CreateDirectory(dir);
        System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "lifecycle-probe.txt"), line + "\n");
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void Growth(bool record, bool pad)
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("jump");
            var confirm = Make.Action("confirm");
            var gameplay = Make.Context("gameplay", Make.Bind(jump, Key.Space), Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A)));
            var menu = Make.Context("menu", Make.Bind(confirm, Key.Space));
            for (int i = 0; i < 20; i++) Cycle(host, gameplay, menu, jump, record, pad);
            long start = Memory(), objects = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
            int done = 0;
            foreach (int n in new[] { 200, 400, 800, 1600 })
            {
                for (; done < n; done++) Cycle(host, gameplay, menu, jump, record, pad);
                long grown = Memory() - start;
                _out.WriteLine($"record={record} pad={pad} cycles={n} managed+{grown} B ({grown / n} B/cycle) objects+{(long)Performance.GetMonitor(Performance.Monitor.ObjectCount) - objects}");
                string line = $"PROBE record={record} pad={pad} cycles={n} managed+{grown} B ({grown / n} B/cycle) objects+{(long)Performance.GetMonitor(Performance.Monitor.ObjectCount) - objects} heap={System.GC.GetGCMemoryInfo().HeapSizeBytes} gen2={System.GC.CollectionCount(2)}";
                System.Console.WriteLine(line);
                Report(line);
            }
        }
        finally { host.Free(); }
    }
}
