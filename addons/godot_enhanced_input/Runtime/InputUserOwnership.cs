using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's explicit owners (api-proposal.md §2.6): which binding owns a structured action whose ownership is
/// <see cref="BindingOwnership.Explicit"/> (which hand holds the tool, which pen draws). Production behavior, not a
/// diagnostic. A binding is named by its address (a context plus the binding's id), never by the resource. The
/// selection stays when its binding goes away: the action then has no value, its activation ending with the reason
/// that took the binding away, never as a release, and the binding owns again when it is effective again. Not
/// recorded: a replay sets them again. A handle under the lifecycle contract of the user's feature objects.
/// </summary>
[GlobalClass]
public sealed partial class InputUserOwnership : RefCounted, IUserFeature
{
    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserOwnership() => _a = new FeatureAccess(this, null, nameof(InputUserOwnership));

    internal InputUserOwnership(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserOwnership));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => Array.Empty<StringName>();

    /// <summary>The user (its tombstone once closed).</summary>
    public InputUser User => _a.User;

    /// <summary>
    /// Makes one binding the owner of the action: its sample is the action's value from the next evaluation on. A binding
    /// of a context that is not active is accepted: the selection waits for it.
    /// </summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    /// <exception cref="InvalidOperationException">The action's ownership is not <see cref="BindingOwnership.Explicit"/>.</exception>
    /// <exception cref="ArgumentException">The address is not a binding of that action in the user's configuration or active contexts.</exception>
    [UserChange]
    public void SelectBinding(EnhancedInputAction action, BindingAddress binding)
    {
        var runtime = Explicit(action);
        if (!binding.IsValid || !Holds(action, binding))
            throw new ArgumentException($"{binding} is not a binding of {action} in the user's configuration or active contexts.", nameof(binding));
        runtime.SetExplicitOwner(action, binding, injection: false);
    }

    /// <summary>Makes the injected input the owner of the action: only injected values reach it.</summary>
    /// <exception cref="InvalidOperationException">The action's ownership is not <see cref="BindingOwnership.Explicit"/>.</exception>
    [UserChange]
    public void SelectInjection(EnhancedInputAction action) => Explicit(action).SetExplicitOwner(action, default, injection: true);

    /// <summary>Selects no owner: no binding gives the action a value, and injected input neither.</summary>
    [UserChange]
    public void Clear(EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        _a.Changing().SetExplicitOwner(action, default, injection: false);
    }

    /// <summary>The selection for an action (none on a closed user).</summary>
    [UserRead]
    public ExplicitOwner Get(EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return _a.Reading?.ExplicitOwnerOf(action) ?? default;
    }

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
            if (Match(c.Bindings) || (runtime != null && Match(runtime.GetBindings(c)))) return true;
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
    //  GDScript: an action is the resource, its id or its name; a binding is a context (resource, id or name) and an id
    // ------------------------------------------------------------------

    private bool Change(string method, Action work)
    {
        if (!_a.Open(method)) return false;
        try
        {
            work();
            return true;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            GD.PushError($"[GodotEnhancedInput] ownership.{method}: {e.Message}");
            return false;
        }
    }

    /// <summary>GDScript: the user.</summary>
    [UserRead]
    public InputUser get_user() => User;

    /// <summary>GDScript: makes the binding <paramref name="binding_id"/> of a context the owner. False, with an error, when it cannot.</summary>
    [UserChange]
    public bool select_binding(Variant action, Variant context, string binding_id)
        => _a.Open("select_binding") && _a.Action(action, "select_binding") is { } a && _a.Context(context, "select_binding") is { } c
           && Change("select_binding", () => SelectBinding(a, string.IsNullOrEmpty(binding_id) ? default : new BindingAddress(c, binding_id)));

    /// <summary>GDScript: makes the injected input the owner. False, with an error, when it cannot.</summary>
    [UserChange]
    public bool select_injection(Variant action)
        => _a.Open("select_injection") && _a.Action(action, "select_injection") is { } a && Change("select_injection", () => SelectInjection(a));

    /// <summary>GDScript: selects no owner.</summary>
    [UserChange]
    public bool clear(Variant action)
        => _a.Open("clear") && _a.Action(action, "clear") is { } a && Change("clear", () => Clear(a));

    /// <summary>
    /// GDScript: the selection as a Dictionary: kind ("none", "binding", "injection"), context and binding_id. Named
    /// <c>get_owner</c>, not <c>get</c>: a script method named <c>get</c> hides Godot's own <c>Object.get</c> from typed code.
    /// </summary>
    [UserRead]
    public Godot.Collections.Dictionary get_owner(Variant action)
    {
        var owner = _a.Action(action, "get_owner") is { } a ? Get(a) : default;
        return new Godot.Collections.Dictionary
        {
            ["kind"] = owner.Kind.ToString().ToLowerInvariant(), ["context"] = owner.Binding.Context, ["binding_id"] = owner.Binding.BindingId ?? string.Empty,
        };
    }
}
