# InputBackend

A provider of input devices that Godot does not deliver as ordinary input events: XR controllers, racing wheels or flight sticks read through a native library, network or replay input, test fixtures. A backend registers its devices with `EnhancedInput` and writes the values of their named controls; bindings read them with `SourceKind.DeviceControl` sources ("deviceType / control"). Devices are routed to players like joypads: to the player they are assigned to, or to players that take unowned devices.

Every member is called on the main thread, and a backend writes from it too; a thread of its own hands readings over with `InputBackend.Post`. `SetControl` takes the hardware's timestamp, and `SetDeviceFeatures` says what a device has (vibration, light, motion sensors). The full contract is in [writing a backend](../../backends.md).

[API reference for InputBackend](xref:GodotEnhancedInput.InputBackend).

## Related guide

[writing a backend](../../backends.md) · [sources and devices](../../sources-and-devices.md) · [devices workspace](../editor/devices.md)
