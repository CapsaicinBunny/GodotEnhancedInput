using System;
using System.Collections.Generic;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>How a <see cref="TriggerGroup"/> combines the phases of its triggers.</summary>
public enum TriggerGroupMode
{
    /// <summary>Triggered when every enabled trigger in it is triggered (held long enough <em>and</em> pointing up).</summary>
    All,

    /// <summary>Triggered when any enabled trigger in it is triggered (a hold <em>or</em> a double tap).</summary>
    Any,
}

/// <summary>
/// Groups triggers and combines them by <see cref="Mode"/> into one phase, which then counts in its own set as
/// <see cref="GroupRole"/>. The roles of the triggers inside are not used: a binding's set says "at least one explicit
/// trigger", so two explicit triggers there fire on either; put them in an <see cref="TriggerGroupMode.All"/> group to
/// need both. A group is ongoing while any trigger in it shows progress and it is not triggered. Groups can nest; a
/// group that holds itself, directly or through others, is idle (the validator reports it). A group with no enabled
/// trigger acts as an empty set: triggered while its value is actuated.
/// </summary>
[Tool]
public partial class TriggerGroup : InputTrigger
{
    // Deep enough for any real nesting; a group holding itself stops here instead of overflowing the stack.
    private const int MaxDepth = 16;
    [ThreadStatic] private static int _depth;

    /// <summary>The triggers combined, each with its own memory.</summary>
    [Help("The triggers to combine. Their own roles are not used: the group combines them by its mode.")]
    [Export] public Array<InputTrigger> Triggers { get; set; } = new();

    /// <summary>How the triggers combine.</summary>
    [Help("All: triggered when every trigger in it is triggered. Any: when one of them is.")]
    [Export] public TriggerGroupMode Mode { get; set; } = TriggerGroupMode.All;

    /// <summary>How the group counts in the set it is in (a binding's or an action's triggers, or an outer group).</summary>
    [Help("How the group counts among the other triggers: Explicit (one of them must fire), Implicit (it must fire), or Blocker (it stops the others).")]
    [Export] public TriggerRole GroupRole { get; set; } = TriggerRole.Explicit;

    /// <summary>A group of triggers combined by <paramref name="mode"/>.</summary>
    public static TriggerGroup Of(TriggerGroupMode mode, params InputTrigger[] triggers)
    {
        var group = new TriggerGroup { Mode = mode };
        foreach (var trigger in triggers) group.Triggers.Add(trigger);
        return group;
    }

    /// <inheritdoc/>
    public override TriggerRole Role => GroupRole;

    /// <inheritdoc/>
    public override bool ReadsOtherActions
    {
        get
        {
            if (_depth >= MaxDepth) return true;   // holds itself: what it reads cannot be told
            _depth++;
            try
            {
                foreach (var trigger in Triggers ?? new Array<InputTrigger>())
                    if (trigger != null && trigger.ReadsOtherActions) return true;
                return false;
            }
            finally { _depth--; }
        }
    }

    internal override void CollectInputs(List<InputSource> into, HashSet<InputSequence> visiting)
    {
        if (_depth >= MaxDepth) return;
        _depth++;
        try
        {
            foreach (var trigger in Triggers ?? new Array<InputTrigger>())
                trigger?.CollectInputs(into, visiting);
        }
        finally { _depth--; }
    }

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        var triggers = Triggers;
        int count = triggers?.Count ?? 0;
        if (_depth >= MaxDepth) return TriggerPhase.Idle;
        var memories = MemoriesFor(context.Memory, count);
        var box = context.SampleBox;
        bool any = false, allTriggered = true, anyTriggered = false, progress = false;
        _depth++;
        try
        {
            for (int i = 0; i < count; i++)
            {
                var trigger = triggers[i];
                if (trigger == null) continue;
                if (!trigger.Enabled)
                {
                    memories[i].Reset();
                    continue;
                }
                var value = box == null ? context.Value4 : trigger.SupportsFieldTargeting ? box.Value.GetField(trigger.Field) : box.Value.Raw;
                var phase = trigger.Evaluate(new TriggerContext(value, context.Kind, context.Delta, context.Player, memories[i], context.Action, box, context.PairedTapDistance));
                any = true;
                if (phase == TriggerPhase.Triggered) anyTriggered = true;
                else allTriggered = false;
                if (phase != TriggerPhase.Idle) progress = true;
            }
        }
        finally { _depth--; }
        if (!any) return actuated ? TriggerPhase.Triggered : TriggerPhase.Idle;
        bool triggered = Mode == TriggerGroupMode.All ? allTriggered : anyTriggered;
        if (triggered) return TriggerPhase.Triggered;
        return progress ? TriggerPhase.Ongoing : TriggerPhase.Idle;
    }

    // One memory per trigger in the group, kept in the group's own memory (made afresh after a reset or a change in size).
    private static TriggerMemory[] MemoriesFor(TriggerMemory memory, int count)
    {
        if (memory.Custom is TriggerMemory[] memories && memories.Length == count) return memories;
        memories = new TriggerMemory[count];
        for (int i = 0; i < count; i++) memories[i] = new TriggerMemory();
        memory.Custom = memories;
        return memories;
    }
}
