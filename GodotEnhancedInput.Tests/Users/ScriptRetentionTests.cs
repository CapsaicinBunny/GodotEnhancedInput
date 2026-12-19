using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// The hosts' hold on the plugin's scripts (ScriptRetention), the workaround for godotengine/godot#109711: which scripts
/// it holds, that the first hold takes them and the last lets them go, and when a host takes and gives back its hold.
/// These tests cannot show the protection itself: the fixture keeps every plugin script loaded for the whole run
/// (EngineFixture.LoadPluginScripts), so the engine defect never shows here. The official-player run
/// (tools/script-lifetime) is the test of that.
/// </summary>
[Collection("Godot")]
public sealed class ScriptRetentionTests
{
    private static ScriptRetention Shared => ScriptRetention.Shared;

    [Fact]
    public void Paths_AreThePluginsConcreteReferenceCountedRuntimeClasses()
    {
        var paths = ScriptRetention.Paths;
        // The classes the plugin itself creates with new during ordinary use, the ones seen aborting (InputUserOptions,
        // InputRoute, ContextHandle, InputUserProfiles, InputFrame, InputUser), and the resources a game builds in code.
        foreach (var type in new[]
                 {
                     typeof(InputUserOptions), typeof(InputRoute), typeof(ContextHandle), typeof(InputUserProfiles),
                     typeof(InputFrame), typeof(InputUser), typeof(InputScope), typeof(ActionSubscription),
                     typeof(EnhancedInputAction), typeof(EnhancedInputMappingContext), typeof(EnhancedInputConfig),
                     typeof(PressedTrigger), typeof(HoldTrigger),
                 })
            Assert.Contains(PathOf(type), paths);
        // Not nodes (deleted on the main thread, never by a finalizer), not abstract classes (no instance of their own).
        Assert.DoesNotContain(PathOf(typeof(EnhancedInput)), paths);
        Assert.DoesNotContain(PathOf(typeof(InputUserNode)), paths);
        Assert.DoesNotContain(PathOf(typeof(InputTrigger)), paths);
        Assert.All(paths, p => Assert.StartsWith("res://addons/godot_enhanced_input/", p));
        Assert.Equal(paths.Count, paths.Distinct(StringComparer.Ordinal).Count());
        foreach (var path in paths)
        {
            var type = typeof(EnhancedInput).Assembly.GetTypes().Single(t =>
                t.GetCustomAttributes(typeof(ScriptPathAttribute), false).Cast<ScriptPathAttribute>().Any(a => a.Path == path));
            Assert.True(typeof(RefCounted).IsAssignableFrom(type), $"{type} is reference-counted");
            Assert.False(type.IsAbstract, $"{type} is concrete");
        }
    }

    [Fact]
    public void TheFirstHoldTakesTheScripts_LaterHoldsShareThem_AndTheLastLetsThemGo()
    {
        var retention = new ScriptRetention();
        Assert.Equal(0, retention.HeldCount);

        var first = retention.Acquire();
        Assert.Equal(1, retention.Holds);
        Assert.Equal(ScriptRetention.Paths.Count, retention.HeldCount);

        var second = retention.Acquire();
        Assert.Equal(2, retention.Holds);
        Assert.Equal(ScriptRetention.Paths.Count, retention.HeldCount);   // shared, not taken twice

        retention.Release(first);
        Assert.Equal(1, retention.Holds);
        Assert.Equal(ScriptRetention.Paths.Count, retention.HeldCount);   // still held for the second

        retention.Release(first);   // given back twice: the second time does nothing
        Assert.Equal(1, retention.Holds);
        Assert.Equal(ScriptRetention.Paths.Count, retention.HeldCount);

        retention.Release(second);
        Assert.Equal(0, retention.Holds);
        Assert.Equal(0, retention.HeldCount);

        retention.Release(second);
        retention.Release(null);
        Assert.Equal(0, retention.Holds);

        var again = retention.Acquire();   // after the last release, a new first hold takes them again
        Assert.Equal(ScriptRetention.Paths.Count, retention.HeldCount);
        retention.Release(again);
        Assert.Equal(0, retention.HeldCount);
    }

    [Fact]
    public void EveryHeldScriptIsTheLoadedOne()
    {
        var retention = new ScriptRetention();
        var hold = retention.Acquire();
        try
        {
            foreach (var path in ScriptRetention.Paths)
                Assert.True(ResourceLoader.HasCached(path), $"{path} is loaded");
            var options = new InputUserOptions();
            Assert.Equal(PathOf(typeof(InputUserOptions)), options.GetScript().As<Script>().ResourcePath);
        }
        finally { retention.Release(hold); }
    }

    [Fact]
    public void AHostInTheTree_HoldsFromEnteringUntilItIsDeleted_NotUntilItLeaves()
    {
        var before = Shared.Holds;
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        Assert.Equal(before, Shared.Holds);   // created: nothing yet
        var tree = (SceneTree)Godot.Engine.GetMainLoop();
        tree.Root.AddChild(host);
        Assert.Equal(before + 1, Shared.Holds);
        Assert.Equal(ScriptRetention.Paths.Count, Shared.HeldCount);

        tree.Root.RemoveChild(host);
        Assert.Equal(before + 1, Shared.Holds);   // its users and their objects outlive leaving the tree
        tree.Root.AddChild(host);
        Assert.Equal(before + 1, Shared.Holds);   // entering again takes no second hold
        host.CreateUser(InputRoute.Manual());
        Assert.Equal(before + 1, Shared.Holds);   // nor does a user

        host.Free();
        Assert.Equal(before, Shared.Holds);
    }

    [Fact]
    public void AHostOutsideTheTree_HoldsFromItsFirstUser_AndAnUnusedOneNever()
    {
        var before = Shared.Holds;
        var unused = new EnhancedInput { TickMode = TickMode.Manual };
        unused.Free();
        Assert.Equal(before, Shared.Holds);

        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var user = host.CreateUser(InputRoute.Manual());
        Assert.Equal(before + 1, Shared.Holds);
        host.CreateUser(InputRoute.Manual());
        user.Close();
        Assert.Equal(before + 1, Shared.Holds);
        host.Free();
        Assert.Equal(before, Shared.Holds);
    }

    [Fact]
    public void SeveralHosts_ShareOneSetOfScripts()
    {
        var before = Shared.Holds;
        var hosts = Enumerable.Range(0, 3).Select(_ => new EnhancedInput { TickMode = TickMode.Manual }).ToArray();
        foreach (var host in hosts) host.CreateUser(InputRoute.Manual());
        Assert.Equal(before + 3, Shared.Holds);
        Assert.Equal(ScriptRetention.Paths.Count, Shared.HeldCount);
        hosts[1].Free();
        hosts[0].Free();
        Assert.Equal(before + 1, Shared.Holds);
        Assert.Equal(ScriptRetention.Paths.Count, Shared.HeldCount);
        hosts[2].Free();
        Assert.Equal(before, Shared.Holds);
    }

    [Fact]
    public void AnInputUserNodesOwnHost_AndAnInputTestersHost_HoldWhileTheyLive()
    {
        var before = Shared.Holds;
        var tree = (SceneTree)Godot.Engine.GetMainLoop();
        var node = new InputUserNode { OwnHost = true, Name = "RetentionUser" };
        tree.Root.AddChild(node);
        Assert.Equal(before + 1, Shared.Holds);
        node.Free();
        Assert.Equal(before, Shared.Holds);

        var tester = new InputTester();
        Assert.Equal(before + 1, Shared.Holds);
        tester.Close();
        Assert.Equal(before, Shared.Holds);
    }

    [Fact]
    public void ManyHostLifetimes_LeaveNoHoldBehind()
    {
        var before = Shared.Holds;
        for (int i = 0; i < 50; i++)
        {
            var host = new EnhancedInput { TickMode = TickMode.Manual };
            host.CreateUser(InputRoute.Manual());
            host.Free();
        }
        Assert.Equal(before, Shared.Holds);
    }

    private static string PathOf(Type type) =>
        type.GetCustomAttributes(typeof(ScriptPathAttribute), false).Cast<ScriptPathAttribute>().Single().Path;
}
