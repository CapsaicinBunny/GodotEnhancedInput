using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// An optional adapter (api-proposal.md §6): one user's input drives one piece of UI. Put it under the
/// <see cref="Control"/> that holds a menu (its <see cref="FocusRoot"/>). While it is active, the user's
/// <see cref="Navigate"/> moves focus between the root's controls, <see cref="Submit"/> presses the focused one,
/// <see cref="Cancel"/> raises <see cref="Canceled"/>, and <see cref="Scroll"/> scrolls the nearest
/// <see cref="ScrollContainer"/>. Only that user's actions count, so two players' menus in split screen never move each
/// other's focus. With a <see cref="Context"/>, the adapter holds it on the user while active: a context with
/// <see cref="EnhancedInputMappingContext.BlockLowerPriority"/> keeps gameplay from acting while the menu is open
/// (<see cref="CreateContext"/> makes one).
/// </summary>
/// <remarks>
/// <para>Focus: by default (<see cref="GrabGuiFocus"/>) the adapter gives the focused control Godot's GUI focus, so it
/// draws as focused and the mouse and Godot's own <c>ui_*</c> navigation work with it as usual. A viewport has one GUI
/// focus: for two users' menus in one viewport turn <see cref="GrabGuiFocus"/> off, so each adapter keeps a focus of
/// its own (<see cref="Focused"/>, <see cref="FocusChanged"/>) and moves its <see cref="Highlight"/> over it. Each user's
/// menu in its own SubViewport keeps <see cref="GrabGuiFocus"/> on.</para>
/// <para>Godot's InputMap is not touched. Godot navigates on its own <c>ui_*</c> actions where a control has GUI focus;
/// with <see cref="GuiPolicy.RespectGui"/> a press Godot acts on is handled and does not reach the user, so one press
/// moves focus once. With <see cref="GuiPolicy.ReadEverything"/> both would act: bind the UI context to other inputs,
/// or turn <see cref="GrabGuiFocus"/> off.</para>
/// <para>Repeat comes from the bindings: give <see cref="Navigate"/> a <see cref="PulseTrigger"/> (as
/// <see cref="CreateContext"/> does), and each pulse moves one step.</para>
/// </remarks>
[GlobalClass]
public partial class InputUIAdapter : Node
{
    private UserRef _user;
    private NodePath _userNode = new();
    private InputUserNode _watchedUserNode;
    private Control _root, _watchedRoot;
    private bool _active = true;
    private InputUser _bound;
    private ActionSubscription _onNavigate, _onSubmit, _onCancel, _onScroll;
    private ContextHandle _hold;
    private Control _focused;
    private Viewport _watchedViewport;

    /// <summary>The action that moves focus: a 2D value, up being (0, −1) as on screen.</summary>
    [Export] public EnhancedInputAction Navigate { get; set; }

    /// <summary>The action that presses the focused control.</summary>
    [Export] public EnhancedInputAction Submit { get; set; }

    /// <summary>The action that raises <see cref="Canceled"/> (close the menu, go back).</summary>
    [Export] public EnhancedInputAction Cancel { get; set; }

    /// <summary>The action that scrolls (a 2D value, or 1D for vertical scrolling), in <see cref="ScrollSpeed"/> pixels a second at full tilt.</summary>
    [Export] public EnhancedInputAction Scroll { get; set; }

    /// <summary>Pixels a second the nearest scroll container moves at a full <see cref="Scroll"/>.</summary>
    [Export(PropertyHint.Range, "0,4000,1,or_greater,suffix:px/s")] public float ScrollSpeed { get; set; } = 900f;

    /// <summary>A context to hold on the user while the adapter is active (the menu's controls; with Block Lower Priority, a modal menu).</summary>
    [Export]
    public EnhancedInputMappingContext Context
    {
        get => _context;
        set
        {
            if (_context == value) return;
            ReleaseContext();
            _context = value;
            Refresh();
        }
    }

    private EnhancedInputMappingContext _context;

    /// <summary>The priority <see cref="Context"/> is held at (above gameplay's).</summary>
    [Export] public int ContextPriority { get; set; } = 100;

    /// <summary>The control whose descendants focus moves between (empty: the parent, when it is a Control).</summary>
    [Export] public NodePath FocusRootPath { get; set; } = new();

    /// <summary>Give the focused control Godot's GUI focus (default). Off: the adapter keeps a focus of its own (shared viewports).</summary>
    [Export] public bool GrabGuiFocus { get; set; } = true;

    /// <summary>A control moved over the focused one and shown while there is one (a frame or a cursor for split-screen menus).</summary>
    [Export] public Control Highlight { get; set; }

    /// <summary>The <see cref="InputUserNode"/> whose user drives the UI (when <see cref="User"/> is not set).</summary>
    [Export]
    public NodePath UserNode
    {
        get => _userNode;
        set
        {
            if (_userNode == value) return;
            _userNode = value ?? new NodePath();
            WatchUserNode();
            Refresh();
        }
    }

    /// <summary>Turns the adapter off without removing it.</summary>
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

    /// <summary>Raised when the adapter's focus moved (null: none).</summary>
    [Signal] public delegate void FocusChangedEventHandler(Control control);

    /// <summary>Raised when <see cref="Submit"/> pressed a control (after pressing it, when it is a button).</summary>
    [Signal] public delegate void SubmittedEventHandler(Control control);

    /// <summary>Raised when <see cref="Cancel"/> fired.</summary>
    [Signal] public delegate void CanceledEventHandler();

    /// <summary>The user whose input drives the UI, set in code; wins over <see cref="UserNode"/>.</summary>
    public InputUser User
    {
        get => _user.Get();
        set
        {
            var kept = UserRef.Of(value);
            if (kept.Same(_user)) return;
            _user = kept;
            WatchUserNode();
            Refresh();
        }
    }

    /// <summary>The open user the adapter listens to now (<see cref="User"/>, else <see cref="UserNode"/>'s), or null.</summary>
    public InputUser TargetUser => InputUserNode.Resolve(this, _user, _userNode);

    /// <summary>The control focus moves within, or null.</summary>
    public Control FocusRoot => _root;

    /// <summary>Whether the adapter listens now: in the tree, <see cref="Active"/>, its root visible, with a user.</summary>
    public bool IsListening => _bound != null && _bound.IsOpen;

    /// <summary>The control the adapter has focused (null: none yet, or it left the root).</summary>
    public Control Focused => _focused != null && IsInstanceValid(_focused) && InRoot(_focused) ? _focused : null;

    /// <summary>
    /// A UI context for <paramref name="navigate"/>, <paramref name="submit"/>, <paramref name="cancel"/> and
    /// <paramref name="scroll"/> (each may be null): arrows and the left stick and D-pad navigate, with a repeat
    /// (0.4 s, then every 0.1 s); Enter, keypad Enter and the pad's south button submit; Escape and the east button
    /// cancel; the right stick scrolls. It blocks lower-priority contexts, so gameplay stays quiet while it is held.
    /// </summary>
    public static EnhancedInputMappingContext CreateContext(EnhancedInputAction navigate, EnhancedInputAction submit,
        EnhancedInputAction cancel, EnhancedInputAction scroll = null)
    {
        var context = EnhancedInputMappingContext.Create("ui");
        context.BlockLowerPriority = true;
        context.DefaultPriority = 100;
        PulseTrigger Repeat() => new() { InitialDelaySeconds = 0.4f, IntervalSeconds = 0.1f };
        if (navigate != null)
        {
            context.Bindings.Add(ActionBinding.Create(navigate, InputSource.ForKeyAxis2D(Key.Up, Key.Down, Key.Left, Key.Right), Repeat()));
            context.Bindings.Add(ActionBinding.Create(navigate, InputSource.ForJoyStick(JoyStickSide.Left), Repeat()));
            context.Bindings.Add(ActionBinding.Create(navigate, InputSource.Composite(CompositeMode.Axis2D,
                InputSource.ForJoyButton(JoyButton.DpadUp), InputSource.ForJoyButton(JoyButton.DpadDown),
                InputSource.ForJoyButton(JoyButton.DpadLeft), InputSource.ForJoyButton(JoyButton.DpadRight)), Repeat()));
        }
        if (submit != null)
        {
            context.Bindings.Add(ActionBinding.Create(submit, InputSource.ForKey(Key.Enter), new PressedTrigger()));
            context.Bindings.Add(ActionBinding.Create(submit, InputSource.ForKey(Key.KpEnter), new PressedTrigger()));
            context.Bindings.Add(ActionBinding.Create(submit, InputSource.ForJoyButton(JoyButton.A), new PressedTrigger()));
        }
        if (cancel != null)
        {
            context.Bindings.Add(ActionBinding.Create(cancel, InputSource.ForKey(Key.Escape), new PressedTrigger()));
            context.Bindings.Add(ActionBinding.Create(cancel, InputSource.ForJoyButton(JoyButton.B), new PressedTrigger()));
        }
        if (scroll != null) context.Bindings.Add(ActionBinding.Create(scroll, InputSource.ForJoyStick(JoyStickSide.Right)));
        return context;
    }

    // ------------------------------------------------------------------
    //  Lifetime
    // ------------------------------------------------------------------

    /// <inheritdoc/>
    public override void _EnterTree()
    {
        WatchRoot();
        WatchUserNode();
        Refresh();
    }

    /// <inheritdoc/>
    public override void _Ready()
    {
        WatchRoot();
        WatchUserNode();
        Refresh();
    }

    /// <inheritdoc/>
    public override void _ExitTree()
    {
        Unbind();
        WatchUserNode(stop: true);
        WatchRoot(stop: true);
    }

    /// <summary>Starts or stops listening to match the adapter's state (called on every change).</summary>
    public void Refresh()
    {
        var user = IsInsideTree() && _active && _root != null && IsInstanceValid(_root) && _root.IsVisibleInTree() ? TargetUser : null;
        if (user != _bound || (_bound != null && !_bound.IsOpen)) Unbind();
        if (user == null || !user.IsOpen) return;
        if (_bound == null)
        {
            _bound = user;
            if (Navigate != null) _onNavigate = user.On(Navigate, ActionEvents.Triggered, OnNavigate);
            if (Submit != null) _onSubmit = user.On(Submit, ActionEvents.Triggered, OnSubmit);
            if (Cancel != null) _onCancel = user.On(Cancel, ActionEvents.Triggered, OnCancel);
            if (Scroll != null) _onScroll = user.On(Scroll, ActionEvents.Triggered, OnScroll);
        }
        if (_context != null && (_hold == null || !_hold.IsActive))
            _hold = user.PushContext(_context, ContextPriority, new ContextOptions { IgnoreHeldSourcesUntilReleased = true });
    }

    private void Unbind()
    {
        _onNavigate?.Dispose();
        _onSubmit?.Dispose();
        _onCancel?.Dispose();
        _onScroll?.Dispose();
        _onNavigate = _onSubmit = _onCancel = _onScroll = null;
        ReleaseContext();
        _bound = null;
    }

    private void ReleaseContext()
    {
        _hold?.Dispose();
        _hold = null;
    }

    private void WatchUserNode(bool stop = false)
    {
        var node = stop || _user.IsSet ? null : InputUserNode.NodeAt(this, _userNode);
        if (node == _watchedUserNode) return;
        if (_watchedUserNode != null && IsInstanceValid(_watchedUserNode)) _watchedUserNode.UserCreated -= OnUserCreated;
        _watchedUserNode = node;
        if (node != null) node.UserCreated += OnUserCreated;
    }

    private void OnUserCreated(InputUser user) => Refresh();

    private void WatchRoot(bool stop = false)
    {
        var root = stop ? null : (FocusRootPath != null && !FocusRootPath.IsEmpty ? GetNodeOrNull<Control>(FocusRootPath) : GetParent() as Control);
        if (root != _watchedRoot)
        {
            if (_watchedRoot != null && IsInstanceValid(_watchedRoot)) _watchedRoot.VisibilityChanged -= Refresh;
            _watchedRoot = root;
            if (root != null) root.VisibilityChanged += Refresh;
        }
        _root = root;
        var viewport = stop || root == null ? null : root.GetViewport();
        if (viewport == _watchedViewport) return;
        if (_watchedViewport != null && IsInstanceValid(_watchedViewport)) _watchedViewport.GuiFocusChanged -= OnGuiFocusChanged;
        _watchedViewport = viewport;
        if (viewport != null) viewport.GuiFocusChanged += OnGuiFocusChanged;
    }

    // A click (or Godot's own navigation) moved GUI focus inside the root: the adapter follows it.
    private void OnGuiFocusChanged(Control control)
    {
        if (!GrabGuiFocus || control == null || control == _focused || !InRoot(control)) return;
        SetFocus(control, grab: false);
    }

    // ------------------------------------------------------------------
    //  Actions
    // ------------------------------------------------------------------

    private void OnNavigate(ActionEventArgs e)
    {
        var v = e.Value.AsVector2();
        if (v == Vector2.Zero) return;
        var side = Mathf.Abs(v.X) > Mathf.Abs(v.Y) ? (v.X > 0 ? Side.Right : Side.Left) : (v.Y > 0 ? Side.Bottom : Side.Top);
        MoveFocus(side);
    }

    private void OnSubmit(ActionEventArgs e)
    {
        var control = Focused;
        if (control == null) return;
        if (control is BaseButton button)
        {
            if (button.Disabled) return;
            if (button.ToggleMode) button.ButtonPressed = !button.ButtonPressed;
            button.EmitSignal(BaseButton.SignalName.Pressed);
        }
        EmitSignal(SignalName.Submitted, control);
    }

    private void OnCancel(ActionEventArgs e) => EmitSignal(SignalName.Canceled);

    private void OnScroll(ActionEventArgs e)
    {
        var v = e.Value.Kind == ActionValueKind.Axis1D ? new Vector2(0f, e.Value.AsFloat()) : e.Value.AsVector2();
        if (v == Vector2.Zero) return;
        var container = ScrollContainerFor(Focused);
        if (container == null) return;
        double delta = _bound?.Diagnostics.LastDelta ?? 0;
        var by = v * ScrollSpeed * (float)delta;
        container.ScrollHorizontal += Mathf.RoundToInt(by.X);
        container.ScrollVertical += Mathf.RoundToInt(by.Y);
    }

    /// <summary>
    /// Moves the adapter's focus one step toward <paramref name="side"/> within the root (Godot's focus neighbors and
    /// layout decide which control). With nothing focused yet, focuses the root's first focusable control. False when
    /// focus did not move.
    /// </summary>
    public bool MoveFocus(Side side)
    {
        if (_root == null || !IsInstanceValid(_root)) return false;
        var from = Focused;
        var to = from == null ? FirstFocusable(_root) : from.FindValidFocusNeighbor(side);
        if (to == null || to == from || !InRoot(to)) return false;
        SetFocus(to, grab: GrabGuiFocus);
        return true;
    }

    /// <summary>Focuses a control of the root (null: none). False when it is not one of the root's.</summary>
    public bool FocusControl(Control control)
    {
        if (control != null && !InRoot(control)) return false;
        SetFocus(control, grab: GrabGuiFocus && control != null);
        return true;
    }

    private void SetFocus(Control control, bool grab)
    {
        _focused = control;
        if (grab && control != null && control.IsInsideTree()) control.GrabFocus();
        if (Highlight != null && IsInstanceValid(Highlight))
        {
            Highlight.Visible = control != null;
            if (control != null)
            {
                Highlight.GlobalPosition = control.GlobalPosition;
                Highlight.Size = control.Size;
            }
        }
        EmitSignal(SignalName.FocusChanged, control);
    }

    private bool InRoot(Control control) => _root != null && IsInstanceValid(_root) && (control == _root || _root.IsAncestorOf(control));

    private static Control FirstFocusable(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is Control c && c.IsVisibleInTree() && c.FocusMode == Control.FocusModeEnum.All) return c;
            if (FirstFocusable(child) is { } inner) return inner;
        }
        return null;
    }

    private ScrollContainer ScrollContainerFor(Control focused)
    {
        for (Node n = focused; n != null && (n == _root || InRootNode(n)); n = n.GetParent())
            if (n is ScrollContainer s) return s;
        return _root == null ? null : FirstScrollContainer(_root);
    }

    private bool InRootNode(Node n) => _root != null && _root.IsAncestorOf(n);

    private static ScrollContainer FirstScrollContainer(Node node)
    {
        if (node is ScrollContainer s) return s;
        foreach (var child in node.GetChildren())
            if (FirstScrollContainer(child) is { } found) return found;
        return null;
    }

    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    /// <summary>GDScript: the open user the adapter listens to now, or null.</summary>
    public InputUser get_user() => TargetUser;

    /// <summary>GDScript: sets the user whose input drives the UI (null: the <see cref="UserNode"/>'s).</summary>
    public void set_user(InputUser user) => User = user;

    /// <summary>GDScript: whether the adapter listens now.</summary>
    public bool is_listening() => IsListening;

    /// <summary>GDScript: the control the adapter has focused, or null.</summary>
    public Control get_focused() => Focused;

    /// <summary>GDScript: the control focus moves within, or null.</summary>
    public Control get_focus_root() => FocusRoot;

    /// <summary>GDScript: moves focus one step toward a side (<c>SIDE_TOP</c>…).</summary>
    public bool move_focus(Side side) => MoveFocus(side);

    /// <summary>GDScript: focuses a control of the root (null: none).</summary>
    public bool focus_control(Control control) => FocusControl(control);

    /// <summary>GDScript: a UI context for the actions (see <see cref="CreateContext"/>; each may be null).</summary>
    public EnhancedInputMappingContext create_context(EnhancedInputAction navigate, EnhancedInputAction submit, EnhancedInputAction cancel, EnhancedInputAction scroll)
        => CreateContext(navigate, submit, cancel, scroll);
}
