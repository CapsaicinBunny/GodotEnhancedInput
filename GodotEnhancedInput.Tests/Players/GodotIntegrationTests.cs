using System.Linq;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>InputMap import and output bridge, project settings, scene contexts, loop frames, split-screen and window routing, tool players, GDScript names.</summary>
[Collection("Godot")]
public class GodotIntegrationTests
{
    // ------------------------------------------------------------------
    //  InputMap importer
    // ------------------------------------------------------------------

    [Fact]
    public void Importer_ConvertsEachKindOfEvent()
    {
        var space = InputMapImporter.ToSource(new InputEventKey { PhysicalKeycode = Key.Space });
        space.Kind.Should().Be(SourceKind.Key);
        space.Key.Should().Be(Key.Space);
        space.KeyMatch.Should().Be(KeyMatch.Physical);

        var save = InputMapImporter.ToSource(new InputEventKey { Keycode = Key.S, CtrlPressed = true });
        InputSourcePath.Format(save).Should().Be("keycode:ctrl + keycode:s");

        InputSourcePath.Format(InputMapImporter.ToSource(new InputEventMouseButton { ButtonIndex = MouseButton.Right })).Should().Be("mouse:right");
        InputSourcePath.Format(InputMapImporter.ToSource(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Device = -1 })).Should().Be("pad:a");
        InputSourcePath.Format(InputMapImporter.ToSource(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = -1f, Device = -1 })).Should().Be("pad:left_x-");
        InputMapImporter.ToSource(new InputEventScreenTouch()).Should().BeNull();
    }

    [Fact]
    public void Importer_MakesActionsAndMappings_FromTheRunningInputMap()
    {
        const string name = "gei_test_import";
        InputMap.AddAction(name, 0.3f);
        try
        {
            InputMap.ActionAddEvent(name, new InputEventKey { PhysicalKeycode = Key.Q });
            InputMap.ActionAddEvent(name, new InputEventJoypadMotion { Axis = JoyAxis.TriggerRight, AxisValue = 1f, Device = -1 });
            var imported = InputMapImporter.FromInputMap();
            imported.Actions.Select(a => a.Name).Should().Contain(name).And.NotContain(a => a.StartsWith("ui_"));
            var bindings = imported.Context.Bindings.Where(b => b.Action.Name == name).ToList();
            bindings.Should().HaveCount(2);
            bindings[1].Modifiers.OfType<DeadzoneModifier>().Single().Lower.Should().BeApproximately(0.3f, 1e-4f);

            using var rig = new Rig().Add(imported.Context);
            rig.Press(Key.Q).Tick();
            rig.Player.IsTriggered(imported.Actions.First(a => a.Name == name)).Should().BeTrue();
        }
        finally { InputMap.EraseAction(name); }
    }

    // ------------------------------------------------------------------
    //  InputMap output bridge
    // ------------------------------------------------------------------

    [Fact]
    public void Bridge_PressesTheGodotAction_WhileTriggered()
    {
        var jump = Make.Action("jump");
        jump.MirrorToInputMap = "gei_test_mirror";
        try
        {
            using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
            rig.Press(Key.Space).Tick();
            Input.IsActionPressed("gei_test_mirror").Should().BeTrue();
            InputMapBridge.GetMirroredStrength("gei_test_mirror").Should().Be(1f);
            rig.Release(Key.Space).Tick();
            Input.IsActionPressed("gei_test_mirror").Should().BeFalse();
        }
        finally { InputMapBridge.ReleaseAll(); if (InputMap.HasAction("gei_test_mirror")) InputMap.EraseAction("gei_test_mirror"); }
    }

    [Fact]
    public void Bridge_StrongestPlayerWins_AndNeverFeedsAnActionItsOwnInput()
    {
        var fire = Make.Action("fire");
        fire.MirrorToInputMap = "gei_test_shared";
        var echo = Make.Action("echo");
        echo.MirrorToInputMap = "gei_test_loop";
        try
        {
            using var one = new Rig().Add(Make.Context("C", Make.Bind(fire, Key.F)));
            using var two = new Rig().Add(Make.Context("C", Make.Bind(fire, Key.F), Make.Bind(echo, InputSource.ForInputMapAction("gei_test_loop"))));
            one.Press(Key.F).Tick();
            two.Press(Key.F).Tick();
            one.Release(Key.F).Tick();
            Input.IsActionPressed("gei_test_shared").Should().BeTrue("player two still holds it");
            two.Release(Key.F).Tick();
            Input.IsActionPressed("gei_test_shared").Should().BeFalse();
            InputMapBridge.GetMirroredStrength("gei_test_loop").Should().Be(0f, "an action never mirrors into what it reads");
        }
        finally
        {
            InputMapBridge.ReleaseAll();
            foreach (var n in new[] { "gei_test_shared", "gei_test_loop" }) if (InputMap.HasAction(n)) InputMap.EraseAction(n);
        }
    }

    // ------------------------------------------------------------------
    //  Project settings
    // ------------------------------------------------------------------

    [Fact]
    public void ProjectSettings_AreRegistered_AndApplied()
    {
        var system = new EnhancedInput();
        try
        {
            EnhancedInputSettings.Register();
            ProjectSettings.HasSetting(EnhancedInputSettings.Ticking).Should().BeTrue();
            ProjectSettings.SetSetting(EnhancedInputSettings.Ticking, (int)TickMode.Physics);
            ProjectSettings.SetSetting(EnhancedInputSettings.Config, "res://addons/godot_enhanced_input_demo/demo_input.tres");
            EnhancedInputSettings.ApplyTo(system);
            system.TickMode.Should().Be(TickMode.Physics);
            system.Configuration.Should().NotBeNull();
            system.Configuration.Name.Should().Be("demo");
        }
        finally
        {
            foreach (var name in new[] { EnhancedInputSettings.Config, EnhancedInputSettings.Ticking, EnhancedInputSettings.Gui, EnhancedInputSettings.ResetOnFocusLoss,
                         EnhancedInputSettings.MirrorActions })
                ProjectSettings.Clear(name);
            InputMapBridge.Enabled = true;
            system.Free();
        }
    }


    // ------------------------------------------------------------------
    //  Loop frames
    // ------------------------------------------------------------------

    [Fact]
    public void Frames_APressInAFrameWithoutPhysics_ReachesTheNextPhysicsStep_Once()
    {
        var jump = Make.Action("jump");
        var system = new EnhancedInput();
        try
        {
            var user = system.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("C", Make.Bind(jump, Key.Space)));
            var physics = user.Physics;
            var process = user.Process;

            user.Feed(Rig.KeyEvent(Key.Space, true));
            system._Process(Rig.Dt);                       // frame 1: no physics step
            process.WasPressed(jump).Should().BeTrue();
            physics.WasPressed(jump).Should().BeFalse("no physics step has run yet");

            user.Feed(Rig.KeyEvent(Key.Space, false));
            system._PhysicsProcess(Rig.Dt);                // frame 2: two physics steps
            physics.WasPressed(jump).Should().BeTrue("the press is not lost");
            physics.WasReleased(jump).Should().BeTrue();
            system._PhysicsProcess(Rig.Dt);
            physics.WasPressed(jump).Should().BeFalse("nor seen twice");
            system._Process(Rig.Dt);
            process.WasPressed(jump).Should().BeFalse();
            process.WasReleased(jump).Should().BeTrue();
        }
        finally { system.Free(); }
    }

    // ------------------------------------------------------------------
    //  The host's GDScript forms
    // ------------------------------------------------------------------

    [Fact]
    public void HostGDScriptForms_AreCallableThroughGodot()
    {
        var jump = Make.Action("jump");
        var config = new EnhancedInputConfig();
        config.Actions.Add(jump);
        var system = new EnhancedInput { TickMode = TickMode.Manual, Configuration = config };
        try
        {
            var user = system.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("C", Make.Bind(jump, Key.Space)));
            user.Feed(Rig.KeyEvent(Key.Space, true));
            system.Call("tick", Rig.Dt);
            user.Call("was_pressed", "jump").AsBool().Should().BeTrue("a user finds actions by name through its host");
            system.Call("find_action", "jump").AsGodotObject().Should().BeSameAs(jump);
            system.Call("find_action", jump).AsGodotObject().Should().BeSameAs(jump, "a resource works too");
            system.Call("find_action", "nope").Obj.Should().BeNull();
            system.HasMethod("get_player").Should().BeFalse("reading actions is a user's: the host has no default player");
            system.HasMethod("was_pressed").Should().BeFalse();
        }
        finally { system.Free(); }
    }

    // ------------------------------------------------------------------
    //  Review fixes
    // ------------------------------------------------------------------

    [Fact]
    public void Bridge_ReleasesWhenMirroringStops_OrTheTargetChanges_AndTakesTheStrongestOfOnePlayer()
    {
        var fire = Make.Action("fire");
        var alt = Make.Action("alt_fire");
        fire.MirrorToInputMap = "gei_test_fire";
        alt.MirrorToInputMap = "gei_test_fire";
        try
        {
            using var rig = new Rig().Add(Make.Context("C", Make.Bind(fire, Key.F), Make.Bind(alt, Key.G)));
            rig.Press(Key.F).Tick();
            Input.IsActionPressed("gei_test_fire").Should().BeTrue();
            rig.Tick();
            Input.IsActionPressed("gei_test_fire").Should().BeTrue("the other action of the same player is idle, the strongest wins");

            rig.Player.MirrorsToInputMap = false;
            rig.Tick();
            Input.IsActionPressed("gei_test_fire").Should().BeFalse("turning mirroring off releases it");

            rig.Player.MirrorsToInputMap = true;
            rig.Tick();
            Input.IsActionPressed("gei_test_fire").Should().BeTrue();
            fire.MirrorToInputMap = "gei_test_fire2";
            rig.Tick();
            Input.IsActionPressed("gei_test_fire").Should().BeFalse("the old target is released");
            Input.IsActionPressed("gei_test_fire2").Should().BeTrue();
        }
        finally
        {
            InputMapBridge.ReleaseAll();
            foreach (var n in new[] { "gei_test_fire", "gei_test_fire2" }) if (InputMap.HasAction(n)) InputMap.EraseAction(n);
        }
    }

    [Fact]
    public void Bridge_BlocksIndirectFeedbackCycles()
    {
        var a = Make.Action("a");
        var b = Make.Action("b");
        a.MirrorToInputMap = "gei_test_y";
        b.MirrorToInputMap = "gei_test_x";
        try
        {
            using var rig = new Rig().Add(Make.Context("C",
                Make.Bind(a, InputSource.ForInputMapAction("gei_test_x")),
                Make.Bind(a, Key.A),
                Make.Bind(b, InputSource.ForInputMapAction("gei_test_y"))));
            rig.Press(Key.A).Tick().Tick();
            InputMapBridge.GetMirroredStrength("gei_test_y").Should().Be(0f, "x → a → y → b → x is a cycle");
            InputMapBridge.GetMirroredStrength("gei_test_x").Should().Be(0f);
        }
        finally
        {
            InputMapBridge.ReleaseAll();
            foreach (var n in new[] { "gei_test_x", "gei_test_y" }) if (InputMap.HasAction(n)) InputMap.EraseAction(n);
        }
    }

    [Fact]
    public void Frames_MadeAfterAPress_StillSeeIt()
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        rig.Press(Key.Space).Tick();
        rig.Player.PhysicsFrame.WasPressed(jump).Should().BeTrue("first use comes after the tick");
    }

    [Fact]
    public void Importer_ReportsApproximations_AndOnlySkipsGodotsOwnUiActions()
    {
        var click = InputMapImporter.ToSource(new InputEventMouseButton { ButtonIndex = MouseButton.Left, ShiftPressed = true }, out var note);
        InputSourcePath.Format(click).Should().Be("key:shift + mouse:left");
        note.Should().NotBeNull();

        InputMapImporter.IsBuiltIn("ui_accept").Should().BeTrue();
        ProjectSettings.SetSetting("input/ui_my_own", new Godot.Collections.Dictionary { ["deadzone"] = 0.5f, ["events"] = new Godot.Collections.Array() });
        try { InputMapImporter.IsBuiltIn("ui_my_own").Should().BeFalse("a project's own action is imported"); }
        finally { ProjectSettings.Clear("input/ui_my_own"); }
    }

}
