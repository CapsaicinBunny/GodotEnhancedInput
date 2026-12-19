using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;

namespace GodotEnhancedInput.Demo;

/// <summary>
/// A small top-down playground for Godot Enhanced Input. Everything visible is built here in code;
/// the input itself is data: the two contexts (gameplay.tres, menu.tres) and the actions they bind.
/// The first player is a user of the game window (keyboard, mouse, touch); the panel on the left lists its actions
/// with phase, value and timings, and the log shows events. A joypad joins as another player by pressing a button
/// (an <see cref="InputJoinAdapter"/>); on-screen controls appear on touchscreens (or with F2).
/// </summary>
public partial class Demo : Node2D
{
    /// <summary>On-foot controls. Defaults to the demo's gameplay.tres.</summary>
    [Export] public EnhancedInputMappingContext Gameplay { get; set; }

    /// <summary>Pause menu. Defaults to the demo's menu.tres.</summary>
    [Export] public EnhancedInputMappingContext Menu { get; set; }

    /// <summary>Load the first player's rebinding profile on start and save it after every change.</summary>
    [Export] public bool PersistBindings { get; set; } = true;

    /// <summary>Where the demo keeps its rebinding profile.</summary>
    [Export] public string ProfilePath { get; set; } = "user://godot_enhanced_input_demo/bindings.json";

    private const float Speed = 260f;
    private const float SprintFactor = 1.8f;

    private static readonly Color[] PlayerColors = { new("4ade80"), new("60a5fa"), new("f472b6"), new("facc15") };

    private sealed class Avatar
    {
        public InputUser User;
        public Node2D Root;
        public Polygon2D Body;
        public ColorRect ChargeBar;
        public Color Color;
        public Vector2 Facing = Vector2.Right;
        public Vector2 DashVelocity;
        public System.Action<ActionEventArgs> Handler;
        public ContextHandle GameplayActivation;
    }

    [IgnoreMember]
    private EnhancedInput _system;
    [IgnoreMember]
    private InputJoinAdapter _joining;
    [IgnoreMember]
    private InputUser _player;
    private DemoInput _input;
    [IgnoreMember]
    private ContextHandle _menuActivation;
    [IgnoreMember]
    private RebindCapture _capture;
    private readonly List<Avatar> _avatars = new();
    [IgnoreMember]
    private EnhancedInputAction[] _actions;
    private readonly List<string> _log = new();
    private readonly List<(Node2D Node, Vector2 Velocity, double Life)> _shots = new();

    [IgnoreMember]
    private Label _panel;
    [IgnoreMember]
    private Label _logLabel;
    [IgnoreMember]
    private Label _help;
    [IgnoreMember]
    private PanelContainer _menu;
    [IgnoreMember]
    private GridContainer _slotGrid;
    [IgnoreMember]
    private Control _touchControls;

    /// <inheritdoc/>
    public override void _Ready()
    {
        var defaults = DemoInput.Shared;
        Gameplay ??= defaults.Gameplay.Context;
        Menu ??= defaults.Menu.Context;
        _input = Gameplay == defaults.Gameplay.Context && Menu == defaults.Menu.Context
            ? defaults
            : new DemoInput(new EnhancedInputConfig { Contexts = { Gameplay, Menu } });
        _actions = Gameplay.Bindings.Concat(Menu.Bindings)
            .Select(binding => binding?.Action).Where(action => action != null).Distinct().ToArray();

        // Use the autoload when the plugin is enabled; otherwise run a host of the demo's own.
        _system = EnhancedInput.Instance;
        if (_system == null)
        {
            _system = new EnhancedInput();
            AddChild(_system);
        }

        // The first player: the game window's keyboard, mouse and touch.
        _player = _system.CreateUser(InputRoute.ForWindow(GetWindow()), new InputUserOptions { Name = "Player 1", ProfileId = "demo_player_1" });
        BuildUi();
        AddAvatar(_player);

        // Another joypad pressing a button joins as a new player.
        _joining = new InputJoinAdapter { Host = _system, MaxUsers = 3 };
        _joining.UserJoined += OnUserJoined;
        AddChild(_joining);

        // Rebinding: list gameplay slots in the menu, keep the profile on disk.
        _player.Rebinding.RegisterContext(Gameplay);
        if (PersistBindings) _player.Profiles.Load(ProfilePath);
        _player.Rebinding.BindingsChanged += OnBindingsChanged;
        _player.Rebinding.RebindCaptureCanceled += OnCaptureCanceled;

        // Prompts follow the device the first player last used, and its rebinds.
        _player.Prompts.InputDeviceChanged += OnInputDeviceChanged;
        UpdateHelp();

        // F3 shows the full state of every user of the host.
        AddChild(new InputDebugOverlay { Host = _system });
    }

    [IgnoreMember]
    private void OnInputDeviceChanged(InputDeviceKind kind, int joypad) => UpdateHelp();

    [IgnoreMember]
    private void UpdateHelp()
    {
        if (_help == null) return;
        string P(EnhancedInputAction action) => _player.Prompts.Text(action, separator: " or ") is { Length: > 0 } text ? text : "—";
        _help.Text =
            $"Move: {P(_input.Move)} · Sprint: {P(_input.Sprint)} · Jump: {P(_input.Jump)} · Dash: {P(_input.Dash)} · Spin: Jump, then Dash\n" +
            $"Charge: hold {P(_input.Charge)} · Inspect: tap {P(_input.Inspect)} · Pick up: hold {P(_input.PickUp)} · Fire: {P(_input.Fire)} · " +
            $"Pause & rebind: {P(_input.Pause)} · F2: touch controls · F3: debug overlay";
    }

    /// <inheritdoc/>
    public override void _ExitTree()
    {
        if (_joining != null && IsInstanceValid(_joining)) _joining.UserJoined -= OnUserJoined;
        _menuActivation = null;
        // Every player of the demo closes with it: its holds, subscriptions and outputs go with the user.
        foreach (var avatar in _avatars)
            if (IsInstanceValid(avatar.User) && avatar.User.IsOpen) avatar.User.Close();
        _avatars.Clear();
    }

    // ------------------------------------------------------------------
    //  Players
    // ------------------------------------------------------------------

    [IgnoreMember]
    private void OnUserJoined(InputUser user, InputDeviceInfo device)
    {
        user.Name = $"Player {_avatars.Count + 1}";
        AddLog($"{device.DisplayName} joined as {user.Name}");
        AddAvatar(user);
    }

    [IgnoreMember]
    private void AddAvatar(InputUser player)
    {
        var size = GetViewportRect().Size;
        var avatar = new Avatar
        {
            User = player,
            Color = PlayerColors[_avatars.Count % PlayerColors.Length],
            Root = new Node2D { Position = size / 2f + new Vector2(60f * _avatars.Count, 0f) },
        };
        avatar.Body = new Polygon2D
        {
            Polygon = new[] { new Vector2(22, 0), new Vector2(-14, -14), new Vector2(-8, 0), new Vector2(-14, 14) },
            Color = avatar.Color,
        };
        avatar.ChargeBar = new ColorRect { Color = new Color("f97316"), Position = new Vector2(-30, 26), Size = Vector2.Zero };
        avatar.Root.AddChild(avatar.Body);
        avatar.Root.AddChild(avatar.ChargeBar);
        AddChild(avatar.Root);

        avatar.Handler = e => OnActionEvent(avatar, e);
        player.ActionEvent += avatar.Handler;
        avatar.GameplayActivation = _input.Gameplay.Push(player);
        _avatars.Add(avatar);
    }

    // ------------------------------------------------------------------
    //  Reacting to actions
    // ------------------------------------------------------------------

    private void OnActionEvent(Avatar avatar, ActionEventArgs e)
    {
        if (e.Event != ActionEvents.Ongoing)
            AddLog($"{avatar.User.Name} {e.Action.GetDisplayName()}: {e.Event}"
                   + (e.Event is ActionEvents.Completed or ActionEvents.Canceled ? $" after {e.ElapsedSeconds:0.00}s" : ""));

        if (e.Event != ActionEvents.Triggered) return;
        var action = e.Action;
        if (action == _input.Jump) Bounce(avatar, 1.35f);
        else if (action == _input.Dash) avatar.DashVelocity = avatar.Facing * 900f;
        else if (action == _input.Charge) Bounce(avatar, 1.8f);
        else if (action == _input.Inspect) Flash(avatar, new Color("60a5fa"));
        else if (action == _input.PickUp) Flash(avatar, new Color("facc15"));
        else if (action == _input.Fire) Shoot(avatar);
        else if (action == _input.Spin) Spin(avatar);
        else if (action == _input.ToggleTouch) _touchControls.Visible = !_touchControls.Visible;
        // The pause menu belongs to the first player.
        else if (action == _input.Pause && avatar.User == _player) OpenMenu();
        else if (action == _input.Resume && avatar.User == _player) CloseMenu();
    }

    [IgnoreMember]
    private void OpenMenu()
    {
        // The Escape press that opened the menu is still held: the menu ignores it until released.
        if (_menuActivation?.IsActive == true) return;
        _menuActivation = _player.PushContext(_input.Menu.Context, options: new ContextOptions { IgnoreHeldSourcesUntilReleased = true });
        RefreshMenu();
        _menu.Visible = true;
    }

    [IgnoreMember]
    private void CloseMenu()
    {
        _capture?.Cancel();
        _capture = null;
        _menuActivation?.Release();
        _menuActivation = null;
        _menu.Visible = false;
    }

    // ------------------------------------------------------------------
    //  Rebinding menu
    // ------------------------------------------------------------------

    [IgnoreMember]
    private void OnBindingsChanged()
    {
        if (PersistBindings) _player.Profiles.Save(ProfilePath);
        RefreshMenu();
        UpdateHelp();
    }

    [IgnoreMember]
    private void OnCaptureCanceled(string id, RebindCaptureStatus reason) => RefreshMenu();

    [IgnoreMember]
    private void RefreshMenu()
    {
        if (_slotGrid == null) return;
        foreach (var child in _slotGrid.GetChildren()) { _slotGrid.RemoveChild(child); child.QueueFree(); }

        foreach (var slot in _player.Rebinding.GetSlots())
        {
            _slotGrid.AddChild(new Label { Text = $"{slot.DisplayName}  ({slot.Category})" });
            var id = slot.Id;
            var button = new Button
            {
                Text = _player.Rebinding.CurrentCapture?.Id == id ? "press an input…  (Esc cancels)" : (slot.CurrentSource?.Describe() ?? "—") + (slot.IsOverridden ? "  *" : ""),
                CustomMinimumSize = new Vector2(240, 0),
            };
            button.Pressed += () => StartRebind(id);
            _slotGrid.AddChild(button);
        }
    }

    [IgnoreMember]
    private void StartRebind(string id)
    {
        // Swap: if the new input is already used by another slot, that slot takes this one's old input.
        _capture = _player.Rebinding.BeginCapture(id, new CaptureOptions { ConflictPolicy = RebindConflictPolicy.Swap });
        RefreshMenu();
    }

    // ------------------------------------------------------------------
    //  Frame update
    // ------------------------------------------------------------------

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (_player == null) return;
        var bounds = GetViewportRect().Size;

        foreach (var avatar in _avatars)
        {
            var input = avatar.User;
            if (!input.IsOpen) continue;
            // Polling works as well as events: read the value every frame.
            var move = _input.ReadMove(input);
            if (move != Vector2.Zero) avatar.Facing = move.Normalized();
            float speed = Speed * (input.IsTriggered(_input.Sprint) ? SprintFactor : 1f);
            avatar.Root.Position = (avatar.Root.Position + (move * speed + avatar.DashVelocity) * (float)delta).Clamp(Vector2.Zero, bounds);
            avatar.DashVelocity = avatar.DashVelocity.MoveToward(Vector2.Zero, 3000f * (float)delta);
            avatar.Body.Rotation = Mathf.LerpAngle(avatar.Body.Rotation, avatar.Facing.Angle(), 0.3f);

            var charge = input.GetState(_input.Charge);
            float progress = 0f;
            if (charge.Phase == TriggerPhase.Ongoing && charge.Provenance.Binding != null)
            {
                var hold = input.Layouts.Resolve(charge.Provenance.Context, charge.Provenance.Binding).Triggers?.OfType<HoldTrigger>().FirstOrDefault();
                double duration = (hold?.HoldSeconds ?? 0f) * input.Settings.GetValue(InputTrigger.HoldTimeScaleSetting, 1.0);
                if (duration > 0) progress = Mathf.Clamp((float)(charge.ElapsedSeconds / duration), 0f, 1f);
            }
            avatar.ChargeBar.Size = new Vector2(progress * 60f, 6f);
        }

        for (int i = _shots.Count - 1; i >= 0; i--)
        {
            var (node, velocity, life) = _shots[i];
            node.Position += velocity * (float)delta;
            life -= delta;
            if (life <= 0) { node.QueueFree(); _shots.RemoveAt(i); }
            else _shots[i] = (node, velocity, life);
        }

        _panel.Text = DescribeActions();
    }

    [IgnoreMember]
    private string DescribeActions()
    {
        var text = new StringBuilder();
        text.AppendLine($"Players: {_avatars.Count}   (another joypad: press a button to join)");
        text.AppendLine("Player 1 contexts: " + string.Join(", ", _player.Contexts.Select(c => c.Name)));
        text.AppendLine();
        foreach (var action in _actions)
        {
            var state = _player.GetState(action);
            text.Append($"{action.GetDisplayName(),-12} {state.Phase,-9} {state.Value,-16}");
            if (state.Phase != TriggerPhase.Idle) text.Append($" {state.ElapsedSeconds:0.00}s");
            text.AppendLine();
        }
        return text.ToString();
    }

    [IgnoreMember]
    private void AddLog(string line)
    {
        _log.Add(line);
        if (_log.Count > 12) _log.RemoveAt(0);
        if (_logLabel != null) _logLabel.Text = string.Join("\n", _log);
    }

    // ------------------------------------------------------------------
    //  Visuals
    // ------------------------------------------------------------------

    [IgnoreMember]
    private void BuildUi()
    {
        var size = GetViewportRect().Size;
        var ui = new CanvasLayer();
        AddChild(ui);

        _panel = new Label { Position = new Vector2(12, 12) };
        _panel.AddThemeFontSizeOverride("font_size", 13);
        ui.AddChild(_panel);

        _logLabel = new Label { Position = new Vector2(12, size.Y - 230) };
        _logLabel.AddThemeFontSizeOverride("font_size", 13);
        ui.AddChild(_logLabel);

        _help = new Label { Position = new Vector2(12, size.Y - 46) };
        _help.AddThemeFontSizeOverride("font_size", 13);
        ui.AddChild(_help);

        // On-screen controls for the first player: shown on touchscreens, or with F2.
        _touchControls = new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = DisplayServer.IsTouchscreenAvailable() };
        _touchControls.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        ui.AddChild(_touchControls);
        _touchControls.AddChild(new VirtualJoystick
        {
            ControlName = "touch_move", Floating = true, Radius = 60, User = _player,
            Position = new Vector2(20, size.Y * 0.45f), Size = new Vector2(size.X * 0.4f, size.Y * 0.5f),
        });
        AddTouchButton("touch_jump", "Jump", new Vector2(size.X - 110, size.Y - 190));
        AddTouchButton("touch_dash", "Dash", new Vector2(size.X - 200, size.Y - 130));
        AddTouchButton("touch_fire", "Fire", new Vector2(size.X - 110, size.Y - 290));

        _menu = new PanelContainer { Visible = false, Position = new Vector2(size.X / 2f - 260f, 60f) };
        ui.AddChild(_menu);
        var column = new VBoxContainer();
        _menu.AddChild(column);
        column.AddChild(new Label { Text = "PAUSED — the menu context blocks gameplay. Esc resumes." });
        column.AddChild(new Label { Text = "Click a binding, then press a key, mouse button or pad input. * = changed." });
        _slotGrid = new GridContainer { Columns = 2 };
        column.AddChild(_slotGrid);
        var reset = new Button { Text = "Reset all to defaults" };
        reset.Pressed += () => _player.Rebinding.ResetAll();
        column.AddChild(reset);
    }

    [IgnoreMember]
    private void AddTouchButton(string controlName, string text, Vector2 position)
        => _touchControls.AddChild(new VirtualButton { ControlName = controlName, Text = text, Position = position, Size = new Vector2(84, 84), User = _player });

    private void Bounce(Avatar avatar, float scale)
    {
        var tween = CreateTween();
        tween.TweenProperty(avatar.Body, "scale", Vector2.One * scale, 0.08);
        tween.TweenProperty(avatar.Body, "scale", Vector2.One, 0.15);
    }

    private void Flash(Avatar avatar, Color color)
    {
        var tween = CreateTween();
        tween.TweenProperty(avatar.Body, "color", color, 0.05);
        tween.TweenProperty(avatar.Body, "color", avatar.Color, 0.3);
    }

    private void Spin(Avatar avatar)
    {
        var tween = CreateTween();
        tween.TweenProperty(avatar.Root, "rotation", avatar.Root.Rotation + Mathf.Tau, 0.35);
    }

    private void Shoot(Avatar avatar)
    {
        var shot = new Polygon2D
        {
            Polygon = new[] { new Vector2(-4, -2), new Vector2(4, -2), new Vector2(4, 2), new Vector2(-4, 2) },
            Color = new Color("fde68a"),
            Position = avatar.Root.Position + avatar.Facing * 24f,
            Rotation = avatar.Facing.Angle(),
        };
        AddChild(shot);
        _shots.Add((shot, avatar.Facing * 700f, 1.0));
    }
}
