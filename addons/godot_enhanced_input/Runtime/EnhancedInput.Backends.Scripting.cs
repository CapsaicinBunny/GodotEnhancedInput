using System;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

// GDScript's forms of AddBackend, RemoveBackend and Backends: InputBackend is a C# class, so a script adds the
// built-in backends by their device type and lists backends by name.
public partial class EnhancedInput
{
    // The backends a script can add, by the device type their source paths use (@xr:trigger, @midi:note/60).
    private static readonly (string Kind, Type Type, Func<InputBackend> Make)[] BuiltInBackends =
    {
        (XRInputBackend.DeviceType, typeof(XRInputBackend), () => new XRInputBackend()),
        (MidiInputBackend.DeviceType, typeof(MidiInputBackend), () => new MidiInputBackend()),
    };

    /// <summary>
    /// GDScript: adds a new built-in backend (<see cref="AddBackend"/>) by its device type: <c>"xr"</c> (an
    /// <see cref="XRInputBackend"/>) or <c>"midi"</c> (a <see cref="MidiInputBackend"/>). As in C#, each call adds
    /// another one. False, with an error, for another name or when the backend fails to attach. A backend of your own
    /// is a C# class, added from C#.
    /// </summary>
    public bool add_backend(string kind)
    {
        if (BuiltIn("add_backend", kind) is not { } builtIn) return false;
        try
        {
            AddBackend(builtIn.Make());
            return true;
        }
        catch (Exception e) when (UserChanges.IsCallerError(e))
        {
            GD.PushError($"[GodotEnhancedInput] add_backend: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// GDScript: removes every backend of a built-in kind (<c>"xr"</c>, <c>"midi"</c>) and disconnects its devices
    /// (<see cref="RemoveBackend"/>); false when there was none. False, with an error, for another name.
    /// </summary>
    public bool remove_backend(string kind)
    {
        if (BuiltIn("remove_backend", kind) is not { } builtIn) return false;
        var removed = _backends.Where(b => b.GetType() == builtIn.Type).ToArray();
        foreach (var backend in removed) RemoveBackend(backend);
        return removed.Length > 0;
    }

    /// <summary>GDScript: the names of the backends added (<see cref="Backends"/>, each backend's <see cref="InputBackend.Name"/>: "XR", "MIDI"…), in the order they were added.</summary>
    public string[] get_backends() => _backends.Select(b => b.Name).ToArray();

    private static (string Kind, Type Type, Func<InputBackend> Make)? BuiltIn(string method, string kind)
    {
        foreach (var builtIn in BuiltInBackends)
            if (builtIn.Kind == kind) return builtIn;
        GD.PushError($"[GodotEnhancedInput] {method}: no built-in backend \"{kind}\" ({string.Join(", ", BuiltInBackends.Select(b => $"\"{b.Kind}\""))}).");
        return null;
    }
}
