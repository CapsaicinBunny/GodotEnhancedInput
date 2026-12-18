# [C#](#tab/csharp)

```csharp
using Godot;
using GodotEnhancedInput;

public partial class CharacterInput : Node2D
{
    [Export] public InputUserNode Input { get; set; }
    [Export] public EnhancedInputAction Move { get; set; }
    [Export] public EnhancedInputAction Jump { get; set; }

    public override void _PhysicsProcess(double delta)
    {
        if (Input?.User is not { } user)
            return;

        var frame = user.Physics;
        Position += frame.Read<Vector2>(Move) * 200f * (float)delta;
        if (frame.WasTriggered(Jump))
            GD.Print("Jump triggered");
    }
}
```

# [GDScript](#tab/gdscript)

```gdscript
extends Node2D

@export var input: InputUserNode
@export var move: EnhancedInputAction
@export var jump: EnhancedInputAction

func _physics_process(delta: float) -> void:
    if input == null:
        return
    var user: InputUser = input.get_user()
    if user == null:
        return

    var frame: InputFrame = user.physics
    position += frame.get_vector2(move) * 200.0 * delta
    if frame.was_triggered(jump):
        print("Jump triggered")
```

---
