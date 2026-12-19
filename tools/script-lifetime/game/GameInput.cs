using Godot;
using GodotEnhancedInput;

// The game's actions and contexts, built in code as the add-on's C# platformer sample does.
public static class GameInput
{
    public static readonly EnhancedInputAction Jump = EnhancedInputAction.Create("jump");
    public static readonly EnhancedInputAction Pause = EnhancedInputAction.Create("pause");
    public static readonly EnhancedInputAction Resume = EnhancedInputAction.Create("resume");
    public static readonly EnhancedInputMappingContext Gameplay = EnhancedInputMappingContext.Create("gameplay");
    public static readonly EnhancedInputMappingContext PauseMenu = EnhancedInputMappingContext.Create("pause_menu");
    public static readonly EnhancedInputConfig Config = new();

    static GameInput()
    {
        Gameplay.Add(Jump, InputSource.ForKey(Key.Space), new PressedTrigger());
        Gameplay.Add(Pause, InputSource.ForKey(Key.Escape), new PressedTrigger());
        PauseMenu.DefaultPriority = 100;
        PauseMenu.BlockLowerPriority = true;
        PauseMenu.Add(Resume, InputSource.ForKey(Key.Escape), new PressedTrigger());
        Config.Actions = new() { Jump, Pause, Resume };
        Config.Contexts = new() { Gameplay, PauseMenu };
        Config.StartupContexts = new() { Gameplay };
    }

    // A fresh mapping context, as a level that builds its own would make.
    public static EnhancedInputMappingContext MakeLevelContext(int n)
    {
        var context = EnhancedInputMappingContext.Create($"level_{n % 8}");
        context.Add(Jump, InputSource.ForKey(Key.W), new PressedTrigger());
        return context;
    }
}
