# Action values and samples

Read the action's declared value kind and check sample state when input can be absent.

- [ActionSnapshot](ActionSnapshot.md)
- [ActionValue](ActionValue.md)
- [ActionValueFlags](ActionValueFlags.md)
- [ActionValueKind](ActionValueKind.md)
- [ICustomInputPayload](ICustomInputPayload.md)
- [InputPose](InputPose.md)
- [InputRay](InputRay.md)
- [InputSkeleton](InputSkeleton.md)

| Data to inspect | API |
|---|---|
| A 2D position and heading with velocities | [InputPose2D](xref:GodotEnhancedInput.InputPose2D) |
| Whether a pose has position, rotation, or both | [TrackingState](xref:GodotEnhancedInput.TrackingState) |
| An individual tracked joint in a skeleton | [InputJoint](xref:GodotEnhancedInput.InputJoint) |
| The phase of a reported finger contact | [ContactPhase](xref:GodotEnhancedInput.ContactPhase) |
| The selection rule for a structured enum action | [EnumSelection](xref:GodotEnhancedInput.EnumSelection) |
| The fields targeted by a modifier or trigger | [ValueFields](xref:GodotEnhancedInput.ValueFields) |
| Arrival timestamp, commit sequence, and originating device index or finger | [InputSampleInfo](xref:GodotEnhancedInput.InputSampleInfo) |
| The binding, context, channel, and device associated with evaluated input | [InputProvenance](xref:GodotEnhancedInput.InputProvenance) |
