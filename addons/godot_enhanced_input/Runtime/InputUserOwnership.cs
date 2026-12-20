using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's explicit owners: which binding owns a structured action whose ownership is
/// <see cref="BindingOwnership.Explicit"/> (which hand holds the tool, which pen draws). Production behavior, not a
/// diagnostic. A binding is named by its address (a context plus the binding's id), never by the resource. The
/// selection stays when its binding goes away: the action then has no value, its activation ending with the reason
/// that took the binding away, never as a release, and the binding owns again when it is effective again. Not
/// recorded: a replay sets them again. A handle under the lifecycle contract of the user's feature objects.
/// </summary>
[GlobalClass]
public sealed partial class InputUserOwnership : RefCounted, IUserFeature
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserOwnership() => _a = new FeatureAccess(this, null, nameof(InputUserOwnership));

    internal InputUserOwnership(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserOwnership));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => Array.Empty<StringName>();

    /// <summary>The user (its tombstone once closed).</summary>
    [IgnoreMember]
    public InputUser User => _a.User;

    /// <summary>
    /// Makes one binding the owner of the action: its sample is the action's value from the next evaluation on. A binding
    /// of a context that is not active is accepted: the selection waits for it.
    /// </summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    /// <exception cref="InvalidOperationException">The action's ownership is not <see cref="BindingOwnership.Explicit"/>.</exception>
    /// <exception cref="ArgumentException">The address is not a binding of that action in the user's configuration or active contexts.</exception>
    [UserChange]
    [ScriptBind("select_binding", Via = nameof(ScriptSelectBinding))]
    public void SelectBinding(EnhancedInputAction action, BindingAddress binding)
    {
        var runtime = Explicit(action);
        if (!binding.IsValid || !Holds(action, binding))
            throw new ArgumentException($"{binding} is not a binding of {action} in the user's configuration or active contexts.", nameof(binding));
        runtime.SetExplicitOwner(action, binding, injection: false);
    }

    /// <summary>Makes the injected input the owner of the action: only injected values reach it.</summary>
    /// <exception cref="InvalidOperationException">The action's ownership is not <see cref="BindingOwnership.Explicit"/>.</exception>
    [IgnoreMember]
    [UserChange]
    public void SelectInjection(EnhancedInputAction action) => Explicit(action).SetExplicitOwner(action, default, injection: true);

    /// <summary>Selects no owner: no binding gives the action a value, and injected input neither.</summary>
    [IgnoreMember]
    [UserChange]
    public void Clear(EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        _a.Changing().SetExplicitOwner(action, default, injection: false);
    }

    /// <summary>The selection for an action (none on a closed user).</summary>
    [UserRead]
    [ScriptBind("get_owner", Via = nameof(ScriptGetOwner))]
    public ExplicitOwner Get(EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return _a.Reading?.ExplicitOwnerOf(action) ?? default;
    }

    [IgnoreMember]
    private InputPlayer Explicit(EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var runtime = _a.Changing();
        if (action.EffectiveOwnership != BindingOwnership.Explicit)
            throw new InvalidOperationException($"{action}'s ownership is {action.EffectiveOwnership}, not Explicit: it has no owner to select.");
        return runtime;
    }

    // Whether the address names a binding of the action, in the configuration's contexts or the active ones: the
    // context's own bindings, those the user's layout gives it, and those any layout of the configuration adds to it
    // (a selection may wait for its layout as for its context).
    private bool Holds(EnhancedInputAction action, BindingAddress address)
    {
        var user = _a.User;
        var runtime = _a.Reading;
        bool Match(IEnumerable<ActionBinding> bindings)
        {
            foreach (var binding in bindings)
                if (binding != null && ReferenceEquals(binding.Action, action) && binding.Id == address.BindingId) return true;
            return false;
        }
        bool Known(EnhancedInputMappingContext c)
        {
            if (!ReferenceEquals(c, address.Context)) return false;
            if (Match(c.BindingList.Items) || (runtime != null && Match(runtime.GetBindings(c)))) return true;
            if (user.Configuration is { } config)
                foreach (var layout in config.Layouts)
                    if (layout != null && Match(layout.AddedBindings(c))) return true;
            return false;
        }
        foreach (var context in user.Contexts) if (Known(context)) return true;
        if (user.Configuration is { } config)
        {
            foreach (var context in config.Contexts) if (Known(context)) return true;
            foreach (var context in config.StartupContexts) if (Known(context)) return true;
        }
        return false;
    }

    // ------------------------------------------------------------------
    //  GDScript: a binding is named by its context and id; the selection reads as a Dictionary. Generated from the
    //  members above through these adapters.
    // ------------------------------------------------------------------

    // select_binding: makes the binding binding_id of a context the owner; false, with an error, when it cannot.
    [IgnoreMember]
    private bool ScriptSelectBinding(Variant action, Variant context, string bindingId, string method)
    {
        _a.Changing();   // a closed user is reported before the arguments
        if (_a.Action(action, method) is not { } a || _a.Context(context, method) is not { } c || !_a.Named(method, bindingId, "binding id")) return false;
        SelectBinding(a, new BindingAddress(c, bindingId));
        return true;
    }

    // get_owner (not get, which would hide Godot's Object.get from typed code): the selection's schema (D5): kind
    // ("none", "binding", "injection"), context and binding_id; none for an unknown action.
    [IgnoreMember]
    private Godot.Collections.Dictionary ScriptGetOwner(Variant action, string method)
    {
        var owner = _a.Action(action, method) is { } a ? Get(a) : default;
        return new Godot.Collections.Dictionary
        {
            ["kind"] = owner.Kind.ToString().ToLowerInvariant(), ["context"] = owner.Binding.Context, ["binding_id"] = owner.Binding.BindingId ?? string.Empty,
        };
    }
}
