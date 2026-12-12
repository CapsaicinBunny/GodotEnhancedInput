using System;

namespace GodotEnhancedInput;

/// <summary>
/// Marks one of the plugin's own triggers, modifiers and conditions: each says what it reads, so the scheduler can
/// trust it (see <see cref="BuiltInTypes"/>). Not inherited, so a project's subclass of a built-in stage is the
/// project's own. Internal: a project cannot claim it.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
internal sealed class BuiltInStageAttribute : Attribute
{
}
