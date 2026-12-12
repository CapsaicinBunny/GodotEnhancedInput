# QuantizeModifier

![Godot Inspector showing the QuantizeModifier settings](../../assets/editor/QuantizeModifier.png)

Rounds values: to steps (a throttle in 10 % notches), a stick to 4 or 8 directions (or any number, turned by an angle), or to its strongest axis only.

[API reference for QuantizeModifier](xref:GodotEnhancedInput.QuantizeModifier).

## Inspector settings

- **Mode**. Round to steps, snap a direction, or keep the strongest axis.
- **Step**. Step size (steps mode).
- **Directions**. Number of directions (directions mode: 4, 8…).
- **AngleOffset**. Turns the directions (directions mode), in degrees: 0 puts one along +X (right); 45 with 4 directions gives the diagonals only.
- **SnapAngle**. Snap only within this many degrees of a direction (directions mode), else keep the direction as it is — makes walking straight easy while the stick still moves freely in between. 0 always snaps.
- **StickyDegrees**. Keep the last direction until the stick is this many degrees past the border with the next (directions mode): no flicker near a diagonal. 0: off.
- **AxisMargin**. Keep the last axis until another is stronger by this much (dominant-axis mode). 0: always the strongest.

## Try it

For an eight-way stick, rotate slowly through each sector and check the snapped directions. Set SnapAngle to limit how near a sector the stick must be.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
