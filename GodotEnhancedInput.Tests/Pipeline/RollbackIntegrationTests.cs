using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// The rollback integration pattern (docs/design-notes/rollback-integration.md): input is evaluated once per simulation
/// tick and turned into the game's own commands; a rollback re-simulates from stored commands and never ticks input
/// again. These check what the pattern relies on.
/// </summary>
[Collection("Godot")]
public class RollbackIntegrationTests
{
    private readonly record struct Command(Vector2 Move, bool Jump);

    private sealed class Game
    {
        public readonly EnhancedInputAction Move = Make.Action("move", ActionValueKind.Axis2D);
        public readonly EnhancedInputAction Jump = Make.Action("jump");
        public EnhancedInputMappingContext Context() => Make.Context("game",
            Make.Bind(Move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D)),
            Make.Bind(Jump, Key.Space, new PressedTrigger()));
        public Command Read(InputPlayer player) => new(player.GetValue(Move).AsVector2(), player.WasTriggered(Jump));
    }

    private static void Script(Rig rig, int tick)
    {
        switch (tick)
        {
            case 2: rig.Press(Key.D); break;
            case 5: rig.Press(Key.Space).Release(Key.Space); break;   // a tap inside one tick
            case 6: rig.Press(Key.W); break;
            case 9: rig.Release(Key.D); break;
            case 11: rig.Press(Key.Space); break;
            case 14: rig.Release(Key.Space).Release(Key.W); break;
        }
    }

    [Fact]
    public void CommandsReadOncePerTick_HoldEveryPressOnce()
    {
        var game = new Game();
        using var rig = new Rig().Add(game.Context());
        var commands = new List<Command>();
        for (int tick = 0; tick < 18; tick++)
        {
            Script(rig, tick);
            rig.Tick(1, 1.0 / 60.0);   // one input tick per simulation tick, at the simulation's fixed step
            commands.Add(game.Read(rig.Player));
        }
        commands.Count(c => c.Jump).Should().Be(2, "each press is in exactly one tick's command, a tap within a tick too");
        commands[5].Jump.Should().BeTrue();
        commands[11].Jump.Should().BeTrue();
        commands[7].Move.Should().Be(new Vector2(1f, -1f), "the command holds the value as read (right and up)");
    }

    [Fact]
    public void TheSameInput_GivesTheSameCommands_SoPeersCanCheckForDesyncs()
    {
        var game = new Game();
        InputRecording recording;
        var live = new List<Command>();
        using (var rig = new Rig().Add(game.Context()))
        {
            rig.Player.StartRecording();
            for (int tick = 0; tick < 18; tick++)
            {
                Script(rig, tick);
                rig.Tick(1, 1.0 / 60.0);
                live.Add(game.Read(rig.Player));
            }
            recording = InputRecording.FromJson(rig.Player.StopRecording().ToJson());
        }
        using var replay = new Rig().Add(game.Context());
        replay.Player.StartReplay(recording);
        var replayed = new List<Command>();
        for (int tick = 0; tick < 18; tick++)
        {
            replay.Tick(1, 0.5);   // a different live delta: the recorded one is used
            replayed.Add(game.Read(replay.Player));
        }
        replayed.Should().Equal(live);
    }
}
