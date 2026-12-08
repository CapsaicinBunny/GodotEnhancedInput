# InputUserDiagnostics

A user's diagnostics (api-proposal.md §2.3, module "Profiler & debug"): it observes and never steers. Its state as text, the opt-in profiler and hardware monitor, a binding's modifier memory, the tick counters and the raw input as read. A handle under the lifecycle contract of the user's feature objects.

This type is part of the [PR #23 InputUser preview](../../users-getting-started.md). The generated API includes it when the site is built from that checkout.

## Example

In PR #23, trigger an action, then print the same user's active action state. Both calls omit idle entries.

# [C#](#tab/csharp)

```csharp
GD.Print(user.Diagnostics.DescribeState(onlyActive: true));
```

# [GDScript](#tab/gdscript)

```gdscript
print(user.diagnostics.describe_state(true))
```

---

## Related guide

[recording and tools](../../recording-and-tools.md) · [live input workspace](../editor/live-input.md)
