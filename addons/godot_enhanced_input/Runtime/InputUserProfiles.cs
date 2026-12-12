using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's profile (api-proposal.md §2.3, module "Rebinding &amp; profiles"): its rebinds and settings, saved and loaded
/// as JSON under its profile id (fixed when the user is created, <see cref="InputUserOptions.ProfileId"/>), named
/// profiles and presets. A handle under the lifecycle contract of the user's feature objects: on a closed user, reads
/// answer empty and changes throw <see cref="ObjectDisposedException"/>.
/// </summary>
[GlobalClass]
public sealed partial class InputUserProfiles : RefCounted, IUserFeature
{
    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserProfiles() => _a = new FeatureAccess(this, null, nameof(InputUserProfiles));

    internal InputUserProfiles(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserProfiles));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => Array.Empty<StringName>();

    /// <summary>The user (its tombstone once closed).</summary>
    public InputUser User => _a.User;

    /// <summary>
    /// The user's current profile: rebinds, settings and the layout chosen. Setting one applies it at once. C# only:
    /// <see cref="InputProfile"/> is a plain C# object; GDScript saves, loads and applies profiles by path or name.
    /// </summary>
    public InputProfile Current
    {
        get => _a.Reading?.Profile;
        set => _a.Changing().Profile = value;
    }

    /// <summary>The profile id the user's files are named after (fixed when the user is created).</summary>
    public string Id => _a.Reading?.ProfileId ?? string.Empty;

    /// <summary>
    /// Whether <see cref="Id"/> was given (<see cref="InputUserOptions.ProfileId"/>, <see cref="InputUserNode.ProfileId"/>)
    /// and so names the same profile in every run. False for an id made from the user's slot: saving under it warns once.
    /// </summary>
    public bool IsIdPersistent => _a.Reading is { } runtime && !runtime.ProfileIdGenerated;

    /// <summary>How the last <see cref="Load"/> or <see cref="LoadNamed"/> went (<see cref="ProfileLoadStatus.None"/> before any).</summary>
    public ProfileLoadStatus LastLoadStatus => _a.Reading?.LastProfileLoadStatus ?? ProfileLoadStatus.None;

    /// <summary>What the last load warned about: entries it skipped, or why it loaded nothing.</summary>
    public IReadOnlyList<string> LastLoadWarnings => _a.Reading?.LastProfileLoadWarnings ?? System.Array.Empty<string>();

    /// <summary>Where <see cref="Save"/> and <see cref="Load"/> write and read by default.</summary>
    public string DefaultPath => _a.Reading?.DefaultProfilePath ?? string.Empty;

    /// <summary>The folder of the user's named profiles.</summary>
    public string Folder => _a.Reading?.ProfileFolder ?? string.Empty;

    /// <summary>Saves the profile as JSON (null: <see cref="DefaultPath"/>); a write never leaves a half-written file.</summary>
    [UserChange]
    public Error Save(string path = null) => _a.Changing().SaveProfile(path);

    /// <summary>
    /// Loads a profile (null: <see cref="DefaultPath"/>) and says how it went: <see cref="ProfileLoadStatus.Loaded"/>, or
    /// why the current profile was kept (<see cref="ProfileLoadStatus.Missing"/> on a first run, for one;
    /// <see cref="ProfileLoadStatus.InvalidName"/> for a blank path, as <see cref="Save"/> answers
    /// <see cref="Error.InvalidParameter"/> for one).
    /// </summary>
    [UserChange]
    public ProfileLoadStatus Load(string path = null) => _a.Changing().LoadProfile(path);

    /// <summary>The names of the user's saved named profiles.</summary>
    [UserRead]
    public IReadOnlyList<string> List() => _a.Reading?.ListProfiles() ?? new List<string>();

    /// <summary>
    /// Saves the profile under a name in <see cref="Folder"/>; the profile takes the name only when saved.
    /// <see cref="Error.InvalidParameter"/> for a blank name or one with a folder separator or colon.
    /// </summary>
    [UserChange]
    public Error SaveAs(string name) => _a.Changing().SaveProfileAs(name);

    /// <summary>
    /// Loads a named profile and says how it went (<see cref="ProfileLoadStatus.InvalidName"/> for a name no profile can
    /// have); anything but Loaded keeps the current profile.
    /// </summary>
    [UserChange]
    public ProfileLoadStatus LoadNamed(string name) => _a.Changing().LoadProfileNamed(name);

    /// <summary>
    /// Deletes a named profile file: <see cref="Error.Ok"/>, <see cref="Error.FileNotFound"/> when there is none,
    /// <see cref="Error.InvalidParameter"/> for a name no profile can have, or the file system's error.
    /// </summary>
    [UserChange]
    public Error Delete(string name) => _a.Changing().DeleteProfile(name);

    /// <summary>
    /// Merges a preset file into the profile (or replaces it) and says how reading it went; anything but Loaded changes
    /// nothing. A blank path (empty or only white space) is <see cref="ProfileLoadStatus.InvalidName"/> (as for <see cref="ApplyPreset"/>).
    /// </summary>
    [UserChange]
    public ProfileLoadStatus ImportPreset(string path, bool replace = false) => _a.Changing().ImportPreset(path, replace);

    /// <summary>The presets the configuration offers.</summary>
    [UserRead]
    public IReadOnlyList<string> GetPresets() => _a.Reading?.GetPresets() ?? new List<string>();

    /// <summary>
    /// Applies a preset by name or path, as one change; <see cref="ProfileLoadStatus.Missing"/> when there is none, and
    /// <see cref="ProfileLoadStatus.InvalidName"/> for a blank name (empty or only white space, as for a named profile).
    /// </summary>
    [UserChange]
    public ProfileLoadStatus ApplyPreset(string nameOrPath, bool replace = false) => _a.Changing().ApplyPreset(nameOrPath, replace);

    /// <summary>Writes the profile to a file elsewhere (a share, a backup); <see cref="Error.InvalidParameter"/> for a blank path.</summary>
    [UserChange]
    public Error Export(string path) => _a.Changing().ExportProfile(path);

    // ------------------------------------------------------------------
    //  GDScript: a path of "" means the default
    // ------------------------------------------------------------------

    private static string PathOrDefault(string path) => string.IsNullOrEmpty(path) ? null : path;

    /// <summary>GDScript: the user.</summary>
    [UserRead]
    public InputUser get_user() => User;

    /// <summary>GDScript: the profile id.</summary>
    [UserRead]
    public string get_id() => Id;

    /// <summary>GDScript: whether the profile id was given and so lasts from run to run (<see cref="IsIdPersistent"/>).</summary>
    [UserRead]
    public bool is_id_persistent() => IsIdPersistent;

    /// <summary>GDScript: how the last load went (<see cref="LastLoadStatus"/>: 0 none, 1 loaded, 2 missing, 3 unreadable, 4 not a profile, 5 unsupported format, 6 invalid name).</summary>
    [UserRead]
    public int get_last_load_status() => (int)LastLoadStatus;

    /// <summary>GDScript: what the last load warned about (<see cref="LastLoadWarnings"/>).</summary>
    [UserRead]
    public string[] get_last_load_warnings() => new List<string>(LastLoadWarnings).ToArray();

    /// <summary>GDScript: the default path.</summary>
    [UserRead]
    public string get_default_path() => DefaultPath;

    /// <summary>GDScript: the folder of named profiles.</summary>
    [UserRead]
    public string get_folder() => Folder;

    /// <summary>GDScript: saves the profile ("" for the default path); the error code (0 when saved). ERR_UNAVAILABLE on a closed user.</summary>
    [UserChange]
    public int save(string path) => (int)_a.Answer("save", () => Save(PathOrDefault(path)), Error.Unavailable);

    /// <summary>GDScript: loads a profile ("" for the default path); a <see cref="ProfileLoadStatus"/> (1 loaded). 0 on a closed user.</summary>
    [UserChange]
    public int load(string path) => (int)_a.Answer("load", () => Load(PathOrDefault(path)), ProfileLoadStatus.None);

    /// <summary>GDScript: the names of the saved named profiles.</summary>
    [UserRead]
    public string[] list() => new List<string>(List()).ToArray();

    /// <summary>GDScript: saves under a name; the error code.</summary>
    [UserChange]
    public int save_as(string name) => (int)_a.Answer("save_as", () => SaveAs(name), Error.Unavailable);

    /// <summary>GDScript: loads a named profile; a <see cref="ProfileLoadStatus"/> (1 loaded). 0 on a closed user.</summary>
    [UserChange]
    public int load_named(string name) => (int)_a.Answer("load_named", () => LoadNamed(name), ProfileLoadStatus.None);

    /// <summary>GDScript: deletes a named profile; the error code (0 when deleted). ERR_UNAVAILABLE on a closed user.</summary>
    [UserChange]
    public int delete(string name) => (int)_a.Answer("delete", () => Delete(name), Error.Unavailable);

    /// <summary>GDScript: merges (or with <paramref name="replace"/>, replaces) from a preset file; a <see cref="ProfileLoadStatus"/>.</summary>
    [UserChange]
    public int import_preset(string path, bool replace) => NamedLoad("import_preset", path, "preset path", () => ImportPreset(path, replace));

    /// <summary>GDScript: the presets offered.</summary>
    [UserRead]
    public string[] get_presets() => new List<string>(GetPresets()).ToArray();

    /// <summary>GDScript: applies a preset by name or path; a <see cref="ProfileLoadStatus"/>.</summary>
    [UserChange]
    public int apply_preset(string name_or_path, bool replace)
        => NamedLoad("apply_preset", name_or_path, "preset name or path", () => ApplyPreset(name_or_path, replace));

    // A load from a name or path the script must give: None on a closed user, InvalidName (with an error) for a blank
    // one ("" or only white space), as in C#.
    private int NamedLoad(string method, string name, string what, Func<ProfileLoadStatus> load)
        => !_a.Open(method) ? (int)ProfileLoadStatus.None
        : !_a.NotBlank(method, name, what) ? (int)ProfileLoadStatus.InvalidName
        : (int)_a.Answer(method, load, ProfileLoadStatus.None);

    /// <summary>GDScript: writes the profile elsewhere; the error code (ERR_INVALID_PARAMETER, with an error, for "" or only white space).</summary>
    [UserChange]
    public int export(string path)
        => !_a.Open("export") ? (int)Error.Unavailable
           : _a.NotBlank("export", path, "path") ? (int)_a.Answer("export", () => Export(path), Error.Unavailable) : (int)Error.InvalidParameter;
}
