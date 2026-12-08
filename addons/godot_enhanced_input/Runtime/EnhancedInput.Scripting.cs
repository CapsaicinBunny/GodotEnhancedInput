using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The host's GDScript forms (api-proposal.md §5): what a host does, in snake_case. Reading actions is a user's
/// (<c>EnhancedInput.create_user(route, null)</c>, then the user's own snake_case members): no method here reads a
/// default user or takes a player index. The user and route forms are in <c>EnhancedInput.Users.cs</c>.
/// </summary>
public partial class EnhancedInput
{
    /// <summary>GDScript: an action of the host's configuration (the resource, its id or its name), or null.</summary>
    public EnhancedInputAction find_action(Variant action)
    {
        if (action.VariantType == Variant.Type.Object) return action.AsGodotObject() as EnhancedInputAction;
        return FindAction(action.AsString());
    }

    /// <summary>GDScript: offers an event to the users the routes give it to (<see cref="FeedEvent(InputEvent, IntakeStage)"/>).</summary>
    public bool feed_event(InputEvent @event) => FeedEvent(@event);

    /// <summary>GDScript: ticks every user (<see cref="TickMode.Manual"/>).</summary>
    public void tick(double delta) => Tick(delta);

    /// <summary>GDScript: the users a just-connected pad could belong to (<see cref="GetReconnectCandidates"/>).</summary>
    public Godot.Collections.Array<InputUser> get_reconnect_candidates(InputDeviceInfo device) => new(GetReconnectCandidates(device));

    /// <summary>GDScript: whether a pad waits for <see cref="ResolveJoypadReconnect"/>.</summary>
    public bool is_joypad_reconnect_pending(InputDeviceInfo device) => IsJoypadReconnectPending(device);

    /// <summary>GDScript: whether a pad that went back on its own can still be given to another candidate (<see cref="IsJoypadReconnectCorrectable"/>).</summary>
    public bool is_joypad_reconnect_correctable(InputDeviceInfo device) => IsJoypadReconnectCorrectable(device);

    /// <summary>GDScript: says whose pad a doubtful reconnection is (<see cref="ResolveJoypadReconnect"/>).</summary>
    public bool resolve_joypad_reconnect(InputDeviceInfo device, InputUser user) => ResolveJoypadReconnect(device, user);
}
