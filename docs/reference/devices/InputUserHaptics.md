# InputUserHaptics

Use `user.Haptics` in C# or `user.haptics` in GDScript to play effects, rumble,
operate lights and adaptive triggers, or send force feedback. A device-specific
call takes the [device record](InputDeviceInfo.md) from the same host. Support
depends on the connected device and backend.

A device shared by users has one output owner, the first user in creation order
whose route gives it that device. Other users' effects wait until they become
the owner. Closing a user or losing a device stops that user's output there.
An effect already playing on a device that disconnects does not resume on that
device when it reconnects.

Keep the [`HapticHandle`](xref:GodotEnhancedInput.HapticHandle) for a looping
effect so you can adjust the strength or stop it. An input scope can stop the
playback when its owner leaves. Use [`HapticBlend`](xref:GodotEnhancedInput.HapticBlend)
to choose how effects combine, and
[`TriggerResistanceMode`](xref:GodotEnhancedInput.TriggerResistanceMode)
to choose the behavior of supported adaptive triggers.

[Generated API reference](xref:GodotEnhancedInput.InputUserHaptics) ·
[C# and GDScript haptics examples](../../sources-and-devices.md#haptics-and-lights)
