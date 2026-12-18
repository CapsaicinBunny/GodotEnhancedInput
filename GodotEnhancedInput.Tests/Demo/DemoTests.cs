using FluentAssertions;
using Godot;
using GodotEnhancedInput.Demo;

namespace GodotEnhancedInput.Tests.Demo;

/// <summary>
/// Checks that the demo's saved resources load and behave, and (when GEI_WRITE_DEMO=1) rewrites them
/// from <see cref="DemoContent"/>, so the .tres files are always produced by Godot itself.
/// </summary>
[Collection("Godot")]
public class DemoTests(EngineFixture fixture)
{
    private const string Gameplay = DemoContent.Folder + "/contexts/gameplay.tres";
    private const string Menu = DemoContent.Folder + "/contexts/menu.tres";
    private const string Scene = DemoContent.Folder + "/demo.tscn";

    [Fact]
    public void WriteDemoResources_WhenRequested()
    {
        if (System.Environment.GetEnvironmentVariable("GEI_WRITE_DEMO") != "1") return;

        var content = new DemoContent();
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(DemoContent.Folder + "/actions"));
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(DemoContent.Folder + "/contexts"));

        foreach (var action in content.AllActions)
            Save(action, $"{DemoContent.Folder}/actions/{action.Name}.tres");
        Save(content.Gameplay, Gameplay);
        Save(content.Menu, Menu);

        var root = new GodotEnhancedInput.Demo.Demo { Name = "Demo", Gameplay = content.Gameplay, Menu = content.Menu };
        var packed = new PackedScene();
        packed.Pack(root).Should().Be(Error.Ok);
        ResourceSaver.Save(packed, Scene).Should().Be(Error.Ok);
        root.Free();
    }

    // A fresh load (sub-resources too): a cached instance the .NET finalizer is releasing on its own thread, after
    // another test dropped it, can come back as nothing (an intermittent CI failure; see CodeGenTests).
    private static T Fresh<T>(string path) where T : Resource
    {
        var loaded = ResourceLoader.Load(path, null, ResourceLoader.CacheMode.IgnoreDeep);
        loaded.Should().BeOfType<T>($"{path} should load");
        return (T)loaded;
    }

    private static void Save(Resource resource, string path)
    {
        ResourceSaver.Save(resource, path).Should().Be(Error.Ok);
        resource.TakeOverPath(path);
    }

    [Fact]
    public void SavedContexts_LoadWithTheirBindings()
    {
        var gameplay = Fresh<EnhancedInputMappingContext>(Gameplay);
        var menu = Fresh<EnhancedInputMappingContext>(Menu);
        var expected = new DemoContent();

        gameplay.Should().NotBeNull();
        gameplay.Bindings.Count.Should().Be(expected.Gameplay.Bindings.Count);
        menu.BlockLowerPriority.Should().BeTrue();

        var dash = gameplay.Bindings.First(b => b.Action.Name == "dash" && b.Source.Kind == SourceKind.Key);
        dash.Triggers.Should().ContainItemsAssignableTo<InputTrigger>();
        dash.Triggers.OfType<ConditionTrigger>().Single().RequiredAction.Name.Should().Be("sprint");
        var jump = gameplay.Bindings.First(b => b.Action.Name == "jump" && b.Source.Kind == SourceKind.Key);
        var blocker = jump.Triggers.OfType<ConditionTrigger>().Single();
        blocker.Mode.Should().Be(ConditionTriggerMode.Block);
        blocker.Condition.Should().BeOfType<ActionTriggeredCondition>().Which.Action.Name.Should().Be("dash");
        gameplay.Bindings.First(b => b.Action.Name == "move").Action.ValueKind.Should().Be(ActionValueKind.Axis2D);
    }

    [Fact]
    public void SavedContexts_Drive_ChordTapHoldAndMacro()
    {
        var gameplay = Fresh<EnhancedInputMappingContext>(Gameplay);
        EnhancedInputAction Find(string name) => gameplay.Bindings.First(b => b.Action.Name == name).Action;
        using var rig = new Rig().Add(gameplay);

        rig.Press(Key.Space).Tick();
        rig.Player.WasTriggered(Find("jump")).Should().BeTrue();
        rig.Release(Key.Space).Tick();
        rig.Press(Key.Shift).Press(Key.Space).Tick();
        rig.Player.WasTriggered(Find("dash")).Should().BeTrue();
        rig.Player.WasTriggered(Find("jump")).Should().BeFalse();
        rig.Player.WasTriggered(Find("spin")).Should().BeTrue("jump then dash is the spin macro");
        rig.Release(Key.Space).Release(Key.Shift).Tick();

        rig.Press(Key.F).Tick(5).Release(Key.F).Tick();
        rig.Player.WasTriggered(Find("inspect")).Should().BeTrue();

        rig.Press(Key.F).TickFor(0.6);
        rig.Player.IsTriggered(Find("pick_up")).Should().BeFalse("one shot");
        rig.Player.GetState(Find("inspect")).Phase.Should().Be(TriggerPhase.Idle, "held too long for a tap");
    }

    [Fact]
    public void TheDemo_LoadsEveryModifierAndTrigger()
    {
        // The demo's saved files load (Fresh fails on a file naming a script the plugin no longer has), every slot filled.
        var content = new DemoContent();
        foreach (var (context, saved) in new[] { (Fresh<EnhancedInputMappingContext>(Gameplay), content.Gameplay), (Fresh<EnhancedInputMappingContext>(Menu), content.Menu) })
        {
            // The checks below run over the loaded bindings: a context that loaded empty would pass them on nothing.
            context.Bindings.Should().NotBeEmpty(context.Name);
            context.Bindings.Count.Should().Be(saved.Bindings.Count, $"{context.Name} loads every binding it was saved with");
            foreach (var binding in context.Bindings)
            {
                binding.Triggers.Should().NotContainNulls($"{context.Name}: {binding}");
                binding.Modifiers.Should().NotContainNulls($"{context.Name}: {binding}");
            }
        }
        foreach (var name in content.AllActions.Select(a => a.Name))
        {
            var action = Fresh<EnhancedInputAction>($"{DemoContent.Folder}/actions/{name}.tres");
            action.Triggers.Should().NotContainNulls(name);
            action.Modifiers.Should().NotContainNulls(name);
        }
    }

    [Fact]
    public void TheSpinMacro_IsSavedAsTheDemoBuildsIt_AndFiresForJumpThenDash()
    {
        var gameplay = Fresh<EnhancedInputMappingContext>(Gameplay);
        EnhancedInputAction Find(string name) => gameplay.Bindings.First(b => b.Action.Name == name).Action;
        var saved = gameplay.Bindings.First(b => b.Action.Name == "spin").Triggers.Should().ContainSingle().Which.Should().BeOfType<SequenceTrigger>().Subject.Sequence;
        var built = new DemoContent().Gameplay.Bindings.First(b => b.Action.Name == "spin").Triggers.OfType<SequenceTrigger>().Single().Sequence;
        static string Steps(InputSequence sequence) => string.Join(" > ", sequence.Nodes.OfType<PressNode>().Select(n => $"{n.Action.Name}:{n.ActionMoment}:{n.MaxSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}"));
        Steps(saved).Should().Be(Steps(built)).And.Be("jump:Triggered:0 > dash:Triggered:0.6");
        using var rig = new Rig().Add(gameplay);

        rig.Press(Key.Space).Tick().Release(Key.Space).Tick();
        rig.Press(Key.Shift).Press(Key.Space).Tick();
        rig.Player.WasTriggered(Find("spin")).Should().BeTrue("jump then dash");
        rig.Release(Key.Space).Release(Key.Shift).Tick(60);

        rig.Press(Key.Space).Tick().Release(Key.Space).TickFor(1.0);
        rig.Press(Key.Shift).Press(Key.Space).Tick();
        rig.Player.WasTriggered(Find("spin")).Should().BeFalse("dash came after the 0.6 s limit");
    }

    [Fact]
    public void SavedContexts_SharedRebindIds_MoveTogether()
    {
        var gameplay = Fresh<EnhancedInputMappingContext>(Gameplay);
        var menu = Fresh<EnhancedInputMappingContext>(Menu);
        EnhancedInputAction Find(EnhancedInputMappingContext c, string name) => c.Bindings.First(b => b.Action.Name == name).Action;
        using var rig = new Rig().Add(gameplay);
        rig.Player.RegisterRebindContext(menu);

        rig.Player.GetRebindSlot("jump_key").Bindings.Should().HaveCount(2, "Jump and Dash both use Space");
        rig.Player.GetRebindSlot("pause_key").Bindings.Should().HaveCount(2, "Pause and Resume, across two contexts");

        rig.Player.Rebind("jump_key", InputSource.ForKey(Key.J));
        rig.Press(Key.Shift).Press(Key.J).Tick();
        rig.Player.WasTriggered(Find(gameplay, "dash")).Should().BeTrue();
    }

    [Fact]
    public void DemoScene_Runs_AndOpensTheMenu()
    {
        var demo = Fresh<PackedScene>(Scene).Instantiate<GodotEnhancedInput.Demo.Demo>();
        demo.PersistBindings = false;
        fixture.Tree.Root.AddChild(demo);
        try
        {
            var host = EnhancedInput.Instance ?? demo.GetNode<EnhancedInput>("EnhancedInput");
            var player = host.Users.Single(u => u.Name == "Player 1");
            player.Contexts.Should().Contain(demo.Gameplay);
            var avatar = demo.GetChildren().OfType<Node2D>().Single();
            var start = avatar.Position;
            player.Feed(Rig.KeyEvent(Key.W, true));
            host.Tick(Rig.Dt);
            demo._Process(Rig.Dt);
            avatar.Position.Y.Should().BeLessThan(start.Y, "the scene reads movement through the generated API");
            player.Feed(Rig.KeyEvent(Key.W, false));
            host.Tick(Rig.Dt);

            player.Feed(Rig.KeyEvent(Key.Escape, true));
            host.Tick(Rig.Dt);
            demo._Process(Rig.Dt);
            player.Contexts.Should().Contain(demo.Menu);
            player.GetContextPriority(demo.Menu).Should().Be(demo.Menu.DefaultPriority);

            host.Tick(Rig.Dt);
            player.Contexts.Should().Contain(demo.Menu, "the held Escape is ignored by the menu until released");

            player.Feed(Rig.KeyEvent(Key.Escape, false));
            host.Tick(Rig.Dt);
            player.Feed(Rig.KeyEvent(Key.Escape, true));
            host.Tick(Rig.Dt);
            player.Contexts.Should().NotContain(demo.Menu);
            host.Tick(Rig.Dt);
            player.Contexts.Should().NotContain(demo.Menu, "the Esc that closed the menu is still held: gameplay does not see it as a new press");
        }
        finally
        {
            demo.GetParent().RemoveChild(demo);
            demo.Free();
        }
    }

    [Fact]
    public void DemoScene_AJoypadJoinsAsANewPlayer()
    {
        var demo = Fresh<PackedScene>(Scene).Instantiate<GodotEnhancedInput.Demo.Demo>();
        demo.PersistBindings = false;
        fixture.Tree.Root.AddChild(demo);
        var system = EnhancedInput.Instance ?? demo.GetNode<EnhancedInput>("EnhancedInput");
        try
        {
            int before = system.Users.Count;
            system.NotifyJoypadConnection(11, true, "guid-demo-11", "serial-demo-11", "Pad");
            system.NotifyJoypadConnection(12, true, "guid-demo-12", "serial-demo-12", "Pad");
            system.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 11 });
            system.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 12 });

            system.Users.Should().HaveCount(before + 2, "each pad joined as a user (the demo's join adapter)");
            var second = system.GetDeviceUsers(system.GetJoypadDevice(12)).Single();
            second.Name.Should().Be("Player 3");
            second.Contexts.Should().Contain(demo.Gameplay, "the demo gives joined players the gameplay context");
        }
        finally
        {
            demo.GetParent().RemoveChild(demo);
            demo.Free();
            system.NotifyJoypadConnection(11, false);
            system.NotifyJoypadConnection(12, false);
            system.Users.Should().NotContain(u => u.Name.StartsWith("Player "), "the demo closes its players");
        }
    }
}
