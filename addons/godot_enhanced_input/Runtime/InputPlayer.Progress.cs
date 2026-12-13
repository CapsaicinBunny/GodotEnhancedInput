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
        // A custom TryGetProgress that reads progress again (any action's) gets a walk of its own: it allocates, the
        // outer read does not, and neither disturbs the other.
        var walk = _progressWalk.Busy ? new ProgressWalk() : _progressWalk;
        walk.Busy = true;
        try { Collect(action, into, walk); }
        finally
        {
            walk.Busy = false;
            walk.Groups.Clear();
            walk.Memory.Reset();   // hold no trigger's state past the read, also when one throws
        }
    }

    private void Collect(EnhancedInputAction action, List<TriggerProgress> into, ProgressWalk walk)
    {
        if (_programs.TryGetValue(action, out var program))
            for (int i = 0; i < program.Bindings.Count; i++)
            {
                var compiled = program.Bindings[i];
                if (!compiled.HasTriggers) continue;
                var memories = compiled.Entry.Memories;
                var memory = compiled.Index < memories.Length ? memories[compiled.Index] : null;
                // A binding not evaluated since it was compiled (or since it changed) has a fresh memory coming.
                var triggerMemories = memory != null && memory.Matches(compiled) ? memory.Triggers : null;
                CollectProgress(compiled.Triggers, triggerMemories, compiled.Binding, compiled.Entry.Context, action, into, walk);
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
        CollectProgress(actionTriggers, actionMemories, null, null, action, into, walk);
    }

    // Whether the triggers evaluated are still the ones the list holds now.
    [IgnoreMember]
    private static bool SameTriggers(InputTrigger[] evaluated, Godot.Collections.Array<InputTrigger> now)
    {
        int count = now?.Count ?? 0;
        if (evaluated.Length != count) return false;
        for (int i = 0; i < count; i++)
            if (!ReferenceEquals(evaluated[i], now[i])) return false;
        return true;
    }

    // The groups being walked, outermost first: a group met again inside itself is a cycle, and is cut there as evaluation
    // cuts it. A scratch memory each trigger reads a copy of its own memory from, so a custom TryGetProgress that writes
    // to the memory changes nothing the evaluator keeps (Custom is shared by reference: see InputTrigger.TryGetProgress).
    private sealed class ProgressWalk
    {
        public readonly List<TriggerGroup> Groups = new();
        public readonly TriggerMemory Memory = new();
        public bool Busy;
    }

    private readonly ProgressWalk _progressWalk = new();

    private void CollectProgress(IList<InputTrigger> triggers, IReadOnlyList<TriggerMemory> memories, ActionBinding binding,
        EnhancedInputMappingContext context, EnhancedInputAction action, List<TriggerProgress> into, ProgressWalk walk)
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
                if (walk.Groups.Contains(group)) continue;
                walk.Groups.Add(group);
                try
                {
                    // The children as the group's latest evaluation had them; when the group was edited since, its
                    // triggers as they are now, each as it starts (its next evaluation gives them their memories).
                    if (TriggerGroup.TryGetChildren(live, out var children, out var childMemories) && SameTriggers(children, group.Triggers))
                        CollectProgress(children, childMemories, binding, context, action, into, walk);
                    else if (group.Triggers is { } inside)
                        CollectProgress(inside, null, binding, context, action, into, walk);
                }
                finally { walk.Groups.RemoveAt(walk.Groups.Count - 1); }
                continue;
            }
            var memory = walk.Memory;
            if (live != null) memory.CopyFrom(live);
            else memory.Reset();
            var read = new TriggerContext(Vector4.Zero, action.ValueKind, 0.0, this, memory, action);
            bool shown;
            TriggerProgress progress;
            try { shown = trigger.TryGetProgress(read, out progress); }
            finally { memory.Custom = null; }   // hold no trigger's state past the read
            var phase = memory.LastPhase;
            if (shown) into.Add(progress.For(trigger, binding, context, phase));
        }
    }
}
