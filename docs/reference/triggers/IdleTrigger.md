# IdleTrigger

Triggered once the value has stayed at rest (not actuated) for `IdleTrigger.IdleSeconds`: away-from-keyboard detection, an attract mode, recentring the camera after the look stick is let go, a hint after a pause. Bind every input that counts as activity to the action. With `IdleTrigger.OneShot` (the default) it fires once per pause, then waits for input; without, it stays triggered while the pause lasts. Idle while counting, so the action does not look busy; its progress shows the count. The time scales with the player's "hold_time_scale" setting.

[API reference for IdleTrigger](xref:GodotEnhancedInput.IdleTrigger).

## Inspector settings

![Idle Trigger settings in the Godot Inspector](../../assets/editor/IdleTrigger.png)

- **IdleSeconds**. How long without input before it fires.
- **OneShot**. Fire once per pause; off: stay triggered for as long as the pause lasts.

## Try it

Set a short IdleSeconds, leave the input alone until it fires, then touch it and check the count starts over.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
