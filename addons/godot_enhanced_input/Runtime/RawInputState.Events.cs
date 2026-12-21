using System.Runtime.InteropServices;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Turning Godot input events into channel changes, with the GUI rules of each intake stage.</summary>
internal sealed partial class RawInputState
{
    /// <summary>
    /// Applies a Godot input event. With <see cref="IntakeStage.Early"/> only changes that lower a value
    /// are applied; with <see cref="IntakeStage.Unhandled"/> only changes that raise one;
    /// <see cref="IntakeStage.Direct"/> applies everything. Returns true when the event changed anything.
    /// </summary>
    public bool Apply(InputEvent @event, IntakeStage stage)
    {
        Version++;
        BeginEventGroup();
        try
        {
            return ApplyEvent(@event, stage);
        }
        finally
        {
            EndEventGroup();
        }
    }

    // otherSide: for the either-side channel of a sided key (Left or Right Shift, Ctrl, Alt, Meta), the side this event
    // is not on. Releasing one side keeps the either-side channel held while the other side is still down.
    private bool ApplyKey(InputEventKey key, float v, KeyLocation side, KeyLocation otherSide = KeyLocation.Unspecified)
    {
        bool any = false;
        var physical = SourceKey.ForKey(key.PhysicalKeycode, KeyMatch.Physical, side);
        if (key.PhysicalKeycode != Key.None) { Set(physical, HeldOnOtherSide(physical, v, otherSide)); any = true; }
        if (key.Keycode != Key.None)
        {
            var logical = SourceKey.ForKey(key.Keycode, KeyMatch.Logical, side);
            if (key.PhysicalKeycode != Key.None) LearnPhysicalKey(logical, physical);
            Set(logical, HeldOnOtherSide(logical, v, otherSide));
            any = true;
        }
        if (key.KeyLabel != Key.None)
        {
            var label = SourceKey.ForKey(key.KeyLabel, KeyMatch.Label, side);
            if (key.PhysicalKeycode != Key.None) LearnPhysicalKey(label, physical);
            Set(label, HeldOnOtherSide(label, v, otherSide));
            any = true;
        }
        return any;
    }

    private float HeldOnOtherSide(in SourceKey either, float v, KeyLocation otherSide)
        => otherSide == KeyLocation.Unspecified ? v : Mathf.Max(v, GetCurrent(either.WithSide(otherSide)).X);

    internal int PhysicalKeyVersion { get; private set; }

    private void LearnPhysicalKey(in SourceKey alias, in SourceKey physical)
    {
        ref var previous = ref CollectionsMarshal.GetValueRefOrAddDefault(_physicalOf, alias, out bool known);
        if (known && previous == physical) return;
        previous = physical;
        PhysicalKeyVersion++;
    }

    private bool ApplyEvent(InputEvent @event, IntakeStage stage)
    {
        switch (@event)
        {
            case InputEventKey key:
            {
                if (key.Echo) return false;
                if (!StageAllows(stage, raising: key.Pressed)) return false;
                float v = key.Pressed ? 1f : 0f;
                // Left and right Shift, Ctrl, Alt and Meta also have a channel of their own side. The either-side
                // channel stays held while the other side is down.
                var otherSide = key.Location switch
                {
                    KeyLocation.Left => KeyLocation.Right,
                    KeyLocation.Right => KeyLocation.Left,
                    _ => KeyLocation.Unspecified,
                };
                bool any = ApplyKey(key, v, KeyLocation.Unspecified, otherSide);
                if (key.Location != KeyLocation.Unspecified) ApplyKey(key, v, key.Location);
                return any;
            }
            case InputEventMouse emulated when IgnoreTouchEmulatedMouse && emulated.Device == InputEvent.DeviceIdEmulation:
                return false;
            case InputEventMouseButton mouseButton:
            {
                if (!StageAllows(stage, raising: mouseButton.Pressed)) return false;
                bool wheel = IsWheel(mouseButton.ButtonIndex);
                // A wheel notch whose amount is not a finite number is a broken sample: its movement is dropped.
                if (wheel && mouseButton.Pressed && !float.IsFinite(mouseButton.Factor)) return false;
                float strength = mouseButton.Factor > 0f && wheel ? mouseButton.Factor : 1f;
                Set(SourceKey.ForMouseButton(mouseButton.ButtonIndex), mouseButton.Pressed ? strength : 0f);
                if (wheel && mouseButton.Pressed) _wheel += WheelDirection(mouseButton.ButtonIndex) * strength;
                if (stage != IntakeStage.Unhandled && Finite(mouseButton.Position)) SetMousePosition(mouseButton.Position);
                if (mouseButton.ButtonIndex == MouseButton.Left && !mouseButton.Pressed)
                {
                    Set(SourceKey.ForPen(PenChannel.Pressure), 0f);
                    Set(SourceKey.ForPen(PenChannel.Eraser), 0f);
                }
                return true;
            }
            case InputEventMouseMotion motion:
            {
                // Position is never contested by the GUI; movement is "raising" input.
                if (stage != IntakeStage.Unhandled)
                {
                    if (Finite(motion.Position)) SetMousePosition(motion.Position);
                    // Pen data rides on motion events. A mouse dragged with its left button reports pressure 1 on
                    // some platforms, so only a pressure between 0 and 1, tilt or the eraser shows a pen is there.
                    // A pen sample that is not finite is broken: the pen keeps its last reading.
                    bool penFinite = float.IsFinite(motion.Pressure) && Finite(motion.Tilt);
                    if (penFinite && ((motion.Pressure > 0f && motion.Pressure < 1f) || motion.Tilt != Vector2.Zero || motion.PenInverted)) PenSeen = true;
                    if (penFinite && PenSeen && (motion.Pressure > 0f || motion.Tilt != Vector2.Zero || motion.PenInverted || GetCurrent(SourceKey.ForPen(PenChannel.Pressure)) != Vector4.Zero))
                    {
                        Set(SourceKey.ForPen(PenChannel.Pressure), motion.Pressure);
                        Set(SourceKey.ForPen(PenChannel.Tilt), V4(motion.Tilt.X, motion.Tilt.Y, 0f));
                        Set(SourceKey.ForPen(PenChannel.Eraser), motion.PenInverted && motion.Pressure > 0f ? 1f : 0f);
                    }
                }
                if (StageAllows(stage, raising: true))
                {
                    // A movement that is not finite is dropped, not added.
                    if (Finite(motion.Relative)) _motion += motion.Relative;
                    if (Finite(motion.ScreenRelative)) _screenMotion += motion.ScreenRelative;
                }
                return true;
            }
            case InputEventPanGesture pan:
            {
                if (!StageAllows(stage, raising: true) || !Finite(pan.Delta)) return false;
                _wheel += pan.Delta;
                return true;
            }
            case InputEventJoypadButton joyButton:
            {
                if (!StageAllows(stage, raising: joyButton.Pressed)) return false;
                Set(SourceKey.ForJoyButton(joyButton.ButtonIndex, joyButton.Device), joyButton.Pressed ? 1f : 0f);
                return true;
            }
            case InputEventJoypadMotion joyMotion:
            {
                var key = SourceKey.ForJoyAxis(joyMotion.Axis, joyMotion.Device);
                float value = joyMotion.AxisValue;
                // A reading that is not a finite number is a broken sample: dropped, so the axis keeps its last valid
                // value (a release is a reading of 0, never a broken one). Sign would also throw on NaN.
                if (!float.IsFinite(value)) return false;
                float previous = GetCurrent(key).X;
                if (previous != 0f && value != 0f && Mathf.Sign(value) != Mathf.Sign(previous))
                {
                    // A reversal is a release of the old direction and a press of the new one. The release
                    // is never held back by the GUI; the press must pass it like any other.
                    if (stage == IntakeStage.Early) { Set(key, 0f); return true; }
                    if (stage == IntakeStage.Direct) { Set(key, 0f); Set(key, value); return true; }
                    previous = 0f;   // Unhandled: the early stage already released it
                }
                // Toward zero lowers the current direction: never let the GUI hold it back.
                bool raising = Mathf.Abs(value) > Mathf.Abs(previous);
                if (!StageAllows(stage, raising)) return false;
                Set(key, value);
                return true;
            }
            case InputEventScreenTouch touch:
            {
                bool down = touch.Pressed && !touch.Canceled;
                if (!StageAllows(stage, raising: down)) return false;
                // The touch and the lift always count; a position that is not finite is not taken (the finger keeps its
                // last valid one, and a gesture its last valid point).
                if (Finite(touch.Position))
                {
                    GestureTouch(touch.Index, touch.Position, down, touch.Canceled);
                    Set(SourceKey.ForTouch(TouchChannel.Position, touch.Index), V4(touch.Position.X, touch.Position.Y, 0f));
                }
                else if (!down)
                {
                    _gestureFingers.Remove(touch.Index);
                    _gestureTracks.Remove(touch.Index);
                }
                var pressed = SourceKey.ForTouch(TouchChannel.Pressed, touch.Index);
                // A touch the system took away (a system gesture, an incoming call) was not lifted.
                if (touch.Canceled)
                {
                    // Its pressure and speed end the same way: canceled, not released.
                    Cancel(pressed, InputEndReason.SystemCanceled);
                    Cancel(SourceKey.ForTouch(TouchChannel.Pressure, touch.Index), InputEndReason.SystemCanceled);
                    Cancel(SourceKey.ForTouch(TouchChannel.Velocity, touch.Index), InputEndReason.SystemCanceled);
                }
                else Set(pressed, down ? 1f : 0f);
                if (!down && !touch.Canceled)
                {
                    // A lifted finger has no pressure or speed any more.
                    Set(SourceKey.ForTouch(TouchChannel.Pressure, touch.Index), 0f);
                    Set(SourceKey.ForTouch(TouchChannel.Velocity, touch.Index), Vector4.Zero);
                }
                Set(SourceKey.ForTouch(TouchChannel.Count), _gestureFingers.Count);
                return true;
            }
            case InputEventScreenDrag drag:
            {
                // Like the mouse: position is never contested; movement is "raising" input.
                // A part that is not finite is a broken sample: not taken (positions, pressure and speed keep their
                // last valid values; a movement is dropped).
                bool positionFinite = Finite(drag.Position), velocityFinite = Finite(drag.Velocity);
                if (stage != IntakeStage.Unhandled && positionFinite)
                    Set(SourceKey.ForTouch(TouchChannel.Position, drag.Index), V4(drag.Position.X, drag.Position.Y, 0f));
                if (stage != IntakeStage.Unhandled)
                {
                    if (float.IsFinite(drag.Pressure)) Set(SourceKey.ForTouch(TouchChannel.Pressure, drag.Index), drag.Pressure);
                    if (velocityFinite) Set(SourceKey.ForTouch(TouchChannel.Velocity, drag.Index), V4(drag.Velocity.X, drag.Velocity.Y, 0f));
                }
                if (StageAllows(stage, raising: true))
                {
                    if (Finite(drag.Relative)) AddTouchDrag(drag.Index, drag.Relative);
                    if (positionFinite && velocityFinite) GestureDrag(drag.Index, drag.Position, drag.Velocity);
                }
                return true;
            }
            case InputEventMagnifyGesture magnify:
            {
                if (!StageAllows(stage, raising: true) || !float.IsFinite(magnify.Factor)) return false;
                _pinch += magnify.Factor - 1f;
                return true;
            }
            case InputEventAction action:
            {
                if (!StageAllows(stage, raising: action.Pressed)) return false;
                if (action.Pressed && !float.IsFinite(action.Strength)) return false;   // broken: keeps its last strength
                Set(SourceKey.ForInputMapAction(action.Action), action.Pressed ? action.Strength : 0f);
                return true;
            }
        }
        return false;
    }

    // Whether a sample's numbers are all finite: one that is not (NaN, an infinity) is a broken sample, never taken.
    private static bool Finite(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y);

    private static bool StageAllows(IntakeStage stage, bool raising) => stage switch
    {
        IntakeStage.Early => !raising,
        IntakeStage.Unhandled => raising,
        _ => true,
    };

    private void GestureTouch(int finger, Vector2 position, bool down, bool canceled)
    {
        if (down)
        {
            _gestureFingers[finger] = position;
            _gestureTracks[finger] = (position, Vector2.Zero);
            return;
        }
        if (_gestureTracks.TryGetValue(finger, out var track) && !canceled && _gestureFingers.Count == 1)
        {
            var travel = position - track.Start;
            if (travel.Length() >= SwipeMinDistance && track.Velocity.Length() >= SwipeMinSpeed)
                _swipe = travel.Normalized();
        }
        _gestureFingers.Remove(finger);
        _gestureTracks.Remove(finger);
    }

    private void GestureDrag(int finger, Vector2 position, Vector2 velocity)
    {
        if (!_gestureFingers.ContainsKey(finger))
        {
            _gestureFingers[finger] = position;
            _gestureTracks[finger] = (position, velocity);
            return;
        }
        if (_gestureTracks.TryGetValue(finger, out var track)) _gestureTracks[finger] = (track.Start, velocity);

        if (_gestureFingers.Count == 2)
        {
            int other = -1;
            foreach (var f in _gestureFingers.Keys)
                if (f != finger) other = f;
            var otherPosition = _gestureFingers[other];
            var before = _gestureFingers[finger] - otherPosition;
            var after = position - otherPosition;
            if (before.Length() > 1f)
            {
                _pinch += after.Length() / before.Length() - 1f;
                _rotate += before.AngleTo(after);
            }
            var midpointBefore = (_gestureFingers[finger] + otherPosition) * 0.5f;
            var midpointAfter = (position + otherPosition) * 0.5f;
            _twoFingerDrag += midpointAfter - midpointBefore;
        }
        _gestureFingers[finger] = position;
    }

    /// <summary>A wheel notch's direction, as the mouse wheel channel reads it (up is −Y, like sticks).</summary>
    internal static Vector2 WheelDirection(MouseButton button) => button switch
    {
        MouseButton.WheelUp => new Vector2(0f, -1f),
        MouseButton.WheelDown => new Vector2(0f, 1f),
        MouseButton.WheelLeft => new Vector2(-1f, 0f),
        _ => new Vector2(1f, 0f),
    };

    internal static bool IsWheel(MouseButton button)
        => button is MouseButton.WheelUp or MouseButton.WheelDown or MouseButton.WheelLeft or MouseButton.WheelRight;
}
