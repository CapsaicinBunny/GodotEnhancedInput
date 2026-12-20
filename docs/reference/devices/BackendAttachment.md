# BackendAttachment

One attachment of a backend to a host: from `AddBackend` until `RemoveBackend` (or the host leaving the tree). A thread of the backend's own keeps the attachment it was handed and posts through it (`Post`, `PostLatest`); once the attachment has ended its posts are refused and return false, so a reading from a thread that is still winding down never reaches a later attachment of the same backend. `IsActive` says whether it still accepts posts, and `Token` tells attachments apart in logs.

[API reference for BackendAttachment](xref:GodotEnhancedInput.BackendAttachment).

## Related guide

[writing a backend](../../backends.md#threads)
