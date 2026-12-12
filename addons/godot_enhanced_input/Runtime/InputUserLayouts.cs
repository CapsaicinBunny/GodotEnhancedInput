using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's binding layout (api-proposal.md §2.3, module "Layouts"): which layout it uses, and the effective binding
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
    /// The binding as the user's layout authors it, before the user's profile: every field from the layout, its parents
    /// or the base binding (§2.7); the base binding's own once closed. A rebind is not applied (the source is the one a
    /// reset goes back to): <see cref="ResolveEffectiveBinding"/> gives the binding as the user reads it.
    /// </summary>
    [UserRead]
    public ResolvedBinding ResolveBinding(ActionBinding binding, EnhancedInputMappingContext context)
    {
        var runtime = Effective(binding, context);
        return runtime != null ? runtime.ResolveBinding(binding, context) : InputBindingLayout.Resolve(null, context, binding);
    }

    /// <summary>
    /// The binding fully resolved, as the user reads it: <see cref="ResolveBinding"/>, then the user's profile. A rebound
    /// binding has <see cref="ResolvedBinding.IsRebound"/>, the profile's override as its source (a copy: change the
    /// profile through <see cref="InputUserRebinding"/>) and no prompt glyph. The base binding's own once closed.
    /// </summary>
    [UserRead]
    public ResolvedBinding ResolveEffectiveBinding(ActionBinding binding, EnhancedInputMappingContext context)
    {
        var runtime = Effective(binding, context);
        return runtime != null ? runtime.ResolveEffectiveBinding(binding, context) : InputBindingLayout.Resolve(null, context, binding);
    }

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

    /// <summary>The binding's triggers as the user's layout has them in <paramref name="context"/> (a copy).</summary>
    [UserRead]
    public Godot.Collections.Array<InputTrigger> GetEffectiveTriggers(ActionBinding binding, EnhancedInputMappingContext context)
        => new(Effective(binding, context)?.GetEffectiveTriggers(binding, context) ?? binding.Triggers);

    /// <summary>The binding's own prompt glyph as the user's layout has it in <paramref name="context"/>, or null.</summary>
    [UserRead]
    public Texture2D GetEffectivePromptGlyph(ActionBinding binding, EnhancedInputMappingContext context)
    {
        var runtime = Effective(binding, context);
        return runtime != null ? runtime.GetEffectivePromptGlyph(binding, context) : binding.PromptGlyph;
    }

    /// <summary>The binding's rebind id as the user's layout has it in <paramref name="context"/>.</summary>
    [UserRead]
    public string GetEffectiveRebindId(ActionBinding binding, EnhancedInputMappingContext context)
        => Effective(binding, context)?.GetEffectiveRebindId(binding, context) ?? binding.RebindId;

    /// <summary>The binding's groups as the user's layout has them in <paramref name="context"/> (a copy).</summary>
    [UserRead]
    public string[] GetEffectiveGroups(ActionBinding binding, EnhancedInputMappingContext context)
        => (string[])(Effective(binding, context)?.GetEffectiveGroups(binding, context) ?? binding.Groups ?? Array.Empty<string>()).Clone();

    /// <summary>The controllers the binding is limited to as the user's layout has it in <paramref name="context"/>.</summary>
    [UserRead]
    public ControllerTypes GetEffectiveControllers(ActionBinding binding, EnhancedInputMappingContext context)
    {
        var runtime = Effective(binding, context);
        return runtime != null ? runtime.GetEffectiveControllers(binding, context) : binding.Controllers;
    }

    /// <summary>An action's settings as the user's layout has them (the action's own once closed).</summary>
    [UserRead]
    public ResolvedAction GetEffectiveActionSettings(EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var runtime = _a.Reading;
        return runtime != null ? runtime.GetEffectiveActionSettings(action) : InputBindingLayout.ResolveAction(null, action);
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

    /// <summary>GDScript: the binding as the layout authors it in a context, before the profile, as a Dictionary (binding, source, modifiers, triggers, enabled, prompt_glyph, groups, controllers, rebind_id, rebound).</summary>
    [UserRead]
    public Godot.Collections.Dictionary resolve_binding(ActionBinding binding, Variant context)
        => _a.Binding(binding, context, "resolve_binding", out var c) ? BindingData(ResolveBinding(binding, c)) : null;

    /// <summary>GDScript: the binding fully resolved in a context (the layout, then the profile), as <see cref="resolve_binding"/>'s Dictionary.</summary>
    [UserRead]
    public Godot.Collections.Dictionary resolve_effective_binding(ActionBinding binding, Variant context)
        => _a.Binding(binding, context, "resolve_effective_binding", out var c) ? BindingData(ResolveEffectiveBinding(binding, c)) : null;

    private static Godot.Collections.Dictionary BindingData(ResolvedBinding r) => new()
    {
        ["binding"] = r.Binding, ["source"] = r.Source, ["modifiers"] = r.Modifiers, ["triggers"] = r.Triggers, ["enabled"] = r.Enabled,
        ["prompt_glyph"] = r.PromptGlyph, ["groups"] = r.Groups ?? Array.Empty<string>(), ["controllers"] = (long)r.Controllers,
        ["rebind_id"] = r.RebindId ?? string.Empty, ["rebound"] = r.IsRebound,
    };

    /// <summary>GDScript: a context's bindings as the layout has them.</summary>
    [UserRead]
    public Godot.Collections.Array<ActionBinding> get_bindings(Variant context)
        => _a.Context(context, "get_bindings") is { } c ? new(GetBindings(c)) : new();

    /// <summary>GDScript: the binding's triggers in a context (a copy).</summary>
    [UserRead]
    public Godot.Collections.Array<InputTrigger> get_effective_triggers(ActionBinding binding, Variant context)
        => _a.Binding(binding, context, "get_effective_triggers", out var c) ? GetEffectiveTriggers(binding, c) : new();

    /// <summary>GDScript: the binding's own prompt glyph in a context, or null.</summary>
    [UserRead]
    public Texture2D get_effective_prompt_glyph(ActionBinding binding, Variant context)
        => _a.Binding(binding, context, "get_effective_prompt_glyph", out var c) ? GetEffectivePromptGlyph(binding, c) : null;

    /// <summary>GDScript: the binding's rebind id in a context.</summary>
    [UserRead]
    public string get_effective_rebind_id(ActionBinding binding, Variant context)
        => _a.Binding(binding, context, "get_effective_rebind_id", out var c) ? GetEffectiveRebindId(binding, c) ?? string.Empty : string.Empty;

    /// <summary>GDScript: the binding's groups in a context.</summary>
    [UserRead]
    public string[] get_effective_groups(ActionBinding binding, Variant context)
        => _a.Binding(binding, context, "get_effective_groups", out var c) ? GetEffectiveGroups(binding, c) : Array.Empty<string>();

    /// <summary>GDScript: the controllers the binding is limited to in a context (<see cref="ControllerTypes"/> flags).</summary>
    [UserRead]
    public long get_effective_controllers(ActionBinding binding, Variant context)
        => _a.Binding(binding, context, "get_effective_controllers", out var c) ? (long)GetEffectiveControllers(binding, c) : 0;

    /// <summary>GDScript: an action's settings as the layout has them, as a Dictionary (modifiers, triggers, accumulation).</summary>
    [UserRead]
    public Godot.Collections.Dictionary get_effective_action_settings(Variant action)
    {
        if (_a.Action(action, "get_effective_action_settings") is not { } a) return null;
        var r = GetEffectiveActionSettings(a);
        return new Godot.Collections.Dictionary
        {
            ["modifiers"] = r.Modifiers ?? a.Modifiers, ["triggers"] = r.Triggers ?? a.Triggers, ["accumulation"] = (int)r.Accumulation,
        };
    }
}
