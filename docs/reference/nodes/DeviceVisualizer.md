# DeviceVisualizer

Draws a device live, from what its layout describes (`InputDeviceLayout`): a gamepad silhouette whose sticks, triggers and buttons follow the hardware (with the face buttons labelled in the pad's own style, and a touchpad and back buttons only when it has them), a wheel with its pedals, a flight stick with twist, throttle and hat, a generic view of every axis and button for anything else, the keyboard and mouse (with a rollover count), touches and a pen; also single Joy-Cons, a remote with nunchuk, handhelds, an arcade stick and XR controllers. With no joypad, a `DeviceVisualizer.Model` from `DeviceCatalog` is drawn at rest (a preview of hardware that is not connected). It also measures each stick of a joypad (`DeviceVisualizer.LeftStick`, `DeviceVisualizer.RightStick`: drift, noise, estimated resolution, circularity). For the editor's Devices tab and for a game's own diagnostics screen.

[API reference for DeviceVisualizer](xref:GodotEnhancedInput.DeviceVisualizer).

## Inspector settings

- **Joypad**. The joypad shown (its index), or −1 for the keyboard and mouse, touch or pen (see `DeviceVisualizer.View`).
- **View**. How to draw the device.

## Related guide

[godot integration](../../godot-integration.md)
