using Godot;

namespace GodotEnhancedInput;

// The user's feature sub-objects (api-proposal.md §2.3): one per feature module, the same object while it is valid,
// each reaching the user through FeatureAccess, under one lifecycle contract. Operations live there, with no shortcut on the user.
// A user made by Godot (InputUser.new()) is no user: it has no features (null).
public sealed partial class InputUser
{
    /// <summary>The user's binding layout and the effective bindings it gives (module "Layouts").</summary>
    public InputUserLayouts Layouts => Live?.Feature(static s => new InputUserLayouts(s));

    /// <summary>The user's prompts (module "Prompts").</summary>
    public InputUserPrompts Prompts => Live?.Feature(static s => new InputUserPrompts(s));

    /// <summary>The user's control schemes: keyboard and mouse, gamepad, touch… and switching between them (module "Control schemes").</summary>
    public InputUserControlSchemes ControlSchemes => Live?.Feature(static s => new InputUserControlSchemes(s));

    /// <summary>The user's own settings, flags and hold-to-toggle choices, kept in its profile (module "Settings").</summary>
    public InputUserSettings Settings => Live?.Feature(static s => new InputUserSettings(s));

    /// <summary>The user's camera and screen (the view half of module "Godot output").</summary>
    public InputUserView View => Live?.Feature(static s => new InputUserView(s));

    /// <summary>The user's motion sensors (module "Sensors").</summary>
    public InputUserSensors Sensors => Live?.Feature(static s => new InputUserSensors(s));

    /// <summary>The user's rebind slots, conflicts and capture (module "Rebinding &amp; profiles").</summary>
    public InputUserRebinding Rebinding => Live?.Feature(static s => new InputUserRebinding(s));

    /// <summary>The user's profile, its files and presets (module "Rebinding &amp; profiles").</summary>
    public InputUserProfiles Profiles => Live?.Feature(static s => new InputUserProfiles(s));

    /// <summary>The user's explicit owners of structured actions (module "Structured values", §2.6).</summary>
    public InputUserOwnership Ownership => Live?.Feature(static s => new InputUserOwnership(s));

    /// <summary>The user's haptics, rumble, lights, trigger resistance and force feedback (module "Haptics").</summary>
    public InputUserHaptics Haptics => Live?.Feature(static s => new InputUserHaptics(s));

    /// <summary>The user's recording and replay (module "Recording &amp; replay").</summary>
    public InputUserRecording Recording => Live?.Feature(static s => new InputUserRecording(s));

    /// <summary>The user's diagnostics: it observes, never steers (module "Profiler &amp; debug").</summary>
    [ApiTier(ApiTier.Tooling)]
    public InputUserDiagnostics Diagnostics => Live?.Feature(static s => new InputUserDiagnostics(s));

    /// <summary>Wires a new user's runtime to its feature objects' signals (raised on the feature handle a script holds).</summary>
    internal static void ForwardFeatureSignals(InputPlayer runtime, UserState state)
    {
        InputUserLayouts.Forward(runtime, state);
        InputUserPrompts.Forward(runtime, state);
        InputUserControlSchemes.Forward(runtime, state);
        InputUserRebinding.Forward(runtime, state);
        InputUserRecording.Forward(runtime, state);
    }

    /// <summary>GDScript: the layouts (<see cref="Layouts"/>).</summary>
    public InputUserLayouts layouts => Layouts;

    /// <summary>GDScript: the prompts (<see cref="Prompts"/>).</summary>
    public InputUserPrompts prompts => Prompts;

    /// <summary>GDScript: the control schemes (<see cref="ControlSchemes"/>).</summary>
    public InputUserControlSchemes control_schemes => ControlSchemes;

    /// <summary>GDScript: the settings (<see cref="Settings"/>).</summary>
    public InputUserSettings settings => Settings;

    /// <summary>GDScript: the view (<see cref="View"/>).</summary>
    public InputUserView view => View;

    /// <summary>GDScript: the sensors (<see cref="Sensors"/>).</summary>
    public InputUserSensors sensors => Sensors;

    /// <summary>GDScript: the rebinding (<see cref="Rebinding"/>).</summary>
    public InputUserRebinding rebinding => Rebinding;

    /// <summary>GDScript: the profiles (<see cref="Profiles"/>).</summary>
    public InputUserProfiles profiles => Profiles;

    /// <summary>GDScript: the explicit owners (<see cref="Ownership"/>).</summary>
    public InputUserOwnership ownership => Ownership;

    /// <summary>GDScript: the haptics (<see cref="Haptics"/>).</summary>
    public InputUserHaptics haptics => Haptics;

    /// <summary>GDScript: the recording (<see cref="Recording"/>).</summary>
    public InputUserRecording recording => Recording;

    /// <summary>GDScript: the diagnostics (<see cref="Diagnostics"/>).</summary>
    [ApiTier(ApiTier.Tooling)]
    public InputUserDiagnostics diagnostics => Diagnostics;
}
