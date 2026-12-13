using FluentAssertions;
using Godot;
using GodotEnhancedInput.Demo.Platformer;

namespace GodotEnhancedInput.Tests.Samples;

/// <summary>
/// The platformer samples, played through real frames and Godot's input path: samples/platformer_cs (C#) and
/// samples/platformer_gd (the same game in GDScript only). Every scenario runs against both, so the two languages'
/// APIs are held to the same behaviour.
/// </summary>
[Collection("Godot")]
public sealed class PlatformerSampleTests(EngineFixture fixture)
{
    public const string CSharp = "res://samples/platformer_cs/platformer.tscn";
    public const string GDScript = "res://samples/platformer_gd/platformer.tscn";

    /// <summary>What a test reads of either game.</summary>
    private sealed class Game(Node root)
    {
        private Platformer Cs => root as Platformer;
        private Node Hero => Cs != null ? Cs.Hero : root.GetNode("Hero");
        private Variant Gd(string name) => root.Get(name);
        private Variant GdHero(string name) => Hero.Get(name);

        public bool Paused => Cs?.Paused ?? Gd("paused").AsBool();
        public int Inspections => Cs?.Inspections ?? Gd("inspections").AsInt32();
        public int PickUps => Cs?.PickUps ?? Gd("pick_ups").AsInt32();
        public int ChargeShots => Cs?.ChargeShots ?? Gd("charge_shots").AsInt32();
        public float ChargeFraction => Cs?.ChargeFraction ?? Gd("charge_fraction").AsSingle();
        public string HudText => Cs != null ? Cs.Hud.Text : root.GetNode<Label>("Hud").Text;
        public Vector2 Position => ((Node2D)Hero).Position;
        public Vector2 Velocity => Cs != null ? Cs.Hero.Velocity : GdHero("velocity").AsVector2();
        public bool OnFloor => Cs?.Hero.OnFloor ?? GdHero("on_floor").AsBool();
        public int Jumps => Cs?.Hero.Jumps ?? GdHero("jumps").AsInt32();
    }

    public static TheoryData<string> Scenes => new() { CSharp, GDScript };

    [Theory, MemberData(nameof(Scenes))]
    public void RunAndSprint_MoveTheHero(string scene)
    {
        using var rig = new SampleRig(fixture, scene);
        var game = new Game(rig.Root);
        rig.Press(Key.D).For(0.5);
        game.Position.X.Should().BeApproximately(Platformer.WalkSpeed * 0.5f, 15f);

        float x = game.Position.X;
        rig.Press(Key.Shift).For(0.5);
        (game.Position.X - x).Should().BeApproximately(Platformer.SprintSpeed * 0.5f, 15f);
        rig.Release(Key.D).Release(Key.Shift).Frame(2);
        game.Velocity.X.Should().Be(0);
    }

    [Theory, MemberData(nameof(Scenes))]
    public void Jump_LeavesTheFloor_AndLands(string scene)
    {
        using var rig = new SampleRig(fixture, scene);
        var game = new Game(rig.Root);
        rig.Press(Key.Space).Frame(2);
        game.Jumps.Should().Be(1);
        game.OnFloor.Should().BeFalse();
        rig.For(1.0);
        game.OnFloor.Should().BeTrue();
        game.Jumps.Should().Be(1, "holding Space does not jump again");
        rig.Release(Key.Space).Frame();
    }

    [Theory, MemberData(nameof(Scenes))]
    public void JumpPressedJustBeforeLanding_IsBuffered(string scene)
    {
        using var rig = new SampleRig(fixture, scene);
        var game = new Game(rig.Root);
        rig.Tap(Key.Space);
        game.Jumps.Should().Be(1);
        // Fall until just above the floor, then press again: it lands within the buffer and jumps again.
        while (game.Velocity.Y <= 0 || game.Position.Y < -15) rig.Frame();
        game.OnFloor.Should().BeFalse();
        rig.Tap(Key.Space).Frame(8);
        game.Jumps.Should().Be(2);
    }

    [Theory, MemberData(nameof(Scenes))]
    public void TapInspects_HoldPicksUp(string scene)
    {
        using var rig = new SampleRig(fixture, scene);
        var game = new Game(rig.Root);
        rig.Tap(Key.E).Frame(30);
        game.Inspections.Should().Be(1);
        game.PickUps.Should().Be(0);

        rig.Press(Key.E).For(0.7).Release(Key.E).Frame(2);
        game.PickUps.Should().Be(1);
        game.Inspections.Should().Be(1);
    }

    [Theory, MemberData(nameof(Scenes))]
    public void Charge_ProgressFills_ThenFiresOnce(string scene)
    {
        using var rig = new SampleRig(fixture, scene);
        var game = new Game(rig.Root);
        rig.Press(Key.J).For(0.25);
        game.ChargeFraction.Should().BeInRange(0.3f, 0.7f);
        game.ChargeShots.Should().Be(0);
        rig.For(0.5);
        game.ChargeShots.Should().Be(1);
        rig.Release(Key.J).Frame(2);
        game.ChargeFraction.Should().Be(0);
    }

    [Theory, MemberData(nameof(Scenes))]
    public void PauseMenu_BlocksGameplay_AndTheSameKeyResumes(string scene)
    {
        using var rig = new SampleRig(fixture, scene);
        var game = new Game(rig.Root);
        rig.Press(Key.Escape).Frame(3);
        game.Paused.Should().BeTrue("Esc opened the menu, and the held press did not close it again");
        rig.Release(Key.Escape).Frame();

        rig.Press(Key.D).For(0.3);
        game.Position.X.Should().Be(0, "the menu blocks gameplay");

        rig.Tap(Key.Escape);
        game.Paused.Should().BeFalse();
        rig.For(0.3);
        game.Position.X.Should().BeGreaterThan(0, "D was held through the menu and moves the hero once it closes");
    }

    [Theory, MemberData(nameof(Scenes))]
    public void APad_PickedUpMidGame_JumpsAndRuns(string scene)
    {
        const int pad = 7;
        EnhancedInput.Instance.NotifyJoypadConnection(pad, true, "03000000000000000000000000000007", "", "Test Pad 7");
        try
        {
            using var rig = new SampleRig(fixture, scene);
            var game = new Game(rig.Root);
            rig.Button(JoyButton.A, true, pad).Frame(2);
            game.Jumps.Should().Be(1, "the press that picked the pad up jumps");
            rig.Button(JoyButton.A, false, pad).Axis(JoyAxis.LeftX, 1f, pad).For(0.5);
            game.Position.X.Should().BeGreaterThan(80);
            rig.Axis(JoyAxis.LeftX, 0f, pad).Frame();
            game.HudText.Should().NotContain("Space", "the prompts follow the pad");
        }
        finally
        {
            Input.ParseInputEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = 0, Device = pad });
            EnhancedInput.Instance.NotifyJoypadConnection(pad, false);
        }
    }

    [Theory, MemberData(nameof(Scenes))]
    public void Hud_ShowsKeyboardAndPadPrompts_BeforeEitherIsUsed(string scene)
    {
        using var rig = new SampleRig(fixture, scene);
        var game = new Game(rig.Root);
        // No device has been used yet: the keyboard's prompt, then the pad's (whose names depend on the pad model, so a
        // wildcard), for each action in the HUD's order.
        game.HudText.Should().Match("A/D / * run   Space / * jump   J charge");
    }
}
