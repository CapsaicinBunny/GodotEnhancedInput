using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// An optional adapter (api-proposal.md §6): joining as a game policy. While it is in the tree it listens to its host's
/// <see cref="EnhancedInput.UnclaimedDeviceUsed"/>, and a button pressed on a joypad that no route claims or selects
/// creates a user for that joypad (<c>InputRoute.ForDevices(device)</c>), up to <see cref="MaxUsers"/> of its users
/// open at once. The joining press reaches no user (§2.2 rule 6), unless <see cref="ConsumeJoinPress"/> is off: then
/// the new user is fed it, once. It only handles joining: a reconnecting pad goes back to its user through the host
/// (<see cref="EnhancedInput.ReconnectWithoutSerial"/>), never through the adapter. The users it creates are the
/// game's: leaving the tree does not close them.
/// </summary>
[GlobalClass]
public partial class InputJoinAdapter : Node
{
    // By host and id, never by handle: a disposed handle does not free a place while its user is open.
    private readonly List<UserRef> _users = new();
    private EnhancedInput _connected;

    /// <summary>Whether a press joins (<see cref="JoinMode.OnButtonPress"/>, default) or the adapter only listens (<see cref="JoinMode.Manual"/>).</summary>
    [Export] public JoinMode JoinMode { get; set; } = JoinMode.OnButtonPress;

    /// <summary>The most users the adapter keeps open at once; a press past it joins nobody.</summary>
    [Export(PropertyHint.Range, "1,16,1")] public int MaxUsers { get; set; } = 4;

    /// <summary>When on (default), the joining press reaches no user. Off: the new user is fed it, once.</summary>
    [Export] public bool ConsumeJoinPress { get; set; } = true;

    /// <summary>Raised when a press made a user, with the joypad that joined.</summary>
    [Signal] public delegate void UserJoinedEventHandler(InputUser user, InputDeviceInfo device);

    /// <summary>The host to listen to (null: <see cref="EnhancedInput.Instance"/>, as the node enters the tree).</summary>
    public EnhancedInput Host { get; set; }

    /// <summary>The users the adapter created that are still open, in joining order.</summary>
    public IReadOnlyList<InputUser> Users
    {
        get
        {
            Prune();
            var users = new List<InputUser>(_users.Count);
            foreach (var user in _users)
                if (user.Get() is { } live) users.Add(live);
            return users;
        }
    }

    /// <inheritdoc/>
    public override void _EnterTree()
    {
        var host = Host ?? EnhancedInput.Instance;
        if (host == null || !IsInstanceValid(host))
        {
            GD.PushError($"[GodotEnhancedInput] InputJoinAdapter {Name}: no host. Set Host, or add the autoload.");
            return;
        }
        _connected = host;
        host.UnclaimedDeviceUsed += OnUnclaimedDeviceUsed;
    }

    /// <inheritdoc/>
    public override void _ExitTree()
    {
        if (_connected != null && IsInstanceValid(_connected)) _connected.UnclaimedDeviceUsed -= OnUnclaimedDeviceUsed;
        _connected = null;
    }

    private void Prune() => _users.RemoveAll(u => u.Get() == null);

    private void OnUnclaimedDeviceUsed(InputDeviceInfo device, InputEvent @event)
    {
        if (JoinMode != JoinMode.OnButtonPress || device == null || !device.IsJoypad) return;
        if (@event is not InputEventJoypadButton { Pressed: true }) return;
        Prune();
        if (_users.Count >= MaxUsers) return;
        var host = _connected;
        if (host == null || !IsInstanceValid(host)) return;

        InputUser user;
        try { user = host.CreateUser(InputRoute.ForDevices(device)); }
        catch (InputRouteConflictException e)
        {
            GD.PushError($"[GodotEnhancedInput] InputJoinAdapter {Name}: {device.Id} could not join: {e.Message}");
            return;
        }
        _users.Add(UserRef.Of(user));
        if (!ConsumeJoinPress) user.Feed(@event);
        EmitSignal(SignalName.UserJoined, user, device);
    }

    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    /// <summary>GDScript: the users the adapter created that are still open.</summary>
    public Godot.Collections.Array<InputUser> get_users() => new(Users);

    /// <summary>GDScript: the host to listen to (set it before the node enters the tree; null: the autoload).</summary>
    public void set_host(EnhancedInput host) => Host = host;

    /// <summary>GDScript: the host it listens to, or null.</summary>
    public EnhancedInput get_host() => _connected ?? Host;
}
