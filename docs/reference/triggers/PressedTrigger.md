# PressedTrigger

![Godot Inspector showing the PressedTrigger settings](../../assets/editor/PressedTrigger.png)

Triggered only on the tick the value becomes actuated; idle while it stays held.

[API reference for PressedTrigger](xref:GodotEnhancedInput.PressedTrigger).

## Try it

Press and hold across several updates, then release and press again. Only the two presses should fire.

## Example

Assign a Pressed trigger to Jump. Both callbacks print once each time the configured input is freshly pressed, including when the input is held across several updates. Release the subscription when the listener leaves.

# [C#](#tab/csharp)

```csharp
var subscription = user.OnTriggered(jump, () => GD.Print("Jump"));
```

# [GDScript](#tab/gdscript)

```gdscript
var subscription: ActionSubscription = user.on_triggered(jump, func(): print("Jump"))
```

---

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
