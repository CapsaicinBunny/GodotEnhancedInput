using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>
/// docs/godot-integration.md (no requirement id in design.md): importing Godot's input actions — which code each key
/// event keeps, held modifiers in their order, Command-or-Control, devices and axis directions, the action's deadzone on
/// axis mappings only (limited below 1), events with no equivalent reported as skipped, settings that are not actions,
/// built-in actions — and the output bridge's contributions (strongest wins, nothing at zero, a player's replaced at once,
/// forgetting a player, turning the bridge off).
/// </summary>
[Collection("Godot")]
public class InputMapImportCoverageTests
{
    private static string Path(InputEvent e) => InputSourcePath.Format(InputMapImporter.ToSource(e));

    [Fact]
    public void AKeyEvent_KeepsThePhysicalCode_ThenTheKeyCode_ThenTheLabel()
    {
        Path(new InputEventKey { PhysicalKeycode = Key.W, Keycode = Key.Z, KeyLabel = Key.Y }).Should().Be("key:w");
        Path(new InputEventKey { Keycode = Key.Z, KeyLabel = Key.Y }).Should().Be("keycode:z");
        Path(new InputEventKey { KeyLabel = Key.Y }).Should().Be("keylabel:y");
        InputMapImporter.ToSource(new InputEventKey()).Should().BeNull("a key event with no code names no key");
        Path(new InputEventKey { PhysicalKeycode = Key.Shift, Location = KeyLocation.Right }).Should().Be("key:right_shift", "a side is kept");
    }

    [Fact]
    public void Modifiers_AreHeldKeys_InCtrlShiftAltMetaOrder_MatchedLikeTheMainKey()
    {
        var source = InputMapImporter.ToSource(new InputEventKey { PhysicalKeycode = Key.S, CtrlPressed = true, ShiftPressed = true, AltPressed = true, MetaPressed = true }, out var note);
        InputSourcePath.Format(source).Should().Be("key:ctrl + key:shift + key:alt + key:meta + key:s");
        note.Should().Contain("held keys");

        Path(new InputEventKey { KeyLabel = Key.S, AltPressed = true }).Should().Be("keylabel:alt + keylabel:s", "modifiers are matched the way the key is");

        InputMapImporter.ToSource(new InputEventKey { PhysicalKeycode = Key.S }, out var none);
        none.Should().BeNull("a plain key converts exactly");
    }

    [Fact]
    public void CommandOrControl_BecomesThePlatformsKey_WithANote()
    {
        var platform = OS.GetName() == "macOS" ? "meta" : "ctrl";
        var source = InputMapImporter.ToSource(new InputEventKey { PhysicalKeycode = Key.C, CommandOrControlAutoremap = true }, out var note);
        InputSourcePath.Format(source).Should().Be($"key:{platform} + key:c");
        note.Should().StartWith("Command-or-Control became");

        // An event that held Meta when Command-or-Control was turned on. Godot refuses to set Meta once the autoremap is on
        // (an engine error, and Meta stays as it was), so Meta goes first; turning the autoremap on then holds the
        // platform's key itself: Meta on macOS (the importer must not add it twice), Ctrl elsewhere (clearing Meta).
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        var held = new InputEventKey { PhysicalKeycode = Key.C, MetaPressed = true };
        held.MetaPressed.Should().BeTrue("the event holds Meta before the autoremap");
        held.CommandOrControlAutoremap = true;
        OS.RemoveLogger(log);
        log.Entries.Where(e => e.OnMainThread).Should().BeEmpty("the event is built the way Godot allows");
        held.MetaPressed.Should().Be(platform == "meta", "Godot holds the platform's key for Command-or-Control");
        held.CtrlPressed.Should().Be(platform == "ctrl");
        var withMeta = InputMapImporter.ToSource(held);
        InputSourcePath.Format(withMeta).Should().Be($"key:{platform} + key:c", "Meta is never held twice, nor Ctrl added beside it");
    }

    [Fact]
    public void PadEvents_KeepTheirDevice_AndTheDirectionPushed()
    {
        Path(new InputEventJoypadButton { ButtonIndex = JoyButton.Back, Device = 2 }).Should().Be("pad[2]:back");
        Path(new InputEventJoypadButton { ButtonIndex = JoyButton.Back, Device = -1 }).Should().Be("pad:back", "every device is any pad");
        Path(new InputEventJoypadMotion { Axis = JoyAxis.LeftY, AxisValue = 0.4f, Device = -1 }).Should().Be("pad:left_y+");
        Path(new InputEventJoypadMotion { Axis = JoyAxis.LeftY, AxisValue = -0.01f, Device = 0 }).Should().Be("pad[0]:left_y-");
        Path(new InputEventMouseButton { ButtonIndex = MouseButton.Middle, CtrlPressed = true }).Should().Be("key:ctrl + mouse:middle");
    }

    [Fact]
    public void EventsWithNoEquivalent_ConvertToNothing()
    {
        InputMapImporter.ToSource(null).Should().BeNull();
        InputMapImporter.ToSource(new InputEventAction { Action = "jump" }).Should().BeNull();
        InputMapImporter.ToSource(new InputEventMouseMotion()).Should().BeNull();
        InputMapImporter.ToSource(new InputEventScreenDrag()).Should().BeNull();
        InputMapImporter.ToSource(new InputEventMidi(), out var note).Should().BeNull();
        note.Should().BeNull();
    }

    [Fact]
    public void Import_PutsTheDeadzoneOnAxisMappingsOnly_LimitedBelowOne_AndReportsWhatItSkipsAndApproximates()
    {
        const string loose = "gei_cov_import_loose", tight = "gei_cov_import_tight";
        InputMap.AddAction(loose, 0f);
        InputMap.AddAction(tight, 1f);
        try
        {
            InputMap.ActionAddEvent(loose, new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = 1f, Device = -1 });
            InputMap.ActionAddEvent(tight, new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = -1f, Device = -1 });
            InputMap.ActionAddEvent(tight, new InputEventJoypadButton { ButtonIndex = JoyButton.A, Device = -1 });
            InputMap.ActionAddEvent(tight, new InputEventKey { PhysicalKeycode = Key.E, ShiftPressed = true });
            InputMap.ActionAddEvent(tight, new InputEventMidi());

            var imported = InputMapImporter.FromInputMap(contextName: "imported");
            imported.Context.Name.Should().Be("imported");
            imported.Context.Description.Should().NotBeEmpty();
            var looseAction = imported.Actions.Single(a => a.Name == loose);
            var tightAction = imported.Actions.Single(a => a.Name == tight);
            looseAction.ValueKind.Should().Be(ActionValueKind.Digital);

            var looseBindings = imported.Context.Bindings.Where(b => b.Action == looseAction).ToList();
            looseBindings.Should().ContainSingle().Which.Modifiers.Should().BeEmpty("no deadzone, no deadzone modifier");

            var tightBindings = imported.Context.Bindings.Where(b => b.Action == tightAction).ToList();
            tightBindings.Select(b => InputSourcePath.Format(b.Source)).Should().Equal("pad:left_x-", "pad:a", "key:shift + key:e");
            var deadzone = tightBindings[0].Modifiers.Should().ContainSingle().Which.Should().BeOfType<DeadzoneModifier>().Subject;
            (deadzone.Lower, deadzone.Upper, deadzone.Shape).Should().Be((0.99f, 1f, DeadzoneShape.Axial), "a deadzone of 1 would never let anything through");
            tightBindings[1].Modifiers.Should().BeEmpty("buttons keep no deadzone");
            tightBindings[2].Modifiers.Should().BeEmpty();

            imported.Skipped.Should().ContainSingle(s => s.StartsWith(tight + ": "));
            imported.Approximated.Should().ContainSingle(s => s.StartsWith(tight + ": ") && s.Contains("held keys"));
        }
        finally
        {
            InputMap.EraseAction(loose);
            InputMap.EraseAction(tight);
        }
    }

    [Fact]
    public void ImportFromProjectSettings_ReadsDeadzonesAndEvents_AndLeavesOutWhatIsNotAnAction()
    {
        string withDeadzone = "input/gei_cov_ps_axis", noDeadzone = "input/gei_cov_ps_plain", empty = "input/gei_cov_ps_empty", notAnAction = "input/gei_cov_ps_number";
        ProjectSettings.SetSetting(withDeadzone, new Godot.Collections.Dictionary
        {
            ["deadzone"] = 0.25f,
            ["events"] = new Godot.Collections.Array { new InputEventJoypadMotion { Axis = JoyAxis.TriggerLeft, AxisValue = 1f, Device = -1 }, "not an event" },
        });
        ProjectSettings.SetSetting(noDeadzone, new Godot.Collections.Dictionary
        {
            ["events"] = new Godot.Collections.Array { new InputEventJoypadMotion { Axis = JoyAxis.RightY, AxisValue = 1f, Device = -1 } },
        });
        ProjectSettings.SetSetting(empty, new Godot.Collections.Dictionary { ["deadzone"] = 0.5f });
        ProjectSettings.SetSetting(notAnAction, 5);
        try
        {
            var imported = InputMapImporter.FromProjectSettings();
            var names = imported.Actions.Select(a => a.Name).ToList();
            names.Should().Contain(new[] { "gei_cov_ps_axis", "gei_cov_ps_plain", "gei_cov_ps_empty" });
            names.Should().NotContain("gei_cov_ps_number", "a setting that is not a dictionary is not an action");
            names.Should().NotContain(n => n.StartsWith("ui_") && InputMapImporter.IsBuiltIn(n), "Godot's own actions are left out by default");

            DeadzoneModifier DeadzoneOf(string name)
                => imported.Context.Bindings.Single(b => b.Action.Name == name).Modifiers.OfType<DeadzoneModifier>().Single();
            DeadzoneOf("gei_cov_ps_axis").Lower.Should().BeApproximately(0.25f, 1e-6f);
            DeadzoneOf("gei_cov_ps_plain").Lower.Should().Be(0.5f, "Godot's default deadzone");
            imported.Context.Bindings.Where(b => b.Action.Name == "gei_cov_ps_empty").Should().BeEmpty("an action without events has no mappings");

            InputMapImporter.FromProjectSettings(includeBuiltIn: true).Actions.Should().Contain(a => a.Name == "ui_accept");
        }
        finally
        {
            foreach (var name in new[] { withDeadzone, noDeadzone, empty, notAnAction }) ProjectSettings.Clear(name);
        }
    }

    [Fact]
    public void IsBuiltIn_IsGodotsOwnUiAndEditorActions()
    {
        InputMapImporter.IsBuiltIn("ui_cancel").Should().BeTrue();
        InputMapImporter.IsBuiltIn("spatial_editor/freelook_left").Should().BeTrue();
        InputMapImporter.IsBuiltIn("jump").Should().BeFalse();
        InputMapImporter.IsBuiltIn("my_ui_thing").Should().BeFalse();
    }

    // ------------------------------------------------------------------
    //  Output bridge contributions
    // ------------------------------------------------------------------

    private static List<(EnhancedInputAction, string, float)> Contributions(params (EnhancedInputAction, string, float)[] items) => items.ToList();

    [Fact]
    public void Bridge_TakesTheStrongestContribution_IgnoresNothingAndZero_AndReplacesAPlayersAtOnce()
    {
        const string target = "gei_cov_bridge";
        var a = Make.Action("a");
        var b = Make.Action("b");
        using var one = new Rig();
        using var two = new Rig();
        try
        {
            InputMapBridge.GetMirroredStrength(null).Should().Be(0f);
            InputMapBridge.SetContributions(one.Player, Contributions((a, target, 0.4f), (b, target, 0.7f), (a, "", 1f), (b, null, 1f)));
            InputMapBridge.GetMirroredStrength(target).Should().BeApproximately(0.7f, 1e-6f, "the strongest of the player's actions");
            InputMap.HasAction(target).Should().BeTrue("a missing Godot action is made");
            Input.GetActionStrength(target).Should().BeApproximately(0.7f, 1e-6f);

            InputMapBridge.SetContributions(two.Player, Contributions((a, target, 0.9f)));
            InputMapBridge.GetMirroredStrength(target).Should().BeApproximately(0.9f, 1e-6f, "the strongest of all players");

            InputMapBridge.SetContributions(two.Player, Contributions((a, target, 0f), (b, target, -1f)));
            InputMapBridge.GetMirroredStrength(target).Should().BeApproximately(0.7f, 1e-6f, "zero and negative strengths contribute nothing, and replace what the player gave");

            InputMapBridge.SetContributions(one.Player, Contributions((a, target, 0.2f)));
            InputMapBridge.GetMirroredStrength(target).Should().BeApproximately(0.2f, 1e-6f, "a player's contributions are replaced all at once");

            InputMapBridge.Forget(one.Player);
            InputMapBridge.GetMirroredStrength(target).Should().Be(0f, "a forgotten player releases what it pressed");
            Input.IsActionPressed(target).Should().BeFalse();
        }
        finally
        {
            InputMapBridge.ReleaseAll();
            if (InputMap.HasAction(target)) InputMap.EraseAction(target);
        }
    }

    [Fact]
    public void Bridge_TurnedOff_ReleasesEverything()
    {
        const string target = "gei_cov_bridge_off";
        var a = Make.Action("a");
        using var rig = new Rig();
        try
        {
            InputMapBridge.SetContributions(rig.Player, Contributions((a, target, 1f)));
            Input.IsActionPressed(target).Should().BeTrue();
            InputMapBridge.Enabled = false;
            InputMapBridge.Enabled.Should().BeFalse();
            InputMapBridge.GetMirroredStrength(target).Should().Be(0f);
            Input.IsActionPressed(target).Should().BeFalse();
            InputMapBridge.Enabled = false;   // again: nothing changes
            InputMapBridge.Enabled = true;
            InputMapBridge.GetMirroredStrength(target).Should().Be(0f, "turning it on again presses nothing until a player contributes");
        }
        finally
        {
            InputMapBridge.Enabled = true;
            InputMapBridge.ReleaseAll();
            if (InputMap.HasAction(target)) InputMap.EraseAction(target);
        }
    }
}
