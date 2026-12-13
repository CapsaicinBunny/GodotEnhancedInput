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
    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserLayouts() => _a = new FeatureAccess(this, null, nameof(InputUserLayouts));

    internal InputUserLayouts(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserLayouts));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => FeatureSignals;

    internal static readonly StringName[] FeatureSignals = { SignalName.LayoutChanged };

    internal static void Forward(InputPlayer runtime, UserState state)
        => runtime.LayoutChanged += id => FeatureAccess.Signaled<InputUserLayouts>(state)?.EmitSignal(SignalName.LayoutChanged, id);

    /// <summary>Raised when the user's layout changed (empty: the base bindings).</summary>
    [Signal] public delegate void LayoutChangedEventHandler(string layoutId);

    /// <summary>The user (its tombstone once closed).</summary>
    public InputUser User => _a.User;

    /// <summary>The layout the user uses, or null for the base bindings.</summary>
    public InputBindingLayout Layout => _a.Reading?.Layout;

    /// <summary>The id of the layout the user uses (empty: the base bindings).</summary>
    public string Id => _a.Reading?.LayoutId ?? string.Empty;

    /// <summary>The layouts the user's configuration offers.</summary>
    public IReadOnlyList<InputBindingLayout> Available => _a.Reading?.GetLayouts() ?? new List<InputBindingLayout>();

    /// <summary>Switches to a layout of the user's configuration by id or display name (empty: the base bindings).</summary>
    /// <exception cref="ArgumentException">The configuration has no such layout (nothing changes).</exception>
    [UserChange]
    public void Set(string idOrName)
    {
        if (!TrySet(idOrName)) throw new ArgumentException($"The configuration has no layout \"{idOrName}\".", nameof(idOrName));
    }

    /// <summary>Switches to a layout of the user's configuration by id or display name (empty: the base bindings). False, and nothing changes, when there is none.</summary>
    [UserChange]
    public bool TrySet(string idOrName) => _a.Changing().SetLayout(idOrName);

    /// <summary>Switches to a layout (null: the base bindings). Held bindings it changes end as <see cref="InputEndReason.LayoutChanged"/>.</summary>
    [UserChange]
    public void Set(InputBindingLayout layout) => _a.Changing().SetLayout(layout);

    /// <summary>Back to the base bindings (no layout).</summary>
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
    public ResolvedBinding Resolve(EnhancedInputMappingContext context, ActionBinding binding) => Live(context, binding).Snapshot();

    /// <summary>A context's bindings as the user's layout has them (overrides applied, bindings it adds included); the base ones once closed.</summary>
    [UserRead]
    public IReadOnlyList<ActionBinding> GetBindings(EnhancedInputMappingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_a.Reading is { } runtime) return runtime.GetBindings(context);
        var bindings = new List<ActionBinding>();
        foreach (var binding in context.Bindings)
            if (binding != null) bindings.Add(binding);
        return bindings;
    }

    /// <summary>An action's settings as the user's layout has them (modifiers, triggers, events, accumulation); the action's own once closed. Its lists are read-only copies taken now (see <see cref="ResolvedAction.Modifiers"/>).</summary>
    [UserRead]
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

    private InputPlayer Effective(ActionBinding binding, EnhancedInputMappingContext context)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(context);
        return _a.Reading;
    }

    // ------------------------------------------------------------------
    //  GDScript: a context is the resource, its id or its name
    // ------------------------------------------------------------------

    /// <summary>GDScript: the user.</summary>
    [UserRead]
    public InputUser get_user() => User;

    /// <summary>GDScript: the layout, or null.</summary>
    [UserRead]
    public InputBindingLayout get_layout() => Layout;

    /// <summary>GDScript: the layout's id ("" for the base bindings).</summary>
    [UserRead]
    public string get_id() => Id;

    /// <summary>GDScript: the layouts the configuration offers.</summary>
    [UserRead]
    public Godot.Collections.Array<InputBindingLayout> get_available() => new(Available);

    /// <summary>
    /// GDScript: switches to a layout, given as the resource, its id or its name ("" or null for the base bindings).
    /// False, with an error, when there is none or the user is not open. Named <c>set_layout</c>, not <c>set</c>: a
    /// script method named <c>set</c> hides Godot's own <c>Object.set(property, value)</c> from statically typed code.
    /// </summary>
    [UserChange]
    public bool set_layout(Variant layout)
    {
        if (!_a.Open("set_layout")) return false;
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
                _a.Error("set_layout", $"the configuration has no layout \"{layout.AsString()}\".");
                return false;
            default:
                _a.Error("set_layout", $"expected an InputBindingLayout, its id or its name, or null; got {(layout.VariantType == Variant.Type.Object ? layout.AsGodotObject()?.GetClass() ?? "a freed object" : layout.VariantType.ToString())}.");
                return false;
        }
    }

    /// <summary>GDScript: back to the base bindings. False, with an error, on a closed user.</summary>
    [UserChange]
    public bool use_base() => _a.Change("use_base", UseBase);

    /// <summary>
    /// GDScript: a binding as the user reads it in a context (the layout, then the profile), as a Dictionary: binding,
    /// source, layout_source, modifiers, triggers, enabled, prompt_glyph, groups, controllers, rebind_id, is_rebindable,
    /// is_rebound, overridden, inherited, added_by, is_changed. Its modifiers and triggers are arrays of its own (editing
    /// them changes nothing) holding the authored resources, as <see cref="Resolve"/>'s lists do.
    /// </summary>
    [UserRead]
    public Godot.Collections.Dictionary resolve(Variant context, ActionBinding binding)
        => _a.Binding(binding, context, "resolve", out var c) ? BindingData(Live(c, binding)) : null;

    private static Godot.Collections.Dictionary BindingData(in ResolvedBinding r) => new()
    {
        ["binding"] = r.Binding, ["source"] = r.Source, ["layout_source"] = r.LayoutSource, ["modifiers"] = r.ModifierList.Duplicate(), ["triggers"] = r.TriggerList.Duplicate(),
        ["enabled"] = r.Enabled, ["prompt_glyph"] = r.PromptGlyph, ["groups"] = (string[])(r.GroupList ?? Array.Empty<string>()).Clone(),
        ["controllers"] = (long)r.Controllers, ["rebind_id"] = r.RebindId ?? string.Empty, ["is_rebindable"] = r.IsRebindable,
        ["is_rebound"] = r.IsRebound, ["overridden"] = (long)r.Overridden, ["inherited"] = (long)r.Inherited,
        ["added_by"] = r.AddedBy, ["is_changed"] = r.IsChanged,
    };

    /// <summary>GDScript: a context's bindings as the layout has them.</summary>
    [UserRead]
    public Godot.Collections.Array<ActionBinding> get_bindings(Variant context)
        => _a.Context(context, "get_bindings") is { } c ? new(GetBindings(c)) : new();

    /// <summary>GDScript: an action's settings as the layout has them, as a Dictionary (action, modifiers, triggers, events, accumulation, overridden, inherited, is_changed). Its arrays are its own, holding the authored resources, as <see cref="ResolveAction"/>'s lists do.</summary>
    [UserRead]
    public Godot.Collections.Dictionary resolve_action(Variant action)
    {
        if (_a.Action(action, "resolve_action") is not { } a) return null;
        var r = Live(a);
        return new Godot.Collections.Dictionary
        {
            ["action"] = a, ["modifiers"] = r.ModifierList.Duplicate(), ["triggers"] = r.TriggerList.Duplicate(),
            ["events"] = r.EventList.Duplicate(), ["accumulation"] = (int)r.Accumulation, ["overridden"] = (long)r.Overridden,
            ["inherited"] = (long)r.Inherited, ["is_changed"] = r.IsChanged,
        };
    }
}
