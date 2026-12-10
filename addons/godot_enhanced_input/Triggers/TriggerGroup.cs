using System;
using System.Collections.Generic;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>How a <see cref="TriggerGroup"/> treats the explicit triggers in it.</summary>
public enum TriggerGroupMode
{
    /// <summary>Every explicit trigger in it must be triggered (held long enough <em>and</em> pointing up).</summary>
    All,

    /// <summary>One explicit trigger in it is enough (a hold <em>or</em> a double tap), as in any set of triggers.</summary>
    Any,
}

/// <summary>
/// A set of triggers inside a set: its triggers combine as a binding's do (see <see cref="TriggerSet"/>: a triggered
/// blocker makes it idle, every implicit trigger must be triggered), except that with <see cref="TriggerGroupMode.All"/>
/// the explicit side needs every explicit trigger, not one. A binding's own set fires on any of its explicit triggers,
/// so a Hold and a Direction there fire on either; in an All group they need both. The group's result then counts in
/// the set it is in as <see cref="GroupRole"/>.
/// <para>
/// A group with no enabled trigger acts as an empty set: triggered while its value is non-zero. Groups nest, and each
/// trigger in them keeps its own memory. A group met again inside itself, directly or through others, is idle there
/// (the validator reports it). Inside a group a Tap is not paired by pointer position, a chord's condition gives no
/// prompt glyph, and the profiler shows the group's phase only.
/// </para>
/// </summary>
[Tool]
public partial class TriggerGroup : InputTrigger
{
    // The groups being evaluated or walked on this thread, innermost last: meeting one again is a cycle, cut at once.
    [ThreadStatic] private static List<TriggerGroup> _active;

    /// <summary>The triggers combined, each with its own memory.</summary>
    [Help("The triggers to combine, with their own roles: a blocker blocks the group, an implicit trigger is required.")]
    [Export] public Array<InputTrigger> Triggers { get; set; } = new();

    /// <summary>Whether the explicit triggers in the group are all needed or one is enough.</summary>
    [Help("All: every explicit trigger in the group must fire (held long enough and pointing up). Any: one is enough.")]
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
            if (!Enter()) return false;   // inside itself: what it reads is already being asked
            try
            {
                var triggers = Triggers;
                if (triggers != null)
                    foreach (var trigger in triggers)
                        if (trigger != null && trigger.ReadsOtherActions) return true;
                return false;
            }
            finally { Leave(); }
        }
    }

    internal override void CollectInputs(List<InputSource> into, HashSet<InputSequence> visiting)
    {
        if (!Enter()) return;
        try
        {
            var triggers = Triggers;
            if (triggers != null)
                foreach (var trigger in triggers)
                    trigger?.CollectInputs(into, visiting);
        }
        finally { Leave(); }
    }

    /// <summary>
    /// The triggers of a list and of the groups in it, at any depth (each group once; with <paramref name="enabledOnly"/>,
    /// neither a disabled trigger nor what a disabled group holds). The groups themselves are left out.
    /// </summary>
    internal static IEnumerable<InputTrigger> Leaves(IEnumerable<InputTrigger> triggers, bool enabledOnly = false)
        => Leaves(triggers, enabledOnly, new HashSet<TriggerGroup>());

    private static IEnumerable<InputTrigger> Leaves(IEnumerable<InputTrigger> triggers, bool enabledOnly, HashSet<TriggerGroup> seen)
    {
        if (triggers == null) yield break;
        foreach (var trigger in triggers)
        {
            if (trigger == null || (enabledOnly && !trigger.Enabled)) continue;
            if (trigger is TriggerGroup group)
            {
                if (!seen.Add(group)) continue;
                foreach (var inner in Leaves(group.Triggers, enabledOnly, seen)) yield return inner;
            }
            else yield return trigger;
        }
    }

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        // An empty group is an empty set: it goes by whether the value is non-zero, not by the group's own threshold.
        bool nonZero = context.IsStructured ? context.Sample.IsActuated : !ActionValue.IsZeroOf(context.Kind, context.Value4);
        if (!Enter()) return TriggerPhase.Idle;   // met again inside itself
        try
        {
            var triggers = Triggers;
            int count = triggers?.Count ?? 0;
            var memories = GroupMemory.Of(context.Memory).For(triggers, count);
            var box = context.SampleBox;
            var reduction = new TriggerReduction();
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
                var phase = trigger.Evaluate(new TriggerContext(value, context.Kind, context.Delta, context.Player, memories[i], context.Action, box));
                reduction.Add(trigger.Role, phase);
            }
            return reduction.Result(nonZero, everyExplicit: Mode == TriggerGroupMode.All);
        }
        finally { Leave(); }
    }

    private bool Enter()
    {
        var active = _active ??= new List<TriggerGroup>();
        for (int i = 0; i < active.Count; i++)
            if (ReferenceEquals(active[i], this)) return false;
        active.Add(this);
        return true;
    }

    private static void Leave() => _active.RemoveAt(_active.Count - 1);

    // The memories of the triggers in a group, kept in the group's own memory: one per slot, made afresh when the slot's
    // trigger is another one (so a replaced trigger never gets the old one's memory, and its neighbours keep theirs).
    private sealed class GroupMemory
    {
        private InputTrigger[] _owners = System.Array.Empty<InputTrigger>();
        private TriggerMemory[] _memories = System.Array.Empty<TriggerMemory>();

        public static GroupMemory Of(TriggerMemory memory)
        {
            if (memory.Custom is GroupMemory group) return group;
            group = new GroupMemory();
            memory.Custom = group;
            return group;
        }

        public TriggerMemory[] For(Array<InputTrigger> triggers, int count)
        {
            if (_memories.Length != count)
            {
                var owners = new InputTrigger[count];
                var memories = new TriggerMemory[count];
                for (int i = 0; i < count; i++)
                {
                    owners[i] = triggers[i];
                    int old = System.Array.IndexOf(_owners, owners[i]);
                    memories[i] = old >= 0 && owners[i] != null ? _memories[old] : new TriggerMemory();
                }
                _owners = owners;
                _memories = memories;
                return _memories;
            }
            for (int i = 0; i < count; i++)
            {
                var trigger = triggers[i];
                if (ReferenceEquals(_owners[i], trigger)) continue;
                _owners[i] = trigger;
                _memories[i] = new TriggerMemory();
            }
            return _memories;
        }
    }
}
