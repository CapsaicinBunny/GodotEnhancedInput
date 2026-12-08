namespace GodotEnhancedInput;

/// <summary>Who owns a structured action whose ownership is <see cref="BindingOwnership.Explicit"/> (api-proposal.md §2.6).</summary>
public enum ExplicitOwnerKind
{
    /// <summary>No owner is selected: no binding gives the action a value, and injected input neither.</summary>
    None,
    /// <summary>One binding, by its address.</summary>
    Binding,
    /// <summary>The injected input.</summary>
    Injection,
}

/// <summary>A user's selection for an explicitly owned action: none, a binding (by address) or the injected input.</summary>
public readonly struct ExplicitOwner : System.IEquatable<ExplicitOwner>
{
    private ExplicitOwner(ExplicitOwnerKind kind, BindingAddress binding)
    {
        Kind = kind;
        Binding = binding;
    }

    internal static ExplicitOwner Of(BindingAddress binding) => new(ExplicitOwnerKind.Binding, binding);

    internal static ExplicitOwner Injection => new(ExplicitOwnerKind.Injection, default);

    /// <summary>Which kind of owner is selected.</summary>
    public ExplicitOwnerKind Kind { get; }

    /// <summary>The selected binding's address (empty unless <see cref="Kind"/> is <see cref="ExplicitOwnerKind.Binding"/>).</summary>
    public BindingAddress Binding { get; }

    public bool Equals(ExplicitOwner other) => Kind == other.Kind && Binding == other.Binding;

    public override bool Equals(object obj) => obj is ExplicitOwner other && Equals(other);

    public override int GetHashCode() => System.HashCode.Combine(Kind, Binding);

    public static bool operator ==(ExplicitOwner a, ExplicitOwner b) => a.Equals(b);

    public static bool operator !=(ExplicitOwner a, ExplicitOwner b) => !a.Equals(b);

    public override string ToString() => Kind == ExplicitOwnerKind.Binding ? $"binding {Binding}" : Kind.ToString().ToLowerInvariant();
}
