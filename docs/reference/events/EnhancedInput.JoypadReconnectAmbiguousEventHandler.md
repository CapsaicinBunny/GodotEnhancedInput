# EnhancedInput.JoypadReconnectAmbiguous

A joypad without a serial number reconnected and could belong to an open user who lost a pad of the same model. The signal supplies an `InputDeviceInfo`, the candidate users, and the chosen user. With `ReconnectPolicy.Ask`, the chosen user is null until the game resolves it using `EnhancedInput.ResolveJoypadReconnect(device, user)`.

Publisher: [EnhancedInput](../nodes/EnhancedInput.md).

[API delegate and parameters](xref:GodotEnhancedInput.EnhancedInput.JoypadReconnectAmbiguousEventHandler).
