using System;

namespace GodotEnhancedInput;

/// <summary>
/// One occurrence of a binding: a context plus the binding's stable <see cref="ActionBinding.Id"/> (api-proposal.md
/// §2.6, §2.7). One <see cref="ActionBinding"/> resource can be listed by several contexts and resolved differently in
/// each under a layout, so the address names the context too, never the resource or its rebind id alone.
/// </summary>
public readonly struct BindingAddress : IEquatable<BindingAddress>
{
    /// <summary>The binding <paramref name="bindingId"/> as <paramref name="context"/> has it.</summary>
    /// <exception cref="ArgumentNullException">No context.</exception>
    /// <exception cref="ArgumentException">An empty binding id.</exception>
    public BindingAddress(EnhancedInputMappingContext context, string bindingId)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrEmpty(bindingId)) throw new ArgumentException("A binding address needs the binding's id.", nameof(bindingId));
        Context = context;
        BindingId = bindingId;
    }

    /// <summary>The address of <paramref name="binding"/> in <paramref name="context"/> (by its <see cref="ActionBinding.Id"/>).</summary>
    /// <exception cref="ArgumentNullException">No context or no binding.</exception>
    /// <exception cref="ArgumentException">A binding without an id.</exception>
    public static BindingAddress Of(EnhancedInputMappingContext context, ActionBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        return new BindingAddress(context, binding.Id);
    }

    /// <summary>The address, or the empty one when the context or the binding (or its id) is missing.</summary>
    internal static BindingAddress OrNone(EnhancedInputMappingContext context, ActionBinding binding)
        => context != null && binding != null && !string.IsNullOrEmpty(binding.Id) ? new BindingAddress(context, binding.Id) : default;

    /// <summary>The context.</summary>
    public EnhancedInputMappingContext Context { get; }

    /// <summary>The binding's id within it.</summary>
    public string BindingId { get; }

    /// <summary>False for the empty address (input injected from code, or a binding without an id).</summary>
    public bool IsValid => Context != null;

    public bool Equals(BindingAddress other) => ReferenceEquals(Context, other.Context) && BindingId == other.BindingId;

    public override bool Equals(object obj) => obj is BindingAddress other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Context, BindingId);

    public static bool operator ==(BindingAddress a, BindingAddress b) => a.Equals(b);

    public static bool operator !=(BindingAddress a, BindingAddress b) => !a.Equals(b);

    public override string ToString() => IsValid ? $"{Context.Id}/{BindingId}" : "(no binding)";
}
