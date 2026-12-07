using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// How events reach an <see cref="InputUser"/> (api-proposal.md §2.2). Immutable. Only <see cref="Manual"/> exists so
/// far: the user receives nothing from Godot, only what is given to it (<see cref="InputUser.Feed"/>). Window, device
/// and filter routes follow.
/// </summary>
[GlobalClass]
public sealed partial class InputRoute : RefCounted
{
    /// <summary>A route that receives nothing from Godot: only what is fed or injected through the user.</summary>
    public static InputRoute Manual() => new() { IsManual = true };

    /// <summary>Whether the route takes nothing from Godot.</summary>
    public bool IsManual { get; private init; }

    public override string ToString() => IsManual ? "manual" : "route";
}
