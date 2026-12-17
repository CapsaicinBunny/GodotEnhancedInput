# Sequence nodes and macros

Choose the node that represents each graph step. Each page explains what the step waits for, how to set it up, and how to verify it in the Graph tab.

- [ChordNode](ChordNode.md)
- [ConditionNode](ConditionNode.md)
- [EndNode](EndNode.md)
- [EventNode](EventNode.md)
- [InputSequence](InputSequence.md)
- [InputStepNode](InputStepNode.md)
- [ModifierNode](ModifierNode.md)
- [MotionNode](MotionNode.md)
- [PressNode](PressNode.md)
- [SequenceBuilder](SequenceBuilder.md)
- [SequenceLink](SequenceLink.md)
- [SequenceNode](SequenceNode.md)
- [StartNode](StartNode.md)
- [TriggerNode](TriggerNode.md)
- [WaitNode](WaitNode.md)

For motion steps, [`MotionKind`](xref:GodotEnhancedInput.MotionKind) selects
the kind of movement and [`TurnSense`](xref:GodotEnhancedInput.TurnSense)
selects the accepted direction of turns. A
[`RecordedPress`](xref:GodotEnhancedInput.RecordedPress) is an intermediate
press from macro recording that the builder turns into a step.
