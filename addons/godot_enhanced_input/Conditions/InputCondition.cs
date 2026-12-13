using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>What a condition is asked with: the user, the action being evaluated (if any) and the moment.</summary>
public readonly struct ConditionContext
{
    /// <summary>Creates a context for no user (tests and tools: conditions that read the user are then false).</summary>
    public ConditionContext(EnhancedInputAction action, double delta = 0) : this((InputPlayer)null, action, delta) { }

    internal ConditionContext(InputPlayer player, EnhancedInputAction action = null, double delta = 0)
    {
        Player = player;
        Action = action;
        Delta = delta;
        InputTime = player?.InputTime ?? 0;
    }

    /// <summary>The runtime the condition is evaluated for (null in isolated tests: conditions that read it are false).</summary>
    internal InputPlayer Player { get; }

    /// <summary>The action whose trigger or modifier asks (null when a context or layer asks).</summary>
    public EnhancedInputAction Action { get; }

    /// <summary>Seconds since the previous evaluation of the asking action (0 when unknown).</summary>
    public double Delta { get; }

    /// <summary>The user's input time at the step being evaluated, in seconds (0 without a user).</summary>
    public double InputTime { get; }

    // ------------------------------------------------------------------
    //  Reads for extensions: other actions as of the step being evaluated
    // ------------------------------------------------------------------

    /// <summary>The user being evaluated, or null (a context made in an isolated test or a tool).</summary>
    public InputUser User => StepReads.User(Player);

    /// <summary>
    /// Another action's value as of the step being evaluated: an action not evaluated yet in this step is evaluated
    /// first, so the order bindings are listed in never matters; in a dependency cycle the action being evaluated gives
    /// its state from its last evaluation. Outside a tick, the last tick's value. The zero value without a user.
    /// </summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    public ActionValue Read(EnhancedInputAction action) => StepReads.Read(Player, action);

    /// <summary>
    /// <see cref="Read(EnhancedInputAction)"/> converted strictly to <typeparamref name="T"/>, with the conversion of
    /// <see cref="InputUser.Read{T}"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    /// <exception cref="NotSupportedException"><typeparamref name="T"/> is not a type actions read as.</exception>
    /// <exception cref="InvalidCastException">The action's kind does not read as <typeparamref name="T"/>.</exception>
    public T Read<T>(EnhancedInputAction action) => StepReads.Read<T>(Player, action);

    /// <summary>Like <see cref="Read{T}"/>, but never throws for a conversion: false when there is no usable value.</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    public bool TryRead<T>(EnhancedInputAction action, out T value) => StepReads.TryRead(Player, action, out value);

    /// <summary>Another action's phase as of the step being evaluated (see <see cref="Read(EnhancedInputAction)"/>).</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    public TriggerPhase GetPhase(EnhancedInputAction action) => StepReads.Phase(Player, action);

    /// <summary>The events another action raises in the step being evaluated (outside a tick: the last tick's).</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    public ActionEvents GetEvents(EnhancedInputAction action) => StepReads.Events(Player, action);

    /// <summary>Whether another action's input is down as of the step being evaluated, whatever its triggers say.</summary>
    /// <exception cref="ArgumentNullException">No action.</exception>
    public bool IsInputDown(EnhancedInputAction action) => StepReads.InputDown(Player, action);

    /// <summary>One of the user's settings (<see cref="InputUserSettings.SetValue"/>), or <paramref name="fallback"/>.</summary>
    public double GetSetting(string name, double fallback = 0) => StepReads.Setting(Player, name, fallback);
}

/// <summary>How a value is compared with a level (<see cref="ActionValueCondition"/>).</summary>
public enum ValueComparison
{
    /// <summary>At or above the level.</summary>
    Above,
    /// <summary>At or below the level.</summary>
    Below,
    /// <summary>Between the level and the upper level (both included).</summary>
    Between,
    /// <summary>Below the level or above the upper level.</summary>
    Outside,
}

/// <summary>Which time of an action a <see cref="TimeCondition"/> measures.</summary>
public enum TimeMeasure
{
    /// <summary>How long the action has been under way (ongoing or triggered) without going idle.</summary>
    Held,
    /// <summary>How long it has been triggered.</summary>
    Triggered,
    /// <summary>How long ago it last became triggered (forever when it never was).</summary>
    SinceTriggered,
}

/// <summary>
/// A question about the user's input that is true or false right now: is Aim held, is a gamepad in use, is the
/// vehicle context active, has Sprint been held for half a second. Conditions are their own resources, separate from
/// modifiers and triggers, so one condition can be shared: by a <see cref="ConditionTrigger"/> (a chord, a blocker),
/// by a <see cref="BranchModifier"/> (a different response while aiming), and later by contexts and layers.
/// Conditions hold no state of their own (times come from the actions' states), and asking one allocates nothing.
/// </summary>
[Tool]
[Icon("res://addons/godot_enhanced_input/Icons/InputTrigger.svg")]
public abstract partial class InputCondition : Resource
{
    /// <summary>Whether the condition holds.</summary>
    /// <remarks>
    /// The plugin asks through <see cref="IsMet"/>: a condition that throws there reads as not met, and so does every
    /// condition around it (a <see cref="NotCondition"/> of it is not met either); the exception goes to
    /// <see cref="ExtensionFaults"/> (docs/extensions.md, "Faults").
    /// </remarks>
    public abstract bool Evaluate(in ConditionContext context);

    [ThreadStatic] private static int _depth;
    [ThreadStatic] private static bool _faulted;

    /// <summary>
    /// <see cref="Evaluate(in ConditionContext)"/> as the plugin calls it: a throw makes the outermost condition being
    /// asked false (fails closed through Not, AllOf and AnyOf alike) and is reported, never passed on.
    /// </summary>
    internal bool IsMet(in ConditionContext context) => IsMet(context, out _);

    /// <inheritdoc cref="IsMet(in ConditionContext)"/>
    /// <param name="context">What it is asked for.</param>
    /// <param name="faulted">This condition, or one inside it, threw (the result is then false).</param>
    internal bool IsMet(in ConditionContext context, out bool faulted)
    {
        bool outermost = _depth == 0;
        if (outermost) _faulted = false;
        _depth++;
        bool result;
        try { result = Evaluate(context); }
        catch (Exception e)
        {
            ExtensionFaults.Report(ExtensionSlot.Condition, this, nameof(Evaluate), e, context.Player, context.Action);
            _faulted = true;
            result = false;
        }
        finally { _depth--; }
        faulted = _faulted;
        if (outermost) _faulted = false;
        return result && !faulted;
    }

    /// <summary>
    /// Whether the condition holds for a user now (and the action asking, if any): other actions as of the user's last
    /// tick. Conditions that read the user are false when it is null or closed.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The user's handle was disposed.</exception>
    public bool Evaluate(InputUser user, EnhancedInputAction action = null)
        => Evaluate(new ConditionContext(InputUser.OpenRuntime(user), action));

    [IgnoreMember]
    internal bool Evaluate(InputPlayer player, EnhancedInputAction action = null) => IsMet(new ConditionContext(player, action));

    /// <summary>
    /// True for conditions that read other actions: whoever holds them (a trigger, a modifier) is evaluated at the steps
    /// where what they read changes (at every step when that cannot be known), so it sees the other actions' changes in
    /// order. A project's own condition that does not override this
    /// counts as reading other actions, since what it reads cannot be known; override it to return false when the
    /// condition reads no action.
    /// </summary>
    public virtual bool ReadsOtherActions => BuiltInTypes.MayReadOtherActions(this);

    /// <summary>Adds the actions this condition reads (for the validator and tools).</summary>
    public virtual void CollectActions(List<EnhancedInputAction> into) { }

    /// <summary>
    /// Adds the conditions this one holds (All of, Any of, Not; nothing for the others), for walks through the graph of
    /// conditions such as <see cref="ConditionGraph.FindCycle"/>. A condition that holds others overrides it.
    /// </summary>
    public virtual void CollectConditions(List<InputCondition> into) { }

    /// <summary>The condition in words ("Aim held", "Gamepad in use", "All of (…)").</summary>
    public abstract string Describe();

    /// <inheritdoc/>
    public override string ToString() => Describe();

    /// <summary>The name of an action for <see cref="Describe"/>.</summary>
    [IgnoreMember]
    protected static string NameOf(EnhancedInputAction action) => action == null ? "(no action)" : action.GetDisplayName();
}
