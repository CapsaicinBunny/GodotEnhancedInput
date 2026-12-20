using System.Collections.Generic;
using System.Linq;
using Godot;
using GodotEnhancedInput;

namespace GodotEnhancedInput.Demo.CouchCoop;

/// <summary>
/// Local multiplayer: players join by pressing a button on an unclaimed pad, pick a colour in their own seat menu
/// (each menu follows only its player's pad), ready up, and play. A pad that is unplugged pauses its player's seat
/// until it comes back.
/// </summary>
public partial class CouchCoop : Node2D
{
    public static readonly string[] Colors = { "Red", "Green", "Blue" };

    // Shared by every player: actions are resources, each user keeps its own state for them.
    public EnhancedInputAction UiNavigate { get; } = EnhancedInputAction.Create("ui_navigate", ActionValueKind.Axis2D);
    public EnhancedInputAction UiSubmit { get; } = EnhancedInputAction.Create("ui_submit");
    public EnhancedInputAction UiCancel { get; } = EnhancedInputAction.Create("ui_cancel");
    public EnhancedInputAction Move { get; } = EnhancedInputAction.Create("move", ActionValueKind.Axis2D);
    public EnhancedInputAction Attack { get; } = EnhancedInputAction.Create("attack");
    [IgnoreMember]
    public EnhancedInputMappingContext SeatMenu { get; private set; }
    public EnhancedInputMappingContext Gameplay { get; } = EnhancedInputMappingContext.Create("coop_gameplay");

    [IgnoreMember]
    public InputJoinAdapter Joining { get; private set; }
    [IgnoreMember]
    public HBoxContainer SeatRow { get; private set; }
    public List<Seat> Seats { get; } = new();
    [IgnoreMember]
    public bool MatchStarted { get; private set; }

    public override void _Ready()
    {
        SeatMenu = InputUIAdapter.CreateContext(UiNavigate, UiSubmit, UiCancel);
        Gameplay.Add(Move, InputSource.ForJoyStick(JoyStickSide.Left)).Deadzone(0.2f);
        Gameplay.Add(Attack, InputSource.ForJoyButton(JoyButton.X), new PressedTrigger());

        SeatRow = new HBoxContainer { Name = "Seats" };
        AddChild(SeatRow);

        Joining = new InputJoinAdapter { Name = "Joining", MaxUsers = 4 };
        Joining.UserJoined += OnUserJoined;
        AddChild(Joining);
    }

    public override void _ExitTree()
    {
        // The users the join adapter made are the game's: leaving the scene does not close them, and an open user
        // keeps its pad, so the next lobby could not join it again.
        foreach (var seat in Seats) seat.User.Close();
        Seats.Clear();
    }

    [IgnoreMember]
    private void OnUserJoined(InputUser user, InputDeviceInfo device)
    {
        user.Name = $"P{Seats.Count + 1}";
        var seat = new Seat { Name = user.Name, Game = this, User = user, Device = device };
        Seats.Add(seat);
        SeatRow.AddChild(seat);
        user.DeviceLost += _ => seat.Disconnected = true;
        user.DeviceRegained += _ => seat.Disconnected = false;
    }

    public void Leave(Seat seat)
    {
        Seats.Remove(seat);
        seat.User.Close();
        seat.QueueFree();
    }

    public void CheckAllReady()
    {
        if (MatchStarted || Seats.Count == 0 || Seats.Any(s => !s.IsReady)) return;
        MatchStarted = true;
        foreach (var seat in Seats) seat.StartPlaying();
    }
}
