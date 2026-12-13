using Godot;

namespace GodotEnhancedInput;

// The GDScript names of TouchLayoutRoot.
public partial class TouchLayoutRoot
{
    /// <summary>GDScript: in edit mode, drags controls with the event; whether it took it (<see cref="HandleEditEvent"/>).</summary>
    public bool handle_edit_event(InputEvent @event) => @event != null && HandleEditEvent(@event);
}
