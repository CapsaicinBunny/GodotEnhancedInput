using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>
/// A set of bindings that are switched on and off together ("on foot", "driving", "menu"). Add it to
/// a user with a priority; higher priorities are evaluated first and may consume or block the
/// sources of lower ones. Contexts are compared by resource identity.
/// </summary>
[Tool]
[GlobalClass]
[Icon("res://addons/godot_enhanced_input/Icons/EnhancedInputMappingContext.svg")]
public partial class EnhancedInputMappingContext : EnhancedInputResource
{
    [IgnoreMember]
    private string _name = string.Empty;

    /// <summary>Name for logs and debug views. Falls back to the resource file name.</summary>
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

    [IgnoreMember]
    private string _id = string.Empty;

    /// <summary>Ids this context had before.</summary>
    [Export] public string[] FormerIds { get; set; } = System.Array.Empty<string>();

    /// <summary>The priority it gets when activated without one (<see cref="InputUser.PushContext(EnhancedInputMappingContext, int?, ContextOptions?)"/>, startup contexts).</summary>
    [Export] public int DefaultPriority { get; set; }

    /// <summary>Whether a text is this context's id, name or a former id.</summary>
    public bool Matches(string idOrName) => MatchesIdentity(idOrName, Id, Name, FormerIds);

    internal MappingBindingList BindingList = new();

    /// <summary>
    /// The bindings in this context. Users compile active contexts once and reuse the result until something changes:
    /// adding or removing bindings, and any edit to a binding, its source, its modifier and trigger lists (replaced or
    /// edited in place) or a built-in stage on them, take effect at the next tick. After editing a condition, a macro's
    /// steps or a trigger group's list in place, call <see cref="NotifyBindingsChanged"/>.
    /// </summary>
    [Export]
    public Array<ActionBinding> Bindings
    {
        get
        {
            BindingList.Shared = true;
            return BindingList.Items;
        }
        set
        {
            BindingList.Items = value ?? new();
            BindingList.Shared = value != null;
            foreach (var binding in BindingList.Items)
                binding?.BelongsTo(this);
            Version++;
        }
    }

    /// <summary>Goes up whenever the bindings are known to have changed.</summary>
    [IgnoreMember]
    internal int Version { get; private set; }

    /// <summary>
    /// The modifier and trigger lists its bindings handed out, in one Godot array (holding the lists, not copies; as a Variant), so a
    /// user can see an edit through any alias with one hash. Null when there are none. Rebuilt only when the bindings
    /// change (<paramref name="itemsHash"/>: the list's hash when it was handed out) or a binding hands its lists out,
    /// so switching contexts on and off reuses it.
    /// </summary>
    internal Variant? SharedListsOf(int itemsHash)
    {
        int shared = ActionBinding.SharedListsVersion;
        if (_sharedListsVersion == Version && _sharedListsHash == itemsHash && _sharedListsShared == shared) return _sharedLists;
        _sharedListsVersion = Version;
        _sharedListsHash = itemsHash;
        _sharedListsShared = shared;
        _sharedLists = null;
        Array lists = null;
        foreach (var binding in BindingList.Items)
        {
            if (binding == null || !binding.ListsShared) continue;
            lists ??= new Array();
            lists.Add(binding.ModifierList);
            lists.Add(binding.TriggerList);
        }
        if (lists != null) _sharedLists = lists;   // held as a Variant: hashing it each tick allocates nothing
        return _sharedLists;
    }

    private Variant? _sharedLists;

    /// <summary>The binding list as a Variant, kept while the list is the same, so users hash it each tick without allocating.</summary>
    [IgnoreMember]
    internal Variant ItemsVariant
    {
        get
        {
            if (!ReferenceEquals(_itemsOf, BindingList.Items)) { _itemsOf = BindingList.Items; _itemsVariant = BindingList.Items; }
            return _itemsVariant;
        }
    }

    [IgnoreMember]
    private Array<ActionBinding> _itemsOf;
    [IgnoreMember]
    private Variant _itemsVariant;
    [IgnoreMember]
    private int _sharedListsVersion = -1, _sharedListsHash, _sharedListsShared = -1;

    /// <summary>Tells users using this context that its bindings changed in place.</summary>
    public void NotifyBindingsChanged() => Version++;

    /// <summary>
    /// When on, every lower-priority context reads zero from all sources while this one is active —
    /// for modal screens such as a pause menu.
    /// </summary>
    [Export] public bool BlockLowerPriority { get; set; }

    /// <summary>Free-form notes for designers.</summary>
    [Export(PropertyHint.MultilineText)] public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Problems in this context marked as intentional (their <see cref="BindingIssue.Key"/>): the validator still
    /// finds them but reports them as intentional, and the editor keeps them out of the way. Set from the
    /// editor's Problems tab.
    /// </summary>
    [ExportGroup("Validation")]
    [Export] public string[] IntentionalIssues { get; set; } = System.Array.Empty<string>();

    /// <summary>Creates an empty context in code.</summary>
    public static EnhancedInputMappingContext Create(string name) => new() { Name = name };

    /// <summary>Adds a binding built from the arguments and returns it.</summary>
    public ActionBinding Add(EnhancedInputAction action, InputSource source, params Resource[] modifiersAndTriggers)
    {
        var binding = ActionBinding.Create(action, source, modifiersAndTriggers);
        Adopt(binding);
        Version++;
        return binding;
    }

    // Adds a binding that tells this context when its shortcuts change it.
    [IgnoreMember]
    private void Adopt(ActionBinding binding)
    {
        binding.BelongsTo(this);
        BindingList.Items.Add(binding);
    }

    /// <inheritdoc/>
    public override string ToString() => string.IsNullOrEmpty(Name) ? $"EnhancedInputMappingContext#{GetInstanceId()}" : Name;
}

// Godot arrays can change through aliases. Contexts using only the tracked editing methods
// can check the managed version without polling the native array's count on every input step.
internal struct MappingBindingList()
{
    public Array<ActionBinding> Items = new();
    public bool Shared;
}

/// <summary>Options for adding a context to a user.</summary>
public struct ContextOptions
{
    /// <summary>
    /// Sources that are actuated at the moment the context is added read as zero in it until they have
    /// been released once — so the key that opened a menu does not also act inside it.
    /// </summary>
    public bool IgnoreHeldSourcesUntilReleased { get; set; }
}
