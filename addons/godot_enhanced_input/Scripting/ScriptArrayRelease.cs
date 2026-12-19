using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The release of the arrays of users the private script adapters hand to Godot (#169): <c>get_users</c>,
/// <c>get_device_users</c>, <c>get_reconnect_candidates</c> and <c>InputJoinAdapter.get_users</c>, generated from
/// members marked <c>[ScriptReleasedArray]</c>.
/// <para>
/// Godot's script glue copies a returned array into the script's own reference and leaves the C# wrapper to the .NET
/// finalizer. The finalizer's release can be a user's last but one reference, and its swap of the user's GC handle, on
/// the finalizer thread, races the engine thread raising the user's C# signals: a typed handler misses a signal, or the
/// engine aborts (<c>!is_released()</c>). So each such wrapper is kept here and disposed on the engine thread, which
/// releases only the wrapper's own reference: the script's array is untouched.
/// </para>
/// <para>
/// When a wrapper is disposed: at the next adapter call on the engine thread (the glue has finished with every earlier
/// one: it marshals a return before anything else runs on that thread), or at the end of the frame (one deferred call),
/// whichever is first. So at most one wrapper waits at a time, and it keeps its users at most until the end of its
/// frame (or the next call). At shutdown, a wrapper still waiting is disposed by Godot with every other tracked object,
/// on the engine thread. A call from another thread (unsupported: the plugin is used on the main thread) is left as
/// before: its wrapper goes to the finalizer, since only that thread knows when the glue is done with it.
/// </para>
/// </summary>
internal static class ScriptArrayRelease
{
    // Engine thread only: the one wrapper waiting, and whether the end-of-frame release is queued.
    private static Godot.Collections.Array _waiting;
    private static bool _flushQueued;

    private static bool OnMainThread => OS.GetThreadCallerId() == OS.GetMainThreadId();

    /// <summary><paramref name="array"/>, to be disposed on the engine thread once Godot has marshalled it.</summary>
    internal static Godot.Collections.Array<T> AfterMarshalling<[MustBeVariant] T>(Godot.Collections.Array<T> array)
    {
        if (!OnMainThread) return array;
        Flush();
        _waiting = (Godot.Collections.Array)array;
        if (!_flushQueued)
        {
            _flushQueued = true;
            Callable.From(EndOfFrame).CallDeferred();
        }
        return array;
    }

    /// <summary>Whether a wrapper waits (tests).</summary>
    internal static bool Waiting => _waiting != null;

    private static void EndOfFrame()
    {
        _flushQueued = false;
        Flush();
    }

    // Disposes the wrapper waiting. It was returned by an adapter call that has finished, and the glue marshals a return
    // before anything else runs on the engine thread, so Godot has its own reference. Taken first: the release can free
    // a closed user, whose teardown could call an adapter again.
    private static void Flush()
    {
        var array = _waiting;
        _waiting = null;
        array?.Dispose();
    }
}
