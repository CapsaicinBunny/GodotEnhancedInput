# Devices and sources

Bind hardware through input sources and inspect its data and output capabilities.

- [BackendAttachment](BackendAttachment.md)
- [DeviceProfile](DeviceProfile.md)
- [EyeTrackerBackend](EyeTrackerBackend.md)
- [HapticEffect](HapticEffect.md)
- [InputBackend](InputBackend.md)
- [InputDeviceInfo](InputDeviceInfo.md)
- [InputDeviceLayout](InputDeviceLayout.md)
- [InputSource](InputSource.md)
- [InputSourcePath](InputSourcePath.md)
- [InputUserHaptics](InputUserHaptics.md)
- [InputUserSensors](InputUserSensors.md)
- [MidiInputBackend](MidiInputBackend.md)
- [XRInputBackend](XRInputBackend.md)

| Task | API |
|---|---|
| Identify one device kind or mask several kinds for a scheme | [InputDeviceKind](xref:GodotEnhancedInput.InputDeviceKind), [DeviceKinds](xref:GodotEnhancedInput.DeviceKinds), [DeviceKindsExtensions](xref:GodotEnhancedInput.DeviceKindsExtensions) |
| Identify a device's role or require several roles in a scheme | [DeviceRole](xref:GodotEnhancedInput.DeviceRole), [DeviceRoles](xref:GodotEnhancedInput.DeviceRoles) |
| Choose how to read a joypad axis or resolve simultaneous opposite keys | [JoyAxisRange](xref:GodotEnhancedInput.JoyAxisRange), [OpposingInputs](xref:GodotEnhancedInput.OpposingInputs) |
| Bind a pen channel or a pad's touch surface | [PenChannel](xref:GodotEnhancedInput.PenChannel), [TouchpadChannel](xref:GodotEnhancedInput.TouchpadChannel) |
| Describe a control's value behavior and identify raw channels | [ValueNature](xref:GodotEnhancedInput.ValueNature), [RawKind](xref:GodotEnhancedInput.RawKind) |
| Name a composite part or exchange a source as JSON from C# | [CompoundSlot](xref:GodotEnhancedInput.CompoundSlot), [InputSourceJson](xref:GodotEnhancedInput.InputSourceJson) |
