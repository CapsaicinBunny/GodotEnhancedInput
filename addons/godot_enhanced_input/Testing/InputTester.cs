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
public sealed partial class InputTester : RefCounted, IScriptCalls
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    bool IScriptCalls.ScriptRefused(string method, Exception error)
    {
        GD.PushError($"[GodotEnhancedInput] tester.{method}: {error.Message}");
        return true;
    }

    bool IScriptCalls.ScriptOpen(string method)
    {
        if (_host != null && IsInstanceValid(_host)) return true;
        GD.PushError($"[GodotEnhancedInput] tester.{method}: the tester is closed.");
        return false;
    }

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

    /// <summary>The tester's host (ticked only by <see cref="Tick"/>). GDScript's <c>get_host()</c> answers null once the tester is closed, where this throws.</summary>
    [IgnoreMember]
    [ScriptBind("get_host", Via = nameof(ScriptHost))]
    public EnhancedInput Host => Live._host;

    /// <summary>The tester's user: push contexts, read actions, inject values, record. GDScript's <c>get_user()</c> answers null once the tester is closed, where this throws.</summary>
    [IgnoreMember]
    [ScriptBind("get_user", Via = nameof(ScriptUser))]
    public InputUser User => Live._user;

    /// <summary>The seconds one <see cref="Tick"/> covers (1/60 by default).</summary>
    [IgnoreMember]
    [UserChange]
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
    [IgnoreMember]
    public bool CaptureEveryTick { get; set; }

    /// <summary>The captures kept since the last <see cref="ClearCaptures"/> (see <see cref="CaptureEveryTick"/>).</summary>
    [ScriptBind("get_captures", Via = nameof(ScriptGetCaptures))]
    public IReadOnlyList<InputFrameSnapshot> Captures => _capturesView;

    /// <summary>Forgets the captures kept so far.</summary>
    [IgnoreMember]
    public void ClearCaptures() => _captures.Clear();

    [IgnoreMember]
    private bool IsOpen => _host != null && IsInstanceValid(_host);

    [IgnoreMember]
    private InputTester Live => IsOpen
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
    [IgnoreMember]
    [UserChange]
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
    [IgnoreMember]
    [UserChange]
    [ScriptBind("tick_for", Via = nameof(ScriptTickFor))]
    public InputTester TickFor(double seconds)
    {
        if (!(seconds >= 0) || double.IsInfinity(seconds))
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "A time is zero or more seconds.");
        if (seconds == 0 || _step <= 0) return this;
        double steps = Math.Round(seconds / _step);
        if (steps > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "More steps than one call ticks; tick in parts.");
        return Tick(Math.Max(1, (int)steps));
    }

    // tick_for (Via): refused on a closed tester, as before generation, even for a time that ticks nothing (C# returns).
    [IgnoreMember]
    private bool ScriptTickFor(double seconds, string method)
    {
        _ = Live;
        TickFor(seconds);
        return true;
    }

    // ------------------------------------------------------------------
    //  Keyboard, mouse and pads (fed to the user as events)
    // ------------------------------------------------------------------

    /// <summary>Presses a key (by its physical location, as bindings read keys by default).</summary>
    [IgnoreMember]
    [UserChange]
    [ScriptBind("press_key")]
    public InputTester Press(Key key) => Feed(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = true });

    /// <summary>Releases a key.</summary>
    [IgnoreMember]
    [UserChange]
    [ScriptBind("release_key")]
    public InputTester Release(Key key) => Feed(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = false });

    /// <summary>Presses a key for one tick: press, tick, release, tick.</summary>
    [IgnoreMember]
    [UserChange]
    [ScriptBind("tap_key")]
    public InputTester Tap(Key key) => Press(key).Tick().Release(key).Tick();

    /// <summary>Presses a mouse button.</summary>
    [IgnoreMember]
    [UserChange]
    [ScriptBind("press_mouse")]
    public InputTester Press(MouseButton button) => Feed(new InputEventMouseButton { ButtonIndex = button, Pressed = true });

    /// <summary>Releases a mouse button.</summary>
    [IgnoreMember]
    [UserChange]
    [ScriptBind("release_mouse")]
    public InputTester Release(MouseButton button) => Feed(new InputEventMouseButton { ButtonIndex = button, Pressed = false });

    /// <summary>Moves the mouse by <paramref name="relative"/> pixels.</summary>
    [IgnoreMember]
    [UserChange]
    public InputTester MoveMouse(Vector2 relative) => Feed(new InputEventMouseMotion { Relative = relative, ScreenRelative = relative });

    /// <summary>Presses a pad button on pad <paramref name="pad"/>.</summary>
    [IgnoreMember]
    [UserChange]
    [ScriptBind("press_button")]
    public InputTester Press(JoyButton button, int pad = 0) => Feed(new InputEventJoypadButton { ButtonIndex = button, Pressed = true, Device = pad });

    /// <summary>Releases a pad button.</summary>
    [IgnoreMember]
    [UserChange]
    [ScriptBind("release_button")]
    public InputTester Release(JoyButton button, int pad = 0) => Feed(new InputEventJoypadButton { ButtonIndex = button, Pressed = false, Device = pad });

    /// <summary>Sets a pad axis (−1…1 for a stick, 0…1 for a trigger).</summary>
    [IgnoreMember]
    [UserChange]
    public InputTester SetAxis(JoyAxis axis, float value, int pad = 0)
    {
        if (axis < 0 || axis >= JoyAxis.Max) throw new ArgumentOutOfRangeException(nameof(axis), axis, "not a joypad axis.");
        return Feed(new InputEventJoypadMotion { Axis = axis, AxisValue = value, Device = pad });
    }

    /// <summary>Gives the user any event, as the methods above do.</summary>
    [IgnoreMember]
    [UserChange]
    [ScriptBind("feed", Via = nameof(ScriptFeed))]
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
    [IgnoreMember]
    [UserChange]
    [ScriptBind("add_device", Via = nameof(ScriptAddDevice))]
    public InputDeviceInfo AddDevice(string deviceType, string name = null, string guid = null)
    {
        if (string.IsNullOrEmpty(deviceType)) throw new ArgumentException("A device type is required.", nameof(deviceType));
        _ = Live;
        return _hardware.Add(deviceType, name ?? deviceType, guid);
    }

    /// <summary>Sets a control of a virtual device (a button 0 or 1, an axis, up to four components).</summary>
    [IgnoreMember]
    [UserChange]
    [ScriptBind("set_control", Via = nameof(ScriptSetControl))]
    public InputTester SetControl(InputDeviceInfo device, string control, Vector4 value)
    {
        _ = Live;
        _hardware.Set(device, control, value);
        return this;
    }

    /// <inheritdoc cref="SetControl(InputDeviceInfo, string, Vector4)"/>
    [IgnoreMember]
    public InputTester SetControl(InputDeviceInfo device, string control, float value) => SetControl(device, control, new Vector4(value, 0f, 0f, 0f));

    /// <inheritdoc cref="SetControl(InputDeviceInfo, string, Vector4)"/>
    [IgnoreMember]
    public InputTester SetControl(InputDeviceInfo device, string control, Vector2 value) => SetControl(device, control, new Vector4(value.X, value.Y, 0f, 0f));

    /// <summary>Disconnects a virtual device: actions reading it end, as for an unplugged pad.</summary>
    [IgnoreMember]
    [UserChange]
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
    [IgnoreMember]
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
    //  GDScript: generated from the members above (a closed tester or a refused argument reports an error and
    //  answers false or null); these adapters keep the forms scripts give differently.
    // ------------------------------------------------------------------

    // add_device: "" for no name or guid. A closed tester is reported as closed before the device type is checked, as
    // before generation (412ac615; owner's Step 4 decision 4).
    [IgnoreMember]
    private InputDeviceInfo ScriptAddDevice(string deviceType, string name, string guid, string method)
        => ((IScriptCalls)this).ScriptOpen(method)
            ? AddDevice(deviceType, string.IsNullOrEmpty(name) ? null : name, string.IsNullOrEmpty(guid) ? null : guid)
            : null;

    // feed: whether the event was given. A closed tester is reported as closed before the event is checked (as above).
    [IgnoreMember]
    private bool ScriptFeed(InputEvent @event, string method)
    {
        if (!((IScriptCalls)this).ScriptOpen(method)) return false;
        Feed(@event);
        return true;
    }

    // get_host, get_user: null once closed, quietly, as before generation (a read, not a refused call).
    [IgnoreMember]
    private EnhancedInput ScriptHost(string method) => IsOpen ? _host : null;

    [IgnoreMember]
    private InputUser ScriptUser(string method) => IsOpen ? _user : null;

    // set_control: a number, a bool, a Vector2, a Vector3 or a Vector4; false, with an error, for another value.
    [IgnoreMember]
    private bool ScriptSetControl(InputDeviceInfo device, string control, Variant value, string method)
    {
        if (!ScriptReads.Numbers(value, out var rotation, out var numbers) || rotation != null)
            throw new ArgumentException($"expected a number, a bool or a vector; got {value.VariantType}.", nameof(value));
        SetControl(device, control, numbers);
        return true;
    }

    // get_captures: the captures kept.
    [IgnoreMember]
    private Godot.Collections.Array<InputFrameSnapshot> ScriptGetCaptures(string method) => new(_captures);

    [IgnoreMember]
    [UserChange]
    [ScriptEntry("load_configuration", "GDScript: loads a configuration on the tester's user (its startup contexts become active); C# calls the user's <see cref=\"InputUser.LoadConfiguration\"/>. False, with an error, once closed.")]
    private bool ScriptLoadConfiguration(EnhancedInputConfig configuration, string method)
    {
        Live._user.LoadConfiguration(configuration);
        return true;
    }
}
