namespace GodotEnhancedInput;

/// <summary>How the last profile load went (<see cref="InputUserProfiles.LastLoadStatus"/>).</summary>
public enum ProfileLoadStatus
{
    /// <summary>Nothing was loaded yet.</summary>
    None = 0,
    /// <summary>Loaded and in use. Entries it could not read were skipped (<see cref="InputUserProfiles.LastLoadWarnings"/>).</summary>
    Loaded = 1,
    /// <summary>No file at the path (a first run, say): the current profile was kept.</summary>
    Missing = 2,
    /// <summary>The file could not be opened, or is larger than a profile may be (4 MiB): the current profile was kept.</summary>
    Unreadable = 3,
    /// <summary>The file is not a profile (not JSON, or no format number): the current profile was kept.</summary>
    NotAProfile = 4,
    /// <summary>The profile was written in a format this version does not read (a newer one): the current profile was kept.</summary>
    UnsupportedFormat = 5,
    /// <summary>
    /// A named load was given a name no profile can have (blank, or with a folder separator or colon), or a load, preset
    /// import or apply a blank name or path (empty or only white space; a null path loads the default one): nothing was
    /// read, and the current profile was kept.
    /// </summary>
    InvalidName = 6,
}
