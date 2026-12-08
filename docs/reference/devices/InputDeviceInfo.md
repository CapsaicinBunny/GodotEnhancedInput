# InputDeviceInfo

One input device known to `EnhancedInput`: the keyboard and mouse, the touchscreen, the pen, each joypad, and each device of a custom backend. Joypads are identified by their GUID when connected, so a different pad that later gets the same index is a different device. A host keeps one object per device for its whole life, so it can be compared by reference, kept in a route and passed to GDScript.

This type is part of the [PR #23 InputUser preview](../../users-getting-started.md). The generated API includes it when the site is built from that checkout.

## Related guide

[sources and devices](../../sources-and-devices.md) · [devices workspace](../editor/devices.md)
