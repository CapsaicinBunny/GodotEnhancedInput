namespace GodotEnhancedInput;

/// <summary>
/// Why a read gave the value it gave (see <c>TryRead(action, out value, out status)</c> on <see cref="InputUser"/> and
/// <see cref="InputFrame"/>): the plain <c>TryRead</c> answers false for every case but <see cref="Value"/>.
/// </summary>
public enum ReadStatus
{
    /// <summary>A usable value (for a numeric action, the neutral value counts: an idle stick reads zero).</summary>
    Value = 0,

    /// <summary>No state to read: the user is closed, or has no state for the action (not in its contexts yet). The value is neutral.</summary>
    NoState = 1,

    /// <summary>A structured, option or custom value that is not there (no pose tracked, no contact, no option, no payload). The value is the absent one.</summary>
    Absent = 2,

    /// <summary>A structured value that is there but not usable (a pose whose tracking is unavailable). The value is the absent one.</summary>
    Invalid = 3,

    /// <summary>The action's kind does not read as the requested type (a button read as a Vector2). The value is default.</summary>
    Incompatible = 4,

    /// <summary>The requested type is not one actions are read as. The value is default.</summary>
    NotSupported = 5,
}
