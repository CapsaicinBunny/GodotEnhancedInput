# EnhancedInput.UnclaimedDeviceUsed

Raised when a device that no route claims or selects is used: a joypad's button pressed or stick pushed, a backend device's control set (the event is null for those). The event reaches no user (§2.2 rule 6); a handler that creates a user for the device may give it to that user with `InputUser.Feed`, once.

Publisher: [EnhancedInput](../nodes/EnhancedInput.md).

[Generated API reference](xref:GodotEnhancedInput.EnhancedInput.UnclaimedDeviceUsedEventHandler).
