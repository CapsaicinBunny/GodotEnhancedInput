# Pressed input edge

The enabled action's combined input goes from inactive to active. A hold or
tap can produce this edge before its trigger fires. Poll the frame's
`WasPressed` query when you need the physical transition, such as to start
charge feedback.

To test it, hold the control through several updates. The edge is published
once, while the held state continues.

[InputEdges API](xref:GodotEnhancedInput.InputEdges) · [Started](started.md) · [Triggered](triggered.md)
