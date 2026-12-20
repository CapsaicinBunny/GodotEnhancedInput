using Godot;
using GodotEnhancedInput;

namespace GodotEnhancedInput.Demo.TouchKart;

/// <summary>
/// A phone-friendly kart: an on-screen stick steers and an on-screen button accelerates (the mouse drives them on
/// desktop), with keyboard and pad bindings for the same actions. The engine rumbles in proportion to speed and a
/// crash into the wall gives a one-off jolt; the player's vibration setting scales both.
/// </summary>
public partial class TouchKart : Node2D
{
    public const float MaxSpeed = 400f;
    public const float Wall = 1000f;

    public EnhancedInputAction Steer { get; } = EnhancedInputAction.Create("steer", ActionValueKind.Axis2D);
    public EnhancedInputAction Gas { get; } = EnhancedInputAction.Create("gas", ActionValueKind.Axis1D);
    public EnhancedInputMappingContext Driving { get; } = EnhancedInputMappingContext.Create("driving");
    public HapticEffect Engine { get; } = HapticEffect.Engine();
    public HapticEffect Crash { get; } = HapticEffect.Explosion();

    [IgnoreMember]
    public InputUserNode Player { get; private set; }
    [IgnoreMember]
    public VirtualJoystick Stick { get; private set; }
    [IgnoreMember]
    public VirtualButton GasButton { get; private set; }
    [IgnoreMember]
    public float Speed { get; private set; }
    [IgnoreMember]
    public float Heading { get; private set; }
    [IgnoreMember]
    public Vector2 KartPosition { get; private set; }
    [IgnoreMember]
    public int Crashes { get; private set; }
    [IgnoreMember]
    public HapticHandle EngineRumble { get; private set; }

    public override void _EnterTree()
    {
        Driving.Add(Steer, InputSource.ForVirtual("touch_steer"));
        Driving.Add(Steer, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D));
        Driving.Add(Steer, InputSource.ForJoyStick(JoyStickSide.Left)).Deadzone(0.2f);
        Driving.Add(Gas, InputSource.ForVirtual("touch_gas"));
        Driving.Add(Gas, InputSource.ForKey(Key.Space));
        Driving.Add(Gas, InputSource.ForJoyAxis(JoyAxis.TriggerRight));

        var config = new EnhancedInputConfig
        {
            Actions = new() { Steer, Gas },
            Contexts = new() { Driving },
            StartupContexts = new() { Driving },
            HapticEffects = new() { Engine, Crash },
        };
        Player = new InputUserNode { Name = "Player", Configuration = config };
        AddChild(Player);
    }

    public override void _Ready()
    {
        var hud = new CanvasLayer { Name = "Hud" };
        AddChild(hud);
        Stick = new VirtualJoystick
        {
            Name = "Stick", ControlName = "touch_steer", AcceptMouse = true,
            Position = new Vector2(40, 340), Size = new Vector2(240, 240),
            UserNode = Player.GetPath(),
        };
        GasButton = new VirtualButton
        {
            Name = "Gas", ControlName = "touch_gas", AcceptMouse = true, Text = "GAS",
            Position = new Vector2(900, 420), Size = new Vector2(160, 160),
            UserNode = Player.GetPath(),
        };
        hud.AddChild(Stick);
        hud.AddChild(GasButton);

        // The engine rumble belongs to the kart: the scope stops it when the kart leaves the tree.
        EngineRumble = Player.User.CreateScope(this).PlayHaptic(Engine, strength: 0f, loop: true);
    }

    public override void _PhysicsProcess(double delta)
    {
        var frame = Player.User.Physics;
        float dt = (float)delta;
        float gas = frame.Read<float>(Gas);
        Speed = Mathf.MoveToward(Speed, gas * MaxSpeed, 600f * dt);
        Heading += frame.Read<Vector2>(Steer).X * 2.5f * dt * (Speed / MaxSpeed);
        KartPosition += Vector2.Right.Rotated(Heading) * Speed * dt;
        if (EngineRumble != null) EngineRumble.Strength = Speed / MaxSpeed;

        if (KartPosition.X > Wall)
        {
            KartPosition = new Vector2(Wall, KartPosition.Y);
            Speed = 0;
            Crashes++;
            Player.User.Haptics.Play(Crash);
        }
    }
}
