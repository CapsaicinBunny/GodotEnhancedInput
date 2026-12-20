using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Signals raised with arguments the add-on makes for the call (#169). Each argument is a <see cref="Variant"/>, and a
/// Variant that holds an object, a string or a collection keeps a native reference that the .NET finalizer releases
/// later, on its own thread, unless it is disposed. For an object only C# holds (a device, a route, a captured source,
/// a context or an action built in code: its native count is one, the managed handle's own), that late release takes the
/// count back to one and swaps the object's GC handle on the finalizer thread, while the engine thread hands the same
/// object to signal handlers. <see cref="EmitAndRelease"/> releases the arguments on the engine thread once the signal has
/// been raised, so the count is back where it was before any handler of the next signal runs.
/// </summary>
internal static class SignalArguments
{
    /// <summary>
    /// Raises <paramref name="signal"/> on <paramref name="target"/>, then disposes each argument. Only for arguments made
    /// for this call (implicit conversions at the call site), never for a Variant the caller keeps.
    /// </summary>
    public static Error EmitAndRelease(this GodotObject target, StringName signal, params Variant[] args)
    {
        try { return target.EmitSignal(signal, args); }
        finally
        {
            for (int i = 0; i < args.Length; i++) args[i].Dispose();
        }
    }
}
