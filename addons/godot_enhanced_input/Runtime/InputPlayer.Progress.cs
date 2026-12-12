using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

// Trigger progress (#44): how far each timed or counted trigger of an action has come, read from the memories the
// latest evaluation left. Read-only: nothing here evaluates, creates a state or touches a memory.
internal partial class InputPlayer
{
    /// <summary>
    /// Adds the progress of the action's triggers to <paramref name="into"/>: every enabled trigger with something to
    /// show (see <see cref="InputTrigger.TryGetProgress"/>), the triggers inside groups included, of each binding the
    /// compiled plan has for the action (in plan order), then of the action itself.
    /// </summary>
    internal void CollectTriggerProgress(EnhancedInputAction action, List<TriggerProgress> into)
    {
        if (action == null) return;
        if (_programs.TryGetValue(action, out var program))
            for (int i = 0; i < program.Bindings.Count; i++)
            {
                var compiled = program.Bindings[i];
                if (!compiled.HasTriggers) continue;
                var memories = compiled.Entry.Memories;
                var memory = compiled.Index < memories.Length ? memories[compiled.Index] : null;
                // A binding not evaluated since it was compiled (or since it changed) has a fresh memory coming.
                var triggerMemories = memory != null && memory.Matches(compiled) ? memory.Triggers : null;
                CollectProgress(compiled.Triggers, triggerMemories, compiled.Binding, compiled.Entry.Context, action, into);
            }

        var actionTriggers = ActionTriggers(action);
        if (actionTriggers == null || actionTriggers.Count == 0) return;
        TriggerMemory[] actionMemories = null;
        if (TryPeekState(action, out var state) && state.TriggerEntries is { } entries && entries.Length == actionTriggers.Count)
        {
            bool same = state.TriggerMemories.Length >= entries.Length;
            for (int i = 0; same && i < entries.Length; i++) same = ReferenceEquals(entries[i], actionTriggers[i]);
            if (same) actionMemories = state.TriggerMemories;
        }
        var list = new InputTrigger[actionTriggers.Count];
        for (int i = 0; i < list.Length; i++) list[i] = actionTriggers[i];
        CollectProgress(list, actionMemories, null, null, action, into);
    }

    private void CollectProgress(IReadOnlyList<InputTrigger> triggers, IReadOnlyList<TriggerMemory> memories, ActionBinding binding,
        EnhancedInputMappingContext context, EnhancedInputAction action, List<TriggerProgress> into)
    {
        if (triggers == null) return;
        for (int i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            if (trigger == null || !trigger.Enabled) continue;
            // No memory yet (never evaluated, or just replaced): the trigger as it starts.
            var memory = memories != null && i < memories.Count && memories[i] != null ? memories[i] : new TriggerMemory();
            if (trigger is TriggerGroup group)
            {
                if (TriggerGroup.TryGetChildren(memory, out var children, out var childMemories))
                    CollectProgress(children, childMemories, binding, context, action, into);
                else if (group.Triggers is { } inside)
                {
                    var fresh = new InputTrigger[inside.Count];
                    for (int k = 0; k < fresh.Length; k++) fresh[k] = inside[k];
                    CollectProgress(fresh, null, binding, context, action, into);
                }
                continue;
            }
            var read = new TriggerContext(Vector4.Zero, action.ValueKind, 0.0, this, memory, action);
            if (trigger.TryGetProgress(read, out var progress))
                into.Add(progress.For(trigger, binding, context, memory.LastPhase));
        }
    }
}
