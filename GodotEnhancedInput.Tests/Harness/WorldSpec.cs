using System.Globalization;
using System.Text.Json;
using Godot;

namespace GodotEnhancedInput.Tests.Harness;

/// <summary>The kind of a simulated device in a <see cref="WorldSpec"/>.</summary>
public enum WorldDeviceKind
{
    /// <summary>The window's keyboard (owned by the user that claims the window).</summary>
    Keyboard,
    /// <summary>The window's mouse.</summary>
    Mouse,
    /// <summary>A Godot joypad by index, registered with <c>NotifyJoypadConnection</c>.</summary>
    Pad,
    /// <summary>A device of the synthetic backend (<see cref="SyntheticBackend"/>): controls written with timestamps.</summary>
    Backend,
}

/// <summary>How keyboard, mouse and pad events reach the host.</summary>
public enum WorldIntake
{
    /// <summary>
    /// Godot's own input path: <c>Input.ParseInputEvent</c> then <c>Input.FlushBufferedEvents</c>, so the viewport
    /// delivers each event to the host's <c>_Input</c> / <c>_UnhandledInput</c> at its virtual arrival time.
    /// </summary>
    Godot,
    /// <summary>The host's public <c>FeedEvent</c> (no viewport, no Godot <c>Input</c> state).</summary>
    HostFeed,
}

/// <summary>A device of the world.</summary>
public sealed class DeviceSpec
{
    /// <summary>The id ops and users name it by ("kb", "mouse", "pad0", "wheel0").</summary>
    public string Id { get; set; }
    public WorldDeviceKind Kind { get; set; }
    /// <summary>The pad index, or the backend device index.</summary>
    public int Index { get; set; }
    /// <summary>The backend device type (<c>@type:control</c> sources), for <see cref="WorldDeviceKind.Backend"/>.</summary>
    public string Type { get; set; }
}

/// <summary>A context a user starts with, at a priority.</summary>
public sealed class ContextRef
{
    public string Context { get; set; }
    public int Priority { get; set; }
    public bool IgnoreHeld { get; set; }
}

/// <summary>A user: whether it claims the window (keyboard, mouse), the pads and backend devices it owns, its startup contexts.</summary>
public sealed class UserSpec
{
    public string Name { get; set; }
    public bool Window { get; set; }
    public List<string> Devices { get; set; } = new();
    public List<ContextRef> Startup { get; set; } = new();
}

/// <summary>
/// A modifier, trigger or condition by name and parameters (plain data, so a world is serializable). The names are
/// those of <see cref="WorldStages"/>; "custom:NAME" names a stage registered by a test.
/// </summary>
public sealed class StageSpec
{
    public string Type { get; set; }
    public double Seconds { get; set; }
    public double Value { get; set; }
    public double Lower { get; set; }
    public double Upper { get; set; }
    public int Count { get; set; }
    public bool Flag { get; set; }
    /// <summary>An action the stage reads (conditions).</summary>
    public string Action { get; set; }
    /// <summary>Source paths (sequence steps).</summary>
    public List<string> Sources { get; set; }

    public override string ToString()
    {
        var parts = new List<string> { Type };
        if (Seconds != 0) parts.Add(string.Create(CultureInfo.InvariantCulture, $"{Seconds}s"));
        if (Value != 0) parts.Add(string.Create(CultureInfo.InvariantCulture, $"v={Value}"));
        if (Lower != 0 || Upper != 0) parts.Add(string.Create(CultureInfo.InvariantCulture, $"[{Lower},{Upper}]"));
        if (Action != null) parts.Add(Action);
        if (Sources != null) parts.Add(string.Join(">", Sources));
        return string.Join(" ", parts);
    }
}

/// <summary>An action: name, value kind, consumption, its own triggers and modifiers.</summary>
public sealed class ActionSpec
{
    public string Name { get; set; }
    public ActionValueKind Kind { get; set; }
    public bool Consume { get; set; }
    public List<StageSpec> Triggers { get; set; }
    public List<StageSpec> Modifiers { get; set; }
    /// <summary>Synthetic filler (scale runs): not observed step by step, only checked for staying inert.</summary>
    public bool Filler { get; set; }
}

/// <summary>A binding: action, source path, id, and its triggers, modifiers and conditions.</summary>
public sealed class BindingSpec
{
    public string Id { get; set; }
    public string Action { get; set; }
    public string Source { get; set; }
    public List<StageSpec> Triggers { get; set; }
    public List<StageSpec> Modifiers { get; set; }
    /// <summary>Conditions the binding requires (<c>When</c>); <see cref="StageSpec.Flag"/>: checked at press only.</summary>
    public List<StageSpec> Conditions { get; set; }
}

/// <summary>A mapping context: default priority, whether it blocks lower priorities, its bindings.</summary>
public sealed class ContextSpec
{
    public string Name { get; set; }
    public int Priority { get; set; }
    public bool Block { get; set; }
    public List<BindingSpec> Bindings { get; set; } = new();
}

/// <summary>
/// A whole world as plain data: devices, users, actions of any value kind, contexts with priorities and blocking,
/// bindings with modifiers, triggers, conditions and sequences. A world is part of a trace (<see cref="InputTrace.World"/>),
/// so a saved failure replays from its file alone. <see cref="WorldRunner"/> builds it fresh for every run.
/// </summary>
public sealed class WorldSpec
{
    public string Name { get; set; }
    public WorldIntake Intake { get; set; }
    public List<DeviceSpec> Devices { get; set; } = new();
    public List<UserSpec> Users { get; set; } = new();
    public List<ActionSpec> Actions { get; set; } = new();
    public List<ContextSpec> Contexts { get; set; } = new();

    public DeviceSpec Device(string id) => Devices.Find(d => d.Id == id) ?? throw new KeyNotFoundException($"world '{Name}' has no device '{id}'");

    public ActionSpec Action(string name) => Actions.Find(a => a.Name == name) ?? throw new KeyNotFoundException($"world '{Name}' has no action '{name}'");

    public WorldSpec Clone() => JsonSerializer.Deserialize<WorldSpec>(JsonSerializer.Serialize(this, InputTrace.Json), InputTrace.Json);

    /// <summary>The user that owns <paramref name="deviceId"/> at the start (the window's user for keyboard and mouse), or −1.</summary>
    public int OwnerOf(string deviceId)
    {
        var device = Devices.Find(d => d.Id == deviceId);
        if (device == null) return -1;
        for (int u = 0; u < Users.Count; u++)
        {
            if (device.Kind is WorldDeviceKind.Keyboard or WorldDeviceKind.Mouse ? Users[u].Window : Users[u].Devices.Contains(deviceId))
                return u;
        }
        return -1;
    }

    /// <summary>The bindings of every context, with their context.</summary>
    public IEnumerable<(ContextSpec Context, BindingSpec Binding)> Bindings()
        => Contexts.SelectMany(c => c.Bindings.Select(b => (c, b)));

    /// <summary>
    /// The actions <paramref name="action"/> depends on, itself included: the actions its bindings' conditions and
    /// triggers read, transitively. Two actions with disjoint closures and disjoint sources are independent.
    /// </summary>
    public HashSet<string> DependencyClosure(string action)
    {
        var closure = new HashSet<string>();
        var queue = new Queue<string>();
        queue.Enqueue(action);
        while (queue.Count > 0)
        {
            string next = queue.Dequeue();
            if (!closure.Add(next)) continue;
            foreach (var (_, binding) in Bindings())
            {
                if (binding.Action != next) continue;
                foreach (var stage in (binding.Conditions ?? new()).Concat(binding.Triggers ?? new()))
                    if (stage.Action != null) queue.Enqueue(stage.Action);
            }
        }
        return closure;
    }

    /// <summary>A one-paragraph description for failure reports.</summary>
    public string Describe()
    {
        var text = new System.Text.StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"world '{Name}' ({Intake} intake): {Users.Count} users, {Devices.Count} devices, {Actions.Count} actions ({Actions.Count(a => a.Filler)} filler), {Contexts.Count} contexts\n");
        foreach (var d in Devices) text.Append(CultureInfo.InvariantCulture, $"  device {d.Id}: {d.Kind} {d.Index}{(d.Type != null ? " @" + d.Type : "")}\n");
        for (int u = 0; u < Users.Count; u++)
            text.Append(CultureInfo.InvariantCulture, $"  user {u} {Users[u].Name}: window {Users[u].Window}, devices [{string.Join(", ", Users[u].Devices)}], contexts [{string.Join(", ", Users[u].Startup.Select(c => $"{c.Context}@{c.Priority}"))}]\n");
        foreach (var c in Contexts)
        {
            text.Append(CultureInfo.InvariantCulture, $"  context {c.Name} (priority {c.Priority}{(c.Block ? ", blocks lower" : "")}): ");
            var shown = c.Bindings.Where(b => !Action(b.Action).Filler).ToList();
            text.Append(string.Join("; ", shown.Select(b => $"{b.Action}<-{b.Source}{Stages(b.Triggers)}{Stages(b.Modifiers)}{Stages(b.Conditions)}")));
            int hidden = c.Bindings.Count - shown.Count;
            if (hidden > 0) text.Append(CultureInfo.InvariantCulture, $"; + {hidden} filler bindings");
            text.Append('\n');
        }
        foreach (var a in Actions.Where(a => !a.Filler))
            text.Append(CultureInfo.InvariantCulture, $"  action {a.Name}: {a.Kind}{(a.Consume ? ", consumes" : "")}{Stages(a.Triggers)}{Stages(a.Modifiers)}\n");
        return text.ToString();

        static string Stages(List<StageSpec> stages) => stages == null || stages.Count == 0 ? "" : " [" + string.Join(", ", stages) + "]";
    }
}

/// <summary>
/// Builds a <see cref="WorldSpec"/> fluently: devices, users, actions, contexts and bindings by name.
/// </summary>
public sealed class WorldBuilder
{
    private readonly WorldSpec _spec;
    private ContextSpec _context;

    public WorldBuilder(string name, WorldIntake intake = WorldIntake.Godot) => _spec = new WorldSpec { Name = name, Intake = intake };

    public WorldSpec Spec => _spec;

    public WorldBuilder Keyboard(string id = "kb") => Device(new DeviceSpec { Id = id, Kind = WorldDeviceKind.Keyboard });
    public WorldBuilder Mouse(string id = "mouse") => Device(new DeviceSpec { Id = id, Kind = WorldDeviceKind.Mouse });
    public WorldBuilder Pad(string id, int index) => Device(new DeviceSpec { Id = id, Kind = WorldDeviceKind.Pad, Index = index });
    public WorldBuilder BackendDevice(string id, string type, int index) => Device(new DeviceSpec { Id = id, Kind = WorldDeviceKind.Backend, Type = type, Index = index });

    public WorldBuilder Device(DeviceSpec device)
    {
        _spec.Devices.Add(device);
        return this;
    }

    /// <summary>A user; <paramref name="devices"/> are pad or backend device ids. Startup contexts follow with <see cref="Starts"/>.</summary>
    public WorldBuilder User(string name, bool window, params string[] devices)
    {
        _spec.Users.Add(new UserSpec { Name = name, Window = window, Devices = devices.ToList() });
        return this;
    }

    /// <summary>The last user starts with <paramref name="context"/> at <paramref name="priority"/>.</summary>
    public WorldBuilder Starts(string context, int priority = 0, bool ignoreHeld = false)
    {
        _spec.Users[^1].Startup.Add(new ContextRef { Context = context, Priority = priority, IgnoreHeld = ignoreHeld });
        return this;
    }

    /// <summary>Every user starts with <paramref name="context"/>.</summary>
    public WorldBuilder AllStart(string context, int priority = 0)
    {
        foreach (var user in _spec.Users) user.Startup.Add(new ContextRef { Context = context, Priority = priority });
        return this;
    }

    public WorldBuilder Action(string name, ActionValueKind kind = ActionValueKind.Digital, bool consume = false, StageSpec[] triggers = null, StageSpec[] modifiers = null, bool filler = false)
    {
        _spec.Actions.Add(new ActionSpec { Name = name, Kind = kind, Consume = consume, Triggers = triggers?.ToList(), Modifiers = modifiers?.ToList(), Filler = filler });
        return this;
    }

    /// <summary>Starts a context; bindings that follow go into it.</summary>
    public WorldBuilder Context(string name, int priority = 0, bool block = false)
    {
        _context = new ContextSpec { Name = name, Priority = priority, Block = block };
        _spec.Contexts.Add(_context);
        return this;
    }

    public WorldBuilder Bind(string action, string source, string id = null, StageSpec[] triggers = null, StageSpec[] modifiers = null, StageSpec[] conditions = null)
    {
        if (_context == null) throw new InvalidOperationException("a binding needs a context first");
        _context.Bindings.Add(new BindingSpec { Id = id ?? $"{action}:{source}", Action = action, Source = source, Triggers = triggers?.ToList(), Modifiers = modifiers?.ToList(), Conditions = conditions?.ToList() });
        return this;
    }

    public WorldBuilder Bind(string action, InputSource source, string id = null, StageSpec[] triggers = null, StageSpec[] modifiers = null, StageSpec[] conditions = null)
        => Bind(action, InputSourcePath.Format(source), id, triggers, modifiers, conditions);

    /// <summary>
    /// Adds <paramref name="count"/> filler actions of <paramref name="kind"/> to <paramref name="context"/>, each bound to
    /// a virtual control nobody sets: they must stay idle and change nothing else (action independence at scale).
    /// </summary>
    public WorldBuilder Fillers(int count, string context, ActionValueKind kind = ActionValueKind.Digital)
    {
        var saved = _context;
        _context = _spec.Contexts.Find(c => c.Name == context) ?? throw new KeyNotFoundException(context);
        for (int i = 0; i < count; i++)
        {
            string name = string.Create(CultureInfo.InvariantCulture, $"filler_{i:D4}");
            Action(name, kind, filler: true);
            Bind(name, $"virtual:{name}", name);
        }
        _context = saved;
        return this;
    }
}

/// <summary>The stages a <see cref="StageSpec"/> names, and the custom stages tests register.</summary>
public static class WorldStages
{
    /// <summary>Custom stages by name ("custom:NAME"): a factory per name, registered by tests (process-wide, by name).</summary>
    public static readonly Dictionary<string, Func<StageSpec, Resource>> Custom = new();

    public static StageSpec Down() => new() { Type = "down" };
    public static StageSpec Pressed() => new() { Type = "pressed" };
    public static StageSpec Released() => new() { Type = "released" };
    public static StageSpec Hold(double seconds, bool oneShot = false) => new() { Type = "hold", Seconds = seconds, Flag = oneShot };
    public static StageSpec Tap(double seconds) => new() { Type = "tap", Seconds = seconds };
    public static StageSpec Pulse(double interval) => new() { Type = "pulse", Seconds = interval };
    public static StageSpec Sequence(double stepSeconds, params string[] sources) => new() { Type = "sequence", Seconds = stepSeconds, Sources = sources.ToList() };
    public static StageSpec Deadzone(double lower, double upper = 1.0) => new() { Type = "deadzone", Lower = lower, Upper = upper };
    public static StageSpec Scale(double factor) => new() { Type = "scale", Value = factor };
    public static StageSpec Negate() => new() { Type = "negate" };
    public static StageSpec Held(string action, bool atPress = false) => new() { Type = "held", Action = action, Flag = atPress };
    public static StageSpec Triggered(string action) => new() { Type = "triggered", Action = action };
    public static StageSpec CustomStage(string name) => new() { Type = "custom:" + name };

    public static Resource Build(StageSpec spec, Func<string, EnhancedInputAction> action)
    {
        string type = spec.Type ?? throw new InvalidDataException("a stage without a type");
        if (type.StartsWith("custom:", StringComparison.Ordinal))
            return Custom.TryGetValue(type["custom:".Length..], out var make) ? make(spec) : throw new KeyNotFoundException($"no custom stage '{type}' registered");
        return type switch
        {
            "down" => new DownTrigger(),
            "pressed" => new PressedTrigger(),
            "released" => new ReleasedTrigger(),
            "hold" => new HoldTrigger { HoldSeconds = (float)spec.Seconds, OneShot = spec.Flag },
            "tap" => new TapTrigger { TapSeconds = (float)spec.Seconds },
            "pulse" => new PulseTrigger { IntervalSeconds = (float)spec.Seconds },
            "sequence" => new SequenceTrigger
            {
                Sequence = InputSequence.Chain(spec.Sources.Select((s, i) => (SequenceNode)new PressNode
                {
                    Input = InputSourcePath.Parse(s),
                    MaxSeconds = i == 0 ? 0f : (float)spec.Seconds,
                }).ToArray()),
            },
            "deadzone" => new DeadzoneModifier { Lower = (float)spec.Lower, Upper = (float)spec.Upper },
            "scale" => new ScaleModifier { Scale = Vector3.One * (float)spec.Value },
            "negate" => new NegateModifier(),
            "held" => ActionHeldCondition.Of(action(spec.Action)),
            "triggered" => ActionTriggeredCondition.Of(action(spec.Action)),
            _ => throw new KeyNotFoundException($"no stage '{type}'"),
        };
    }
}

/// <summary>The Godot resources a <see cref="WorldSpec"/> stands for, built fresh (actions and contexts are shared by every user).</summary>
public sealed class WorldResources
{
    public Dictionary<string, EnhancedInputAction> Actions { get; } = new();
    public Dictionary<string, EnhancedInputMappingContext> Contexts { get; } = new();
    public Dictionary<string, ActionBinding> Bindings { get; } = new();

    public EnhancedInputAction Action(string name) => Actions.TryGetValue(name, out var a) ? a : throw new KeyNotFoundException($"no action '{name}'");

    public static WorldResources Build(WorldSpec spec)
    {
        var r = new WorldResources();
        foreach (var a in spec.Actions)
        {
            var action = EnhancedInputAction.Create(a.Name, a.Kind);
            action.ConsumeInput = a.Consume;
            r.Actions[a.Name] = action;
        }
        foreach (var a in spec.Actions)
        {
            var action = r.Actions[a.Name];
            foreach (var t in a.Triggers ?? new()) action.Triggers.Add((InputTrigger)WorldStages.Build(t, r.Action));
            foreach (var m in a.Modifiers ?? new()) action.Modifiers.Add((InputModifier)WorldStages.Build(m, r.Action));
        }
        foreach (var c in spec.Contexts)
        {
            var context = EnhancedInputMappingContext.Create(c.Name);
            context.DefaultPriority = c.Priority;
            context.BlockLowerPriority = c.Block;
            foreach (var b in c.Bindings)
            {
                var extras = (b.Triggers ?? new()).Concat(b.Modifiers ?? new()).Select(s => WorldStages.Build(s, r.Action)).ToArray();
                var binding = context.Add(r.Action(b.Action), InputSourcePath.Parse(b.Source), extras);
                binding.Id = b.Id;
                foreach (var condition in b.Conditions ?? new())
                    binding.When((InputCondition)WorldStages.Build(condition, r.Action), atPress: condition.Flag);
                r.Bindings[c.Name + "/" + b.Id] = binding;
            }
            r.Contexts[c.Name] = context;
        }
        return r;
    }
}
