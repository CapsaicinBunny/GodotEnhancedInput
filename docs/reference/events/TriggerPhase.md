# TriggerPhase

Idle means waiting for input. Ongoing means the trigger is tracking input without firing, such as during a charge. Triggered means its requirements are satisfied. Action events describe what happened during evaluation; the phase is the state at the observation point.

[API reference for TriggerPhase](xref:GodotEnhancedInput.TriggerPhase).

## Example

In the PR #23 preview, read the configured Jump action each physics step using these equivalent Boolean queries. The value becomes true while the phase is Triggered.

# [C#](#tab/csharp)

```csharp
bool triggered = user.Physics.IsTriggered(jump);
```

# [GDScript](#tab/gdscript)

```gdscript
var triggered := user.physics.is_triggered(jump)
```

---

## Related guide

[concepts](../../concepts.md) · [graph workspace](../editor/graph.md)
