using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Base for on-screen controls. Follows fingers that start inside the control (and, optionally, the
/// left mouse button for testing on desktop), writes to a named virtual control of a user (the
/// <see cref="InputUserNode"/> that <see cref="UserNode"/> points to, or <see cref="User"/> set in code), and
/// marks the events it uses as handled so they do not also act as gameplay touches or clicks. Bind
/// the control's name with an <see cref="InputSource"/> of kind <see cref="SourceKind.Virtual"/>.
/// </summary>
[Tool]
[GlobalClass]
public abstract partial class TouchControl : Control
{
    /// <summary>Pointer id used for the mouse.</summary>
    public const int MousePointer = -100;

    private NodePath _userNode = new();
    private UserRef _user;
    private UserRef _writer;

    /// <summary>
    /// The <see cref="InputUserNode"/> whose user this control writes to (when <see cref="User"/> is not set). Changed
    /// while pressed, what the control held is cut off on the old user (<see cref="InputEndReason.DeviceReassigned"/>).
    /// </summary>
    [Export]
    public NodePath UserNode
    {
        get => _userNode;
        set
        {
            CutOff(InputEndReason.DeviceReassigned);
            _userNode = value ?? new NodePath();
        }
    }

    /// <summary>The virtual control name this control writes, e.g. "touch_move".</summary>
    [Export] public string ControlName { get; set; } = string.Empty;

    /// <summary>Also react to the left mouse button (real mouse only, not touch-emulated clicks).</summary>
    [Export] public bool AcceptMouse { get; set; } = true;

    /// <summary>When the control is shown.</summary>
    [Export] public TouchControlVisibility Visibility { get; set; } = TouchControlVisibility.Always;

    /// <summary>
    /// The user to write to, set in code; wins over <see cref="UserNode"/> (split screen, a joined user). Changed while
    /// pressed, what the control held is cut off on the old user (<see cref="InputEndReason.DeviceReassigned"/>).
    /// </summary>
    public InputUser User
    {
        get => _user.Get();
        set
        {
            var kept = UserRef.Of(value);   // by its id: a disposed handle does not lose the user
            if (kept.Same(_user)) return;
            CutOff(InputEndReason.DeviceReassigned);
            _user = kept;
        }
    }

    /// <summary>Pointers (finger indices, or <see cref="MousePointer"/>) this control is following.</summary>
    protected readonly HashSet<int> Pointers = new();

    /// <summary>The open user written to (<see cref="User"/>, else <see cref="UserNode"/>'s), or null: there is no default user.</summary>
    public InputUser TargetUser => InputUserNode.Resolve(this, _user, UserNode);

    /// <summary>
    /// The user a press writes to: the target when the first pointer went down, kept until the last is up, so a press,
    /// its moves and its release reach the same user. Null when that user closed (its input went with it).
    /// </summary>
    protected InputUser Writer => _writer.Get();

    /// <summary>The virtual controls this control writes (cut off together); <see cref="ControlName"/> by default.</summary>
    protected virtual IEnumerable<string> WrittenControls
    {
        get { if (!string.IsNullOrEmpty(ControlName)) yield return ControlName; }
    }

    // Ends a press that will not be released where it started: its pointers are let go without writing, and what the
    // control held on its user is cut off, never released. A control it holds through a handle is cut off for this
    // control only: another control holding the same name goes on.
    private void CutOff(InputEndReason reason)
    {
        if (Pointers.Count == 0) return;
        var writer = Writer;
        _writer = default;   // the pointers' ends write nowhere
        ReleaseAll();
        // This press's own holds are canceled first; then the names it wrote without a handle (a drag's deltas), as they
        // were when it began, so a control renamed while pressed does not cut off another control's name.
        foreach (var hold in _holds.Values) hold.Cancel(reason);
        foreach (var name in _pressNames ?? System.Array.Empty<string>())
            if (!_holds.ContainsKey(name)) writer?.CancelVirtualControl(name, reason);
        _holds.Clear();
        _pressNames = null;
    }

    // The virtual controls a press writes, as they were when its first pointer went down.
    private string[] _pressNames;

    // This control's holds on virtual controls, by name.
    private readonly Dictionary<string, VirtualControlHandle> _holds = new();

    /// <summary>
    /// Holds a virtual control at <paramref name="value"/> on <see cref="Writer"/>, through a handle of this control's own
    /// (<see cref="InputUser.HoldVirtualControl(string, Vector4)"/>): controls sharing a name each hold it, and one letting go
    /// does not release the others. Changes the value when the control already holds it.
    /// </summary>
    protected void HoldControl(string name, Vector4 value)
    {
        if (string.IsNullOrEmpty(name)) return;
        if (_holds.TryGetValue(name, out var hold) && hold.SetValue(value)) return;
        var writer = Writer;
        if (writer == null)
        {
            _holds.Remove(name);
            return;
        }
        _holds[name] = writer.HoldVirtualControl(name, value);
    }

    /// <summary>
    /// Lets go of a virtual control <see cref="HoldControl"/> holds: it gives what other contributors hold, or zero (a
    /// release). While the control is being cut off, this does nothing: the cut-off cancels the hold instead.
    /// </summary>
    protected void LetGoControl(string name)
    {
        if (string.IsNullOrEmpty(name) || Writer == null || !_holds.Remove(name, out var hold)) return;
        hold.Release();
    }

    /// <summary>Keep the control inside the screen's safe area (notches, rounded corners, system bars). On by default.</summary>
    [Export] public bool KeepInSafeArea { get; set; } = true;

    /// <summary>
    /// While true, the control does not act; a <see cref="TouchLayoutRoot"/> in edit mode moves it instead. Turned on
    /// while pressed, what the control held is cut off (<see cref="InputEndReason.Cleared"/>): its release would never come.
    /// </summary>
    public bool Editing
    {
        get => _editing;
        set
        {
            if (value && !_editing) CutOff(InputEndReason.Cleared);
            _editing = value;
        }
    }

    private bool _editing;

    /// <summary>Overrides the safe area, in viewport pixels (tests, custom layouts).</summary>
    public Rect2? SafeAreaOverride { get; set; }

    /// <inheritdoc/>
    public override void _Ready()
    {
        // Input is read in _Input, not through the GUI, so several fingers work at once.
        MouseFilter = MouseFilterEnum.Ignore;
        if (!Engine.IsEditorHint() && Visibility == TouchControlVisibility.TouchscreenOnly && !DisplayServer.IsTouchscreenAvailable())
            Hide();
        if (!Engine.IsEditorHint() && KeepInSafeArea) CallDeferred(MethodName.FitToSafeArea);
    }

    /// <summary>The safe area in viewport pixels (the whole viewport when the platform reports none; empty out of the tree).</summary>
    public Rect2 GetSafeArea()
    {
        if (SafeAreaOverride.HasValue) return SafeAreaOverride.Value;
        if (!IsInsideTree()) return default;   // no viewport yet: an empty area, which FitToSafeArea leaves alone
        var viewport = GetViewportRect();
        if (Engine.IsEditorHint()) return viewport;
        var safe = DisplayServer.GetDisplaySafeArea();
        var screen = DisplayServer.ScreenGetSize();
        if (safe.Size.X <= 0 || safe.Size.Y <= 0 || screen.X <= 0 || screen.Y <= 0) return viewport;
        // Screen pixels → viewport pixels (stretch modes scale the viewport).
        var scale = viewport.Size / new Vector2(screen.X, screen.Y);
        return new Rect2(new Vector2(safe.Position.X, safe.Position.Y) * scale, new Vector2(safe.Size.X, safe.Size.Y) * scale).Intersection(viewport);
    }

    /// <summary>Moves (and if needed shrinks) the control so it lies inside the safe area.</summary>
    public void FitToSafeArea()
    {
        var safe = GetSafeArea();
        if (safe.Size.X <= 0 || safe.Size.Y <= 0) return;
        var rect = GetGlobalRect();
        var size = new Vector2(Mathf.Min(rect.Size.X, safe.Size.X), Mathf.Min(rect.Size.Y, safe.Size.Y));
        var position = new Vector2(
            Mathf.Clamp(rect.Position.X, safe.Position.X, safe.End.X - size.X),
            Mathf.Clamp(rect.Position.Y, safe.Position.Y, safe.End.Y - size.Y));
        if (size != rect.Size) Size = size;
        if (position != rect.Position) GlobalPosition = position;
    }

    /// <inheritdoc/>
    public override void _Input(InputEvent @event)
    {
        if (Engine.IsEditorHint()) return;
        if (HandlePointerEvent(@event)) GetViewport().SetInputAsHandled();
    }

    /// <inheritdoc/>
    public override void _Notification(int what)
    {
        // Hidden, removed, or the app lost focus / was suspended: fingers may never send their release. None of these is
        // a release: what the control held is cut off.
        if (what == NotificationVisibilityChanged && !IsVisibleInTree() || what == NotificationExitTree)
            CutOff(InputEndReason.Cleared);
        else if (what == NotificationApplicationFocusOut || what == NotificationWMWindowFocusOut || what == NotificationApplicationPaused)
        {
            // Fingers lost to focus loss or suspension were not lifted: cut the control off, do not release it.
            CutOff(what == NotificationApplicationPaused ? InputEndReason.ApplicationSuspended : InputEndReason.FocusLost);
        }
    }

    /// <summary>
    /// Processes a touch or mouse event (positions in viewport pixels). Returns true when the control
    /// used it. Called from <c>_Input</c>; public so tests and custom routing can drive it.
    /// </summary>
    public bool HandlePointerEvent(InputEvent @event)
    {
        if (!IsVisibleInTree() || Editing) return false;

        switch (@event)
        {
            case InputEventScreenTouch { Canceled: true } touch:
                return CancelPointer(touch.Index, InputEndReason.SystemCanceled);   // the system took the contact away
            case InputEventScreenTouch touch:
                return Pointer(touch.Index, touch.Position, touch.Pressed, isPress: true, Vector2.Zero);
            case InputEventScreenDrag drag:
                return Pointer(drag.Index, drag.Position, true, isPress: false, drag.Relative);
            case InputEventMouseButton mouse when AcceptMouse && mouse.ButtonIndex == MouseButton.Left && mouse.Device != InputEvent.DeviceIdEmulation:
                return Pointer(MousePointer, mouse.Position, mouse.Pressed, isPress: true, Vector2.Zero);
            case InputEventMouseMotion motion when AcceptMouse && motion.Device != InputEvent.DeviceIdEmulation:
                return Pointer(MousePointer, motion.Position, true, isPress: false, motion.Relative);
        }
        return false;
    }

    private bool Pointer(int id, Vector2 viewportPosition, bool down, bool isPress, Vector2 relative)
    {
        var local = GetGlobalTransformWithCanvas().AffineInverse() * viewportPosition;
        bool following = Pointers.Contains(id);

        if (isPress && down)
        {
            if (following || !new Rect2(Vector2.Zero, Size).HasPoint(local)) return following;
            if (Pointers.Count == 0)
            {
                _writer = UserRef.Of(TargetUser);   // the press's user, until its last pointer is up
                _pressNames = System.Linq.Enumerable.ToArray(WrittenControls);
            }
            if (!OnPointerDown(id, local))
            {
                if (Pointers.Count == 0) _writer = default;
                return false;
            }
            Pointers.Add(id);
            QueueRedraw();
            return true;
        }

        if (!following) return false;

        if (isPress)
        {
            Pointers.Remove(id);
            OnPointerUp(id);
            if (Pointers.Count == 0)
            {
                LetGoLeftovers();
                _writer = default;
            }
        }
        else
        {
            OnPointerMove(id, local, relative);
        }
        QueueRedraw();
        return true;
    }

    // A contact the system canceled: never a release. The last one held cuts the control off; one of several is let go
    // without a write (the others still hold the control).
    private bool CancelPointer(int id, InputEndReason reason)
    {
        if (!Pointers.Contains(id)) return false;
        if (Pointers.Count == 1)
        {
            CutOff(reason);
            return true;
        }
        var writer = _writer;
        _writer = default;   // this pointer's end writes nothing
        Pointers.Remove(id);
        OnPointerUp(id);
        _writer = writer;
        QueueRedraw();
        return true;
    }

    /// <summary>Stops following every pointer (as if they were all released).</summary>
    public void ReleaseAll()
    {
        if (Pointers.Count == 0) return;
        foreach (var id in new List<int>(Pointers))
        {
            Pointers.Remove(id);
            OnPointerUp(id);
        }
        LetGoLeftovers();
        _writer = default;
        QueueRedraw();
    }

    // The press is over: whatever the control still holds is let go (a hold a subclass kept under a name it no longer
    // lets go of, say), so no press stays stuck. During a cut-off this does nothing: the cut-off cancels the holds.
    private void LetGoLeftovers()
    {
        if (_holds.Count == 0 || Writer == null) return;
        foreach (var hold in _holds.Values) hold.Release();
        _holds.Clear();
    }

    /// <summary>A pointer touched down inside the control. Return false to ignore it.</summary>
    protected abstract bool OnPointerDown(int pointer, Vector2 localPosition);

    /// <summary>A followed pointer moved.</summary>
    protected virtual void OnPointerMove(int pointer, Vector2 localPosition, Vector2 relative) { }

    /// <summary>A followed pointer was released.</summary>
    protected abstract void OnPointerUp(int pointer);

    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    /// <summary>GDScript: the user set in code (<see cref="User"/>), or null.</summary>
    public InputUser get_user() => User;

    /// <summary>GDScript: the open user the node uses now (<see cref="TargetUser"/>: <see cref="User"/>, else the user node's), or null.</summary>
    public InputUser get_target_user() => TargetUser;

    /// <summary>GDScript: sets the user to write to (null: the <see cref="UserNode"/>'s).</summary>
    public void set_user(InputUser user) => User = user;

    /// <summary>GDScript: processes a touch or mouse event, true when the control used it (<see cref="HandlePointerEvent"/>).</summary>
    public bool handle_pointer_event(InputEvent @event) => HandlePointerEvent(@event);

    /// <summary>GDScript: stops following every pointer, as if all were released (<see cref="ReleaseAll"/>).</summary>
    public void release_all() => ReleaseAll();

    /// <summary>GDScript: the safe area in viewport pixels (<see cref="GetSafeArea"/>).</summary>
    public Rect2 get_safe_area() => GetSafeArea();

    /// <summary>GDScript: moves (and if needed shrinks) the control into the safe area (<see cref="FitToSafeArea"/>).</summary>
    public void fit_to_safe_area() => FitToSafeArea();

    /// <summary>GDScript: the safe area override, a Rect2, or null when unset (<see cref="SafeAreaOverride"/>).</summary>
    public Variant get_safe_area_override() => SafeAreaOverride is { } area ? Variant.From(area) : default;

    /// <summary>
    /// GDScript: overrides the safe area with a Rect2 in viewport pixels, or null to unset it
    /// (<see cref="SafeAreaOverride"/>). False, with an error, for anything else.
    /// </summary>
    public bool set_safe_area_override(Variant area)
    {
        switch (area.VariantType)
        {
            case Variant.Type.Nil: SafeAreaOverride = null; return true;
            case Variant.Type.Rect2: SafeAreaOverride = area.AsRect2(); return true;
            case Variant.Type.Rect2I: SafeAreaOverride = (Rect2)area.AsRect2I(); return true;
        }
        GD.PushError($"[GodotEnhancedInput] set_safe_area_override: expected a Rect2 or null, got {area.VariantType}.");
        return false;
    }

    /// <summary>GDScript: whether the control is being edited and does not act (<see cref="Editing"/>).</summary>
    public bool is_editing() => Editing;

    /// <summary>GDScript: sets whether the control is being edited (<see cref="Editing"/>).</summary>
    public void set_editing(bool editing) => Editing = editing;
}
