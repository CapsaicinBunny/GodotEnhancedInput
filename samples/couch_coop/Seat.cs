using System.Collections.Generic;
using System.Linq;
using Godot;
using GodotEnhancedInput;

namespace GodotEnhancedInput.Demo.CouchCoop;

/// <summary>One player's corner of the screen: a colour menu, then their character.</summary>
public partial class Seat : VBoxContainer
{
    public CouchCoop Game { get; set; }
    public InputUser User { get; set; }
    public InputDeviceInfo Device { get; set; }
    [IgnoreMember]
    public string Color { get; private set; }
    [IgnoreMember]
    public bool IsReady { get; private set; }
    public bool Disconnected { get; set; }
    [IgnoreMember]
    public int Attacks { get; private set; }
    [IgnoreMember]
    public Vector2 CharacterPosition { get; private set; }
    [IgnoreMember]
    public InputUIAdapter Menu { get; private set; }
    public List<Button> ColorButtons { get; } = new();
    [IgnoreMember]
    public Button ReadyButton { get; private set; }

    public override void _Ready()
    {
        foreach (var name in CouchCoop.Colors)
        {
            var button = new Button { Name = name, Text = name, FocusMode = FocusModeEnum.All };
            button.Pressed += () => Color = name;
            ColorButtons.Add(button);
            AddChild(button);
        }
        ReadyButton = new Button { Name = "Ready", Text = "Ready", ToggleMode = true, FocusMode = FocusModeEnum.All };
        ReadyButton.Toggled += on =>
        {
            IsReady = on && Color != null;
            if (!IsReady) ReadyButton.SetPressedNoSignal(false);
            Game.CheckAllReady();
        };
        AddChild(ReadyButton);

        Menu = new InputUIAdapter
        {
            Name = "Menu",
            Navigate = Game.UiNavigate, Submit = Game.UiSubmit, Cancel = Game.UiCancel,
            Context = Game.SeatMenu,
            User = User,
            // Several menus are on screen at once: Godot's GUI focus is one per window, so leave it alone.
            GrabGuiFocus = false,
        };
        Menu.Canceled += () => Game.Leave(this);
        AddChild(Menu);
    }

    public void StartPlaying()
    {
        Menu.Active = false;
        User.CreateScope(this).PushContext(Game.Gameplay);
        User.CreateScope(this).OnTriggered(Game.Attack, () => Attacks++);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!Game.MatchStarted || !User.IsOpen) return;
        CharacterPosition += User.Physics.Read<Vector2>(Game.Move) * 300f * (float)delta;
    }
}
