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
        CollectProgress(actionTriggers, actionMemories, null, null, action, into);
    }

    // The groups being walked, outermost first: a group met again inside itself is a cycle, and is cut there as evaluation
    // cuts it. A scratch memory each trigger reads a copy of its own memory from, so a custom TryGetProgress that writes
    // to the memory changes nothing the evaluator keeps (Custom is shared by reference: see InputTrigger.TryGetProgress).
    private readonly List<TriggerGroup> _progressGroups = new();
    private readonly TriggerMemory _progressMemory = new();

    private void CollectProgress(IList<InputTrigger> triggers, IReadOnlyList<TriggerMemory> memories, ActionBinding binding,
        EnhancedInputMappingContext context, EnhancedInputAction action, List<TriggerProgress> into)
    {
        if (triggers == null) return;
        for (int i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            if (trigger == null || !trigger.Enabled) continue;
            // No memory yet (never evaluated, or just replaced): the trigger as it starts.
            var live = memories != null && i < memories.Count ? memories[i] : null;
            if (trigger is TriggerGroup group)
            {
                if (_progressGroups.Contains(group)) continue;
                _progressGroups.Add(group);
                try
                {
                    if (TriggerGroup.TryGetChildren(live, out var children, out var childMemories))
                        CollectProgress(children, childMemories, binding, context, action, into);
                    else if (group.Triggers is { } inside)
                        CollectProgress(inside, null, binding, context, action, into);
                }
                finally { _progressGroups.RemoveAt(_progressGroups.Count - 1); }
                continue;
            }
            var memory = _progressMemory;
            if (live != null) memory.CopyFrom(live);
            else memory.Reset();
            var read = new TriggerContext(Vector4.Zero, action.ValueKind, 0.0, this, memory, action);
            bool shown = trigger.TryGetProgress(read, out var progress);
            var phase = memory.LastPhase;
            memory.Custom = null;   // hold no trigger's state past the read
            if (shown) into.Add(progress.For(trigger, binding, context, phase));
        }
    }
}
