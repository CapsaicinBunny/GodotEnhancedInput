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

    [Fact]
    public void ReadingAgain_ChangesNothing()
    {
        string Run(int reads)
        {
            var jump = Make.Action("jump");
            using var rig = new UserRig().Add(Make.Context("game", Make.Bind(jump, Key.Space, new TapTrigger())));
            var log = new System.Text.StringBuilder();
            for (int tick = 0; tick < 40; tick++)
            {
                if (tick == 3) rig.User.Feed(Rig.KeyEvent(Key.Space, true));
                if (tick == 6) rig.User.Feed(Rig.KeyEvent(Key.Space, false));
                rig.Tick();
                for (int r = 0; r < reads; r++)
                {
                    rig.User.WasTriggered(jump);
                    rig.User.IsTriggered(jump);
                    rig.User.Read(jump);
                    rig.User.CaptureTick();
                }
                log.Append(rig.User.WasTriggered(jump) ? '1' : '0');
            }
            return log.ToString();
        }
        Run(10).Should().Be(Run(1)).And.Contain("1", "the tap fires");
    }

    [Fact]
    public void Reads_AllocateNothing()
    {
        var move = Make.Action("move", ActionValueKind.Axis2D);
        var jump = Make.Action("jump");
        using var rig = new UserRig().Add(Make.Context("game", Make.Bind(move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D)), Make.Bind(jump, Key.Space)));
        rig.User.Feed(Rig.KeyEvent(Key.D, true));
        rig.Tick(3);
        void Reads()
        {
            rig.User.IsTriggered(jump);
            rig.User.WasTriggered(jump);
            rig.User.Read(move);
            rig.User.Read<Vector2>(move);
        }
        for (int i = 0; i < 100; i++) Reads();
        long before = System.GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) Reads();
        (System.GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
    }

    [Fact]
    public void ACommandInjectedForOneTick_IsOnePress()
    {
        var jump = Make.Action("jump");
        using var rig = new UserRig().Add(Make.Context("game", Make.Bind(jump, Key.Space, new PressedTrigger())));
        int triggered = 0;
        for (int tick = 0; tick < 10; tick++)
        {
            var handle = tick == 3 ? rig.User.BeginInjection(jump, true) : null;
            rig.Tick();
            if (rig.User.WasTriggered(jump)) triggered++;
            handle?.Dispose();
        }
        triggered.Should().Be(1);
    }

    [Fact]
    public void TheNote_NamesEveryRollbackTest_AndOnlyTestsThatExist()
    {
        var dir = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "docs", "toc.yml"))) dir = dir.Parent;
        string note = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!.FullName, "docs", "design-notes", "rollback-integration.md"));
        var named = System.Text.RegularExpressions.Regex.Matches(note, @"`RollbackIntegrationTests\.(\w+)`").Select(m => m.Groups[1].Value).ToHashSet();
        var tests = typeof(RollbackIntegrationTests).GetMethods()
            .Where(m => m.IsDefined(typeof(FactAttribute), true) && m.Name != nameof(TheNote_NamesEveryRollbackTest_AndOnlyTestsThatExist))
            .Select(m => m.Name).ToHashSet();
        named.Except(tests).Should().BeEmpty("docs/design-notes/rollback-integration.md names tests that do not exist");
        tests.Except(named).Should().BeEmpty("every rollback test backs a row of docs/design-notes/rollback-integration.md");
    }
}
