using System;

namespace GodotEnhancedInput;

/// <summary>
/// What every change on a user shares, through <see cref="InputUser"/> or one of its feature objects: C# rejects it
/// once the user is not open, and GDScript reports the caller's mistakes as errors where C# throws them.
/// </summary>
internal static class UserChanges
{
    /// <summary>The exception a change throws once the user is closing or closed, named after the object it went through.</summary>
    public static ObjectDisposedException NotOpen(string objectName, UserState state)
        => new(objectName, $"{state?.Id ?? default} is {(state?.Lifecycle == UserLifecycle.Closing ? "closing" : "closed")}: it takes no more changes.");

    /// <summary>Whether a change's exception is the caller's mistake, which the GDScript forms report as an error.</summary>
    public static bool IsCallerError(Exception e) => e is ArgumentException or InvalidOperationException;
}
