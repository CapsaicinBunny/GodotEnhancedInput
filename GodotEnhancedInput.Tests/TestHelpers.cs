using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>
/// A standalone <see cref="InputPlayer"/> for one test, with shortcuts for feeding events and ticking.
/// Frees the node on dispose (no frames run in the shared engine, so QueueFree would never happen).
/// </summary>
public sealed class Rig : IDisposable
{
    public const double Dt = 1.0 / 60.0;

    internal InputPlayer Player { get; } = new();

    public Rig Add(EnhancedInputMappingContext context, int priority = 0, ContextOptions options = default)
    {
        Player.AddContext(context, priority, options);
        return this;
    }

    public Rig Press(Key key) { Player.FeedEvent(KeyEvent(key, true)); return this; }
    public Rig Release(Key key) { Player.FeedEvent(KeyEvent(key, false)); return this; }

    public Rig Tick(int ticks = 1, double dt = Dt)
    {
        for (int i = 0; i < ticks; i++) Player.Tick(dt);
        return this;
    }

    /// <summary>Ticks until <paramref name="seconds"/> have passed (rounded to whole ticks).</summary>
    public Rig TickFor(double seconds, double dt = Dt) => Tick((int)Math.Round(seconds / dt), dt);

    public static InputEventKey KeyEvent(Key physical, bool pressed, bool echo = false)
        => new() { PhysicalKeycode = physical, Pressed = pressed, Echo = echo };

    public void Dispose()
    {
        if (GodotObject.IsInstanceValid(Player))
        {
            Player.GetParent()?.RemoveChild(Player);
            Player.Free();
        }
    }
}

/// <summary>
/// One user on a host of its own in <see cref="TickMode.Manual"/>, with a manual route (it receives only what it is
/// fed): the user API's counterpart of <see cref="Rig"/>. Frees the host on dispose.
/// </summary>
public sealed class UserRig : IDisposable
{
    public EnhancedInput Host { get; } = new() { IsMainHost = false, TickMode = TickMode.Manual };

    public InputUser User { get; }

    public UserRig() => User = Host.CreateUser(InputRoute.Manual());

    public UserRig Add(EnhancedInputMappingContext context)
    {
        User.PushContext(context);
        return this;
    }

    public UserRig Tick(int ticks = 1, double dt = Rig.Dt)
    {
        for (int i = 0; i < ticks; i++) Host.Tick(dt);
        return this;
    }

    public void Dispose()
    {
        if (GodotObject.IsInstanceValid(Host)) Host.Free();
    }
}

/// <summary>
/// Users of a host for tests of the runtime underneath them (the internal engine of a user): the user's runtime, made
/// with a route, driven with the runtime's own members. The host's former player 0 took every device that nobody
/// owned; a test now says which route stands for that.
/// </summary>
internal static class Hosted
{
    /// <summary>The runtime of a new user of <paramref name="host"/> with <paramref name="route"/> (manual when null).</summary>
    public static InputPlayer Runtime(EnhancedInput host, InputRoute route = null) => host.CreateUser(route ?? InputRoute.Manual()).State.Runtime;

    /// <summary>The runtime of a new user selecting every backend device (XR included).</summary>
    public static InputPlayer Backends(EnhancedInput host) => Runtime(host, InputRoute.ForDevices(DeviceFilter.AnyBackendDevice));

    /// <summary>The runtime of a new user selecting every joypad.</summary>
    public static InputPlayer Joypads(EnhancedInput host) => Runtime(host, InputRoute.ForDevices(DeviceFilter.AnyJoypad));
}

public static class Make
{
    public static EnhancedInputAction Action(string name, ActionValueKind kind = ActionValueKind.Digital) => EnhancedInputAction.Create(name, kind);

    public static EnhancedInputMappingContext Context(string name, params ActionBinding[] bindings)
    {
        var context = EnhancedInputMappingContext.Create(name);
        foreach (var binding in bindings) context.Bindings.Add(binding);
        return context;
    }

    public static ActionBinding Bind(EnhancedInputAction action, InputSource source, params Resource[] extras)
        => ActionBinding.Create(action, source, extras);

    public static ActionBinding Bind(EnhancedInputAction action, Key key, params Resource[] extras)
        => ActionBinding.Create(action, InputSource.ForKey(key), extras);

    /// <summary>
    /// A macro step on an action's events: Started, Completed or Canceled as that moment, anything else (Triggered,
    /// several, Ongoing) as Any Of, counted at every step it happens in; within <paramref name="within"/> seconds of the
    /// previous step (0: no limit).
    /// </summary>
    public static PressNode Step(EnhancedInputAction action, ActionEvents on = ActionEvents.Triggered, float within = 0.5f)
    {
        var node = on switch
        {
            ActionEvents.Started => PressNode.Of(action, ActionStepMoment.Started),
            ActionEvents.Completed => PressNode.Of(action, ActionStepMoment.Completed),
            ActionEvents.Canceled => PressNode.Of(action, ActionStepMoment.Canceled),
            _ => new PressNode { Source = StepSource.Action, Action = action, ActionMoment = ActionStepMoment.AnyOf, AnyOfEvents = on },
        };
        node.MaxSeconds = within;
        return node;
    }

    /// <summary>
    /// A macro of action steps in order (the first without a time limit), as a trigger: a step's action out of turn
    /// restarts it unless <paramref name="strictOrder"/> is off, steps up to <paramref name="tolerance"/> seconds early
    /// still count, a first step's press as a run times out starts a new one, and <paramref name="cancel"/>'s actions
    /// cancel it at the step they trigger.
    /// </summary>
    public static SequenceTrigger Macro(PressNode[] steps, float tolerance = 0f, bool strictOrder = true, EnhancedInputAction[] cancel = null)
    {
        if (steps.Length > 0) steps[0].MaxSeconds = 0f;
        var sequence = InputSequence.Chain(steps);
        sequence.StrictOrder = strictOrder;
        sequence.ToleranceSeconds = tolerance;
        sequence.RestartWithLatePress = true;
        if (cancel is { Length: > 0 })
        {
            var any = new AnyOfCondition();
            foreach (var action in cancel) any.Conditions.Add(ActionEventCondition.Of(action));
            sequence.CancelWhen = any;
        }
        return new SequenceTrigger { Sequence = sequence };
    }
}

/// <summary>
/// A trigger of a project's own whose logic is code: it gets the whole context (value, magnitude, delta, player, memory)
/// and returns any phase, with a role of its choosing. What to write when a rule needs more than a condition's true or
/// false (a phase of its own, the binding's value).
/// </summary>
public partial class CodeTrigger : InputTrigger
{
    public Func<TriggerContext, TriggerPhase> Rule { get; set; }
    public TriggerRole RoleOf { get; set; } = TriggerRole.Explicit;

    public override TriggerRole Role => RoleOf;
    public override bool ReadsOtherActions => true;

    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
        => Rule != null ? Rule(context) : TriggerPhase.Idle;
}
