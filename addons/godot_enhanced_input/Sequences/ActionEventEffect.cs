using Godot;
using System.Globalization;

namespace GodotEnhancedInput;

/// <summary>When an <see cref="ActionEventEffect"/> runs.</summary>
public enum ActionEventMoment
{
    /// <summary>When a macro step raises it by name (an <see cref="EventNode"/> naming it).</summary>
    Raised,
    /// <summary>When the action starts (leaves idle).</summary>
    Started,
    /// <summary>Each step the action is triggered.</summary>
    Triggered,
    /// <summary>When the action completes (triggered, then let go).</summary>
    Completed,
    /// <summary>When the action is canceled (ongoing, then let go without firing).</summary>
    Canceled,
    /// <summary>When a step of one of its macros is done.</summary>
    MacroStep,
    /// <summary>When one of its macros is performed to the end.</summary>
    MacroDone,
    /// <summary>When one of its macros breaks: a step came too late, Cancel When held, or (Strict Order) a step came out of turn.</summary>
    MacroFailed,
}

/// <summary>What an event does: an <see cref="EventNode"/> in a macro, or an <see cref="ActionEventEffect"/> on an action.</summary>
public interface IEventEffect
{
    /// <summary>What it does.</summary>
    SequenceEventKind Kind { get; }

    /// <summary>The event's name, for <see cref="SequenceEventKind.Event"/>.</summary>
    StringName EventName { get; }

    /// <summary>The action it fires, for <see cref="SequenceEventKind.FireAction"/>.</summary>
    EnhancedInputAction Action { get; }

    /// <summary>The effect it plays, for <see cref="SequenceEventKind.Haptic"/>.</summary>
    HapticEffect Haptic { get; }

    /// <summary>How strongly it plays the effect.</summary>
    float Strength { get; }

    /// <summary>The variable it sets, for <see cref="SequenceEventKind.SetVariable"/>.</summary>
    string Variable { get; }

    /// <summary>The value it sets the variable to.</summary>
    float Value { get; }
}

/// <summary>Shared parts of the <see cref="IEventEffect"/>s (<see cref="EventNode"/> and <see cref="ActionEventEffect"/>).</summary>
internal static class EventEffects
{
    /// <summary>Whether the Inspector hides an effect's property for a kind (the ones only another kind uses).</summary>
    public static bool Hides(string property, SequenceEventKind kind) => property switch
    {
        nameof(IEventEffect.EventName) => kind != SequenceEventKind.Event,
        nameof(IEventEffect.Action) => kind != SequenceEventKind.FireAction,
        nameof(IEventEffect.Haptic) or nameof(IEventEffect.Strength) => kind != SequenceEventKind.Haptic,
        nameof(IEventEffect.Variable) or nameof(IEventEffect.Value) => kind != SequenceEventKind.SetVariable,
        _ => false,
    };
}

/// <summary>
/// An event of an action, shared by all its bindings: it runs at a moment of the action (started, triggered, completed,
/// canceled), of one of its macros (a step done, performed to the end, broken), or when a macro step raises it by name.
/// It raises a named event the game listens to (<see cref="InputUser.SequenceEventRaised"/>, with why and where), fires
/// another action, plays a haptic effect, or sets a variable (a user setting).
/// </summary>
[Tool]
[Icon("res://addons/godot_enhanced_input/Icons/InputTrigger.svg")]
public partial class ActionEventEffect : Resource, IEventEffect
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="ActionEventEffect"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    public ActionEventEffect() => ScriptRetention.EnsureOwnScript(this);

    /// <summary>The event's name: what the game receives, and what macro steps raise it by.</summary>
    [Help("The event's name: what your game's SequenceEvent handler receives, and what a macro's Event step names to raise it.")]
    [Export] public StringName Name { get; set; } = new("event");

    /// <summary>When it runs.</summary>
    [Help("When it runs: raised by a macro step, a moment of the action (started, triggered, completed, canceled), or of a macro (a step done, done, failed).")]
    [Export] public ActionEventMoment When { get; set; } = ActionEventMoment.Raised;

    /// <summary>What it does.</summary>
    [Help("Event: a named event your game listens to. Fire Action: fires another action. Haptic: plays a rumble. Set Variable: sets a player setting.")]
    [Export] public SequenceEventKind Kind { get; set; } = SequenceEventKind.Event;

    /// <summary>The action to fire.</summary>
    [Help("The action to fire.")]
    [Export] public EnhancedInputAction Action { get; set; }

    /// <summary>The effect to play.</summary>
    [Help("The haptic effect to play.")]
    [Export] public HapticEffect Haptic { get; set; }

    /// <summary>How strongly to play it (0…1).</summary>
    [Help("How strongly to play the effect (0…1).")]
    [Export(PropertyHint.Range, "0,1,0.01")] public float Strength { get; set; } = 1f;

    /// <summary>The variable to set (a user setting).</summary>
    [Help("The variable to set: a player setting, which Setting conditions and rules read.")]
    [Export] public string Variable { get; set; } = string.Empty;

    /// <summary>The value to set it to.</summary>
    [Help("The value to set it to (1: on, 0: off).")]
    [Export] public float Value { get; set; } = 1f;

    /// <inheritdoc/>
    StringName IEventEffect.EventName => Name;

    /// <summary>An event.</summary>
    [IgnoreMember]
    public static ActionEventEffect Named(string name, ActionEventMoment when = ActionEventMoment.Raised) => new() { Name = new StringName(name), When = when };

    /// <summary>The event in a few words ("move_left · when a macro fails · event").</summary>
    [IgnoreMember]
    public string Describe()
    {
        string when = When switch
        {
            ActionEventMoment.Raised => "raised by a step",
            ActionEventMoment.MacroStep => "each macro step",
            ActionEventMoment.MacroDone => "macro done",
            ActionEventMoment.MacroFailed => "macro failed",
            _ => $"on {When.ToString().ToLowerInvariant()}",
        };
        string what = Kind switch
        {
            SequenceEventKind.FireAction => $"fires {Action?.GetDisplayName() ?? "(no action)"}",
            SequenceEventKind.Haptic => "rumble",
            SequenceEventKind.SetVariable => string.Create(CultureInfo.InvariantCulture, $"{(string.IsNullOrEmpty(Variable) ? "(no variable)" : Variable)} = {Value:0.##}"),
            _ => "event",
        };
        return $"{when} · {what}";
    }

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        // EventName is not exported here: Name is, and it shows for every kind.
        PropertyVisibility.HideIf(property, EventEffects.Hides(property["name"].AsString(), Kind));
    }
}
