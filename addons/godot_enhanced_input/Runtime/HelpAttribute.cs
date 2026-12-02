using System;
using System.Reflection;

namespace GodotEnhancedInput;

/// <summary>
/// What a property does, in a line, for the editor: the Inspector shows it as the property is hovered. (Godot fills its
/// own property tooltips only from engine and GDScript documentation, never from C# comments.)
/// </summary>
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class HelpAttribute : Attribute
{
    /// <summary>The line.</summary>
    public string Text { get; }

    /// <summary>Describes a property.</summary>
    public HelpAttribute(string text) => Text = text;

    /// <summary>The help of a type's property (its own or inherited), or null.</summary>
    public static string Of(Type type, string property)
    {
        if (type == null || string.IsNullOrEmpty(property)) return null;
        var info = type.GetProperty(property, BindingFlags.Public | BindingFlags.Instance);
        return info?.GetCustomAttribute<HelpAttribute>(inherit: true)?.Text;
    }
}
