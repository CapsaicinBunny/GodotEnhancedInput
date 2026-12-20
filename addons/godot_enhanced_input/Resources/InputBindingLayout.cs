using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>
/// A binding as a layout resolves it: what it reads, its modifiers and triggers, whether it is used and its
/// glyph, and where each came from (see <see cref="InputBindingLayout.Resolve(EnhancedInputMappingContext, ActionBinding)"/>).
/// </summary>
public readonly struct ResolvedBinding
{
    /// <summary>The binding.</summary>
    public ActionBinding Binding { get; init; }

    /// <summary>What it reads (for a rebound binding, the profile's override).</summary>
    public InputSource Source { get; init; }

    /// <summary>
    /// What the layout (or the base binding) gives it to read, before the profile: the source a reset goes back to. The
    /// same as <see cref="Source"/> unless the binding is rebound.
    /// </summary>
    public InputSource LayoutSource => IsRebound ? AuthoredSource : Source;

    internal InputSource AuthoredSource { get; init; }

    /// <summary>
    /// Its modifier chain: a read-only copy of the list, taken when it was resolved, so changing what it holds is not
    /// possible and later edits do not show in it. The modifiers in it are the authored resources themselves, not
    /// copies: edit those through the binding or the layout's override, then refresh the user's bindings (see "What a read
    /// hands out" in the API tiers guide).
    /// </summary>
    public IReadOnlyList<InputModifier> Modifiers { get => _modifiers ?? ReadOnlyCopy.Of(ModifierList); private init => _modifiers = value; }

    /// <summary>Its triggers: a read-only copy of the list (its triggers are the authored resources, as for <see cref="Modifiers"/>).</summary>
    public IReadOnlyList<InputTrigger> Triggers { get => _triggers ?? ReadOnlyCopy.Of(TriggerList); private init => _triggers = value; }

    // The authored lists themselves (the binding's or an override's), for the runtime: it compiles from them and
    // follows their entries by identity, with no copy. They never leave the assembly; a public read gets the copies.
    internal Array<InputModifier> ModifierList { get; init; }

    internal Array<InputTrigger> TriggerList { get; init; }

    internal string[] GroupList { get; init; }

    private readonly IReadOnlyList<InputModifier> _modifiers;
    private readonly IReadOnlyList<InputTrigger> _triggers;
    private readonly IReadOnlyList<string> _groups;

    // This resolution as a public read hands it out: each list copied once, now, so it does not follow later edits
    // and cannot change the authored one.
    internal ResolvedBinding Snapshot() => this with
    {
        Modifiers = ReadOnlyCopy.Of(ModifierList),
        Triggers = ReadOnlyCopy.Of(TriggerList),
        Groups = ReadOnlyCopy.Of(GroupList),
    };

    /// <summary>Whether it is used.</summary>
    public bool Enabled { get; init; }

    /// <summary>The glyph its prompts show (null: automatic).</summary>
    public Texture2D PromptGlyph { get; init; }

    /// <summary>The binding groups it belongs to (empty: every control scheme): a read-only copy.</summary>
    public IReadOnlyList<string> Groups { get => _groups ?? ReadOnlyCopy.Of(GroupList); private init => _groups = value; }

    /// <summary>The controllers it works on (none: every controller).</summary>
    public ControllerFamilies Controllers { get; init; }

    /// <summary>The slot users rebind it by (empty: not rebindable).</summary>
    public string RebindId { get; init; }

    /// <summary>Whether users can rebind it (it has a rebind id).</summary>
    public bool IsRebindable => !string.IsNullOrEmpty(RebindId);

    /// <summary>The properties the layout itself overrides.</summary>
    public BindingOverrideFields Overridden { get; init; }

    /// <summary>The properties a layout it inherits from overrides.</summary>
    public BindingOverrideFields Inherited { get; init; }

    /// <summary>The layout the binding exists in only (it was added there), or null when it is the context's own.</summary>
    public InputBindingLayout AddedBy { get; init; }

    /// <summary>
    /// Whether the user's profile rebinds it: <see cref="Source"/> is then the profile's override (a copy; null for a
    /// cleared slot) and <see cref="PromptGlyph"/> null (a rebound input shows its own glyph). Only a fully resolved
    /// binding (<see cref="InputUserLayouts.Resolve"/>) can be rebound; a layout's own resolution
    /// (<see cref="InputBindingLayout.Resolve(EnhancedInputMappingContext, ActionBinding)"/>) comes before the profile and never is.
    /// </summary>
    public bool IsRebound { get; init; }

    /// <summary>Whether anything differs from the binding itself (overridden here or above, added by a layout, or rebound).</summary>
    public bool IsChanged => Overridden != BindingOverrideFields.None || Inherited != BindingOverrideFields.None || AddedBy != null || IsRebound;
}

/// <summary>A problem in a configuration's layouts (see <see cref="InputBindingLayout.Validate"/>).</summary>
public sealed class LayoutIssue
{
    internal LayoutIssue(InputBindingLayout layout, bool isError, string message, string contextId = "", string bindingId = "", ActionBinding binding = null)
    {
        Layout = layout;
        IsError = isError;
        Message = message;
        ContextId = contextId ?? string.Empty;
        BindingId = bindingId ?? string.Empty;
        Binding = binding;
    }

    /// <summary>The layout it is about (null: the configuration's contexts).</summary>
    public InputBindingLayout Layout { get; }

    /// <summary>Whether it breaks the layout (else a warning).</summary>
    public bool IsError { get; }

    /// <summary>What is wrong.</summary>
    public string Message { get; }

    /// <summary>The context it is about, or empty.</summary>
    public string ContextId { get; }

    /// <summary>The binding it is about, or empty.</summary>
    public string BindingId { get; }

    /// <summary>The binding it is about, when known (a binding no layout has changed yet may have no id), or null.</summary>
    public ActionBinding Binding { get; }

    /// <inheritdoc/>
    public override string ToString() => $"{(IsError ? "Error" : "Warning")}: {Message}";
}

/// <summary>
/// An alternate binding layout ("Southpaw", "Bumper jumper", an accessibility layout): sparse overrides of the
/// configuration's bindings, and bindings of its own, that a user switches to with
/// <see cref="InputUserLayouts.Set(string)"/>. Actions and contexts are shared by every layout; a layout changes
/// bindings — what they read, their modifiers and triggers (sequences included), whether they are used, their
/// glyph, binding groups, controllers and rebind slot — and the actions' own settings (their modifiers, triggers,
/// events and how their bindings add up, <see cref="Actions"/>), never what an action is or what gameplay code
/// reads. It does so one property at a time, so whatever it does not override follows its <see cref="Parent"/> (or
/// the bindings and actions themselves): edit the base, and every layout that inherits the change gets it. The base bindings are
/// the default layout and need no resource. Layouts belong to an <see cref="EnhancedInputConfig"/>
/// (<see cref="EnhancedInputConfig.Layouts"/>). Bindings are matched by <see cref="ActionBinding.Id"/>, which is
/// pinned when a layout first overrides one.
/// <code>
/// user.Layouts.Set("southpaw");
/// user.Layouts.UseBase();        // back to the base bindings
/// </code>
/// </summary>
[Tool]
[GlobalClass]
public partial class InputBindingLayout : Resource
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="InputBindingLayout"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    public InputBindingLayout() => ScriptRetention.EnsureOwnScript(this);

    /// <summary>The longest chain of parents followed (a cycle stops there).</summary>
    internal const int MaxDepth = 32;

    /// <summary>Stable identifier ("southpaw"): what <see cref="InputUserLayouts.Set(string)"/> and saved settings use.</summary>
    [Export] public string Id { get; set; } = string.Empty;

    /// <summary>The name shown in menus (falls back to <see cref="Id"/>).</summary>
    [Export] public string DisplayName { get; set; } = string.Empty;

    /// <summary>What the layout is for.</summary>
    [Export(PropertyHint.MultilineText)] public string Description { get; set; } = string.Empty;

    /// <summary>The layout it inherits from (null: the base bindings).</summary>
    [Export] public InputBindingLayout Parent { get; set; }

    /// <summary>What it changes, per context.</summary>
    [Export] public Array<ContextLayoutOverride> Overrides { get; set; } = new();

    /// <summary>What it changes of actions themselves (their own modifiers, triggers, events, accumulation).</summary>
    [Export] public Array<ActionLayoutOverride> Actions { get; set; } = new();

    /// <summary>Goes up whenever the layout is changed through its methods (users compile it again).</summary>
    internal int Version { get; private set; }

    /// <summary>Tells users using this layout (or one inheriting from it) that it was changed in place.</summary>
    [IgnoreMember]
    public void NotifyChanged() => Version++;

    /// <summary>The name shown in menus.</summary>
    public string Name => string.IsNullOrEmpty(DisplayName) ? Id : DisplayName;

    /// <summary>Whether a text is this layout's id or display name.</summary>
    [IgnoreMember]
    public bool Matches(string idOrName) => !string.IsNullOrEmpty(idOrName) && (idOrName == Id || idOrName == DisplayName);

    // ------------------------------------------------------------------
    //  Inheritance
    // ------------------------------------------------------------------

    /// <summary>This layout, then its parent, its parent's parent… (stops at a cycle or after <see cref="MaxDepth"/>).</summary>
    internal List<InputBindingLayout> Chain()
    {
        var chain = new List<InputBindingLayout>();
        for (var layout = this; layout != null && chain.Count < MaxDepth && !chain.Contains(layout); layout = layout.Parent) chain.Add(layout);
        return chain;
    }

    /// <summary>Whether following the parents comes back to a layout already passed (however long the way).</summary>
    internal bool HasCycle
    {
        get
        {
            var seen = new HashSet<InputBindingLayout>();
            for (var layout = this; layout != null; layout = layout.Parent)
                if (!seen.Add(layout)) return true;
            return false;
        }
    }

    /// <summary>
    /// Whether the parents, without a cycle, go further than <see cref="MaxDepth"/> layouts: inheritance stops there, so
    /// the layouts beyond it are not used.
    /// </summary>
    internal bool IsTooDeep
    {
        get
        {
            if (HasCycle) return false;
            int depth = 0;
            for (var layout = this; layout != null; layout = layout.Parent)
                if (++depth > MaxDepth) return true;
            return false;
        }
    }

    /// <summary>Whether this layout inherits (directly or not) from another.</summary>
    [IgnoreMember]
    [ApiTier(ApiTier.Tooling)]
    public bool InheritsFrom(InputBindingLayout other)
    {
        if (other == null) return false;
        var chain = Chain();
        return chain.IndexOf(other) > 0;
    }

    /// <summary>
    /// Changes whenever this layout or one it inherits from changes (its version, its parent, how many
    /// overrides it has): what a user compares to know its bindings must be compiled again.
    /// </summary>
    internal long Signature
    {
        get
        {
            // Checked every tick while a layout is used: no allocation (a cycle just stops at MaxDepth).
            long signature = 17;
            var layout = this;
            for (int depth = 0; layout != null && depth < MaxDepth; depth++, layout = layout.Parent)
            {
                signature = signature * 31 + (long)layout.GetInstanceId();
                signature = signature * 31 + layout.Version;
                var overrides = layout.Overrides;
                int count = overrides.Count;
                signature = signature * 31 + count;
                for (int i = 0; i < count; i++)
                    if (overrides[i] is { } context) signature = signature * 31 + context.Bindings.Count * 1009 + context.Added.Count;
                signature = signature * 31 + layout.Actions.Count;
            }
            return signature;
        }
    }

    // ------------------------------------------------------------------
    //  Resolving
    // ------------------------------------------------------------------

    /// <summary>The overrides of a context (null when the layout does not change it).</summary>
    [IgnoreMember]
    internal ContextLayoutOverride ForContext(EnhancedInputMappingContext context)
    {
        if (context == null) return null;
        foreach (var o in Overrides)
            if (o != null && o.IsFor(context)) return o;
        return null;
    }

    /// <summary>
    /// The override of a binding in this layout alone, for that context only: a binding is addressed by its context
    /// and its id, so an override for the same binding (or id) in another context never applies here. Null when
    /// <paramref name="context"/> is null.
    /// </summary>
    [IgnoreMember]
    public BindingLayoutOverride FindOverride(EnhancedInputMappingContext context, ActionBinding binding)
    {
        string id = binding?.Id;
        if (string.IsNullOrEmpty(id)) return null;
        return ForContext(context)?.Find(id);
    }

    /// <summary>
    /// A binding as this layout resolves it in <paramref name="context"/>: each property from the nearest layout of
    /// the chain (this one, then its parents) whose override for that context and binding id sets it, else from the
    /// binding. Overrides for other contexts never apply. A null <paramref name="context"/> resolves the binding as
    /// it is authored (no layout override applies). Its lists are read-only copies (see <see cref="ResolvedBinding.Modifiers"/>).
    /// </summary>
    public ResolvedBinding Resolve(EnhancedInputMappingContext context, ActionBinding binding) => Resolve(this, context, binding);

    /// <summary>A binding as a layout resolves it; a null layout resolves it as it is (the base bindings). Its lists are read-only copies.</summary>
    public static ResolvedBinding Resolve(InputBindingLayout layout, EnhancedInputMappingContext context, ActionBinding binding)
        => ResolveLive(layout, context, binding).Snapshot();

    // The one resolver, for the runtime: the lists are the authored ones (no copy). Only Snapshot() lets one out.
    internal static ResolvedBinding ResolveLive(InputBindingLayout layout, EnhancedInputMappingContext context, ActionBinding binding)
    {
        if (binding == null) return default;
        InputSource source = binding.Source;
        var modifiers = binding.ModifierList;
        var triggers = binding.TriggerList;
        bool enabled = true;
        var glyph = binding.PromptGlyph;
        var groups = binding.Groups ?? System.Array.Empty<string>();
        var controllers = binding.Controllers;
        var rebindId = binding.RebindId ?? string.Empty;
        var overridden = BindingOverrideFields.None;
        var inherited = BindingOverrideFields.None;
        InputBindingLayout addedBy = null;
        var done = BindingOverrideFields.None;
        // The same walk as ResolveAction: a cycle only revisits layouts, which then take nothing new.
        for (int depth = 0; layout != null && depth < MaxDepth; depth++, layout = layout.Parent)
        {
            var ownContext = layout.ForContext(context);
            var o = ownContext?.Find(binding.Id);
            if (o != null)
            {
                var take = o.Fields & ~done;
                if ((take & BindingOverrideFields.Source) != 0) source = o.Source;
                if ((take & BindingOverrideFields.Modifiers) != 0) modifiers = o.Modifiers;
                if ((take & BindingOverrideFields.Triggers) != 0) triggers = o.Triggers;
                if ((take & BindingOverrideFields.Enabled) != 0) enabled = o.Enabled;
                if ((take & BindingOverrideFields.Glyph) != 0) glyph = o.PromptGlyph;
                if ((take & BindingOverrideFields.Groups) != 0) groups = o.Groups ?? System.Array.Empty<string>();
                if ((take & BindingOverrideFields.Controllers) != 0) controllers = o.Controllers;
                if ((take & BindingOverrideFields.RebindId) != 0) rebindId = o.RebindId ?? string.Empty;
                if (depth == 0) overridden |= take;
                else inherited |= take;
                done |= take;
            }
            if (addedBy == null && ownContext != null && ownContext.Added.Contains(binding)) addedBy = layout;
        }
        return new ResolvedBinding
        {
            Binding = binding, Source = source, ModifierList = modifiers ?? new Array<InputModifier>(), TriggerList = triggers ?? new Array<InputTrigger>(),
            Enabled = enabled, PromptGlyph = glyph, GroupList = groups, Controllers = controllers, RebindId = rebindId,
            Overridden = overridden, Inherited = inherited, AddedBy = addedBy,
        };
    }

    /// <summary>This layout's own override of an action (null when it does not change it).</summary>
    [IgnoreMember]
    public ActionLayoutOverride FindActionOverride(EnhancedInputAction action)
    {
        if (action == null) return null;
        foreach (var o in Actions)
            if (o != null && o.IsFor(action)) return o;
        return null;
    }

    /// <summary>An action's own settings as this layout resolves them (each from the nearest layout that overrides it). Its lists are read-only copies (see <see cref="ResolvedAction.Modifiers"/>).</summary>
    public ResolvedAction ResolveAction(EnhancedInputAction action) => ResolveAction(this, action);

    /// <summary>An action's own settings as a layout resolves them; a null layout gives the action's own. Its lists are read-only copies.</summary>
    public static ResolvedAction ResolveAction(InputBindingLayout layout, EnhancedInputAction action)
        => ResolveActionLive(layout, action).Snapshot();

    // The one resolver of an action's settings, for the runtime: the authored lists (no copy). Only Snapshot() lets one out.
    internal static ResolvedAction ResolveActionLive(InputBindingLayout layout, EnhancedInputAction action)
    {
        if (action == null) return default;
        // Not through the getters: they would mark the lists handed out, and a shared action never sleeps (the runtime
        // reads its lists live). These references stay inside the runtime (Snapshot copies them for callers).
        var modifiers = action.Stages.Modifiers;
        var triggers = action.Stages.Triggers;
        var events = action.Events;
        var accumulation = action.Accumulation;
        var overridden = ActionOverrideFields.None;
        var inherited = ActionOverrideFields.None;
        var done = ActionOverrideFields.None;
        for (int depth = 0; layout != null && depth < MaxDepth; depth++, layout = layout.Parent)
        {
            var o = layout.FindActionOverride(action);
            if (o == null) continue;
            var take = o.Fields & ~done;
            if ((take & ActionOverrideFields.Modifiers) != 0) modifiers = o.Modifiers;
            if ((take & ActionOverrideFields.Triggers) != 0) triggers = o.Triggers;
            if ((take & ActionOverrideFields.Events) != 0) events = o.Events;
            if ((take & ActionOverrideFields.Accumulation) != 0) accumulation = o.Accumulation;
            if (depth == 0) overridden |= take;
            else inherited |= take;
            done |= take;
        }
        return new ResolvedAction
        {
            Action = action, ModifierList = modifiers ?? new Array<InputModifier>(), TriggerList = triggers ?? new Array<InputTrigger>(),
            EventList = events ?? new Array<ActionEventEffect>(), Accumulation = accumulation, Overridden = overridden, Inherited = inherited,
        };
    }

    /// <summary>
    /// The bindings this layout adds to a context, its ancestors' first (they are inherited), whether or not a
    /// later layout disables them.
    /// </summary>
    public List<ActionBinding> AddedBindings(EnhancedInputMappingContext context)
    {
        var added = new List<ActionBinding>();
        if (context == null) return added;
        var chain = Chain();
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            var own = chain[i].ForContext(context);
            if (own == null) continue;
            foreach (var binding in own.Added)
                if (binding != null && !added.Contains(binding)) added.Add(binding);
        }
        return added;
    }

    /// <summary>
    /// The bindings of a context in a layout: its own (with those the layout disables), then the ones the layout
    /// adds. A null layout gives the context's own bindings.
    /// </summary>
    public static List<ActionBinding> BindingsOf(InputBindingLayout layout, EnhancedInputMappingContext context)
    {
        var all = new List<ActionBinding>();
        if (context == null) return all;
        foreach (var binding in context.BindingList.Items)
            if (binding != null) all.Add(binding);
        if (layout != null) all.AddRange(layout.AddedBindings(context));
        return all;
    }

    /// <summary>How many bindings this layout itself changes or adds (inherited changes are not counted).</summary>
    [ApiTier(ApiTier.Tooling)]
    public int OverrideCount
    {
        get
        {
            int count = 0;
            foreach (var context in Overrides)
            {
                if (context == null) continue;
                foreach (var o in context.Bindings)
                    if (o != null && !o.IsEmpty) count++;
                count += context.Added.Count;
            }
            foreach (var action in Actions)
                if (action != null && !action.IsEmpty) count++;
            return count;
        }
    }

    // ------------------------------------------------------------------
    //  Editing (each change bumps Version)
    // ------------------------------------------------------------------

    /// <summary>The overrides of a context, made when <paramref name="create"/> and missing.</summary>
    [IgnoreMember]
    internal ContextLayoutOverride ContextOverride(EnhancedInputMappingContext context, bool create)
    {
        var found = ForContext(context);
        if (found != null || !create || context == null) return found;
        found = new ContextLayoutOverride { ContextId = context.Id };
        Overrides.Add(found);
        Version++;
        return found;
    }

    /// <summary>
    /// This layout's override of a binding, made when <paramref name="create"/> and missing. Creating an override
    /// may pin the binding's id. If that would change a shared id, call <see cref="PinId(EnhancedInputMappingContext, ActionBinding, IEnumerable{InputBindingLayout})"/> with the full layout scope first.
    /// </summary>
    /// <exception cref="InvalidOperationException">Creating the override would change a shared binding id.</exception>
    [IgnoreMember]
    internal BindingLayoutOverride GetOverride(EnhancedInputMappingContext context, ActionBinding binding, bool create)
    {
        if (binding == null) return null;
        if (create) PinId(context, binding, null);
        var found = FindOverride(context, binding);
        if (found != null || !create) return found;
        var own = ContextOverride(context, true);
        if (own == null) return null;
        found = new BindingLayoutOverride { BindingId = binding.Id };
        own.Bindings.Add(found);
        Version++;
        return found;
    }

    /// <summary>
    /// Gives a binding an id of its own without changing what <paramref name="layouts"/> do to it. A binding that
    /// shares an id with another binding of its context gets a new id, including when older resources saved that id
    /// explicitly on both bindings. Each layout's override for the shared id is copied for the new one. Pass every
    /// layout that may use the context, including layouts of other configs. Their inherited layouts are included.
    /// Returns the id. A null scope is allowed only when the shared id does not need to change.
    /// </summary>
    /// <exception cref="InvalidOperationException">Changing a shared id requires an explicit layout scope.</exception>
    [ApiTier(ApiTier.Tooling)]
    public static string PinId(EnhancedInputMappingContext context, ActionBinding binding, IEnumerable<InputBindingLayout> layouts)
        => PinId(context, binding, layouts, null);

    /// <summary>
    /// Pins the id while preserving layout overrides in every context that holds the same binding resource.
    /// Supply all contexts that can hold the binding, including those of other configurations.
    /// </summary>
    [ApiTier(ApiTier.Tooling)]
    public static string PinId(EnhancedInputMappingContext context, ActionBinding binding, IEnumerable<InputBindingLayout> layouts,
        IEnumerable<EnhancedInputMappingContext> contexts)
    {
        if (binding == null) return null;
        var scope = ContextScope(new[] { context }, contexts);
        if (!binding.SharesIdIn(context) && !scope.Any(c => c.BindingList.Items.Contains(binding) && binding.SharesIdIn(c)))
            return binding.EnsureId(context);
        if (layouts == null)
            throw new InvalidOperationException($"Binding '{binding.Id}' shares its id in a context. Call PinId with all affected layouts before editing it.");

        var copies = CopiesForNewId(context, binding, LayoutsWithParents(layouts), scope);
        ReplaceBindingId(binding, ActionBinding.NewId(), copies);
        return binding.Id;
    }

    private static EnhancedInputMappingContext[] ContextScope(IEnumerable<EnhancedInputMappingContext> primary,
        IEnumerable<EnhancedInputMappingContext> others)
        => primary.Concat(others ?? System.Array.Empty<EnhancedInputMappingContext>()).Where(c => c != null).Distinct().ToArray();

    private static List<(InputBindingLayout Layout, EnhancedInputMappingContext Context, BindingLayoutOverride Override)> CopiesForNewId(
        EnhancedInputMappingContext context, ActionBinding binding, IEnumerable<InputBindingLayout> layouts, EnhancedInputMappingContext[] scope)
    {
        var copies = new List<(InputBindingLayout, EnhancedInputMappingContext, BindingLayoutOverride)>();
        foreach (var layout in layouts)
        {
            foreach (var entry in layout.Overrides)
                if (entry?.Find(binding.Id) != null && !scope.Any(entry.IsFor))
                    throw new InvalidOperationException($"Layout '{layout.Name}' overrides '{binding.Id}' in context '{entry.ContextId}'. Supply all affected contexts before changing the id.");
            foreach (var owner in scope)
                if ((owner == context || owner.BindingList.Items.Contains(binding) || layout.AddedBindings(owner).Contains(binding))
                    && layout.FindOverride(owner, binding) is { } found)
                    copies.Add((layout, owner, found));
        }
        return copies;
    }

    private static void ReplaceBindingId(ActionBinding binding, string id,
        List<(InputBindingLayout Layout, EnhancedInputMappingContext Context, BindingLayoutOverride Override)> copies)
    {
        binding.Id = id;
        foreach (var (layout, owner, found) in copies)
        {
            var own = layout.ContextOverride(owner, true);
            own.Bindings.Add(CopyOverride(found, id, deep: true));
            layout.NotifyChanged();
        }
    }

    private static HashSet<InputBindingLayout> LayoutsWithParents(IEnumerable<InputBindingLayout> layouts)
    {
        var scope = new HashSet<InputBindingLayout>();
        foreach (var layout in layouts)
            for (var current = layout; current != null && scope.Add(current); current = current.Parent) { }
        return scope;
    }

    /// <summary>
    /// The override a setter edits (made when missing), already marked as overriding <paramref name="field"/> and
    /// counted as a change; null when the binding cannot be overridden.
    /// </summary>
    [IgnoreMember]
    private BindingLayoutOverride EditOverride(EnhancedInputMappingContext context, ActionBinding binding, BindingOverrideFields field)
    {
        var o = GetOverride(context, binding, true);
        if (o == null) return null;
        o.Fields |= field;
        Version++;
        return o;
    }

    /// <summary>Overrides what a binding reads in this layout.</summary>
    [IgnoreMember]
    public void SetSource(EnhancedInputMappingContext context, ActionBinding binding, InputSource source)
    {
        if (EditOverride(context, binding, BindingOverrideFields.Source) is { } o) o.Source = source;
    }

    /// <summary>Overrides a binding's modifier chain in this layout (an empty chain is an override too).</summary>
    public void SetModifiers(EnhancedInputMappingContext context, ActionBinding binding, IEnumerable<InputModifier> modifiers)
    {
        if (EditOverride(context, binding, BindingOverrideFields.Modifiers) is { } o) o.Modifiers = new Array<InputModifier>(modifiers ?? System.Array.Empty<InputModifier>());
    }

    /// <summary>Overrides a binding's triggers in this layout (an empty list is an override too).</summary>
    public void SetTriggers(EnhancedInputMappingContext context, ActionBinding binding, IEnumerable<InputTrigger> triggers)
    {
        if (EditOverride(context, binding, BindingOverrideFields.Triggers) is { } o) o.Triggers = new Array<InputTrigger>(triggers ?? System.Array.Empty<InputTrigger>());
    }

    /// <summary>Uses or disables a binding in this layout (disabling never removes the binding itself).</summary>
    [IgnoreMember]
    public void SetEnabled(EnhancedInputMappingContext context, ActionBinding binding, bool enabled)
    {
        if (EditOverride(context, binding, BindingOverrideFields.Enabled) is { } o) o.Enabled = enabled;
    }

    /// <summary>Overrides the glyph a binding's prompts show in this layout (null: automatic).</summary>
    [IgnoreMember]
    public void SetGlyph(EnhancedInputMappingContext context, ActionBinding binding, Texture2D glyph)
    {
        if (EditOverride(context, binding, BindingOverrideFields.Glyph) is { } o) o.PromptGlyph = glyph;
    }

    /// <summary>Overrides the binding groups a binding belongs to in this layout (empty: every control scheme).</summary>
    [IgnoreMember]
    public void SetGroups(EnhancedInputMappingContext context, ActionBinding binding, string[] groups)
    {
        if (EditOverride(context, binding, BindingOverrideFields.Groups) is { } o) o.Groups = groups ?? System.Array.Empty<string>();
    }

    /// <summary>Overrides the controllers a binding works on in this layout (none: every controller).</summary>
    [IgnoreMember]
    public void SetControllers(EnhancedInputMappingContext context, ActionBinding binding, ControllerFamilies controllers)
    {
        if (EditOverride(context, binding, BindingOverrideFields.Controllers) is { } o) o.Controllers = controllers;
    }

    /// <summary>
    /// Overrides the slot users rebind a binding by in this layout: another id keeps this layout's rebinds apart
    /// from the base's; empty makes it not rebindable here.
    /// </summary>
    [IgnoreMember]
    public void SetRebindId(EnhancedInputMappingContext context, ActionBinding binding, string rebindId)
    {
        if (EditOverride(context, binding, BindingOverrideFields.RebindId) is { } o) o.RebindId = rebindId ?? string.Empty;
    }

    /// <summary>This layout's override of an action, made when <paramref name="create"/> and missing.</summary>
    [IgnoreMember]
    internal ActionLayoutOverride GetActionOverride(EnhancedInputAction action, bool create)
    {
        var found = FindActionOverride(action);
        if (found != null || !create || action == null) return found;
        found = new ActionLayoutOverride { ActionId = action.Id };
        Actions.Add(found);
        Version++;
        return found;
    }

    /// <summary>
    /// The action override a setter edits (made when missing), already marked as overriding <paramref name="field"/>
    /// and counted as a change; null without an action.
    /// </summary>
    [IgnoreMember]
    private ActionLayoutOverride EditActionOverride(EnhancedInputAction action, ActionOverrideFields field)
    {
        var o = GetActionOverride(action, true);
        if (o == null) return null;
        o.Fields |= field;
        Version++;
        return o;
    }

    /// <summary>Overrides an action's own modifier chain in this layout (an empty chain is an override too).</summary>
    public void SetActionModifiers(EnhancedInputAction action, IEnumerable<InputModifier> modifiers)
    {
        if (EditActionOverride(action, ActionOverrideFields.Modifiers) is { } o) o.Modifiers = new Array<InputModifier>(modifiers ?? System.Array.Empty<InputModifier>());
    }

    /// <summary>Overrides an action's own triggers in this layout (Hold → Toggle for an accessibility layout, say).</summary>
    public void SetActionTriggers(EnhancedInputAction action, IEnumerable<InputTrigger> triggers)
    {
        if (EditActionOverride(action, ActionOverrideFields.Triggers) is { } o) o.Triggers = new Array<InputTrigger>(triggers ?? System.Array.Empty<InputTrigger>());
    }

    /// <summary>Overrides an action's events in this layout.</summary>
    public void SetActionEvents(EnhancedInputAction action, IEnumerable<ActionEventEffect> events)
    {
        if (EditActionOverride(action, ActionOverrideFields.Events) is { } o) o.Events = new Array<ActionEventEffect>(events ?? System.Array.Empty<ActionEventEffect>());
    }

    /// <summary>Overrides how an action's bindings add up in this layout.</summary>
    [IgnoreMember]
    public void SetActionAccumulation(EnhancedInputAction action, ValueAccumulation accumulation)
    {
        if (EditActionOverride(action, ActionOverrideFields.Accumulation) is { } o) o.Accumulation = accumulation;
    }

    /// <summary>Inherits some (default: all) of an action's settings again. False when there was nothing to reset.</summary>
    [IgnoreMember]
    public bool ResetAction(EnhancedInputAction action, ActionOverrideFields fields = (ActionOverrideFields)~0)
    {
        var o = FindActionOverride(action);
        if (o == null || (o.Fields & fields) == 0) return false;
        o.Fields &= ~fields;
        if (o.IsEmpty) Actions.Remove(o);
        Version++;
        return true;
    }

    /// <summary>
    /// Inherits some (default: all) of a binding's properties again: this layout's override of them is removed,
    /// and the override itself when nothing is left of it. False when there was nothing to reset.
    /// </summary>
    [IgnoreMember]
    public bool Reset(EnhancedInputMappingContext context, ActionBinding binding, BindingOverrideFields fields = (BindingOverrideFields)~0)
    {
        var o = FindOverride(context, binding);
        if (o == null || (o.Fields & fields) == 0) return false;
        o.Fields &= ~fields;
        if (o.IsEmpty) RemoveOverride(o);
        Version++;
        return true;
    }

    [IgnoreMember]
    private void RemoveOverride(BindingLayoutOverride o)
    {
        for (int i = Overrides.Count - 1; i >= 0; i--)
        {
            var context = Overrides[i];
            if (context == null || !context.Bindings.Remove(o)) continue;
            if (context.IsEmpty) Overrides.RemoveAt(i);
            return;
        }
    }

    /// <summary>Adds a binding that exists only in this layout (and those inheriting from it), and returns it.</summary>
    [IgnoreMember]
    public ActionBinding AddBinding(EnhancedInputMappingContext context, ActionBinding binding)
    {
        if (binding == null) return null;
        var own = ContextOverride(context, true);
        if (own == null) return null;
        binding.EnsureId(context);
        if (!own.Added.Contains(binding)) own.Added.Add(binding);
        binding.BelongsTo(this);
        Version++;
        return binding;
    }

    [IgnoreMember]
    internal bool ContainsAddedBinding(ActionBinding binding)
    {
        foreach (var entry in Overrides)
            if (entry != null && entry.Added.Contains(binding)) return true;
        return false;
    }

    /// <summary>
    /// Deletes a binding this layout added (and its overrides here). Bindings of the context itself, or added by
    /// a parent layout, are not deleted: disable them with <see cref="SetEnabled"/>. False when it was not added here.
    /// </summary>
    [IgnoreMember]
    public bool RemoveAddedBinding(EnhancedInputMappingContext context, ActionBinding binding)
    {
        var own = ForContext(context);
        if (own == null || binding == null || !own.Added.Remove(binding)) return false;
        var o = own.Find(binding.Id);
        if (o != null) own.Bindings.Remove(o);
        if (own.IsEmpty) Overrides.Remove(own);
        Version++;
        return true;
    }

    /// <summary>Removes every override and added binding of this layout (it then inherits everything).</summary>
    [IgnoreMember]
    public void ResetAll()
    {
        Overrides.Clear();
        Actions.Clear();
        Version++;
    }

    /// <summary>
    /// A sibling of this layout: the same parent, a copy of this layout's own overrides and added bindings (not
    /// of what it inherits), independent from then on. The modifiers, triggers and sources the copies use are
    /// shared until one of the layouts replaces them.
    /// </summary>
    [IgnoreMember]
    public InputBindingLayout DuplicateLayout(string id, string displayName = null)
    {
        var copy = new InputBindingLayout { Id = id ?? string.Empty, DisplayName = displayName ?? string.Empty, Description = Description, Parent = Parent };
        foreach (var context in Overrides)
        {
            if (context == null) continue;
            var c = new ContextLayoutOverride { ContextId = context.ContextId };
            foreach (var o in context.Bindings)
                if (o != null) c.Bindings.Add(CopyOverride(o, o.BindingId, deep: false));
            foreach (var binding in context.Added)
                if (binding != null) c.Added.Add(binding.CopyBinding());
            copy.Overrides.Add(c);
        }
        foreach (var action in Actions)
            if (action != null)
                copy.Actions.Add(new ActionLayoutOverride
                {
                    ActionId = action.ActionId, Fields = action.Fields, Accumulation = action.Accumulation,
                    Modifiers = new Array<InputModifier>(action.Modifiers), Triggers = new Array<InputTrigger>(action.Triggers), Events = new Array<ActionEventEffect>(action.Events),
                });
        return copy;
    }

    // ------------------------------------------------------------------
    //  Validation
    // ------------------------------------------------------------------

    /// <summary>
    /// What is wrong with a configuration's layouts: missing or duplicate ids, cycles, parents outside the
    /// configuration, overrides of contexts or bindings that no longer exist, bindings an override cannot tell
    /// apart (two in a context with the same id), and added bindings without an action.
    /// </summary>
    [ApiTier(ApiTier.Tooling)]
    public static List<LayoutIssue> Validate(EnhancedInputConfig config)
    {
        var issues = new List<LayoutIssue>();
        if (config == null) return issues;
        var layouts = config.Layouts;
        var ids = new HashSet<string>();
        foreach (var layout in layouts)
        {
            if (layout == null) continue;
            if (string.IsNullOrEmpty(layout.Id)) issues.Add(new LayoutIssue(layout, true, $"Layout '{layout.Name}' has no id: players cannot switch to it by id."));
            else if (!ids.Add(layout.Id)) issues.Add(new LayoutIssue(layout, true, $"Two layouts have the id '{layout.Id}'."));
            if (layout.HasCycle) issues.Add(new LayoutIssue(layout, true, $"Layout '{layout.Name}' inherits from itself (through its parents)."));
            else if (layout.IsTooDeep)
                issues.Add(new LayoutIssue(layout, false, $"Layout '{layout.Name}' inherits through more than {MaxDepth} layouts: the parents beyond that are not used."));
            else if (layout.Parent != null && !layouts.Contains(layout.Parent))
                issues.Add(new LayoutIssue(layout, false, $"Layout '{layout.Name}' inherits from '{layout.Parent.Name}', which is not in the configuration."));

            foreach (var context in layout.Overrides)
            {
                if (context == null) continue;
                var target = config.FindContext(context.ContextId);
                if (target == null)
                {
                    issues.Add(new LayoutIssue(layout, false, $"Layout '{layout.Name}' changes context '{context.ContextId}', which is not in the configuration.", context.ContextId));
                    continue;
                }
                var known = new HashSet<string>();
                foreach (var binding in BindingsOf(layout, target))
                    if (!string.IsNullOrEmpty(binding.Id)) known.Add(binding.Id);
                foreach (var o in context.Bindings)
                {
                    if (o == null || o.IsEmpty) continue;
                    if (!known.Contains(o.BindingId))
                        issues.Add(new LayoutIssue(layout, false, $"Layout '{layout.Name}' overrides binding '{o.BindingId}' of '{target.Name}', which no longer exists.", context.ContextId, o.BindingId));
                }
                foreach (var binding in context.Added)
                    if (binding?.Action == null)
                        issues.Add(new LayoutIssue(layout, true, $"Layout '{layout.Name}' adds a binding without an action to '{target.Name}'.", context.ContextId, binding?.Id));
            }
            foreach (var action in layout.Actions)
                if (action != null && !action.IsEmpty && config.FindAction(action.ActionId) == null)
                    issues.Add(new LayoutIssue(layout, false, $"Layout '{layout.Name}' changes action '{action.ActionId}', which is not in the configuration."));
            if (!layout.HasCycle)
            {
                ValidateBindings(config, layout, issues);
                ValidateEventLoops(config, layout, issues);
                ValidateResolved(config, layout, issues);
            }
        }

        // Overrides tell bindings apart by id: two bindings of a context with the same id would change together.
        if (layouts.Count > 0)
            foreach (var context in config.Contexts)
            {
                if (context == null) continue;
                var seen = new HashSet<string>();
                foreach (var binding in context.BindingList.Items)
                {
                    string id = binding?.Id;
                    if (string.IsNullOrEmpty(id) || seen.Add(id)) continue;
                    issues.Add(new LayoutIssue(null, false, $"Two bindings of '{context.Name}' share the id '{id}': a layout overriding one changes both. Give them ids of their own from the layout menu (Separate shared binding ids).", context.Id, id));
                }
            }
        return issues;
    }

    // What a layout makes of each binding: one that reads nothing (an input overridden with none, an added binding
    // without one) and a rebind slot the layout gives a binding that another action's binding has in the layout.
    private static void ValidateBindings(EnhancedInputConfig config, InputBindingLayout layout, List<LayoutIssue> issues)
    {
        var slots = new System.Collections.Generic.Dictionary<string, List<(EnhancedInputMappingContext Context, ResolvedBinding Resolved)>>();
        var contexts = new List<EnhancedInputMappingContext>();
        foreach (var context in config.Contexts) if (context != null && !contexts.Contains(context)) contexts.Add(context);
        foreach (var context in config.StartupContexts) if (context != null && !contexts.Contains(context)) contexts.Add(context);
        foreach (var context in contexts)
            foreach (var binding in BindingsOf(layout, context))
            {
                var resolved = ResolveLive(layout, context, binding);
                if (!resolved.Enabled || binding.Action == null) continue;
                bool own = resolved.AddedBy == layout || (resolved.Overridden & BindingOverrideFields.Source) != 0;
                bool readsNothing = resolved.Source == null || resolved.Source.Kind == SourceKind.None;
                if (own && readsNothing && !BindingValidator.FiresWithoutInput(resolved.TriggerList))
                    issues.Add(new LayoutIssue(layout, false, $"In '{layout.Name}', a binding of '{binding.Action.Name}' in '{context.Name}' reads no input.", context.Id, binding.Id));
                if (!resolved.IsRebindable) continue;
                if (!slots.TryGetValue(resolved.RebindId, out var list)) slots[resolved.RebindId] = list = new();
                list.Add((context, resolved));
            }
        // Bindings of one action may share a slot (they move together); another action's may not.
        foreach (var (id, list) in slots)
            foreach (var (context, resolved) in list)
            {
                if ((resolved.Overridden & BindingOverrideFields.RebindId) == 0 && resolved.AddedBy != layout) continue;
                foreach (var (_, other) in list)
                    if (other.Binding.Action != resolved.Binding.Action)
                    {
                        issues.Add(new LayoutIssue(layout, false, $"In '{layout.Name}', '{resolved.Binding.Action.Name}' is rebound by slot '{id}', which '{other.Binding.Action.Name}' also uses.", context.Id, resolved.Binding.Id));
                        break;
                    }
            }
    }

    // The binding validator's checks on the bindings as the layout makes them (its overrides and added bindings, its
    // parents' too): what the layout brings that the base does not have — an empty trigger slot, a macro step without
    // an action, a Branch inside itself, an input that now drives two actions — reported on the binding it concerns.
    private static void ValidateResolved(EnhancedInputConfig config, InputBindingLayout layout, List<LayoutIssue> issues)
    {
        var contexts = new List<EnhancedInputMappingContext>();
        foreach (var context in config.Contexts) if (context != null && !contexts.Contains(context)) contexts.Add(context);
        foreach (var context in config.StartupContexts) if (context != null && !contexts.Contains(context)) contexts.Add(context);
        if (contexts.Count == 0) return;

        static string KeyOf(BindingIssue issue, ActionBinding binding) => $"{issue.Context?.Name}|{issue.Rule}|{binding?.GetInstanceId()}|{issue.Subject}";
        var inBase = new HashSet<string>();
        foreach (var issue in BindingValidator.Validate(contexts))
            if (issue.Binding != null) inBase.Add(KeyOf(issue, issue.Binding));

        // Each context as the layout makes it, from copies of its bindings that read what the layout resolves.
        var originals = new System.Collections.Generic.Dictionary<ActionBinding, ActionBinding>();
        var resolvedContexts = new List<EnhancedInputMappingContext>();
        foreach (var context in contexts)
        {
            var copy = new EnhancedInputMappingContext { Name = context.Name, Id = context.Id, IntentionalIssues = context.IntentionalIssues };
            foreach (var binding in BindingsOf(layout, context))
            {
                var resolved = ResolveLive(layout, context, binding);
                if (!resolved.Enabled) continue;
                var shown = new ActionBinding
                {
                    Action = binding.Action, Id = binding.Id, Source = resolved.Source, Modifiers = resolved.ModifierList, Triggers = resolved.TriggerList,
                    Groups = resolved.GroupList, Controllers = resolved.Controllers, RebindId = resolved.RebindId,
                };
                copy.AddBinding(shown);
                originals[shown] = binding;
            }
            resolvedContexts.Add(copy);
        }
        foreach (var issue in BindingValidator.Validate(resolvedContexts))
        {
            // Issues about an action itself are the base validator's (a layout's action settings are checked above).
            if (issue.IsIntentional || issue.Binding == null || !originals.TryGetValue(issue.Binding, out var binding)) continue;
            if (issue.Rule is IssueRules.NoInput or IssueRules.SharedRebindId) continue;   // ValidateBindings says these in a layout's terms
            if (inBase.Contains(KeyOf(issue, binding))) continue;   // the base has it already
            var context = contexts.Find(c => c.Name == issue.Context?.Name);
            issues.Add(new LayoutIssue(layout, issue.Severity == IssueSeverity.Error,
                $"In '{layout.Name}', {(binding.Action == null ? "a binding" : $"a binding of '{binding.Action.Name}'")} in '{issue.Context?.Name}': {issue.Message}",
                context?.Id ?? string.Empty, binding.Id, binding));
        }
    }

    // Action events as the layout (and its parents) has them that fire their action again, directly or through others:
    // a loop the layout makes. Loops the actions' own events make are the binding validator's.
    private static void ValidateEventLoops(EnhancedInputConfig config, InputBindingLayout layout, List<LayoutIssue> issues)
    {
        var actions = new List<EnhancedInputAction>();
        void Note(EnhancedInputAction action) { if (action != null && !actions.Contains(action)) actions.Add(action); }
        foreach (var action in config.Actions) Note(action);
        foreach (var context in config.Contexts)
            foreach (var binding in BindingsOf(layout, context)) Note(binding?.Action);
        foreach (var context in config.StartupContexts)
            foreach (var binding in BindingsOf(layout, context)) Note(binding?.Action);

        foreach (var action in actions)
        {
            var loops = BindingValidator.EventLoopsOf(action, a => ResolveActionLive(layout, a).EventList);
            if (loops.Count == 0 || BindingValidator.EventLoopsOf(action, a => a.Events).Count > 0) continue;
            issues.Add(new LayoutIssue(layout, true,
                $"In '{layout.Name}', the events of '{action.Name}' fire it again ({loops[0].Path}) when it starts, triggers, completes or is canceled: it would fire on every frame without end (players skip the event that closes the loop)."));
        }
    }

    /// <summary>
    /// Checks for shared ids. When repair is needed, call the overload with the other layouts that use these contexts.
    /// </summary>
    /// <exception cref="InvalidOperationException">Shared ids require repair with an explicit layout scope.</exception>
    [ApiTier(ApiTier.Tooling)]
    public static List<string> SeparateSharedIds(EnhancedInputConfig config) => SeparateSharedIds(config, null);

    /// <summary>
    /// Gives each binding sharing an id within a context its own id, keeping its rebind slot. Copies the matching
    /// overrides in the config and in <paramref name="otherLayouts"/>, including inherited layouts. Pass an empty
    /// sequence when no other config uses these contexts. Returns what changed. The caller saves the contexts and configs.
    /// </summary>
    [ApiTier(ApiTier.Tooling)]
    public static List<string> SeparateSharedIds(EnhancedInputConfig config, IEnumerable<InputBindingLayout> otherLayouts)
        => SeparateSharedIds(config, otherLayouts, null);

    /// <summary>Separates shared ids, including overrides of the same binding resource in the supplied contexts.</summary>
    [ApiTier(ApiTier.Tooling)]
    public static List<string> SeparateSharedIds(EnhancedInputConfig config, IEnumerable<InputBindingLayout> otherLayouts,
        IEnumerable<EnhancedInputMappingContext> otherContexts)
    {
        var changes = new List<string>();
        if (config == null) return changes;
        var contexts = ContextScope(config.Contexts, config.StartupContexts);
        var scope = ContextScope(contexts, otherContexts);
        var layouts = otherLayouts == null ? null : LayoutsWithParents(config.Layouts.Concat(otherLayouts));
        var retained = new HashSet<ActionBinding>();
        var split = new HashSet<ActionBinding>();
        var repairs = new List<Action>();

        foreach (var context in contexts)
        {
            var seen = new System.Collections.Generic.Dictionary<string, ActionBinding>();
            foreach (var binding in context.BindingList.Items)
            {
                string id = binding?.Id;
                if (string.IsNullOrEmpty(id) || split.Contains(binding)) continue;
                if (!seen.TryGetValue(id, out var first))
                {
                    seen[id] = binding;
                    continue;
                }
                if (ReferenceEquals(first, binding)) continue;
                if (layouts == null)
                    throw new InvalidOperationException($"Bindings share the id '{id}' in '{context.Name}'. Supply the layouts of other configs before separating shared ids.");
                retained.Add(first);
                split.Add(binding);
                var copies = CopiesForNewId(context, binding, layouts, scope);
                string newId = ActionBinding.NewId();
                repairs.Add(() => ReplaceBindingId(binding, newId, copies));
                changes.Add($"{context.Name}: a binding of {binding.Action?.Name ?? "no action"} that shared '{id}' is now '{newId}' ({copies.Count} layout override(s) copied).");
            }
        }
        foreach (var first in retained) first.EnsureId();
        foreach (var repair in repairs) repair();
        return changes;
    }

    /// <summary>
    /// A copy of an override for <paramref name="bindingId"/>: with <paramref name="deep"/>, its source, modifiers
    /// and triggers are copies too (<see cref="LayoutCopy"/>); without, the copy shares them in lists of its own.
    /// </summary>
    [IgnoreMember]
    private static BindingLayoutOverride CopyOverride(BindingLayoutOverride o, string bindingId, bool deep)
    {
        Array<InputModifier> modifiers;
        Array<InputTrigger> triggers;
        if (deep)
        {
            modifiers = new Array<InputModifier>();
            foreach (var m in o.Modifiers) modifiers.Add(LayoutCopy.Of(m));
            triggers = new Array<InputTrigger>();
            foreach (var t in o.Triggers) triggers.Add(LayoutCopy.Of(t));
        }
        else
        {
            modifiers = new Array<InputModifier>(o.Modifiers);
            triggers = new Array<InputTrigger>(o.Triggers);
        }
        return new BindingLayoutOverride
        {
            BindingId = bindingId, Fields = o.Fields, Source = deep ? LayoutCopy.Of(o.Source) : o.Source, Modifiers = modifiers, Triggers = triggers,
            Enabled = o.Enabled, PromptGlyph = o.PromptGlyph, Groups = (string[])(o.Groups ?? System.Array.Empty<string>()).Clone(),
            Controllers = o.Controllers, RebindId = o.RebindId,
        };
    }

    /// <summary>The issues about one binding in a layout (and those about the binding itself, such as a shared id).</summary>
    [ApiTier(ApiTier.Tooling)]
    public static List<LayoutIssue> IssuesOf(IEnumerable<LayoutIssue> issues, InputBindingLayout layout, EnhancedInputMappingContext context, ActionBinding binding)
    {
        var found = new List<LayoutIssue>();
        if (issues == null || context == null || binding == null) return found;
        string id = binding.Id;
        foreach (var issue in issues)
        {
            if (issue.Layout != layout && issue.Layout != null) continue;
            bool same = issue.Binding != null ? ReferenceEquals(issue.Binding, binding) && context.Matches(issue.ContextId)
                : !string.IsNullOrEmpty(id) && issue.BindingId == id && context.Matches(issue.ContextId);
            if (same) found.Add(issue);
        }
        return found;
    }

    /// <inheritdoc/>
    public override string ToString() => string.IsNullOrEmpty(Name) ? $"InputBindingLayout#{GetInstanceId()}" : Name;
}

/// <summary>Copy on write: what a layout overrides gets copies of its own, so editing them never changes the base.</summary>
internal static class LayoutCopy
{
    /// <summary>
    /// A copy of a modifier or trigger for a layout, with copies of everything inside it (conditions, sequences,
    /// curves), so editing it never changes the original; actions, contexts, configs, textures and scripts are shared.
    /// </summary>
    public static T Of<T>(T resource) where T : Resource => (T)CopyResource(resource, new System.Collections.Generic.Dictionary<Resource, Resource>());

    /// <summary>A copy as <see cref="Of{T}(T)"/>, noting every original and its copy in <paramref name="copies"/>.</summary>
    public static T Of<T>(T resource, System.Collections.Generic.Dictionary<Resource, Resource> copies) where T : Resource
        => (T)CopyResource(resource, copies ?? new System.Collections.Generic.Dictionary<Resource, Resource>());

    private static Resource CopyResource(Resource resource, System.Collections.Generic.Dictionary<Resource, Resource> done)
    {
        if (resource == null || resource is EnhancedInputResource or Texture or Script) return resource;
        if (done.TryGetValue(resource, out var already)) return already;
        var copy = (Resource)resource.Duplicate(false);
        done[resource] = copy;
        foreach (var property in copy.GetPropertyList())
        {
            var usage = (PropertyUsageFlags)property["usage"].AsInt32();
            var name = property["name"].AsStringName();
            if ((usage & PropertyUsageFlags.Storage) == 0 || name == "script") continue;
            var value = copy.Get(name);
            switch (value.VariantType)
            {
                case Variant.Type.Object when value.AsGodotObject() is Resource inner:
                    copy.Set(name, CopyResource(inner, done));
                    break;
                case Variant.Type.Array:
                {
                    // A shallow copy shares its lists: give the copy lists of its own.
                    var list = value.AsGodotArray().Duplicate();
                    for (int i = 0; i < list.Count; i++)
                        if (list[i].AsGodotObject() is Resource item) list[i] = CopyResource(item, done);
                    copy.Set(name, list);
                    break;
                }
                case Variant.Type.Dictionary:
                    copy.Set(name, value.AsGodotDictionary().Duplicate());
                    break;
            }
        }
        return copy;
    }

}

// A public read's copy of a list: read-only (a cast gives no way to change it) and the read's own, so it neither
// changes the authored list nor follows it. The elements are the same objects.
internal static class ReadOnlyCopy
{
    public static IReadOnlyList<T> Of<T>(IList<T> list)
    {
        int count = list?.Count ?? 0;
        if (count == 0) return System.Collections.ObjectModel.ReadOnlyCollection<T>.Empty;
        var copy = new T[count];
        list.CopyTo(copy, 0);
        return System.Array.AsReadOnly(copy);
    }
}
