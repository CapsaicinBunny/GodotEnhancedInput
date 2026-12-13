using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Combines the phases of a set of triggers (a binding's or an action's) into one phase:
/// <list type="bullet">
/// <item>A triggered <see cref="TriggerRole.Blocker"/> makes the set <see cref="TriggerPhase.Idle"/>.</item>
/// <item>The explicit side is satisfied when any explicit trigger is triggered, or — when the set has no
/// explicit triggers — when the value is non-zero.</item>
/// <item>The set is <see cref="TriggerPhase.Triggered"/> when the explicit side is satisfied and every
/// <see cref="TriggerRole.Implicit"/> trigger is triggered.</item>
/// <item>Otherwise it is <see cref="TriggerPhase.Ongoing"/> when the explicit side shows progress
/// (an explicit trigger ongoing or triggered, or a non-zero value when there are no explicit triggers)
/// or an implicit trigger is ongoing; else <see cref="TriggerPhase.Idle"/>.</item>
/// </list>
/// An empty set is triggered while the value is non-zero. A disabled trigger (<see cref="InputTrigger.Enabled"/>) is not
/// in the set.
/// </summary>
internal static class TriggerSet
{
    /// <summary>
    /// Evaluates a set for a three-component value, for no user (tests and tools: triggers that read other actions see
    /// neutral values).
    /// </summary>
    public static TriggerPhase Evaluate(IReadOnlyList<InputTrigger> triggers, IReadOnlyList<TriggerMemory> memories, Vector3 value, ActionValueKind kind, double delta)
        => Evaluate(triggers, memories, new Vector4(value.X, value.Y, value.Z, 0f), kind, delta, (InputPlayer)null);

    /// <summary>Evaluates every enabled trigger (no enabled one is skipped, so each keeps its memory current; a disabled one's memory is cleared) and combines them, for no user.</summary>
    public static TriggerPhase Evaluate(IReadOnlyList<InputTrigger> triggers, IReadOnlyList<TriggerMemory> memories, Vector4 value, ActionValueKind kind, double delta, EnhancedInputAction action = null)
        => Evaluate(triggers, memories, value, kind, delta, (InputPlayer)null, action);

    /// <summary>
    /// Evaluates a set for a structured value, for no user: actuation (and the "non-zero" of an empty set) comes from the
    /// value's flags; field-targeted triggers see their <see cref="InputTrigger.Field"/>, the others the primary field.
    /// </summary>
    public static TriggerPhase Evaluate(IReadOnlyList<InputTrigger> triggers, IReadOnlyList<TriggerMemory> memories, in ActionValue sample, double delta, EnhancedInputAction action = null)
        => EvaluateStructured(triggers, memories, new SampleBox { Value = sample }, delta, null, action, null);

    internal static TriggerPhase Evaluate(IReadOnlyList<InputTrigger> triggers, IReadOnlyList<TriggerMemory> memories, Vector3 value, ActionValueKind kind, double delta, InputPlayer player)
        => Evaluate(triggers, memories, new Vector4(value.X, value.Y, value.Z, 0f), kind, delta, player);

    internal static TriggerPhase Evaluate(
        IReadOnlyList<InputTrigger> triggers,
        IReadOnlyList<TriggerMemory> memories,
        Vector4 value,
        ActionValueKind kind,
        double delta,
        InputPlayer player)
        => Evaluate(triggers, memories, value, kind, delta, player, null);

    internal static TriggerPhase Evaluate(
        IReadOnlyList<InputTrigger> triggers,
        IReadOnlyList<TriggerMemory> memories,
        Vector4 value,
        ActionValueKind kind,
        double delta,
        InputPlayer player,
        EnhancedInputAction action)
        => Evaluate(triggers, memories, value, kind, delta, player, action, null);

    internal static TriggerPhase Evaluate(IReadOnlyList<InputTrigger> triggers, IReadOnlyList<TriggerMemory> memories, in ActionValue sample, double delta, InputPlayer player, EnhancedInputAction action = null)
        => EvaluateStructured(triggers, memories, new SampleBox { Value = sample }, delta, player, action, null);

    internal static TriggerPhase EvaluateStructured(
        IReadOnlyList<InputTrigger> triggers,
        IReadOnlyList<TriggerMemory> memories,
        SampleBox box,
        double delta,
        InputPlayer player,
        EnhancedInputAction action,
        TriggerPhase[] phases)
        => Reduce(triggers, memories, default, box.Value.Kind, delta, player, action, box, 0f, phases).Result(box.Value.IsActuated);

    /// <summary>As above, also writing each trigger's own phase into <paramref name="phases"/> (for profiling) when given.</summary>
    internal static TriggerPhase Evaluate(
        IReadOnlyList<InputTrigger> triggers,
        IReadOnlyList<TriggerMemory> memories,
        Vector4 value,
        ActionValueKind kind,
        double delta,
        InputPlayer player,
        EnhancedInputAction action,
        TriggerPhase[] phases,
        float pairedTapDistance = 0f)
        => Reduce(triggers, memories, value, kind, delta, player, action, null, pairedTapDistance, phases).Result(!ActionValue.IsZeroOf(kind, value));

    /// <summary>
    /// The loop every set of triggers shares (a binding's, an action's, a <see cref="TriggerGroup"/>'s): evaluates each
    /// enabled trigger with its memory and adds its phase with its role (a disabled one's memory is cleared, and it adds
    /// nothing). Each trigger sees <paramref name="value"/>, or with a structured <paramref name="box"/> its
    /// <see cref="InputTrigger.Field"/> (field-targeted triggers) or the primary field. Writes each phase into
    /// <paramref name="phases"/> when given. No allocation.
    /// </summary>
    internal static TriggerReduction Reduce(
        IReadOnlyList<InputTrigger> triggers,
        IReadOnlyList<TriggerMemory> memories,
        Vector4 value,
        ActionValueKind kind,
        double delta,
        InputPlayer player,
        EnhancedInputAction action,
        SampleBox box,
        float pairedTapDistance,
        TriggerPhase[] phases)
    {
        int count = triggers?.Count ?? 0;
        var reduction = new TriggerReduction();
        for (int i = 0; i < count; i++)
        {
            var trigger = triggers[i];
            if (trigger == null) continue;
            if (!trigger.Enabled)
            {
                Skip(memories, phases, i);
                continue;
            }
            bool targets = false;
            if (box != null && !GuardedMembers.TrySupportsFieldTargeting(trigger, player, action, out targets))
            {
                memories[i].Reset();
                reduction.Add(TriggerRole.Blocker, TriggerPhase.Triggered);   // a trigger that threw: the set fails closed
                continue;
            }
            var input = box == null ? value : targets ? box.Value.GetField(trigger.Field) : box.Value.Raw;
            var phase = trigger.Evaluate(new TriggerContext(input, kind, delta, player, memories[i], action, box, pairedTapDistance));
            if (phases != null) phases[i] = phase;
            if (memories[i].Faulted)
            {
                memories[i].Faulted = false;
                reduction.Add(TriggerRole.Blocker, TriggerPhase.Triggered);   // a trigger that threw: the set fails closed
                continue;
            }
            if (!GuardedMembers.TryRole(trigger, player, action, out var role))
            {
                reduction.Add(TriggerRole.Blocker, TriggerPhase.Triggered);   // a trigger whose role threw: the set fails closed
                continue;
            }
            reduction.Add(role, phase);
        }
        return reduction;
    }

    /// <summary>
    /// Marks each trigger of a set (and of the groups in it, at any depth) as already actuated where the value it sees
    /// actuates it: by its own threshold for a numeric <paramref name="value"/> (and its <paramref name="magnitude"/>, with
    /// the trigger's own edges primed too: <see cref="InputTrigger.PrimeHeld"/>), or as a structured sample's flags say
    /// (<paramref name="sampleActuated"/>). For input held all along while its binding was hidden (see InputPlayer.PrimeResumed).
    /// </summary>
    internal static void Prime(IList<InputTrigger> triggers, IReadOnlyList<TriggerMemory> memories, Vector4 value, float magnitude, bool? sampleActuated)
    {
        if (triggers == null || memories == null) return;
        for (int i = 0; i < triggers.Count && i < memories.Count; i++)
        {
            if (triggers[i] is not { } trigger || memories[i] is not { } memory) continue;
            memory.WasActuated = sampleActuated ?? trigger.IsActuated(magnitude);
            if (sampleActuated == null) trigger.PrimeHeld(memory, value, magnitude);
            if (trigger is TriggerGroup group) group.Prime(memory, value, magnitude, sampleActuated);
        }
    }

    // A disabled trigger is not in the set: it adds no phase, and its memory starts afresh when it is enabled again.
    private static void Skip(IReadOnlyList<TriggerMemory> memories, TriggerPhase[] phases, int i)
    {
        memories[i]?.Reset();
        if (phases != null) phases[i] = TriggerPhase.Idle;
    }
}

/// <summary>
/// The trigger role rules in one place (see <see cref="TriggerSet"/>): add each trigger's phase with its role, then
/// <see cref="Result"/> combines them. Used for bindings and actions, numbers and structured samples alike, and by macro
/// Trigger steps through <see cref="TriggerSet"/>.
/// </summary>
internal struct TriggerReduction
{
    private bool _any, _hasExplicit, _explicitTriggered, _explicitMissing, _explicitProgress, _implicitMissing, _implicitOngoing, _blocked;

    /// <summary>Whether any phase was added (false: the set acts as an empty one).</summary>
    public readonly bool Any => _any;

    /// <summary>One trigger's phase, with its role.</summary>
    public void Add(TriggerRole role, TriggerPhase phase)
    {
        _any = true;
        switch (role)
        {
            case TriggerRole.Explicit:
                _hasExplicit = true;
                if (phase == TriggerPhase.Triggered) _explicitTriggered = true;
                else _explicitMissing = true;
                if (phase != TriggerPhase.Idle) _explicitProgress = true;
                break;
            case TriggerRole.Implicit:
                if (phase != TriggerPhase.Triggered) _implicitMissing = true;
                if (phase == TriggerPhase.Ongoing) _implicitOngoing = true;
                break;
            case TriggerRole.Blocker:
                if (phase == TriggerPhase.Triggered) _blocked = true;
                break;
        }
    }

    /// <summary>
    /// The set's phase. <paramref name="actuated"/> (the value is non-zero, or a structured sample is actuated) stands
    /// in for the explicit side when there are no explicit triggers, and decides an empty set. With
    /// <paramref name="everyExplicit"/> (a <see cref="TriggerGroup"/> in <see cref="TriggerGroupMode.All"/>) the explicit
    /// side needs every explicit trigger triggered, not one.
    /// </summary>
    public readonly TriggerPhase Result(bool actuated, bool everyExplicit = false)
    {
        if (!_any) return actuated ? TriggerPhase.Triggered : TriggerPhase.Idle;
        if (_blocked) return TriggerPhase.Idle;
        bool explicitSatisfied = _hasExplicit ? everyExplicit ? !_explicitMissing : _explicitTriggered : actuated;
        bool explicitProgress = _hasExplicit ? _explicitProgress : actuated;
        if (explicitSatisfied && !_implicitMissing) return TriggerPhase.Triggered;
        if (explicitProgress || _implicitOngoing) return TriggerPhase.Ongoing;
        return TriggerPhase.Idle;
    }
}
