# Devices

Select a device to inspect how the addon sees it, including its kind, model, capabilities, known controls and assigned profile. Joypad reports use the controller layout and the detected family. Backend devices expose the channels provided by that backend.

- Use device profiles to store calibration and control names. Choose unit scope when the driver supplies a stable serial number or model scope when the settings apply to equivalent devices.
- Compare current values with the [Live Input workspace](live-input.md) before changing deadzones or calibration.
- Use output testing to exercise rumble, supported lights and trigger effects. The output depends on the device and its Godot or backend implementation.
- Export or copy a diagnostics report to record the configuration and measured controls. The report omits serials unless explicitly included.

See [device sources](../../sources-and-devices.md) and [platform support](../../platforms-and-hardware.md).

![Devices workspace showing hardware details and diagnostic controls](../../assets/editor/workspace-devices.png)

## API reference

- [DeviceCatalog](xref:GodotEnhancedInput.DeviceCatalog)
- [DeviceProfile](xref:GodotEnhancedInput.DeviceProfile)
- [OutputTester](xref:GodotEnhancedInput.OutputTester)
- [DiagnosticsReport](xref:GodotEnhancedInput.DiagnosticsReport)
