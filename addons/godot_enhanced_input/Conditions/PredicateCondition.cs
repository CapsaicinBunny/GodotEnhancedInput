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
[BuiltInStage]
public partial class PredicateCondition : InputCondition
{
    /// <summary>The C# function (wins over <see cref="Callable"/>).</summary>
    public Func<ConditionContext, bool> Evaluator { get; set; }

    /// <summary>
    /// A GDScript callable taking a <see cref="RuleScope"/> (step-local reads by action id or name, and the user) and
    /// returning a bool.
    /// </summary>
    public Callable Callable { get; set; }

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
    /// <remarks>
    /// The function is the game's own code: while an action is evaluated, one that throws refuses the evaluation of the
    /// binding (or action) asking, as a custom condition that throws does (see <see cref="InputCondition"/>).
    /// </remarks>
    public override bool Evaluate(in ConditionContext context)
    {
        if (!StageGuard.Evaluating) return Ask(context);
        StageGuard.Enter();
        try { return Ask(context); }
        catch (Exception e) when (StageGuard.Refusable(e))
        {
            StageGuard.Refuse(this, Evaluator != null ? nameof(Evaluator) : nameof(Callable), e);
            return false;
        }
        finally { StageGuard.Leave(); }
    }

    private bool Ask(in ConditionContext context)
    {
        if (Evaluator != null) return Evaluator(context);
        if (Callable.Delegate == null && Callable.Target == null) return false;   // not set
        // One scope per predicate, reused; a nested ask of the same predicate gets a scope of its own.
        var scope = _scope.Player == null ? _scope : new RuleScope();
        scope.Player = context.Player;
        // The scope goes in through a Variant released here, not by the .NET finalizer: only C# holds the scope, so a late
        // release would swap its GC handle on the finalizer thread while this thread passes it to the next call (#169).
        using var arg = Variant.From(scope);
        try
        {
            using var answer = Callable.Call(arg);
            return answer.AsBool();
        }
        finally { scope.Player = null; }
    }

    private readonly RuleScope _scope = new();

    /// <inheritdoc/>
    public override bool ReadsOtherActions => (MayReadActions) || BuiltInTypes.MayReadOtherActions(this);

    /// <inheritdoc/>
    public override string Describe() => string.IsNullOrEmpty(Label) ? "code decides" : Label;
}
