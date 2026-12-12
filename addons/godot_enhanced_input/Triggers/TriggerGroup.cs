using System;
using System.Collections.Generic;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>How a <see cref="TriggerGroup"/> treats the explicit triggers in it.</summary>
public enum TriggerGroupMode
{
    /// <summary>Every explicit trigger in it must be triggered (held long enough <em>and</em> pointing up).</summary>
    All = 0,

    /// <summary>One explicit trigger in it is enough (a hold <em>or</em> a double tap), as in any set of triggers.</summary>
    Any = 1,
}

/// <summary>
/// A set of triggers inside a set: its triggers combine as a binding's do (see <see cref="TriggerSet"/>: a triggered
/// blocker makes it idle, every implicit trigger must be triggered), except that with <see cref="TriggerGroupMode.All"/>
/// the explicit side needs every explicit trigger, not one. A binding's own set fires on any of its explicit triggers,
/// so a Hold and a Direction there fire on either; in an All group they need both. The group's result then counts in
/// the set it is in as <see cref="GroupRole"/>.
/// <para>
/// A group with no enabled trigger acts as an empty set: triggered while its value is non-zero (a blocker group then
/// never blocks). Groups nest, and each
/// trigger in them keeps its own memory. A group met again inside itself, directly or through others, is idle there
/// (the validator reports it). A Tap that is a binding's only trigger pairs with a double tap by pointer position inside a
/// group as outside one (decided when the plan is made: refresh bindings after adding or removing triggers in a Tap's
/// group), and a chord inside a group shows in prompts ("Shift + Space"), unless the group is a blocker; the profiler
/// shows the group's phase only.
/// </para>
/// </summary>
[Tool]
[BuiltInStage]
public partial class TriggerGroup : InputTrigger
{
    // The groups being evaluated or walked on this thread, innermost last: meeting one again is a cycle, cut at once.
    [ThreadStatic] private static List<TriggerGroup> _active;
    private bool _warnedCycle;
    private Array<InputTrigger> _triggers = new();

    /// <summary>The triggers combined, each with its own memory.</summary>
    [Help("The triggers to combine, with their own roles: a blocker blocks the group, an implicit trigger is required.")]
    [Export]
    public Array<InputTrigger> Triggers
    {
        get => _triggers;
        set
        {
            _triggers = value ?? new();
            InputPlayer.ChordResourceEdited();   // the chords it holds
        }
    }

    /// <summary>Whether the explicit triggers in the group are all needed or one is enough.</summary>
    [Help("All: every explicit trigger in the group must fire (held long enough and pointing up). Any: one is enough.")]
    [Export]
    public TriggerGroupMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value) return;
            _mode = value;
            InputPlayer.ChordResourceEdited();
        }
    }

    private TriggerGroupMode _mode = TriggerGroupMode.All;

    /// <summary>How the group counts in the set it is in (a binding's or an action's triggers, or an outer group).</summary>
    [Help("How the group counts among the other triggers: Explicit (as one explicit trigger of the set it is in), Implicit (it must fire), or Blocker (it stops the others).")]
    [Export]
    public TriggerRole GroupRole
    {
        get => _groupRole;
        set
        {
            if (_groupRole == value) return;
            _groupRole = value;
            InputPlayer.ChordResourceEdited();   // a chord inside a blocker group is not shown
        }
    }

    private TriggerRole _groupRole = TriggerRole.Explicit;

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
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        // The group has no threshold of its own: its triggers have theirs, and an empty group goes by a non-zero value.
        var name = property["name"].AsString();
        if (name == nameof(ActuationThreshold) || name == nameof(ReleaseThreshold))
            property["usage"] = (int)PropertyUsageFlags.NoEditor;
    }

    /// <inheritdoc/>
    public override bool ReadsOtherActions
    {
        get
        {
            if (BuiltInTypes.MayReadOtherActions(this)) return true;   // a project's subclass: what it reads is not known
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
    /// neither a disabled trigger nor what a disabled group holds; with <paramref name="skipBlockerGroups"/>, not what a
    /// blocker group holds). The groups themselves are left out.
    /// </summary>
    internal static IEnumerable<InputTrigger> Leaves(IEnumerable<InputTrigger> triggers, bool enabledOnly = false, bool skipBlockerGroups = false)
        => Leaves(triggers, enabledOnly, skipBlockerGroups, new HashSet<TriggerGroup>());

    private static IEnumerable<InputTrigger> Leaves(IEnumerable<InputTrigger> triggers, bool enabledOnly, bool skipBlockerGroups, HashSet<TriggerGroup> seen)
    {
        if (triggers == null) yield break;
        foreach (var trigger in triggers)
        {
            if (trigger == null || (enabledOnly && !trigger.Enabled)) continue;
            if (trigger is TriggerGroup group)
            {
                if ((skipBlockerGroups && group.GroupRole == TriggerRole.Blocker) || !seen.Add(group)) continue;
                foreach (var inner in Leaves(group.Triggers, enabledOnly, skipBlockerGroups, seen)) yield return inner;
            }
            else yield return trigger;
        }
    }

    /// <inheritdoc/>
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
    {
        // An empty group is an empty set: it goes by whether the value is non-zero, not by the group's own threshold.
        bool nonZero = context.IsStructured ? context.Sample.IsActuated : !ActionValue.IsZeroOf(context.Kind, context.Value4);
        if (!Enter())
        {
            // Met again inside itself: idle there (the validator reports the cycle; warn once for one made in code).
            if (!_warnedCycle)
            {
                _warnedCycle = true;
                GD.PushWarning($"[GodotEnhancedInput] A trigger group holds itself, directly or through others: it stays idle there ({ResourcePath}).");
            }
            return TriggerPhase.Idle;
        }
        try
        {
            var triggers = Triggers;
            int count = triggers?.Count ?? 0;
            var memories = GroupMemory.Of(context.Memory).For(triggers, count);
            var box = context.SampleBox;
            var reduction = new TriggerReduction();
            bool any = false;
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
                reduction.Add(trigger.Role, phase);
                any = true;
            }
            // A blocker group with nothing enabled has nothing to block on: it never blocks.
            if (!any && GroupRole == TriggerRole.Blocker) return TriggerPhase.Idle;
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

    /// <summary>The triggers in a group and their memories as of the group's latest evaluation (false before the first).</summary>
    internal static bool TryGetChildren(TriggerMemory memory, out InputTrigger[] triggers, out TriggerMemory[] memories)
    {
        if (memory?.Custom is GroupMemory group)
        {
            triggers = group.Owners;
            memories = group.Memories;
            return true;
        }
        triggers = null;
        memories = null;
        return false;
    }

    // The memories of the triggers in a group, kept in the group's own memory: one per slot, never shared by two slots
    // (the same trigger resource can sit in two). When the slots change, each old memory goes to at most one slot holding
    // the same trigger, in order, so an inserted, removed or moved trigger keeps its own and its neighbours keep theirs.
    private sealed class GroupMemory
    {
        private InputTrigger[] _owners = System.Array.Empty<InputTrigger>();
        private TriggerMemory[] _memories = System.Array.Empty<TriggerMemory>();

        public InputTrigger[] Owners => _owners;
        public TriggerMemory[] Memories => _memories;

        public static GroupMemory Of(TriggerMemory memory)
        {
            if (memory.Custom is GroupMemory group) return group;
            group = new GroupMemory();
            memory.Custom = group;
            return group;
        }

        public TriggerMemory[] For(Array<InputTrigger> triggers, int count)
        {
            if (Unchanged(triggers, count)) return _memories;
            var owners = new InputTrigger[count];
            var memories = new TriggerMemory[count];
            var taken = new bool[_owners.Length];
            for (int i = 0; i < count; i++)
            {
                var trigger = owners[i] = triggers[i];
                int old = -1;
                if (trigger != null)
                    for (int j = 0; j < _owners.Length; j++)
                        if (!taken[j] && ReferenceEquals(_owners[j], trigger)) { old = j; break; }
                if (old >= 0) taken[old] = true;
                memories[i] = old >= 0 ? _memories[old] : new TriggerMemory();
            }
            _owners = owners;
            _memories = memories;
            return _memories;
        }

        // The steady case, every tick: the same triggers in the same slots (no allocation).
        private bool Unchanged(Array<InputTrigger> triggers, int count)
        {
            if (_owners.Length != count) return false;
            for (int i = 0; i < count; i++)
                if (!ReferenceEquals(_owners[i], triggers[i])) return false;
            return true;
        }
    }
}
