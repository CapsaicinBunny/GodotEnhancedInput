using System.Text;

namespace BindingGenerator.Core;

/// <summary>The naming rules from a C# member to its Godot-callable method names (Godot's own style: snake_case).</summary>
internal static class Naming
{
    /// <summary>
    /// PascalCase to snake_case, as Godot names its own methods: IsOpen → is_open, GetHTTPClient → get_http_client,
    /// Vector2Value → vector2_value (a digit stays with the word before it).
    /// </summary>
    public static string Snake(string pascal)
    {
        var b = new StringBuilder(pascal.Length + 8);
        for (int i = 0; i < pascal.Length; i++)
        {
            char c = pascal[i];
            bool boundary = i > 0 && char.IsUpper(c) && (char.IsLower(pascal[i - 1]) || char.IsDigit(pascal[i - 1])
                                                         || (i + 1 < pascal.Length && char.IsLower(pascal[i + 1]) && char.IsUpper(pascal[i - 1])));
            if (boundary) b.Append('_');
            b.Append(char.ToLowerInvariant(c));
        }
        return b.ToString();
    }

    /// <summary>A C# parameter name as a script parameter: camelCase to snake_case, a leading @ dropped.</summary>
    public static string Parameter(string name) => Snake(name.TrimStart('@'));

    /// <summary>A method's binding: its snake_case name.</summary>
    public static string Method(string name) => Snake(name);

    /// <summary>A property's getter: is_/has_/can_ properties keep their name; any other gets get_.</summary>
    public static string Getter(string property)
    {
        var name = Snake(property);
        return name.StartsWith("is_", StringComparison.Ordinal) || name.StartsWith("has_", StringComparison.Ordinal)
               || name.StartsWith("can_", StringComparison.Ordinal) ? name : "get_" + name;
    }

    /// <summary>A property's setter: set_ and its snake_case name.</summary>
    public static string Setter(string property) => "set_" + Snake(property);

    /// <summary>PascalCase to UPPER_SNAKE_CASE for enum members: ClearOthers → CLEAR_OTHERS, Axis2D → AXIS_2D, PlayStation5Edge → PLAY_STATION_5_EDGE.</summary>
    public static string Constant(string name)
        => System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z])(?=[A-Z0-9])|(?<=[A-Z])(?=[A-Z][a-z])|(?<=[A-Z])(?=[0-9])|(?<=[0-9])(?=[A-Z][a-z])", "_")
            .ToUpperInvariant();

    /// <summary>Whether a name is a script method name (snake_case: starts with a lowercase letter).</summary>
    public static bool IsScriptName(string name) => name.Length > 0 && char.IsLower(name[0]);
}
