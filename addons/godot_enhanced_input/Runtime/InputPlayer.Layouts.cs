using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Alternate binding layouts (<see cref="InputBindingLayout"/>): which one the player uses, and resolving bindings through it.</summary>
internal partial class InputPlayer
{
    /// <summary>Emitted when the player switches layouts (the new layout's id; empty for the base bindings).</summary>
    [Signal] public delegate void LayoutChangedEventHandler(string layoutId);

    [IgnoreMember]
    private InputBindingLayout _layout;
    [IgnoreMember]
    private long _layoutSignature;

    /// <summary>
    /// The binding layout the player uses, or null for the base bindings (the default layout). Setting it is
    /// <see cref="SetLayout(InputBindingLayout)"/>.
    /// </summary>
    [IgnoreMember]
    public InputBindingLayout Layout
    {
        get => _layout;
        set => SetLayout(value);
    }

    /// <summary>The id of the layout the player uses (empty: the base bindings).</summary>
    [IgnoreMember]
    public string LayoutId => _layout?.Id ?? string.Empty;

    /// <summary>
    /// Switches to a layout of the loaded configuration by id or display name (empty or null: the base
    /// bindings). False, and nothing changes, when the configuration has no such layout.
    /// </summary>
    [IgnoreMember]
    public bool SetLayout(string idOrName)
    {
        if (string.IsNullOrEmpty(idOrName))
        {
            SetLayout((InputBindingLayout)null);
            return true;
        }
        var layout = Configuration?.FindLayout(idOrName);
        if (layout == null) return false;
        SetLayout(layout);
        return true;
    }

    /// <summary>
    /// Switches to a layout (null: the base bindings). The active contexts stay active; their bindings are compiled
    /// again once, before the next tick. A binding whose input, modifiers and triggers are the same in both layouts
    /// keeps its state (a hold under way goes on); one that changed starts afresh, ending as
    /// <see cref="InputEndReason.LayoutChanged"/>. The player's own rebinds still apply on top of the layout.
    /// </summary>
    [IgnoreMember]
    public void SetLayout(InputBindingLayout layout)
    {
        if (ReferenceEquals(_layout, layout)) return;
        _layout = layout;
        var profile = Profile;
        profile.Batch(() =>
        {
            profile.Layout = LayoutId;   // the player's choice is saved with their profile
            MigrateFormerRebindIds(GetKnownContexts());
        });
        _planDirty = true;
        InvalidatePrompts();
        _planChangeReason = InputEndReason.LayoutChanged;
        _layoutSwitched = true;
        EmitSignal(SignalName.BindingsChanged);
        EmitSignal(SignalName.LayoutChanged, LayoutId);
    }

    // The layout the profile names, once the configuration has it (a profile set before the config waits for it).
    [IgnoreMember]
    private void ApplyProfileLayout()
    {
        var id = _profile?.Layout;
        if (id == null || id == LayoutId) return;
        if (id.Length == 0) SetLayout((InputBindingLayout)null);
        else if (Configuration?.FindLayout(id) is { } layout) SetLayout(layout);
    }

    /// <summary>Goes back to the base bindings (the default layout).</summary>
    [IgnoreMember]
    public void ResetLayout() => SetLayout((InputBindingLayout)null);

    /// <summary>The layouts the player can switch to: the loaded configuration's.</summary>
    public List<InputBindingLayout> GetLayouts()
    {
        var list = new List<InputBindingLayout>();
        if (Configuration != null)
            foreach (var layout in Configuration.Layouts)
                if (layout != null) list.Add(layout);
        return list;
    }

    /// <summary>
    /// A binding as the player's layout resolves it (what it reads before the player's own rebinds, its modifiers,
    /// triggers, whether it is used, its glyph) in <paramref name="context"/>: only the layout's overrides for that
    /// context apply. A null context means the first of the player's known contexts (<see cref="GetKnownContexts"/>)
    /// that holds the binding; when none does, the binding resolves as it is authored. The lists are the authored ones,
    /// for the runtime: a public read hands out <see cref="ResolvedBinding.Snapshot"/>.
    /// </summary>
    public ResolvedBinding ResolveBinding(ActionBinding binding, EnhancedInputMappingContext context = null)
        => InputBindingLayout.ResolveLive(_layout, context ?? ContextOf(binding), binding);

    // The context a binding is read in when a caller names none: the first known context (active ones by priority,
    // then registered ones) that holds it in the player's layout. Null without a layout (nothing to resolve) or when
    // no known context holds it.
    [IgnoreMember]
    private EnhancedInputMappingContext ContextOf(ActionBinding binding)
    {
        if (binding == null || _layout == null) return null;
        foreach (var context in GetKnownContexts())
            if (context.BindingList.Items.Contains(binding) || _layout.AddedBindings(context).Contains(binding)) return context;
        return null;
    }

    /// <summary>
    /// The bindings a context has for this player in its layout: its own, without those the layout disables, then
    /// those the layout adds.
    /// </summary>
    public List<ActionBinding> GetBindings(EnhancedInputMappingContext context)
    {
        var list = new List<ActionBinding>();
        if (context != null) CollectContextBindings(context, list);
        return list;
    }

    private void CollectContextBindings(EnhancedInputMappingContext context, List<ActionBinding> into)
    {
        into.Clear();
        var bindings = context.BindingList.Items;
        int count = bindings.Count;
        for (int i = 0; i < count; i++)
        {
            var binding = bindings[i];
            if (binding != null && (_layout == null || ResolveBinding(binding, context).Enabled)) into.Add(binding);
        }
        if (_layout != null)
            foreach (var binding in _layout.AddedBindings(context))
                if (ResolveBinding(binding, context).Enabled) into.Add(binding);
    }

    /// <summary>The triggers a binding has in the player's layout. <paramref name="context"/> is the context the binding is read in; only the layout's overrides for that context apply. A null context means the first of the player's known contexts (<see cref="GetKnownContexts"/>) that holds the binding.</summary>
    [IgnoreMember]
    public Godot.Collections.Array<InputTrigger> GetEffectiveTriggers(ActionBinding binding, EnhancedInputMappingContext context = null)
        => _layout == null || binding == null ? binding?.Triggers : ResolveBinding(binding, context).TriggerList;

    /// <summary>The glyph a binding's prompts show in the player's layout (null: automatic). <paramref name="context"/> is the context the binding is read in; only the layout's overrides for that context apply. A null context means the first of the player's known contexts (<see cref="GetKnownContexts"/>) that holds the binding.</summary>
    [IgnoreMember]
    public Texture2D GetEffectivePromptGlyph(ActionBinding binding, EnhancedInputMappingContext context = null)
        => _layout == null || binding == null ? binding?.PromptGlyph : ResolveBinding(binding, context).PromptGlyph;

    /// <summary>What a binding reads in the player's layout, in a context, before the player's own rebinds.</summary>
    [IgnoreMember]
    private InputSource LayoutSource(ActionBinding binding, EnhancedInputMappingContext context)
        => _layout == null || binding == null ? binding?.Source : ResolveBinding(binding, context).Source;

    // Whether the layout (or one it inherits from) changed since the bindings were compiled.
    [IgnoreMember]
    private bool LayoutIsStale() => _layout != null && _layout.Signature != _layoutSignature;

    // ------------------------------------------------------------------
    //  What else the layout changes: a binding's groups, controllers and rebind id; an action's own settings
    // ------------------------------------------------------------------

    /// <summary>The slot a binding is rebound by in the player's layout (empty: not rebindable there). <paramref name="context"/> is the context the binding is read in; only the layout's overrides for that context apply. A null context means the first of the player's known contexts (<see cref="GetKnownContexts"/>) that holds the binding.</summary>
    [IgnoreMember]
    public string GetEffectiveRebindId(ActionBinding binding, EnhancedInputMappingContext context = null)
        => binding == null ? string.Empty : _layout == null ? binding.RebindId ?? string.Empty : ResolveBinding(binding, context).RebindId;

    /// <summary>The input modes a binding belongs to in the player's layout (empty: every mode). <paramref name="context"/> is the context the binding is read in; only the layout's overrides for that context apply. A null context means the first of the player's known contexts (<see cref="GetKnownContexts"/>) that holds the binding.</summary>
    [IgnoreMember]
    public string[] GetEffectiveGroups(ActionBinding binding, EnhancedInputMappingContext context = null)
        => binding == null ? System.Array.Empty<string>() : _layout == null ? binding.Groups : ResolveBinding(binding, context).GroupList;

    /// <summary>The controllers a binding works on in the player's layout (none: every controller). <paramref name="context"/> is the context the binding is read in; only the layout's overrides for that context apply. A null context means the first of the player's known contexts (<see cref="GetKnownContexts"/>) that holds the binding.</summary>
    [IgnoreMember]
    public ControllerFamilies GetEffectiveControllers(ActionBinding binding, EnhancedInputMappingContext context = null)
        => binding == null ? ControllerFamilies.None : _layout == null ? binding.Controllers : ResolveBinding(binding, context).Controllers;

    // An action's own settings as the player's layout has them, resolved once per plan (cleared when it compiles).
    private readonly Dictionary<EnhancedInputAction, ResolvedAction> _actionSettings = new();

    /// <summary>An action's own modifiers, triggers, events and accumulation as the player's layout has them: the authored lists, for the runtime (a public read hands out <see cref="ResolvedAction.Snapshot"/>).</summary>
    public ResolvedAction GetEffectiveActionSettings(EnhancedInputAction action)
    {
        if (action == null) return default;
        if (_layout == null) return InputBindingLayout.ResolveActionLive(null, action);
        if (!_actionSettings.TryGetValue(action, out var settings)) _actionSettings[action] = settings = InputBindingLayout.ResolveActionLive(_layout, action);
        return settings;
    }

    // The action's own lists and accumulation in the layout (the action's own when no layout is used: no lookup).
    [IgnoreMember]
    private Godot.Collections.Array<InputModifier> ActionModifiers(EnhancedInputAction action) => _layout == null ? action.Stages.Modifiers : GetEffectiveActionSettings(action).ModifierList;

    [IgnoreMember]
    private Godot.Collections.Array<InputTrigger> ActionTriggers(EnhancedInputAction action) => _layout == null ? action.Stages.Triggers : GetEffectiveActionSettings(action).TriggerList;

    [IgnoreMember]
    private Godot.Collections.Array<ActionEventEffect> ActionEventsOf(EnhancedInputAction action) => _layout == null ? action.Events : GetEffectiveActionSettings(action).EventList;

    /// <summary>
    /// The memories of an action's own modifiers and triggers follow their resources: when the lists are swapped (a
    /// layout) or the bindings are compiled again (<see cref="RefreshBindings"/>), each entry still there keeps its
    /// memory, wherever it moved, and an entry that is new — added, or put in another's place — starts afresh. Between
    /// those moments only the lists' identity is compared, so ticks stay cheap.
    /// </summary>
    private void KeepActionMemories(ActionState state, Godot.Collections.Array<InputModifier> modifiers, Godot.Collections.Array<InputTrigger> triggers)
    {
        if (ReferenceEquals(state.ModifierList, modifiers) && ReferenceEquals(state.TriggerList, triggers) && state.StackPlan == PlanCompileCount) return;
        state.ModifierList = modifiers;
        state.TriggerList = triggers;
        state.StackPlan = PlanCompileCount;
        Follow(ref state.ModifierEntries, ref state.ModifierMemories, modifiers);
        Follow(ref state.TriggerEntries, ref state.TriggerMemories, triggers);
    }

    // Lines memories up with a list's entries by identity: kept for an entry still there, fresh for a new one.
    private static void Follow<[MustBeVariant] TEntry, TMemory>(ref TEntry[] entries, ref TMemory[] memories, Godot.Collections.Array<TEntry> list)
        where TEntry : GodotObject
        where TMemory : class, new()
    {
        int count = list?.Count ?? 0;
        var before = entries ?? System.Array.Empty<TEntry>();
        bool same = before.Length == count && memories.Length >= count;
        for (int i = 0; same && i < count; i++) same = ReferenceEquals(before[i], list[i]);
        if (same) return;
        if (count == 0)
        {
            entries = System.Array.Empty<TEntry>();
            memories = System.Array.Empty<TMemory>();
            return;
        }

        var current = new TEntry[count];
        for (int i = 0; i < count; i++) current[i] = list[i];
        entries = current;
        var kept = new TMemory[count];
        var taken = new bool[before.Length];
        for (int i = 0; i < count; i++)
        {
            if (current[i] == null) continue;
            for (int j = 0; j < before.Length && j < memories.Length; j++)
            {
                if (taken[j] || !ReferenceEquals(before[j], current[i])) continue;
                kept[i] = memories[j];
                taken[j] = true;
                break;
            }
        }
        for (int i = 0; i < count; i++) kept[i] ??= new TMemory();
        memories = kept;
    }

    [IgnoreMember]
    private ValueAccumulation ActionAccumulation(EnhancedInputAction action) => _layout == null ? action.Accumulation : GetEffectiveActionSettings(action).Accumulation;
}
