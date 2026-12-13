using System;

namespace GodotEnhancedInput;

/// <summary>
/// Marks one of the plugin's own triggers, modifiers, conditions and sequence steps, with what lists show for it: its
/// category and a line saying what it does. tools/BindingGenerator reads these and writes the static table the runtime
/// and the editor use (<see cref="BuiltInStages"/>), so adding a stage is this one attribute: the generator's check fails
/// on a stage without it, or without a reference page. Each built-in also says what it reads, so the scheduler can trust
/// it (see <see cref="BuiltInTypes"/>). Not inherited, so a project's subclass of a built-in stage is the project's own.
/// Internal: a project cannot claim it.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
internal sealed class BuiltInStageAttribute : Attribute
{
    /// <summary>The category lists file it under (one of <see cref="StackEntryInfo.CategoriesFor"/>), and its line.</summary>
    public BuiltInStageAttribute(string category, string summary)
    {
        Category = category;
        Summary = summary;
    }

    /// <summary>The category lists file it under.</summary>
    public string Category { get; }

    /// <summary>What it does, in a line.</summary>
    public string Summary { get; }
}
