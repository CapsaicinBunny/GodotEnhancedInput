# CurveView

This editor control previews a shaping curve or edits a Godot Curve.
Drag a point to reshape the curve, click empty space to add a point, and
right-click a point to remove it. The editor works on a copy and commits it
when the edit finishes, creating one undo step.

## Example

Add a [CurveModifier](../modifiers/CurveModifier.md) to a stick binding,
select its curve, and move a point below the identity diagonal near zero.
Compare the preview and test the output near the stick's center.

[API reference](xref:GodotEnhancedInput.CurveView)
