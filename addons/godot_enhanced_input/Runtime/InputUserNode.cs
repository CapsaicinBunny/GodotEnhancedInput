using System;
using Godot;
using Godot.Collections;

namespace GodotEnhancedInput;

/// <summary>Where the events of an <see cref="InputUserNode"/>'s user come from.</summary>
/// <remarks>
/// Each value is a setup preset over the same routes (<see cref="InputRoute"/>): <see cref="SinglePlayer"/> for a game
/// with one player, <see cref="Devices"/> (one node per player, <see cref="DeviceFilter.UnclaimedJoypads"/> or devices
/// assigned in code) for local multiplayer, <see cref="ParentWindow"/> for a window or tool of its own, and
/// <see cref="Manual"/> for AI, tests and replays. The values are stored in scenes by number: never renumber them.
/// </remarks>
public enum InputUserNodeRoute
{
    /// <summary>
    /// One player (the default): the host's window (keyboard, mouse, touch and pen) plus every pad that no other route
    /// claims or selects, the devices <see cref="InputUserNode.Devices"/> selects (<see cref="DeviceFilter.AnyJoypad"/> by
    /// default). Its filter yields to every other route's (<see cref="DeviceFilter.UnclaimedJoypads"/> included) and
    /// conflicts with none, so a player node next to it gets its pads.
    /// </summary>
    SinglePlayer = 4,
    /// <summary>The host's window only: keyboard, mouse and touch of the game window (<see cref="InputRoute.ForWindow"/>), no pads.</summary>
    MainWindow = 0,
    /// <summary>The window the node is in (a sub-window of its own, say).</summary>
    ParentWindow = 1,
    /// <summary>The devices <see cref="InputUserNode.Devices"/> selects (<see cref="InputRoute.ForDevices(DeviceFilter)"/>).</summary>
    Devices = 2,
    /// <summary>Nothing from Godot: the user is fed, injected or replayed (<see cref="InputRoute.Manual"/>).</summary>
    Manual = 3,
}

/// <summary>
/// How an adapter keeps a user: by its host and its <see cref="InputUserId"/>, never by a handle, since a handle may be
/// disposed while its user stays open (api-proposal.md §2.3). <see cref="Get"/> gives the user's current valid handle,
/// or null once it closed. <see cref="IsSet"/> tells a user that closed from no user at all.
/// </summary>
internal readonly struct UserRef
{
    private readonly EnhancedInput _host;

    private UserRef(EnhancedInput host, InputUserId id)
    {
        _host = host;
        Id = id;
        IsSet = true;
    }

    /// <summary>The user's id (default when it was already closed or disposed when kept).</summary>
    public InputUserId Id { get; }

    /// <summary>Whether a user was given (even one that has closed since).</summary>
    public bool IsSet { get; }

    /// <summary>Keeps a user (null: none). A closed user, or a disposed handle, is kept as a user that is gone.</summary>
    public static UserRef Of(InputUser user)
    {
        if (user == null) return default;
        if (!GodotObject.IsInstanceValid(user) || !user.IsOpen || user.Host is not { } host) return new UserRef(null, default);
        return new UserRef(host, user.Id);
    }

    /// <summary>The user's current valid handle, or null once it closed (or its host is gone).</summary>
    public InputUser Get() => _host != null && GodotObject.IsInstanceValid(_host) ? _host.GetUser(Id) : null;

    /// <summary>The host the user was made by, while it exists.</summary>
    public EnhancedInput Host => _host != null && GodotObject.IsInstanceValid(_host) ? _host : null;

    /// <summary>Whether two refs keep the same user (or both none).</summary>
    public bool Same(UserRef other) => IsSet == other.IsSet && _host == other._host && Id == other.Id;
}

/// <summary>
/// The user an adapter node works for: one set in code, else the user of the <see cref="InputUserNode"/> at a path, whose
/// <see cref="InputUserNode.UserCreated"/> the adapter follows (that node makes a new user each time it enters the tree).
/// The node keeps its own exported properties and passes them on.
/// </summary>
internal sealed class UserTarget
{
    private readonly Node _owner;
    private readonly InputUserNode.UserCreatedEventHandler _onUserCreated;
    private UserRef _user;
    private NodePath _path = new();
    private InputUserNode _watched;

    /// <param name="owner">The adapter node, which paths are relative to.</param>
    /// <param name="onUserCreated">The adapter's handler of the watched node's new user.</param>
    public UserTarget(Node owner, InputUserNode.UserCreatedEventHandler onUserCreated)
    {
        _owner = owner;
        _onUserCreated = onUserCreated;
    }

    /// <summary>The user set in code (its current handle), or null.</summary>
    public InputUser User => _user.Get();

    /// <summary>The path to the <see cref="InputUserNode"/> used while no user is set in code.</summary>
    public NodePath Path => _path;

    /// <summary>The open user targeted now (see <see cref="InputUserNode.Resolve"/>), or null.</summary>
    public InputUser Resolve() => InputUserNode.Resolve(_owner, _user, _path);

    /// <summary>Sets the user in code, kept by its id; false when it is the one set already. <paramref name="moving"/> runs first.</summary>
    public bool SetUser(InputUser user, Action moving = null)
    {
        var kept = UserRef.Of(user);   // by its id: a disposed handle does not lose the user
        if (kept.Same(_user)) return false;
        moving?.Invoke();
        _user = kept;
        Watch();
        return true;
    }

    /// <summary>Sets the path; false when it is the same. <paramref name="moving"/> runs first.</summary>
    public bool SetPath(NodePath path, Action moving = null)
    {
        if (_path == path) return false;
        moving?.Invoke();
        _path = path ?? new NodePath();
        Watch();
        return true;
    }

    /// <summary>Follows the user node at the path while no user is set in code (none once <paramref name="stop"/>).</summary>
    public void Watch(bool stop = false)
    {
        var node = stop || _user.IsSet ? null : InputUserNode.NodeAt(_owner, _path);
        if (node == _watched) return;
        if (_watched != null && GodotObject.IsInstanceValid(_watched)) _watched.UserCreated -= _onUserCreated;
        _watched = node;
        if (node != null) node.UserCreated += _onUserCreated;
    }
}

/// <summary>
/// An optional adapter (api-proposal.md §6): a node that creates an <see cref="InputUser"/> when it enters the tree and
/// closes it when it leaves. A single-player game puts one in its main scene and reads <see cref="User"/>; the action
/// signals of the user are forwarded by the node. It does what <c>EnhancedInput.Instance.CreateUser(route)</c> and
/// <see cref="InputUser.Close"/> do; only the <see cref="InputUserNodeRoute.SinglePlayer"/> route's pads, which yield
/// to every other route, have no public <see cref="InputRoute"/> builder.
/// <para>
/// With <see cref="OwnHost"/> it runs a host of its own (<see cref="EnhancedInput.IsMainHost"/> off) for <c>@tool</c>
/// scripts and editor plugins, where the autoload does not run: the node ticks it in <c>_Process</c>
/// (<see cref="TickInProcess"/>) and gives it the events the node receives (<see cref="ListenToInput"/>). An editor
/// plugin feeds it the viewport's events instead:
/// <code>
/// public override int _Forward3DGuiInput(Camera3D camera, InputEvent e)
/// {
///     _input.User.Feed(e);
///     return _input.User.WasPressed(snap) ? (int)AfterGuiInput.Stop : (int)AfterGuiInput.Pass;
/// }
/// </code>
/// </para>
/// </summary>
[Tool]
[GlobalClass]
public partial class InputUserNode : Node
{
    private EnhancedInput _ownHost;
    private UserRef _user;

    /// <summary>Where the user's events come from (read when the node enters the tree).</summary>
    [Export] public InputUserNodeRoute Route { get; set; } = InputUserNodeRoute.SinglePlayer;

    /// <summary>The devices of a <see cref="InputUserNodeRoute.Devices"/> route, and the pads a <see cref="InputUserNodeRoute.SinglePlayer"/> route adds to its window.</summary>
    [Export] public DeviceFilter Devices { get; set; } = DeviceFilter.AnyJoypad;

    /// <summary>Whether the route is shared with other shared routes (<see cref="InputRoute.Shared"/>).</summary>
    [Export] public bool Shared { get; set; }

    /// <summary>The configuration the user loads (null: its host's). Its startup contexts are pushed.</summary>
    [Export] public EnhancedInputConfig Configuration { get; set; }

    /// <summary>Contexts pushed on the user when it is created, after the configuration's startup contexts.</summary>
    [Export] public Array<EnhancedInputMappingContext> Contexts { get; set; } = new();

    /// <summary>The profile the user's rebinds are saved under (empty: one made from its id, which does not last).</summary>
    [Export] public string ProfileId { get; set; } = string.Empty;

    /// <summary>Run a host of its own instead of using <see cref="EnhancedInput.Instance"/> (read when the node enters the tree).</summary>
    [Export] public bool OwnHost { get; set; }

    /// <summary>With <see cref="OwnHost"/>: tick the host in <c>_Process</c> (default). Off: call <see cref="EnhancedInput.Tick"/> yourself.</summary>
    [Export] public bool TickInProcess { get; set; } = true;

    /// <summary>With <see cref="OwnHost"/>: give the host the events this node receives. Editor plugins feed events instead.</summary>
    [Export] public bool ListenToInput { get; set; } = true;

    /// <summary>Raised when the node created its user (on entering the tree).</summary>
    [Signal] public delegate void UserCreatedEventHandler(InputUser user);

    /// <summary>Forwarded from the user: <see cref="InputUser.ActionStarted"/>.</summary>
    [Signal] public delegate void ActionStartedEventHandler(EnhancedInputAction action);

    /// <summary>Forwarded from the user: <see cref="InputUser.ActionOngoing"/>.</summary>
    [Signal] public delegate void ActionOngoingEventHandler(EnhancedInputAction action);

    /// <summary>Forwarded from the user: <see cref="InputUser.ActionTriggered"/>.</summary>
    [Signal] public delegate void ActionTriggeredEventHandler(EnhancedInputAction action);

    /// <summary>Forwarded from the user: <see cref="InputUser.ActionCompleted"/>.</summary>
    [Signal] public delegate void ActionCompletedEventHandler(EnhancedInputAction action);

    /// <summary>Forwarded from the user: <see cref="InputUser.ActionCanceled"/>.</summary>
    [Signal] public delegate void ActionCanceledEventHandler(EnhancedInputAction action);

    /// <summary>Creates the node.</summary>
    public InputUserNode()
    {
        ProcessMode = ProcessModeEnum.Always;
        // Tick an own host before gameplay nodes read input, as the main host does.
        ProcessPriority = int.MinValue;
        ProcessPhysicsPriority = int.MinValue;
    }

    /// <summary>The user, while the node is in the tree and the user is open; null otherwise.
    /// A disposed handle does not end it: the node keeps the user by its id and gives its current handle.</summary>
    public InputUser User => _user.Get();

    /// <summary>The host the user belongs to: the node's own (<see cref="OwnHost"/>) or the main host.</summary>
    public EnhancedInput Host => _ownHost != null && IsInstanceValid(_ownHost) ? _ownHost : _user.Host;

    /// <inheritdoc/>
    public override void _EnterTree()
    {
        EnhancedInput host;
        if (OwnHost)
        {
            if (_ownHost == null || !IsInstanceValid(_ownHost))
            {
                // Ticked and fed by this node, so it also runs in the editor, where the host's own callbacks do not.
                _ownHost = new EnhancedInput
                {
                    Name = "Host",
                    IsMainHost = false,
                    TickMode = TickMode.Manual,
                    ProcessMode = ProcessModeEnum.Disabled,
                };
                AddChild(_ownHost, false, InternalMode.Front);
            }
            host = _ownHost;
        }
        else
        {
            host = EnhancedInput.Instance;
            if (host == null)
            {
                // The editor runs no autoload: a scene open there gets its user when it runs.
                if (!Engine.IsEditorHint())
                    GD.PushError($"[GodotEnhancedInput] InputUserNode {Name}: no main host (EnhancedInput.Instance). Add the autoload, or turn on OwnHost.");
                return;
            }
        }

        InputUser user;
        try { user = host.CreateUser(MakeRoute(host), new InputUserOptions { Name = Name, ProfileId = ProfileId ?? string.Empty, Configuration = Configuration }); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)   // a conflict, a host being deleted
        {
            GD.PushError($"[GodotEnhancedInput] InputUserNode {Name}: no user: {e.Message}");
            return;
        }
        _user = UserRef.Of(user);
        foreach (var context in Contexts)
            if (context != null) user.PushContext(context);
        // Through the user's events, not its handle's signals: a disposed handle does not end the forwarding.
        user.ActionEvent += Forward;
        EmitSignal(SignalName.UserCreated, user);
    }

    /// <inheritdoc/>
    public override void _ExitTree()
    {
        var user = _user.Get();   // the current handle, whatever became of the one the node was given
        _user = default;
        if (user == null) return;
        user.ActionEvent -= Forward;   // nothing of the user keeps the node reachable
        user.Close();
    }

    private InputRoute MakeRoute(EnhancedInput host)
    {
        var route = Route switch
        {
            InputUserNodeRoute.SinglePlayer => InputRoute.ForWindow(host.IsInsideTree() ? host.GetWindow() : GetWindow()).WithDevices(Devices).WithYieldingFilter(),
            InputUserNodeRoute.MainWindow => InputRoute.ForWindow(host.IsInsideTree() ? host.GetWindow() : GetWindow()),
            InputUserNodeRoute.ParentWindow => InputRoute.ForWindow(GetWindow()),
            InputUserNodeRoute.Devices => InputRoute.ForDevices(Devices),
            _ => InputRoute.Manual(),
        };
        return Shared && Route != InputUserNodeRoute.Manual ? route.Shared() : route;
    }

    private void Forward(ActionEventArgs e)
    {
        if (ActionSignals.Of(e.Event) is { } signal) EmitSignal(signal, e.Action);
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (_ownHost == null || !IsInstanceValid(_ownHost)) return;
        if (TickInProcess) _ownHost.Tick(delta);
        _ownHost.PublishFrames(InputLoop.Process);
    }

    /// <inheritdoc/>
    public override void _PhysicsProcess(double delta)
    {
        if (_ownHost != null && IsInstanceValid(_ownHost)) _ownHost.PublishFrames(InputLoop.Physics);
    }

    /// <inheritdoc/>
    public override void _Input(InputEvent @event)
    {
        if (!ListenToInput || _ownHost == null || !IsInstanceValid(_ownHost)) return;
        bool captured = _ownHost.FeedEvent(@event, _ownHost.GuiPolicy == GuiPolicy.ReadEverything ? IntakeStage.Direct : IntakeStage.Early);
        // As the main host: a press captured for rebinding does not also reach the GUI.
        if (captured && IsInsideTree()) GetViewport()?.SetInputAsHandled();
    }

    /// <inheritdoc/>
    public override void _UnhandledInput(InputEvent @event)
    {
        if (ListenToInput && _ownHost != null && IsInstanceValid(_ownHost) && _ownHost.GuiPolicy == GuiPolicy.RespectGui)
            _ownHost.FeedEvent(@event, IntakeStage.Unhandled);
    }

    /// <summary>
    /// The open user an adapter targets (§6): <paramref name="user"/> set in code (its current handle), else the user of the
    /// <see cref="InputUserNode"/> at <paramref name="path"/> (relative to <paramref name="from"/>); null when neither has
    /// one. There is no default user.
    /// </summary>
    internal static InputUser Resolve(Node from, UserRef user, NodePath path)
    {
        if (user.IsSet) return user.Get();
        return NodeAt(from, path)?.User;
    }

    /// <summary>The <see cref="InputUserNode"/> at <paramref name="path"/> from <paramref name="from"/>, or null.</summary>
    internal static InputUserNode NodeAt(Node from, NodePath path)
        => path == null || path.IsEmpty || from == null || !from.IsInsideTree() ? null : from.GetNodeOrNull<InputUserNode>(path);

    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    /// <summary>GDScript: the user, or null.</summary>
    public InputUser get_user() => User;

    /// <summary>GDScript: the host the user belongs to, or null.</summary>
    public EnhancedInput get_host() => Host;
}
