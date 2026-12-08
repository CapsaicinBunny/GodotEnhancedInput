# InputSkeleton

A tracked hand or body: one immutable snapshot of every joint of a `SkeletonLayout`, committed whole by a backend (see `InputBackend.SetSkeleton`). A skeleton action's value refers to the snapshot (`ActionValue.AsSkeleton`); nothing copies it. Build one with a `InputSkeleton.Builder`.

[API reference for InputSkeleton](xref:GodotEnhancedInput.InputSkeleton).

## Related guide

[structured values](../../structured-values.md)
