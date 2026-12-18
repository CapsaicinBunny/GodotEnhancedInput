using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// An optional adapter: one user's input drives one piece of UI. Put it under the
/// <see cref="Control"/> that holds a menu (its <see cref="FocusRoot"/>). While it is active, the user's
/// <see cref="Navigate"/> moves focus between the root's controls, <see cref="Submit"/> presses the focused one,
/// <see cref="Cancel"/> raises <see cref="Canceled"/>, and <see cref="Scroll"/> scrolls the nearest
/// <see cref="ScrollContainer"/>. Only that user's actions count, so two users' menus in split screen never move each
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
/// <see cref="CreateContext"/> does), and each pulse moves one step. Scrolling is not stepped: once a rendered frame
/// while <see cref="Scroll"/> is triggered (its triggers gate it as they gate any action), the nearest scroll container
/// moves by its value times <see cref="ScrollSpeed"/> times the frame's time, keeping fractions of a pixel for the next
/// frame.</para>
/// <para>Focus goes only to controls of the root that are visible and take keyboard focus; navigation skips disabled
/// buttons. A focused control that was hidden, or left the root, is no longer <see cref="Focused"/>: the next
/// navigation or submit focuses the root's first control instead of pressing it. With <see cref="RememberFocus"/> (the
/// default) the focus is kept while the menu is closed and given back when it reopens.</para>
/// <para>The actions, the root, the context and its priority may change at any time: the adapter follows at once.</para>
/// </remarks>
[GlobalClass]
public partial class InputUIAdapter : Node
{
    private readonly UserTarget _target;
    [IgnoreMember]
    private Control _root, _watchedRoot;
    [IgnoreMember]
    private bool _active = true;
    [IgnoreMember]
    private InputUser _bound;
    [IgnoreMember]
    private ActionSubscription _onNavigate, _onSubmit, _onCancel;
    [IgnoreMember]
    private ContextHandle _hold;
    [IgnoreMember]
    private int _heldPriority;
    [IgnoreMember]
    private Control _focused;
    [IgnoreMember]
    private Viewport _watchedViewport;
    [IgnoreMember]
    private EnhancedInputAction _navigate, _submit, _cancel, _scroll;
    [IgnoreMember]
    private NodePath _focusRootPath = new();
    [IgnoreMember]
    private int _contextPriority = 100;
    [IgnoreMember]
    private bool _rememberFocus = true;
    [IgnoreMember]
    private Vector2 _scrollCarry;
    [IgnoreMember]
    private ScrollContainer _scrolling;

    /// <summary>An adapter with no actions and no user.</summary>
    public InputUIAdapter() => _target = new UserTarget(this, OnUserCreated);

    /// <summary>The action that moves focus: a 2D (or 3D) value, up being (0, −1) as on screen. Another kind is refused with an error.</summary>
    [Export]
    public EnhancedInputAction Navigate
    {
        get => _navigate;
        set => SetAction(ref _navigate, value);
    }

    /// <summary>The action that presses the focused control.</summary>
    [Export]
    public EnhancedInputAction Submit
    {
        get => _submit;
        set => SetAction(ref _submit, value);
    }

    /// <summary>The action that raises <see cref="Canceled"/> (close the menu, go back).</summary>
    [Export]
    public EnhancedInputAction Cancel
    {
        get => _cancel;
        set => SetAction(ref _cancel, value);
    }

    /// <summary>
    /// The action that scrolls (a 2D or 3D value, or 1D for vertical scrolling), in <see cref="ScrollSpeed"/> pixels a
    /// second at full tilt. A digital action is refused with an error.
    /// </summary>
    [Export]
    public EnhancedInputAction Scroll
    {
        get => _scroll;
        set => SetAction(ref _scroll, value);
    }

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

    [IgnoreMember]
    private EnhancedInputMappingContext _context;

    /// <summary>The priority <see cref="Context"/> is held at (above gameplay's). A change applies to a held context at once.</summary>
    [Export]
    public int ContextPriority
    {
        get => _contextPriority;
        set
        {
            if (_contextPriority == value) return;
            _contextPriority = value;
            if (_hold != null && _heldPriority != value)
            {
                // Held again at the new priority, taking keys held now as they are: a direction held through the
                // change keeps navigating (only opening the menu ignores what was already held).
                ReleaseContext();
                if (_bound != null && _bound.IsOpen && _context != null)
                {
                    _hold = _bound.PushContext(_context, value);
                    _heldPriority = value;
                }
            }
            Refresh();
        }
    }

    /// <summary>The control whose descendants focus moves between (empty: the parent, when it is a Control).</summary>
    [Export]
    public NodePath FocusRootPath
    {
        get => _focusRootPath;
        set
        {
            if (_focusRootPath == value) return;
            _focusRootPath = value ?? new NodePath();
            if (IsInsideTree()) WatchRoot();
            Refresh();
        }
    }

    /// <summary>
    /// Keep the focus while the menu is closed (hidden, inactive, without a user) and give it back when it reopens
    /// (default). Off: a closed menu forgets it, and focus starts again from the first control.
    /// </summary>
    [Export]
    public bool RememberFocus
    {
        get => _rememberFocus;
        set => _rememberFocus = value;
    }

    /// <summary>Give the focused control Godot's GUI focus (default). Off: the adapter keeps a focus of its own (shared viewports).</summary>
    [Export] public bool GrabGuiFocus { get; set; } = true;

    /// <summary>A control moved over the focused one and shown while there is one (a frame or a cursor for split-screen menus).</summary>
    [Export]
    public Control Highlight
    {
        get => _highlight;
        set
        {
            if (_highlight == value) return;
            _highlight = value;
            ShowHighlight(_bound != null ? Focused : null);
            UpdateProcessing();
        }
    }

    [IgnoreMember]
    private Control _highlight;

    /// <summary>The <see cref="InputUserNode"/> whose user drives the UI (when <see cref="User"/> is not set).</summary>
    [Export]
    public NodePath UserNode
    {
        get => _target.Path;
        set
        {
            if (_target.SetPath(value)) Refresh();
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

    /// <summary>Raised when the adapter's focus moved, with the control now focused (null: none).</summary>
    [Signal] public delegate void FocusChangedEventHandler(Control control);

    /// <summary>Raised when <see cref="Submit"/> pressed a control (after pressing it, when it is a button).</summary>
    [Signal] public delegate void SubmittedEventHandler(Control control);

    /// <summary>Raised when <see cref="Cancel"/> fired.</summary>
    [Signal] public delegate void CanceledEventHandler();

    /// <summary>The user whose input drives the UI, set in code; wins over <see cref="UserNode"/>.</summary>
    [IgnoreMember]
    public InputUser User
    {
        get => _target.User;
        set
        {
            if (_target.SetUser(value)) Refresh();
        }
    }

    /// <summary>The open user the adapter listens to now (<see cref="User"/>, else <see cref="UserNode"/>'s), or null.</summary>
    [IgnoreMember]
    public InputUser TargetUser => _target.Resolve();

    /// <summary>The control focus moves within, or null.</summary>
    [IgnoreMember]
    public Control FocusRoot => _root;

    /// <summary>Whether the adapter listens now: in the tree, <see cref="Active"/>, its root visible, with a user.</summary>
    [IgnoreMember]
    public bool IsListening => _bound != null && _bound.IsOpen;

    /// <summary>
    /// The control the adapter has focused, while it can still have focus: valid, in the root, visible and taking
    /// keyboard focus. Null: none yet, or it was freed, hidden or left the root.
    /// </summary>
    [IgnoreMember]
    public Control Focused => CanFocus(_focused) ? _focused : null;

    /// <summary>
    /// A UI context for <paramref name="navigate"/>, <paramref name="submit"/>, <paramref name="cancel"/> and
    /// <paramref name="scroll"/> (each may be null): arrows and the left stick and D-pad navigate, with a repeat
    /// (0.4 s, then every 0.1 s, skipping the steps a long frame missed); Enter, keypad Enter and the pad's south button submit; Escape and the east button
    /// cancel; the right stick scrolls. It blocks lower-priority contexts, so gameplay stays quiet while it is held.
    /// </summary>
    [IgnoreMember]
    [ScriptBind("create_context", Via = nameof(ScriptCreateContext))]
    public static EnhancedInputMappingContext CreateContext(EnhancedInputAction navigate, EnhancedInputAction submit,
        EnhancedInputAction cancel, EnhancedInputAction scroll = null)
    {
        var context = EnhancedInputMappingContext.Create("ui");
        context.BlockLowerPriority = true;
        context.DefaultPriority = 100;
        // After a long frame a menu moves one step, not the steps it missed (MissedPulses.Skip).
        PulseTrigger Repeat() => new() { InitialDelaySeconds = 0.4f, IntervalSeconds = 0.1f, MissedPulses = MissedPulses.Skip };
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
        _target.Watch();
        Refresh();
    }

    /// <inheritdoc/>
    public override void _Ready()
    {
        WatchRoot();
        _target.Watch();
        Refresh();
    }

    /// <inheritdoc/>
    public override void _ExitTree()
    {
        StopWaiting();
        Unbind();
        _target.Watch(stop: true);
        WatchRoot(stop: true);
    }

    /// <summary>Starts or stops listening to match the adapter's state (called on every change).</summary>
    [IgnoreMember]
    public void Refresh()
    {
        if (!IsInstanceValid(this)) return;
        var user = IsInsideTree() && _active && _root != null && IsInstanceValid(_root) && _root.IsVisibleInTree() ? TargetUser : null;
        if (user != _bound || (_bound != null && !_bound.IsOpen)) Unbind();
        if (user == null || !user.IsOpen)
        {
            UpdateProcessing();
            return;
        }
        if (_bound == null)
        {
            _bound = user;
            Subscribe();
            Reopened();
        }
        if (_context != null && (_hold == null || !_hold.IsActive))
        {
            _hold = user.PushContext(_context, _contextPriority, new ContextOptions { IgnoreHeldSourcesUntilReleased = true });
            _heldPriority = _contextPriority;
        }
        UpdateProcessing();
    }

    [IgnoreMember]
    private void Subscribe()
    {
        var user = _bound;
        if (Accepts(_navigate, nameof(Navigate))) _onNavigate = user.On(_navigate, ActionEvents.Triggered, OnNavigate);
        if (_submit != null) _onSubmit = user.On(_submit, ActionEvents.Triggered, OnSubmit);
        if (_cancel != null) _onCancel = user.On(_cancel, ActionEvents.Triggered, OnCancel);
    }

    [IgnoreMember]
    private void Unsubscribe()
    {
        _onNavigate?.Dispose();
        _onSubmit?.Dispose();
        _onCancel?.Dispose();
        _onNavigate = _onSubmit = _onCancel = null;
    }

    // A changed action: the subscriptions follow it at once, the held context is kept.
    private void SetAction(ref EnhancedInputAction field, EnhancedInputAction value)
    {
        if (field == value) return;
        field = value;
        if (_bound != null)
        {
            Unsubscribe();
            if (_bound.IsOpen) Subscribe();
        }
        Refresh();
    }

    // Navigate needs a vector, Scroll a value with a size: another kind is refused, once per assignment, with an error.
    [IgnoreMember]
    private bool Accepts(EnhancedInputAction action, string role)
    {
        if (action == null) return false;
        var kind = action.ValueKind;
        bool ok = role == nameof(Navigate)
            ? kind is ActionValueKind.Axis2D or ActionValueKind.Axis3D
            : kind is ActionValueKind.Axis1D or ActionValueKind.Axis2D or ActionValueKind.Axis3D;
        if (!ok && !ReferenceEquals(_refused, action))
        {
            _refused = action;
            GD.PushError($"[GodotEnhancedInput] InputUIAdapter {Name}: {role} needs {(role == nameof(Navigate) ? "a 2D" : "an axis or 2D")} action; '{action.Name}' is {kind}. It is ignored.");
        }
        return ok;
    }

    [IgnoreMember]
    private EnhancedInputAction _refused;

    [IgnoreMember]
    private void Unbind()
    {
        Unsubscribe();
        ReleaseContext();
        _bound = null;
        _scrollCarry = Vector2.Zero;
        _scrolling = null;
        if (!_rememberFocus) _focused = null;
        ShowHighlight(null);
    }

    // Listening again (the menu reopened): the remembered focus comes back, drawn and, by default, with GUI focus.
    // The root's visibility_changed comes before its children see themselves visible: a control not visible yet is
    // given its focus back when it is (later in the same change).
    [IgnoreMember]
    private void Reopened()
    {
        var kept = _focused;
        if (kept == null || !IsInstanceValid(kept) || !InRoot(kept)) return;
        if (kept.IsVisibleInTree()) GiveBack(kept);
        else if (_waitingToShow != kept)
        {
            // One wait at a time, however often the menu opens while the control itself is hidden.
            StopWaiting();
            _waitingToShow = kept;
            _onWaitingShown = Callable.From(OnWaitingShown);
            kept.Connect(CanvasItem.SignalName.VisibilityChanged, _onWaitingShown, (uint)ConnectFlags.OneShot);
        }
    }

    [IgnoreMember]
    private Control _waitingToShow;
    [IgnoreMember]
    private Callable _onWaitingShown;

    [IgnoreMember]
    private void OnWaitingShown()
    {
        var kept = _waitingToShow;
        _waitingToShow = null;
        if (kept != null) GiveBack(kept);
    }

    [IgnoreMember]
    private void StopWaiting()
    {
        if (_waitingToShow != null && IsInstanceValid(_waitingToShow) && _waitingToShow.IsConnected(CanvasItem.SignalName.VisibilityChanged, _onWaitingShown))
            _waitingToShow.Disconnect(CanvasItem.SignalName.VisibilityChanged, _onWaitingShown);
        _waitingToShow = null;
    }

    [IgnoreMember]
    private void GiveBack(Control kept)
    {
        if (!IsInstanceValid(this) || _bound == null || _focused != kept || !CanFocus(kept)) return;
        if (GrabGuiFocus && kept.IsInsideTree() && kept.GetViewport()?.GuiGetFocusOwner() != kept) kept.GrabFocus();
        ShowHighlight(kept);
    }

    // _Process runs while there is a scroll action to apply or a highlight to keep over a moving control.
    [IgnoreMember]
    private void UpdateProcessing() => SetProcess(_bound != null && (_scroll != null || Highlight != null));

    [IgnoreMember]
    private void ReleaseContext()
    {
        _hold?.Dispose();
        _hold = null;
    }

    [IgnoreMember]
    private void OnUserCreated(InputUser user) => Refresh();

    [IgnoreMember]
    private void WatchRoot(bool stop = false)
    {
        var root = stop ? null : (_focusRootPath != null && !_focusRootPath.IsEmpty ? GetNodeOrNull<Control>(_focusRootPath) : GetParent() as Control);
        if (root != _watchedRoot)
        {
            if (_watchedRoot != null && IsInstanceValid(_watchedRoot)) _watchedRoot.VisibilityChanged -= Refresh;
            _watchedRoot = root;
            if (root != null) root.VisibilityChanged += Refresh;
        }
        _root = root;
        if (_focused != null && !InRoot(_focused)) _focused = null;   // another root: the old focus is not one of its controls
        var viewport = stop || root == null ? null : root.GetViewport();
        if (viewport == _watchedViewport) return;
        if (_watchedViewport != null && IsInstanceValid(_watchedViewport)) _watchedViewport.GuiFocusChanged -= OnGuiFocusChanged;
        _watchedViewport = viewport;
        if (viewport != null) viewport.GuiFocusChanged += OnGuiFocusChanged;
    }

    // A click (or Godot's own navigation) moved GUI focus inside the root: the adapter follows it.
    [IgnoreMember]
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
        // Navigate takes a 2D or 3D action (Accepts): its first two axes, read raw (AsVector2 refuses a 3D value).
        var v = new Vector2(e.Value.Raw.X, e.Value.Raw.Y);
        if (v == Vector2.Zero) return;
        var side = Mathf.Abs(v.X) > Mathf.Abs(v.Y) ? (v.X > 0 ? Side.Right : Side.Left) : (v.Y > 0 ? Side.Bottom : Side.Top);
        MoveFocus(side);
    }

    private void OnSubmit(ActionEventArgs e)
    {
        var control = Focused;
        if (control == null)
        {
            // Nothing, or a control that was hidden or freed since: focus comes back to the menu, nothing is pressed.
            if (_focused != null) MoveFocus(Side.Bottom);
            return;
        }
        if (control is BaseButton button)
        {
            if (button.Disabled) return;
            Activate(button);
            // A handler may have freed the button, the menu or the adapter: nothing more then.
            if (!IsInstanceValid(this) || !IsInstanceValid(control)) return;
        }
        EmitSignal(SignalName.Submitted, control);
    }

    // As a click with the mouse does (BaseButton's own action, in its order): a toggle button flips, which unpresses the
    // rest of its group, raises the group's pressed and then toggled (the ButtonPressed setter does all three). A pressed
    // button of a group that does not allow unpressing stays pressed, and still raises the group's pressed and
    // toggled(true). Then the button's _pressed and pressed.
    [IgnoreMember]
    private static void Activate(BaseButton button)
    {
        if (button.ToggleMode)
        {
            var group = button.ButtonGroup;
            if (button.ButtonPressed && group != null && !group.AllowUnpress)
            {
                group.EmitSignal(ButtonGroup.SignalName.Pressed, button);
                if (IsInstanceValid(button)) button.EmitSignal(BaseButton.SignalName.Toggled, true);
            }
            else button.ButtonPressed = !button.ButtonPressed;
            if (!IsInstanceValid(button)) return;
        }
        // The button's own _pressed: a GDScript override through Godot, a C# one (or the empty base) directly.
        if (button.HasMethod(BaseButton.MethodName._Pressed)) button.Call(BaseButton.MethodName._Pressed);
        else button._Pressed();
        if (IsInstanceValid(button)) button.EmitSignal(BaseButton.SignalName.Pressed);
    }

    private void OnCancel(ActionEventArgs e) => EmitSignal(SignalName.Canceled);

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (_bound == null || !_bound.IsOpen) return;
        if (Highlight != null && IsInstanceValid(Highlight))
        {
            // Shown over a control that can have focus, hidden while there is none (hidden, freed, left the root).
            var focused = Focused;
            if (Highlight.Visible != (focused != null)) Highlight.Visible = focused != null;
            if (focused != null) PlaceHighlight(focused);
        }
        if (_scroll != null) ScrollBy(delta);
    }

    // Once per rendered frame, while the action is triggered (as its triggers decide: a hold, a chord, a blocker gate
    // it): its value as it is now, for the frame's time. Fractions of a pixel carry over.
    [IgnoreMember]
    private void ScrollBy(double delta)
    {
        if (!Accepts(_scroll, nameof(Scroll))) return;
        if (!_bound.IsTriggered(_scroll))
        {
            _scrollCarry = Vector2.Zero;
            _scrolling = null;
            return;
        }
        var value = _bound.Read(_scroll);
        // An axis scrolls vertically; a 2D or 3D action by its first two axes (read raw: AsVector2 refuses a 3D value).
        var v = value.Kind == ActionValueKind.Axis1D ? new Vector2(0f, value.Raw.X) : new Vector2(value.Raw.X, value.Raw.Y);
        var container = v == Vector2.Zero ? null : ScrollContainerFor(Focused);
        if (container != _scrolling || container == null) _scrollCarry = Vector2.Zero;
        _scrolling = container;
        if (container == null || delta <= 0) return;
        var by = v * ScrollSpeed * (float)delta + _scrollCarry;
        int x = (int)by.X, y = (int)by.Y;   // toward zero: what is left carries
        _scrollCarry = new Vector2(by.X - x, by.Y - y);
        if (x != 0) container.ScrollHorizontal += x;
        if (y != 0) container.ScrollVertical += y;
    }

    /// <summary>
    /// Moves the adapter's focus one step toward <paramref name="side"/> within the root (Godot's focus neighbors and
    /// layout decide which control). With nothing focused yet, focuses the root's first focusable control. False when
    /// focus did not move, and for a value that is not one of Godot's four sides (an error is reported; focus stays).
    /// </summary>
    [IgnoreMember]
    [ScriptBind("move_focus", Via = nameof(ScriptMoveFocus))]
    public bool MoveFocus(Side side)
    {
        // Godot's focus search reads a control's neighbors by the side as an index: another value would reach an engine
        // index error, so it is refused first, reported as that error was.
        if (!IsSide(side))
        {
            GD.PushError($"[GodotEnhancedInput] MoveFocus: no side {(long)side}.");
            return false;
        }
        if (_root == null || !IsInstanceValid(_root)) return false;
        var from = Focused;
        var to = from == null ? FirstFocusable(_root) : NextFocusable(from, side);
        if (to == null || to == from) return false;
        SetFocus(to, grab: GrabGuiFocus);
        return true;
    }

    // One of Godot's four sides (left, top, right, bottom): the values MoveFocus and move_focus take.
    [IgnoreMember]
    private static bool IsSide(Side side) => side is Side.Left or Side.Top or Side.Right or Side.Bottom;

    // move_focus: MoveFocus, with an error for a number that is not a side (the script boundary reports what it refuses).
    [IgnoreMember]
    private bool ScriptMoveFocus(long side, string method)
    {
        if (!ScriptArguments.Enum(side, method, nameof(side), out Side to)) return false;
        if (IsSide(to)) return MoveFocus(to);
        GD.PushError($"[GodotEnhancedInput] {method}: no side {side}.");
        return false;
    }

    /// <summary>
    /// Focuses a control of the root (null: none). False when it is not one of the root's, or cannot have focus
    /// (hidden, or not taking keyboard focus). A disabled button may be focused this way; navigation skips it.
    /// </summary>
    [IgnoreMember]
    public bool FocusControl(Control control)
    {
        if (control != null && !CanFocus(control)) return false;
        SetFocus(control, grab: GrabGuiFocus && control != null);
        return true;
    }

    [IgnoreMember]
    private void SetFocus(Control control, bool grab)
    {
        _focused = control;
        if (grab && control != null && control.IsInsideTree()) control.GrabFocus();
        ShowHighlight(control);
        EmitSignal(SignalName.FocusChanged, control);
    }

    [IgnoreMember]
    private void ShowHighlight(Control control)
    {
        if (Highlight == null || !IsInstanceValid(Highlight)) return;
        Highlight.Visible = control != null;
        if (control != null) PlaceHighlight(control);
    }

    // Over the control as it is now: also after it moved, was resized or scrolled (checked every frame).
    [IgnoreMember]
    private void PlaceHighlight(Control control)
    {
        if (!IsInstanceValid(Highlight)) return;
        if (Highlight.GlobalPosition != control.GlobalPosition) Highlight.GlobalPosition = control.GlobalPosition;
        if (Highlight.Size != control.Size) Highlight.Size = control.Size;
    }

    [IgnoreMember]
    private bool InRoot(Control control) => _root != null && IsInstanceValid(_root) && control != null && IsInstanceValid(control) && (control == _root || _root.IsAncestorOf(control));

    // Can hold the adapter's focus: one of the root's, visible, taking keyboard focus.
    [IgnoreMember]
    private bool CanFocus(Control control)
        => control != null && IsInstanceValid(control) && InRoot(control) && control.IsVisibleInTree() && control.FocusMode == Control.FocusModeEnum.All;

    // Navigation lands only where a press would do something: not on a disabled button.
    [IgnoreMember]
    private bool CanLand(Control control) => CanFocus(control) && control is not BaseButton { Disabled: true };

    // Godot's neighbor toward the side; past controls navigation skips, at most once each (neighbors can loop).
    [IgnoreMember]
    private Control NextFocusable(Control from, Side side)
    {
        var seen = new System.Collections.Generic.HashSet<Control> { from };
        for (var next = from.FindValidFocusNeighbor(side); next != null && seen.Add(next); next = next.FindValidFocusNeighbor(side))
            if (CanLand(next)) return next;
        return null;
    }

    [IgnoreMember]
    private Control FirstFocusable(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is Control c && CanLand(c)) return c;
            if (FirstFocusable(child) is { } inner) return inner;
        }
        return null;
    }

    [IgnoreMember]
    private ScrollContainer ScrollContainerFor(Control focused)
    {
        for (Node n = focused; n != null && (n == _root || InRootNode(n)); n = n.GetParent())
            if (n is ScrollContainer s) return s;
        return _root == null ? null : FirstScrollContainer(_root);
    }

    [IgnoreMember]
    private bool InRootNode(Node n) => _root != null && _root.IsAncestorOf(n);

    [IgnoreMember]
    private static ScrollContainer FirstScrollContainer(Node node)
    {
        if (node is ScrollContainer s) return s;
        foreach (var child in node.GetChildren())
            if (FirstScrollContainer(child) is { } found) return found;
        return null;
    }

    // create_context: the actions as resources (each may be null); scripts call the static through an adapter.
    [IgnoreMember]
    private EnhancedInputMappingContext ScriptCreateContext(EnhancedInputAction navigate, EnhancedInputAction submit, EnhancedInputAction cancel,
        EnhancedInputAction scroll, string method) => CreateContext(navigate, submit, cancel, scroll);
}
