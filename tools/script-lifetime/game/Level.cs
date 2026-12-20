using Godot;
using GodotEnhancedInput;

// A level: its player is an InputUserNode (the user is created when it enters the tree and closed when it leaves); on
// ready the level opens and closes a pause menu and reads the player's profile.
public partial class Level : Node
{
    public static int Loaded;

    public override void _EnterTree() => AddChild(new InputUserNode { Name = "Player", Configuration = GameInput.Config });

    public override void _Ready()
    {
        Loaded++;
        var user = GetNode<InputUserNode>("Player").User;
        if (user == null) return;
        user.PushContext(GameInput.PauseMenu).Release();
        _ = user.Profiles.Current;
    }
}
