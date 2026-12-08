# CurveModifier

![Godot Inspector showing the CurveModifier settings](../../assets/editor/CurveModifier.png)

Remaps each component through a response curve: a Godot `Curve` (by default sampled at the component's magnitude, the result taking the component's sign, so one curve covers both directions; a missing curve leaves its component unchanged), or a power curve (`CurveModifier.Exponent`: above 1 finer near the centre, below 1 small inputs stronger). With `CurveModifier.Radial` the curve shapes the vector's length and its direction stays — for sticks, whose diagonals a per-axis curve would bend.

[API reference for CurveModifier](xref:GodotEnhancedInput.CurveModifier).

## Inspector settings

- **Shape**. A curve drawn in the Inspector, or a power curve.
- **CurveX**. Response curve of X (none: unchanged).
- **CurveY**. Response curve of Y (none: unchanged).
- **CurveZ**. Response curve of Z (none: unchanged).
- **Symmetric**. When off, the curve is sampled at the signed value and its result used as is.
- **Exponent**. Exponent per component (Exponent shape; above 1: finer near the centre).
- **Radial**. Shape the vector's length instead of each component (with `CurveModifier.CurveX` or `Exponent.X`); the direction stays. For sticks: a per-axis curve bends diagonals towards the axes. On a 4D value the length is of all four components.

## Try it

Start with an exponent above 1 to reduce near-center stick response. Test a diagonal with Radial enabled and confirm its direction is unchanged.

## Related guide

[modifiers](../../modifiers.md) · [mappings workspace](../editor/mappings.md)
