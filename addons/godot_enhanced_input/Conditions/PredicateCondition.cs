using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A condition the game decides: a C# function (<see cref="Evaluator"/>) or, from GDScript, a <see cref="Callable"/>
/// that takes a <see cref="RuleScope"/> and returns a bool. Keep it cheap and free of side effects: it is asked every
/// step. Both read other actions as of the step being evaluated: a C# function through its
/// <see cref="ConditionContext"/> (<c>context.Read</c>, <c>context.GetPhase</c>…), a callable through the scope
/// (<c>scope.held("aim")</c>, <c>scope.value("brake")</c>…; <c>scope.user()</c> is the user).
/// </summary>
[Tool]
[BuiltInStage("Rules and code", "Code decides (C# or a GDScript callable).")]
public partial class PredicateCondition : InputCondition
{
    /// <summary>The C# function (wins over <see cref="Callable"/>).</summary>
    public Func<ConditionContext, bool> Evaluator { get; set; }

    /// <summary>
    /// A callable taking a <see cref="RuleScope"/> (step-local reads by action id or name, and the user) and returning a
    /// bool. A C# <see cref="Godot.Callable"/> cannot hold a GDScript lambda: from GDScript, use <see cref="set_callable"/>,
    /// which takes any callable.
    /// </summary>
    public Callable Callable { get; set; }

    // A GDScript callable as it came in (a lambda included), called through the engine; Nil when none.
    [IgnoreMember]
    private Variant _script;
    [IgnoreMember]
    private Expression _call;
    [IgnoreMember]
    private Godot.Collections.Array _inputs;

    /// <summary>
    /// GDScript: sets the callable that decides, any callable (a lambda or a method): it takes a <see cref="RuleScope"/>
    /// and returns a bool. Null clears it. Replaces <see cref="Callable"/>. False, with an error, for anything else.
    /// </summary>
    public bool set_callable(Variant callable)
    {
        if (callable.VariantType != Variant.Type.Callable && callable.VariantType != Variant.Type.Nil)
        {
            GD.PushError($"[GodotEnhancedInput] set_callable: expected a Callable or null, got {callable.VariantType}.");
            return false;
        }
        Callable = default;
        _script.Dispose();
        _script = callable.VariantType == Variant.Type.Nil ? default : callable;
        return true;
    }

    /// <summary>Whether the predicate may read other actions (their order within a tick is then kept). On by default.</summary>
    [Help("On when the code asks about other actions, so they are evaluated first within a step.")]
    [Export] public bool MayReadActions { get; set; } = true;

    /// <summary>A name for lists and logs.</summary>
    [Help("A name shown on the slot and in logs.")]
    [Export] public string Label { get; set; } = string.Empty;

    /// <summary>A condition decided by a function.</summary>
    public static PredicateCondition Of(Func<ConditionContext, bool> evaluator, string label = null)
        => new() { Evaluator = evaluator, Label = label ?? string.Empty };

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context)
    {
        if (Evaluator != null) return Evaluator(context);
        bool byCallable = Callable.Delegate != null || Callable.Target != null;
        if (!byCallable && _script.VariantType != Variant.Type.Callable) return false;   // not set
        // One scope per predicate, reused; a nested ask of the same predicate gets a scope of its own.
        var scope = _scope.Player == null ? _scope : new RuleScope();
        scope.Player = context.Player;
        try { return byCallable ? Callable.Call(scope).AsBool() : CallScript(scope); }
        finally { scope.Player = null; }
    }

    // Through the engine, as the Variant it came in. A nested ask (scope not the shared one) gets its own expression.
    [IgnoreMember]
    private bool CallScript(RuleScope scope)
    {
        bool nested = scope != _scope;
        var call = nested ? null : _call;
        if (call == null)
        {
            call = new Expression();
            call.Parse("f.call(s)", new[] { "f", "s" });
            if (!nested) _call = call;
        }
        var inputs = nested ? new Godot.Collections.Array { default, default } : _inputs ??= new Godot.Collections.Array { default, default };
        inputs[0] = _script;
        inputs[1] = scope;
        using var answer = call.Execute(inputs);
        inputs[1] = default;
        if (call.HasExecuteFailed() || answer.VariantType != Variant.Type.Bool)
        {
            GD.PushError($"[GodotEnhancedInput] PredicateCondition \"{Describe()}\": the callable must return a bool ({call.GetErrorText()}); it counts as false.");
            return false;
        }
        return answer.AsBool();
    }

    [IgnoreMember]
    private readonly RuleScope _scope = new();

    /// <inheritdoc/>
    public override bool ReadsOtherActions => (MayReadActions) || BuiltInTypes.MayReadOtherActions(this);

    /// <inheritdoc/>
    public override string Describe() => string.IsNullOrEmpty(Label) ? "code decides" : Label;
}
