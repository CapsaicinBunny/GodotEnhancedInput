using FluentAssertions;
using Godot;
using GodotEnhancedInput.Samples.CouchCoop;

namespace GodotEnhancedInput.Tests.Samples;

/// <summary>The local multiplayer sample (samples/couch_coop): join, per-player menus, play, unplug and replug.</summary>
[Collection("Godot")]
public sealed class CouchCoopSampleTests(EngineFixture fixture) : IDisposable
{
    private const string Scene = "res://samples/couch_coop/couch_coop.tscn";
    private const int PadA = 4, PadB = 5;   // indices no other test uses

    // Headless Godot has no joypads, and its joy_connection_changed does nothing there: tell the host instead.
    private static void Connect(int pad, bool connected)
        => EnhancedInput.Instance.NotifyJoypadConnection(pad, connected, $"0300000000000000000000000000000{pad}", "", $"Test Pad {pad}");

    private static SampleRig Start(EngineFixture fixture)
    {
        Connect(PadA, true);
        Connect(PadB, true);
        return new SampleRig(fixture, Scene).Frame(2);
    }

    public void Dispose()
    {
        Connect(PadA, false);
        Connect(PadB, false);
    }

    private static void Push(SampleRig rig, JoyButton button, int pad) => rig.Button(button, true, pad).Frame().Button(button, false, pad).Frame();

    [Fact]
    public void PressingAButtonOnTwoPads_SeatsTwoPlayers()
    {
        using var rig = Start(fixture);
        var game = rig.Get<CouchCoop>();
        Push(rig, JoyButton.A, PadA);
        game.Seats.Should().HaveCount(1);
        Push(rig, JoyButton.A, PadB);
        game.Seats.Should().HaveCount(2);
        game.Seats[0].Device.Index.Should().Be(PadA);
        game.Seats[1].Device.Index.Should().Be(PadB);
        game.Seats.Should().OnlyContain(s => s.Color == null, "the joining press is consumed, it does not also press a button");
    }

    [Fact]
    public void EachSeatMenu_FollowsOnlyItsOwnPad()
    {
        using var rig = Start(fixture);
        var game = rig.Get<CouchCoop>();
        Push(rig, JoyButton.A, PadA);
        Push(rig, JoyButton.A, PadB);
        var (p1, p2) = (game.Seats[0], game.Seats[1]);

        // P1: down, down, select (Blue). P2: select (Red).
        Push(rig, JoyButton.DpadDown, PadA);   // first press focuses the first control
        Push(rig, JoyButton.DpadDown, PadA);
        Push(rig, JoyButton.DpadDown, PadA);
        Push(rig, JoyButton.A, PadA);
        Push(rig, JoyButton.DpadDown, PadB);
        Push(rig, JoyButton.A, PadB);

        p1.Color.Should().Be("Blue");
        p2.Color.Should().Be("Red");
        p1.Menu.Focused.Should().Be(p1.ColorButtons[2]);
        p2.Menu.Focused.Should().Be(p2.ColorButtons[0]);
    }

    [Fact]
    public void WhenEveryoneIsReady_TheMatchStarts_AndEachPadMovesItsOwnCharacter()
    {
        using var rig = Start(fixture);
        var game = rig.Get<CouchCoop>();
        Push(rig, JoyButton.A, PadA);
        Push(rig, JoyButton.A, PadB);
        foreach (int pad in new[] { PadA, PadB })
        {
            Push(rig, JoyButton.DpadDown, pad);   // Red
            Push(rig, JoyButton.A, pad);
            for (int i = 0; i < 3; i++) Push(rig, JoyButton.DpadDown, pad);   // to Ready
            Push(rig, JoyButton.A, pad);
        }
        game.Seats.Should().OnlyContain(s => s.Ready);
        game.MatchStarted.Should().BeTrue();

        rig.Axis(JoyAxis.LeftX, 1f, PadB).For(0.5);
        game.Seats[0].CharacterPosition.Should().Be(Vector2.Zero);
        game.Seats[1].CharacterPosition.X.Should().BeGreaterThan(100);
        rig.Axis(JoyAxis.LeftX, 0f, PadB).Frame();

        Push(rig, JoyButton.X, PadA);
        game.Seats[0].Attacks.Should().Be(1);
        game.Seats[1].Attacks.Should().Be(0);
    }

    [Fact]
    public void Cancel_LeavesTheSeat_AndThePadCanJoinAgain()
    {
        using var rig = Start(fixture);
        var game = rig.Get<CouchCoop>();
        Push(rig, JoyButton.A, PadA);
        var user = game.Seats[0].User;
        Push(rig, JoyButton.B, PadA);
        game.Seats.Should().BeEmpty();
        user.IsOpen.Should().BeFalse();
        Push(rig, JoyButton.A, PadA);
        game.Seats.Should().HaveCount(1);
    }

    [Fact]
    public void UnpluggingAPad_MarksTheSeat_AndReplugging_GivesItBack()
    {
        using var rig = Start(fixture);
        var game = rig.Get<CouchCoop>();
        Push(rig, JoyButton.A, PadA);
        var seat = game.Seats[0];
        Connect(PadA, false);
        rig.Frame(2);
        seat.Disconnected.Should().BeTrue();
        Connect(PadA, true);
        rig.Frame(2);
        seat.Disconnected.Should().BeFalse();
        game.Seats.Should().HaveCount(1, "the returning pad goes back to its player instead of joining again");
    }
}
