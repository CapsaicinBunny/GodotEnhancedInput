using System;
using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>AUD-17 … AUD-24: the code audit's findings at the public API (edges, priorities, authoring, scripts).</summary>
[Collection("Godot")]
public class ApiBoundaryTests
{
    // ------------------------------------------------------------------
    //  AUD-17: WasPressed / WasReleased follow the input
    // ------------------------------------------------------------------

    [Fact]
    public void WasReleased_WaitsForTheKey_WhileAPressedTriggerCompletesWithItHeld()
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space, new PressedTrigger())));
        int completed = 0;
        rig.Player.Bind(jump, ActionEvents.Completed, _ => completed++);

        rig.Press(Key.Space).Tick();
        rig.Player.WasPressed(jump).Should().BeTrue();
        rig.Player.WasStarted(jump).Should().BeTrue();

        for (int i = 0; i < 5; i++)
        {
            rig.Tick();
            rig.Player.WasReleased(jump).Should().BeFalse("the key is still held");
        }
        completed.Should().Be(1, "the Pressed trigger completes while the key is held: that is the lifecycle, WasCompleted");
        rig.Player.IsInputDown(jump).Should().BeTrue();

        rig.Release(Key.Space).Tick();
        rig.Player.WasReleased(jump).Should().BeTrue();
        rig.Player.WasReleased(jump).Should().BeTrue("the action's shortcut reads the same edge");
        rig.Player.IsInputDown(jump).Should().BeFalse();
    }

    [Fact]
    public void LettingGoOfOneOfTwoHeldKeys_IsNoRelease()
    {
        var sprint = Make.Action("sprint");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(sprint, Key.Shift), Make.Bind(sprint, Key.Q)));
        rig.Press(Key.Shift).Press(Key.Q).Tick();
        rig.Player.WasPressed(sprint).Should().BeTrue();
        rig.Release(Key.Shift).Tick();
        rig.Player.WasReleased(sprint).Should().BeFalse("Q still holds it");
        rig.Player.WasPressed(sprint).Should().BeFalse();
        rig.Release(Key.Q).Tick();
        rig.Player.WasReleased(sprint).Should().BeTrue();
    }

    [Fact]
    public void InputTakenAway_IsNotARelease()
    {
        var jump = Make.Action("jump");
        var context = Make.Context("C", Make.Bind(jump, Key.Space));
        using var rig = new Rig().Add(context);
        rig.Press(Key.Space).Tick();
        rig.Player.ForceRemoveContext(context);
        rig.Tick();
        rig.Player.WasReleased(jump).Should().BeFalse("the context was removed: nobody let go");
        rig.Player.WasCanceled(jump).Should().BeTrue();
        rig.Player.IsInputDown(jump).Should().BeFalse();
    }

    [Fact]
    public void AFrameView_ShowsThePressAndReleaseOfOneFrame_AndTheLifecycleApart()
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space, new PressedTrigger())));
        rig.Player.EnableFrameViews();
        rig.Press(Key.Space).Tick().Release(Key.Space).Tick();
        var frame = rig.Player.PhysicsFrame;
        rig.Player.PublishFrameIfUsed(InputLoop.Physics);
        frame.WasPressed(jump).Should().BeTrue();
        frame.WasReleased(jump).Should().BeTrue();
        frame.WasStarted(jump).Should().BeTrue();
        frame.WasCompleted(jump).Should().BeTrue();
        frame.GetState(jump).InputEdges.Should().Be(InputEdges.Pressed | InputEdges.Released);
        frame.GetState(jump).PressCount.Should().Be(1);
        frame.GetState(jump).ReleaseCount.Should().Be(1);
        rig.Player.PublishFrameIfUsed(InputLoop.Physics);
        frame.WasPressed(jump).Should().BeFalse("each frame sees an edge once");
    }

    // ------------------------------------------------------------------
    //  AUD-18: a context added without a priority gets its default
    // ------------------------------------------------------------------

    [Fact]
    public void AContextWithoutAPriority_GetsItsDefault_ByResourceAsByName()
    {
        var menu = Make.Context("menu");
        menu.DefaultPriority = 100;
        var config = new EnhancedInputConfig();
        config.Contexts.Add(menu);
        using var rig = new Rig();
        rig.Player.LoadConfiguration(config, activateStartupContexts: false);

        using (rig.Player.PushContext(menu)) rig.Player.GetContextPriority(menu).Should().Be(100, "by resource");
        using (rig.Player.PushContext("menu")) rig.Player.GetContextPriority(menu).Should().Be(100, "by name");
        rig.Player.AddContext(menu);
        rig.Player.GetContextPriority(menu).Should().Be(100);
        rig.Player.AddContext(menu, 0);
        rig.Player.GetContextPriority(menu).Should().Be(0, "an explicit 0 stays 0");
        rig.Player.ForceRemoveContext(menu);

        var gameplay = Make.Context("gameplay");
        rig.Player.AddContext(gameplay);
        rig.Player.ForceSwitchContext(gameplay, menu);
        rig.Player.GetContextPriority(menu).Should().Be(100);
        var scope = rig.Player.CreateScope();
        scope.PushContext(gameplay);
        rig.Player.GetContextPriority(gameplay).Should().Be(0);
        scope.Dispose();
    }

    // ------------------------------------------------------------------
    //  AUD-20: binding authoring is all or nothing, and conditions are explicit
    // ------------------------------------------------------------------

    [Fact]
    public void AConditionAmongTheExtras_IsRefused_AndWhenPutsItOn()
    {
        var fire = Make.Action("fire");
        var aim = Make.Action("aim");
        var context = EnhancedInputMappingContext.Create("C");
        Action add = () => context.Add(fire, "key:space", new PressedTrigger(), ActionHeldCondition.Of(aim));
        add.Should().Throw<ArgumentException>().WithMessage("*condition*When*");
        context.Bindings.Count.Should().Be(0, "nothing is added when an extra is refused");
        Action create = () => ActionBinding.Create(fire, InputSource.ForKey(Key.Space), new DeadzoneModifier(), null);
        create.Should().Throw<ArgumentException>().WithMessage("*Extra 1*");

        context.Add(fire, "key:space").When(ActionHeldCondition.Of(aim));
        context.Add(aim, "key:a");
        using var rig = new Rig().Add(context);
        rig.Press(Key.Space).Tick();
        rig.Player.IsTriggered(fire).Should().BeFalse("aim is not held");
        rig.Press(Key.A).Tick();
        rig.Player.IsTriggered(fire).Should().BeTrue();
    }

    [Fact]
    public void BindWithABadPath_AddsNothing_SoTheCorrectedRetryAddsEachOnce()
    {
        var jump = Make.Action("jump");
        var context = EnhancedInputMappingContext.Create("C");
        Action bad = () => context.Bind(jump, "key:space", "pad:not_a_control");
        bad.Should().Throw<Exception>();
        context.Bindings.Count.Should().Be(0);
        context.Bind(jump, "key:space", "pad:a");
        context.Bindings.Count.Should().Be(2);
    }

    [Fact]
    public void ScaleShortcut_ScalesAllFourAxes()
    {
        var aim = Make.Action("aim", ActionValueKind.Axis4D);
        var context = EnhancedInputMappingContext.Create("C");
        context.Add(aim, InputSource.ForVirtual("v")).Scale(2f);
        using var rig = new Rig().Add(context);
        rig.Player.SetVirtualControl("v", new Vector4(1f, 1f, 1f, 1f));
        rig.Tick();
        rig.Player.GetValue(aim).Raw.Should().Be(new Vector4(2f, 2f, 2f, 2f));
    }

    // ------------------------------------------------------------------
    //  AUD-21: a fluent edit on an active context plays from the next tick
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AHoldAddedToAnActiveBinding_AppliesWithoutRefreshing(bool addedByContext)
    {
        var jump = Make.Action("jump");
        ActionBinding binding;
        EnhancedInputMappingContext context;
        if (addedByContext)
        {
            context = EnhancedInputMappingContext.Create("C");
            binding = context.Add(jump, "key:space");
        }
        else
        {
            binding = Make.Bind(jump, Key.Space);
            context = Make.Context("C", binding);   // put in the array directly: known once compiled
        }
        using var rig = new Rig().Add(context);
        using var second = new Rig().Add(context);
        rig.Tick();
        second.Tick();

        binding.Hold(2f);
        rig.Press(Key.Space).Tick();
        second.Press(Key.Space).Tick();
        rig.Player.IsTriggered(jump).Should().BeFalse("the hold applies at once");
        second.Player.IsTriggered(jump).Should().BeFalse("to every player using the context");
        rig.TickFor(2.1);
        rig.Player.IsTriggered(jump).Should().BeTrue();
    }

    // ------------------------------------------------------------------
    //  AUD-22: reading a source never changes the profile
    // ------------------------------------------------------------------

    [Fact]
    public void AFormerRebindId_IsReadAsItIs_AndMovedWhenTheContextIsActivated()
    {
        var jump = Make.Action("jump");
        var binding = Make.Bind(jump, Key.Space).Rebindable("jump_v2");
        binding.RebindFormerIds = new[] { "jump" };
        var context = Make.Context("C", binding);
        var profile = new InputProfile();
        profile.SetOverride("jump", InputSource.ForKey(Key.J));
        using var rig = new Rig();
        rig.Player.Profile = profile;
        int changed = 0;
        profile.Changed += () => changed++;

        InputSourcePath.Format(rig.Player.GetEffectiveSource(binding)).Should().Be(InputSourcePath.Format(InputSource.ForKey(Key.J)));
        rig.Player.GetRebindSlots().Should().BeEmpty("the context is not known yet");
        profile.HasOverride("jump").Should().BeTrue("a read moves nothing");
        profile.HasOverride("jump_v2").Should().BeFalse();
        changed.Should().Be(0);

        rig.Add(context);
        profile.HasOverride("jump_v2").Should().BeTrue("the profile and the context met");
        profile.HasOverride("jump").Should().BeFalse();
        changed.Should().Be(1, "one change, announced");
        rig.Press(Key.J).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue();
    }

    // ------------------------------------------------------------------
    //  AUD-23: GDScript readers
    // ------------------------------------------------------------------

    // The host's GDScript forms (api-proposal.md §5): what a host does, and nothing that reads a default user or takes
    // a player index.
    [Fact]
    public void TheHostsScriptForms_TakeNoPlayer()
    {
        var names = typeof(EnhancedInput).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
            .Where(m => GodotEnhancedInput.Tests.Api.GdscriptValidationTests.IsScriptForm(m) && !m.IsSpecialName && char.IsLower(m.Name[0]) && m.Name.All(c => char.IsLower(c) || char.IsDigit(c) || c == '_'))
            .Select(m => m.Name).ToHashSet();
        names.Should().BeEquivalentTo(new[]
        {
            "create_user", "get_users", "get_device_users", "transfer_device", "window_route", "device_route", "manual_route",
            "get_devices", "get_device", "find_action", "feed_event", "tick",
            "get_reconnect_candidates", "is_joypad_reconnect_pending", "is_joypad_reconnect_correctable", "resolve_joypad_reconnect",
            "get_user", "get_joypad_device", "get_custom_device", "get_stuck_input_released", "describe_state",
            "publish_frames", "reset_all_input", "verify_connected_devices", "notify_joypad_connection", "set_device_control", "set_device_pose",
            "is_input_map_mirroring", "set_input_map_mirroring", "get_mirrored_strength",
        });
    }

    // ------------------------------------------------------------------
    //  AUD-24: input shapes, and typed generated readers
    // ------------------------------------------------------------------

    [Fact]
    public void AnInputSaysHowManyAxesItGives_OrThatOnlyItsSamplesTell()
    {
        InputSource.ForKey(Key.Space).Axes.Should().Be(1);
        InputSource.ForJoyStick(JoyStickSide.Left).Axes.Should().Be(2);
        InputSource.ForTouch(TouchChannel.Position).Axes.Should().Be(2);
        InputSource.ForTouch(TouchChannel.Pressed).Axes.Should().Be(1);
        InputSource.ForPen(PenChannel.Pressure).Axes.Should().Be(1);
        InputSource.ForPen(PenChannel.Tilt).Axes.Should().Be(2);
        InputSource.ForInputMapAction("ui_accept").Axes.Should().Be(1);
        InputSource.ForVirtual("v").Axes.Should().BeNull("a virtual control can be set to any vector");
        BindingValidator.Dimensions(InputSource.ForVirtual("v")).Should().Be(4, "the validator's old answer for an input it cannot check");

        PressNode.Of(InputSource.ForVirtual("v")).StepKindFromSamples.Should().BeTrue();
        PressNode.Of(InputSource.ForKey(Key.A)).StepKindFromSamples.Should().BeFalse();

        var look = Make.Action("look", ActionValueKind.Axis2D);
        var issues = BindingValidator.Validate(new[]
        {
            Make.Context("C", Make.Bind(look, InputSource.ForPen(PenChannel.Pressure)), Make.Bind(look, InputSource.ForVirtual("v"))),
        });
        issues.Count(i => i.Rule == IssueRules.FewerAxes).Should().Be(1, "pen pressure is one axis; the virtual control is not checked");
    }

    [Fact]
    public void AGeneratedClass_HasAReaderOfTheActionsOwnType()
    {
        var move = EnhancedInputAction.Create("move", ActionValueKind.Axis2D);
        var jump = EnhancedInputAction.Button("jump");
        var readMove = EnhancedInputAction.Button("read move");
        var gameplay = EnhancedInputMappingContext.Create("gameplay");
        gameplay.Add(move, "wasd");
        gameplay.Add(jump, "key:space");
        var config = new EnhancedInputConfig();
        config.Actions.Add(move);
        config.Actions.Add(jump);
        config.Actions.Add(readMove);
        config.Contexts.Add(gameplay);

        var code = InputCodeGenerator.Generate(config, configPath: "res://game.tres");
        code.Should().Contain("public EnhancedInputAction Move { get; }");
        code.Should().Contain("public EnhancedInputAction ReadMove { get; }", "an action's property keeps its name");
        code.Should().Contain("public Vector2 ReadMove2(InputUser user)", "the reader steps aside");
        code.Should().Contain("public bool ReadJump(InputUser user)");
        code.Should().Contain("Required(user).Read<Vector2>(Move)");
        code.Should().NotContain("InputPlayer", "generated code reads through users");
    }

    [Fact]
    public void AFluentEditOfABindingSharedByTwoContexts_ReachesBoth()
    {
        var jump = Make.Action("jump");
        var binding = Make.Bind(jump, Key.Space);
        using var first = new Rig().Add(Make.Context("A", binding));
        using var second = new Rig().Add(Make.Context("B", binding));
        first.Tick();
        second.Tick();

        binding.Hold(2f);
        first.Press(Key.Space).Tick();
        second.Press(Key.Space).Tick();
        first.Player.IsTriggered(jump).Should().BeFalse();
        second.Player.IsTriggered(jump).Should().BeFalse("the other context sharing the binding is told too");
    }
}
