using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A mapping context with a scene lifetime: active while this node is in the tree (and, with
/// <see cref="OnlyWhileParentVisible"/>, while its parent is visible) — put one in a vehicle, a menu or a
/// level, and its controls come and go with it, without code. It holds the context on a user: the
/// <see cref="InputUserNode"/> that <see cref="UserNode"/> points to, or a <see cref="User"/> set in code (which wins).
/// With neither it holds nothing: there is no default user. Several nodes may hold the same context (holds are counted,
/// see <see cref="InputUser.PushContext(EnhancedInputMappingContext, int?, ContextOptions)"/>). An adapter (api-proposal.md
/// §6) built on the public user API only.
/// </summary>
[GlobalClass]
[Icon("res://addons/godot_enhanced_input/Icons/EnhancedInputMappingContext.svg")]
public partial class EnhancedInputContextNode : Node
{
    private EnhancedInputMappingContext _context;
    private bool _active = true;
    private ContextHandle _handle;
    private CanvasItem _watchedCanvas;
    private Node3D _watched3D;

    /// <summary>The mapping context to activate.</summary>
    [Export]
    public EnhancedInputMappingContext Context
    {
        get => _context;
        set
        {
            if (_context == value) return;
            Release();
            _context = value;
            Refresh();
        }
    }

    /// <summary>Use the context's own <see cref="EnhancedInputMappingContext.DefaultPriority"/> (default), or <see cref="Priority"/>.</summary>
    [Export] public bool UseContextPriority { get; set; } = true;

    /// <summary>The priority when <see cref="UseContextPriority"/> is off.</summary>
    [Export] public int Priority { get; set; }

    private NodePath _userNode = new();
    private UserRef _user;
    private InputUserNode _watchedUserNode;

    /// <summary>The <see cref="InputUserNode"/> whose user holds the context (when <see cref="User"/> is not set). Changing it moves the context.</summary>
    [Export]
    public NodePath UserNode
    {
        get => _userNode;
        set
        {
            if (_userNode == value) return;
            Release();
            _userNode = value ?? new NodePath();
            WatchUserNode();
            Refresh();
        }
    }

    /// <summary>Keys and buttons held when the context comes in read as zero until released (the key that opened a menu does not act in it).</summary>
    [Export] public bool IgnoreHeldSourcesUntilReleased { get; set; }

    /// <summary>Active only while the parent (a <see cref="CanvasItem"/> or <see cref="Node3D"/>) is visible — a menu's controls while it shows.</summary>
    [Export] public bool OnlyWhileParentVisible { get; set; }

    /// <summary>Turns the context off without removing the node.</summary>
    [Export]
    public bool Active
    {
        get => _active;
        set
        {
            _active = value;
            Refresh();
        }
    }

    /// <summary>The user that holds the context, set in code; wins over <see cref="UserNode"/>. Changing it moves the context.</summary>
    public InputUser User
    {
        get => _user.Get();
        set
        {
            var kept = UserRef.Of(value);   // by its id: a disposed handle does not lose the user
            if (kept.Same(_user)) return;
            Release();
            _user = kept;
            WatchUserNode();
            Refresh();
        }
    }

    /// <summary>Whether the context is active through this node now.</summary>
    public bool IsHolding => _handle != null && _handle.IsActive;

    /// <summary>The open user the node holds the context on now (<see cref="User"/>, else <see cref="UserNode"/>'s), or null.</summary>
    public InputUser TargetUser => InputUserNode.Resolve(this, _user, _userNode);

    /// <inheritdoc/>
    public override void _EnterTree()
    {
        Watch(GetParent());
        WatchUserNode();
        Refresh();
    }

    /// <inheritdoc/>
    public override void _Ready()
    {
        // Every node of the scene is in the tree by now: an InputUserNode later in it can be found.
        WatchUserNode();
        Refresh();
    }

    /// <inheritdoc/>
    public override void _ExitTree()
    {
        Watch(null);
        WatchUserNode(stop: true);
        Release();
    }

    // The InputUserNode makes a new user each time it enters the tree: the context follows it.
    private void WatchUserNode(bool stop = false)
    {
        var node = stop || _user.IsSet ? null : InputUserNode.NodeAt(this, _userNode);
        if (node == _watchedUserNode) return;
        if (_watchedUserNode != null && IsInstanceValid(_watchedUserNode)) _watchedUserNode.UserCreated -= OnUserCreated;
        _watchedUserNode = node;
        if (node != null) node.UserCreated += OnUserCreated;
    }

    private void OnUserCreated(InputUser user) => Refresh();

    private void Watch(Node parent)
    {
        if (_watchedCanvas != null && IsInstanceValid(_watchedCanvas)) _watchedCanvas.VisibilityChanged -= Refresh;
        if (_watched3D != null && IsInstanceValid(_watched3D)) _watched3D.VisibilityChanged -= Refresh;
        _watchedCanvas = parent as CanvasItem;
        _watched3D = parent as Node3D;
        if (_watchedCanvas != null) _watchedCanvas.VisibilityChanged += Refresh;
        if (_watched3D != null) _watched3D.VisibilityChanged += Refresh;
    }

    private bool ParentVisible()
        => _watchedCanvas != null ? _watchedCanvas.IsVisibleInTree() : _watched3D == null || _watched3D.IsVisibleInTree();

    /// <summary>Activates or releases the context to match the node's state (called on every change).</summary>
    public void Refresh()
    {
        bool want = IsInsideTree() && _active && _context != null && (!OnlyWhileParentVisible || ParentVisible());
        if (!want) { Release(); return; }
        if (_handle != null && !_handle.IsActive) Release();   // a hold its user's close ended
        var user = TargetUser;
        if (IsHolding)
        {
            if (_handle.User == user) return;
            Release();
        }
        if (user == null) return;
        _handle = user.PushContext(_context, UseContextPriority ? _context.DefaultPriority : Priority,
            new ContextOptions { IgnoreHeldSourcesUntilReleased = IgnoreHeldSourcesUntilReleased });
    }

    private void Release()
    {
        _handle?.Dispose();
        _handle = null;
    }

    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    /// <summary>GDScript: the open user the node holds the context on now, or null.</summary>
    public InputUser get_user() => TargetUser;

    /// <summary>GDScript: sets the user that holds the context (null: the <see cref="UserNode"/>'s).</summary>
    public void set_user(InputUser user) => User = user;

    /// <summary>GDScript: whether the context is active through this node now.</summary>
    public bool is_holding() => IsHolding;

    /// <summary>GDScript: holds or releases the context to match the node's state now (<see cref="Refresh"/>).</summary>
    public void refresh() => Refresh();
}
