using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The release of the collections the generated script forms hand to Godot (#169): every script form that returns a
/// Godot <c>Array</c> or <c>Dictionary</c> is generated private (GDScript's form, not C# API: C# code uses the C#
/// member it comes from) and returns through <see cref="AfterMarshalling(Godot.Collections.Dictionary)"/>.
/// <para>
/// Godot's script glue copies a returned collection into the script's own reference and leaves the C# wrapper to the
/// .NET finalizer. The finalizer's release can be the last but one reference of an object inside (a device, a user, an
/// action built in code), and its swap of that object's GC handle, on the finalizer thread, races the engine thread
/// using the object: a typed handler misses a signal, the engine logs "Handle is not initialized", or it aborts
/// (<c>!is_released()</c>). So each such wrapper is kept here and disposed on the engine thread, which releases only the
/// wrapper's own reference: the script's collection, and everything in it, is untouched.
/// </para>
/// <para>
/// When a wrapper is disposed: at the next such call on the engine thread (the glue has finished with every earlier
/// one: it marshals a return before anything else runs on that thread), or at the end of the frame (one deferred call),
/// whichever is first. So at most one wrapper waits at a time, and it keeps its contents at most until the end of its
/// frame (or the next call). At shutdown, a wrapper still waiting is disposed by Godot with every other tracked object,
/// on the engine thread. A call from another thread (unsupported: the plugin is used on the main thread) is left as
/// before: its wrapper goes to the finalizer, since only that thread knows when the glue is done with it.
/// </para>
/// <para>
/// What the collection was built from is released by its builder (<see cref="ScriptData"/>), before it returns.
/// </para>
/// </summary>
internal static class ScriptCollectionRelease
{
    // Engine thread only: the one wrapper waiting, and whether the end-of-frame release is queued.
    private static IDisposable _waiting;
    private static bool _flushQueued;

    private static bool OnMainThread => OS.GetThreadCallerId() == OS.GetMainThreadId();

    /// <summary><paramref name="array"/>, to be disposed on the engine thread once Godot has marshalled it.</summary>
    internal static Godot.Collections.Array<T> AfterMarshalling<[MustBeVariant] T>(Godot.Collections.Array<T> array)
    {
        if (array != null) Wait((Godot.Collections.Array)array);
        return array;
    }

    /// <inheritdoc cref="AfterMarshalling{T}(Godot.Collections.Array{T})"/>
    internal static Godot.Collections.Array AfterMarshalling(Godot.Collections.Array array)
    {
        if (array != null) Wait(array);
        return array;
    }

    /// <summary><paramref name="dictionary"/>, to be disposed on the engine thread once Godot has marshalled it.</summary>
    internal static Godot.Collections.Dictionary AfterMarshalling(Godot.Collections.Dictionary dictionary)
    {
        if (dictionary != null) Wait(dictionary);
        return dictionary;
    }

    /// <summary>Whether a wrapper waits (tests).</summary>
    internal static bool Waiting => _waiting != null;

    private static void Wait(IDisposable wrapper)
    {
        if (!OnMainThread) return;
        Flush();
        _waiting = wrapper;
        if (!_flushQueued)
        {
            _flushQueued = true;
            Callable.From(EndOfFrame).CallDeferred();
        }
    }

    private static void EndOfFrame()
    {
        _flushQueued = false;
        Flush();
    }

    // Disposes the wrapper waiting. It was returned by a script call that has finished, and the glue marshals a return
    // before anything else runs on the engine thread, so Godot has its own reference. Taken first: the release can free
    // the last reference to an object (a closed user, an object of the game's) whose teardown makes another such call,
    // which registers its wrapper here while this release runs. That call has returned when the release does, so its
    // wrapper is disposed by this loop too, before a caller stores the next one over it.
    private static void Flush()
    {
        while (_waiting != null)
        {
            var wrapper = _waiting;
            _waiting = null;
            wrapper.Dispose();
        }
    }
}
