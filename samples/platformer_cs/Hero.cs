using System.Linq;
using Godot;
using GodotEnhancedInput;

namespace GodotEnhancedInput.Demo.Platformer;

/// <summary>The player character: reads input in the physics loop.</summary>
public partial class Hero : Node2D
{
    public Platformer Game { get; set; }
    public Vector2 Velocity;
    public bool OnFloor = true;
    [IgnoreMember]
    public int Jumps { get; private set; }
    [IgnoreMember]
    public double AirTime { get; private set; }

    public override void _PhysicsProcess(double delta)
    {
        var input = Game.Input;
        var frame = Game.Player.User.Physics;

        float run = frame.Read<float>(input.Run);
        float speed = frame.IsInputDown(input.Sprint) ? Platformer.SprintSpeed : Platformer.WalkSpeed;
        Velocity.X = run * speed;

        AirTime = OnFloor ? 0 : AirTime + delta;
        bool canJump = OnFloor || AirTime <= Platformer.CoyoteSeconds;
        // A jump pressed a little before landing still counts (a buffer), and is used up once.
        if (canJump && frame.TryConsumeBufferedTrigger(input.Jump, Platformer.JumpBufferSeconds))
        {
            Velocity.Y = Platformer.JumpVelocity;
            OnFloor = false;
            AirTime = Platformer.CoyoteSeconds + 1;   // no second jump from coyote time
            Jumps++;
        }
        // Let go early for a short hop.
        if (Velocity.Y < 0 && frame.WasReleased(input.Jump)) Velocity.Y *= 0.5f;

        if (!OnFloor) Velocity.Y += Platformer.Gravity * (float)delta;
        Position += Velocity * (float)delta;
        if (Position.Y >= 0)
        {
            Position = new Vector2(Position.X, 0);
            Velocity.Y = 0;
            OnFloor = true;
        }
    }
}
