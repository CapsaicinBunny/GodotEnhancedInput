# MotionNode

![Godot Inspector showing the MotionNode settings](../../assets/editor/MotionNode.png)

Waits for a stick motion: a direction, a quarter or half circle, a rotation of so many degrees either way, a flick, or a charge. It reads a stick (`StepSource.Input`) or a 2D action. Directions are as on screen: up is (0, −1), right is (1, 0). Letting the stick go back to the middle starts a turn over.

[API reference for MotionNode](xref:GodotEnhancedInput.MotionNode).

## Inspector settings

- **Source**. What is read.
- **Input**. The stick (with `StepSource.Input`).
- **Action**. The 2D action (with `StepSource.Action`).
- **Kind**. The motion.
- **Direction**. The direction pointed at, or where a circle ends (screen: up is (0, −1)).
- **SectorDegrees**. How wide the direction's sector is.
- **Sense**. Which way a turn goes.
- **Degrees**. How far a rotation must turn.
- **ReverseToleranceDegrees**. How far a turn may go back before it starts over.
- **MaxJumpDegrees**. The largest change of angle between two steps that counts as turning.
- **MinRadius**. How far the stick must be pushed for its angle to count.
- **ChargeSeconds**. How long a charge must be held.
- **FlickSeconds**. How quickly a flick must reach full travel from rest.
- **FlickRestRadius**. With Flick: below this the stick is at rest (as `FlickTrigger.RestRadius`).
- **FlickRadius**. With Flick: how far a flick must reach (as `FlickTrigger.FlickRadius`).
- **FlickTowardsDirection**. With Flick: only a flick towards `MotionNode.Direction`, within `MotionNode.SectorDegrees` (off: any way).

## Try it

Test the selected motion slowly and at normal play speed. For a turn, return to center halfway through to check that the run resets.

## Related guide

[sequences](../../sequences.md) · [graph workspace](../editor/graph.md)
