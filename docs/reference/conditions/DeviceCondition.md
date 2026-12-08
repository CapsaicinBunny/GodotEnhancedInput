# DeviceCondition

![Godot Inspector showing the DeviceCondition settings](../../assets/editor/DeviceCondition.png)

True while the player's last used device is of a kind — "using a controller", "on the touchscreen" — and, optionally, of a controller family ("a DualSense").

[API reference for DeviceCondition](xref:GodotEnhancedInput.DeviceCondition).

## Inspector settings

- **Kind**. The kind of device the player must be using.
- **Family**. When set, the device must also be of this family (`ControllerFamily.Unknown`: any).

## Example

Select Joypad for a gamepad-specific binding. Exercise the same action from a keyboard and a pad to verify which device can satisfy the test.

## Related guide

[conditions](../../conditions.md) · [mappings workspace](../editor/mappings.md)
