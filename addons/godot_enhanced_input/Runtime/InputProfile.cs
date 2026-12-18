using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// One user's rebinding choices: for each rebind id, the source that replaces the binding's own.
/// A null source means "cleared" (the binding reads nothing). Ids that no current binding uses are
/// kept, so a profile survives contexts that are not loaded yet. It also keeps the user's settings and
/// the binding layout they chose (<see cref="Layout"/>).
/// </summary>
public sealed class InputProfile
{
    /// <summary>The JSON format this version writes and the newest it reads.</summary>
    public const int FormatVersion = 1;

    private readonly Dictionary<string, InputSource> _overrides = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _settings = new(StringComparer.Ordinal);

    /// <summary>Free-form profile name.</summary>
    public string Name { get; set; } = "default";

    /// <summary>Raised whenever an override is added, changed or removed.</summary>
    /// <remarks>
    /// The users the profile is given to have heard of the change before it is raised (they use it from their next
    /// tick). A handler that throws reaches the call that changed the profile, and the handlers after it are not called.
    /// </remarks>
    public event Action Changed
    {
        add => _changed += value;
        remove => _changed -= value;
    }

    private Action _changed;

    // The plugin's own listeners, raised just before Changed, so a game's Changed handler that throws cannot keep them
    // from hearing of the change: an open rebinding session first (ObserveFirst), which records the change, so every
    // later handler (the runtimes' BindingsChanged among them) already sees it as an undo step; then every runtime the
    // profile is given to, which rebuilds its bindings from it (owner decision D1 of the Step 7 closure, #146).
    internal event Action ChangedFirst;

    // Adds a listener ahead of the others on ChangedFirst (removed with -=, as any).
    internal void ObserveFirst(Action listener) => ChangedFirst = listener + ChangedFirst;

    // Tests: how many of the plugin's listeners the profile has.
    internal int PluginListeners => ChangedFirst?.GetInvocationList().Length ?? 0;

    private void InvokeChanged()
    {
        ChangedFirst?.Invoke();
        _changed?.Invoke();
    }

    /// <summary>
    /// The binding layout the user chose, by id ("" : the base bindings), or null when the profile does not say
    /// (the user keeps the layout it has). <see cref="InputUserLayouts.Set(string)"/> records it here, and a user
    /// given this profile switches to it once its configuration has that layout.
    /// </summary>
    public string Layout
    {
        get => _layout;
        set
        {
            if (_layout == value) return;
            _layout = value;
            RaiseChanged();
        }
    }

    private string _layout;

    /// <summary>The rebind ids that have an override.</summary>
    public IEnumerable<string> OverriddenIds => _overrides.Keys;

    /// <summary>Number of overrides.</summary>
    public int Count => _overrides.Count;

    /// <summary>Whether an id has an override.</summary>
    public bool HasOverride(string id) => id != null && _overrides.ContainsKey(id);

    /// <summary>
    /// The override for an id, as a copy: change it and pass it to <see cref="SetOverride"/> to store it (the profile
    /// then raises <see cref="Changed"/>). <paramref name="source"/> is null when the slot was cleared.
    /// </summary>
    public bool TryGetOverride(string id, out InputSource source)
    {
        if (!TryPeekOverride(id, out source)) return false;
        if (source != null) source = (InputSource)source.Duplicate(true);
        return true;
    }

    // The stored source itself, for the runtime's own reads: never handed to game code, which could change it behind
    // the profile's back (no Changed, no rebuild).
    internal bool TryPeekOverride(string id, out InputSource source)
    {
        if (id == null) { source = null; return false; }
        return _overrides.TryGetValue(id, out source);
    }

    /// <summary>Replaces the source for an id (a deep copy is stored: a composite's parts are not shared). Null clears the slot.</summary>
    public void SetOverride(string id, InputSource source)
    {
        if (string.IsNullOrEmpty(id)) throw new ArgumentException("A rebind id is required.", nameof(id));
        // A source the profile could not save whole is refused now, not cut when the profile is written.
        if (source != null && InputSource.WhyUnsaveable(source) is { } why)
            throw new ArgumentException($"{InputSourcePath.Format(source)} cannot be a rebind: {why}.", nameof(source));
        _overrides[id] = source == null || source.Kind == SourceKind.None ? null : (InputSource)source.Duplicate(true);
        RaiseChanged();
    }

    /// <summary>Removes an id's override, so the binding's own source applies again.</summary>
    public bool RemoveOverride(string id)
    {
        if (id == null || !_overrides.Remove(id)) return false;
        RaiseChanged();
        return true;
    }

    /// <summary>Removes every override.</summary>
    public void Clear()
    {
        if (_overrides.Count == 0) return;
        _overrides.Clear();
        RaiseChanged();
    }

    // ------------------------------------------------------------------
    //  Settings (sensitivity, inversion, accessibility…)
    // ------------------------------------------------------------------

    /// <summary>The names of the settings this profile stores.</summary>
    public IEnumerable<string> SettingNames => _settings.Keys;

    /// <summary>A numeric setting, or <paramref name="fallback"/> when it is not set.</summary>
    public double GetSetting(string name, double fallback = 0)
        => name != null && _settings.TryGetValue(name, out var v) ? v : fallback;

    /// <summary>A yes/no setting (stored as 1 or 0).</summary>
    public bool GetFlag(string name, bool fallback = false)
        => name != null && _settings.TryGetValue(name, out var v) ? v != 0 : fallback;

    /// <summary>Whether a setting is stored.</summary>
    public bool HasSetting(string name) => name != null && _settings.ContainsKey(name);

    /// <summary>Stores a numeric setting; it must be finite (<see cref="ArgumentOutOfRangeException"/> otherwise).</summary>
    public void SetSetting(string name, double value)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("A setting name is required.", nameof(name));
        // JSON has no NaN or infinity: such a value could never be saved.
        if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value), value, "A setting must be a finite number.");
        _settings[name] = value;
        RaiseChanged();
    }

    /// <summary>Stores a yes/no setting.</summary>
    public void SetFlag(string name, bool value) => SetSetting(name, value ? 1 : 0);

    /// <summary>Removes a setting, so its default applies again.</summary>
    public bool RemoveSetting(string name)
    {
        if (name == null || !_settings.Remove(name)) return false;
        RaiseChanged();
        return true;
    }

    /// <summary>Copies another profile's overrides, settings and layout (when it has one) over this one's (a preset), as one change.</summary>
    public void Apply(InputProfile preset, bool replace = false)
    {
        if (preset == null) return;
        if (replace) { _overrides.Clear(); _settings.Clear(); }
        if (preset._layout != null) _layout = preset._layout;
        foreach (var pair in preset._overrides) _overrides[pair.Key] = pair.Value == null ? null : (InputSource)pair.Value.Duplicate(true);
        foreach (var pair in preset._settings) _settings[pair.Key] = pair.Value;
        RaiseChanged();
    }

    /// <summary>
    /// Runs several changes as one: <see cref="Changed"/> is raised once at the end (if anything changed),
    /// so listeners never see a half-applied swap.
    /// </summary>
    public void Batch(Action changes)
    {
        _batchDepth++;
        try { changes?.Invoke(); }
        finally
        {
            _batchDepth--;
            if (_batchDepth == 0 && _batchDirty) { _batchDirty = false; InvokeChanged(); }
        }
    }

    private int _batchDepth;

    private void RaiseChanged()
    {
        if (_batchDepth > 0) _batchDirty = true;
        else InvokeChanged();
    }
    private bool _batchDirty;

    /// <summary>Raises <see cref="Changed"/> (once, at the end of a batch) after quiet changes such as <see cref="Migrate"/>.</summary>
    internal void NotifyChanged() => RaiseChanged();

    /// <summary>Moves an override saved under an old id to a new id (unless the new id has one), quietly: see <see cref="NotifyChanged"/>.</summary>
    internal bool Migrate(string formerId, string id)
    {
        if (formerId == null || id == null || _overrides.ContainsKey(id) || !_overrides.TryGetValue(formerId, out var source)) return false;
        _overrides.Remove(formerId);
        _overrides[id] = source;
        return true;
    }

    // ------------------------------------------------------------------
    //  JSON
    // ------------------------------------------------------------------

    /// <summary>The profile as JSON text.</summary>
    public string ToJson()
    {
        var overrides = new JsonArray();
        var ids = new List<string>(_overrides.Keys);
        ids.Sort(StringComparer.Ordinal);
        foreach (var id in ids)
            overrides.Add(new JsonObject { ["id"] = id, ["source"] = InputSourceJson.ToJson(_overrides[id]) });

        var settings = new JsonObject();
        var names = new List<string>(_settings.Keys);
        names.Sort(StringComparer.Ordinal);
        foreach (var name in names) settings[name] = _settings[name];

        var root = new JsonObject
        {
            ["format"] = FormatVersion,
            ["name"] = Name,
            ["overrides"] = overrides,
            ["settings"] = settings,
        };
        if (_layout != null) root["layout"] = _layout;
        return root.ToJsonString(JsonIO.Indented);
    }

    /// <summary>
    /// Reads a profile from JSON text. Returns null when the text is not a profile or was written by a
    /// newer format. Malformed entries are skipped and reported through <paramref name="warnings"/>.
    /// </summary>
    public static InputProfile FromJson(string text, List<string> warnings = null) => FromJson(text, warnings, out _);

    // FromJson, saying why there is no profile.
    internal static InputProfile FromJson(string text, List<string> warnings, out ProfileLoadStatus status)
    {
        status = ProfileLoadStatus.NotAProfile;
        // The envelope (JSON object, no repeated key, a format number this version reads) is checked as every saved
        // format's is; the entries below are this format's own.
        var opened = SavedJsonFormats.Profile.Open(text, out var obj, out _, out var problem);
        if (opened != SavedJsonStatus.Ok)
        {
            warnings?.Add(problem);
            if (opened is SavedJsonStatus.Newer or SavedJsonStatus.Older) status = ProfileLoadStatus.UnsupportedFormat;
            else if (opened == SavedJsonStatus.TooLarge) status = ProfileLoadStatus.Unreadable;
            return null;
        }
        status = ProfileLoadStatus.Loaded;

        var profile = new InputProfile();
        if (obj["name"] is JsonValue nameValue && nameValue.TryGetValue<string>(out var name)) profile.Name = name;
        if (obj["layout"] is JsonValue layoutValue && layoutValue.TryGetValue<string>(out var layout)) profile._layout = layout;

        if (obj["overrides"] is JsonArray entries)
        {
            foreach (var entry in entries)
            {
                if (entry is JsonObject repeatedEntry && !SavedJsonFormat.HasUniqueKeys(repeatedEntry))
                {
                    warnings?.Add("skipped an entry that repeats a key");
                    continue;
                }
                if (entry is not JsonObject item || item["id"] is not JsonValue idValue || !idValue.TryGetValue<string>(out var id) || string.IsNullOrEmpty(id))
                {
                    warnings?.Add("skipped an entry without an id");
                    continue;
                }
                var source = InputSourceJson.FromJson(item["source"], out var error);
                if (source == null)
                {
                    warnings?.Add($"skipped '{id}': {error}");
                    continue;
                }
                // An id given twice keeps its last readable entry, as it always did; now that is said.
                if (profile._overrides.ContainsKey(id)) warnings?.Add($"'{id}' is repeated; its last entry is used");
                profile._overrides[id] = source.Kind == SourceKind.None ? null : source;
            }
        }

        if (obj["settings"] is JsonObject repeatedSettings && !SavedJsonFormat.HasUniqueKeys(repeatedSettings))
            warnings?.Add("skipped the settings: a setting is repeated");
        else if (obj["settings"] is JsonObject stored)
        {
            foreach (var pair in stored)
            {
                // A number too large for a double reads as infinity, which JSON cannot hold: the profile could not be saved.
                if (pair.Value is JsonValue value && value.TryGetValue<double>(out var number))
                {
                    if (double.IsFinite(number)) profile._settings[pair.Key] = number;
                    else warnings?.Add($"skipped setting '{pair.Key}': out of range");
                }
                else if (pair.Value is JsonValue flag && flag.TryGetValue<bool>(out var yes)) profile._settings[pair.Key] = yes ? 1 : 0;
                else warnings?.Add($"skipped setting '{pair.Key}': not a number");
            }
        }
        return profile;
    }

    /// <summary>Writes the profile to a file (folders are created). <c>user://</c> paths work. A blank path (empty or only white space) or one without a file name is <see cref="Error.InvalidParameter"/>.</summary>
    public Error Save(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(path.GetFile())) return Error.InvalidParameter;
        // Written to a new temporary file, checked, then moved over the old one (TextFiles.Write): a failed save leaves
        // the old profile as it was.
        // A file there that this version cannot read (a newer format, a damaged file) is kept first (SavedFileBackups).
        return SavedFileBackups.Save(SavedJsonFormats.Profile, path, ToJson());
    }

    /// <summary>Reads a profile file, or returns null if it is missing or unreadable, or the path is blank (warnings are pushed to Godot's log).</summary>
    public static InputProfile Load(string path) => Load(path, null, out _);

    // Load, saying how it went and keeping what it warned about.
    internal static InputProfile Load(string path, List<string> warnings, out ProfileLoadStatus status)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            status = ProfileLoadStatus.InvalidName;   // no file can have it, as Save refuses it: nothing to look for
            return null;
        }
        var read = TextFiles.Read(path, SavedJsonFormats.Profile.MaxBytes, out var text);
        if (read == Error.FileNotFound)
        {
            status = ProfileLoadStatus.Missing;
            return null;
        }
        if (read != Error.Ok)
        {
            status = ProfileLoadStatus.Unreadable;
            string why = read == Error.ParameterRangeError
                ? $"larger than the {SavedJsonFormats.Profile.MaxSize} a profile may be; not read"
                : $"could not open the file ({read})";
            warnings?.Add(why);
            GD.PushWarning($"[GodotEnhancedInput] {path}: {why}");
            return null;
        }

        warnings ??= new List<string>();
        int before = warnings.Count;
        var profile = FromJson(text, warnings, out status);
        for (int i = before; i < warnings.Count; i++) GD.PushWarning($"[GodotEnhancedInput] {path}: {warnings[i]}");
        return profile;
    }
}
