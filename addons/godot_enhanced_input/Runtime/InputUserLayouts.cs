using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's binding layout: which layout it uses, and the effective binding
/// the one resolver gives for a binding as one context has it (§2.7). A handle under the lifecycle contract of the
/// user's feature objects: on a closed user, reads answer the base binding and changes throw
/// <see cref="ObjectDisposedException"/>; a disposed handle throws on every member.
/// </summary>
[GlobalClass]
public sealed partial class InputUserLayouts : RefCounted, IUserFeature
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserLayouts() => _a = new FeatureAccess(this, null, nameof(InputUserLayouts));

    internal InputUserLayouts(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserLayouts));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => FeatureSignals;

    internal static readonly StringName[] FeatureSignals = { SignalName.LayoutChanged };

    internal static void Forward(InputPlayer runtime, UserState state)
        => runtime.LayoutChanged += id => FeatureAccess.Signaled<InputUserLayouts>(state)?.EmitLayoutChangedSignal(id);

    /// <summary>Raised when the user's layout changed (empty: the base bindings).</summary>
    [Signal] public delegate void LayoutChangedEventHandler(string layoutId);

    /// <summary>The user (its tombstone once closed).</summary>
    [IgnoreMember]
    public InputUser User => _a.User;

    /// <summary>The layout the user uses, or null for the base bindings.</summary>
    [IgnoreMember]
    public InputBindingLayout Layout => _a.Reading?.Layout;

    /// <summary>The id of the layout the user uses (empty: the base bindings).</summary>
    [IgnoreMember]
    public string Id => _a.Reading?.LayoutId ?? string.Empty;

    /// <summary>The layouts the user's configuration offers.</summary>
    public IReadOnlyList<InputBindingLayout> Available => _a.Reading?.GetLayouts() ?? new List<InputBindingLayout>();

    /// <summary>Switches to a layout of the user's configuration by id or display name (empty: the base bindings).</summary>
    /// <exception cref="ArgumentException">The configuration has no such layout (nothing changes).</exception>
    [IgnoreMember]
    [UserChange]
    [ScriptIgnore("scripts pass the layout, its id or its name to set_layout")]
    public void Set(string idOrName)
    {
        if (!TrySet(idOrName)) throw new ArgumentException($"The configuration has no layout \"{idOrName}\".", nameof(idOrName));
    }

    /// <summary>Switches to a layout of the user's configuration by id or display name (empty: the base bindings). False, and nothing changes, when there is none.</summary>
    [IgnoreMember]
    [UserChange]
    [ScriptIgnore("set_layout takes an id or a name and answers false where TrySet does")]
    public bool TrySet(string idOrName) => _a.Changing().SetLayout(idOrName);

    /// <summary>Switches to a layout (null: the base bindings). Held bindings it changes end as <see cref="InputEndReason.LayoutChanged"/>.</summary>
    [IgnoreMember]
    [UserChange]
    [ScriptBind("set_layout", Via = nameof(ScriptSetLayout))]
    public void Set(InputBindingLayout layout) => _a.Changing().SetLayout(layout);

    /// <summary>Back to the base bindings (no layout).</summary>
    [IgnoreMember]
    [UserChange]
    public void UseBase() => _a.Changing().ResetLayout();

    /// <summary>
    /// A binding as the user reads it in <paramref name="context"/>: every field from the user's layout, its parents or the
    /// base binding (§2.7), then the user's profile. A rebound binding has <see cref="ResolvedBinding.IsRebound"/>, the
    /// profile's override as its <see cref="ResolvedBinding.Source"/> (a copy: change the profile through
    /// <see cref="InputUserRebinding"/>), the layout's own source as <see cref="ResolvedBinding.LayoutSource"/> (what a
    /// reset goes back to) and no prompt glyph. The base binding's own once closed. Its lists (modifiers, triggers,
    /// groups) are read-only copies taken now; the modifiers and triggers in them are the authored resources (see
    /// <see cref="ResolvedBinding.Modifiers"/>).
    /// </summary>
    [UserRead]
    [ScriptBind("resolve", Via = nameof(ScriptResolve))]
    public ResolvedBinding Resolve(EnhancedInputMappingContext context, ActionBinding binding) => Live(context, binding).Snapshot();

    /// <summary>A context's bindings as the user's layout has them (overrides applied, bindings it adds included); the base ones once closed.</summary>
    [UserRead]
    public IReadOnlyList<ActionBinding> GetBindings(EnhancedInputMappingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_a.Reading is { } runtime) return runtime.GetBindings(context);
        var bindings = new List<ActionBinding>();
        foreach (var binding in context.BindingList.Items)
            if (binding != null) bindings.Add(binding);
        return bindings;
    }

    /// <summary>An action's settings as the user's layout has them (modifiers, triggers, events, accumulation); the action's own once closed. Its lists are read-only copies taken now (see <see cref="ResolvedAction.Modifiers"/>).</summary>
    [UserRead]
    [ScriptBind("resolve_action", Via = nameof(ScriptResolveAction))]
    public ResolvedAction ResolveAction(EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return Live(action).Snapshot();
    }

    // The settings with the authored lists, never handed out as they are: ResolveAction snapshots them, resolve_action
    // copies them into arrays of its own. Resolved from the layout as it is now, as Resolve does for a binding: the
    // runtime's own cache holds what its plan was compiled with, until the next tick (a layout switched or edited since
    // would read as it was).
    private ResolvedAction Live(EnhancedInputAction action) => InputBindingLayout.ResolveActionLive(_a.Reading?.Layout, action);

    // The same for a binding (Resolve, resolve).
    private ResolvedBinding Live(EnhancedInputMappingContext context, ActionBinding binding)
    {
        var runtime = Effective(binding, context);
        return runtime != null ? runtime.ResolveEffectiveBinding(binding, context) : InputBindingLayout.ResolveLive(null, context, binding);
    }

    [IgnoreMember]
    private InputPlayer Effective(ActionBinding binding, EnhancedInputMappingContext context)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(context);
        return _a.Reading;
    }

    // ------------------------------------------------------------------
    //  GDScript: a layout is the resource, its id or its name; a resolved binding or action reads as a Dictionary.
    //  Generated from the members above; these adapters keep the script forms' arguments and schemas (D5).
    // ------------------------------------------------------------------

    // set_layout (not set, which would hide Godot's Object.set(property, value) from statically typed code): the
    // resource, its id or its name, or null ("" too) for the base bindings; false, with an error, when there is none.
    [IgnoreMember]
    private bool ScriptSetLayout(Variant layout, string method)
    {
        if (!_a.Open(method)) return false;
        switch (layout.VariantType)
        {
            case Variant.Type.Nil:
                UseBase();
                return true;
            case Variant.Type.Object when layout.AsGodotObject() is InputBindingLayout resource:
                Set(resource);
                return true;
            case Variant.Type.String or Variant.Type.StringName:
                if (TrySet(layout.AsString())) return true;
                _a.Error(method, $"the configuration has no layout \"{layout.AsString()}\".");
                return false;
            default:
                _a.Error(method, $"expected an InputBindingLayout, its id or its name, or null; got {(layout.VariantType == Variant.Type.Object ? layout.AsGodotObject()?.GetClass() ?? "a freed object" : layout.VariantType.ToString())}.");
                return false;
        }
    }

    // resolve: binding, source, layout_source, modifiers, triggers, enabled, prompt_glyph, groups, controllers, rebind_id,
    // is_rebindable, is_rebound, overridden, inherited, added_by, is_changed. Its modifiers and triggers are arrays of
    // its own (editing them changes nothing) holding the authored resources, as Resolve's lists do.
    [IgnoreMember]
    private Godot.Collections.Dictionary ScriptResolve(Variant context, ActionBinding binding, string method)
        => _a.Binding(binding, context, method, out var c) ? BindingData(Live(c, binding)) : null;

    // Built through ScriptData (#169): its own arrays are handed over, the Variants it makes released (SB059).
    private static Godot.Collections.Dictionary BindingData(in ResolvedBinding r) => new Godot.Collections.Dictionary()
        .Put("binding", r.Binding).Put("source", r.Source).Put("layout_source", r.LayoutSource)
        .PutOwned("modifiers", r.ModifierList.Duplicate()).PutOwned("triggers", r.TriggerList.Duplicate())
        .Put("enabled", r.Enabled).Put("prompt_glyph", r.PromptGlyph).Put("groups", (string[])(r.GroupList ?? Array.Empty<string>()).Clone())
        .Put("controllers", (long)r.Controllers).Put("rebind_id", r.RebindId ?? string.Empty).Put("is_rebindable", r.IsRebindable)
        .Put("is_rebound", r.IsRebound).Put("overridden", (long)r.Overridden).Put("inherited", (long)r.Inherited)
        .Put("added_by", r.AddedBy).Put("is_changed", r.IsChanged);

    // resolve_action: action, modifiers, triggers, events, accumulation, overridden, inherited, is_changed. Its arrays
    // are its own, holding the authored resources, as ResolveAction's lists do.
    [IgnoreMember]
    private Godot.Collections.Dictionary ScriptResolveAction(Variant action, string method)
    {
        if (_a.Action(action, method) is not { } a) return null;
        var r = Live(a);
        return new Godot.Collections.Dictionary()
            .Put("action", a).PutOwned("modifiers", r.ModifierList.Duplicate()).PutOwned("triggers", r.TriggerList.Duplicate())
            .PutOwned("events", r.EventList.Duplicate()).Put("accumulation", (int)r.Accumulation).Put("overridden", (long)r.Overridden)
            .Put("inherited", (long)r.Inherited).Put("is_changed", r.IsChanged);
    }
}
