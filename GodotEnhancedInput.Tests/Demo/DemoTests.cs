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
    public void TheDemo_ShowsTheCurrentApi_WithoutSupersededModifiersOrTriggers()
    {
        // The demo demonstrates the API: no type another one now covers (a combo is a macro, AdaptiveDeadzone a mode…).
        static bool Superseded(Resource r) => r != null && System.Attribute.IsDefined(r.GetType(), typeof(SupersededAttribute), inherit: false);
        foreach (var context in new[] { Fresh<EnhancedInputMappingContext>(Gameplay), Fresh<EnhancedInputMappingContext>(Menu) })
            foreach (var binding in context.Bindings)
            {
                binding.Triggers.Where(Superseded).Should().BeEmpty($"{context.Name}: {binding}");
                binding.Modifiers.Where(Superseded).Should().BeEmpty($"{context.Name}: {binding}");
            }
        foreach (var name in new DemoContent().AllActions.Select(a => a.Name))
        {
            var action = Fresh<EnhancedInputAction>($"{DemoContent.Folder}/actions/{name}.tres");
            action.Triggers.Where(Superseded).Should().BeEmpty(name);
            action.Modifiers.Where(Superseded).Should().BeEmpty(name);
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
            var player = EnhancedInput.Instance?.GetPlayer(0) ?? demo.GetNode<EnhancedInput>("EnhancedInput").GetPlayer(0);
            player.HasContext(demo.Gameplay).Should().BeTrue();
            var avatar = demo.GetChildren().OfType<Node2D>().Single();
            var start = avatar.Position;
            player.FeedEvent(Rig.KeyEvent(Key.W, true));
            player.Tick(Rig.Dt);
            demo._Process(Rig.Dt);
            avatar.Position.Y.Should().BeLessThan(start.Y, "the scene reads movement through the generated API");
            player.FeedEvent(Rig.KeyEvent(Key.W, false));
            player.Tick(Rig.Dt);

            player.FeedEvent(Rig.KeyEvent(Key.Escape, true));
            player.Tick(Rig.Dt);
            demo._Process(Rig.Dt);
            player.HasContext(demo.Menu).Should().BeTrue();
            player.GetContextPriority(demo.Menu).Should().Be(demo.Menu.DefaultPriority);

            player.Tick(Rig.Dt);
            player.HasContext(demo.Menu).Should().BeTrue("the held Escape is ignored by the menu until released");

            player.FeedEvent(Rig.KeyEvent(Key.Escape, false));
            player.Tick(Rig.Dt);
            player.FeedEvent(Rig.KeyEvent(Key.Escape, true));
            player.Tick(Rig.Dt);
            player.HasContext(demo.Menu).Should().BeFalse();
            player.Tick(Rig.Dt);
            player.HasContext(demo.Menu).Should().BeFalse("the Esc that closed the menu is still held: gameplay does not see it as a new press");
        }
        finally
        {
            demo.GetParent().RemoveChild(demo);
            demo.Free();
        }
    }

    [Fact]
    public void DemoScene_SecondJoypadJoinsAsANewPlayer()
    {
        var demo = Fresh<PackedScene>(Scene).Instantiate<GodotEnhancedInput.Demo.Demo>();
        demo.PersistBindings = false;
        fixture.Tree.Root.AddChild(demo);
        var system = EnhancedInput.Instance ?? demo.GetNode<EnhancedInput>("EnhancedInput");
        try
        {
            system.JoinMode.Should().Be(JoinMode.OnButtonPress);
            system.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 11 });
            system.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true, Device = 12 });

            system.Players.Should().HaveCount(2);
            system.GetJoypadOwner(11).PlayerIndex.Should().Be(0);
            var second = system.GetJoypadOwner(12);
            second.PlayerIndex.Should().Be(1);
            second.HasContext(demo.Gameplay).Should().BeTrue("the demo gives joined players the gameplay context");
        }
        finally
        {
            demo.GetParent().RemoveChild(demo);
            demo.Free();
            system.UnassignJoypad(11);
            if (GodotObject.IsInstanceValid(system)) system.JoinMode.Should().Be(JoinMode.Manual, "the demo restores the join mode");
        }
    }
}
