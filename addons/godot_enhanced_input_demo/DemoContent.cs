using Godot;

namespace GodotEnhancedInput.Demo;

/// <summary>
/// Builds the demo's actions and contexts in code. The same resources are saved as .tres files in
/// this folder (see <c>DemoContentWriter</c> in the tests), so they can also be opened and edited in
/// the Inspector. The demo scene uses the .tres files.
/// </summary>
public sealed class DemoContent
{
    /// <summary>Where the demo's resources are saved.</summary>
    public const string Folder = "res://addons/godot_enhanced_input_demo";

    /// <summary>Movement (2D).</summary>
    public EnhancedInputAction Move { get; } = Action("move", "Move", ActionValueKind.Axis2D);
    /// <summary>Run while held.</summary>
    public EnhancedInputAction Sprint { get; } = Action("sprint", "Sprint");
    /// <summary>Jump on press.</summary>
    public EnhancedInputAction Jump { get; } = Action("jump", "Jump");
    /// <summary>Dash: a chord with sprint.</summary>
    public EnhancedInputAction Dash { get; } = Action("dash", "Dash");
    /// <summary>Charge: hold.</summary>
    public EnhancedInputAction Charge { get; } = Action("charge", "Charge");
    /// <summary>Inspect: tap.</summary>
    public EnhancedInputAction Inspect { get; } = Action("inspect", "Inspect");
    /// <summary>Pick up: hold on the same key as inspect.</summary>
    public EnhancedInputAction PickUp { get; } = Action("pick_up", "Pick up");
    /// <summary>Fire: pulses while held.</summary>
    public EnhancedInputAction Fire { get; } = Action("fire", "Fire");
    /// <summary>Spin: a combo.</summary>
    public EnhancedInputAction Spin { get; } = Action("spin", "Spin");
    /// <summary>Open the pause menu.</summary>
    public EnhancedInputAction Pause { get; } = Action("pause", "Pause");
    /// <summary>Close the pause menu.</summary>
    public EnhancedInputAction Resume { get; } = Action("resume", "Resume");
    /// <summary>Show or hide the on-screen controls.</summary>
    public EnhancedInputAction ToggleTouch { get; } = Action("toggle_touch", "Touch UI");

    /// <summary>The gameplay bindings.</summary>
    public EnhancedInputMappingContext Gameplay { get; }
    /// <summary>The pause menu bindings (blocks gameplay).</summary>
    public EnhancedInputMappingContext Menu { get; }

    /// <summary>Every demo action.</summary>
    public EnhancedInputAction[] AllActions => new[] { Move, Sprint, Jump, Dash, Charge, Inspect, PickUp, Fire, Spin, Pause, Resume, ToggleTouch };

    /// <summary>Builds the demo's actions and contexts in code.</summary>
    public DemoContent()
    {
        // Move: keys and the left stick; the action keeps diagonals from being faster.
        Move.Modifiers.Add(new NormalizeModifier { OnlyIfLonger = true });
        Move.Description = "WASD or the left stick.";

        Resume.TriggerWhenPaused = true;
        Charge.Description = "Hold E (or X) for 0.6 s. Watch the bar: it follows the action's elapsed time.";
        Inspect.Description = "Tap F.";
        PickUp.Description = "Hold F for 0.5 s. Same key as Inspect: tap and hold tell them apart.";
        Dash.Description = "Shift + Space (chord), or B.";
        Jump.Description = "Space (silenced while Dash fires), or A.";
        Fire.Description = "Hold the left mouse button or the right trigger: fires in pulses.";
        Spin.Description = "Combo: Jump, then Dash within 0.6 s.";

        Gameplay = EnhancedInputMappingContext.Create("gameplay");
        Gameplay.Description = "On-foot controls.";
        Gameplay.Add(Move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D));
        Gameplay.Add(Move, InputSource.ForJoyStick(JoyStickSide.Left), new DeadzoneModifier { Shape = DeadzoneShape.Radial, Lower = 0.2f });
        // On-screen controls write virtual controls; bind them like any other source.
        Gameplay.Add(Move, InputSource.ForVirtual("touch_move"));

        Gameplay.Add(Sprint, InputSource.ForKey(Key.Shift)).Rebindable("sprint_key", "Sprint", "Keyboard");
        Gameplay.Add(Sprint, InputSource.ForJoyButton(JoyButton.LeftShoulder)).Rebindable("sprint_pad", "Sprint", "Gamepad");

        // Jump and Dash share the Space binding id, so rebinding it moves both.
        Gameplay.Add(Dash, InputSource.ForKey(Key.Space), new PressedTrigger(), new ConditionTrigger { Condition = ActionTriggeredCondition.Of(Sprint) }).Rebindable("jump_key", "Jump / Dash", "Keyboard");
        Gameplay.Add(Dash, InputSource.ForJoyButton(JoyButton.B), new PressedTrigger()).Rebindable("dash_pad", "Dash", "Gamepad");
        Gameplay.Add(Dash, InputSource.ForVirtual("touch_dash"), new PressedTrigger());

        Gameplay.Add(Jump, InputSource.ForKey(Key.Space), new PressedTrigger(), new ConditionTrigger { Mode = ConditionTriggerMode.Block, Condition = ActionTriggeredCondition.Of(Dash) }).Rebindable("jump_key", "Jump / Dash", "Keyboard");
        Gameplay.Add(Jump, InputSource.ForJoyButton(JoyButton.A), new PressedTrigger()).Rebindable("jump_pad", "Jump", "Gamepad");
        Gameplay.Add(Jump, InputSource.ForVirtual("touch_jump"), new PressedTrigger());

        Gameplay.Add(Charge, InputSource.ForKey(Key.E), new HoldTrigger { HoldSeconds = 0.6f, OneShot = true }).Rebindable("charge_key", "Charge", "Keyboard");
        Gameplay.Add(Charge, InputSource.ForJoyButton(JoyButton.X), new HoldTrigger { HoldSeconds = 0.6f, OneShot = true }).Rebindable("charge_pad", "Charge", "Gamepad");

        Gameplay.Add(Inspect, InputSource.ForKey(Key.F), new TapTrigger { TapSeconds = 0.25f }).Rebindable("interact_key", "Inspect / Pick up", "Keyboard");
        Gameplay.Add(PickUp, InputSource.ForKey(Key.F), new HoldTrigger { HoldSeconds = 0.5f, OneShot = true }).Rebindable("interact_key", "Inspect / Pick up", "Keyboard");

        Gameplay.Add(Fire, InputSource.ForMouseButton(MouseButton.Left), new PulseTrigger { IntervalSeconds = 0.15f }).Rebindable("fire_mouse", "Fire", "Keyboard");
        Gameplay.Add(Fire, InputSource.ForJoyAxis(JoyAxis.TriggerRight), new PulseTrigger { IntervalSeconds = 0.15f, ActuationThreshold = 0.5f }).Rebindable("fire_pad", "Fire", "Gamepad");
        Gameplay.Add(Fire, InputSource.ForVirtual("touch_fire"), new PulseTrigger { IntervalSeconds = 0.15f });

        // Spin is a macro: Jump fires, then Dash fires within 0.6 s. (Not a ComboTrigger: the editor converts those into
        // macros when it loads them and saves the file, so the demo would change whenever the project is opened.)
        var dashSoonAfter = PressNode.Of(Dash, ActionStepMoment.Triggered);
        dashSoonAfter.MaxSeconds = 0.6f;
        var spin = InputSequence.Chain(PressNode.Of(Jump, ActionStepMoment.Triggered), dashSoonAfter);
        Gameplay.Add(Spin, InputSource.Nothing(), new SequenceTrigger { Sequence = spin });

        // Pause and Resume share an id across the two contexts.
        Gameplay.Add(Pause, InputSource.ForKey(Key.Escape), new PressedTrigger()).Rebindable("pause_key", "Pause", "Keyboard");
        Gameplay.Add(Pause, InputSource.ForJoyButton(JoyButton.Start), new PressedTrigger());
        Gameplay.Add(ToggleTouch, InputSource.ForKey(Key.F2), new PressedTrigger());

        Menu = EnhancedInputMappingContext.Create("menu");
        Menu.Description = "Pause menu: blocks everything below it.";
        Menu.BlockLowerPriority = true;
        Menu.Add(Resume, InputSource.ForKey(Key.Escape), new PressedTrigger()).Rebindable("pause_key", "Pause", "Keyboard");
        Menu.Add(Resume, InputSource.ForJoyButton(JoyButton.Start), new PressedTrigger());
    }

    private static EnhancedInputAction Action(string name, string display, ActionValueKind kind = ActionValueKind.Digital)
    {
        var action = EnhancedInputAction.Create(name, kind);
        action.DisplayName = display;
        return action;
    }
}
