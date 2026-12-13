using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// What is fixed when an <see cref="InputUser"/> is created (<see cref="EnhancedInput.CreateUser"/>). Its properties are
/// Godot properties, so GDScript sets them by name: <c>var options := InputUserOptions.new()</c>,
/// <c>options.ProfileId = "p1"</c>, then <c>create_user(route, options)</c>.
/// </summary>
[GlobalClass]
public sealed partial class InputUserOptions : RefCounted
{
    /// <summary>A label for diagnostics and pickers (empty: one is made from the id).</summary>
    [Export] public string Name { get; set; } = string.Empty;

    /// <summary>The profile the user's rebinds are saved under (empty: one is made from the id, which is not lasting; a game that saves rebinds passes its own).</summary>
    [Export] public string ProfileId { get; set; } = string.Empty;

    /// <summary>The configuration the user loads (null: the host's as it is at creation; the user does not follow a later change).</summary>
    [Export] public EnhancedInputConfig Configuration { get; set; }

    /// <summary>Whether the configuration's startup contexts are pushed when the user is created.</summary>
    [Export] public bool ActivateStartupContexts { get; set; } = true;

    /// <summary>
    /// Whether the user's actions with <see cref="EnhancedInputAction.MirrorToInputMap"/> press that Godot action while
    /// triggered (several users mirroring one action give it the strongest). Off by
    /// default. The InputMap is global state: only a user of the main host can mirror (<see cref="EnhancedInput.IsMainHost"/>).
    /// </summary>
    [Export] public bool MirrorsToInputMap { get; set; }

    /// <summary>
    /// Whether an <see cref="InputEventAction"/> the user receives drives the action of an active context with that
    /// name, as injected input (on by default).
    /// </summary>
    [Export] public bool RouteGameActionEvents { get; set; } = true;

    /// <summary>How the user's analog input between ticks is sampled (<see cref="AnalogSampling.Extremes"/> by default).</summary>
    [Export] public AnalogSampling AnalogSampling { get; set; } = AnalogSampling.Extremes;
}
