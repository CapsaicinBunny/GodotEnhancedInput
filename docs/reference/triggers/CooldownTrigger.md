# CooldownTrigger

![Godot Inspector showing the CooldownTrigger settings](../../assets/editor/CooldownTrigger.png)

Blocker: after the action has fired, it cannot fire again for `CooldownTrigger.CooldownSeconds` — a dash, an ability, a shot with a fire rate. The cooldown belongs to the action (all its bindings share it) and runs from the moment it last became triggered; an activation already under way is never cut short. Add it next to the triggers that decide when the action fires (Pressed, Hold…); on its own, the action fires whenever its value is non-zero and the cooldown allows.

[API reference for CooldownTrigger](xref:GodotEnhancedInput.CooldownTrigger).

## Inspector settings

- **CooldownSeconds**. How long the action cannot fire again after it fired.

## Try it

Trigger the action, try it again inside the cooldown, then after the cooldown. Repeat with a different binding of the same action.

## Related guide

[triggers](../../triggers.md) · [mappings workspace](../editor/mappings.md)
