using System;

namespace GodotEnhancedInput;

/// <summary>
/// Marks a modifier or trigger type that another one now covers with a mode or a toggle (AdaptiveDeadzone is Deadzone's
/// adaptive mode). It still loads and works as before, so saved mappings keep it; lists that add one leave it out.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SupersededAttribute : Attribute
{
    /// <summary>Marks a type superseded by <paramref name="by"/>.</summary>
    public SupersededAttribute(Type by) => By = by;

    /// <summary>The type that covers it now.</summary>
    public Type By { get; }
}
