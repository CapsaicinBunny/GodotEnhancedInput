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

    /// <summary>How far the stick must be pushed for its angle to count.</summary>
    [Help("How far the stick must be pushed for its direction to count (0…1).")]
    [Export(PropertyHint.Range, "0.1,1,0.01")] public float MinRadius { get; set; } = 0.5f;

    /// <summary>How long a charge must be held.</summary>
    [Help("With Charge: how long the stick must be held in the direction.")]
    [Export(PropertyHint.Range, "0,5,0.01,or_greater,suffix:s")] public float ChargeSeconds { get; set; } = 1f;

    /// <summary>How quickly a flick must reach full travel from rest.</summary>
    [Help("With Flick: how quickly it must go from rest to full travel.")]
    [Export(PropertyHint.Range, "0.02,1,0.01,suffix:s")] public float FlickSeconds { get; set; } = 0.15f;

    /// <summary>A rotation of a stick.</summary>
    public static MotionNode Rotate(InputSource stick, float degrees, TurnSense sense)
        => new() { Input = stick, Kind = MotionKind.Rotation, Degrees = degrees, Sense = sense };

    /// <summary>A motion of a stick.</summary>
    public static MotionNode Of(InputSource stick, MotionKind kind, Vector2 direction, TurnSense sense = TurnSense.Clockwise)
        => new() { Input = stick, Kind = kind, Direction = direction, Sense = sense };

    private Vector2 Read(in SequenceContext context, NodeRun run)
    {
        Vector4 v;
        if (Source == StepSource.Action)
        {
            if (Action == null) return Vector2.Zero;
            v = Modify(context, run, context.Player.GetValue(Action).Raw, ActionValueKind.Axis2D);
        }
        else
        {
            if (Input == null) return Vector2.Zero;
            v = Modify(context, run, Input.Read(context.Player), ActionValueKind.Axis2D);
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
        run.Armed = v.Length() < 0.25f;   // a flick starts from rest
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
                if (length < 0.25f) { run.Armed = true; run.Timer = 0; return NodeResult.Waiting; }
                if (!run.Armed) return NodeResult.Waiting;
                run.Timer += context.Delta;
                if (length >= 0.9f) return run.Timer <= FlickSeconds + 1e-6 ? NodeResult.Done : Disarm(run);
                return run.Timer > FlickSeconds + 1e-6 ? Disarm(run) : NodeResult.Waiting;
        }

        // Turns: add up the angle swept while the stick is pushed; back in the middle, or turning the other way, starts over.
        if (length < MinRadius)
        {
            run.HasLast = false;
            run.Swept = 0;
            return NodeResult.Waiting;
        }
        double angle = Mathf.Atan2(v.Y, v.X);   // screen: y down, so a growing angle turns clockwise
        if (run.HasLast)
        {
            double step = Mathf.Wrap(angle - run.LastAngle, -Mathf.Pi, Mathf.Pi) * (180.0 / Mathf.Pi);
            if (Sense == TurnSense.CounterClockwise) step = -step;
            if (step < -20.0) run.Swept = 0;          // turned back the other way
            else if (step > 0) run.Swept += step;
        }
        run.LastAngle = angle;
        run.HasLast = true;
        bool turned = run.Swept + 1e-3 >= Needed;
        bool ends = Kind == MotionKind.Rotation || InSector(v);
        return turned && ends ? NodeResult.Done : NodeResult.Waiting;
    }

    private static NodeResult Disarm(NodeRun run)
    {
        run.Armed = false;
        return NodeResult.Waiting;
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
            nameof(Direction) or nameof(SectorDegrees) => Kind is MotionKind.Rotation or MotionKind.Flick,
            nameof(Sense) => !turns,
            nameof(Degrees) => Kind != MotionKind.Rotation,
            nameof(ChargeSeconds) => Kind != MotionKind.Charge,
            nameof(FlickSeconds) => Kind != MotionKind.Flick,
            _ => false,
        };
        if (hidden) property["usage"] = (int)PropertyUsageFlags.NoEditor;
    }
}
