using Godot;

namespace GodotEnhancedInput;

/// <summary>What an <see cref="EventNode"/> does when the sequence reaches it.</summary>
public enum SequenceEventKind
{
    /// <summary>Raises a named event the game listens to (<see cref="InputPlayer.SequenceEventRaised"/>, the <c>SequenceEvent</c> signal).</summary>
    Event,
    /// <summary>Fires another action (as if pressed for one step; it is seen on the next frame).</summary>
    FireAction,
    /// <summary>Plays a haptic effect on the player's devices.</summary>
    Haptic,
    /// <summary>Sets a variable: a player setting (<see cref="EventNode.Variable"/>) that conditions and rules can read.</summary>
    SetVariable,
}

/// <summary>
/// A marker on the way: when the sequence reaches it, it raises a named event ("play_flares"), fires another action,
/// or plays a haptic effect, and the sequence moves straight on. Markers run after the step that reached them.
/// </summary>
[Tool]
public partial class EventNode : SequenceNode, IEventEffect
{
    /// <summary>What the marker does.</summary>
    [Help("Event: a named event your game listens to. Fire Action: fires another action. Haptic: plays a rumble. Set Variable: sets a player setting.")]
    [Export] public SequenceEventKind Kind { get; set; } = SequenceEventKind.Event;

    /// <summary>The event's name (<see cref="SequenceEventKind.Event"/>).</summary>
    [Help("The event's name, as your game's SequenceEvent handler receives it: play_flares, charge_ready…")]
    [Export] public StringName EventName { get; set; } = new("event");

    /// <summary>The action to fire (<see cref="SequenceEventKind.FireAction"/>).</summary>
    [Help("The action to fire.")]
    [Export] public EnhancedInputAction Action { get; set; }

    /// <summary>The effect to play (<see cref="SequenceEventKind.Haptic"/>).</summary>
    [Help("The haptic effect to play.")]
    [Export] public HapticEffect Haptic { get; set; }

    /// <summary>How strongly to play it (0…1).</summary>
    [Help("How strongly to play the effect (0…1).")]
    [Export(PropertyHint.Range, "0,1,0.01")] public float Strength { get; set; } = 1f;

    /// <summary>The variable to set (<see cref="SequenceEventKind.SetVariable"/>): a player setting's name.</summary>
    [Help("The variable to set: a player setting, which Setting conditions and rules (setting(), flag()) read.")]
    [Export] public string Variable { get; set; } = string.Empty;

    /// <summary>The value to set it to.</summary>
    [Help("The value to set it to (1: on, 0: off).")]
    [Export] public float Value { get; set; } = 1f;

    /// <summary>A named event.</summary>
    public static EventNode Named(string name) => new() { EventName = new StringName(name) };

    /// <inheritdoc/>
    public override bool IsInstant => true;

    /// <inheritdoc/>
    public override NodeResult Update(in SequenceContext context, NodeRun run) => NodeResult.Done;

    /// <inheritdoc/>
    public override string Describe() => Kind switch
    {
        SequenceEventKind.FireAction => $"⚡ Fire {NameOf(Action)}",
        SequenceEventKind.SetVariable => $"⚡ {(string.IsNullOrEmpty(Variable) ? "(no variable)" : Variable)} = {Value:0.##}",
        SequenceEventKind.Haptic => Haptic == null ? "⚡ Haptic (none)" : $"⚡ Haptic {(string.IsNullOrEmpty(Haptic.ResourceName) ? "effect" : Haptic.ResourceName)}",
        _ => $"⚡ {EventName}",
    };

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        bool hidden = property["name"].AsString() switch
        {
            nameof(EventName) => Kind != SequenceEventKind.Event,
            nameof(Action) => Kind != SequenceEventKind.FireAction,
            nameof(Haptic) or nameof(Strength) => Kind != SequenceEventKind.Haptic,
            nameof(Variable) or nameof(Value) => Kind != SequenceEventKind.SetVariable,
            _ => false,
        };
        if (hidden) property["usage"] = (int)PropertyUsageFlags.NoEditor;
    }
}
