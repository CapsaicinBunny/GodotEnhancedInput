using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Deterministic input for tests of gameplay code: a host of its own, ticked by hand in fixed steps, and one user that
/// receives only what the test gives it. Press and release keys, mouse buttons and pad buttons, move axes and the mouse,
/// add virtual devices and set their controls, inject values (<see cref="User"/>), then <see cref="Tick"/>. Nothing
/// reaches it from the real keyboard or pads, and nothing depends on the wall clock: the user's clock is the tester's
/// own, moved on by each tick's step, so the same calls give the same actions, events, timestamps and recordings on
/// every run and machine.
/// </summary>
/// <remarks>
/// Changes made between two ticks all count from the start of the next one (the user does not place them by arrival
/// time), so a press and release fed together make a tap; tick between them to hold. Each tick stands for one rendered
/// frame with one physics step: the user's <see cref="InputUser.Process"/> and <see cref="InputUser.Physics"/> views
/// are published after it. The tester's host is not the main host, so nothing it does reaches Godot's InputMap, and
/// testers are independent of each other and of the game's own host. <see cref="CaptureEveryTick"/>
/// keeps an <see cref="InputFrameSnapshot"/> of each tick for assertions over time. Dispose the tester (or call
/// <c>close()</c> from GDScript) to free its host. For a user of a host the game already has, drive it with
/// <see cref="InputUser.Feed"/>, <see cref="InputUser.Inject(EnhancedInputAction, ActionValue)"/> and a recording.
/// </remarks>
[GlobalClass]
public sealed partial class InputTester : RefCounted
{
    private readonly VirtualHardware _hardware = new();
    private readonly List<InputFrameSnapshot> _captures = new();
    private readonly System.Collections.ObjectModel.ReadOnlyCollection<InputFrameSnapshot> _capturesView;
    [IgnoreMember]
    private EnhancedInput _host;
    [IgnoreMember]
    private InputUser _user;
    [IgnoreMember]
    private bool _ticking, _closeAfterTick;

    // The user's clock, in microseconds: starts at one second (0 means "no time" to the runtime) and moves on only by
    // the steps ticked. It is the time ticked so far, rounded once, not a sum of rounded steps: 1/60 s steps stay in
    // line with the user's input time however long a test runs.
    private const ulong ClockStartUsec = 1_000_000;
    [IgnoreMember]
    private ulong _clockUsec = ClockStartUsec;
    [IgnoreMember]
    private double _tickedSeconds;

    // Far beyond any test (about 3,000 years), and well inside what a microsecond clock holds.
    private const double MaxTickedSeconds = 1e11;

    /// <summary>A tester with a host and user of its own, with no contexts (push them on <see cref="User"/>).</summary>
    public InputTester() : this(null) { }

    /// <summary>A tester whose user has <paramref name="configuration"/> loaded, its startup contexts active.</summary>
    public InputTester(EnhancedInputConfig configuration)
    {
        _capturesView = _captures.AsReadOnly();
        _host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        _host.AddBackend(_hardware);
        // Virtual devices come through the route; keys, mouse and pads only through Feed.
        _user = _host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice));
        _user.State.Runtime.Clock = () => _clockUsec;
        if (configuration != null) _user.LoadConfiguration(configuration);
    }

    /// <summary>The tester's host (ticked only by <see cref="Tick"/>).</summary>
    public EnhancedInput Host => Live._host;

    /// <summary>The tester's user: push contexts, read actions, inject values, record.</summary>
    public InputUser User => Live._user;

    /// <summary>The seconds one <see cref="Tick"/> covers (1/60 by default).</summary>
    public double StepSeconds
    {
        get => _step;
        set
        {
            if (!(value >= 0) || double.IsInfinity(value)) throw new ArgumentOutOfRangeException(nameof(value), "A step is zero or more seconds.");
            _step = value;
        }
    }

    [IgnoreMember]
    private double _step = 1.0 / 60.0;

    /// <summary>When true, each <see cref="Tick"/> keeps an <see cref="InputFrameSnapshot"/> in <see cref="Captures"/>.</summary>
    public bool CaptureEveryTick { get; set; }

    /// <summary>The captures kept since the last <see cref="ClearCaptures"/> (see <see cref="CaptureEveryTick"/>).</summary>
    public IReadOnlyList<InputFrameSnapshot> Captures => _capturesView;

    /// <summary>Forgets the captures kept so far.</summary>
    public void ClearCaptures() => _captures.Clear();

    [IgnoreMember]
    private InputTester Live => _host != null && IsInstanceValid(_host)
        ? this
        : throw new ObjectDisposedException(nameof(InputTester), "This tester was closed (its host is freed).");

    // ------------------------------------------------------------------
    //  Ticking
    // ------------------------------------------------------------------

    /// <summary>
    /// Ticks the host <paramref name="ticks"/> times, <see cref="StepSeconds"/> each, moving the user's clock on by the
    /// step before each and publishing its process and physics views after each. Zero ticks does nothing. Closing the
    /// tester from a callback during a tick frees the host once that tick returns, and the ticks left are not run.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ticks"/> is negative.</exception>
    /// <exception cref="InvalidOperationException">Called from a callback during one of the tester's own ticks.</exception>
    public InputTester Tick(int ticks = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ticks);
        var host = Live._host;
        if (_ticking) throw new InvalidOperationException("The tester is ticking: tick it again after the callback returns.");
        if (_tickedSeconds + ticks * _step > MaxTickedSeconds)
            throw new ArgumentOutOfRangeException(nameof(ticks), ticks, "The tester's clock would pass 10^11 seconds.");
        _ticking = true;
        try
        {
            for (int i = 0; i < ticks && !_closeAfterTick; i++)
            {
                _tickedSeconds += _step;
                _clockUsec = ClockStartUsec + (ulong)Math.Round(_tickedSeconds * 1_000_000.0);
                host.Tick(_step);
                if (_closeAfterTick || !IsInstanceValid(host)) break;
                host.PublishFrames(InputLoop.Physics);
                host.PublishFrames(InputLoop.Process);
                if (CaptureEveryTick) _captures.Add(_user.CaptureTick());
            }
        }
        finally
        {
            _ticking = false;
            if (_closeAfterTick) Close();
        }
        return this;
    }

    /// <summary>
    /// Ticks for <paramref name="seconds"/>, in whole steps (rounded to the nearest, at least one for a positive time).
    /// Zero, or a step of zero, does nothing.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative, not a number, infinite, or
    /// more steps than a tick count holds.</exception>
    public InputTester TickFor(double seconds)
    {
        if (!(seconds >= 0) || double.IsInfinity(seconds))
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "A time is zero or more seconds.");
        if (seconds == 0 || _step <= 0) return this;
        double steps = Math.Round(seconds / _step);
        if (steps > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "More steps than one call ticks; tick in parts.");
        return Tick(Math.Max(1, (int)steps));
    }

    // ------------------------------------------------------------------
    //  Keyboard, mouse and pads (fed to the user as events)
    // ------------------------------------------------------------------

    /// <summary>Presses a key (by its physical location, as bindings read keys by default).</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="key"/> is no key: neither a named <see cref="Key"/> nor a Unicode character.</exception>
    public InputTester Press(Key key) => Feed(new InputEventKey { PhysicalKeycode = Valid.Checked(key), Keycode = key, Pressed = true });

    /// <summary>Releases a key.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="key"/> is no key.</exception>
    public InputTester Release(Key key) => Feed(new InputEventKey { PhysicalKeycode = Valid.Checked(key), Keycode = key, Pressed = false });

    /// <summary>Presses a key for one tick: press, tick, release, tick.</summary>
    public InputTester Tap(Key key) => Press(key).Tick().Release(key).Tick();

    /// <summary>Presses a mouse button.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="button"/> is no mouse button.</exception>
    public InputTester Press(MouseButton button) => Feed(new InputEventMouseButton { ButtonIndex = Valid.Checked(button), Pressed = true });

    /// <summary>Releases a mouse button.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="button"/> is no mouse button.</exception>
    public InputTester Release(MouseButton button) => Feed(new InputEventMouseButton { ButtonIndex = Valid.Checked(button), Pressed = false });

    /// <summary>Moves the mouse by <paramref name="relative"/> pixels.</summary>
    public InputTester MoveMouse(Vector2 relative) => Feed(new InputEventMouseMotion { Relative = relative, ScreenRelative = relative });

    /// <summary>Presses a pad button on pad <paramref name="pad"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="button"/> is no pad button (0 to <c>JoyButton.Max</c> − 1).</exception>
    public InputTester Press(JoyButton button, int pad = 0) => Feed(new InputEventJoypadButton { ButtonIndex = Valid.Checked(button), Pressed = true, Device = pad });

    /// <summary>Releases a pad button.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="button"/> is no pad button.</exception>
    public InputTester Release(JoyButton button, int pad = 0) => Feed(new InputEventJoypadButton { ButtonIndex = Valid.Checked(button), Pressed = false, Device = pad });

    // Scripts pass these as ints, so any number arrives: one that names no key or button is refused, not fed. In a class of
    // their own: Godot lets scripts call every method of the tester itself, private ones too.
    private static class Valid
    {
        internal static Key Checked(Key key)
            => Enum.IsDefined(key) && key != Key.None || key > 0 && (long)key <= 0x10FFFF ? key
                : throw new ArgumentOutOfRangeException(nameof(key), key, "not a key (a Key value or a Unicode character).");

        internal static MouseButton Checked(MouseButton button)
            => Enum.IsDefined(button) && button != MouseButton.None ? button : throw new ArgumentOutOfRangeException(nameof(button), button, "not a mouse button.");

        internal static JoyButton Checked(JoyButton button)
            => button >= 0 && button < JoyButton.Max ? button : throw new ArgumentOutOfRangeException(nameof(button), button, "not a joypad button.");
    }

    /// <summary>Sets a pad axis (−1…1 for a stick, 0…1 for a trigger).</summary>
    public InputTester SetAxis(JoyAxis axis, float value, int pad = 0)
    {
        if (axis < 0 || axis >= JoyAxis.Max) throw new ArgumentOutOfRangeException(nameof(axis), axis, "not a joypad axis.");
        return Feed(new InputEventJoypadMotion { Axis = axis, AxisValue = value, Device = pad });
    }

    /// <summary>Gives the user any event, as the methods above do.</summary>
    public InputTester Feed(InputEvent @event)
    {
        ArgumentNullException.ThrowIfNull(@event);
        Live._user.Feed(@event);
        return this;
    }

    // ------------------------------------------------------------------
    //  Virtual devices (a backend of the tester's own)
    // ------------------------------------------------------------------

    /// <summary>
    /// Connects a virtual device of <paramref name="deviceType"/> ("wheel", "pedals"…): bindings read its controls with
    /// <c>@type:control</c> sources. Optionally a <paramref name="guid"/>, to test a device's identity across reconnects.
    /// </summary>
    public InputDeviceInfo AddDevice(string deviceType, string name = null, string guid = null)
    {
        if (string.IsNullOrEmpty(deviceType)) throw new ArgumentException("A device type is required.", nameof(deviceType));
        _ = Live;
        return _hardware.Add(deviceType, name ?? deviceType, guid);
    }

    /// <summary>Sets a control of a virtual device (a button 0 or 1, an axis, up to four components).</summary>
    public InputTester SetControl(InputDeviceInfo device, string control, Vector4 value)
    {
        _ = Live;
        _hardware.Set(device, control, value);
        return this;
    }

    /// <inheritdoc cref="SetControl(InputDeviceInfo, string, Vector4)"/>
    public InputTester SetControl(InputDeviceInfo device, string control, float value) => SetControl(device, control, new Vector4(value, 0f, 0f, 0f));

    /// <inheritdoc cref="SetControl(InputDeviceInfo, string, Vector4)"/>
    public InputTester SetControl(InputDeviceInfo device, string control, Vector2 value) => SetControl(device, control, new Vector4(value.X, value.Y, 0f, 0f));

    /// <summary>Disconnects a virtual device: actions reading it end, as for an unplugged pad.</summary>
    public InputTester RemoveDevice(InputDeviceInfo device)
    {
        _ = Live;
        _hardware.Remove(device);
        return this;
    }

    private sealed class VirtualHardware : InputBackend
    {
        private readonly Dictionary<InputDeviceInfo, (string Type, int Index)> _devices = new();
        private readonly Dictionary<string, int> _next = new(StringComparer.Ordinal);

        public override string Name => "InputTester";

        public InputDeviceInfo Add(string type, string name, string guid)
        {
            _next.TryGetValue(type, out int index);
            _next[type] = index + 1;
            var device = AddDevice(type, index, name, guid);
            if (device != null) _devices[device] = (type, index);
            return device;
        }

        public void Set(InputDeviceInfo device, string control, Vector4 value)
        {
            if (device == null || !_devices.TryGetValue(device, out var at)) throw new ArgumentException("Not a device of this tester.", nameof(device));
            if (string.IsNullOrEmpty(control)) throw new ArgumentException("A control name is required.", nameof(control));
            SetControl(at.Type, at.Index, control, value);
        }

        public void Remove(InputDeviceInfo device)
        {
            if (device == null || !_devices.Remove(device, out var at)) return;
            RemoveDevice(at.Type, at.Index);
        }
    }

    // ------------------------------------------------------------------
    //  Lifetime
    // ------------------------------------------------------------------

    /// <summary>
    /// Frees the tester's host (and so its user). Every member throws afterwards. Calling it again does nothing. From a
    /// callback during a tick, the host is freed once that tick returns.
    /// </summary>
    public void Close()
    {
        if (_ticking)
        {
            _closeAfterTick = true;
            return;
        }
        _closeAfterTick = false;
        if (_host != null && IsInstanceValid(_host)) _host.Free();
        _host = null;
        _user = null;
        _captures.Clear();
    }

    /// <summary>Closes the tester, then disposes the wrapper (Godot's), so <c>using</c> frees its host.</summary>
    [IgnoreMember]
    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing) Close();
        }
        finally { base.Dispose(disposing); }
    }

    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    // The GDScript forms never throw: a closed tester or a wrong argument reports an error and gives false (or null).
    [IgnoreMember]
    private bool IsLive => _host != null && IsInstanceValid(_host);

    private bool Script(string method, Action work)
    {
        if (!IsLive)
        {
            GD.PushError($"[GodotEnhancedInput] tester.{method}: the tester is closed.");
            return false;
        }
        try
        {
            work();
            return true;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            GD.PushError($"[GodotEnhancedInput] tester.{method}: {e.Message}");
            return false;
        }
    }

    /// <summary>GDScript: the tester's user. Null, with an error, once closed (C# <see cref="User"/> throws).</summary>
    public InputUser get_user() => Alive("get_user") ? _user : null;

    /// <summary>GDScript: the tester's host. Null, with an error, once closed (C# <see cref="Host"/> throws).</summary>
    public EnhancedInput get_host() => Alive("get_host") ? _host : null;

    [IgnoreMember]

    private bool Alive(string method)
    {
        if (IsLive) return true;
        GD.PushError($"[GodotEnhancedInput] tester.{method}: the tester is closed.");
        return false;
    }

    /// <summary>GDScript: loads a configuration on the user (its startup contexts become active). False, with an error, once closed.</summary>
    public bool load_configuration(EnhancedInputConfig configuration) => Script("load_configuration", () => _user.LoadConfiguration(configuration));

    /// <summary>GDScript: sets the seconds one tick covers. False, with an error, for a negative or infinite step (nothing changes).</summary>
    public bool set_step_seconds(double seconds)
    {
        try
        {
            StepSeconds = seconds;
            return true;
        }
        catch (ArgumentOutOfRangeException e)
        {
            GD.PushError($"[GodotEnhancedInput] tester.set_step_seconds: {e.Message}");
            return false;
        }
    }

    /// <summary>GDScript: ticks <paramref name="ticks"/> times (<see cref="Tick"/>). False, with an error, for a negative count, from a callback during a tick, or once closed.</summary>
    public bool tick(int ticks) => Script("tick", () => Tick(ticks));

    /// <summary>GDScript: ticks for a time, in whole steps (<see cref="TickFor"/>). False, with an error, for a negative or infinite time, or once closed.</summary>
    public bool tick_for(double seconds) => Script("tick_for", () => TickFor(seconds));

    /// <summary>GDScript: presses a key (a <c>Key</c> value, e.g. <c>KEY_SPACE</c>; <see cref="Press(Key)"/>).</summary>
    public bool press_key(Key key) => Script("press_key", () => Press(key));

    /// <summary>GDScript: releases a key (<see cref="Release(Key)"/>).</summary>
    public bool release_key(Key key) => Script("release_key", () => Release(key));

    /// <summary>GDScript: presses a key for one tick (<see cref="Tap"/>: press, tick, release, tick).</summary>
    public bool tap_key(Key key) => Script("tap_key", () => Tap(key));

    /// <summary>GDScript: presses a mouse button (<see cref="Press(MouseButton)"/>).</summary>
    public bool press_mouse(MouseButton button) => Script("press_mouse", () => Press(button));

    /// <summary>GDScript: releases a mouse button (<see cref="Release(MouseButton)"/>).</summary>
    public bool release_mouse(MouseButton button) => Script("release_mouse", () => Release(button));

    /// <summary>GDScript: moves the mouse by a number of pixels.</summary>
    public bool move_mouse(Vector2 relative) => Script("move_mouse", () => MoveMouse(relative));

    /// <summary>GDScript: presses a pad button on a pad (<see cref="Press(JoyButton, int)"/>).</summary>
    public bool press_button(JoyButton button, int pad) => Script("press_button", () => Press(button, pad));

    /// <summary>GDScript: releases a pad button (<see cref="Release(JoyButton, int)"/>).</summary>
    public bool release_button(JoyButton button, int pad) => Script("release_button", () => Release(button, pad));

    /// <summary>GDScript: sets a pad axis.</summary>
    public bool set_axis(JoyAxis axis, float value, int pad) => Script("set_axis", () => SetAxis(axis, value, pad));

    /// <summary>GDScript: gives the user an event. False, with an error, without an event or once closed.</summary>
    public bool feed(InputEvent @event) => Script("feed", () => Feed(@event));

    /// <summary>GDScript: connects a virtual device ("" for no name or guid). Null, with an error, without a type or once closed.</summary>
    public InputDeviceInfo add_device(string device_type, string name, string guid)
    {
        InputDeviceInfo device = null;
        Script("add_device", () => device = AddDevice(device_type, string.IsNullOrEmpty(name) ? null : name, string.IsNullOrEmpty(guid) ? null : guid));
        return device;
    }

    /// <summary>
    /// GDScript: sets a control of a virtual device (a number, a bool, a Vector2, a Vector3 or a Vector4). False, with
    /// an error, for another value, a device not of this tester, no control name, or once closed.
    /// </summary>
    public bool set_control(InputDeviceInfo device, string control, Variant value)
    {
        if (!ScriptReads.Numbers(value, out var rotation, out var numbers) || rotation != null)
        {
            GD.PushError($"[GodotEnhancedInput] tester.set_control: expected a number, a bool or a vector; got {value.VariantType}.");
            return false;
        }
        return Script("set_control", () => SetControl(device, control, numbers));
    }

    /// <summary>GDScript: disconnects a virtual device. False, with an error, once closed.</summary>
    public bool remove_device(InputDeviceInfo device) => Script("remove_device", () => RemoveDevice(device));

    /// <summary>GDScript: the captures kept.</summary>
    public Godot.Collections.Array<InputFrameSnapshot> get_captures() => new(_captures);
}
