using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// The session's hold on the plugin's scripts (ScriptRetention), the workaround for godotengine/godot#109711: which
/// scripts it holds, that every plugin class takes it before Godot's constructor runs, that it is taken once and kept
/// through hosts coming and going, and that it is let go for good on close; and that a game's subclass of a plugin class
/// holds its own script, once per class.
/// These tests cannot show the protection itself: the fixture keeps every plugin script loaded for the whole run
/// (EngineFixture.LoadPluginScripts), so the engine defect never shows here. The official-player run
/// (tools/script-lifetime) is the test of that.
/// </summary>
[Collection("Godot")]
public sealed class ScriptRetentionTests
{
    private static ScriptRetention Shared => ScriptRetention.Shared;
    private const string Marker = "_pluginScriptsHeld";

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
        // Not the internal class a game never makes (the plugin's own tests' error logger).
        Assert.DoesNotContain(PathOf(typeof(EngineErrorLog)), paths);
        Assert.All(paths, p => Assert.StartsWith("res://addons/godot_enhanced_input/", p));
        Assert.Equal(paths.Count, paths.Distinct(StringComparer.Ordinal).Count());
        foreach (var path in paths)
        {
            var type = typeof(EnhancedInput).Assembly.GetTypes().Single(t =>
                t.GetCustomAttributes(typeof(ScriptPathAttribute), false).Cast<ScriptPathAttribute>().Any(a => a.Path == path));
            Assert.True(typeof(RefCounted).IsAssignableFrom(type), $"{type} is reference-counted");
            Assert.False(type.IsAbstract, $"{type} is concrete");
            Assert.True(type.IsVisible, $"{type} is public");
            // A game's code can make it with new: the construction that reaches Godot's lookup of its script.
            Assert.Contains(type.GetConstructors(), c => c.IsPublic);
        }
    }

    [Fact]
    public void EveryRetainedClass_TakesTheHoldInAFieldInitializerOfItsFirstPluginClass()
    {
        // The topmost plugin class of each retained class, the one built directly on a Godot class, declares the field
        // whose initializer calls Ensure: field initializers run before the base (Godot) constructor, so before Godot's
        // lookup of the class's script, for new and for instances Godot makes.
        var roots = ScriptRetention.RetainedTypes().Select(RootOf).Distinct().ToArray();
        Assert.NotEmpty(roots);
        foreach (var root in roots)
        {
            var field = root.GetField(Marker, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            Assert.True(field != null, $"{root} declares {Marker}");
            Assert.Equal(typeof(bool), field.FieldType);
            Assert.True(field.IsInitOnly && field.IsPrivate, $"{root}.{Marker} is private readonly");
            Assert.True(field.IsDefined(typeof(IgnoreMemberAttribute), false), $"{root}.{Marker} is hidden from scripts");
        }
        // No other plugin class declares it: one call per construction.
        foreach (var type in typeof(EnhancedInput).Assembly.GetTypes())
            if (type.GetField(Marker, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) != null)
                Assert.Contains(type, roots);
    }

    [Fact]
    public void EveryPluginObject_SeesTheScriptsHeld_AndEveryHeldScriptIsTheLoadedOne()
    {
        var options = new InputUserOptions();
        Assert.True(Shared.IsHeld);
        Assert.Equal(ScriptRetention.Paths.Count, Shared.HeldCount);
        foreach (var path in ScriptRetention.Paths)
            Assert.True(ResourceLoader.HasCached(path), $"{path} is loaded");
        Assert.Equal(PathOf(typeof(InputUserOptions)), options.GetScript().As<Script>().ResourcePath);
    }

    [Fact]
    public void TakingIsDoneOnce_AndClosingLetsTheScriptsGoForGood()
    {
        var retention = new ScriptRetention();
        Assert.False(retention.IsHeld);
        Assert.Equal(0, retention.HeldCount);

        retention.Take();
        Assert.True(retention.IsHeld);
        Assert.Equal(ScriptRetention.Paths.Count, retention.HeldCount);
        retention.Take();   // a second time does nothing
        Assert.Equal(ScriptRetention.Paths.Count, retention.HeldCount);

        retention.Close();
        Assert.True(retention.IsClosed);
        Assert.Equal(0, retention.HeldCount);
        retention.Take();   // closed: never held again
        Assert.True(retention.IsClosed);
        Assert.Equal(0, retention.HeldCount);
        retention.Close();
    }

    [Fact]
    public void TheHoldOutlivesHosts_InAndOutOfTheTree_OwnHosts_AndTesters()
    {
        var tree = (SceneTree)Godot.Engine.GetMainLoop();
        for (int i = 0; i < 20; i++)
        {
            var inTree = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
            tree.Root.AddChild(inTree);
            inTree.CreateUser(InputRoute.Manual());
            var outside = new EnhancedInput { TickMode = TickMode.Manual };
            outside.CreateUser(InputRoute.Manual()).Close();
            var node = new InputUserNode { OwnHost = true, Name = "RetentionUser" };
            tree.Root.AddChild(node);
            node.Free();
            new InputTester().Close();
            inTree.Free();
            outside.Free();
            Assert.True(Shared.IsHeld);
            Assert.Equal(ScriptRetention.Paths.Count, Shared.HeldCount);
        }
        // After every host is gone, plugin objects still find their scripts held.
        _ = InputRoute.Manual();
        Assert.Equal(ScriptRetention.Paths.Count, Shared.HeldCount);
    }

    [Fact]
    public void EveryClassAGameCanDeriveFrom_HoldsItsSubclassesOwnScriptFromItsConstructor()
    {
        // Every plugin class a game can derive from (public, not sealed, reference-counted) is built on a root class whose
        // parameterless constructor calls EnsureOwnScript: a game's subclass of any of them goes through it.
        var ensure = typeof(ScriptRetention).GetMethod(nameof(ScriptRetention.EnsureOwnScript), BindingFlags.Static | BindingFlags.NonPublic);
        var derivable = typeof(EnhancedInput).Assembly.GetTypes()
            .Where(t => t.IsVisible && !t.IsSealed && !t.IsGenericTypeDefinition && typeof(RefCounted).IsAssignableFrom(t))
            .ToArray();
        Assert.Contains(typeof(InputTrigger), derivable);
        Assert.Contains(typeof(InputModifier), derivable);
        Assert.Contains(typeof(InputCondition), derivable);
        Assert.Contains(typeof(SequenceNode), derivable);
        foreach (var root in derivable.Select(RootOf).Distinct())
        {
            // Editor-only classes (an editor debugger plugin, say) are not in a game: built on a class of Godot's editor.
            if (root.BaseType.Assembly != typeof(GodotObject).Assembly) continue;
            var ctor = root.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.EmptyTypes);
            Assert.True(ctor != null && (ctor.IsPublic || ctor.IsFamily), $"{root} has a parameterless constructor a subclass can call");
            Assert.True(Calls(ctor, ensure), $"{root}() calls {nameof(ScriptRetention.EnsureOwnScript)}");
            Assert.Single(root.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
        }
    }

    [Fact]
    public void APluginObject_HoldsNothingOfItsOwn_AndItsClassIsSeenOnce()
    {
        int before = Shared.OwnScriptCount;
        for (int i = 0; i < 50; i++) _ = new PressedTrigger();
        Assert.True(Shared.HasSeen(typeof(PressedTrigger)));
        Assert.Equal(before, Shared.OwnScriptCount);
    }

    [Fact]
    public void AGameSubclassesScript_IsHeldOnceForItsClass_AndLetGoOnClose()
    {
        // A script that is not the plugin's (a game's own), on objects of two classes, many objects each.
        var script = new GDScript { SourceCode = "extends RefCounted\n" };
        Assert.Equal(Error.Ok, script.Reload());
        var retention = new ScriptRetention();
        for (int i = 0; i < 20; i++)
        {
            var first = new RefCounted();
            first.SetScript(script);
            retention.HoldOwnScript(first, typeof(GameSubclassA));
            var second = new RefCounted();
            second.SetScript(script);
            retention.HoldOwnScript(second, typeof(GameSubclassB));
        }
        Assert.Equal(2, retention.OwnScriptCount);   // one per class, not per object
        Assert.True(retention.HasSeen(typeof(GameSubclassA)));

        // A plugin script shown by a class with none of its own is not held again.
        retention.HoldOwnScript(new PressedTrigger(), typeof(GameSubclassC));
        Assert.Equal(2, retention.OwnScriptCount);

        retention.Close();
        Assert.Equal(0, retention.OwnScriptCount);
        var late = new RefCounted();
        late.SetScript(script);
        retention.HoldOwnScript(late, typeof(GameSubclassD));   // closed: nothing is held again
        Assert.Equal(0, retention.OwnScriptCount);
    }

    private sealed class GameSubclassA { }
    private sealed class GameSubclassB { }
    private sealed class GameSubclassC { }
    private sealed class GameSubclassD { }

    // Whether the method's IL calls the given method (a call instruction with its metadata token).
    private static bool Calls(MethodBase method, MethodInfo callee)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray() ?? Array.Empty<byte>();
        for (int i = 0; i + 4 < il.Length; i++)
            if (il[i] == 0x28 && BitConverter.ToInt32(il, i + 1) == callee.MetadataToken && method.Module == callee.Module) return true;
        return false;
    }

    private static Type RootOf(Type type)
    {
        var t = type;
        while (t.BaseType != null && t.BaseType.Assembly == type.Assembly) t = t.BaseType;
        return t;
    }

    private static string PathOf(Type type) =>
        type.GetCustomAttributes(typeof(ScriptPathAttribute), false).Cast<ScriptPathAttribute>().Single().Path;
}
