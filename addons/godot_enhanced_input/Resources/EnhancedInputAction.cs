using System;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>
/// Something a user wants to do — "Jump", "Move", "Look" — with the shape of its value.
/// Gameplay code reads actions, never keys. Actions are compared by resource identity: two
/// resources with the same name are two different actions.
/// </summary>
[Tool]
[GlobalClass]
[Icon("res://addons/godot_enhanced_input/Icons/EnhancedInputAction.svg")]
public partial class EnhancedInputAction : EnhancedInputResource
{
    private string _name = string.Empty;

    /// <summary>
    /// Identifier used to match <see cref="InputEventAction"/> events and for logs and debug views.
    /// When empty, the resource file name (without extension) is used.
    /// </summary>
    [Export]
    public string Name
    {
        get => string.IsNullOrEmpty(_name) ? FallbackName() : _name;
        set => _name = value ?? string.Empty;
    }

    /// <summary>
    /// Stable identifier, independent of the name shown, the file name and the object — saved settings,
    /// recordings, configurations and tools refer to it, so renaming or moving the resource breaks nothing.
    /// Empty: <see cref="Name"/> (it is written into the file the first time the resource is saved).
    /// </summary>
    [Export]
    public string Id
    {
        get => string.IsNullOrEmpty(_id) ? Name : _id;
        set => _id = value ?? string.Empty;
    }

    private string _id = string.Empty;

    /// <summary>Ids this action had before; recordings and saves that use them still find it.</summary>
    [Export] public string[] FormerIds { get; set; } = System.Array.Empty<string>();

    /// <summary>Whether a text is this action's id, name or a former id.</summary>
    [IgnoreMember]
    public bool Matches(string idOrName) => MatchesIdentity(idOrName, Id, Name, FormerIds);

    /// <summary>Text for menus and prompts. Falls back to <see cref="Name"/>.</summary>
    [Export] public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// The name of a Godot InputMap action to press while this action is triggered (with its strength), so
    /// addons and code that read <c>Input.IsActionPressed</c> keep working; empty: none.
    /// </summary>
    [Export] public string MirrorToInputMap { get; set; } = string.Empty;

    /// <summary>
    /// Input buffering (<see cref="InputUser.TryConsumeBufferedTrigger"/>): keep a buffered press when the action is
    /// cut off (the last active context binding it removed, the action disabled, focus lost…). Off by default: a cut-off forgets it.
    /// </summary>
    [Export] public bool KeepBufferedWhenCanceled { get; set; }

    /// <summary>
    /// How the action reports while it is held (see <see cref="ActionEvaluation"/>): every frame
    /// (default), only when its value changes, only on presses and releases, per control, or as a
    /// tracked pose.
    /// </summary>
    [Export] public ActionEvaluation Evaluation { get; set; } = ActionEvaluation.Continuous;

    /// <summary>The shape of the value.</summary>
    [Export]
    public ActionValueKind ValueKind
    {
        get => _valueKind;
        set
        {
            if (_valueKind == value) return;
            _valueKind = value;
            ActionEvaluationStages.Invalidate();
            NotifyPropertyListChanged();   // show the settings of the new kind
        }
    }

    private ActionValueKind _valueKind = ActionValueKind.Digital;

    /// <summary>How the values of several bindings that drive this action at once are combined.</summary>
    [Export] public ValueAccumulation Accumulation { get; set; } = ValueAccumulation.Strongest;

    /// <summary>
    /// Structured kinds (not enums): which binding gives the value when several have one (<see cref="BindingOwnership"/>).
    /// <see cref="BindingOwnership.Default"/> follows the kind.
    /// </summary>
    [Export] public BindingOwnership Ownership { get; set; } = BindingOwnership.Default;

    /// <summary>The ownership the action uses: <see cref="Ownership"/>, or its kind's default.</summary>
    public BindingOwnership EffectiveOwnership => Ownership != BindingOwnership.Default ? Ownership : DefaultOwnershipFor(ValueKind);

    /// <summary>
    /// A kind's default ownership: <see cref="BindingOwnership.WhileActuated"/> for rays (a pointer that stops aiming
    /// yields to one that aims), <see cref="BindingOwnership.WhilePresent"/> for the others, so a contact, a stroke or a
    /// tracked pose never changes hands half-way.
    /// </summary>
    [IgnoreMember]
    internal static BindingOwnership DefaultOwnershipFor(ActionValueKind kind)
        => kind == ActionValueKind.Ray3D ? BindingOwnership.WhileActuated : BindingOwnership.WhilePresent;

    private bool _consumeInput = true;
    private static int _consumptionVersion;

    // Actions are shared resources. Polling one version lets each runtime refresh its own consumption map.
    internal static int ConsumptionVersion => System.Threading.Volatile.Read(ref _consumptionVersion);

    /// <summary>
    /// When on, a binding of this action takes the input it is using from all lower-priority contexts, while it uses
    /// it: a key while pressed, a key with modifiers while every key of it is held, an axis or composite part while it
    /// gives input, on any device the device its reading uses. Input no binding is using reaches the contexts below.
    /// </summary>
    [Export]
    public bool ConsumeInput
    {
        get => _consumeInput;
        set
        {
            if (_consumeInput == value) return;
            _consumeInput = value;
            System.Threading.Interlocked.Increment(ref _consumptionVersion);
        }
    }

    /// <summary>When off, the action receives no input while the scene tree is paused.</summary>
    [Export] public bool TriggerWhenPaused { get; set; }

    /// <summary>Modifiers applied to the combined value of all bindings.</summary>
    [Export]
    public Array<InputModifier> Modifiers
    {
        get { Stages.Share(); return Stages.Modifiers; }
        set { Stages.Share(); Stages.Modifiers = value; }
    }

    /// <summary>Triggers evaluated on the combined value; they gate the bindings' phase.</summary>
    [Export]
    public Array<InputTrigger> Triggers
    {
        get { Stages.Share(); return Stages.Triggers; }
        set { Stages.Share(); Stages.Triggers = value; }
    }

    internal ActionEvaluationStages Stages = new();

    /// <summary>
    /// The action's events, shared by all its bindings: run at its moments (started, triggered…), at its macros' moments
    /// (a step done, done, failed), or when a macro step raises one by name. See <see cref="ActionEventEffect"/>.
    /// </summary>
    [Export] public Array<ActionEventEffect> Events { get; set; } = new();

    /// <summary>Free-form notes for designers.</summary>
    [Export(PropertyHint.MultilineText)] public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Problems with this action itself (not one of its mappings) marked as intentional (their
    /// <see cref="BindingIssue.Key"/>); see <see cref="EnhancedInputMappingContext.IntentionalIssues"/>.
    /// </summary>
    [ExportGroup("Validation")]
    [ApiTier(ApiTier.Tooling)]
    [Export] public string[] IntentionalIssues { get; set; } = System.Array.Empty<string>();

    // ------------------------------------------------------------------
    //  Enum actions
    // ------------------------------------------------------------------

    /// <summary>The options of an <see cref="ActionValueKind.Enum"/> action, in order (the index is the value; the id is what bindings refer to).</summary>
    [ExportGroup("Enum")]
    [Export] public Array<InputEnumOption> Options { get; set; } = new();

    /// <summary>How the option is picked (<see cref="EnumSelection"/>).</summary>
    [Export] public EnumSelection Selection { get; set; } = EnumSelection.WhileHeld;

    /// <summary>The option selected when nothing selects one (<see cref="EnumSelection.WhileHeld"/>) and before anything has. Empty: the first option.</summary>
    [Export] public string DefaultOptionId { get; set; } = string.Empty;

    /// <summary>What an index or id the action does not have selects.</summary>
    [Export] public InvalidOption InvalidOption { get; set; } = InvalidOption.UseDefault;

    // ------------------------------------------------------------------
    //  Integer actions
    // ------------------------------------------------------------------

    /// <summary>How an <see cref="ActionValueKind.Integer"/> action rounds (after its modifiers).</summary>
    [ExportGroup("Integer")]
    [Export] public IntegerRounding IntegerRounding { get; set; } = IntegerRounding.Round;

    /// <summary>Clamp an integer action to <see cref="IntegerMinimum"/>…<see cref="IntegerMaximum"/>.</summary>
    [Export]
    public bool ClampInteger
    {
        get => _clampInteger;
        set
        {
            if (_clampInteger == value) return;
            _clampInteger = value;
            NotifyPropertyListChanged();
        }
    }

    private bool _clampInteger;

    /// <summary>Smallest value when <see cref="ClampInteger"/> is on.</summary>
    [Export] public int IntegerMinimum { get; set; }

    /// <summary>Largest value when <see cref="ClampInteger"/> is on.</summary>
    [Export] public int IntegerMaximum { get; set; } = 10;

    /// <summary>Largest magnitude an integer action represents exactly (2^24); values beyond it saturate.</summary>
    public const int IntegerLimit = 16_777_216;

    /// <summary>The index of an option id, or −1.</summary>
    [IgnoreMember]
    internal int IndexOfOption(string id)
    {
        if (string.IsNullOrEmpty(id) || Options == null) return -1;
        for (int i = 0; i < Options.Count; i++)
            if (Options[i] != null && Options[i].Id == id) return i;
        return -1;
    }

    /// <summary>The index of the default option (the first when none or an unknown one is set; −1 without options).</summary>
    internal int DefaultOptionIndex
    {
        get
        {
            int index = IndexOfOption(DefaultOptionId);
            return index >= 0 ? index : (Options != null && Options.Count > 0 ? 0 : -1);
        }
    }

    /// <summary>The option at an index, or null.</summary>
    [IgnoreMember]
    internal InputEnumOption GetOption(int index) => Options != null && index >= 0 && index < Options.Count ? Options[index] : null;

    /// <summary>Rounds and limits a value the way this integer action does.</summary>
    [IgnoreMember]
    internal float ToInteger(float value)
    {
        if (float.IsNaN(value)) return 0f;
        float whole = IntegerRounding switch
        {
            IntegerRounding.Floor => MathF.Floor(value),
            IntegerRounding.Ceiling => MathF.Ceiling(value),
            IntegerRounding.Truncate => MathF.Truncate(value),
            _ => MathF.Round(value, MidpointRounding.AwayFromZero),
        };
        whole = Math.Clamp(whole, -IntegerLimit, IntegerLimit);
        if (ClampInteger) whole = Math.Clamp(whole, Math.Min(IntegerMinimum, IntegerMaximum), Math.Max(IntegerMinimum, IntegerMaximum));
        return whole + 0f;   // no negative zero
    }

    /// <inheritdoc/>
    public override void _ValidateProperty(Dictionary property)
    {
        string name = property["name"].AsString();
        bool visible = name switch
        {
            nameof(Options) or nameof(Selection) or nameof(DefaultOptionId) or nameof(InvalidOption) => ValueKind == ActionValueKind.Enum,
            nameof(IntegerRounding) or nameof(ClampInteger) => ValueKind == ActionValueKind.Integer,
            nameof(IntegerMinimum) or nameof(IntegerMaximum) => ValueKind == ActionValueKind.Integer && ClampInteger,
            nameof(Accumulation) => !ValueFields.IsStructured(ValueKind),
            nameof(Ownership) => ValueFields.IsStructured(ValueKind) && ValueKind != ActionValueKind.Enum,
            _ => true,
        };
        PropertyVisibility.ShowIf(property, visible);

        // An empty list is not saved. Their getters share the lists with the scheduler, which hides the empty-list
        // default from Godot's generator: without this every saved action gained "Modifiers = []" and "Triggers = []".
        // Read here without sharing them, as the property list is built for every save and inspection.
        if ((name == nameof(Modifiers) && (Stages.Modifiers?.Count ?? 0) == 0) || (name == nameof(Triggers) && (Stages.Triggers?.Count ?? 0) == 0))
            property["usage"] = property["usage"].AsInt64() & ~(long)PropertyUsageFlags.Storage;
    }

    /// <summary>Creates an action in code.</summary>
    [IgnoreMember]
    public static EnhancedInputAction Create(string name, ActionValueKind kind = ActionValueKind.Digital)
        => new() { Name = name, ValueKind = kind };

    /// <summary>Text for menus and prompts.</summary>
    [IgnoreMember]
    public string GetDisplayName() => string.IsNullOrEmpty(DisplayName) ? Name : DisplayName;

    /// <inheritdoc/>
    public override string ToString() => string.IsNullOrEmpty(Name) ? $"EnhancedInputAction#{GetInstanceId()}" : Name;
}

/// <summary>The action's stage settings and scheduler invalidation, kept off the Godot script surface.</summary>
internal struct ActionEvaluationStages()
{
    public Array<InputModifier> Modifiers = new();
    public Array<InputTrigger> Triggers = new();
    public bool Shared;

    private static int _version;
    internal static int Version => System.Threading.Volatile.Read(ref _version);
    internal static void Invalidate() => System.Threading.Interlocked.Increment(ref _version);

    // Godot arrays can change through any alias. Once exposed, an action keeps polling the lists.
    public void Share()
    {
        if (Shared) return;
        Shared = true;
        Invalidate();
    }
}
