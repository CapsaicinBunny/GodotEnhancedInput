using System.Collections.Generic;

namespace GodotEnhancedInput;

// What an InputUser reads through its runtime (api-proposal.md §2.3, §2.5): snapshots of the latest tick, and the
// subscriptions it ends when it closes. Internal: the runtime is not part of the user's API.
internal partial class InputPlayer
{
    /// <summary>An immutable copy of an action's state, with the counts and event log of the latest tick.</summary>
    internal ActionSnapshot SnapshotOf(EnhancedInputAction action)
    {
        // A retired state (an action no active context binds) still answers: its history is kept while the action is.
        if (action == null || !TryPeekState(action, out var state))
            return new ActionSnapshot(action, ActionFacts.None(action), ActionEvents.None, InputEdges.None, 0, 0, null, default);
        bool latest = state.LastTick == _tick;
        var facts = FactsOf(state);
        return new ActionSnapshot(action, facts,
            latest ? state.Events : ActionEvents.None,
            latest ? state.InputEdges : InputEdges.None,
            latest ? state.TickPresses : 0,
            latest ? state.TickReleases : 0,
            state.LogTick == _tick ? state.TickLog : null,
            facts.Provenance);
    }

    /// <summary>A snapshot of every action the runtime holds a state for.</summary>
    internal List<ActionSnapshot> AllSnapshots()
    {
        var all = new List<ActionSnapshot>(_states.Count);
        foreach (var state in GetAllStates()) all.Add(SnapshotOf(state.Action));
        return all;
    }

    /// <summary>The value facts of an action, without looking up where its input came from (the hot read path).</summary>
    internal ActionFacts ValueFactsOf(EnhancedInputAction action)
        => action != null && TryPeekState(action, out var state) ? new ActionFacts(state, null) : ActionFacts.None(action);

    /// <summary>
    /// The devices a user's route gives it (claimed, connected or not, and those its filter selects), kept by the host;
    /// null for a player, whose devices are found by ownership.
    /// </summary>
    internal List<InputDeviceInfo> UserOwnedDevices;

    /// <summary>A user's explicit owner: a binding address, the injected input, or none.</summary>
    internal void SetExplicitOwner(EnhancedInputAction action, BindingAddress address, bool injection)
    {
        var state = GetOrCreateState(action);
        state.ExplicitOwner = null;
        state.ExplicitOwnerAddress = address;
        state.ExplicitOwnerIsInjection = injection;
        state.InvalidatePublishedFacts();
    }

    /// <summary>A user's explicit owner of an action, as a value.</summary>
    internal ExplicitOwner ExplicitOwnerOf(EnhancedInputAction action)
    {
        if (action == null || !TryPeekState(action, out var state)) return default;
        if (state.ExplicitOwnerIsInjection) return ExplicitOwner.Injection;
        return state.ExplicitOwnerAddress.IsValid ? ExplicitOwner.Of(state.ExplicitOwnerAddress) : default;
    }

    /// <summary>Ends every subscription (a user closing): none is called again, and script callables are let go at once.</summary>
    [Godot.IgnoreMember]
    internal void ReleaseAllSubscriptions()
    {
        foreach (var list in _subscriptions.Values)
            foreach (var subscription in list)
            {
                subscription.Active = false;
                subscription.EndScriptCallable();
            }
        _subscriptions.Clear();
    }

    /// <summary>A subscription whose callback is a GDScript callable (see <see cref="ActionSubscription.ForScript"/>).</summary>
    [Godot.IgnoreMember]
    internal ActionSubscription BindScript(EnhancedInputAction action, ActionEvents events, Godot.Variant callable, bool withArgs)
    {
        var subscription = ActionSubscription.ForScript(this, action, events, callable, withArgs);
        if (!_subscriptions.TryGetValue(action, out var list))
            _subscriptions[action] = list = new List<ActionSubscription>();
        list.Add(subscription);
        return subscription;
    }
}
