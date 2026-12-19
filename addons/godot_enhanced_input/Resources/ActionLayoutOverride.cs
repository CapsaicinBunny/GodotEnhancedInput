using System;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>Which settings of an action a layout overrides (see <see cref="ActionLayoutOverride"/>).</summary>
[Flags]
public enum ActionOverrideFields
{
    /// <summary>None: the action is as it is everywhere.</summary>
    None = 0,
    /// <summary>The action's own modifier chain (<see cref="EnhancedInputAction.Modifiers"/>).</summary>
    Modifiers = 1 << 0,
    /// <summary>The action's own triggers (<see cref="EnhancedInputAction.Triggers"/>): Hold becoming Toggle, say.</summary>
    Triggers = 1 << 1,
    /// <summary>The action's events (<see cref="EnhancedInputAction.Events"/>).</summary>
    Events = 1 << 2,
    /// <summary>How its bindings' values add up (<see cref="EnhancedInputAction.Accumulation"/>).</summary>
    Accumulation = 1 << 3,
}

/// <summary>
/// An action as an <see cref="InputBindingLayout"/> changes it: its own modifiers, triggers, events or how its
/// bindings add up, for an accessibility layout that turns a hold into a toggle, say. The action itself (its id,
/// value kind, what gameplay code reads) is the same in every layout; only the settings named in
/// <see cref="Fields"/> are replaced, the others are inherited from the parent layout, then from the action.
/// </summary>
[Tool]
[GlobalClass]
public partial class ActionLayoutOverride : Resource
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="ActionLayoutOverride"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    public ActionLayoutOverride() => ScriptRetention.EnsureOwnScript(this);

    /// <summary>The action it changes (its id, name or a former id).</summary>
    [Export] public string ActionId { get; set; } = string.Empty;

    /// <summary>The settings it overrides.</summary>
    [Export] public ActionOverrideFields Fields { get; set; }

    /// <summary>The action's modifier chain in the layout (when overridden).</summary>
    [Export] public Array<InputModifier> Modifiers { get; set; } = new();

    /// <summary>The action's triggers in the layout (when overridden).</summary>
    [Export] public Array<InputTrigger> Triggers { get; set; } = new();

    /// <summary>The action's events in the layout (when overridden).</summary>
    [Export] public Array<ActionEventEffect> Events { get; set; } = new();

    /// <summary>How the action's bindings add up in the layout (when overridden).</summary>
    [Export] public ValueAccumulation Accumulation { get; set; } = ValueAccumulation.Strongest;

    /// <summary>Whether it is about an action.</summary>
    [IgnoreMember]
    internal bool IsFor(EnhancedInputAction action) => action != null && action.Matches(ActionId);

    /// <summary>Whether it overrides a setting.</summary>
    [IgnoreMember]
    internal bool Overrides(ActionOverrideFields field) => (Fields & field) != 0;

    /// <summary>Whether it overrides nothing (and can be removed).</summary>
    internal bool IsEmpty => Fields == ActionOverrideFields.None;

    /// <inheritdoc/>
    public override string ToString() => $"{ActionId}: {Fields}";
}

/// <summary>An action's settings as a layout resolves them (see <see cref="InputBindingLayout.ResolveAction(EnhancedInputAction)"/>).</summary>
public readonly struct ResolvedAction
{
    /// <summary>The action.</summary>
    public EnhancedInputAction Action { get; init; }

    /// <summary>
    /// Its modifier chain: a read-only copy of the list, taken when it was resolved, so changing what it holds is not
    /// possible and later edits do not show in it. The modifiers in it are the authored resources themselves, not
    /// copies: edit those through the action or the layout's override, then refresh the user's bindings (see "What a
    /// read hands out" in the API tiers guide).
    /// </summary>
    public System.Collections.Generic.IReadOnlyList<InputModifier> Modifiers { get => _modifiers ?? ReadOnlyCopy.Of(ModifierList); private init => _modifiers = value; }

    /// <summary>Its triggers: a read-only copy of the list (its triggers are the authored resources, as for <see cref="Modifiers"/>).</summary>
    public System.Collections.Generic.IReadOnlyList<InputTrigger> Triggers { get => _triggers ?? ReadOnlyCopy.Of(TriggerList); private init => _triggers = value; }

    /// <summary>Its events: a read-only copy of the list (its events are the authored resources, as for <see cref="Modifiers"/>).</summary>
    public System.Collections.Generic.IReadOnlyList<ActionEventEffect> Events { get => _events ?? ReadOnlyCopy.Of(EventList); private init => _events = value; }

    // The authored lists themselves (the action's or an override's), for the runtime: no copy, never handed out.
    internal Array<InputModifier> ModifierList { get; init; }

    internal Array<InputTrigger> TriggerList { get; init; }

    internal Array<ActionEventEffect> EventList { get; init; }

    private readonly System.Collections.Generic.IReadOnlyList<InputModifier> _modifiers;
    private readonly System.Collections.Generic.IReadOnlyList<InputTrigger> _triggers;
    private readonly System.Collections.Generic.IReadOnlyList<ActionEventEffect> _events;

    // These settings as a public read hands them out: each list copied once, now.
    internal ResolvedAction Snapshot() => this with
    {
        Modifiers = ReadOnlyCopy.Of(ModifierList),
        Triggers = ReadOnlyCopy.Of(TriggerList),
        Events = ReadOnlyCopy.Of(EventList),
    };

    /// <summary>How its bindings add up.</summary>
    public ValueAccumulation Accumulation { get; init; }

    /// <summary>The settings the layout itself overrides.</summary>
    public ActionOverrideFields Overridden { get; init; }

    /// <summary>The settings a layout it inherits from overrides.</summary>
    public ActionOverrideFields Inherited { get; init; }

    /// <summary>Whether anything differs from the action itself.</summary>
    public bool IsChanged => Overridden != ActionOverrideFields.None || Inherited != ActionOverrideFields.None;
}
