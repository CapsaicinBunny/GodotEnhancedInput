using Godot;

namespace GodotEnhancedInput;

// The user's feature sub-objects (api-proposal.md §2.3): one per feature module, the same object while it is valid,
// each reaching the user through FeatureAccess, under one lifecycle contract. Operations live there, with no shortcut on the user.
public sealed partial class InputUser
{
    /// <summary>The user's binding layout and the effective bindings it gives (module "Layouts").</summary>
    public InputUserLayouts Layouts => Live.Feature(static s => new InputUserLayouts(s));

    /// <summary>The user's prompts (module "Prompts").</summary>
    public InputUserPrompts Prompts => Live.Feature(static s => new InputUserPrompts(s));

    /// <summary>The user's input modes and settings (module "Modes").</summary>
    public InputUserModes Modes => Live.Feature(static s => new InputUserModes(s));

    /// <summary>The user's camera and screen (the view half of module "Godot output").</summary>
    public InputUserView View => Live.Feature(static s => new InputUserView(s));

    /// <summary>The user's motion sensors (module "Sensors").</summary>
    public InputUserSensors Sensors => Live.Feature(static s => new InputUserSensors(s));

    /// <summary>Wires a new user's runtime to its feature objects' signals (raised on the feature handle a script holds).</summary>
    internal static void ForwardFeatureSignals(InputPlayer runtime, UserState state)
    {
        InputUserLayouts.Forward(runtime, state);
        InputUserPrompts.Forward(runtime, state);
        InputUserModes.Forward(runtime, state);
    }

    /// <summary>GDScript: the layouts (<see cref="Layouts"/>).</summary>
    public InputUserLayouts layouts => Layouts;

    /// <summary>GDScript: the prompts (<see cref="Prompts"/>).</summary>
    public InputUserPrompts prompts => Prompts;

    /// <summary>GDScript: the modes (<see cref="Modes"/>).</summary>
    public InputUserModes modes => Modes;

    /// <summary>GDScript: the view (<see cref="View"/>).</summary>
    public InputUserView view => View;

    /// <summary>GDScript: the sensors (<see cref="Sensors"/>).</summary>
    public InputUserSensors sensors => Sensors;
}
