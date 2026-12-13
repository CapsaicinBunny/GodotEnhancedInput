using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>How a <see cref="DeviceVisualizer"/> draws its device.</summary>
public enum DeviceView
{
    /// <summary>Chosen from the device: its layout and role (a gamepad, a wheel, a flight stick, else generic).</summary>
    Auto,
    /// <summary>A controller silhouette with sticks, triggers, face, shoulder, menu and d-pad buttons (and a touchpad and back buttons when its layout has them).</summary>
    Gamepad,
    /// <summary>A steering wheel's angle, pedals and buttons.</summary>
    Wheel,
    /// <summary>A flight stick: the stick, twist, throttle, hat and buttons.</summary>
    Flight,
    /// <summary>Every axis as a bar and every button as a light: for any joypad.</summary>
    Generic,
    /// <summary>The keys held now (and the most held at once), the mouse buttons, movement and wheel.</summary>
    KeyboardMouse,
    /// <summary>The fingers on the screen.</summary>
    Touch,
    /// <summary>A pen's pressure, tilt, eraser and whether it touches or hovers.</summary>
    Pen,
    /// <summary>A single Joy-Con held sideways: its stick, four buttons and SL / SR.</summary>
    JoyCon,
    /// <summary>A pointer remote with its nunchuk: d-pad, A, B, 1, 2, −, HOME, + and the nunchuk's stick, C and Z.</summary>
    Remote,
    /// <summary>A handheld: a screen between sticks, d-pad and face buttons (and trackpads when it has them).</summary>
    Handheld,
    /// <summary>A small handheld with a screen, d-pad, A, B and a crank.</summary>
    Playdate,
    /// <summary>A pair of XR controllers: stick, two buttons, trigger and grip each.</summary>
    XR,
    /// <summary>An arcade stick: a ball-top lever and eight buttons.</summary>
    Arcade,
}

/// <summary>
/// Draws a device live, from what its layout describes (<see cref="InputDeviceLayout"/>): a gamepad silhouette
/// whose sticks, triggers and buttons follow the hardware (with the face buttons labelled in the pad's own style,
/// and a touchpad and back buttons only when it has them), a wheel with its pedals, a flight stick with twist,
/// throttle and hat, a generic view of every axis and button for anything else, the keyboard and mouse (with a
/// rollover count), touches and a pen; also single Joy-Cons, a remote with nunchuk, handhelds, an arcade stick and XR
/// controllers. With no joypad, a <see cref="Model"/> from <see cref="DeviceCatalog"/> is drawn at rest (a preview of
/// hardware that is not connected). It also measures each stick of a joypad (<see cref="LeftStick"/>,
/// <see cref="RightStick"/>: drift, noise, estimated resolution, circularity). For the editor's Devices tab and
/// for a game's own diagnostics screen.
/// </summary>
[Tool]
[GlobalClass]
public partial class DeviceVisualizer : Control
{
    /// <summary>The joypad shown (its index), or −1 for the keyboard and mouse, touch or pen (see <see cref="View"/>).</summary>
    [Export]
    public int Joypad
    {
        get => _joypad;
        set
        {
            if (_joypad == value) return;
            _joypad = value;
            ResetMeasurements();
            _layout = null;
            QueueRedraw();
        }
    }
    [IgnoreMember]
    private int _joypad = -1;

    /// <summary>
    /// A model drawn when no joypad is shown (<see cref="Joypad"/> −1): its layout, prompt style and features, at rest —
    /// a preview of hardware that is not connected. Null: the keyboard and mouse, touch or pen view.
    /// </summary>
    public DeviceModel Model
    {
        get => _model;
        set
        {
            if (_model == value) return;
            _model = value;
            _layout = null;
            QueueRedraw();
        }
    }
    private DeviceModel _model;

    /// <summary>The colour a controller's light bar is drawn in (set it to the colour last sent to the pad).</summary>
    public Color LightColor { get; set; } = new(0.34f, 0.55f, 0.96f);

    /// <summary>How to draw the device.</summary>
    [Export]
    public DeviceView View
    {
        get => _view;
        set
        {
            _view = value;
            QueueRedraw();
        }
    }
    [IgnoreMember]
    private DeviceView _view = DeviceView.Auto;

    /// <summary>The measurements of the joypad's left stick (from its events).</summary>
    public StickAnalyzer LeftStick { get; } = new();

    /// <summary>The measurements of the joypad's right stick (from its events).</summary>
    public StickAnalyzer RightStick { get; } = new();

    /// <summary>The most keys held at once (a rollover test: hold as many as the keyboard reports).</summary>
    public int MostKeysHeld { get; private set; }

    /// <summary>The keys held now.</summary>
    public IReadOnlyCollection<Key> KeysHeld => _keys;

    private readonly SortedSet<Key> _keys = new();
    private readonly HashSet<int> _seenAxes = new();
    [IgnoreMember]
    private int _highestButton = -1;
    [IgnoreMember]
    private Vector2 _left, _right, _mouseMotion;
    [IgnoreMember]
    private double _mouseMotionAge = 99, _wheelAge = 99;
    [IgnoreMember]
    private Vector2 _mouseVelocity;
    [IgnoreMember]
    private int _wheelTicks;
    private readonly Dictionary<int, Vector2> _touches = new();
    [IgnoreMember]
    private float _pressure;
    [IgnoreMember]
    private Vector2 _tilt;
    [IgnoreMember]
    private bool _eraser, _penSeen, _penTouching;
    [IgnoreMember]
    private double _penAge = 99;
    private InputDeviceLayout _layout;

    /// <summary>Creates the visualizer.</summary>
    public DeviceVisualizer()
    {
        CustomMinimumSize = new Vector2(380, 250);
        ClipContents = true;
    }

    /// <summary>Forgets the stick measurements, the axes and buttons seen and the most keys held.</summary>
    public void ResetMeasurements()
    {
        LeftStick.Clear();
        RightStick.Clear();
        _seenAxes.Clear();
        _highestButton = -1;
        MostKeysHeld = _keys.Count;
        _left = _right = Vector2.Zero;
    }

    /// <summary>The view used for the device now (<see cref="View"/>, or the one <see cref="DeviceView.Auto"/> picks).</summary>
    public DeviceView EffectiveView()
    {
        if (_view != DeviceView.Auto) return _view;
        if (_joypad < 0) return _model?.View ?? DeviceView.KeyboardMouse;
        if (!Input.GetConnectedJoypads().Contains(_joypad)) return DeviceView.Generic;
        switch (ControllerDetection.Detect(_joypad))
        {
            case ControllerFamily.JoyConLeft or ControllerFamily.JoyConRight: return DeviceView.JoyCon;
            case ControllerFamily.SteamDeck: return DeviceView.Handheld;
        }
        var role = InputDeviceInfo.GuessJoypadRole(Input.GetJoyName(_joypad));
        return role switch
        {
            DeviceRole.Wheel or DeviceRole.Pedals => DeviceView.Wheel,
            DeviceRole.FlightStick or DeviceRole.Throttle => DeviceView.Flight,
            // A pad Godot maps to the standard layout gets the silhouette; anything else the generic view.
            _ => Input.IsJoyKnown(_joypad) ? DeviceView.Gamepad : DeviceView.Generic,
        };
    }

    private InputDeviceLayout Layout()
    {
        if (_layout != null) return _layout;
        if (_joypad < 0) return _layout = _model?.Layout;
        try { _layout = DiagnosticsReport.JoypadEntry(_joypad).Layout; }
        catch (Exception) { _layout = InputDeviceLayout.Gamepad(); }
        return _layout;
    }

    [IgnoreMember]
    private bool Has(string path) => Layout()?.FindControl(path) != null;

    /// <summary>Feeds an event (what the visualizer does with the events it receives while visible).</summary>
    public void Observe(InputEvent @event, ulong usec)
    {
        switch (@event)
        {
            case InputEventJoypadMotion m when m.Device == _joypad:
                _seenAxes.Add((int)m.Axis);
                switch (m.Axis)
                {
                    case JoyAxis.LeftX: _left.X = m.AxisValue; LeftStick.Add(_left, usec); break;
                    case JoyAxis.LeftY: _left.Y = m.AxisValue; LeftStick.Add(_left, usec); break;
                    case JoyAxis.RightX: _right.X = m.AxisValue; RightStick.Add(_right, usec); break;
                    case JoyAxis.RightY: _right.Y = m.AxisValue; RightStick.Add(_right, usec); break;
                }
                break;
            case InputEventJoypadButton b when b.Device == _joypad:
                _highestButton = Math.Max(_highestButton, (int)b.ButtonIndex);
                break;
            case InputEventKey k when !k.Echo:
                var key = InputEvents.EffectiveKey(k);
                if (k.Pressed) _keys.Add(key);
                else _keys.Remove(key);
                MostKeysHeld = Math.Max(MostKeysHeld, _keys.Count);
                break;
            case InputEventMouseMotion mm:
                // A mouse dragged with a button held reports pressure 1: a pen shows tilt, the eraser or pressure between 0 and 1.
                if (mm.PenInverted || mm.Tilt != Vector2.Zero || (mm.Pressure > 0f && mm.Pressure < 1f))
                {
                    _penSeen = true;
                    _pressure = mm.Pressure;
                    _tilt = mm.Tilt;
                    _eraser = mm.PenInverted;
                    _penTouching = mm.Pressure > 0f;
                    _penAge = 0;
                }
                else if (_penSeen) _penTouching = false;
                _mouseMotion = mm.Relative;
                _mouseVelocity = mm.Velocity;
                _mouseMotionAge = 0;
                break;
            case InputEventMouseButton mb when mb.Pressed && mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown:
                _wheelTicks += mb.ButtonIndex == MouseButton.WheelUp ? 1 : -1;
                _wheelAge = 0;
                break;
            case InputEventScreenTouch t:
                if (t.Pressed) _touches[t.Index] = t.Position;
                else _touches.Remove(t.Index);
                break;
            case InputEventScreenDrag d:
                _touches[d.Index] = d.Position;
                break;
        }
    }

    /// <inheritdoc/>
    public override void _Input(InputEvent @event)
    {
        if (IsVisibleInTree()) Observe(@event, Time.GetTicksUsec());
    }

    /// <inheritdoc/>
    public override void _Notification(int what)
    {
        // Key releases while unfocused go elsewhere: forget the keys held.
        if (what is (int)NotificationApplicationFocusOut or (int)NotificationWMWindowFocusOut) _keys.Clear();
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        _mouseMotionAge += delta;
        _wheelAge += delta;
        _penAge += delta;
        QueueRedraw();
    }

    // ------------------------------------------------------------------
    //  Drawing helpers
    // ------------------------------------------------------------------

    // The colours it draws with (see Palette): the body, its outline, a control at rest and pressed, text, and a
    // second finger on a touchpad.
    [IgnoreMember]
    private Color Body = new(0.2f, 0.21f, 0.24f);
    [IgnoreMember]
    private Color Edge = new(0.55f, 0.57f, 0.62f);
    [IgnoreMember]
    private Color Off = new(0.12f, 0.12f, 0.14f);
    [IgnoreMember]
    private Color Lit = new(0.3f, 0.62f, 1f);
    [IgnoreMember]
    private Color Text = new(0.85f, 0.85f, 0.85f);
    [IgnoreMember]
    private Color Muted = new(0.6f, 0.6f, 0.62f);
    [IgnoreMember]
    private Color Second = new(0.95f, 0.55f, 0.15f);

    /// <summary>
    /// Draws in a palette's colours (as the editor's diagnostics screens do): the body raised, controls at rest on
    /// the panel colour, pressed ones and stick positions in the accent. Unset: dark defaults.
    /// </summary>
    public DiagnosticsPalette Palette
    {
        set
        {
            if (value == null) return;
            Body = value.Raised;
            Edge = value.Text with { A = value.IsLight ? 0.45f : 0.38f };
            Off = value.Panel;
            Lit = value.Accent;
            Text = value.Text;
            Muted = value.Muted;
            Second = value.Offset;
            QueueRedraw();
        }
    }

    [IgnoreMember]
    private Font _font;
    [IgnoreMember]
    private int _fontSize;
    [IgnoreMember]
    private Vector2 _origin;
    [IgnoreMember]
    private float _scale;

    [IgnoreMember]
    private Vector2 P(float x, float y) => _origin + new Vector2(x, y) * _scale;
    [IgnoreMember]
    private float L(float length) => length * _scale;

    [IgnoreMember]
    private void Label(Vector2 at, string text, Color color, HorizontalAlignment align = HorizontalAlignment.Center, float width = 120f)
    {
        float left = align == HorizontalAlignment.Center ? at.X - width / 2f : align == HorizontalAlignment.Right ? at.X - width : at.X;
        DrawString(_font, new Vector2(left, at.Y), text, align, width, _fontSize, color);
    }

    [IgnoreMember]
    private void Button(Vector2 center, float radius, bool pressed, string label = null)
    {
        DrawCircle(center, radius, pressed ? Lit : Off);
        DrawArc(center, radius, 0, Mathf.Tau, 24, Edge, 1.2f, true);
        if (!string.IsNullOrEmpty(label)) Label(center + new Vector2(0, _fontSize * 0.36f), label, pressed ? Colors.Black : Text, HorizontalAlignment.Center, radius * 4);
    }

    [IgnoreMember]
    private void Box(Rect2 rect, bool pressed, string label = null)
    {
        DrawRect(rect, pressed ? Lit : Off);
        DrawRect(rect, Edge, false, 1.2f);
        if (!string.IsNullOrEmpty(label)) Label(rect.GetCenter() + new Vector2(0, _fontSize * 0.36f), label, pressed ? Colors.Black : Text, HorizontalAlignment.Center, Mathf.Max(rect.Size.X, 60));
    }

    [IgnoreMember]
    private void Bar(Rect2 rect, float value01, Color color, bool vertical)
    {
        DrawRect(rect, Off);
        value01 = Mathf.Clamp(value01, 0f, 1f);
        var fill = vertical
            ? new Rect2(rect.Position.X, rect.End.Y - rect.Size.Y * value01, rect.Size.X, rect.Size.Y * value01)
            : new Rect2(rect.Position, new Vector2(rect.Size.X * value01, rect.Size.Y));
        DrawRect(fill, color);
        DrawRect(rect, Edge, false, 1f);
    }

    [IgnoreMember]
    private void CenteredBar(Rect2 rect, float value, Color color)
    {
        DrawRect(rect, Off);
        float mid = rect.Position.X + rect.Size.X / 2f, end = mid + Mathf.Clamp(value, -1f, 1f) * rect.Size.X / 2f;
        DrawRect(new Rect2(Mathf.Min(mid, end), rect.Position.Y, Mathf.Abs(end - mid), rect.Size.Y), color);
        DrawLine(new Vector2(mid, rect.Position.Y), new Vector2(mid, rect.End.Y), Edge, 1f);
        DrawRect(rect, Edge, false, 1f);
    }

    [IgnoreMember]
    private bool Pressed(JoyButton button) => _joypad >= 0 && Input.IsJoyButtonPressed(_joypad, button);
    [IgnoreMember]
    private float Axis(JoyAxis axis) => _joypad >= 0 ? Input.GetJoyAxis(_joypad, axis) : 0f;
    [IgnoreMember]
    private float Axis(int axis) => _joypad >= 0 ? Input.GetJoyAxis(_joypad, (JoyAxis)axis) : 0f;

    /// <summary>Fits a drawing of a given aspect (width / height in drawing units) into the control.</summary>
    [IgnoreMember]
    private void Fit(float width, float height)
    {
        var size = Size;
        _scale = Mathf.Min(size.X / width, size.Y / height);
        _origin = new Vector2((size.X - width * _scale) / 2f, (size.Y - height * _scale) / 2f);
    }

    /// <inheritdoc/>
    public override void _Draw()
    {
        _font = GetThemeDefaultFont();
        _fontSize = Math.Max(10, GetThemeDefaultFontSize() - 2);
        if (_joypad >= 0 && !Input.GetConnectedJoypads().Contains(_joypad))
        {
            Label(Size / 2f, "Not connected", Muted, HorizontalAlignment.Center, Size.X);
            return;
        }
        switch (EffectiveView())
        {
            case DeviceView.Gamepad: DrawGamepad(); break;
            case DeviceView.Wheel: DrawWheel(); break;
            case DeviceView.Flight: DrawFlight(); break;
            case DeviceView.KeyboardMouse: DrawKeyboardMouse(); break;
            case DeviceView.Touch: DrawTouch(); break;
            case DeviceView.Pen: DrawPen(); break;
            case DeviceView.JoyCon: DrawJoyCon(); break;
            case DeviceView.Remote: DrawRemote(); break;
            case DeviceView.Handheld: DrawHandheld(); break;
            case DeviceView.Playdate: DrawPlaydate(); break;
            case DeviceView.XR: DrawXR(); break;
            case DeviceView.Arcade: DrawArcade(); break;
            default: DrawGeneric(); break;
        }
    }

    // ------------------------------------------------------------------
    //  Gamepad
    // ------------------------------------------------------------------

    [IgnoreMember]
    private void DrawGamepad()
    {
        Fit(1.0f, 0.78f);
        var style = StyleNow();
        float y0 = 0.1f;   // room for the trigger readouts above

        // Triggers and shoulders.
        float lt = Axis(JoyAxis.TriggerLeft), rt = Axis(JoyAxis.TriggerRight);
        if (Has("pad:trigger_left")) Bar(new Rect2(P(0.16f, y0 - 0.06f), new Vector2(L(0.16f), L(0.04f))), lt, Lit, false);
        if (Has("pad:trigger_right")) Bar(new Rect2(P(0.68f, y0 - 0.06f), new Vector2(L(0.16f), L(0.04f))), rt, Lit, false);
        if (Has("pad:trigger_left")) TriggerLabel(P(0.16f, y0 - 0.075f), L(0.16f), InputPrompts.JoyAxisName(JoyAxis.TriggerLeft, style: style), lt);
        if (Has("pad:trigger_right")) TriggerLabel(P(0.68f, y0 - 0.075f), L(0.16f), InputPrompts.JoyAxisName(JoyAxis.TriggerRight, style: style), rt);
        Box(new Rect2(P(0.16f, y0), new Vector2(L(0.16f), L(0.045f))), Pressed(JoyButton.LeftShoulder), InputPrompts.JoyButtonName(JoyButton.LeftShoulder, style));
        Box(new Rect2(P(0.68f, y0), new Vector2(L(0.16f), L(0.045f))), Pressed(JoyButton.RightShoulder), InputPrompts.JoyButtonName(JoyButton.RightShoulder, style));

        // Body.
        float[] outline =
        {
            0.18f, 0.05f, 0.82f, 0.05f, 0.90f, 0.13f, 0.97f, 0.58f, 0.93f, 0.66f, 0.84f, 0.68f, 0.74f, 0.58f, 0.66f, 0.50f,
            0.34f, 0.50f, 0.26f, 0.58f, 0.16f, 0.68f, 0.07f, 0.66f, 0.03f, 0.58f, 0.10f, 0.13f,
        };
        var points = new Vector2[outline.Length / 2];
        for (int i = 0; i < points.Length; i++) points[i] = P(outline[i * 2], outline[i * 2 + 1] + y0);
        DrawColoredPolygon(points, Body);
        var closed = new Vector2[points.Length + 1];
        points.CopyTo(closed, 0);
        closed[^1] = points[0];
        DrawPolyline(closed, Edge, 1.5f, true);
        if (HasLight()) DrawRect(new Rect2(P(0.4f, y0 + 0.062f), new Vector2(L(0.2f), L(0.014f))), LightColor);

        // Touchpad, or the menu buttons in the middle.
        bool touchpad = Has("pad:touchpad");
        if (touchpad)
        {
            var pad = new Rect2(P(0.37f, y0 + 0.09f), new Vector2(L(0.26f), L(0.17f)));
            var fingers = _joypad >= 0 && Input.GetJoyNumTouchpads(_joypad) > 0 ? Input.GetJoyTouchpadFingers(_joypad, 0) : System.Array.Empty<int>();
            Box(pad, Pressed(JoyButton.Touchpad), fingers.Length == 0 ? "Touchpad" : null);
            // The fingers on it (Godot 4.8), numbered in the order they touched; bigger when pressing harder.
            for (int i = 0; i < fingers.Length; i++)
            {
                var at = Input.GetJoyTouchpadFingerPosition(_joypad, 0, fingers[i]);
                if (at.X < 0f) continue;
                float pressure = Input.GetJoyTouchpadFingerPressure(_joypad, 0, fingers[i]);
                var dot = pad.Position + at * pad.Size;
                DrawCircle(dot, L(0.012f) + L(0.01f) * Mathf.Clamp(pressure, 0f, 1f), i == 0 ? Lit : Second);
                Label(dot + new Vector2(0, -L(0.02f)), string.Create(CultureInfo.InvariantCulture, $"{at.X:0.00}, {at.Y:0.00}"), Text, HorizontalAlignment.Center, L(0.2f));
            }
            Button(P(0.32f, y0 + 0.11f), L(0.018f), Pressed(JoyButton.Back));
            Button(P(0.68f, y0 + 0.11f), L(0.018f), Pressed(JoyButton.Start));
        }
        else
        {
            Button(P(0.42f, y0 + 0.2f), L(0.022f), Pressed(JoyButton.Back));
            Button(P(0.58f, y0 + 0.2f), L(0.022f), Pressed(JoyButton.Start));
        }
        Button(P(0.5f, y0 + 0.33f), L(0.026f), Pressed(JoyButton.Guide));
        if (Has("pad:misc1")) Button(P(0.5f, y0 + 0.07f), L(0.014f), Pressed(JoyButton.Misc1));

        // D-pad.
        var d = P(0.22f, y0 + 0.24f);
        float arm = L(0.045f), w = L(0.04f);
        Box(new Rect2(d + new Vector2(-w / 2, -arm - w / 2), new Vector2(w, arm)), Pressed(JoyButton.DpadUp));
        Box(new Rect2(d + new Vector2(-w / 2, w / 2), new Vector2(w, arm)), Pressed(JoyButton.DpadDown));
        Box(new Rect2(d + new Vector2(-arm - w / 2, -w / 2), new Vector2(arm, w)), Pressed(JoyButton.DpadLeft));
        Box(new Rect2(d + new Vector2(w / 2, -w / 2), new Vector2(arm, w)), Pressed(JoyButton.DpadRight));

        // Face buttons, drawn in the pad's own style.
        var f = P(0.78f, y0 + 0.24f);
        float off = L(0.065f), r = L(0.032f);
        FaceButton(f + new Vector2(0, off), r, JoyButton.A, style);
        FaceButton(f + new Vector2(off, 0), r, JoyButton.B, style);
        FaceButton(f + new Vector2(-off, 0), r, JoyButton.X, style);
        FaceButton(f + new Vector2(0, -off), r, JoyButton.Y, style);

        // Sticks; their values in the gap under the body, between the grips.
        var leftStick = new Vector2(Axis(JoyAxis.LeftX), Axis(JoyAxis.LeftY));
        var rightStick = new Vector2(Axis(JoyAxis.RightX), Axis(JoyAxis.RightY));
        DrawStick(P(0.36f, y0 + 0.44f), L(0.075f), leftStick, Pressed(JoyButton.LeftStick), readout: false);
        DrawStick(P(0.64f, y0 + 0.44f), L(0.075f), rightStick, Pressed(JoyButton.RightStick), readout: false);
        Label(P(0.36f, y0 + 0.6f) + new Vector2(0, _fontSize + 2), $"L  {Fmt.Num(leftStick.X, Fmt.Fixed3)}, {Fmt.Num(leftStick.Y, Fmt.Fixed3)}", Muted, HorizontalAlignment.Center, L(0.2f));
        Label(P(0.64f, y0 + 0.6f) + new Vector2(0, _fontSize + 2), $"R  {Fmt.Num(rightStick.X, Fmt.Fixed3)}, {Fmt.Num(rightStick.Y, Fmt.Fixed3)}", Muted, HorizontalAlignment.Center, L(0.2f));

        // Back buttons, when the layout has them.
        if (Has("pad:paddle1"))
        {
            var paddles = new[] { JoyButton.Paddle1, JoyButton.Paddle2, JoyButton.Paddle3, JoyButton.Paddle4 };
            for (int i = 0; i < paddles.Length; i++)
                Box(new Rect2(P(i < 2 ? 0.08f + i * 0.07f : 0.79f + (i - 2) * 0.07f, y0 + 0.62f), new Vector2(L(0.06f), L(0.035f))), Pressed(paddles[i]), "P" + (i + 1));
        }
    }

    // A trigger's name over the left of its bar, its value over the right.
    [IgnoreMember]
    private void TriggerLabel(Vector2 at, float width, string name, float value)
    {
        Label(at, name, Muted, HorizontalAlignment.Left, width);
        Label(at + new Vector2(width, 0), Fmt.Num(value, Fmt.Fixed3), Text, HorizontalAlignment.Right, width);
    }

    [IgnoreMember]
    private void DrawStick(Vector2 center, float radius, Vector2 value, bool pressed, bool readout = true)
    {
        DrawCircle(center, radius * 1.15f, Off);
        DrawArc(center, radius, 0, Mathf.Tau, 40, pressed ? Lit : Edge, pressed ? 2.5f : 1.2f, true);
        DrawLine(center - new Vector2(radius, 0), center + new Vector2(radius, 0), new Color(Edge, 0.35f));
        DrawLine(center - new Vector2(0, radius), center + new Vector2(0, radius), new Color(Edge, 0.35f));
        DrawCircle(center + value.LimitLength(1.5f) * radius, Mathf.Max(3f, radius * 0.14f), Lit);
        if (readout) Label(center + new Vector2(0, radius * 1.15f + _fontSize + 2), $"{Fmt.Num(value.X, Fmt.Fixed3)}, {Fmt.Num(value.Y, Fmt.Fixed3)}", Muted, HorizontalAlignment.Center, radius * 4);
    }

    [IgnoreMember]
    private void FaceButton(Vector2 center, float radius, JoyButton button, JoypadStyle style)
    {
        bool pressed = Pressed(button);
        DrawCircle(center, radius, pressed ? Lit : Off);
        DrawArc(center, radius, 0, Mathf.Tau, 24, Edge, 1.2f, true);
        float s = radius * 0.5f;
        if (style == JoypadStyle.PlayStation)
        {
            // Shapes rather than glyphs: they draw the same with any font.
            var c = pressed ? Colors.Black : button switch
            {
                JoyButton.A => new Color(0.55f, 0.7f, 1f),
                JoyButton.B => new Color(1f, 0.45f, 0.45f),
                JoyButton.X => new Color(0.9f, 0.55f, 0.85f),
                _ => new Color(0.4f, 0.85f, 0.6f),
            };
            switch (button)
            {
                case JoyButton.A:
                    DrawLine(center + new Vector2(-s, -s), center + new Vector2(s, s), c, 2f);
                    DrawLine(center + new Vector2(-s, s), center + new Vector2(s, -s), c, 2f);
                    break;
                case JoyButton.B: DrawArc(center, s, 0, Mathf.Tau, 20, c, 2f, true); break;
                case JoyButton.X: DrawRect(new Rect2(center - new Vector2(s, s), new Vector2(s * 2, s * 2)), c, false, 2f); break;
                default:
                    DrawPolyline(new[] { center + new Vector2(0, -s), center + new Vector2(s, s * 0.8f), center + new Vector2(-s, s * 0.8f), center + new Vector2(0, -s) }, c, 2f, true);
                    break;
            }
            return;
        }
        string label = InputPrompts.JoyButtonName(button, style);
        if (label.Length > 2) label = label.Substring(0, 1);
        Label(center + new Vector2(0, _fontSize * 0.36f), label, pressed ? Colors.Black : Text, HorizontalAlignment.Center, radius * 3);
    }

    /// <summary>The prompt style the device is labelled in: the connected pad's, else the model's.</summary>
    [IgnoreMember]
    private JoypadStyle StyleNow() => _joypad >= 0 ? ControllerDetection.StyleOf(ControllerDetection.Detect(_joypad)) : _model?.Style ?? JoypadStyle.Generic;

    [IgnoreMember]
    private bool HasLight() => _joypad >= 0 ? Input.HasJoyLight(_joypad) : _model != null && (_model.Features & ControllerFeatures.Light) != 0;

    [IgnoreMember]
    private ControllerFeatures FeaturesNow() => _joypad >= 0 ? ControllerDetection.HardwareFeatures(ControllerDetection.Detect(_joypad)) : _model?.Features ?? ControllerFeatures.None;

    [IgnoreMember]
    private StyleBoxFlat _shell;

    /// <summary>A rounded device body.</summary>
    [IgnoreMember]
    private void Shell(Rect2 rect, float radius)
    {
        _shell ??= new StyleBoxFlat();
        _shell.BgColor = Body;
        _shell.BorderColor = Edge;
        _shell.SetBorderWidthAll(2);
        _shell.SetCornerRadiusAll(Mathf.RoundToInt(radius));
        DrawStyleBox(_shell, rect);
    }

    [IgnoreMember]
    private void Dpad(Vector2 center, float arm, float width)
    {
        Box(new Rect2(center + new Vector2(-width / 2, -arm - width / 2), new Vector2(width, arm)), Pressed(JoyButton.DpadUp));
        Box(new Rect2(center + new Vector2(-width / 2, width / 2), new Vector2(width, arm)), Pressed(JoyButton.DpadDown));
        Box(new Rect2(center + new Vector2(-arm - width / 2, -width / 2), new Vector2(arm, width)), Pressed(JoyButton.DpadLeft));
        Box(new Rect2(center + new Vector2(width / 2, -width / 2), new Vector2(arm, width)), Pressed(JoyButton.DpadRight));
    }

    [IgnoreMember]
    private void FaceButtons(Vector2 center, float offset, float radius, JoypadStyle style)
    {
        FaceButton(center + new Vector2(0, offset), radius, JoyButton.A, style);
        FaceButton(center + new Vector2(offset, 0), radius, JoyButton.B, style);
        FaceButton(center + new Vector2(-offset, 0), radius, JoyButton.X, style);
        FaceButton(center + new Vector2(0, -offset), radius, JoyButton.Y, style);
    }

    // ------------------------------------------------------------------
    //  Joy-Con, remote, handhelds, arcade stick, XR
    // ------------------------------------------------------------------

    [IgnoreMember]
    private void DrawJoyCon()
    {
        Fit(1.0f, 0.5f);
        bool left = _joypad >= 0 ? ControllerDetection.Detect(_joypad) == ControllerFamily.JoyConLeft : _model?.Name.Contains("(L)") ?? true;
        var body = new Rect2(P(0.06f, 0.1f), new Vector2(L(0.88f), L(0.32f)));
        Shell(body, L(0.12f));
        // Held sideways: the stick on the left, the buttons (the d-pad buttons, or A B X Y) on the right; SL and SR on the rail.
        Box(new Rect2(P(0.3f, 0.05f), new Vector2(L(0.14f), L(0.04f))), Pressed(JoyButton.LeftShoulder), "SL");
        Box(new Rect2(P(0.56f, 0.05f), new Vector2(L(0.14f), L(0.04f))), Pressed(JoyButton.RightShoulder), "SR");
        DrawStick(P(0.26f, 0.25f), L(0.08f), new Vector2(Axis(JoyAxis.LeftX), Axis(JoyAxis.LeftY)), Pressed(JoyButton.LeftStick));
        FaceButtons(P(0.72f, 0.26f), L(0.06f), L(0.03f), left ? JoypadStyle.Generic : StyleNow());
        Button(P(0.5f, 0.2f), L(0.018f), Pressed(left ? JoyButton.Back : JoyButton.Start), left ? "−" : "+");
        Label(P(0.5f, 0.47f), left ? "Left Joy-Con, sideways" : "Right Joy-Con, sideways", Muted, HorizontalAlignment.Center, L(0.6f));
    }

    [IgnoreMember]
    private void DrawRemote()
    {
        Fit(1.0f, 0.62f);
        // The remote, upright.
        Shell(new Rect2(P(0.16f, 0.02f), new Vector2(L(0.16f), L(0.56f))), L(0.06f));
        Dpad(P(0.24f, 0.1f), L(0.03f), L(0.026f));
        Button(P(0.24f, 0.2f), L(0.03f), Pressed(JoyButton.A), "A");
        Button(P(0.2f, 0.29f), L(0.014f), Pressed(JoyButton.Back), "−");
        Button(P(0.24f, 0.29f), L(0.014f), Pressed(JoyButton.Guide));
        Button(P(0.28f, 0.29f), L(0.014f), Pressed(JoyButton.Start), "+");
        Button(P(0.24f, 0.42f), L(0.02f), Pressed(JoyButton.X), "1");
        Button(P(0.24f, 0.5f), L(0.02f), Pressed(JoyButton.Y), "2");
        Label(P(0.24f, 0.62f), "Remote", Muted, HorizontalAlignment.Center, L(0.3f));
        // Its nunchuk, on its cable.
        DrawLine(P(0.24f, 0.58f), P(0.62f, 0.5f), Edge, 1.5f, true);
        Shell(new Rect2(P(0.52f, 0.08f), new Vector2(L(0.22f), L(0.42f))), L(0.1f));
        DrawStick(P(0.63f, 0.2f), L(0.06f), new Vector2(Axis(JoyAxis.LeftX), Axis(JoyAxis.LeftY)), false);
        Box(new Rect2(P(0.76f, 0.1f), new Vector2(L(0.07f), L(0.04f))), Pressed(JoyButton.LeftShoulder), "C");
        Box(new Rect2(P(0.76f, 0.16f), new Vector2(L(0.07f), L(0.06f))), Axis(JoyAxis.TriggerLeft) > 0.5f, "Z");
        Label(P(0.63f, 0.56f), "Nunchuk", Muted, HorizontalAlignment.Center, L(0.3f));
    }

    [IgnoreMember]
    private void DrawHandheld()
    {
        Fit(1.0f, 0.48f);
        var style = StyleNow();
        var body = new Rect2(P(0.02f, 0.06f), new Vector2(L(0.96f), L(0.38f)));
        Shell(body, L(0.08f));
        // The screen.
        var screen = new Rect2(P(0.27f, 0.1f), new Vector2(L(0.46f), L(0.3f)));
        DrawRect(screen, Off);
        DrawRect(screen, Edge, false, 1f);
        Label(screen.GetCenter() + new Vector2(0, _fontSize * 0.36f), "Screen", Muted, HorizontalAlignment.Center, screen.Size.X);
        // Shoulders.
        Box(new Rect2(P(0.06f, 0.02f), new Vector2(L(0.14f), L(0.035f))), Pressed(JoyButton.LeftShoulder), InputPrompts.JoyButtonName(JoyButton.LeftShoulder, style));
        Box(new Rect2(P(0.8f, 0.02f), new Vector2(L(0.14f), L(0.035f))), Pressed(JoyButton.RightShoulder), InputPrompts.JoyButtonName(JoyButton.RightShoulder, style));
        // Left: stick over the d-pad; right: face buttons over the stick.
        DrawStick(P(0.14f, 0.15f), L(0.045f), new Vector2(Axis(JoyAxis.LeftX), Axis(JoyAxis.LeftY)), Pressed(JoyButton.LeftStick));
        Dpad(P(0.14f, 0.3f), L(0.028f), L(0.024f));
        FaceButtons(P(0.86f, 0.17f), L(0.035f), L(0.017f), style);
        DrawStick(P(0.86f, 0.32f), L(0.045f), new Vector2(Axis(JoyAxis.RightX), Axis(JoyAxis.RightY)), Pressed(JoyButton.RightStick));
        if ((FeaturesNow() & ControllerFeatures.Trackpads) != 0)
        {
            Box(new Rect2(P(0.2f, 0.33f), new Vector2(L(0.06f), L(0.06f))), false);
            Box(new Rect2(P(0.74f, 0.33f), new Vector2(L(0.06f), L(0.06f))), false);
        }
        Button(P(0.24f, 0.12f), L(0.012f), Pressed(JoyButton.Back));
        Button(P(0.76f, 0.12f), L(0.012f), Pressed(JoyButton.Start));
    }

    [IgnoreMember]
    private void DrawPlaydate()
    {
        Fit(0.8f, 0.62f);
        var body = new Rect2(P(0.12f, 0.03f), new Vector2(L(0.5f), L(0.56f)));
        Shell(body, L(0.05f));
        var screen = new Rect2(P(0.16f, 0.07f), new Vector2(L(0.42f), L(0.24f)));
        DrawRect(screen, Off);
        DrawRect(screen, Edge, false, 1f);
        Label(screen.GetCenter() + new Vector2(0, _fontSize * 0.36f), "Screen", Muted, HorizontalAlignment.Center, screen.Size.X);
        Dpad(P(0.24f, 0.45f), L(0.035f), L(0.03f));
        Button(P(0.44f, 0.47f), L(0.028f), Pressed(JoyButton.B), "B");
        Button(P(0.53f, 0.42f), L(0.028f), Pressed(JoyButton.A), "A");
        // The crank, folded out on the right side.
        DrawCircle(P(0.66f, 0.3f), L(0.025f), Off);
        DrawArc(P(0.66f, 0.3f), L(0.025f), 0, Mathf.Tau, 20, Edge, 1.2f, true);
        DrawLine(P(0.66f, 0.3f), P(0.74f, 0.3f), Edge, 3f, true);
        DrawCircle(P(0.74f, 0.3f), L(0.012f), Lit);
        Label(P(0.7f, 0.37f), "Crank", Muted, HorizontalAlignment.Center, L(0.2f));
    }

    [IgnoreMember]
    private void DrawXR()
    {
        Fit(1.0f, 0.55f);
        for (int side = 0; side < 2; side++)
        {
            float x = side == 0 ? 0.25f : 0.75f;
            // The tracking ring, then the grip below it.
            DrawArc(P(x, 0.16f), L(0.13f), Mathf.Pi * 0.95f, Mathf.Pi * 2.05f, 32, Edge, 3f, true);
            Shell(new Rect2(P(x - 0.08f, 0.12f), new Vector2(L(0.16f), L(0.36f))), L(0.07f));
            DrawStick(P(x, 0.2f), L(0.04f), side == 0 ? new Vector2(Axis(JoyAxis.LeftX), Axis(JoyAxis.LeftY)) : new Vector2(Axis(JoyAxis.RightX), Axis(JoyAxis.RightY)), false);
            Button(P(x + (side == 0 ? -0.035f : 0.035f), 0.38f), L(0.018f), false, side == 0 ? "X" : "A");
            Button(P(x + (side == 0 ? 0.03f : -0.03f), 0.34f), L(0.018f), false, side == 0 ? "Y" : "B");
            Label(P(x, 0.53f), side == 0 ? "Left: trigger · grip" : "Right: trigger · grip", Muted, HorizontalAlignment.Center, L(0.4f));
        }
    }

    [IgnoreMember]
    private void DrawArcade()
    {
        Fit(1.0f, 0.5f);
        Shell(new Rect2(P(0.04f, 0.08f), new Vector2(L(0.92f), L(0.36f))), L(0.03f));
        // The lever follows the left stick or the d-pad.
        var lever = P(0.22f, 0.26f);
        var tilt = new Vector2(Axis(JoyAxis.LeftX), Axis(JoyAxis.LeftY));
        if (Pressed(JoyButton.DpadLeft)) tilt.X = -1;
        if (Pressed(JoyButton.DpadRight)) tilt.X = 1;
        if (Pressed(JoyButton.DpadUp)) tilt.Y = -1;
        if (Pressed(JoyButton.DpadDown)) tilt.Y = 1;
        DrawCircle(lever, L(0.05f), Off);
        var top = lever + tilt.LimitLength(1f) * L(0.04f);
        DrawLine(lever, top, Edge, 3f, true);
        DrawCircle(top, L(0.035f), new Color(0.85f, 0.25f, 0.25f));
        JoyButton[] buttons = { JoyButton.X, JoyButton.Y, JoyButton.RightShoulder, JoyButton.LeftShoulder, JoyButton.A, JoyButton.B, JoyButton.RightStick, JoyButton.LeftStick };
        for (int i = 0; i < buttons.Length; i++)
            Button(P(0.48f + (i % 4) * 0.12f, 0.2f + (i / 4) * 0.13f), L(0.035f), Pressed(buttons[i]));
        Label(P(0.5f, 0.49f), "Lever and eight buttons, as a pad sees them", Muted, HorizontalAlignment.Center, L(0.8f));
    }

    // ------------------------------------------------------------------
    //  Wheel, flight stick, generic
    // ------------------------------------------------------------------

    [IgnoreMember]
    private void DrawWheel()
    {
        Fit(1.0f, 0.6f);
        // Steering: axis 0, drawn as a rim turned by up to 135° each way.
        float steer = Axis(0);
        var c = P(0.27f, 0.3f);
        float r = L(0.22f);
        DrawArc(c, r, 0, Mathf.Tau, 64, Edge, L(0.025f), true);
        float angle = steer * Mathf.DegToRad(135f);
        for (int i = 0; i < 3; i++)
        {
            float a = angle + Mathf.Pi / 2f + i * Mathf.Tau / 3f;
            DrawLine(c, c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r, Edge, L(0.015f));
        }
        DrawLine(c, c + new Vector2(Mathf.Sin(angle), -Mathf.Cos(angle)) * r, Lit, L(0.01f));
        Label(c + new Vector2(0, r + _fontSize + 6), $"Steering (axis 0): {Fmt.Num(steer, Fmt.Fixed3)}", Text, HorizontalAlignment.Center, L(0.5f));

        // Pedals and other axes seen move: every axis but steering.
        var axes = new List<int>();
        foreach (int a in _seenAxes) if (a != 0) axes.Add(a);
        if (axes.Count == 0) axes.AddRange(new[] { 1, 2, 5 });
        axes.Sort();
        float x = 0.56f;
        foreach (int a in axes)
        {
            if (x > 0.95f) break;
            float v = Axis(a);
            // Pedals rest at −1 or 1 on many devices: show the travel from −1.
            Bar(new Rect2(P(x, 0.06f), new Vector2(L(0.06f), L(0.38f))), (v + 1f) / 2f, Lit, true);
            Label(P(x + 0.03f, 0.5f), $"axis {a}", Muted);
            Label(P(x + 0.03f, 0.55f), Fmt.Num(v, Fmt.Fixed3), Text);
            x += 0.09f;
        }
        DrawButtonsRow(P(0.02f, 0.58f).Y);
    }

    [IgnoreMember]
    private void DrawFlight()
    {
        Fit(1.0f, 0.62f);
        // The stick: axes 0 and 1.
        var square = new Rect2(P(0.04f, 0.04f), new Vector2(L(0.4f), L(0.4f)));
        DrawRect(square, Off);
        DrawRect(square, Edge, false, 1.2f);
        DrawLine(new Vector2(square.GetCenter().X, square.Position.Y), new Vector2(square.GetCenter().X, square.End.Y), new Color(Edge, 0.35f));
        DrawLine(new Vector2(square.Position.X, square.GetCenter().Y), new Vector2(square.End.X, square.GetCenter().Y), new Color(Edge, 0.35f));
        var v = new Vector2(Axis(0), Axis(1));
        DrawCircle(square.GetCenter() + v.Clamp(-Vector2.One, Vector2.One) * square.Size / 2f, L(0.015f), Lit);
        Label(P(0.24f, 0.49f), $"Stick (axes 0, 1): {Fmt.Num(v.X, Fmt.Fixed3)}, {Fmt.Num(v.Y, Fmt.Fixed3)}", Text, HorizontalAlignment.Center, L(0.45f));
        // Twist (axis 2) and throttle (axis 3): common, not universal — the labels say which axis.
        CenteredBar(new Rect2(P(0.5f, 0.08f), new Vector2(L(0.3f), L(0.04f))), Axis(2), Lit);
        Label(P(0.65f, 0.06f), $"Twist / rudder (axis 2): {Fmt.Num(Axis(2), Fmt.Fixed3)}", Text, HorizontalAlignment.Center, L(0.45f));
        Bar(new Rect2(P(0.86f, 0.04f), new Vector2(L(0.06f), L(0.4f))), (1f - Axis(3)) / 2f, Lit, true);
        Label(P(0.89f, 0.49f), $"Throttle (axis 3)", Text, HorizontalAlignment.Center, L(0.25f));
        // Hat: the d-pad buttons.
        var h = P(0.66f, 0.28f);
        float arm = L(0.04f), w = L(0.035f);
        Box(new Rect2(h + new Vector2(-w / 2, -arm - w / 2), new Vector2(w, arm)), Pressed(JoyButton.DpadUp));
        Box(new Rect2(h + new Vector2(-w / 2, w / 2), new Vector2(w, arm)), Pressed(JoyButton.DpadDown));
        Box(new Rect2(h + new Vector2(-arm - w / 2, -w / 2), new Vector2(arm, w)), Pressed(JoyButton.DpadLeft));
        Box(new Rect2(h + new Vector2(w / 2, -w / 2), new Vector2(arm, w)), Pressed(JoyButton.DpadRight));
        Label(h + new Vector2(0, arm + w + _fontSize + 2), "Hat", Muted);
        DrawButtonsRow(P(0.02f, 0.58f).Y);
    }

    [IgnoreMember]
    private void DrawGeneric()
    {
        Fit(1.0f, 0.62f);
        int axes = 6;
        foreach (int a in _seenAxes) axes = Math.Max(axes, a + 1);
        axes = Math.Min(axes, 10);
        float rowH = 0.44f / axes;
        for (int a = 0; a < axes; a++)
        {
            float y = 0.03f + a * rowH;
            float v = Axis(a);
            Label(P(0.02f, y + rowH * 0.75f), CaptureNameOf(a), Muted, HorizontalAlignment.Left, L(0.2f));
            CenteredBar(new Rect2(P(0.22f, y + rowH * 0.15f), new Vector2(L(0.6f), L(rowH * 0.7f))), v, Lit);
            Label(P(0.84f, y + rowH * 0.75f), Fmt.Num(v, Fmt.Fixed3), Text, HorizontalAlignment.Left, L(0.15f));
        }
        DrawButtonsRow(P(0.02f, 0.52f).Y);
    }

    [IgnoreMember]
    private static string CaptureNameOf(int axis) => InputCapture.AxisName(axis);

    /// <summary>Every button seen so far (at least the standard ones) as a row of lights.</summary>
    [IgnoreMember]
    private void DrawButtonsRow(float y)
    {
        int count = Math.Max(16, Math.Min(64, _highestButton + 1));
        float size = Mathf.Min(L(0.05f), (Size.X - 8f) / count - 3f);
        size = Mathf.Max(size, 12f);
        float x = _origin.X + L(0.02f);
        for (int b = 0; b < count; b++)
        {
            if (x + size > Size.X) { x = _origin.X + L(0.02f); y += size + 4f; }
            Box(new Rect2(x, y, size, size), Pressed((JoyButton)b));
            if (size >= 18f) Label(new Vector2(x + size / 2f, y + size * 0.68f), b.ToString(CultureInfo.InvariantCulture), Muted, HorizontalAlignment.Center, size + 4);
            x += size + 3f;
        }
    }

    // ------------------------------------------------------------------
    //  Keyboard and mouse, touch, pen
    // ------------------------------------------------------------------

    [IgnoreMember]
    private void DrawKeyboardMouse()
    {
        Fit(1.0f, 0.45f);
        Label(P(0.02f, 0.05f), $"Keys held: {_keys.Count}   ·   most at once: {MostKeysHeld}", Text, HorizontalAlignment.Left, L(0.62f));
        Label(P(0.02f, 0.095f), "Rollover test: hold as many keys as you can.", Muted, HorizontalAlignment.Left, L(0.62f));
        float x = 0.02f, y = 0.13f;
        if (_keys.Count == 0) Label(P(0.31f, 0.25f), "No keys held", Muted, HorizontalAlignment.Center, L(0.6f));
        foreach (var key in _keys)
        {
            string name = OS.GetKeycodeString(key);
            float w = Mathf.Max(0.06f, 0.025f + name.Length * 0.011f);
            if (x + w > 0.62f) { x = 0.02f; y += 0.075f; }
            if (y > 0.38f) break;
            Box(new Rect2(P(x, y), new Vector2(L(w), L(0.06f))), true, name);
            x += w + 0.01f;
        }

        // The mouse: buttons, the latest movement (fading), the wheel.
        var c = P(0.82f, 0.19f);
        var body = new Rect2(c - new Vector2(L(0.06f), L(0.1f)), new Vector2(L(0.12f), L(0.2f)));
        DrawRect(body, Body);
        DrawRect(body, Edge, false, 1.5f);
        var mask = Input.GetMouseButtonMask();
        Box(new Rect2(body.Position, new Vector2(body.Size.X / 2f, body.Size.Y * 0.35f)), (mask & MouseButtonMask.Left) != 0, "L");
        Box(new Rect2(body.Position + new Vector2(body.Size.X / 2f, 0), new Vector2(body.Size.X / 2f, body.Size.Y * 0.35f)), (mask & MouseButtonMask.Right) != 0, "R");
        Box(new Rect2(c + new Vector2(-L(0.01f), -L(0.09f)), new Vector2(L(0.02f), L(0.045f))), (mask & MouseButtonMask.Middle) != 0);
        Box(new Rect2(body.Position + new Vector2(-L(0.03f), body.Size.Y * 0.45f), new Vector2(L(0.025f), L(0.04f))), (mask & MouseButtonMask.MbXbutton1) != 0);
        Box(new Rect2(body.Position + new Vector2(-L(0.03f), body.Size.Y * 0.62f), new Vector2(L(0.025f), L(0.04f))), (mask & MouseButtonMask.MbXbutton2) != 0);
        float fade = (float)Math.Clamp(1.0 - _mouseMotionAge / 0.5, 0.0, 1.0);
        if (fade > 0f && _mouseMotion != Vector2.Zero)
        {
            var arrow = _mouseMotion.Normalized() * Mathf.Min(L(0.15f), 4f + _mouseMotion.Length() * 2f);
            DrawLine(c, c + arrow, new Color(Lit, fade), 3f);
        }
        Label(P(0.82f, 0.36f), string.Create(CultureInfo.InvariantCulture, $"velocity {_mouseVelocity.Length():0} px/s"), Text, HorizontalAlignment.Center, L(0.34f));
        Label(P(0.82f, 0.41f), $"wheel {_wheelTicks:+0;-0;0} notches", _wheelAge < 0.4 ? Lit : Muted, HorizontalAlignment.Center, L(0.34f));
    }

    [IgnoreMember]
    private void DrawTouch()
    {
        var screen = DisplayServer.WindowGetSize();
        float aspect = screen.Y == 0 ? 0.6f : (float)screen.Y / screen.X;
        Fit(1.0f, aspect + 0.08f);
        var rect = new Rect2(P(0f, 0f), new Vector2(L(1f), L(aspect)));
        DrawRect(rect, Off);
        DrawRect(rect, Edge, false, 1.2f);
        foreach (var (index, position) in _touches)
        {
            var at = rect.Position + new Vector2(position.X / Mathf.Max(1, screen.X), position.Y / Mathf.Max(1, screen.Y)) * rect.Size;
            DrawCircle(at, L(0.03f), new Color(Lit, 0.8f));
            Label(at + new Vector2(0, _fontSize * 0.36f), index.ToString(CultureInfo.InvariantCulture), Colors.Black, HorizontalAlignment.Center, 30);
        }
        Label(P(0.5f, aspect + 0.06f), _touches.Count == 0 ? "No fingers on the screen" : $"{_touches.Count} finger(s)", Text, HorizontalAlignment.Center, L(1f));
    }

    [IgnoreMember]
    private void DrawPen()
    {
        Fit(1.0f, 0.55f);
        if (!_penSeen)
        {
            Label(P(0.5f, 0.27f), "Touch the tablet with the pen (a mouse is not shown here)", Muted, HorizontalAlignment.Center, L(1f));
            return;
        }
        Bar(new Rect2(P(0.08f, 0.05f), new Vector2(L(0.08f), L(0.4f))), _pressure, Lit, true);
        Label(P(0.12f, 0.5f), $"Pressure {Fmt.Num(_pressure, Fmt.Fixed3)}", Text, HorizontalAlignment.Center, L(0.25f));
        var c = P(0.5f, 0.25f);
        float r = L(0.2f);
        DrawArc(c, r, 0, Mathf.Tau, 48, Edge, 1.2f, true);
        DrawLine(c, c + _tilt.LimitLength(1f) * r, Lit, 3f);
        Label(c + new Vector2(0, r + _fontSize + 4), $"Tilt {Fmt.Num(_tilt.X, Fmt.Fixed3)}, {Fmt.Num(_tilt.Y, Fmt.Fixed3)}", Text, HorizontalAlignment.Center, L(0.4f));
        string state = _penAge > 1.0 ? "no signal" : _penTouching ? "touching" : "hovering";
        Label(P(0.82f, 0.2f), _eraser ? "Eraser end" : "Tip", _eraser ? Lit : Text, HorizontalAlignment.Center, L(0.3f));
        Label(P(0.82f, 0.28f), state, Muted, HorizontalAlignment.Center, L(0.3f));
    }
}
