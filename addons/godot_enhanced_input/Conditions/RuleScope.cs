using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// What a <see cref="RuleCondition"/>'s rule can ask, as functions: <c>held("aim")</c>, <c>value("brake") &gt; 0.5</c>,
/// <c>device() == "Joypad"</c>. Actions are named by id or name. The names are lower case, as GDScript's are.
/// </summary>
[SuppressMessage("Style", "IDE1006:Naming Styles", Justification = "Called by name from rules, in GDScript's style.")]
public partial class RuleScope : RefCounted
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="RuleScope"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    public RuleScope() => ScriptRetention.EnsureOwnScript(this);

    /// <summary>The runtime the rule is asked about (set by <see cref="RuleCondition"/> for one evaluation).</summary>
    [IgnoreMember]
    internal InputPlayer Player { get; set; }

    /// <summary>
    /// The action names the rule spells out (null: any). A name outside it, built while the rule runs, finds nothing,
    /// so every action a rule reads is one the user knows to evaluate first.
    /// </summary>
    public IReadOnlyList<string> Allowed { get; internal set; }

    [IgnoreMember]
    private bool IsAllowed(string action)
    {
        if (Allowed == null) return true;
        for (int i = 0; i < Allowed.Count; i++)
            if (Allowed[i] == action) return true;
        return false;
    }

    [IgnoreMember]
    private EnhancedInputAction Find(string action)
    {
        if (!IsAllowed(action)) return null;
        var found = Player?.FindAction(action);
        if (found != null) Player.GetPhaseThisTick(found);   // evaluated for this step first, so the order is kept
        return found;
    }

    [IgnoreMember]
    [ScriptEntry("held", "Whether the action's input is held (non-zero this step, before its triggers).")]
    private bool ScriptHeld(string action, string method) => Find(action) is { } a && Player.GetState(a).InputValue.IsNonZero;

    [IgnoreMember]
    [ScriptEntry("triggered", "Whether the action is triggered this step.")]
    private bool ScriptTriggered(string action, string method) => Find(action) is { } a && Player.GetPhase(a) == TriggerPhase.Triggered;

    [IgnoreMember]
    [ScriptEntry("value", "How strongly the action is actuated (0…1 for buttons and triggers, a stick's length).")]
    private float ScriptValue(string action, string method) => Find(action) is { } a ? Player.GetValue(a).Magnitude : 0f;

    [IgnoreMember]
    [ScriptEntry("axis", "One component of the action's value (0: x, 1: y, 2: z, 3: w).")]
    private float ScriptAxis(string action, int index, string method)
    {
        if (Find(action) is not { } a || index < 0 || index > 3) return 0f;
        return Player.GetValue(a).Raw[index];
    }

    [IgnoreMember]
    [ScriptEntry("option", "An Enum action's current option id (\"\" without one).")]
    private string ScriptOption(string action, string method) => Find(action) is { } a ? Player.ReadOptionId(a) : string.Empty;

    [IgnoreMember]
    [ScriptEntry("held_for", "Seconds the action has been under way (ongoing or triggered); 0 while idle.")]
    private double ScriptHeldFor(string action, string method)
        => Find(action) is { } a && Player.GetState(a) is { Phase: not TriggerPhase.Idle } state ? state.ElapsedSeconds : 0;

    [IgnoreMember]
    [ScriptEntry("triggered_for", "Seconds the action has been triggered; 0 while not.")]
    private double ScriptTriggeredFor(string action, string method)
        => Find(action) is { } a && Player.GetState(a) is { IsTriggered: true } state ? state.TriggeredSeconds : 0;

    [IgnoreMember]
    [ScriptEntry("since_triggered", "Seconds since the action last started firing (a very large number when it never did).")]
    private double ScriptSinceTriggered(string action, string method)
    {
        if (Find(action) is not { } a) return double.MaxValue;
        double last = Player.GetState(a).LastTriggeredTime;
        return double.IsNegativeInfinity(last) ? double.MaxValue : Player.InputTime - last;
    }

    [IgnoreMember]
    [ScriptEntry("has", "Whether the action's reading has a status (<see cref=\"ActionStatus\"/>, as words): <c>has(\"pen\", \"hovering\")</c>, <c>has(\"head\", \"rotation_tracked\")</c>. An unknown status is false.")]
    private bool ScriptHas(string action, string status, string method)
        => ActionStatusCondition.TryParse(status, out var parsed) && parsed != ActionStatus.JointTracked
           && Find(action) is { } a && ActionStatusCondition.Holds(Player.GetValue(a), parsed);

    [IgnoreMember]
    [ScriptEntry("field", "The strength of one field of the action's value (<see cref=\"ValueField\"/>, as words): <c>field(\"touch\", \"pressure\") &gt; 0.75</c>. An unknown field is 0.")]
    private float ScriptField(string action, string name, string method) => FieldOf(action, name, -1);

    [IgnoreMember]
    [ScriptEntry("field_axis", "One component of a field (0: x … 3: w): <c>field_axis(\"head\", \"position\", 1)</c> is the head's height.")]
    private float ScriptFieldAxis(string action, string name, int index, string method) => index is >= 0 and <= 3 ? FieldOf(action, name, index) : 0f;

    [IgnoreMember]
    private float FieldOf(string action, string name, int component)
    {
        if (Find(action) is not { } a) return 0f;
        if (!System.Enum.TryParse((name ?? string.Empty).Replace("_", string.Empty), ignoreCase: true, out ValueField which)
            || !System.Enum.IsDefined(which)) return 0f;
        var value = Player.GetValue(a).GetField(which);
        return component >= 0 ? value[component] : value.Length();
    }

    [IgnoreMember]
    [ScriptEntry("joint_tracked", "Whether a skeleton action's joint is tracked, by the joint's name: <c>joint_tracked(\"left_hand\", \"index_tip\")</c>.")]
    private bool ScriptJointTracked(string action, string joint, string method)
        => Find(action) is { } a && ActionStatusCondition.Holds(Player.GetValue(a), ActionStatus.JointTracked, joint);

    [IgnoreMember]
    [ScriptEntry("setting", "A user setting (0 when not set).")]
    private double ScriptSetting(string name, string method) => Player?.GetSetting(name, 0) ?? 0;

    [IgnoreMember]
    [ScriptEntry("flag", "Whether a user setting is on (not zero).")]
    private bool ScriptFlag(string name, string method) => Player?.GetFlag(name) ?? false;

    [IgnoreMember]
    [ScriptEntry("device", "The kind of device last used: \"KeyboardMouse\", \"Joypad\", \"Touch\", \"Pen\", \"Other\"…")]
    private string ScriptDevice(string method) => Player?.LastDeviceKind.ToString() ?? string.Empty;

    [IgnoreMember]
    [ScriptEntry("family", "The family of the controller in use (\"PlayStation\", \"Xbox\"…; \"Unknown\" when none is known).")]
    private string ScriptFamily(string method) => (Player?.CurrentDevice?.Family ?? ControllerFamily.Unknown).ToString();

    [IgnoreMember]
    [ScriptEntry("scheme", "The active control scheme's id (\"\" without one).")]
    private string ScriptScheme(string method) => Player?.ActiveMode?.Id ?? string.Empty;

    [IgnoreMember]
    [ScriptEntry("context", "Whether a mapping context is active, by id or name.")]
    private bool ScriptContext(string idOrName, string method)
        => Player?.FindContext(idOrName) is { } found && Player.HasContext(found);

    [IgnoreMember]
    [ScriptEntry("user", "The user the rule is asked about, or null (a test or a tool).")]
    private InputUser ScriptUser(string method) => StepReads.User(Player);

    [IgnoreMember]
    [ScriptEntry("time", "The user's input time, in seconds.")]
    private double ScriptTime(string method) => Player?.InputTime ?? 0;
}
