using Godot;

namespace GodotEnhancedInput;

// The supported GDScript names of InputUser (api-proposal.md §5). A change on a closed user reports an error and does
// nothing, where C# throws.
public sealed partial class InputUser
{
    /// <summary>GDScript: whether the user is open.</summary>
    public bool is_open() => IsOpen;

    /// <summary>GDScript: the user's id in its short form ("user 0.1@1"); equal for the same user, kept after close.</summary>
    public string get_id() => Id.ToString();

    /// <summary>GDScript: the user's label.</summary>
    public string get_name() => Name;

    /// <summary>GDScript: sets the user's label.</summary>
    public void set_name(string name) => Name = name;

    /// <summary>GDScript: the host, or null once closed.</summary>
    public EnhancedInput get_host() => Host;

    /// <summary>GDScript: how events reach the user.</summary>
    public InputRoute get_route() => Route;

    /// <summary>
    /// GDScript: takes a new route (<see cref="SetRoute"/>). False, with an error, on a conflict (nothing changes) or
    /// on a closed user.
    /// </summary>
    public bool set_route(InputRoute route)
    {
        var conflicts = try_set_route(route);
        if (conflicts == null) return false;
        if (conflicts.Count == 0) return true;
        GD.PushError($"[GodotEnhancedInput] set_route on {this}: {string.Join("; ", conflicts)}");
        return false;
    }

    /// <summary>
    /// GDScript: takes a new route if it conflicts with nothing (<see cref="TrySetRoute"/>), and returns the
    /// conflicts: empty on success. Null, with an error, for a route that cannot be used or a closed user.
    /// </summary>
    public Godot.Collections.Array<InputRouteConflict> try_set_route(InputRoute route)
    {
        if (!IsOpen)
        {
            GD.PushError($"[GodotEnhancedInput] try_set_route on {this}: the user is not open.");
            return null;
        }
        try
        {
            TrySetRoute(route, out var conflicts);
            return new Godot.Collections.Array<InputRouteConflict>(conflicts);
        }
        catch (System.ArgumentException e)
        {
            GD.PushError($"[GodotEnhancedInput] try_set_route on {this}: {e.Message}");
            return null;
        }
    }

    /// <summary>GDScript: whether anything gives the user input from Godot (<see cref="HasDevices"/>).</summary>
    public bool has_devices() => HasDevices;

    /// <summary>GDScript: ends the user (idempotent).</summary>
    public void close() => Close();

    /// <summary>GDScript: gives the user an event. False, with an error, on a closed user.</summary>
    public bool feed(InputEvent @event)
    {
        if (!IsOpen)
        {
            GD.PushError($"[GodotEnhancedInput] feed on {this}: the user is not open.");
            return false;
        }
        Feed(@event);
        return true;
    }
}
