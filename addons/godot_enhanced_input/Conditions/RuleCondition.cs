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
/// <para>Actions are named by literal strings (<c>held("aim")</c>), so the user can evaluate the actions a rule reads
/// before it. A name built while the rule runs (<c>held("a" + x)</c>) reads nothing, and the validator says so.</para>
/// <para>Asking a rule is re-entrant: a rule reads another action, whose trigger may ask the same (shared) rule for
/// that action before the first answer is in. Each nesting level has its own parsed expression and scope, made once
/// and kept, so no level overwrites another's.</para>
/// </summary>
[Tool]
[BuiltInStage("Rules and code", "A logic rule typed as an expression: held(\"aim\") and value(\"brake\") > 0.5.")]
public partial class RuleCondition : InputCondition
{
    // The functions whose first argument names an action.
    private const string ActionFunctions = "held|triggered|value|axis|option|held_for|triggered_for|since_triggered|has|field|field_axis|joint_tracked";
    // A call whose first argument is one literal string, alone: held("aim"), not held("ai" + "m").
    private static readonly Regex ActionCall = new(@"\b(?:" + ActionFunctions + @")\s*\(\s*[""']([^""']*)[""']\s*[,)]", RegexOptions.Compiled);
    // A call whose first argument is not one literal string: a name built at run time, or a variable.
    private static readonly Regex DynamicCall = new(@"\b(?:" + ActionFunctions + @")\s*\((?>\s*)(?![""'][^""']*[""']\s*[,)])", RegexOptions.Compiled);
    private static readonly Godot.Collections.Array NoInputs = new();

    /// <summary>How deeply a rule may be asked inside itself (through other actions) before it answers false.</summary>
    internal const int MaxNesting = 8;

    [IgnoreMember]
    private string _rule = "held(\"aim\")";
    [IgnoreMember]
    private Expression _expression;
    [IgnoreMember]
    private string _error;
    private List<string> _actionNames;
    // One expression and one scope per nesting level; [0] is the outermost ask.
    private readonly List<Expression> _expressions = new();
    private readonly List<RuleScope> _scopes = new();
    [IgnoreMember]
    private int _running;

    /// <summary>The rule: an expression that is true or false.</summary>
    [Help("A logic check as an expression: held(\"aim\") and value(\"brake\") > 0.5. Functions: held, triggered, value, axis, option, held_for, triggered_for, since_triggered, has, field, field_axis, joint_tracked, setting, flag, device, family, scheme, context, time; and, or, not, comparisons and math. Name actions with literal strings.")]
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
            _expressions.Clear();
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
    [ApiTier(ApiTier.Tooling)]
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

    /// <summary>Whether the rule names an action other than by a literal string (such a call reads nothing).</summary>
    [ApiTier(ApiTier.Tooling)]
    public bool HasDynamicActionNames => DynamicCall.IsMatch(_rule);

    [IgnoreMember]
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
        if (_expression == null || _running >= MaxNesting) return false;
        int level = _running;
        if (_expressions.Count == 0) _expressions.Add(_expression);
        while (_expressions.Count <= level)
        {
            var spare = new Expression();
            spare.Parse(_rule);   // it parsed once already
            _expressions.Add(spare);
        }
        while (_scopes.Count <= level) _scopes.Add(new RuleScope());
        var expression = _expressions[level];
        var scope = _scopes[level];
        scope.Player = context.Player;
        scope.Allowed = ActionNames;
        Variant result;
        bool failed;
        _running++;
        try
        {
            result = expression.Execute(NoInputs, scope, showError: false);
            failed = expression.HasExecuteFailed();
        }
        finally
        {
            _running--;
            scope.Player = null;
        }
        if (failed) return false;
        return result.VariantType switch
        {
            Variant.Type.Bool => result.AsBool(),
            Variant.Type.Int => result.AsInt64() != 0,
            Variant.Type.Float => result.AsDouble() != 0,
            _ => false,
        };
    }

    /// <inheritdoc/>
    public override bool ReadsOtherActions => (ActionNames.Count > 0) || BuiltInTypes.MayReadOtherActions(this);

    /// <inheritdoc/>
    public override string Describe()
    {
        var oneLine = Regex.Replace(_rule ?? string.Empty, @"\s+", " ").Trim();
        return oneLine.Length == 0 ? "(empty rule)" : oneLine;
    }
}
