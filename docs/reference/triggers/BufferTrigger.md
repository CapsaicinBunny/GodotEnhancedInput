# BufferTrigger

![Godot Inspector showing the BufferTrigger settings](../../assets/editor/BufferTrigger.png)

Input buffering in data: a press stays triggered for `BufferTrigger.BufferSeconds`, held or not, so an input that comes a little early is not lost — Jump pressed just before landing, an attack pressed during the previous one's recovery. A new press restarts the window. Read the action with `user.TryConsumeBufferedTrigger(jump, 0)` (the trigger keeps the window, so 0 reads "triggered now") so one press is used once; polling `IsTriggered` sees it for the whole window. The action completes when the window ends, not on release (use another action, or `user.GetState(jump).IsInputDown`, to read the release).

The window is about recognizing the input, not about gameplay: whether a jump pressed early may still happen is the game's rule to keep. [Trigger progress](../../triggers.md#trigger-progress) shows how much of the window is left.

[API reference for BufferTrigger](xref:GodotEnhancedInput.BufferTrigger).

## Inspector settings

- **BufferSeconds**. How long a press stays available.

## Try it

Tap Jump shortly before landing. Consume the buffered trigger once when grounded and make sure it is no longer usable on the next update.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
