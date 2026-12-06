using System;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Numbers, shares and vectors as short text for the diagnostics screens and the dock's read-outs, always in the
/// invariant culture (a point for decimals, whatever the player's locale). Each caller passes its own number format
/// (one of the constants below, such as <see cref="Brief"/> or <see cref="Fixed3"/>), so a read-out keeps the
/// precision it was designed with.
/// </summary>
internal static class Fmt
{
    /// <summary>Up to three decimals, trailing zeros dropped: "0.5", "0.125", "2".</summary>
    public const string Brief = "0.###";

    /// <summary>Up to two decimals, trailing zeros dropped: "0.5", "12.25", "2".</summary>
    public const string Brief2 = "0.##";

    /// <summary>Up to one decimal, a trailing zero dropped: "0.5", "120".</summary>
    public const string Brief1 = "0.#";

    /// <summary>Exactly two decimals: "0.50", "2.00".</summary>
    public const string Fixed2 = "0.00";

    /// <summary>Exactly three decimals: "0.500", "2.000".</summary>
    public const string Fixed3 = "0.000";

    /// <summary>Exactly four decimals: "0.5000", "2.0000".</summary>
    public const string Fixed4 = "0.0000";

    /// <summary>A number in <paramref name="format"/> (a .NET custom number format, such as <see cref="Brief"/>).</summary>
    public static string Num(float value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>
    /// A number with fewer decimals the larger it is: three under 10, two under 100, one under 1,000, none above
    /// ("0.125", "12.50", "125.0", "1250"). Formats at double precision; a float passed in is widened first.
    /// </summary>
    public static string Compact(double value) => value.ToString(CompactFormat(Math.Abs(value)), CultureInfo.InvariantCulture);

    /// <summary>As <see cref="Compact"/>, with a "+" before a value that is zero or more ("+0.250", "-0.250").</summary>
    public static string SignedCompact(double value) => Plus(value) + Compact(value);

    /// <summary>"+" for a value that is zero or more, nothing for a negative one (which brings its own minus).</summary>
    public static string Plus(double value) => value >= 0 ? "+" : "";

    /// <summary>A fraction (1 = all) as a percentage in <paramref name="format"/> (<see cref="Brief2"/> gives "12.5%").</summary>
    public static string Percent(float fraction, string format) => Num(fraction * 100f, format) + "%";

    /// <summary>
    /// A fraction (1 = all) as a whole percentage, clamped to 0–100 and never rounded up to what it has not reached
    /// ("93%" for 0.937, not "94%").
    /// </summary>
    public static string WholePercent(float fraction)
        => Mathf.FloorToInt(Mathf.Clamp(fraction, 0f, 1f) * 100f + 1e-3f).ToString(CultureInfo.InvariantCulture) + "%";

    /// <summary>
    /// The first <paramref name="components"/> components of a value: one bare ("0.5"), two or three in brackets
    /// ("(0.5, 1)"); any other count shows all four.
    /// </summary>
    public static string Vec(Vector4 value, int components, string format)
        => Join(value, components is 1 or 2 or 3 ? components : 4, true, format, compact: false);

    /// <summary>
    /// A value without its trailing zero components: "0.5" when only X is set, "(0.5, 1)" when Z and W are zero, and
    /// so on up to all four.
    /// </summary>
    public static string VecTrimmed(Vector4 value, string format)
        => Join(value, value.W != 0f ? 4 : value.Z != 0f ? 3 : value.Y != 0f ? 2 : 1, true, format, compact: false);

    /// <summary>
    /// The first <paramref name="components"/> components of a value, comma separated, without brackets ("0.5, 1");
    /// any count other than one or two shows all three.
    /// </summary>
    public static string Components(Vector3 value, int components, string format)
        => Join(new Vector4(value.X, value.Y, value.Z, 0f), components is 1 or 2 ? components : 3, false, format, compact: false);

    /// <summary>
    /// As <see cref="Components"/>, each component with fewer decimals the larger it is (see <see cref="Compact"/>,
    /// but at float precision).
    /// </summary>
    public static string CompactComponents(Vector3 value, int components)
        => Join(new Vector4(value.X, value.Y, value.Z, 0f), components is 1 or 2 ? components : 3, false, null, compact: true);

    // The format for Compact: fewer decimals the larger the magnitude.
    private static string CompactFormat(double magnitude)
        => magnitude >= 1000 ? "0" : magnitude >= 100 ? "0.0" : magnitude >= 10 ? "0.00" : "0.000";

    // The first count components, ", " between them, in brackets when asked and there is more than one. Each is in
    // format, or, when compact, in the compact format for its own size (format is then not used).
    private static string Join(Vector4 value, int count, bool brackets, string format, bool compact)
    {
        string One(float x) => x.ToString(compact ? CompactFormat(Math.Abs(x)) : format, CultureInfo.InvariantCulture);
        if (count == 1) return One(value.X);
        string text = count switch
        {
            2 => $"{One(value.X)}, {One(value.Y)}",
            3 => $"{One(value.X)}, {One(value.Y)}, {One(value.Z)}",
            _ => $"{One(value.X)}, {One(value.Y)}, {One(value.Z)}, {One(value.W)}",
        };
        return brackets ? $"({text})" : text;
    }
}
