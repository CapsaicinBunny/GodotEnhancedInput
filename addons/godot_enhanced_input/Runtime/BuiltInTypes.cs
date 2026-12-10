using System;
using System.Collections.Concurrent;

namespace GodotEnhancedInput;

/// <summary>
/// Tells the plugin's own triggers, modifiers, conditions and steps from a project's own subclasses: a type is the
/// plugin's when it is declared in the plugin's assembly and namespace (a subclass of a built-in type is not).
/// </summary>
internal static class BuiltInTypes
{
    private static readonly ConcurrentDictionary<Type, bool> Cache = new();

    public static bool Contains(Type type)
        => type != null && Cache.GetOrAdd(type, static t => t.Assembly == typeof(BuiltInTypes).Assembly && t.Namespace == typeof(BuiltInTypes).Namespace);

    /// <summary>
    /// The default of <c>ReadsOtherActions</c>: false for the plugin's own types (each says what it reads), true for a
    /// project's own type that does not say, since what it reads cannot be known (its action is evaluated at every step).
    /// </summary>
    public static bool MayReadOtherActions(object stage) => stage != null && !Contains(stage.GetType());
}
