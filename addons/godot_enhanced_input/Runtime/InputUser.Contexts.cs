using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

// Configuration, contexts and scopes (api-proposal.md §2.3): contexts are held, holds are counted, a handle releases
// its own hold. The operations that end an activation for every holder say so in their names: ForceRemoveContext,
// ForceSwitchContext and ClearAllContexts.
public sealed partial class InputUser
{
    /// <summary>Raised when the user's active contexts changed: one event for a push, a removal, a switch or a load.</summary>
    [Signal] public delegate void ContextsChangedEventHandler();

    /// <summary>The configuration the user loaded (read-only: <see cref="LoadConfiguration"/> changes it). Kept after close.</summary>
    [IgnoreMember]
    public EnhancedInputConfig Configuration => Live?.Configuration;

    /// <summary>
    /// Loads a configuration: its contexts become known for lookups and rebinding, its control schemes the user's
    /// control schemes, and, unless <paramref name="activateStartupContexts"/> is off, its startup contexts are held by the
    /// configuration. Loading another configuration releases those holds and only those; contexts the game pushed
    /// stay as long as the new configuration still contains them (a context it does not contain is removed).
    /// </summary>
    [IgnoreMember]
    [UserChange]
    public void LoadConfiguration(EnhancedInputConfig config, bool activateStartupContexts = true)
    {
        var runtime = Changing();
        var state = Live;
        var before = new HashSet<EnhancedInputMappingContext>(runtime.GetContexts());
        // The startup contexts the new configuration holds: a hold it already has on one of them is kept, so reloading
        // the same configuration changes nothing (no activation is restarted, no buffered press forgotten).
        var startup = new List<EnhancedInputMappingContext>();
        if (config != null && activateStartupContexts)
            foreach (var context in config.StartupContexts)
                if (context != null && !startup.Contains(context)) startup.Add(context);
        var kept = new List<ContextHandle>();
        foreach (var hold in state.ConfigurationHolds)
        {
            if (hold.IsActive && startup.Contains(hold.Context) && !kept.Exists(k => k.Context == hold.Context)) kept.Add(hold);
            else hold.ReleaseHold();
        }
        state.ConfigurationHolds.Clear();
        state.ConfigurationHolds.AddRange(kept);
        var previous = state.Configuration;
        if (previous != null && config != previous)
            foreach (var context in runtime.GetContexts())
                if (!Contains(config, context)) runtime.ForceRemoveContext(context);
        state.Configuration = config;
        runtime.LoadConfiguration(config, activateStartupContexts: false);
        foreach (var context in startup)
            if (!kept.Exists(k => k.Context == context))
                state.ConfigurationHolds.Add(runtime.PushContext(context, context.DefaultPriority));
        if (!before.SetEquals(runtime.GetContexts())) state.RaiseContextsChanged();
    }

    [IgnoreMember]
    private static bool Contains(EnhancedInputConfig config, EnhancedInputMappingContext context)
        => config != null && (config.Contexts.Contains(context) || config.StartupContexts.Contains(context));

    /// <summary>
    /// A context by id or name: among the active contexts, then the configuration's; an exact id (or former id) first,
    /// then a name. Null when there is none.
    /// </summary>
    /// <exception cref="ArgumentException">The name matches several different contexts.</exception>
    [IgnoreMember]
    public EnhancedInputMappingContext FindContext(string idOrName)
    {
        if (string.IsNullOrEmpty(idOrName)) return null;
        var candidates = new List<EnhancedInputMappingContext>();
        if (Live?.Runtime is { } runtime) candidates.AddRange(runtime.GetContexts());
        if (Configuration is { } config)
        {
            foreach (var context in config.StartupContexts) candidates.Add(context);
            foreach (var context in config.Contexts) candidates.Add(context);
        }
        return Lookup(candidates, idOrName, c => c?.Id, c => c?.FormerIds, c => c?.Name, "context");
    }

    /// <summary>
    /// An action by id or name: among the actions of the active contexts (as the user's layout and profile bind them),
    /// then the configuration's; an exact id (or former id) first, then a name. Null when there is none.
    /// </summary>
    /// <exception cref="ArgumentException">The name matches several different actions.</exception>
    [IgnoreMember]
    public EnhancedInputAction FindAction(string idOrName)
    {
        if (string.IsNullOrEmpty(idOrName)) return null;
        if (Live?.Runtime is { } runtime)
        {
            // The runtime's index of the effective bindings and the configuration: no scan, no allocation.
            var found = runtime.FindActionStrict(idOrName, out bool ambiguous);
            if (ambiguous) throw new ArgumentException($"\"{idOrName}\" names more than one action: use its id.", nameof(idOrName));
            return found;
        }
        var candidates = new List<EnhancedInputAction>();   // a closed user: its configuration only
        if (Configuration is { } config)
            foreach (var action in config.Actions) candidates.Add(action);
        return Lookup(candidates, idOrName, a => a?.Id, a => a?.FormerIds, a => a?.Name, "action");
    }

    // The user's lookup rules (api-proposal.md §2.3), over any set of candidates: an exact id anywhere first, then a
    // former id, then a name, which is ambiguous (ArgumentException) when it names two different ones. Also used by
    // InputFrameSnapshot over its own actions.
    internal static T Lookup<T>(List<T> candidates, string idOrName, Func<T, string> id, Func<T, string[]> former,
                               Func<T, string> name, string what) where T : class
    {
        foreach (var item in candidates)
            if (item != null && id(item) == idOrName) return item;
        foreach (var item in candidates)
            if (item != null && former(item) is { } formers && Array.IndexOf(formers, idOrName) >= 0) return item;
        T found = null;
        foreach (var item in candidates)
        {
            if (item == null || name(item) != idOrName) continue;
            if (found != null && !ReferenceEquals(found, item))
                throw new ArgumentException($"\"{idOrName}\" names more than one {what}: use its id.", nameof(idOrName));
            found = item;
        }
        return found;
    }

    /// <summary>
    /// Holds a context: activates it (without a priority, at its <see cref="EnhancedInputMappingContext.DefaultPriority"/>),
    /// or adds a hold on its activation if it is active already. An activation is shared, so joining one keeps its
    /// priority and options: when the ones asked for differ, the handle's <see cref="ContextHandle.Conflict"/> says
    /// which (<see cref="SetContextPriority"/> changes the shared priority explicitly). A priority or options left out
    /// (null) ask for nothing; options given ask for exactly those, so <c>new ContextOptions()</c> asks for the defaults
    /// and conflicts with an activation that ignores held sources. The context stays active until every hold is
    /// released. Changes made from a callback apply for the rest of the tick.
    /// </summary>
    /// <exception cref="ArgumentNullException">No context.</exception>
    [ScriptBind("push_context", "push_context_at")]
    public ContextHandle PushContext(EnhancedInputMappingContext context, int? priority = null, ContextOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var runtime = Changing();
        bool added = !runtime.HasContext(context);
        var handle = runtime.PushContext(context, priority, options);
        if (added) Live.RaiseContextsChanged();
        return handle;
    }

    /// <summary>Holds a context found by id or name (see <see cref="FindContext"/>).</summary>
    /// <exception cref="ArgumentException">No such context, or a name that matches several.</exception>
    [ScriptIgnore("scripts pass the context, its id or its name to push_context")]
    public ContextHandle PushContext(string idOrName, int? priority = null, ContextOptions? options = null)
    {
        ThrowIfNotOpen();
        var context = FindContext(idOrName) ?? throw new ArgumentException($"No context \"{idOrName}\" is active or in the configuration.", nameof(idOrName));
        return PushContext(context, priority, options);
    }

    /// <summary>
    /// Releases <paramref name="from"/>'s hold and holds <paramref name="to"/> in one change: no step sees both or
    /// neither. If other holds keep the old context active, it stays. Returns the new hold.
    /// </summary>
    /// <exception cref="ArgumentNullException">No handle or no context.</exception>
    /// <exception cref="ArgumentException">A handle of another user, or of a closed user.</exception>
    [ScriptBind("switch_context", "switch_context_at")]
    public ContextHandle SwitchContext(ContextHandle from, EnhancedInputMappingContext to, int? priority = null, ContextOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        var runtime = Changing();
        if (!IsInstanceValid(from)) throw new ObjectDisposedException(nameof(ContextHandle), "The handle was disposed (which released its hold).");
        if (from.Owner != Live) throw new ArgumentException("The handle belongs to another user (or to a player).", nameof(from));
        bool changed = from.ReleaseHold();
        changed |= !runtime.HasContext(to);
        var handle = runtime.PushContext(to, priority, options);
        if (changed) Live.RaiseContextsChanged();
        return handle;
    }

    /// <summary>
    /// Ends <paramref name="from"/>'s activation for every holder, whoever pushed it, and holds <paramref name="to"/>
    /// in one change. A forceful operation, for resets and tools: to replace only your own hold, use
    /// <see cref="SwitchContext(ContextHandle, EnhancedInputMappingContext, int?, ContextOptions?)"/>. Returns the new hold.
    /// <para>
    /// With <paramref name="from"/> and <paramref name="to"/> the same context it restarts it: every hold on it ends (each
    /// handle reports <c>IsActive == false</c>, its actions are cut off as by <see cref="ForceRemoveContext"/>), and a new
    /// activation starts with the priority and options given (the context's defaults without them), held by the handle
    /// returned alone.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentNullException">No context.</exception>
    [ScriptBind("force_switch_context", "force_switch_context_at")]
    public ContextHandle ForceSwitchContext(EnhancedInputMappingContext from, EnhancedInputMappingContext to, int? priority = null, ContextOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        var runtime = Changing();
        bool changed = runtime.ForceRemoveContext(from);
        changed |= !runtime.HasContext(to);
        var handle = runtime.PushContext(to, priority, options);
        if (changed) Live.RaiseContextsChanged();
        return handle;
    }

    /// <summary>
    /// Ends a context's activation for every holder, whoever pushed it (their handles report <c>IsActive == false</c>).
    /// False when it was not active. A forceful operation, for resets and tools: to end only your own hold, release the
    /// <see cref="ContextHandle"/> or the <see cref="InputScope"/> that keeps it.
    /// </summary>
    /// <exception cref="ArgumentNullException">No context.</exception>
    [IgnoreMember]
    public bool ForceRemoveContext(EnhancedInputMappingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        bool removed = Changing().ForceRemoveContext(context);
        if (removed) Live.RaiseContextsChanged();
        return removed;
    }

    /// <summary>
    /// Ends every context's activation, for every holder, whoever pushed it. A forceful operation (a reset, a return to the
    /// title screen): to end only your own holds, release their handles or the <see cref="InputScope"/> that keeps them.
    /// </summary>
    [IgnoreMember]
    [UserChange]
    public void ClearAllContexts()
    {
        var runtime = Changing();
        bool any = runtime.GetContexts().Count > 0;
        runtime.ClearAllContexts();
        if (any) Live.RaiseContextsChanged();
    }

    /// <summary>
    /// Changes the priority of an active context's shared activation, for every holder (the explicit way to settle a
    /// <see cref="ContextConflict.Priority"/>). Takes effect at the next tick (from a callback, at the next step), like
    /// any context change. False when the context is not active. A handle's <see cref="ContextHandle.Conflict"/> is what
    /// its push got and keeps reporting it: settling the priority this way does not change it.
    /// </summary>
    /// <exception cref="ArgumentNullException">No context.</exception>
    [IgnoreMember]
    [ScriptBind("set_context_priority", Via = "ScriptSetContextPriority")]
    public bool SetContextPriority(EnhancedInputMappingContext context, int priority)
    {
        ArgumentNullException.ThrowIfNull(context);
        var runtime = Changing();
        if (runtime.GetContextPriority(context) is not { } current) return false;
        if (current == priority) return true;
        runtime.SetContextPriority(context, priority);
        Live.RaiseContextsChanged();
        return true;
    }

    /// <summary>The active contexts, highest priority first (ties: the latest first). Empty once closed (while closing, as they were).</summary>
    public IReadOnlyList<EnhancedInputMappingContext> Contexts
        => Live?.Runtime is { } runtime ? runtime.GetContexts() : Array.Empty<EnhancedInputMappingContext>();

    /// <summary>The priority of an active context, or null.</summary>
    [ScriptBind("get_context_priority", Via = "ScriptGetContextPriority")]
    public int? GetContextPriority(EnhancedInputMappingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Live?.Runtime?.GetContextPriority(context);
    }

    /// <summary>
    /// A set of subscriptions and context holds released together (<see cref="InputScope.Release"/>), and when
    /// <paramref name="owner"/> leaves the tree. Closing the user releases it.
    /// </summary>
    [IgnoreMember]
    public InputScope CreateScope(Node owner = null)
    {
        var scope = Changing().CreateScope(owner);
        Live.Scopes.Add(scope);
        return scope;
    }

    /// <summary>
    /// The user compiles its bindings again at the next tick. Needed only after editing, in place, a condition, sequence,
    /// trigger group's list or curve an active binding uses: edits to bindings, their sources, modifier and trigger
    /// lists and contexts are seen on their own (docs/ownership.md).
    /// </summary>
    [IgnoreMember]
    [UserChange]
    public void RefreshBindings() => Changing().RefreshBindings();
}
