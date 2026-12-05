using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>Which motion a <see cref="MotionNode"/> waits for.</summary>
public enum MotionKind
{
    /// <summary>The stick points into a sector around <see cref="MotionNode.Direction"/>.</summary>
    Direction,
    /// <summary>A quarter turn that ends at <see cref="MotionNode.Direction"/> (down, down-forward, forward).</summary>
    QuarterCircle,
    /// <summary>A half turn that ends at <see cref="MotionNode.Direction"/>.</summary>
    HalfCircle,
    /// <summary>A turn of at least <see cref="MotionNode.Degrees"/>, ending anywhere.</summary>
    Rotation,
    /// <summary>From rest to full travel quickly.</summary>
    Flick,
    /// <summary>Held in the direction's sector for <see cref="MotionNode.ChargeSeconds"/>.</summary>
    Charge,
}

/// <summary>Which way a turn goes, as seen on screen.</summary>
public enum TurnSense
{
    /// <summary>Clockwise (up, right, down, left).</summary>
    Clockwise,
    /// <summary>Counter-clockwise (up, left, down, right).</summary>
    CounterClockwise,
}

/// <summary>
/// Waits for a stick motion: a direction, a quarter or half circle, a rotation of so many degrees either way, a flick,
/// or a charge. It reads a stick (<see cref="StepSource.Input"/>) or a 2D action. Directions are as on screen: up is
/// (0, −1), right is (1, 0). Letting the stick go back to the middle starts a turn over.
/// </summary>
[Tool]
public partial class MotionNode : SequenceNode
{
    /// <summary>What is read.</summary>
    [Help("Input: a stick (Listen captures it). Action: a 2D action, with its modifiers.")]
    [Export] public StepSource Source { get; set; } = StepSource.Input;

    /// <summary>The stick (with <see cref="StepSource.Input"/>).</summary>
    [Help("The stick to watch.")]
    [Export] public InputSource Input { get; set; }

    /// <summary>The 2D action (with <see cref="StepSource.Action"/>).</summary>
    [Help("The 2D action to watch.")]
    [Export] public EnhancedInputAction Action { get; set; }

    /// <summary>The motion.</summary>
    [Help("Direction, Quarter Circle, Half Circle (ending at Direction), Rotation (any end), Flick or Charge.")]
    [Export] public MotionKind Kind { get; set; } = MotionKind.Rotation;

    /// <summary>The direction pointed at, or where a circle ends (screen: up is (0, −1)).</summary>
    [Help("Where it points, or where a circle ends. Up is (0, -1), right (1, 0).")]
    [Export] public Vector2 Direction { get; set; } = Vector2.Right;

    /// <summary>How wide the direction's sector is.</summary>
    [Help("How wide the direction is, in degrees (45: one of eight).")]
    [Export(PropertyHint.Range, "5,180,1,suffix:°")] public float SectorDegrees { get; set; } = 45f;

    /// <summary>Which way a turn goes.</summary>
    [Help("Clockwise or counter-clockwise, as seen on screen.")]
    [Export] public TurnSense Sense { get; set; } = TurnSense.CounterClockwise;

    /// <summary>How far a rotation must turn.</summary>
    [Help("How far a Rotation must turn, in degrees (360: a full circle).")]
    [Export(PropertyHint.Range, "45,1080,5,or_greater,suffix:°")] public float Degrees { get; set; } = 270f;

    /// <summary>How far a turn may go back before it starts over.</summary>
    [Help("How far a turn may go back the other way, in degrees, before it starts over. Turning back and forth never adds up: the turn is the net angle.")]
    [Export(PropertyHint.Range, "0,90,1,suffix:°")] public float ReverseToleranceDegrees { get; set; } = 30f;

    /// <summary>The largest change of angle between two steps that counts as turning.</summary>
    [Help("The largest change of direction between two steps that counts as turning, in degrees. A bigger jump (a flip across the stick, a d-pad skipping its diagonal) does not count, so a turn must pass through the directions in between.")]
    [Export(PropertyHint.Range, "15,180,1,suffix:°")] public float MaxJumpDegrees { get; set; } = 60f;

    /// <summary>How far the stick must be pushed for its angle to count.</summary>
    [Help("How far the stick must be pushed for its direction to count (0…1).")]
    [Export(PropertyHint.Range, "0.1,1,0.01")] public float MinRadius { get; set; } = 0.5f;

    /// <summary>How long a charge must be held.</summary>
    [Help("With Charge: how long the stick must be held in the direction.")]
    [Export(PropertyHint.Range, "0,5,0.01,or_greater,suffix:s")] public float ChargeSeconds { get; set; } = 1f;

    /// <summary>How quickly a flick must reach full travel from rest.</summary>
    [Help("With Flick: how quickly it must go from rest to full travel.")]
    [Export(PropertyHint.Range, "0.02,1,0.01,suffix:s")] public float FlickSeconds { get; set; } = 0.15f;

    /// <summary>With Flick: below this the stick is at rest (as <see cref="FlickTrigger.RestRadius"/>).</summary>
    [Help("With Flick: below this the stick is at rest.")]
    [Export(PropertyHint.Range, "0,1,0.01")] public float FlickRestRadius { get; set; } = 0.25f;

    /// <summary>With Flick: how far a flick must reach (as <see cref="FlickTrigger.FlickRadius"/>).</summary>
    [Help("With Flick: how far the stick must get.")]
    [Export(PropertyHint.Range, "0,1,0.01")] public float FlickRadius { get; set; } = 0.9f;

    /// <summary>With Flick: only a flick towards <see cref="Direction"/>, within <see cref="SectorDegrees"/> (off: any way).</summary>
    [Help("With Flick: only a flick towards Direction, within Sector Degrees.")]
    [Export]
    public bool FlickTowardsDirection
    {
        get => _flickTowardsDirection;
        set { _flickTowardsDirection = value; NotifyPropertyListChanged(); }
    }

    private bool _flickTowardsDirection;

    /// <summary>A rotation of a stick.</summary>
    public static MotionNode Rotate(InputSource stick, float degrees, TurnSense sense)
        => new() { Input = stick, Kind = MotionKind.Rotation, Degrees = degrees, Sense = sense };

    /// <summary>A motion of a stick.</summary>
    public static MotionNode Of(InputSource stick, MotionKind kind, Vector2 direction, TurnSense sense = TurnSense.Clockwise)
        => new() { Input = stick, Kind = kind, Direction = direction, Sense = sense };

    /// <inheritdoc/>
    public override bool ReadsUnsupportedValue => Source == StepSource.Action ? IsStructured(Action) : IsStructured(Input);

    /// <inheritdoc/>
    public override ActionValueKind? StepValueKind => ActionValueKind.Axis2D;

    private Vector2 Read(in SequenceContext context, NodeRun run)
    {
        if (ReadsUnsupportedValue) return Vector2.Zero;
        Vector4 v;
        if (Source == StepSource.Action)
        {
            if (Action == null) return Vector2.Zero;
            v = Modify(context, run, context.Player.GetValue(Action).Raw, ActionValueKind.Axis2D);
        }
        else
        {
            if (Input == null) return Vector2.Zero;
            v = Modify(context, run, Input.Read(context.Player), ActionValueKind.Axis2D, Input.Nature);
        }
        return new Vector2(v.X, v.Y);
    }

    /// <inheritdoc/>
    public override bool TakesValue => true;

    private bool InSector(Vector2 value)
        => value != Vector2.Zero && Direction != Vector2.Zero
           && Mathf.Abs(Mathf.RadToDeg(Direction.AngleTo(value))) <= SectorDegrees * 0.5f + 1e-4f;

    private float Needed => Kind switch
    {
        MotionKind.QuarterCircle => 90f,
        MotionKind.HalfCircle => 180f,
        _ => Degrees,
    };

    /// <inheritdoc/>
    public override void Enter(in SequenceContext context, NodeRun run)
    {
        if (Source == StepSource.Action && Action != null) context.Player.GetPhaseThisTick(Action);
        var v = Read(context, run);
        // A flick starts from rest: a stick already pushed when the step is reached must come back first.
        run.Flick = v.Length() <= FlickRestRadius ? FlickRecognizer.Ready : FlickRecognizer.NeedsRest;
        run.Timer = 0;
    }

    /// <inheritdoc/>
    public override NodeResult Update(in SequenceContext context, NodeRun run)
    {
        if (Source == StepSource.Action && Action != null) context.Player.GetPhaseThisTick(Action);
        var v = Read(context, run);
        float length = v.Length();
        switch (Kind)
        {
            case MotionKind.Direction:
                return length >= MinRadius && InSector(v) ? NodeResult.Done : NodeResult.Waiting;
            case MotionKind.Charge:
                run.Timer = length >= MinRadius && InSector(v) ? run.Timer + context.Delta : 0;
                return run.Timer + 1e-6 >= ChargeSeconds && length >= MinRadius ? NodeResult.Done : NodeResult.Waiting;
            case MotionKind.Flick:
                // The same recognizer as FlickTrigger.
                return FlickRecognizer.Step(ref run.Flick, ref run.Timer, length, v, context.Delta, FlickRestRadius, FlickRadius,
                        FlickSeconds, FlickTowardsDirection ? Direction : Vector2.Zero, SectorDegrees) == TriggerPhase.Triggered
                    ? NodeResult.Done : NodeResult.Waiting;
        }

        // Turns: the net angle turned while the stick is pushed (back and forth cancels out). Back in the middle, or
        // going back further than the tolerance from the furthest point, starts over; a jump between two steps (a flip,
        // a skipped diagonal) does not count, so a turn passes through the directions in between.
        if (length < MinRadius)
        {
            run.HasLast = false;
            run.Swept = 0;
            run.Peak = 0;
            return NodeResult.Waiting;
        }
        double angle = Mathf.Atan2(v.Y, v.X);   // screen: y down, so a growing angle turns clockwise
        if (run.HasLast)
        {
            double step = Mathf.Wrap(angle - run.LastAngle, -Mathf.Pi, Mathf.Pi) * (180.0 / Mathf.Pi);
            if (Sense == TurnSense.CounterClockwise) step = -step;
            if (System.Math.Abs(step) <= MaxJumpDegrees + 1e-3)
            {
                run.Swept += step;
                if (run.Swept > run.Peak) run.Peak = run.Swept;
                if (run.Swept < 0 || run.Peak - run.Swept > ReverseToleranceDegrees + 1e-3)
                {
                    run.Swept = 0;   // behind where it began, or turned back too far: a new turn starts here
                    run.Peak = 0;
                }
            }
        }
        run.LastAngle = angle;
        run.HasLast = true;
        bool turned = run.Swept + 0.5 >= Needed;   // half a degree of slack: a turn read in steps lands just short
        bool ends = Kind == MotionKind.Rotation || InSector(v);
        return turned && ends ? NodeResult.Done : NodeResult.Waiting;
    }

    /// <inheritdoc/>
    public override bool ReadsOtherActions => (Source == StepSource.Action && Action != null) || base.ReadsOtherActions;

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into)
    {
        if (Source == StepSource.Action && Action != null) into.Add(Action);
        base.CollectActions(into);
    }

    /// <inheritdoc/>
    internal override void CollectInputs(List<InputSource> into, HashSet<InputSequence> visiting)
    {
        if (Source == StepSource.Input && Input != null) into.Add(Input);
    }

    /// <inheritdoc/>
    public override string Describe()
    {
        string what = Source == StepSource.Action ? NameOf(Action) : NameOf(Input);
        string turn = Sense == TurnSense.Clockwise ? "⟳" : "⟲";
        return Kind switch
        {
            MotionKind.Direction => $"{what} {DirectionName(Direction)}",
            MotionKind.QuarterCircle => $"{what} {turn} quarter to {DirectionName(Direction)}",
            MotionKind.HalfCircle => $"{what} {turn} half to {DirectionName(Direction)}",
            MotionKind.Flick => $"{what} flick",
            MotionKind.Charge => $"{what} charge {DirectionName(Direction)} {ChargeSeconds:0.##} s",
            _ => $"{what} {turn} {Degrees:0}°",
        };
    }

    /// <summary>"up", "down-right"… for a direction on screen.</summary>
    public static string DirectionName(Vector2 direction)
    {
        if (direction == Vector2.Zero) return "(none)";
        string[] names = { "right", "down-right", "down", "down-left", "left", "up-left", "up", "up-right" };
        int index = Mathf.PosMod(Mathf.RoundToInt(direction.Angle() / (Mathf.Pi / 4f)), 8);
        return names[index];
    }

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        bool turns = Kind is MotionKind.QuarterCircle or MotionKind.HalfCircle or MotionKind.Rotation;
        bool hidden = property["name"].AsString() switch
        {
            nameof(Input) => Source != StepSource.Input,
            nameof(Action) => Source != StepSource.Action,
            nameof(Direction) or nameof(SectorDegrees) => Kind == MotionKind.Rotation || (Kind == MotionKind.Flick && !FlickTowardsDirection),
            nameof(MinRadius) => Kind == MotionKind.Flick,
            nameof(FlickRestRadius) or nameof(FlickRadius) or nameof(FlickTowardsDirection) => Kind != MotionKind.Flick,
            nameof(Sense) => !turns,
            nameof(Degrees) => Kind != MotionKind.Rotation,
            nameof(ReverseToleranceDegrees) or nameof(MaxJumpDegrees) => !turns,
            nameof(ChargeSeconds) => Kind != MotionKind.Charge,
            nameof(FlickSeconds) => Kind != MotionKind.Flick,
            _ => false,
        };
        if (hidden) property["usage"] = (int)PropertyUsageFlags.NoEditor;
    }
}
