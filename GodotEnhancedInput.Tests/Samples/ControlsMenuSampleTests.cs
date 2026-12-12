using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Samples;

/// <summary>
/// The GDScript controls screen (samples/controls_menu_gd): capture a key, conflicts swap, undo, back throws the
/// changes away, apply saves them, and the next run of the scene loads them.
/// </summary>
[Collection("Godot")]
public sealed class ControlsMenuSampleTests : IDisposable
{
    private const string Scene = "res://samples/controls_menu_gd/controls_demo.tscn";
    private const string ProfileFile = "user://input/dogfood_controls.json";
    private readonly EngineFixture _fixture;

    public ControlsMenuSampleTests(EngineFixture fixture)
    {
        _fixture = fixture;
        DeleteProfile();
    }

    public void Dispose() => DeleteProfile();

    private static void DeleteProfile()
    {
        if (Godot.FileAccess.FileExists(ProfileFile)) DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(ProfileFile));
    }

    private sealed class Screen(Node root)
    {
        public int Jumps => root.Get("jumps").AsInt32();
        public int Fires => root.Get("fires").AsInt32();
        public int LoadStatus => root.Get("load_status").AsInt32();
        public Node Menu => root.Get("menu").AsGodotObject() as Node;
        public Node Open() => (Node)root.Call("open_menu").AsGodotObject();
        public Button Row(string id) => Menu.FindChild(id, true, false) as Button;
        public void Click(string text) => Menu.GetChildren().OfType<Button>().Single(b => b.Text == text).EmitSignal(BaseButton.SignalName.Pressed);
        public string Status => Menu.GetChildren().OfType<Label>().First().Text;
    }

    [Fact]
    public void FirstRun_HasNoProfile_AndDefaultsWork()
    {
        using var rig = new SampleRig(_fixture, Scene);
        var screen = new Screen(rig.Root);
        screen.LoadStatus.Should().Be((int)ProfileLoadStatus.Missing);
        rig.Tap(Key.Space);
        screen.Jumps.Should().Be(1);
    }

    [Fact]
    public void TheMenu_ListsKeyboardSlots_WithTheirKeys()
    {
        using var rig = new SampleRig(_fixture, Scene);
        var screen = new Screen(rig.Root);
        screen.Open();
        rig.Frame();
        screen.Row("jump_key").Text.Should().Be("Space");
        screen.Row("jump_key_2").Text.Should().Be("—");
        screen.Row("fire_key").Text.Should().Be("F");
        screen.Row("jump_pad").Should().BeNull("only keyboard slots are listed");
    }

    [Fact]
    public void CapturingAKey_Rebinds_AndAConflictSwaps()
    {
        using var rig = new SampleRig(_fixture, Scene);
        var screen = new Screen(rig.Root);
        screen.Open();
        rig.Frame();
        screen.Row("jump_key").EmitSignal(BaseButton.SignalName.Pressed);
        rig.Frame();
        screen.Row("jump_key").Text.Should().StartWith("press a key");
        rig.Tap(Key.F);   // Fire's key: Fire gets Space
        screen.Row("jump_key").Text.Should().Be("F");
        screen.Row("fire_key").Text.Should().Be("Space");
        screen.Status.Should().Be("1 unsaved change(s)");

        rig.Tap(Key.F);
        screen.Jumps.Should().Be(1, "the change applies at once, before Apply");
        screen.Fires.Should().Be(0, "the captured press itself never reached an action");
    }

    [Fact]
    public void Undo_StepsBack_AndBack_ThrowsTheChangesAway()
    {
        using var rig = new SampleRig(_fixture, Scene);
        var screen = new Screen(rig.Root);
        screen.Open();
        rig.Frame();
        screen.Row("crouch_key").EmitSignal(BaseButton.SignalName.Pressed);
        rig.Frame().Tap(Key.X);
        screen.Row("jump_key_2").EmitSignal(BaseButton.SignalName.Pressed);
        rig.Frame().Tap(Key.W);
        screen.Row("jump_key_2").Text.Should().Be("W");
        screen.Click("Undo");
        rig.Frame();
        screen.Row("jump_key_2").Text.Should().Be("—");
        screen.Row("crouch_key").Text.Should().Be("X");

        screen.Click("Back");
        rig.Frame(2);
        screen.Open();
        rig.Frame();
        screen.Row("crouch_key").Text.Should().Be("C", "Back canceled the session");
        Godot.FileAccess.FileExists(ProfileFile).Should().BeFalse();
    }

    [Fact]
    public void Apply_Saves_AndTheNextRunLoadsTheProfile()
    {
        using (var rig = new SampleRig(_fixture, Scene))
        {
            var screen = new Screen(rig.Root);
            screen.Open();
            rig.Frame();
            screen.Row("jump_key_2").EmitSignal(BaseButton.SignalName.Pressed);
            rig.Frame().Tap(Key.W);
            screen.Click("Apply");
            rig.Frame(2);
            Godot.FileAccess.FileExists(ProfileFile).Should().BeTrue();
        }

        using var again = new SampleRig(_fixture, Scene);
        var next = new Screen(again.Root);
        next.LoadStatus.Should().Be((int)ProfileLoadStatus.Loaded);
        again.Tap(Key.W);
        next.Jumps.Should().Be(1, "W is the second jump key now");
        again.Tap(Key.Space);
        next.Jumps.Should().Be(2, "the first key still works");
    }
}
