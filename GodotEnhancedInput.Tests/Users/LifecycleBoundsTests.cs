using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Resource state stays bounded across repeated lifecycle operations (Step 8, item C): a host that creates a user,
/// pushes and pops contexts, plays input, records, connects and disconnects a pad and closes the user, again and again,
/// ends each cycle where it started. Measured by what can be observed from outside: the host's users, Godot's live
/// object count and managed memory. The bound is "no growth after warm-up", not a number of objects.
/// </summary>
[Collection("Godot")]
public sealed class LifecycleBoundsTests
{
    private static void Cycle(EnhancedInput host, EnhancedInputMappingContext gameplay, EnhancedInputMappingContext menu, EnhancedInputAction jump, int i)
    {
        host.NotifyJoypadConnection(1, true, "guid-cycle", "serial-cycle", "cycle pad");
        var user = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(1)));
        user.PushContext(gameplay);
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
            user.Recording.Stop();
        }
        host.NotifyJoypadConnection(1, false);
        host.Tick(Rig.Dt);
        user.Close();
        host.Tick(Rig.Dt);
    }

    [Fact]
    public void ManyUserLifecycles_LeaveNothingBehind()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("jump");
            var confirm = Make.Action("confirm");
            var gameplay = Make.Context("gameplay", Make.Bind(jump, Key.Space), Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A)));
            var menu = Make.Context("menu", Make.Bind(confirm, Key.Space));
            for (int i = 0; i < 20; i++) Cycle(host, gameplay, menu, jump, i);   // warm-up: caches, pools, JIT
            Assert.Empty(host.Users);
            long memory = Memory(), objects = Objects();   // collected first: a C# wrapper keeps its Godot object until then

            for (int i = 0; i < 200; i++) Cycle(host, gameplay, menu, jump, i);

            Assert.Empty(host.Users);
            long memoryGrowth = Memory() - memory, objectGrowth = Objects() - objects;
            Assert.True(objectGrowth <= 0, $"{objectGrowth} more Godot objects after 200 more lifecycles");
            Assert.True(memoryGrowth < 1_000_000, $"{memoryGrowth} more bytes of managed memory after 200 more lifecycles");
        }
        finally { host.Free(); }
    }

    private static long Objects() => (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);

    private static long Memory()
    {
        for (int i = 0; i < 3; i++)
        {
            System.GC.Collect();
            System.GC.WaitForPendingFinalizers();
        }
        return System.GC.GetTotalMemory(forceFullCollection: true);
    }
}
