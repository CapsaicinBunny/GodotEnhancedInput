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

    /// <summary>Whether the action's input is held (non-zero this step, before its triggers).</summary>
    public bool held(string action) => Find(action) is { } a && Player.GetState(a).InputValue.IsNonZero;

    /// <summary>Whether the action is triggered this step.</summary>
    public bool triggered(string action) => Find(action) is { } a && Player.GetPhase(a) == TriggerPhase.Triggered;

    /// <summary>How strongly the action is actuated (0…1 for buttons and triggers, a stick's length).</summary>
    public float value(string action) => Find(action) is { } a ? Player.GetValue(a).Magnitude : 0f;

    /// <summary>One component of the action's value (0: x, 1: y, 2: z, 3: w).</summary>
    public float axis(string action, int index)
    {
        if (Find(action) is not { } a || index < 0 || index > 3) return 0f;
        return Player.GetValue(a).Raw[index];
    }

    /// <summary>An Enum action's current option id ("" without one).</summary>
    public string option(string action) => Find(action) is { } a ? Player.ReadOptionId(a) : string.Empty;

    /// <summary>Seconds the action has been under way (ongoing or triggered); 0 while idle.</summary>
    public double held_for(string action)
        => Find(action) is { } a && Player.GetState(a) is { Phase: not TriggerPhase.Idle } state ? state.ElapsedSeconds : 0;

    /// <summary>Seconds the action has been triggered; 0 while not.</summary>
    public double triggered_for(string action)
        => Find(action) is { } a && Player.GetState(a) is { IsTriggered: true } state ? state.TriggeredSeconds : 0;

    /// <summary>Seconds since the action last started firing (a very large number when it never did).</summary>
    public double since_triggered(string action)
    {
        if (Find(action) is not { } a) return double.MaxValue;
        double last = Player.GetState(a).LastTriggeredTime;
        return double.IsNegativeInfinity(last) ? double.MaxValue : Player.InputTime - last;
    }

    /// <summary>
    /// Whether the action's reading has a status (<see cref="ActionStatus"/>, as words): <c>has("pen", "hovering")</c>,
    /// <c>has("head", "rotation_tracked")</c>. An unknown status is false.
    /// </summary>
    public bool has(string action, string status)
        => ActionStatusCondition.TryParse(status, out var parsed) && parsed != ActionStatus.JointTracked
           && Find(action) is { } a && ActionStatusCondition.Holds(Player.GetValue(a), parsed);

    /// <summary>
    /// The strength of one field of the action's value (<see cref="ValueField"/>, as words):
    /// <c>field("touch", "pressure") &gt; 0.75</c>. An unknown field is 0.
    /// </summary>
    public float field(string action, string name) => FieldOf(action, name, -1);

    /// <summary>One component of a field (0: x … 3: w): <c>field_axis("head", "position", 1)</c> is the head's height.</summary>
    public float field_axis(string action, string name, int index) => index is >= 0 and <= 3 ? FieldOf(action, name, index) : 0f;

    [IgnoreMember]
    private float FieldOf(string action, string name, int component)
    {
        if (Find(action) is not { } a) return 0f;
        if (!System.Enum.TryParse((name ?? string.Empty).Replace("_", string.Empty), ignoreCase: true, out ValueField which)
            || !System.Enum.IsDefined(which)) return 0f;
        var value = Player.GetValue(a).GetField(which);
        return component >= 0 ? value[component] : value.Length();
    }

    /// <summary>Whether a skeleton action's joint is tracked, by the joint's name: <c>joint_tracked("left_hand", "index_tip")</c>.</summary>
    public bool joint_tracked(string action, string joint)
        => Find(action) is { } a && ActionStatusCondition.Holds(Player.GetValue(a), ActionStatus.JointTracked, joint);

    /// <summary>A user setting (0 when not set).</summary>
    public double setting(string name) => Player?.GetSetting(name, 0) ?? 0;

    /// <summary>Whether a user setting is on (not zero).</summary>
    public bool flag(string name) => Player?.GetFlag(name) ?? false;

    /// <summary>The kind of device last used: "KeyboardMouse", "Joypad", "Touch", "Pen", "Other"…</summary>
    public string device() => Player?.LastDeviceKind.ToString() ?? string.Empty;

    /// <summary>The family of the controller in use ("PlayStation", "Xbox"…; "Unknown" when none is known).</summary>
    public string family() => (Player?.CurrentDevice?.Family ?? ControllerFamily.Unknown).ToString();

    /// <summary>The active control scheme's id ("" without one).</summary>
    public string scheme() => Player?.ActiveMode?.Id ?? string.Empty;

    /// <summary>Whether a mapping context is active, by id or name.</summary>
    public bool context(string idOrName)
        => Player?.FindContext(idOrName) is { } found && Player.HasContext(found);

    /// <summary>The user the rule is asked about, or null (a test or a tool).</summary>
    public InputUser user() => StepReads.User(Player);

    /// <summary>The user's input time, in seconds.</summary>
    public double time() => Player?.InputTime ?? 0;
}
