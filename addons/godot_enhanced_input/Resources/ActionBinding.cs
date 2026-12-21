using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>
/// "This source drives this action", with modifiers and triggers that apply to this binding only.
/// </summary>
[Tool]
[Icon("res://addons/godot_enhanced_input/Icons/ActionBinding.svg")]
public partial class ActionBinding : Resource
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    /// <summary>Initializes a new instance of the <see cref="ActionBinding"/> class.</summary>
    // A game's subclass holds its own script from its first object (godotengine/godot#109711 workaround).
    public ActionBinding() => ScriptRetention.EnsureOwnScript(this);

    /// <summary>The action this binding drives. Changing it on a binding in use takes effect at the next tick.</summary>
    [Export]
    public EnhancedInputAction Action
    {
        get => _action;
        set
        {
            if (ReferenceEquals(_action, value)) return;
            _action = value;
            Edited();
        }
    }

    private EnhancedInputAction _action;

    /// <summary>
    /// Stable identifier of this binding for tools, provenance and analytics (falls back to
    /// <see cref="RebindId"/>; empty when neither is set). Rebinding uses <see cref="RebindId"/>.
    /// </summary>
    [Export]
    public string Id
    {
        get => string.IsNullOrEmpty(_id) ? RebindId : _id;
        set => _id = value ?? string.Empty;
    }

    private string _id = string.Empty;

    /// <summary>
    /// Gives the binding a stable <see cref="Id"/> of its own when it has none, and returns it: its rebind id when
    /// it has one, else a new unique one (<see cref="NewId"/>). Layouts (<see cref="InputBindingLayout"/>) match
    /// bindings by this id, so it is pinned the first time a layout overrides the binding and never follows a later
    /// change of the rebind id.
    /// </summary>
    [IgnoreMember]
    internal string EnsureId() => EnsureId(null);

    /// <summary>
    /// Like <see cref="EnsureId()"/>, but never taking an id another binding of <paramref name="context"/> already goes by:
    /// two bindings of one context that share a rebind slot (rebound together, like a Jump and a Dash on one key) still
    /// get ids of their own, so a layout can change each alone. Bindings in different contexts may keep one id: a layout
    /// override names its context too, so it changes only the binding of that context.
    /// </summary>
    [IgnoreMember]
    internal string EnsureId(EnhancedInputMappingContext context)
    {
        if (!string.IsNullOrEmpty(_id)) return _id;
        string id = RebindId;
        if (string.IsNullOrEmpty(id) || SharesIdIn(context)) id = NewId();
        _id = id;
        return _id;
    }

    // Whether another binding of the context goes by an id (its own, or its rebind id when it has none).
    [IgnoreMember]
    internal bool SharesIdIn(EnhancedInputMappingContext context)
    {
        string id = Id;
        if (context == null || string.IsNullOrEmpty(id)) return false;
        foreach (var other in context.BindingList.Items)
            if (other != null && !ReferenceEquals(other, this) && other.Id == id) return true;
        return false;
    }

    /// <summary>Whether the binding has an id of its own (not only its rebind id).</summary>
    internal bool HasOwnId => !string.IsNullOrEmpty(_id);

    /// <summary>A new unique binding id ("b_3f9c2a71").</summary>
    [IgnoreMember]
    [ApiTier(ApiTier.Tooling)]
    public static string NewId() => "b_" + System.Guid.NewGuid().ToString("N")[..8];

    /// <summary>
    /// A copy of the binding with lists of its own (the sources, modifiers and triggers in them are shared until
    /// replaced); it keeps the id.
    /// </summary>
    [IgnoreMember]
    internal ActionBinding CopyBinding() => new()
    {
        Action = Action, _id = _id, Source = Source,
        _modifiers = new Array<InputModifier>(_modifiers), _triggers = new Array<InputTrigger>(_triggers),
        Groups = (string[])(Groups ?? System.Array.Empty<string>()).Clone(), Controllers = Controllers,
        PromptGlyph = PromptGlyph, PromptGlyphsByFamily = new Godot.Collections.Dictionary<string, Texture2D>(PromptGlyphsByFamily),
        PromptTint = PromptTint, PromptFlair = PromptFlair, OptionId = OptionId,
        RebindId = RebindId, RebindDisplayName = RebindDisplayName, RebindCategory = RebindCategory,
        RebindFormerIds = (string[])(RebindFormerIds ?? System.Array.Empty<string>()).Clone(),
    };

    /// <summary>What it reads. A null source reads zero. Replacing it on a binding in use takes effect at the next tick.</summary>
    [Export]
    public InputSource Source
    {
        get => _source;
        set
        {
            if (ReferenceEquals(_source, value)) return;
            _source = value;
            Edited();
        }
    }

    private InputSource _source;

    /// <summary>
    /// Applied in order to this binding's value before its triggers. Replacing the list, or editing it in place, on a
    /// binding in use takes effect at the next tick.
    /// </summary>
    [Export]
    public Array<InputModifier> Modifiers
    {
        get
        {
            Share(ref _modifiersShared);
            return _modifiers;
        }
        set
        {
            _modifiers = value ?? new();
            // The caller keeps its reference to the list it gave: an edit through it is one through an alias. A list
            // made here (null given) is held by nobody else.
            if (value != null) Share(ref _modifiersShared);
            else _modifiersShared = false;
            Edited();
        }
    }

    private Array<InputModifier> _modifiers = new();

    /// <summary>
    /// Decide this binding's phase. Empty: triggered while the value is non-zero. Replacing the list, or editing it in
    /// place, on a binding in use takes effect at the next tick.
    /// </summary>
    [Export]
    public Array<InputTrigger> Triggers
    {
        get
        {
            Share(ref _triggersShared);
            return _triggers;
        }
        set
        {
            _triggers = value ?? new();
            if (value != null) Share(ref _triggersShared);
            else _triggersShared = false;
            Edited();
        }
    }

    private Array<InputTrigger> _triggers = new();

    // The lists without handing them out (the runtime's own reads, which never edit them).
    internal Array<InputModifier> ModifierList => _modifiers;
    internal Array<InputTrigger> TriggerList => _triggers;

    /// <summary>
    /// Whether the modifier list (or the trigger list) was handed out through its getter, or handed in through its
    /// setter (the caller keeps its reference). A Godot array can then change through any alias, which raises nothing, so
    /// a player using this binding compares that list with what it compiled once a tick. A list never handed out or in
    /// can change only through the setter, which tells the binding's contexts. Each list is tracked on its own: handing
    /// out one does not make the other one watched.
    /// </summary>
    [IgnoreMember]
    internal bool ModifiersShared => _modifiersShared;

    /// <inheritdoc cref="ModifiersShared"/>
    [IgnoreMember]
    internal bool TriggersShared => _triggersShared;

    // Registered (no [IgnoreMember]): the editor's C# reload restores them with the lists, so a list handed out before
    // a rebuild is still watched after it.
    private bool _modifiersShared, _triggersShared;

    [IgnoreMember]
    private static void Share(ref bool shared)
    {
        if (shared) return;
        shared = true;
        System.Threading.Interlocked.Increment(ref _sharedListsVersion);
    }

    private static int _sharedListsVersion;

    /// <summary>Goes up whenever a binding hands one of its lists out (or takes one in) that it had not shared.</summary>
    internal static int SharedListsVersion => System.Threading.Volatile.Read(ref _sharedListsVersion);

    /// <summary>
    /// Binding groups this binding belongs to ("keyboard_mouse", "gamepad", "touch", "left_handed"…).
    /// When the user has an active <see cref="InputControlScheme"/>, a binding with groups is evaluated only if
    /// the scheme turns one of them on. Empty: always evaluated. Assigning it on a binding in use takes effect at the
    /// next tick (assign a new array: the items of the old one are not watched).
    /// </summary>
    [Export]
    public string[] Groups
    {
        get => _groups;
        set
        {
            _groups = value ?? System.Array.Empty<string>();
            Edited();
        }
    }

    private string[] _groups = System.Array.Empty<string>();

    /// <summary>
    /// The kinds of controller this mapping works on (<see cref="ControllerSets.PlayStation"/>, a DualSense only…):
    /// its joypad input is read only from pads of those types, so an Xbox mapping and a PlayStation mapping can put
    /// different actions on the same button. Its prompts are listed only for those pads, and a capture for it takes
    /// only their input. Keys, mouse, touch and other devices are not affected. None (the default): any controller.
    /// </summary>
    [Export]
    public ControllerFamilies Controllers
    {
        get => _controllers;
        set
        {
            if (_controllers == value) return;
            _controllers = value;
            Edited();
        }
    }

    private ControllerFamilies _controllers = ControllerFamilies.None;

    /// <summary>
    /// The glyph shown for this binding instead of the one its source would get (presentation only: input is
    /// unaffected). Any texture — one of the glyphs that ship in <see cref="InputGlyphs.Folder"/> or your own. Used by
    /// the editor dock and <see cref="InputGlyphs.RenderStrip(ActionBinding, JoypadStyle, int, GlyphTone, Color, bool)"/>
    /// (and, when saved as a file of its own, <see cref="InputGlyphs.GetGlyphPaths(ActionBinding, JoypadStyle, bool)"/>),
    /// and by <see cref="PromptIconSet.GetIcon(ActionPrompt)"/> while the binding is not rebound. Null: automatic.
    /// </summary>
    [Export] public Texture2D PromptGlyph { get; set; }

    /// <summary>
    /// Glyph overrides for one glyph family each (a folder of <see cref="InputGlyphs.Folder"/>: "xbox", "playstation",
    /// "nintendo_switch", "keyboard_mouse"…): when prompts draw this binding's input in that family, its texture shows
    /// instead — so the Xbox glyph can be replaced without touching the PlayStation one. Families not listed fall
    /// back to <see cref="PromptGlyph"/>, then to the automatic glyph. Presentation only, like <see cref="PromptGlyph"/>.
    /// </summary>
    [Export] public Godot.Collections.Dictionary<string, Texture2D> PromptGlyphsByFamily { get; set; } = new();

    /// <summary>
    /// The glyph this binding shows in a glyph <paramref name="family"/>: that family's override, else
    /// <see cref="PromptGlyph"/>, else null (automatic).
    /// </summary>
    [IgnoreMember]
    public Texture2D PromptGlyphFor(string family)
        => !string.IsNullOrEmpty(family) && PromptGlyphsByFamily != null && PromptGlyphsByFamily.TryGetValue(family, out var glyph) && glyph != null
            ? glyph
            : PromptGlyph;

    /// <summary>
    /// A colour this binding's glyphs are tinted with (presentation only), whatever tone the rest use. Transparent
    /// (the default): no tint of its own. See <see cref="InputGlyphs.RenderStrip(ActionBinding, JoypadStyle, int, GlyphTone, Color, bool)"/>.
    /// </summary>
    [Export] public Color PromptTint { get; set; } = NoTint;

    /// <summary>
    /// A flair drawn over this binding's glyph (over the last one when it has several) — an arrow, a progress
    /// circle, a number, a badge (see <see cref="InputGlyphs.GetFlairs"/>) or any texture — by
    /// <see cref="InputGlyphs.RenderStrip(ActionBinding, JoypadStyle, int, GlyphTone, Color, bool)"/> and the editor dock.
    /// Presentation only. Null: none.
    /// </summary>
    [Export] public Texture2D PromptFlair { get; set; }

    /// <summary>The value of <see cref="PromptTint"/> that means "no tint of its own".</summary>
    public static readonly Color NoTint = new(1f, 1f, 1f, 0f);

    /// <summary>Whether the binding has a tint of its own.</summary>
    internal bool HasPromptTint => PromptTint.A > 0f;

    /// <summary>
    /// For an <see cref="ActionValueKind.Enum"/> action: the id of the option this binding selects while it
    /// fires (see <see cref="EnhancedInputAction.Options"/>). Options are referenced by id, so reordering them
    /// never changes what a binding selects. Ignored with <see cref="EnumSelection.Direct"/>, where the
    /// binding's value is the index.
    /// </summary>
    [Export] public string OptionId { get; set; } = string.Empty;

    /// <summary>Makes the binding select an enum option and returns it (for code-built contexts).</summary>
    [IgnoreMember]
    public ActionBinding Selects(string optionId)
    {
        OptionId = optionId ?? string.Empty;
        Edited();
        return this;
    }

    /// <inheritdoc/>
    public override void _ValidateProperty(Dictionary property)
    {
        if (property["name"].AsString() != nameof(OptionId)) return;
        if (Action == null || Action.ValueKind != ActionValueKind.Enum || Action.Selection == EnumSelection.Direct)
        {
            property["usage"] = (int)PropertyUsageFlags.NoEditor;
            return;
        }
        // A dropdown of the action's option ids (any typed id is still accepted).
        var ids = new System.Collections.Generic.List<string>();
        foreach (var option in Action.Options)
            if (option != null && !string.IsNullOrEmpty(option.Id)) ids.Add(option.Id);
        property["hint"] = (int)PropertyHint.EnumSuggestion;
        property["hint_string"] = string.Join(",", ids);
    }

    /// <summary>Puts the binding in groups and returns it (for code-built contexts).</summary>
    [IgnoreMember]
    public ActionBinding InGroups(params string[] groups)
    {
        Groups = groups ?? System.Array.Empty<string>();
        Edited();
        return this;
    }

    /// <summary>
    /// Makes the binding rebindable: a user's profile can replace its source under this id. Bindings
    /// in different contexts that share an id are rebound together. Empty: the binding is fixed.
    /// </summary>
    [ExportGroup("Rebinding")]
    [Export] public string RebindId { get; set; } = string.Empty;

    /// <summary>Name shown in rebinding menus. Falls back to the action's display name.</summary>
    [Export] public string RebindDisplayName { get; set; } = string.Empty;

    /// <summary>Group for rebinding menus, e.g. "Keyboard", "Gamepad", "Combat".</summary>
    [Export] public string RebindCategory { get; set; } = string.Empty;

    /// <summary>Ids this binding had before; saved profiles that use them still apply.</summary>
    [Export] public string[] RebindFormerIds { get; set; } = System.Array.Empty<string>();

    /// <summary>Whether this binding can be rebound.</summary>
    public bool IsRebindable => !string.IsNullOrEmpty(RebindId);

    /// <summary>Makes the binding rebindable and returns it (for code-built contexts).</summary>
    [IgnoreMember]
    public ActionBinding Rebindable(string id, string displayName = null, string category = null)
    {
        RebindId = id ?? string.Empty;
        RebindDisplayName = displayName ?? string.Empty;
        RebindCategory = category ?? string.Empty;
        Edited();
        return this;
    }

    /// <summary>
    /// Creates a binding in code. Extra arguments may be modifiers and triggers, in order; anything else (a condition:
    /// use <see cref="When"/> or <see cref="Unless"/>) throws <see cref="System.ArgumentException"/> naming it.
    /// </summary>
    [IgnoreMember]
    public static ActionBinding Create(EnhancedInputAction action, InputSource source, params Resource[] modifiersAndTriggers)
    {
        var binding = new ActionBinding { Action = action, Source = source };
        binding.AddExtras(modifiersAndTriggers, nameof(modifiersAndTriggers));
        return binding;
    }

    /// <inheritdoc/>
    public override string ToString() => $"{Action} <- {Source?.Describe() ?? "None"}";
}
