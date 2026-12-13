using System;

namespace GodotEnhancedInput;

/// <summary>
/// Checks the generated script bindings make on arguments before forwarding them. Scripts pass an enum as an int, so a
/// number the enum does not define can arrive; the binding refuses it with an error (and its neutral value) instead of
/// handing the member a value C# callers cannot name.
/// </summary>
internal static class ScriptArguments
{
    /// <summary>Whether <paramref name="value"/> is one of the enum's values (for a [Flags] enum: made of its flags); reports when not.</summary>
    internal static bool Defined<T>(T value, string method, string parameter) where T : struct, Enum
    {
        if (IsDefined(value)) return true;
        InputDiagnosticCodes.Error(InputDiagnosticCode.InvalidArgument, method,
            $"{parameter} is {Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture)}, which is not a {typeof(T).Name}.");
        return false;
    }

    internal static bool IsDefined<T>(T value) where T : struct, Enum
    {
        if (!typeof(T).IsDefined(typeof(FlagsAttribute), inherit: false)) return Enum.IsDefined(value);
        long all = 0;
        foreach (var flag in Enum.GetValues<T>()) all |= Convert.ToInt64(flag, System.Globalization.CultureInfo.InvariantCulture);
        return (Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture) & ~all) == 0;
    }
}
