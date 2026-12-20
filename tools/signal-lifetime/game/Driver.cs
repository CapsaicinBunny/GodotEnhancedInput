using System;
using System.Collections.Generic;
using System.Threading;
using Godot;
using GodotEnhancedInput;

// #169: the add-on's signals and script calls under ordinary gameplay, in the official Godot .NET player, with the
// add-on installed as a game installs it. Several players, each on a pad, play while devices drop and come back,
// routes change, bindings are rebound, control schemes switch, contexts are pushed, custom predicates run and players
// join and leave. Every add-on signal is heard four ways, in this order: a method of a node (a direct Godot
// connection), a Callable.From lambda, the typed C# event, and GDScript (Watcher.gd, which also polls the collection
// methods every frame). For each signal, each listener keeps a count and an order-sensitive hash of the argument
// identities it received. Every emission reaches every listener in turn, so all four must agree: a listener behind
// the others is a lost callback, a different hash a wrong or reordered argument.
// Usage: godot --headless --path . -- <gc> <frames> [players]
//   gc: alloc   (short-lived arrays every frame: the collector runs on its own, as in a game)
//       collect (diagnostic: a thread collects and drains finalizers all the time, beside the main thread)
public partial class Driver : Node
{
    public static readonly string[] Signals =
    {
        "UnclaimedDeviceUsed", "DeviceConnectionChanged", "UserCreated", "UserClosed",
        "DeviceLost", "DeviceRegained", "RouteChanged", "ActionStarted", "ActionTriggered", "ActionCompleted",
        "SequenceEvent", "Closed", "RebindCaptured", "ControlSchemeChanged", "CaptureCompleted",
    };
    private const long P = 2147483647;
    private const int UnclaimedPad = 7;
    private static readonly string[] Kinds = { "direct", "lambda", "typed", "gdscript" };

    private readonly Dictionary<string, long>[] _count = { new(), new(), new() };
    private readonly Dictionary<string, long>[] _hash = { new(), new(), new() };
    private readonly Dictionary<string, long> _expected = new();
    private int _wrong, _badValues;
    private Key _capturing;

    private string _gc = "alloc";
    private int _frames = 3000, _players = 4, _frame;
    private EnhancedInput _host;
    private Node _watcher;
    private readonly List<Player> _users = new();
    private readonly Random _random = new(169);
    private readonly byte[][] _ring = new byte[64][];
    private int _ringAt, _collectorStop;
    private Thread _collector;
    private readonly System.Diagnostics.Stopwatch _clock = new();
    private readonly Key[] _rebindKeys = { Key.J, Key.K };
    private int _rebinds;
    // The HUD scene (Hud.gd), replaced every HudFrames frames as a game changes scenes.
    private const int HudFrames = 300;
    private PackedScene _hudScene;
    private Node _hud;
    private long _hudCalls, _hudReads, _huds;

    private sealed class Player
    {
        public InputUser User;
        public int Pad;
        public InputDeviceInfo Device;
        public EnhancedInputAction Jump;
        public InputControlScheme Keys, PadScheme;
        public bool Manual;
    }

    public static long Mix(long h, long v) => (h * 31 + (v & 0x7FFFFFFFFFFFFFFF) % P) % P;
    private static long Id(GodotObject o) => o == null ? 0 : (long)o.GetInstanceId();

    private void Heard(int kind, string signal, long a = 0, long b = 0)
    {
        _count[kind][signal] = _count[kind].GetValueOrDefault(signal) + 1;
        long h = _hash[kind].GetValueOrDefault(signal);
        _hash[kind][signal] = Mix(Mix(h, a), b);
    }

    private void Expect(string signal, int n = 1) => _expected[signal] = _expected.GetValueOrDefault(signal) + n;

    public override void _Ready()
    {
        string[] args = OS.GetCmdlineUserArgs();
        if (args.Length > 0) _gc = args[0];
        if (args.Length > 1) _frames = int.Parse(args[1]);
        if (args.Length > 2) _players = int.Parse(args[2]);
        _host = EnhancedInput.Instance;
        _watcher = GetNode("Watcher");
        _hudScene = GD.Load<PackedScene>("res://Hud.tscn");
        Listen(_host);
        for (int i = 0; i < _players; i++) AddPlayer(i);
        _host.NotifyJoypadConnection(UnclaimedPad, true, "guid-unclaimed", "serial-unclaimed", "Spare pad");
        Expect("DeviceConnectionChanged");
        if (_gc == "collect")
        {
            _collector = new Thread(() =>
            {
                while (Volatile.Read(ref _collectorStop) == 0)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    Thread.Sleep(1);
                }
            })
            { IsBackground = true, Name = "collector" };
            _collector.Start();
        }
        Console.WriteLine($"GAME start gc={_gc} frames={_frames} players={_players} godot={Engine.GetVersionInfo()["string"]} dotnet={System.Environment.Version} os={OS.GetName()}");
        _clock.Start();
    }

    // ------------------------------------------------------------------ listeners

    private void Listen(EnhancedInput host)
    {
        host.Connect(EnhancedInput.SignalName.UnclaimedDeviceUsed, new Callable(this, MethodName.OnUnclaimedDeviceUsed));
        host.Connect(EnhancedInput.SignalName.UnclaimedDeviceUsed, Callable.From((InputDeviceInfo d, InputEvent e) => Heard(1, "UnclaimedDeviceUsed", Id(d), Id(e))));
        host.UnclaimedDeviceUsed += (d, e) => { Heard(2, "UnclaimedDeviceUsed", Id(d), Id(e)); if (d == null || e == null) _wrong++; };

        host.Connect(EnhancedInput.SignalName.DeviceConnectionChanged, new Callable(this, MethodName.OnDeviceConnectionChanged));
        host.Connect(EnhancedInput.SignalName.DeviceConnectionChanged, Callable.From((InputDeviceInfo d, bool c) => Heard(1, "DeviceConnectionChanged", Id(d), c ? 1 : 2)));
        host.DeviceConnectionChanged += (d, c) => { Heard(2, "DeviceConnectionChanged", Id(d), c ? 1 : 2); if (d == null) _wrong++; };

        host.Connect(EnhancedInput.SignalName.UserCreated, new Callable(this, MethodName.OnUserCreated));
        host.Connect(EnhancedInput.SignalName.UserCreated, Callable.From((InputUser u) => Heard(1, "UserCreated", Id(u))));
        host.UserCreated += u => { Heard(2, "UserCreated", Id(u)); if (u == null) _wrong++; };

        host.Connect(EnhancedInput.SignalName.UserClosed, new Callable(this, MethodName.OnUserClosed));
        host.Connect(EnhancedInput.SignalName.UserClosed, Callable.From((InputUser u) => Heard(1, "UserClosed", Id(u))));
        host.UserClosed += u => { Heard(2, "UserClosed", Id(u)); if (u == null) _wrong++; };
    }

    private void Listen(InputUser user, Player p)
    {
        user.Connect(InputUser.SignalName.DeviceLost, new Callable(this, MethodName.OnDeviceLost));
        user.Connect(InputUser.SignalName.DeviceLost, Callable.From((InputDeviceInfo d) => Heard(1, "DeviceLost", Id(d))));
        user.DeviceLost += d => { Heard(2, "DeviceLost", Id(d)); if (p != null && !ReferenceEquals(d, p.Device)) _wrong++; };

        user.Connect(InputUser.SignalName.DeviceRegained, new Callable(this, MethodName.OnDeviceRegained));
        user.Connect(InputUser.SignalName.DeviceRegained, Callable.From((InputDeviceInfo d) => Heard(1, "DeviceRegained", Id(d))));
        user.DeviceRegained += d => { Heard(2, "DeviceRegained", Id(d)); if (p != null && !ReferenceEquals(d, p.Device)) _wrong++; };

        user.Connect(InputUser.SignalName.RouteChanged, new Callable(this, MethodName.OnRouteChanged));
        user.Connect(InputUser.SignalName.RouteChanged, Callable.From((InputRoute r) => Heard(1, "RouteChanged", Id(r))));
        user.RouteChanged += r => { Heard(2, "RouteChanged", Id(r)); if (r == null) _wrong++; };

        user.Connect(InputUser.SignalName.ActionStarted, new Callable(this, MethodName.OnActionStarted));
        user.Connect(InputUser.SignalName.ActionStarted, Callable.From((EnhancedInputAction a) => Heard(1, "ActionStarted", Id(a))));
        user.ActionStarted += a => { Heard(2, "ActionStarted", Id(a)); if (p != null && !ReferenceEquals(a, p.Jump)) _wrong++; };

        user.Connect(InputUser.SignalName.ActionTriggered, new Callable(this, MethodName.OnActionTriggered));
        user.Connect(InputUser.SignalName.ActionTriggered, Callable.From((EnhancedInputAction a) => Heard(1, "ActionTriggered", Id(a))));
        user.ActionTriggered += a => { Heard(2, "ActionTriggered", Id(a)); if (p != null && !ReferenceEquals(a, p.Jump)) _wrong++; };

        user.Connect(InputUser.SignalName.ActionCompleted, new Callable(this, MethodName.OnActionCompleted));
        user.Connect(InputUser.SignalName.ActionCompleted, Callable.From((EnhancedInputAction a) => Heard(1, "ActionCompleted", Id(a))));
        user.ActionCompleted += a => { Heard(2, "ActionCompleted", Id(a)); if (p != null && !ReferenceEquals(a, p.Jump)) _wrong++; };

        user.Connect(InputUser.SignalName.SequenceEvent, new Callable(this, MethodName.OnSequenceEvent));
        user.Connect(InputUser.SignalName.SequenceEvent, Callable.From((EnhancedInputAction a, StringName n) => Heard(1, "SequenceEvent", Id(a), n == "landed" ? 1 : 2)));
        user.SequenceEvent += (a, n) => { Heard(2, "SequenceEvent", Id(a), n == "landed" ? 1 : 2); if (a == null) _wrong++; };

        user.Connect(InputUser.SignalName.Closed, new Callable(this, MethodName.OnClosed));
        user.Connect(InputUser.SignalName.Closed, Callable.From(() => Heard(1, "Closed")));
        user.Closed += () => Heard(2, "Closed");

        var rebinding = user.Rebinding;
        rebinding.Connect(InputUserRebinding.SignalName.RebindCaptured, new Callable(this, MethodName.OnRebindCaptured));
        rebinding.Connect(InputUserRebinding.SignalName.RebindCaptured, Callable.From((string id, InputSource s) => Heard(1, "RebindCaptured", Id(s))));
        rebinding.RebindCaptured += (id, s) => { Heard(2, "RebindCaptured", Id(s)); if (s == null) _wrong++; else CheckCaptured(s); };

        var schemes = user.ControlSchemes;
        schemes.Connect(InputUserControlSchemes.SignalName.ControlSchemeChanged, new Callable(this, MethodName.OnControlSchemeChanged));
        schemes.Connect(InputUserControlSchemes.SignalName.ControlSchemeChanged, Callable.From((InputControlScheme s) => Heard(1, "ControlSchemeChanged", Id(s))));
        schemes.ControlSchemeChanged += s => { Heard(2, "ControlSchemeChanged", Id(s)); if (s == null) _wrong++; };
    }

    // A captured source must be the key that was pressed (a copy that lost a property reads as another key or none).
    private void CheckCaptured(InputSource s)
    {
        if (s.Kind != SourceKind.Key || s.Key != _capturing) _badValues++;
    }

    // The direct listeners: methods of this node, called by the engine as any connected method is.
    private void OnUnclaimedDeviceUsed(InputDeviceInfo d, InputEvent e) => Heard(0, "UnclaimedDeviceUsed", Id(d), Id(e));
    private void OnDeviceConnectionChanged(InputDeviceInfo d, bool c) => Heard(0, "DeviceConnectionChanged", Id(d), c ? 1 : 2);
    private void OnUserCreated(InputUser u) => Heard(0, "UserCreated", Id(u));
    private void OnUserClosed(InputUser u) => Heard(0, "UserClosed", Id(u));
    private void OnDeviceLost(InputDeviceInfo d) => Heard(0, "DeviceLost", Id(d));
    private void OnDeviceRegained(InputDeviceInfo d) => Heard(0, "DeviceRegained", Id(d));
    private void OnRouteChanged(InputRoute r) => Heard(0, "RouteChanged", Id(r));
    private void OnActionStarted(EnhancedInputAction a) => Heard(0, "ActionStarted", Id(a));
    private void OnActionTriggered(EnhancedInputAction a) => Heard(0, "ActionTriggered", Id(a));
    private void OnActionCompleted(EnhancedInputAction a) => Heard(0, "ActionCompleted", Id(a));
    private void OnSequenceEvent(EnhancedInputAction a, StringName n) => Heard(0, "SequenceEvent", Id(a), n == "landed" ? 1 : 2);
    private void OnClosed() => Heard(0, "Closed");
    private void OnRebindCaptured(string id, InputSource s) => Heard(0, "RebindCaptured", Id(s));
    private void OnControlSchemeChanged(InputControlScheme s) => Heard(0, "ControlSchemeChanged", Id(s));
    private void OnCaptureCompleted(InputSource s) => Heard(0, "CaptureCompleted", Id(s), s != null ? 1 : 2);

    // ------------------------------------------------------------------ the players

    private void AddPlayer(int i)
    {
        _host.NotifyJoypadConnection(i, true, $"guid-{i}", $"serial-{i}", $"Pad {i}");
        Expect("DeviceConnectionChanged");
        var p = new Player { Pad = i, Device = _host.GetJoypadDevice(i) };
        // Every player's actions and context are built in code, as a game that makes its own does.
        p.Jump = EnhancedInputAction.Create("jump");
        p.Jump.Events.Add(new ActionEventEffect { Kind = SequenceEventKind.Event, Name = "landed", When = ActionEventMoment.Triggered });
        var context = EnhancedInputMappingContext.Create($"player_{i}");
        // A custom predicate on the pad binding: C# for even players, GDScript for odd ones.
        Callable predicate = i % 2 == 0
            ? Callable.From((RuleScope scope) => scope != null)
            : new Callable(_watcher, "allow");
        context.Add(p.Jump, InputSource.ForJoyButton(JoyButton.A), new PressedTrigger()).When(new PredicateCondition { Callable = predicate, Label = "allow" });
        context.Add(p.Jump, InputSource.ForKey(Key.Space), new PressedTrigger()).Rebindable("jump_key");
        p.Keys = InputControlScheme.Create("Keys", DeviceKinds.KeyboardMouse, new[] { "kbm" }, DeviceKinds.KeyboardMouse);
        p.PadScheme = InputControlScheme.Create("Pad", DeviceKinds.Joypad, new[] { "pad" }, DeviceKinds.Joypad);
        var config = new EnhancedInputConfig();
        config.Actions.Add(p.Jump);
        config.Contexts.Add(context);
        config.StartupContexts.Add(context);
        config.ControlSchemes.Add(p.PadScheme);
        config.ControlSchemes.Add(p.Keys);
        Expect("UserCreated");
        p.User = _host.CreateUser(InputRoute.ForDevices(p.Device), new InputUserOptions { Name = $"player{i}", Configuration = config });
        p.User.EmitActionSignals = true;
        Listen(p.User, p);
        _users.Add(p);
    }

    // ------------------------------------------------------------------ gameplay

    public override void _Process(double delta)
    {
        if (_frame < 0) return;
        if (_frame < _frames)
        {
            Play();
            if (_frame % HudFrames == 0) SwapHud();
            Garbage();
            _frame++;
            if (_frame % 500 == 0) Console.WriteLine($"GAME progress {_frame} gen0={GC.CollectionCount(0)} gen2={GC.CollectionCount(2)}");
            return;
        }
        Finish();
    }

    private void Play()
    {
        bool down = (_frame & 1) == 0;
        foreach (var p in _users)
            if (!p.Manual) _host.FeedEvent(new InputEventJoypadButton { Device = p.Pad, ButtonIndex = JoyButton.A, Pressed = down });
        _host.FeedEvent(new InputEventJoypadButton { Device = UnclaimedPad, ButtonIndex = JoyButton.B, Pressed = down });
        if (down) Expect("UnclaimedDeviceUsed");

        var q = _users[_frame % _users.Count];
        switch (_frame / _users.Count % 6)
        {
            case 0:   // the pad drops and comes back
                _host.NotifyJoypadConnection(q.Pad, false);
                _host.NotifyJoypadConnection(q.Pad, true, $"guid-{q.Pad}", $"serial-{q.Pad}", $"Pad {q.Pad}");
                Expect("DeviceConnectionChanged", 2); Expect("DeviceLost"); Expect("DeviceRegained");
                q.Device = _host.GetJoypadDevice(q.Pad);
                break;
            case 1:   // routed away (a menu reads the keyboard), then back to the pad
                if (q.User.TrySetRoute(InputRoute.Manual(), out _)) Expect("RouteChanged");
                if (q.User.TrySetRoute(InputRoute.ForDevices(q.Device), out _)) Expect("RouteChanged");
                break;
            case 2:   // rebinding the jump key
                if (q.User.Rebinding.BeginCapture("jump_key") is { } capture)
                {
                    var key = _rebindKeys[_rebinds++ & 1];
                    _capturing = key;
                    capture.Connect(RebindCapture.SignalName.Completed, new Callable(this, MethodName.OnCaptureCompleted));
                    capture.Connect(RebindCapture.SignalName.Completed, Callable.From((InputSource s) => Heard(1, "CaptureCompleted", Id(s), s != null ? 1 : 2)));
                    capture.Completed += s => { Heard(2, "CaptureCompleted", Id(s), s != null ? 1 : 2); if (s == null) _wrong++; else CheckCaptured(s); };
                    _watcher.Call("watch_capture", capture);
                    q.User.Feed(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
                    q.User.Feed(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
                    Expect("RebindCaptured"); Expect("CaptureCompleted");
                }
                break;
            case 3:   // the control scheme switches and back
                q.User.ControlSchemes.Active = q.Keys;
                q.User.ControlSchemes.Active = q.PadScheme;
                Expect("ControlSchemeChanged", 2);
                break;
            case 4:   // a pause menu context built in code, pushed and released
            {
                var menu = EnhancedInputMappingContext.Create("pause");
                menu.Add(EnhancedInputAction.Create("resume"), InputSource.ForKey(Key.Escape), new PressedTrigger());
                q.User.PushContext(menu).Release();
                break;
            }
            case 5:   // a guest joins and leaves
            {
                Expect("UserCreated"); Expect("UserClosed"); Expect("Closed");
                var guest = _host.CreateUser(InputRoute.Manual(), new InputUserOptions { Name = "guest" });
                Listen(guest, null);
                guest.Close();
                break;
            }
        }
    }

    // A scene change: the old HUD, and every collection it kept, freed; a new one made.
    private void SwapHud()
    {
        if (_hud != null) EndHud();
        _hud = _hudScene.Instantiate();
        AddChild(_hud);
        _huds++;
    }

    private void EndHud()
    {
        using var counts = _hud.Call("counts");
        var pair = counts.AsGodotArray();
        _hudCalls += pair[0].AsInt64();
        _hudReads += pair[1].AsInt64();
        RemoveChild(_hud);
        _hud.Free();
        _hud = null;
    }

    private void Garbage()
    {
        _ = new byte[_random.Next(1, 64) * 1024];
        if (_gc == "alloc")
            for (int k = 0; k < 32; k++) _ring[_ringAt++ & 63] = new byte[32 * 1024];
    }

    // ------------------------------------------------------------------ the verdict

    private void Finish()
    {
        _frame = -1;
        Volatile.Write(ref _collectorStop, 1);
        _collector?.Join();
        long elapsed = _clock.ElapsedMilliseconds;
        var gd = _watcher.Call("result").AsGodotDictionary();
        int lost = 0, reordered = 0, unexpected = 0;
        foreach (var signal in Signals)
        {
            long direct = _count[0].GetValueOrDefault(signal);
            var counts = new long[4];
            var hashes = new long[4];
            for (int k = 0; k < 3; k++) { counts[k] = _count[k].GetValueOrDefault(signal); hashes[k] = _hash[k].GetValueOrDefault(signal); }
            if (gd.TryGetValue(signal, out var entry))
            {
                var pair = entry.AsGodotArray();
                counts[3] = pair[0].AsInt64();
                hashes[3] = pair[1].AsInt64();
            }
            long max = Math.Max(Math.Max(counts[0], counts[1]), Math.Max(counts[2], counts[3]));
            string expected = _expected.TryGetValue(signal, out long e) ? e.ToString() : "-";
            var notes = new List<string>();
            for (int k = 0; k < 4; k++)
            {
                if (counts[k] < max) { lost += (int)(max - counts[k]); notes.Add($"{Kinds[k]} missed {max - counts[k]}"); }
                else if (hashes[k] != hashes[0] && counts[k] == counts[0]) { reordered++; notes.Add($"{Kinds[k]} heard other arguments or order"); }
            }
            if (_expected.TryGetValue(signal, out e) && max != e) { unexpected++; notes.Add($"expected {e}"); }
            Console.WriteLine($"GAME signal {signal} direct={counts[0]} lambda={counts[1]} typed={counts[2]} gdscript={counts[3]} expected={expected} {(notes.Count == 0 ? "ok" : string.Join("; ", notes))}");
        }
        if (_hud != null) EndHud();
        var polls = _watcher.Call("polls").AsInt64();
        var reads = _watcher.Call("reads").AsInt64();
        Console.WriteLine($"GAME DONE gc={_gc} frames={_frames} players={_players} elapsedMs={elapsed} lost={lost} reordered={reordered} wrong={_wrong} badValues={_badValues} unexpected={unexpected} polls={polls} reads={reads} huds={_huds} hudCalls={_hudCalls} hudReads={_hudReads} memMB={GC.GetTotalMemory(false) / (1024 * 1024)} gen0={GC.CollectionCount(0)} gen2={GC.CollectionCount(2)} objects={Performance.GetMonitor(Performance.Monitor.ObjectCount)}");
        Console.Out.Flush();
        // The players leave before the game quits: their predicates call into the scene, which is freed first.
        foreach (var p in _users) p.User.Close();
        _users.Clear();
        Console.WriteLine("GAME quitting");
        GetTree().Quit();
    }
}
