using System;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>Which properties of a binding a layout overrides (see <see cref="BindingLayoutOverride"/>).</summary>
[Flags]
public enum BindingOverrideFields
{
    /// <summary>None: the binding is inherited unchanged.</summary>
    None = 0,
    /// <summary>What the binding reads (<see cref="ActionBinding.Source"/>).</summary>
    Source = 1 << 0,
    /// <summary>Its modifier chain (<see cref="ActionBinding.Modifiers"/>; an empty chain is an override too).</summary>
    Modifiers = 1 << 1,
    /// <summary>Its triggers, sequences included (<see cref="ActionBinding.Triggers"/>).</summary>
    Triggers = 1 << 2,
    /// <summary>Whether it is used at all in the layout.</summary>
    Enabled = 1 << 3,
    /// <summary>The glyph its prompts show (<see cref="ActionBinding.PromptGlyph"/>).</summary>
    Glyph = 1 << 4,
    /// <summary>The binding groups it belongs to (<see cref="ActionBinding.Groups"/>).</summary>
    Groups = 1 << 5,
    /// <summary>The controllers it works on (<see cref="ActionBinding.Controllers"/>).</summary>
    Controllers = 1 << 6,
    /// <summary>The slot users rebind it by (<see cref="ActionBinding.RebindId"/>): a layout can keep its rebinds apart.</summary>
    RebindId = 1 << 7,
}

/// <summary>
/// One binding as an <see cref="InputBindingLayout"/> changes it: the binding it changes (by
/// <see cref="ActionBinding.Id"/>) and the properties it replaces. Only the properties named in
/// <see cref="Fields"/> are overridden; every other one is inherited from the parent layout, then from the
/// binding itself — so an empty modifier chain that is overridden differs from one that is inherited.
/// </summary>
[Tool]
[GlobalClass]
public partial class BindingLayoutOverride : Resource
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="BindingLayoutOverride"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    public BindingLayoutOverride() => ScriptRetention.EnsureOwnScript(this);

    /// <summary>The binding it changes (<see cref="ActionBinding.Id"/>).</summary>
    [Export] public string BindingId { get; set; } = string.Empty;

    /// <summary>The properties it overrides.</summary>
    [Export] public BindingOverrideFields Fields { get; set; }

    /// <summary>What the binding reads in the layout (when <see cref="Fields"/> has <see cref="BindingOverrideFields.Source"/>).</summary>
    [Export] public InputSource Source { get; set; }

    /// <summary>Its modifier chain in the layout (when overridden).</summary>
    [Export] public Array<InputModifier> Modifiers { get; set; } = new();

    /// <summary>Its triggers in the layout (when overridden).</summary>
    [Export] public Array<InputTrigger> Triggers { get; set; } = new();

    /// <summary>Whether the binding is used in the layout (when overridden).</summary>
    [Export] public bool Enabled { get; set; } = true;

    /// <summary>The glyph its prompts show in the layout (when overridden; null: automatic).</summary>
    [Export] public Texture2D PromptGlyph { get; set; }

    /// <summary>The binding groups it belongs to in the layout (when overridden; empty: every control scheme).</summary>
    [Export] public string[] Groups { get; set; } = System.Array.Empty<string>();

    /// <summary>The controllers it works on in the layout (when overridden; none: every controller).</summary>
    [Export] public ControllerFamilies Controllers { get; set; } = ControllerFamilies.None;

    /// <summary>The slot users rebind it by in the layout (when overridden; empty: not rebindable there).</summary>
    [Export] public string RebindId { get; set; } = string.Empty;

    /// <summary>Whether it overrides a property.</summary>
    [IgnoreMember]
    internal bool Overrides(BindingOverrideFields field) => (Fields & field) != 0;

    /// <summary>Whether it overrides nothing (and can be removed).</summary>
    internal bool IsEmpty => Fields == BindingOverrideFields.None;

    /// <inheritdoc/>
    public override string ToString() => $"{BindingId}: {Fields}";
}
