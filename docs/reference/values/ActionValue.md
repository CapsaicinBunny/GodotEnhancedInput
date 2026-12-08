# ActionValue

The value of a game action: its kind, its numbers and — for structured kinds — what it says about itself. `ActionValue.Raw` (lane 0) carries up to four components; components the kind does not have are zero. A `ActionValueKind.Quaternion` value holds (x, y, z, w) and reads as the identity when zero; an `ActionValueKind.Euler` value holds angles in radians.Structured kinds (poses, rays, contacts, pens, skeletons, custom values) keep their other fields in three more lanes — an enum option uses lane 0 only — (see `ActionValue.GetField`: the lanes are storage, the fields are the shape) and their state in `ActionValue.Flags`, `ActionValue.Phase` and `ActionValue.Sample` — never inside a number, so no modifier and no magnitude ever sees it. Numeric kinds leave the extra lanes zero and the flags `ActionValueFlags.None`, so they behave exactly as before structured values existed.

[API reference for ActionValue](xref:GodotEnhancedInput.ActionValue).

## Related guide

[structured values](../../structured-values.md)
