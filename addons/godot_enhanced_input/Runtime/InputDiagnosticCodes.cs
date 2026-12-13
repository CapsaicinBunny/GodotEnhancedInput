using System.Collections.Generic;
using System.Globalization;

namespace GodotEnhancedInput;

/// <summary>
/// Reads <see cref="InputDiagnosticCode"/>s: the text tools show and match ("GEI1006"), the title, and the validator's
/// rule id (<see cref="BindingIssue.Rule"/>) each code stands for. The table is generated from the enum (see
/// docs/metadata/diagnostics.json for the same list as data).
/// </summary>
public static partial class InputDiagnosticCodes
{
    private static Dictionary<string, InputDiagnosticCode> _byRule;
    private static Dictionary<InputDiagnosticCode, (string Rule, string Title)> _byCode;

    /// <summary>The code as tools show it: "GEI" and its number (GEI1006); empty for <see cref="InputDiagnosticCode.None"/>.</summary>
    public static string Text(InputDiagnosticCode code) => code == InputDiagnosticCode.None ? string.Empty : "GEI" + ((int)code).ToString(CultureInfo.InvariantCulture);

    /// <summary>The code's name for people ("Shared rebind id").</summary>
    public static string Title(InputDiagnosticCode code) => ByCode.TryGetValue(code, out var entry) ? entry.Title : code.ToString();

    /// <summary>The code's rule id ("shared-rebind-id"); empty for one with none.</summary>
    public static string Rule(InputDiagnosticCode code) => ByCode.TryGetValue(code, out var entry) ? entry.Rule : string.Empty;

    /// <summary>The code of a rule id; <see cref="InputDiagnosticCode.None"/> for one this version does not know.</summary>
    public static InputDiagnosticCode OfRule(string rule)
        => rule != null && ByRule.TryGetValue(rule, out var code) ? code : InputDiagnosticCode.None;

    /// <summary>The codes of the configuration's validation (the 1000s), in order.</summary>
    public static IEnumerable<InputDiagnosticCode> Validation
    {
        get
        {
            foreach (var (code, _, _) in Table)
                if ((int)code is >= 1000 and < 2000) yield return code;
        }
    }

    private static Dictionary<InputDiagnosticCode, (string Rule, string Title)> ByCode => _byCode ??= BuildByCode();

    private static Dictionary<string, InputDiagnosticCode> ByRule => _byRule ??= BuildByRule();

    private static Dictionary<InputDiagnosticCode, (string, string)> BuildByCode()
    {
        var map = new Dictionary<InputDiagnosticCode, (string, string)>(Table.Length);
        foreach (var (code, rule, title) in Table) map[code] = (rule, title);
        return map;
    }

    private static Dictionary<string, InputDiagnosticCode> BuildByRule()
    {
        var map = new Dictionary<string, InputDiagnosticCode>(Table.Length, System.StringComparer.Ordinal);
        foreach (var (code, rule, _) in Table)
            if (rule.Length > 0) map[rule] = code;
        return map;
    }
}
