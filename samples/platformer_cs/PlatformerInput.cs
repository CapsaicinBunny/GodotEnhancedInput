using Godot;
using GodotEnhancedInput;

namespace GodotEnhancedInput.Demo.Platformer;

/// <summary>
/// The platformer's actions and contexts, built in code. A game would usually make these as .tres files in the
/// editor; building them here keeps the sample readable in one place.
/// </summary>
public sealed class PlatformerInput
{
    public EnhancedInputAction Run { get; } = EnhancedInputAction.Create("run", ActionValueKind.Axis1D);
    public EnhancedInputAction Jump { get; } = EnhancedInputAction.Create("jump");
    public EnhancedInputAction Sprint { get; } = EnhancedInputAction.Create("sprint");
    public EnhancedInputAction Charge { get; } = EnhancedInputAction.Create("charge");
    public EnhancedInputAction Inspect { get; } = EnhancedInputAction.Create("inspect");
    public EnhancedInputAction PickUp { get; } = EnhancedInputAction.Create("pick_up");
    public EnhancedInputAction Pause { get; } = EnhancedInputAction.Create("pause");
    public EnhancedInputAction Resume { get; } = EnhancedInputAction.Create("resume");

    public EnhancedInputMappingContext Gameplay { get; } = EnhancedInputMappingContext.Create("gameplay");
    public EnhancedInputMappingContext PauseMenu { get; } = EnhancedInputMappingContext.Create("pause_menu");

    public EnhancedInputConfig Config { get; } = new();

    /// <summary>How long Charge must be held.</summary>
    public const float ChargeSeconds = 0.5f;

    public PlatformerInput()
    {
        Run.DisplayName = "Run";
        Jump.DisplayName = "Jump";
        Charge.DisplayName = "Charge shot";
        Inspect.DisplayName = "Inspect";
        PickUp.DisplayName = "Pick up";

        Gameplay.Add(Run, InputSource.ForKeyAxis1D(Key.D, Key.A));
        Gameplay.Add(Run, InputSource.ForJoyAxis(JoyAxis.LeftX)).Deadzone(0.25f);

        Gameplay.Add(Jump, InputSource.ForKey(Key.Space), new PressedTrigger()).Rebindable("jump", "Jump", "Keyboard");
        Gameplay.Add(Jump, InputSource.ForJoyButton(JoyButton.A), new PressedTrigger());

        Gameplay.Add(Sprint, InputSource.ForKey(Key.Shift));
        Gameplay.Add(Sprint, InputSource.ForJoyButton(JoyButton.LeftShoulder));

        Gameplay.Add(Charge, InputSource.ForKey(Key.J)).Hold(ChargeSeconds, oneShot: true);

        // Tap E to inspect, hold E to pick up.
        Gameplay.Add(Inspect, InputSource.ForKey(Key.E), new TapTrigger { TapSeconds = 0.25f });
        Gameplay.Add(PickUp, InputSource.ForKey(Key.E)).Hold(0.5f, oneShot: true);

        Gameplay.Add(Pause, InputSource.ForKey(Key.Escape), new PressedTrigger());
        Gameplay.Add(Pause, InputSource.ForJoyButton(JoyButton.Start), new PressedTrigger());

        PauseMenu.DefaultPriority = 100;
        PauseMenu.BlockLowerPriority = true;
        PauseMenu.Add(Resume, InputSource.ForKey(Key.Escape), new PressedTrigger());
        PauseMenu.Add(Resume, InputSource.ForJoyButton(JoyButton.Start), new PressedTrigger());

        Config.Actions = new() { Run, Jump, Sprint, Charge, Inspect, PickUp, Pause, Resume };
        Config.Contexts = new() { Gameplay, PauseMenu };
        Config.StartupContexts = new() { Gameplay };
    }
}
