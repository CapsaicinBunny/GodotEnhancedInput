using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// Files written before the identity logic (<see cref="EnhancedInputResource"/>) and the step logic
/// (<see cref="InputStepNode"/>) were shared still load with the same values; Godot lists each property once and in the
/// order it always did (each type still declares its own exported properties). The texts are written out here, so the
/// check does not depend on what the current code would save.
/// </summary>
[Collection("Godot")]
public class SavedFormatTests
{
    private const string Scripts = "res://addons/godot_enhanced_input";

    internal const string OldAction = $$"""
        [gd_resource type="Resource" script_class="EnhancedInputAction" format=3]

        [ext_resource type="Script" path="{{Scripts}}/Resources/EnhancedInputAction.cs" id="1"]

        [resource]
        script = ExtResource("1")
        Name = "jump"
        Id = "act_jump"
        FormerIds = PackedStringArray("old_jump", "hop")
        DisplayName = "Jump"
        ValueKind = 1
        Description = "Space or A."
        """;

    internal const string OldUnnamedAction = $$"""
        [gd_resource type="Resource" script_class="EnhancedInputAction" format=3]

        [ext_resource type="Script" path="{{Scripts}}/Resources/EnhancedInputAction.cs" id="1"]

        [resource]
        script = ExtResource("1")
        DisplayName = "Crouch"
        """;

    internal const string OldContext = $$"""
        [gd_resource type="Resource" script_class="EnhancedInputMappingContext" format=3]

        [ext_resource type="Script" path="{{Scripts}}/Resources/EnhancedInputMappingContext.cs" id="1"]

        [resource]
        script = ExtResource("1")
        Name = "gameplay"
        Id = "ctx_gameplay"
        FormerIds = PackedStringArray("on_foot")
        DefaultPriority = 3
        BlockLowerPriority = true
        """;

    internal const string OldConfig = $$"""
        [gd_resource type="Resource" script_class="EnhancedInputConfig" format=3]

        [ext_resource type="Script" path="{{Scripts}}/Resources/EnhancedInputConfig.cs" id="1"]

        [resource]
        script = ExtResource("1")
        Id = "cfg_game"
        Name = "game"
        """;

    internal const string OldUnnamedConfig = $$"""
        [gd_resource type="Resource" script_class="EnhancedInputConfig" format=3]

        [ext_resource type="Script" path="{{Scripts}}/Resources/EnhancedInputConfig.cs" id="1"]

        [resource]
        script = ExtResource("1")
        """;

    internal const string OldLayout = $$"""
        [gd_resource type="Resource" script_class="InputBindingLayout" format=3]

        [ext_resource type="Script" path="{{Scripts}}/Resources/InputBindingLayout.cs" id="1"]

        [resource]
        script = ExtResource("1")
        Id = "southpaw"
        DisplayName = "Southpaw"
        Description = "Sticks swapped."
        """;

    // A macro with every kind of input step: press on an input and on an action, motion on a stick and on an action,
    // and trigger steps on an input and on an action.
    internal const string OldMacro = $$"""
        [gd_resource type="Resource" format=3]

        [ext_resource type="Script" path="{{Scripts}}/Sequences/InputSequence.cs" id="1"]
        [ext_resource type="Script" path="{{Scripts}}/Sequences/SequenceNode.cs" id="2"]
        [ext_resource type="Script" path="{{Scripts}}/Sequences/PressNode.cs" id="3"]
        [ext_resource type="Script" path="{{Scripts}}/Sequences/MotionNode.cs" id="4"]
        [ext_resource type="Script" path="{{Scripts}}/Sequences/TriggerNode.cs" id="5"]
        [ext_resource type="Script" path="{{Scripts}}/Resources/InputSource.cs" id="6"]
        [ext_resource type="Script" path="{{Scripts}}/Resources/EnhancedInputAction.cs" id="7"]
        [ext_resource type="Script" path="{{Scripts}}/Triggers/HoldTrigger.cs" id="8"]
        [ext_resource type="Script" path="{{Scripts}}/Triggers/InputTrigger.cs" id="9"]

        [sub_resource type="Resource" id="dash"]
        script = ExtResource("7")
        Name = "dash"

        [sub_resource type="Resource" id="key_f"]
        script = ExtResource("6")
        Key = 70

        [sub_resource type="Resource" id="stick"]
        script = ExtResource("6")
        Kind = 3

        [sub_resource type="Resource" id="hold"]
        script = ExtResource("8")
        HoldSeconds = 0.8

        [sub_resource type="Resource" id="hold2"]
        script = ExtResource("8")
        HoldSeconds = 0.3

        [sub_resource type="Resource" id="press_action"]
        script = ExtResource("3")
        Source = 1
        Action = SubResource("dash")
        ActionMoment = 2
        HoldSeconds = 0.75
        Id = 2
        GraphPosition = Vector2(300, 0)
        MaxSeconds = 0.6

        [sub_resource type="Resource" id="press_input"]
        script = ExtResource("3")
        Input = SubResource("key_f")
        Moment = 2
        Id = 3

        [sub_resource type="Resource" id="motion_input"]
        script = ExtResource("4")
        Input = SubResource("stick")
        Kind = 1
        Degrees = 360.0
        Id = 4

        [sub_resource type="Resource" id="motion_action"]
        script = ExtResource("4")
        Source = 1
        Action = SubResource("dash")
        Id = 5

        [sub_resource type="Resource" id="trigger_input"]
        script = ExtResource("5")
        Input = SubResource("key_f")
        Triggers = Array[ExtResource("9")]([SubResource("hold")])
        Id = 6

        [sub_resource type="Resource" id="trigger_action"]
        script = ExtResource("5")
        Source = 1
        Action = SubResource("dash")
        Triggers = Array[ExtResource("9")]([SubResource("hold2")])
        Id = 7

        [resource]
        script = ExtResource("1")
        Nodes = Array[ExtResource("2")]([SubResource("press_action"), SubResource("press_input"), SubResource("motion_input"), SubResource("motion_action"), SubResource("trigger_input"), SubResource("trigger_action")])
        """;

    /// <summary>Writes a text to a file of its own and loads it fresh (sub-resources too).</summary>
    internal static T LoadText<T>(string text, string fileName) where T : Resource
    {
        var dir = Path.Combine(Path.GetTempPath(), "gei-saved-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName).Replace('\\', '/');
        File.WriteAllText(path, text.Replace("\r\n", "\n"));
        try
        {
            var loaded = ResourceLoader.Load(path, null, ResourceLoader.CacheMode.IgnoreDeep);
            loaded.Should().BeOfType<T>($"{fileName} should load");
            return (T)loaded;
        }
        finally { Directory.Delete(dir, true); }
    }

    private static int Listed(GodotObject target, string property)
        => target.GetPropertyList().Count(p => p["name"].AsString() == property);

    // The saved (storage) properties in the order Godot lists them, without the script and Resource's own.
    private static List<string> Stored(GodotObject target)
        => target.GetPropertyList()
            .Where(p => (p["usage"].AsInt64() & (long)PropertyUsageFlags.Storage) != 0)
            .Select(p => p["name"].AsString())
            .Where(n => n != "script" && !n.StartsWith("resource_"))
            .ToList();

    // Declaration order, whichever way round this engine lists a class's properties (a type with no script base tells).
    private static List<string> InDeclarationOrder(GodotObject target)
    {
        var layout = Stored(new InputBindingLayout());
        var declared = new[] { "Id", "DisplayName", "Description", "Parent", "Overrides", "Actions" };
        layout.Should().Match<List<string>>(l => l.SequenceEqual(declared) || l.SequenceEqual(declared.Reverse()));
        var list = Stored(target);
        if (layout[0] != declared[0]) list.Reverse();
        return list;
    }

    private static readonly string[] StepBase = { "Id", "GraphPosition", "MinSeconds", "MaxSeconds", "Only" };

    public static TheoryData<string, string[]> DeclaredOrders => new()
    {
        { nameof(EnhancedInputAction), new[] { "Name", "Id", "FormerIds", "DisplayName", "MirrorToInputMap", "KeepBufferedWhenCanceled", "Evaluation",
            "ValueKind", "Accumulation", "Ownership", "ConsumeInput", "TriggerWhenPaused", "Modifiers", "Triggers", "Events", "Description",
            "IntentionalIssues", "Options", "Selection", "DefaultOptionId", "InvalidOption", "IntegerRounding", "ClampInteger", "IntegerMinimum",
            "IntegerMaximum" } },
        { nameof(EnhancedInputMappingContext), new[] { "Name", "Id", "FormerIds", "DefaultPriority", "Bindings", "BlockLowerPriority", "Description",
            "IntentionalIssues" } },
        { nameof(EnhancedInputConfig), new[] { "Id", "Name", "Actions", "Contexts", "StartupContexts", "ControlSchemes", "DefaultControlScheme", "DefaultSettings",
            "HapticEffects", "TouchLayouts", "PromptIcons", "Layouts", "ProfilePresets", "Description" } },
        { nameof(PressNode), new[] { "Source", "Input", "Action", "Moment", "ActionMoment", "HoldSeconds", "AnyOfEvents" } },
        { nameof(MotionNode), new[] { "Source", "Input", "Action", "Kind", "Direction", "SectorDegrees", "Sense", "Degrees", "ReverseToleranceDegrees",
            "MaxJumpDegrees", "MinRadius", "ChargeSeconds", "FlickSeconds", "FlickRestRadius", "FlickRadius", "FlickTowardsDirection" } },
        { nameof(TriggerNode), new[] { "Source", "Input", "Action", "Triggers" } },
        { nameof(InputSequence), new[] { "Nodes", "Links", "ValueLinks", "CancelWhen", "StrictOrder", "ToleranceSeconds", "RestartWithLatePress" } },
    };

    private static GodotObject Create(string type) => type switch
    {
        nameof(EnhancedInputAction) => WithLists(new EnhancedInputAction()),   // empty lists are not saved
        nameof(EnhancedInputMappingContext) => new EnhancedInputMappingContext(),
        nameof(EnhancedInputConfig) => new EnhancedInputConfig(),
        nameof(PressNode) => new PressNode(),
        nameof(MotionNode) => new MotionNode(),
        nameof(InputSequence) => new InputSequence(),
        _ => new TriggerNode(),
    };

    private static EnhancedInputAction WithLists(EnhancedInputAction action)
    {
        action.Modifiers.Add(new NegateModifier());
        action.Triggers.Add(new PressedTrigger());
        return action;
    }

    [Theory]
    [MemberData(nameof(DeclaredOrders))]
    public void SavedProperties_KeepTheirOrder(string type, string[] own)
    {
        var target = Create(type);
        // Declared by the type itself: Godot lists a base script's exported properties after the type's own, under a
        // header of their own, so a property moved to a base would leave its place in the Inspector and in saved files.
        foreach (var name in own)
            target.GetType().GetProperty(name).DeclaringType.Should().Be(target.GetType(), $"{type}.{name} stays declared by {type}");
        var list = InDeclarationOrder(target);
        if (target is SequenceNode)
            list.Should().Match<List<string>>(l => l.SequenceEqual(StepBase.Concat(own)) || l.SequenceEqual(own.Concat(StepBase)),
                $"{type}: its own properties, {own[0]} first, in one block beside the node's common ones ({string.Join(", ", list)})");
        else
            list.Should().Equal(own, $"{type} lists and saves them as it always did");

        // No header of a shared base among the type's own properties.
        var raw = target.GetPropertyList().ToList();
        int first = raw.FindIndex(p => p["name"].AsString() == own[0]);
        int last = raw.FindIndex(p => p["name"].AsString() == own[^1]);
        foreach (var p in raw.Skip(System.Math.Min(first, last)).Take(System.Math.Abs(last - first)))
            if ((p["usage"].AsInt64() & (long)PropertyUsageFlags.Category) != 0)
                $"{p["name"]} {p["hint_string"]}".Should().NotContainAny(nameof(EnhancedInputResource), nameof(InputStepNode));
    }

    [Fact]
    public void IdentityProperties_AreListedOnce()
    {
        foreach (var target in new GodotObject[] { new EnhancedInputAction(), new EnhancedInputMappingContext() })
            foreach (var property in new[] { "Name", "Id", "FormerIds" })
                Listed(target, property).Should().Be(1, $"{target.GetType().Name}.{property} is saved once");
        var config = new EnhancedInputConfig();
        Listed(config, "Name").Should().Be(1);
        Listed(config, "Id").Should().Be(1);
        var layout = new InputBindingLayout();
        Listed(layout, "Id").Should().Be(1);
        Listed(layout, "DisplayName").Should().Be(1);
    }

    [Fact]
    public void StepProperties_AreListedOnce()
    {
        foreach (var node in new SequenceNode[] { new PressNode(), new MotionNode(), new TriggerNode() })
            foreach (var property in new[] { "Source", "Input", "Action", "Id", "Only" })
                Listed(node, property).Should().Be(1, $"{node.GetType().Name}.{property} is saved once");
    }

    [Fact]
    public void OldActionsAndContexts_LoadTheirIdentity()
    {
        var action = LoadText<EnhancedInputAction>(OldAction, "jump.tres");
        action.Name.Should().Be("jump");
        action.Id.Should().Be("act_jump");
        action.FormerIds.Should().Equal("old_jump", "hop");
        action.DisplayName.Should().Be("Jump");
        action.ValueKind.Should().Be(ActionValueKind.Axis1D);
        action.Description.Should().Be("Space or A.");
        foreach (var text in new[] { "jump", "act_jump", "old_jump", "hop" }) action.Matches(text).Should().BeTrue(text);
        action.Matches("Jump").Should().BeFalse("the display name is not an id");
        action.Matches("").Should().BeFalse();

        var unnamed = LoadText<EnhancedInputAction>(OldUnnamedAction, "unnamed_file.tres");
        unnamed.ResourcePath = "res://gei_test_nowhere/unnamed_file.tres";
        unnamed.Name.Should().Be("unnamed_file", "no name: the file name");
        unnamed.Id.Should().Be("unnamed_file", "no id: the name");
        unnamed.ResourceName = "crouch";
        unnamed.Name.Should().Be("crouch", "no name: the resource name");
        unnamed.Id.Should().Be("crouch", "no id: the name");

        var context = LoadText<EnhancedInputMappingContext>(OldContext, "gameplay.tres");
        context.Name.Should().Be("gameplay");
        context.Id.Should().Be("ctx_gameplay");
        context.FormerIds.Should().Equal("on_foot");
        context.DefaultPriority.Should().Be(3);
        context.BlockLowerPriority.Should().BeTrue();
        context.Matches("on_foot").Should().BeTrue();
        context.Matches("gameplay").Should().BeTrue();
        context.Matches("vehicle").Should().BeFalse();
    }

    [Fact]
    public void OldConfigsAndLayouts_LoadTheirIdentity()
    {
        var config = LoadText<EnhancedInputConfig>(OldConfig, "game_input.tres");
        config.Id.Should().Be("cfg_game");
        config.Name.Should().Be("game");

        var unnamed = LoadText<EnhancedInputConfig>(OldUnnamedConfig, "player_input.tres");
        unnamed.ResourceName = "player_input";
        unnamed.Name.Should().BeEmpty("a config's name never falls back on the resource (the code generator picks the file then)");
        unnamed.Id.Should().BeEmpty();
        InputCodeGenerator.ClassNameFor(unnamed, "res://input/other.tres").Should().Be("OtherInput");

        var layout = LoadText<InputBindingLayout>(OldLayout, "southpaw.tres");
        layout.Id.Should().Be("southpaw");
        layout.DisplayName.Should().Be("Southpaw");
        layout.Name.Should().Be("Southpaw");
        layout.Description.Should().Be("Sticks swapped.");
        layout.Matches("southpaw").Should().BeTrue();
        layout.Matches("Southpaw").Should().BeTrue();
    }

    [Fact]
    public void OldMacros_LoadTheirSteps()
    {
        var macro = LoadText<InputSequence>(OldMacro, "macro.tres");
        macro.Nodes.Should().HaveCount(6);

        var pressAction = macro.Nodes[0].Should().BeOfType<PressNode>().Subject;
        pressAction.Source.Should().Be(StepSource.Action);
        pressAction.Action.Name.Should().Be("dash");
        pressAction.Input.Should().BeNull();
        pressAction.ActionMoment.Should().Be(ActionStepMoment.InputHeld);
        pressAction.HoldSeconds.Should().Be(0.75f);
        pressAction.Id.Should().Be(2);
        pressAction.GraphPosition.Should().Be(new Vector2(300, 0));
        pressAction.MaxSeconds.Should().Be(0.6f);

        var pressInput = macro.Nodes[1].Should().BeOfType<PressNode>().Subject;
        pressInput.Source.Should().Be(StepSource.Input);
        pressInput.Input.Key.Should().Be(Key.F);
        pressInput.Moment.Should().Be(PressMoment.Hold);

        var motionInput = macro.Nodes[2].Should().BeOfType<MotionNode>().Subject;
        motionInput.Source.Should().Be(StepSource.Input);
        motionInput.Input.Should().NotBeNull();
        motionInput.Kind.Should().Be(MotionKind.QuarterCircle);
        motionInput.Degrees.Should().Be(360f);

        var motionAction = macro.Nodes[3].Should().BeOfType<MotionNode>().Subject;
        motionAction.Source.Should().Be(StepSource.Action);
        motionAction.Action.Should().BeSameAs(pressAction.Action, "one sub-resource");

        var triggerInput = macro.Nodes[4].Should().BeOfType<TriggerNode>().Subject;
        triggerInput.Source.Should().Be(StepSource.Input);
        triggerInput.Input.Should().BeSameAs(pressInput.Input);
        triggerInput.Triggers.Should().ContainSingle().Which.Should().BeOfType<HoldTrigger>().Which.HoldSeconds.Should().Be(0.8f);

        var triggerAction = macro.Nodes[5].Should().BeOfType<TriggerNode>().Subject;
        triggerAction.Source.Should().Be(StepSource.Action);
        triggerAction.Action.Should().BeSameAs(pressAction.Action);
        triggerAction.Triggers.Should().ContainSingle().Which.Should().BeOfType<HoldTrigger>().Which.HoldSeconds.Should().Be(0.3f);

        // What the steps read, through the shared step members.
        foreach (int i in new[] { 0, 3, 5 })
        {
            macro.Nodes[i].ReadsOtherActions.Should().BeTrue($"step {i} reads an action");
            var actions = new System.Collections.Generic.List<EnhancedInputAction>();
            macro.Nodes[i].CollectActions(actions);
            actions.Should().Equal(pressAction.Action);
        }
        foreach (int i in new[] { 1, 2, 4 })
        {
            macro.Nodes[i].ReadsOtherActions.Should().BeFalse($"step {i} reads an input");
            var inputs = new System.Collections.Generic.List<InputSource>();
            macro.Nodes[i].CollectInputs(inputs, new System.Collections.Generic.HashSet<InputSequence>());
            inputs.Should().ContainSingle();
        }
    }

    [Theory]
    [InlineData(typeof(PressNode), "Source", "Input: a key, a button or an axis (Listen captures it). Action: another action, with its own triggers.")]
    [InlineData(typeof(PressNode), "Input", "The key, button or axis to wait for.")]
    [InlineData(typeof(PressNode), "Action", "The action to wait for.")]
    [InlineData(typeof(MotionNode), "Source", "Input: a stick (Listen captures it). Action: a 2D action, with its modifiers.")]
    [InlineData(typeof(MotionNode), "Input", "The stick to watch.")]
    [InlineData(typeof(MotionNode), "Action", "The 2D action to watch.")]
    [InlineData(typeof(TriggerNode), "Source", "Input: a key, a button, an axis or a stick (Listen captures it). Action: another action's value.")]
    [InlineData(typeof(TriggerNode), "Input", "The input the trigger watches.")]
    [InlineData(typeof(TriggerNode), "Action", "The action whose value the trigger watches.")]
    [InlineData(typeof(PressNode), "HoldSeconds", "With Hold: how long it must be held.")]
    [InlineData(typeof(PressNode), "MaxSeconds", "The latest it counts after the previous step, in seconds (0: no limit). Later, the sequence starts over.")]
    public void EachStep_KeepsItsOwnHelp(System.Type type, string property, string help)
        => HelpAttribute.Of(type, property).Should().Be(help);

    [Fact]
    public void HiddenStepProperties_FollowTheSource()
    {
        foreach (var node in new SequenceNode[] { new PressNode(), new MotionNode(), new TriggerNode() })
        {
            bool Shown(string name) => node.GetPropertyList().Single(p => p["name"].AsString() == name)["usage"].AsInt64() is var usage
                                       && (usage & (long)PropertyUsageFlags.Editor) != 0;
            Shown("Input").Should().BeTrue($"{node.GetType().Name}: input source by default");
            Shown("Action").Should().BeFalse();
            node.Set("Source", (int)StepSource.Action);
            Shown("Input").Should().BeFalse();
            Shown("Action").Should().BeTrue();
        }
    }

    [Fact]
    public void Identity_SurvivesASaveAndLoad()
    {
        var action = EnhancedInputAction.Create("jump");
        action.Id = "act_jump";
        action.FormerIds = new[] { "hop" };
        var context = EnhancedInputMappingContext.Create("gameplay");
        context.FormerIds = new[] { "on_foot" };
        var config = new EnhancedInputConfig { Name = "game", Id = "cfg" };
        var dir = Path.Combine(Path.GetTempPath(), "gei-identity-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            T RoundTrip<T>(T resource, string file) where T : Resource
            {
                var path = Path.Combine(dir, file).Replace('\\', '/');
                ResourceSaver.Save(resource, path).Should().Be(Error.Ok);
                return (T)ResourceLoader.Load(path, null, ResourceLoader.CacheMode.IgnoreDeep);
            }
            var action2 = RoundTrip(action, "a.tres");
            action2.Name.Should().Be("jump");
            action2.Id.Should().Be("act_jump");
            action2.FormerIds.Should().Equal("hop");
            var context2 = RoundTrip(context, "c.tres");
            context2.Name.Should().Be("gameplay");
            context2.Id.Should().Be("gameplay", "the id was the name, and is saved so");
            context2.FormerIds.Should().Equal("on_foot");
            var config2 = RoundTrip(config, "g.tres");
            config2.Name.Should().Be("game");
            config2.Id.Should().Be("cfg");
        }
        finally { Directory.Delete(dir, true); }
    }
}
