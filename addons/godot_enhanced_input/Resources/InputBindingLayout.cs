using System.Collections.Generic;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>
/// A binding as a layout resolves it: what it reads, its modifiers and triggers, whether it is used and its
/// glyph, and where each came from (see <see cref="InputBindingLayout.Resolve"/>).
/// </summary>
public readonly struct ResolvedBinding
{
    /// <summary>The binding.</summary>
    public ActionBinding Binding { get; init; }

    /// <summary>What it reads.</summary>
    public InputSource Source { get; init; }

    /// <summary>Its modifier chain.</summary>
    public Array<InputModifier> Modifiers { get; init; }

    /// <summary>Its triggers.</summary>
    public Array<InputTrigger> Triggers { get; init; }

    /// <summary>Whether it is used.</summary>
    public bool Enabled { get; init; }

    /// <summary>The glyph its prompts show (null: automatic).</summary>
    public Texture2D PromptGlyph { get; init; }

    /// <summary>The properties the layout itself overrides.</summary>
    public BindingOverrideFields Overridden { get; init; }

    /// <summary>The properties a layout it inherits from overrides.</summary>
    public BindingOverrideFields Inherited { get; init; }

    /// <summary>The layout the binding exists in only (it was added there), or null when it is the context's own.</summary>
    public InputBindingLayout AddedBy { get; init; }

    /// <summary>Whether anything differs from the binding itself (overridden here or above, or added by a layout).</summary>
    public bool IsChanged => Overridden != BindingOverrideFields.None || Inherited != BindingOverrideFields.None || AddedBy != null;
}

/// <summary>A problem in a configuration's layouts (see <see cref="InputBindingLayout.Validate"/>).</summary>
public sealed class LayoutIssue
{
    internal LayoutIssue(InputBindingLayout layout, bool isError, string message, string contextId = "", string bindingId = "")
    {
        Layout = layout;
        IsError = isError;
        Message = message;
        ContextId = contextId ?? string.Empty;
        BindingId = bindingId ?? string.Empty;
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

    /// <inheritdoc/>
    public override string ToString() => $"{(IsError ? "Error" : "Warning")}: {Message}";
}

/// <summary>
/// An alternate binding layout ("Southpaw", "Bumper jumper", an accessibility layout): sparse overrides of the
/// configuration's bindings, and bindings of its own, that a player switches to with
/// <see cref="InputPlayer.SetLayout(string)"/>. Actions and contexts are shared by every layout; a layout only
/// changes bindings — what they read, their modifiers and triggers (sequences included), whether they are used and
/// their glyph — one property at a time, so whatever it does not override follows its <see cref="Parent"/> (or the
/// bindings themselves): edit the base, and every layout that inherits the change gets it. The base bindings are
/// the default layout and need no resource. Layouts belong to an <see cref="EnhancedInputConfig"/>
/// (<see cref="EnhancedInputConfig.Layouts"/>). Bindings are matched by <see cref="ActionBinding.Id"/>, which
/// <see cref="ActionBinding.EnsureId"/> pins when a layout first overrides one.
/// <code>
/// player.SetLayout("southpaw");
/// player.ResetLayout();          // back to the base bindings
/// </code>
/// </summary>
[Tool]
[GlobalClass]
public partial class InputBindingLayout : Resource
{
    /// <summary>The longest chain of parents followed (a cycle stops there).</summary>
    public const int MaxDepth = 32;

    /// <summary>Stable identifier ("southpaw"): what <see cref="InputPlayer.SetLayout(string)"/> and saved settings use.</summary>
    [Export] public string Id { get; set; } = string.Empty;

    /// <summary>The name shown in menus (falls back to <see cref="Id"/>).</summary>
    [Export] public string DisplayName { get; set; } = string.Empty;

    /// <summary>What the layout is for.</summary>
    [Export(PropertyHint.MultilineText)] public string Description { get; set; } = string.Empty;

    /// <summary>The layout it inherits from (null: the base bindings).</summary>
    [Export] public InputBindingLayout Parent { get; set; }

    /// <summary>What it changes, per context.</summary>
    [Export] public Array<ContextLayoutOverride> Overrides { get; set; } = new();

    /// <summary>Goes up whenever the layout is changed through its methods (players compile it again).</summary>
    public int Version { get; private set; }

    /// <summary>Tells players using this layout (or one inheriting from it) that it was changed in place.</summary>
    public void NotifyChanged() => Version++;

    /// <summary>The name shown in menus.</summary>
    public string Name => string.IsNullOrEmpty(DisplayName) ? Id : DisplayName;

    /// <summary>Whether a text is this layout's id or display name.</summary>
    public bool Matches(string idOrName) => !string.IsNullOrEmpty(idOrName) && (idOrName == Id || idOrName == DisplayName);

    // ------------------------------------------------------------------
    //  Inheritance
    // ------------------------------------------------------------------

    /// <summary>This layout, then its parent, its parent's parent… (stops at a cycle or after <see cref="MaxDepth"/>).</summary>
    public List<InputBindingLayout> Chain()
    {
        var chain = new List<InputBindingLayout>();
        for (var layout = this; layout != null && chain.Count < MaxDepth && !chain.Contains(layout); layout = layout.Parent) chain.Add(layout);
        return chain;
    }

    /// <summary>Whether following the parents comes back to a layout already passed.</summary>
    public bool HasCycle
    {
        get
        {
            var seen = new HashSet<InputBindingLayout>();
            for (var layout = this; layout != null; layout = layout.Parent)
                if (!seen.Add(layout) || seen.Count > MaxDepth) return true;
            return false;
        }
    }

    /// <summary>Whether this layout inherits (directly or not) from another.</summary>
    public bool InheritsFrom(InputBindingLayout other)
    {
        if (other == null) return false;
        var chain = Chain();
        return chain.IndexOf(other) > 0;
    }

    /// <summary>
    /// Changes whenever this layout or one it inherits from changes (its version, its parent, how many
    /// overrides it has): what a player compares to know its bindings must be compiled again.
    /// </summary>
    public long Signature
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
            }
            return signature;
        }
    }

    // ------------------------------------------------------------------
    //  Resolving
    // ------------------------------------------------------------------

    /// <summary>The overrides of a context (null when the layout does not change it).</summary>
    public ContextLayoutOverride ForContext(EnhancedInputMappingContext context)
    {
        if (context == null) return null;
        foreach (var o in Overrides)
            if (o != null && o.IsFor(context)) return o;
        return null;
    }

    /// <summary>
    /// The override of a binding in this layout alone: the one in its context's overrides, else one for the same
    /// binding id in another context (bindings that share an id, like rebinding slots, are changed together).
    /// </summary>
    public BindingLayoutOverride FindOverride(EnhancedInputMappingContext context, ActionBinding binding)
    {
        string id = binding?.Id;
        if (string.IsNullOrEmpty(id)) return null;
        var own = ForContext(context)?.Find(id);
        if (own != null) return own;
        foreach (var o in Overrides)
        {
            var found = o?.Find(id);
            if (found != null) return found;
        }
        return null;
    }

    /// <summary>
    /// A binding as this layout resolves it: each property from the nearest layout of the chain that overrides
    /// it, else from the binding. <paramref name="context"/> may be null (the binding is then matched by id alone).
    /// </summary>
    public ResolvedBinding Resolve(EnhancedInputMappingContext context, ActionBinding binding) => Resolve(this, context, binding);

    /// <summary>A binding as a layout resolves it; a null layout resolves it as it is (the base bindings).</summary>
    public static ResolvedBinding Resolve(InputBindingLayout layout, EnhancedInputMappingContext context, ActionBinding binding)
    {
        if (binding == null) return default;
        InputSource source = binding.Source;
        var modifiers = binding.Modifiers;
        var triggers = binding.Triggers;
        bool enabled = true;
        var glyph = binding.PromptGlyph;
        var overridden = BindingOverrideFields.None;
        var inherited = BindingOverrideFields.None;
        InputBindingLayout addedBy = null;
        if (layout != null)
        {
            var chain = layout.Chain();
            var done = BindingOverrideFields.None;
            for (int i = 0; i < chain.Count; i++)
            {
                var o = chain[i].FindOverride(context, binding);
                if (o != null)
                {
                    var take = o.Fields & ~done;
                    if ((take & BindingOverrideFields.Source) != 0) source = o.Source;
                    if ((take & BindingOverrideFields.Modifiers) != 0) modifiers = o.Modifiers;
                    if ((take & BindingOverrideFields.Triggers) != 0) triggers = o.Triggers;
                    if ((take & BindingOverrideFields.Enabled) != 0) enabled = o.Enabled;
                    if ((take & BindingOverrideFields.Glyph) != 0) glyph = o.PromptGlyph;
                    if (i == 0) overridden |= take;
                    else inherited |= take;
                    done |= take;
                }
                if (addedBy == null && context != null && chain[i].ForContext(context) is { } own && own.Added.Contains(binding)) addedBy = chain[i];
            }
        }
        return new ResolvedBinding
        {
            Binding = binding, Source = source, Modifiers = modifiers ?? new Array<InputModifier>(), Triggers = triggers ?? new Array<InputTrigger>(),
            Enabled = enabled, PromptGlyph = glyph, Overridden = overridden, Inherited = inherited, AddedBy = addedBy,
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
        foreach (var binding in context.Bindings)
            if (binding != null) all.Add(binding);
        if (layout != null) all.AddRange(layout.AddedBindings(context));
        return all;
    }

    /// <summary>How many bindings this layout itself changes or adds (inherited changes are not counted).</summary>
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
            return count;
        }
    }

    // ------------------------------------------------------------------
    //  Editing (each change bumps Version)
    // ------------------------------------------------------------------

    /// <summary>The overrides of a context, made when <paramref name="create"/> and missing.</summary>
    public ContextLayoutOverride ContextOverride(EnhancedInputMappingContext context, bool create)
    {
        var found = ForContext(context);
        if (found != null || !create || context == null) return found;
        found = new ContextLayoutOverride { ContextId = context.Id };
        Overrides.Add(found);
        Version++;
        return found;
    }

    /// <summary>
    /// This layout's override of a binding, made when <paramref name="create"/> and missing (the binding is
    /// then given a stable id, see <see cref="ActionBinding.EnsureId"/>).
    /// </summary>
    public BindingLayoutOverride GetOverride(EnhancedInputMappingContext context, ActionBinding binding, bool create)
    {
        if (binding == null) return null;
        if (create) binding.EnsureId();
        var found = FindOverride(context, binding);
        if (found != null || !create) return found;
        var own = ContextOverride(context, true);
        if (own == null) return null;
        found = new BindingLayoutOverride { BindingId = binding.Id };
        own.Bindings.Add(found);
        Version++;
        return found;
    }

    /// <summary>Overrides what a binding reads in this layout.</summary>
    public void SetSource(EnhancedInputMappingContext context, ActionBinding binding, InputSource source)
    {
        var o = GetOverride(context, binding, true);
        if (o == null) return;
        o.Source = source;
        o.Fields |= BindingOverrideFields.Source;
        Version++;
    }

    /// <summary>Overrides a binding's modifier chain in this layout (an empty chain is an override too).</summary>
    public void SetModifiers(EnhancedInputMappingContext context, ActionBinding binding, IEnumerable<InputModifier> modifiers)
    {
        var o = GetOverride(context, binding, true);
        if (o == null) return;
        o.Modifiers = new Array<InputModifier>(modifiers ?? System.Array.Empty<InputModifier>());
        o.Fields |= BindingOverrideFields.Modifiers;
        Version++;
    }

    /// <summary>Overrides a binding's triggers in this layout (an empty list is an override too).</summary>
    public void SetTriggers(EnhancedInputMappingContext context, ActionBinding binding, IEnumerable<InputTrigger> triggers)
    {
        var o = GetOverride(context, binding, true);
        if (o == null) return;
        o.Triggers = new Array<InputTrigger>(triggers ?? System.Array.Empty<InputTrigger>());
        o.Fields |= BindingOverrideFields.Triggers;
        Version++;
    }

    /// <summary>Uses or disables a binding in this layout (disabling never removes the binding itself).</summary>
    public void SetEnabled(EnhancedInputMappingContext context, ActionBinding binding, bool enabled)
    {
        var o = GetOverride(context, binding, true);
        if (o == null) return;
        o.Enabled = enabled;
        o.Fields |= BindingOverrideFields.Enabled;
        Version++;
    }

    /// <summary>Overrides the glyph a binding's prompts show in this layout (null: automatic).</summary>
    public void SetGlyph(EnhancedInputMappingContext context, ActionBinding binding, Texture2D glyph)
    {
        var o = GetOverride(context, binding, true);
        if (o == null) return;
        o.PromptGlyph = glyph;
        o.Fields |= BindingOverrideFields.Glyph;
        Version++;
    }

    /// <summary>
    /// Inherits some (default: all) of a binding's properties again: this layout's override of them is removed,
    /// and the override itself when nothing is left of it. False when there was nothing to reset.
    /// </summary>
    public bool Reset(EnhancedInputMappingContext context, ActionBinding binding, BindingOverrideFields fields = (BindingOverrideFields)~0)
    {
        var o = FindOverride(context, binding);
        if (o == null || (o.Fields & fields) == 0) return false;
        o.Fields &= ~fields;
        if (o.IsEmpty) RemoveOverride(o);
        Version++;
        return true;
    }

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
    public ActionBinding AddBinding(EnhancedInputMappingContext context, ActionBinding binding)
    {
        if (binding == null) return null;
        var own = ContextOverride(context, true);
        if (own == null) return null;
        binding.EnsureId();
        if (!own.Added.Contains(binding)) own.Added.Add(binding);
        Version++;
        return binding;
    }

    /// <summary>
    /// Deletes a binding this layout added (and its overrides here). Bindings of the context itself, or added by
    /// a parent layout, are not deleted: disable them with <see cref="SetEnabled"/>. False when it was not added here.
    /// </summary>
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
    public void ResetAll()
    {
        Overrides.Clear();
        Version++;
    }

    /// <summary>
    /// A sibling of this layout: the same parent, a copy of this layout's own overrides and added bindings (not
    /// of what it inherits), independent from then on. The modifiers, triggers and sources the copies use are
    /// shared until one of the layouts replaces them.
    /// </summary>
    public InputBindingLayout DuplicateLayout(string id, string displayName = null)
    {
        var copy = new InputBindingLayout { Id = id ?? string.Empty, DisplayName = displayName ?? string.Empty, Description = Description, Parent = Parent };
        foreach (var context in Overrides)
        {
            if (context == null) continue;
            var c = new ContextLayoutOverride { ContextId = context.ContextId };
            foreach (var o in context.Bindings)
                if (o != null)
                    c.Bindings.Add(new BindingLayoutOverride
                    {
                        BindingId = o.BindingId, Fields = o.Fields, Source = o.Source, Enabled = o.Enabled, PromptGlyph = o.PromptGlyph,
                        Modifiers = new Array<InputModifier>(o.Modifiers), Triggers = new Array<InputTrigger>(o.Triggers),
                    });
            foreach (var binding in context.Added)
                if (binding != null) c.Added.Add(binding.CopyBinding());
            copy.Overrides.Add(c);
        }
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
        }

        // Overrides tell bindings apart by id: two bindings of a context with the same id would change together.
        if (layouts.Count > 0)
            foreach (var context in config.Contexts)
            {
                if (context == null) continue;
                var seen = new HashSet<string>();
                foreach (var binding in context.Bindings)
                {
                    string id = binding?.Id;
                    if (string.IsNullOrEmpty(id) || seen.Add(id)) continue;
                    issues.Add(new LayoutIssue(null, false, $"Two bindings of '{context.Name}' share the id '{id}': a layout overriding one changes both.", context.Id, id));
                }
            }
        return issues;
    }

    /// <inheritdoc/>
    public override string ToString() => string.IsNullOrEmpty(Name) ? $"InputBindingLayout#{GetInstanceId()}" : Name;
}
