using System.Collections.Generic;
using System.Text.RegularExpressions;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A logic rule typed as an expression, for checks the other conditions would need several resources for:
/// <c>held("aim") and value("brake") &gt; 0.5</c>, <c>device() == "Joypad" or flag("precision")</c>,
/// <c>(held("lb") or held("rb")) and not triggered("block")</c>. It is a Godot <see cref="Expression"/>: <c>and</c>,
/// <c>or</c>, <c>not</c>, comparisons, arithmetic and Godot's math functions (<c>abs</c>, <c>clamp</c>…), with the
/// functions of <see cref="RuleScope"/> to ask about actions, settings, the device, the control scheme and contexts.
/// <para>A rule that does not parse never holds (the validator reports it). Rules are parsed once, but each step runs
/// Godot's expression interpreter, which is slower than the other conditions and allocates a little: prefer those
/// for conditions checked on many bindings.</para>
/// </summary>
[Tool]
public partial class RuleCondition : InputCondition
{
    private static readonly Regex ActionCall = new(@"\b(?:held|triggered|value|axis|option|held_for|triggered_for|since_triggered)\s*\(\s*[""']([^""']*)[""']", RegexOptions.Compiled);
    private static readonly Godot.Collections.Array NoInputs = new();

    private string _rule = "held(\"aim\")";
    private Expression _expression;
    private string _error;
    private List<string> _actionNames;
    private RuleScope _scope;

    /// <summary>The rule: an expression that is true or false.</summary>
    [Help("A logic check as an expression: held(\"aim\") and value(\"brake\") > 0.5. Functions: held, triggered, value, axis, option, held_for, triggered_for, since_triggered, setting, flag, device, family, scheme, context, time; and, or, not, comparisons and math.")]
    [Export(PropertyHint.MultilineText)]
    public string Rule
    {
        get => _rule;
        set
        {
            _rule = value ?? string.Empty;
            _expression = null;
            _error = null;
            _actionNames = null;
        }
    }

    /// <summary>A condition from a rule.</summary>
    public static RuleCondition Of(string rule) => new() { Rule = rule };

    /// <summary>Why the rule does not parse, or null when it does.</summary>
    public string Error
    {
        get
        {
            Parse();
            return _error;
        }
    }

    /// <summary>The action ids or names the rule asks about (for ordering and the validator).</summary>
    public IReadOnlyList<string> ActionNames
    {
        get
        {
            if (_actionNames == null)
            {
                _actionNames = new List<string>();
                foreach (Match match in ActionCall.Matches(_rule))
                    if (!_actionNames.Contains(match.Groups[1].Value)) _actionNames.Add(match.Groups[1].Value);
            }
            return _actionNames;
        }
    }

    private void Parse()
    {
        if (_expression != null || _error != null) return;
        if (string.IsNullOrWhiteSpace(_rule))
        {
            _error = "The rule is empty.";
            return;
        }
        var expression = new Expression();
        if (expression.Parse(_rule) != Godot.Error.Ok)
        {
            _error = expression.GetErrorText();
            return;
        }
        _expression = expression;
    }

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context)
    {
        if (context.Player == null) return false;
        Parse();
        if (_expression == null) return false;
        _scope ??= new RuleScope();
        _scope.Player = context.Player;
        var result = _expression.Execute(NoInputs, _scope, showError: false);
        _scope.Player = null;
        if (_expression.HasExecuteFailed()) return false;
        return result.VariantType switch
        {
            Variant.Type.Bool => result.AsBool(),
            Variant.Type.Int => result.AsInt64() != 0,
            Variant.Type.Float => result.AsDouble() != 0,
            _ => false,
        };
    }

    /// <inheritdoc/>
    public override bool ReadsOtherActions => ActionNames.Count > 0;

    /// <inheritdoc/>
    public override string Describe()
    {
        var oneLine = Regex.Replace(_rule ?? string.Empty, @"\s+", " ").Trim();
        return oneLine.Length == 0 ? "(empty rule)" : oneLine;
    }
}
