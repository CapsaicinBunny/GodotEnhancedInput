using System;
using System.Collections.Concurrent;

namespace GodotEnhancedInput;

/// <summary>
/// Tells the plugin's own triggers, modifiers and conditions from a project's: a type is the plugin's when it carries
/// <see cref="BuiltInStageAttribute"/> itself (the attribute is not inherited, so a subclass of a built-in type is the
/// project's). Neither the assembly nor the namespace decides it: in a game the plugin compiles into the game's own
/// assembly, and a project's type may sit in any namespace.
/// </summary>
internal static class BuiltInTypes
{
    private static readonly ConcurrentDictionary<Type, bool> Cache = new();

    public static bool Contains(Type type)
        => type != null && Cache.GetOrAdd(type, static t => t.IsDefined(typeof(BuiltInStageAttribute), inherit: false));

    /// <summary>
    /// The default of <c>ReadsOtherActions</c>: false for the plugin's own types (each says what it reads), true for a
    /// project's own type that does not say, since what it reads cannot be known (its action is evaluated at every step).
    /// </summary>
    public static bool MayReadOtherActions(object stage) => stage != null && !Contains(stage.GetType());
}
