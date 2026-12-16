# Graph

Open Graph from a mapping or pick an action. The action node shows its shared events and action-level processing. Binding nodes show their context, input, modifiers and triggers.

1. Add a binding or select a binding and use **+ Step** to make it a macro. Add input, motion, wait, condition or event steps. Select a block to edit it in the side panel.
2. Use **Earlier**, **Later**, **Or…**, and **Remove step** to edit a stack. Use **As graph** when the sequence has branches, merges or links that need a free layout.
3. Use **Record** and **Stop** to capture a gesture as timed steps. Check the generated input and timing windows.
4. Use **Test**, perform the sequence, and read which step is pending or why it failed. Escape stops the test.
5. Add an action event or a marker when the macro should notify the game, fire another action, play haptics, or change a setting.

See [sequences and macros](../../sequences.md), the [node reference](../sequences/index.md), and [event timing](../events/index.md).

![Graph workspace showing the platformer sample's Jump action and its bindings](../../assets/editor/workspace-graph.png)

## API reference

- [InputSequence](xref:GodotEnhancedInput.InputSequence)
- [SequenceTrigger](xref:GodotEnhancedInput.SequenceTrigger)
- [SequenceNode](xref:GodotEnhancedInput.SequenceNode)
- [ActionEventEffect](xref:GodotEnhancedInput.ActionEventEffect)
