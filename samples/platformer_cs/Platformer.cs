using System.Linq;
using Godot;
using GodotEnhancedInput;

namespace GodotEnhancedInput.Samples.Platformer;

/// <summary>
/// A single-player side-scroller written the way a game would: an <see cref="InputUserNode"/> owns the player,
/// the hero reads its frame in <c>_PhysicsProcess</c>, one-off actions are scope subscriptions, and a pause menu
/// is a higher-priority context that blocks gameplay.
/// </summary>
public partial class Platformer : Node2D
{
    public const float WalkSpeed = 200f;
    public const float SprintSpeed = 350f;
    public const float JumpVelocity = -420f;
    public const float Gravity = 1200f;
    public const double CoyoteSeconds = 0.1;
    public const double JumpBufferSeconds = 0.15;

    public PlatformerInput Input { get; private set; }
    public InputUserNode Player { get; private set; }
    public Hero Hero { get; private set; }
    public Label Hud { get; private set; }

    public bool Paused { get; private set; }
    public int Inspections { get; private set; }
    public int PickUps { get; private set; }
    public int ChargeShots { get; private set; }
    /// <summary>0..1 while Charge is held; drawn as a bar.</summary>
    public float ChargeFraction { get; private set; }

    private ContextHandle _pauseMenu;
    private readonly System.Collections.Generic.List<TriggerProgress> _progress = new();

    public override void _EnterTree()
    {
        // The user node must have its configuration before it enters the tree: it creates the user then.
        Input = new PlatformerInput();
        Player = new InputUserNode { Name = "Player", Configuration = Input.Config };
        AddChild(Player);
    }

    public override void _Ready()
    {
        Hero = new Hero { Name = "Hero", Game = this };
        AddChild(Hero);
        Hud = new Label { Name = "Hud", Position = new Vector2(8, 8) };
        AddChild(Hud);

        var user = Player.User;
        var scope = user.CreateScope(this);
        scope.OnTriggered(Input.Inspect, () => Inspections++);
        scope.OnTriggered(Input.PickUp, () => PickUps++);
        scope.OnTriggered(Input.Charge, () => ChargeShots++);
        scope.OnTriggered(Input.Pause, OpenPauseMenu);
        scope.OnTriggered(Input.Resume, ClosePauseMenu);
        user.Prompts.Changed += UpdateHud;
        UpdateHud();

        // A main-window route takes the keyboard and mouse only, and the user node cannot add "any pad" to it:
        // give this one player every pad they pick up.
        user.Host.UnclaimedDeviceUsed += TakePad;
    }

    public override void _ExitTree()
    {
        if (Player.User is { } user) user.Host.UnclaimedDeviceUsed -= TakePad;
    }

    private void TakePad(InputDeviceInfo device, InputEvent @event)
    {
        var user = Player.User;
        if (user == null || !device.IsJoypad) return;
        user.SetRoute(user.Route.WithDevices(device));
        if (@event != null) user.Feed(@event);   // the press that picked the pad up counts
    }

    public override void _Process(double delta)
    {
        // The charge bar follows the hold trigger's progress. The list overload appends, so clear it first.
        _progress.Clear();
        Player.User.GetTriggerProgress(Input.Charge, _progress);
        ChargeFraction = _progress.Count > 0 ? (float)_progress.Max(p => p.Fraction) : 0f;
    }

    private void OpenPauseMenu()
    {
        if (Paused) return;
        Paused = true;
        // Esc opened the menu; ignore it until released so the menu's own Esc binding does not close it at once.
        _pauseMenu = Player.User.PushContext(Input.PauseMenu, options: new ContextOptions { IgnoreHeldSourcesUntilReleased = true });
    }

    private void ClosePauseMenu()
    {
        if (!Paused) return;
        Paused = false;
        _pauseMenu?.Dispose();
        _pauseMenu = null;
    }

    private void UpdateHud()
    {
        var prompts = Player.User.Prompts;
        Hud.Text = $"{prompts.Text(Input.Run)} run   {prompts.Text(Input.Jump)} jump   {prompts.Text(Input.Charge)} charge";
    }
}
