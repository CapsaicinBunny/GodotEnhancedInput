# EnhancedInput

`EnhancedInput` is the Godot autoload that receives input, tracks devices, ticks open users and publishes their frames. A host starts with zero users. Use `CreateUser` or add an [InputUserNode](InputUserNode.md) to a scene.

[Generated API reference](xref:GodotEnhancedInput.EnhancedInput).

## Inspector settings

- **IsMainHost** controls whether the host can become `EnhancedInput.Instance`, load project settings, answer the debugger and support InputMap polling. Disable it for isolated hosts.
- **TickMode** controls when users are evaluated.
- **Configuration** supplies the default configuration and startup contexts at user creation. User options can specify a different configuration.
- **GuiPolicy** controls how input intake respects GUI handling.
- **ReleaseStuckInput** clears stuck input received through Godot routes when Godot reports that the keys or buttons are up.
- **DeviceCheckSeconds** sets the interval for checking connected joypads.
- **ResetInputOnFocusLoss** and **StopHapticsWhenInactive** control cleanup when focus is lost or the application is suspended.

Use [InputJoinAdapter](InputJoinAdapter.md) for press-to-join and see [device routing](../../users-routing.md) for device claims and handoffs.
