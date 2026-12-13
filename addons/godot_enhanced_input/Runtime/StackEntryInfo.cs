using System;
using System.Collections.Generic;

namespace GodotEnhancedInput;

/// <summary>
/// What a modifier, trigger or condition type is for, for lists that add one: its category ("Deadzones and calibration",
/// "Timing") and a line saying what it does, from each built-in's [BuiltInStage] attribute. The project's own
/// types are in <see cref="OwnCategory"/>, without a line.
/// </summary>
public static class StackEntryInfo
{
    /// <summary>The category of modifiers and triggers that are not the plugin's own.</summary>
    public const string OwnCategory = "Your own";

    /// <summary>The modifier categories, in the order lists show them.</summary>
    public static IReadOnlyList<string> ModifierCategories { get; } = new[]
    {
        "Deadzones and calibration", "Response curves", "Scale and sensitivity", "Smoothing", "Axes and space",
        "Position and movement", "Rotation", "Other actions and logic", OwnCategory,
    };

    /// <summary>The trigger categories, in the order lists show them.</summary>
    public static IReadOnlyList<string> TriggerCategories { get; } = new[]
    {
        "Press and release", "Timing", "Other actions and conditions", "Motion and pointing", OwnCategory,
    };

    /// <summary>The condition categories, in the order lists show them.</summary>
    public static IReadOnlyList<string> ConditionCategories { get; } = new[]
    {
        "Other actions", "Player", "Rules and code", "Combine", OwnCategory,
    };

    /// <summary>The sequence step categories, in the order lists show them.</summary>
    public static IReadOnlyList<string> SequenceNodeCategories { get; } = new[]
    {
        "Inputs", "Motion", "Timing", "Logic", "Events", OwnCategory,
    };

    /// <summary>The categories of the types that derive from <paramref name="baseType"/> (modifiers, triggers, conditions), or null.</summary>
    public static IReadOnlyList<string> CategoriesFor(Type baseType)
    {
        if (baseType == null) return null;
        if (typeof(InputModifier).IsAssignableFrom(baseType)) return ModifierCategories;
        if (typeof(InputTrigger).IsAssignableFrom(baseType)) return TriggerCategories;
        if (typeof(InputCondition).IsAssignableFrom(baseType)) return ConditionCategories;
        if (typeof(SequenceNode).IsAssignableFrom(baseType)) return SequenceNodeCategories;
        return null;
    }

    /// <summary>The category of a modifier or trigger type; <see cref="OwnCategory"/> for the project's own.</summary>
    public static string CategoryOf(Type type) => BuiltInStages.TryGet(type, out var info) ? info.Category : OwnCategory;

    /// <summary>What a modifier or trigger type does, in a line; empty for the project's own.</summary>
    public static string SummaryOf(Type type) => BuiltInStages.TryGet(type, out var info) ? info.Summary : string.Empty;

    /// <summary>
    /// Whether a search text finds a type: every word of it in the type's short name, its line or its category
    /// ("dead", "stick drift", "timing").
    /// </summary>
    public static bool Matches(Type type, string search)
    {
        if (string.IsNullOrWhiteSpace(search)) return true;
        string haystack = $"{BindingEditing.ShortName(type)} {SummaryOf(type)} {CategoryOf(type)}".ToLowerInvariant();
        foreach (var word in search.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (!haystack.Contains(word, StringComparison.Ordinal)) return false;
        return true;
    }
}
