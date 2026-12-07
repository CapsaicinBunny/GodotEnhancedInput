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
