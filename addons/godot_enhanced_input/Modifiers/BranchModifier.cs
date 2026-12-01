using Godot;

namespace GodotEnhancedInput;

/// <summary>What <see cref="BranchModifier"/> asks.</summary>
public enum BranchCondition
{
    /// <summary>Whether <see cref="BranchModifier.Action"/> is triggered.</summary>
    ActionTriggered,
    /// <summary>Whether <see cref="BranchModifier.Action"/> (an Enum action) has the option <see cref="BranchModifier.Option"/> (its id).</summary>
    ActionOption,
    /// <summary>Whether the player's setting <see cref="BranchModifier.Setting"/> is on (not zero).</summary>
    Setting,
    /// <summary>Whether the player's active input mode is <see cref="BranchModifier.InputMode"/> (its id).</summary>
    InputMode,
    /// <summary>
    /// Which option <see cref="BranchModifier.Action"/> (an Enum action) has: the <see cref="BranchModifier.Cases"/> entry for
    /// it runs, <see cref="BranchModifier.Else"/> when none is for it — a switch over a fire mode, a vehicle gear, a stance.
    /// </summary>
    OptionCases,
    /// <summary>Whether <see cref="BranchModifier.When"/> (an <see cref="InputCondition"/>) holds: "Aim held and a gamepad in use".</summary>
    Condition,
}

/// <summary>How <see cref="BranchModifier"/> uses its chains.</summary>
public enum BranchMix
{
    /// <summary>Runs the chain the condition chooses.</summary>
    Switch,
    /// <summary>
    /// Runs <see cref="BranchModifier.Then"/> and <see cref="BranchModifier.Else"/> and mixes them by a weight (0 gives Else's
    /// result, 1 Then's): another action's strength, a fixed weight, or a player setting.
    /// </summary>
    Blend,
}

/// <summary>Where <see cref="BranchModifier"/>'s blend weight comes from.</summary>
public enum BranchWeight
{
    /// <summary><see cref="BranchModifier.Action"/>'s strength (0…1): a smooth change as a trigger is pressed in.</summary>
    Action,
    /// <summary><see cref="BranchModifier.Weight"/>.</summary>
    Fixed,
    /// <summary>The player's setting <see cref="BranchModifier.Setting"/> (0…1): a slider in an options menu.</summary>
    Setting,
}

/// <summary>
/// Runs one of several modifier chains as a condition holds — <see cref="Then"/> or <see cref="Else"/> by another action
/// triggered, an Enum action on an option, a player setting on, an input mode active, any <see cref="InputCondition"/>; or one of <see cref="Cases"/> by an
/// Enum action's option — or blends <see cref="Then"/> and <see cref="Else"/> by a weight (another action's strength, a
/// fixed number, a setting). An empty chain passes the value through. Each chain keeps its own memory per binding and
/// player; a chain not chosen is not run.
/// </summary>
[Tool]
public partial class BranchModifier : InputModifier
{
    private BranchCondition _condition = BranchCondition.ActionTriggered;
    private BranchMix _mix = BranchMix.Switch;
    private BranchWeight _weightFrom = BranchWeight.Action;

    /// <summary>What is asked.</summary>
    [Export]
    public BranchCondition Condition
    {
        get => _condition;
        set { _condition = value; NotifyPropertyListChanged(); }
    }

    /// <summary>The action asked about (ActionTriggered, ActionOption, OptionCases), or whose strength blends the chains.</summary>
    [Export] public EnhancedInputAction Action { get; set; }

    /// <summary>The option id the Enum action must have (ActionOption).</summary>
    [Export] public string Option { get; set; } = string.Empty;

    /// <summary>
    /// The player setting that must be on (Setting condition: a yes/no setting such as "invert_look"), or that gives the
    /// blend weight (Blend from Setting: 0…1).
    /// </summary>
    [Export] public string Setting { get; set; } = string.Empty;

    /// <summary>The input mode id that must be active (InputMode): "gamepad", "keyboard_mouse"…</summary>
    [Export] public string InputMode { get; set; } = string.Empty;

    /// <summary>The condition that must hold (Condition): any <see cref="InputCondition"/>, combined freely.</summary>
    [Help("With Condition set to Condition: the condition that runs Then (else Else).")]
    [Export] public InputCondition When { get; set; }

    /// <summary>Choose a chain, or blend Then and Else.</summary>
    [Export]
    public BranchMix Mix
    {
        get => _mix;
        set { _mix = value; NotifyPropertyListChanged(); }
    }

    /// <summary>Where the blend weight comes from (Blend).</summary>
    [Export]
    public BranchWeight WeightFrom
    {
        get => _weightFrom;
        set { _weightFrom = value; NotifyPropertyListChanged(); }
    }

    /// <summary>The blend weight (Blend from Fixed): 0 gives Else's result, 1 Then's.</summary>
    [Export(PropertyHint.Range, "0,1,0.01")] public float Weight { get; set; } = 0.5f;

    /// <summary>The modifiers run when the condition holds.</summary>
    [Export] public Godot.Collections.Array<InputModifier> Then { get; set; } = new();

    /// <summary>One chain per option of the Enum action (OptionCases).</summary>
    [Export] public Godot.Collections.Array<BranchCase> Cases { get; set; } = new();

    /// <summary>The modifiers run otherwise (OptionCases: when no case is for the action's option).</summary>
    [Export] public Godot.Collections.Array<InputModifier> Else { get; set; } = new();

    /// <summary>True when the action is read: to choose a chain or as the blend weight.</summary>
    public bool UsesAction => _mix == BranchMix.Blend
        ? _weightFrom == BranchWeight.Action
        : _condition is BranchCondition.ActionTriggered or BranchCondition.ActionOption or BranchCondition.OptionCases;

    /// <inheritdoc/>
    public override bool ReadsOtherActions
    {
        get
        {
            if (Action != null && UsesAction) return true;
            if (_mix == BranchMix.Switch && _condition == BranchCondition.Condition && When != null && When.ReadsOtherActions) return true;
            if (ChainReadsOtherActions(Then) || ChainReadsOtherActions(Else)) return true;
            if (Cases != null)
                foreach (var item in Cases)
                    if (item != null && ChainReadsOtherActions(item.Modifiers)) return true;
            return false;
        }
    }

    private static bool ChainReadsOtherActions(Godot.Collections.Array<InputModifier> chain)
    {
        if (chain == null) return false;
        foreach (var modifier in chain)
            if (modifier != null && modifier.ReadsOtherActions) return true;
        return false;
    }

    /// <summary>Whether the Then/Else condition holds for a player now (false without a player; OptionCases: whether a case is for the option).</summary>
    public bool Holds(InputPlayer player)
    {
        if (player == null) return false;
        return _condition switch
        {
            BranchCondition.ActionTriggered => Action != null && player.IsTriggered(Action),
            BranchCondition.ActionOption => Action != null && player.ReadOptionId(Action) == Option,
            BranchCondition.Setting => !string.IsNullOrEmpty(Setting) && player.GetSetting(Setting, 0) != 0,
            BranchCondition.InputMode => player.ActiveMode is { } mode && mode.Id == InputMode,
            BranchCondition.Condition => When != null && When.Evaluate(new ConditionContext(player)),
            _ => CaseIndex(player) >= 0,
        };
    }

    /// <summary>The case for the Enum action's option now (OptionCases), or −1.</summary>
    public int CaseIndex(InputPlayer player)
    {
        if (player == null || Action == null || Cases == null) return -1;
        string option = player.ReadOptionId(Action);
        for (int i = 0; i < Cases.Count; i++)
            if (Cases[i] != null && Cases[i].Option == option) return i;
        return -1;
    }

    /// <summary>The blend weight for a player now, 0…1 (Blend).</summary>
    public float BlendWeight(InputPlayer player) => Mathf.Clamp(_weightFrom switch
    {
        BranchWeight.Fixed => Weight,
        BranchWeight.Setting => player == null || string.IsNullOrEmpty(Setting) ? 0f : (float)player.GetSetting(Setting, 0),
        _ => Action != null && player != null ? player.GetValue(Action).Magnitude : 0f,
    }, 0f, 1f);

    // Each chain's memories, per binding and player.
    private sealed class Memories
    {
        public ModifierMemory[] Then = System.Array.Empty<ModifierMemory>();
        public ModifierMemory[] Else = System.Array.Empty<ModifierMemory>();
        public ModifierMemory[][] Cases = System.Array.Empty<ModifierMemory[]>();
    }

    /// <inheritdoc/>
    public override Vector4 Apply(Vector4 value, in ModifierContext context)
    {
        if (context.Memory.Custom is not Memories memories) context.Memory.Custom = memories = new Memories();
        if (_mix == BranchMix.Blend)
        {
            float weight = BlendWeight(context.Player);
            var otherwise = Run(Else, ref memories.Else, value, context);
            var then = Run(Then, ref memories.Then, value, context);
            if (context.Kind != ActionValueKind.Quaternion) return otherwise.Lerp(then, weight);
            return ActionValue.FromQuaternion(ActionValue.ToQuaternion(otherwise).Slerp(ActionValue.ToQuaternion(then), weight));
        }
        if (_condition == BranchCondition.OptionCases)
        {
            int index = CaseIndex(context.Player);
            if (index < 0) return Run(Else, ref memories.Else, value, context);
            if (memories.Cases.Length != Cases.Count)
            {
                var resized = new ModifierMemory[Cases.Count][];
                for (int i = 0; i < resized.Length; i++) resized[i] = i < memories.Cases.Length ? memories.Cases[i] : System.Array.Empty<ModifierMemory>();
                memories.Cases = resized;
            }
            return Run(Cases[index].Modifiers, ref memories.Cases[index], value, context);
        }
        return Holds(context.Player) ? Run(Then, ref memories.Then, value, context) : Run(Else, ref memories.Else, value, context);
    }

    private static Vector4 Run(Godot.Collections.Array<InputModifier> chain, ref ModifierMemory[] memories, Vector4 value, in ModifierContext context)
    {
        if (chain == null || chain.Count == 0) return value;
        if (memories.Length != chain.Count)
        {
            var resized = new ModifierMemory[chain.Count];
            for (int i = 0; i < resized.Length; i++) resized[i] = i < memories.Length ? memories[i] : new ModifierMemory();
            memories = resized;
        }
        for (int i = 0; i < chain.Count; i++)
        {
            var modifier = chain[i];
            if (modifier == null || !modifier.SupportsValueKind(context.Kind)) continue;
            value = modifier.Run(value, new ModifierContext(context.Kind, context.Delta, context.Player, memories[i], context.Nature));
        }
        return value;
    }

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        bool blend = _mix == BranchMix.Blend;
        bool shown = property["name"].AsString() switch
        {
            nameof(Condition) => !blend,
            nameof(Action) => UsesAction,
            nameof(Option) => !blend && _condition == BranchCondition.ActionOption,
            nameof(Setting) => blend ? _weightFrom == BranchWeight.Setting : _condition == BranchCondition.Setting,
            nameof(InputMode) => !blend && _condition == BranchCondition.InputMode,
            nameof(When) => !blend && _condition == BranchCondition.Condition,
            nameof(WeightFrom) => blend,
            nameof(Weight) => blend && _weightFrom == BranchWeight.Fixed,
            nameof(Then) => blend || _condition != BranchCondition.OptionCases,
            nameof(Cases) => !blend && _condition == BranchCondition.OptionCases,
            _ => true,
        };
        if (!shown) property["usage"] = (int)PropertyUsageFlags.NoEditor;
    }
}
