using Godot;

namespace GodotEnhancedInput.Tests.Samples;

/// <summary>
/// Runs a sample scene the way the game runs it: the scene is instanced into the real tree, input goes through
/// Godot's own path (<see cref="Input.ParseInputEvent"/>), and real engine frames run, so the autoload ticks and the
/// sample's own <c>_Process</c> / <c>_PhysicsProcess</c> read it. Nothing here reaches into the plugin's internals.
/// </summary>
public sealed class SampleRig : IDisposable
{
    public const double Dt = 1.0 / 60.0;
    private readonly EngineFixture _fixture;
    private readonly HashSet<Key> _heldKeys = new();
    private readonly HashSet<(JoyButton, int)> _heldButtons = new();
    private readonly TickMode _previousTickMode;
    private readonly EngineErrorLog _errors = new();
    /// <summary>Errors Godot reported while the sample ran (script errors, escaped exceptions, push_error).</summary>
    internal IReadOnlyList<EngineErrorLog.Entry> Errors => _errors.Entries;
    public Node Root { get; }

    public SampleRig(EngineFixture fixture, string scenePath) : this(fixture)
    {
        var scene = ResourceLoader.Load<PackedScene>(scenePath);
        if (scene == null) throw new InvalidOperationException($"{scenePath} did not load");
        Root = scene.Instantiate();
        fixture.Tree.Root.AddChild(Root);
        Frame();
    }

    public SampleRig(EngineFixture fixture, Node root) : this(fixture)
    {
        Root = root;
        fixture.Tree.Root.AddChild(Root);
        Frame();
    }

    // TickMode.Auto times its ticks on the wall clock, so frames run faster than real time (as here, or under
    // --fixed-fps or Movie Maker) make holds and taps far too slow. Physics mode ticks with the physics step's delta;
    // the autoload is the first node, so its step runs before the sample's own _PhysicsProcess.
    private SampleRig(EngineFixture fixture)
    {
        _fixture = fixture;
        OS.AddLogger(_errors);
        _previousTickMode = EnhancedInput.Instance.TickMode;
        EnhancedInput.Instance.TickMode = TickMode.Physics;
        // Pads faked with NotifyJoypadConnection are unknown to headless Godot: the host's periodic check of the
        // connected pads would find them gone and unplug them mid-test.
        _previousDeviceCheck = EnhancedInput.Instance.DeviceCheckSeconds;
        EnhancedInput.Instance.DeviceCheckSeconds = 1e9;
    }

    private readonly double _previousDeviceCheck;

    public T Get<T>() where T : Node => (T)Root;

    public SampleRig Frame(int count = 1)
    {
        for (int i = 0; i < count; i++) _fixture.Frame(Dt);
        return this;
    }

    public SampleRig For(double seconds) => Frame((int)Math.Ceiling(seconds / Dt - 1e-9));

    public SampleRig Key(Key key, bool pressed)
    {
        if (pressed) _heldKeys.Add(key); else _heldKeys.Remove(key);
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = pressed });
        return this;
    }

    public SampleRig Press(Key key) => Key(key, true);
    public SampleRig Release(Key key) => Key(key, false);
    public SampleRig Tap(Key key) => Press(key).Frame().Release(key).Frame();

    public SampleRig Button(JoyButton button, bool pressed, int device = 0)
    {
        if (pressed) _heldButtons.Add((button, device)); else _heldButtons.Remove((button, device));
        Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = button, Pressed = pressed, Device = device, Pressure = pressed ? 1 : 0 });
        return this;
    }

    public SampleRig Axis(JoyAxis axis, float value, int device = 0)
    {
        Input.ParseInputEvent(new InputEventJoypadMotion { Axis = axis, AxisValue = value, Device = device });
        return this;
    }

    public void Dispose()
    {
        foreach (var key in _heldKeys.ToList()) Key(key, false);
        foreach (var (button, device) in _heldButtons.ToList()) Button(button, false, device);
        Frame();
        if (GodotObject.IsInstanceValid(Root))
        {
            Root.GetParent()?.RemoveChild(Root);
            Root.Free();
        }
        _fixture.Frame(Dt);
        EnhancedInput.Instance.TickMode = _previousTickMode;
        EnhancedInput.Instance.DeviceCheckSeconds = _previousDeviceCheck;
        OS.RemoveLogger(_errors);
        // A pad faked with NotifyJoypadConnection is unknown to Godot, which says so when asked for its details.
        var errors = _errors.Entries.Where(e => e.Function != "get_joy_info").ToList();
        if (errors.Count > 0 && !AllowErrors)
            throw new InvalidOperationException("the sample reported errors:\n" + string.Join("\n", errors.Select(e => e.ToString()).Distinct()));
    }

    /// <summary>Set by a test that expects the sample to report errors.</summary>
    public bool AllowErrors { get; set; }
}
