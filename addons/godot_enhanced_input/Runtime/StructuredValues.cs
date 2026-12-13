using System;
using Godot;
using System.Globalization;

namespace GodotEnhancedInput;

/// <summary>Which parts of a pose are tracked (<see cref="InputPose.Tracking"/>).</summary>
[Flags]
public enum TrackingFlags
{
    /// <summary>Nothing is tracked.</summary>
    None = 0,
    /// <summary>The position is tracked.</summary>
    Position = 1 << 0,
    /// <summary>The rotation is tracked.</summary>
    Rotation = 1 << 1,
    /// <summary>The linear velocity is tracked.</summary>
    LinearVelocity = 1 << 2,
    /// <summary>The angular velocity is tracked.</summary>
    AngularVelocity = 1 << 3,
}

/// <summary>A summary of <see cref="TrackingFlags"/>.</summary>
public enum TrackingState
{
    /// <summary>Neither position nor rotation is tracked.</summary>
    Unavailable,
    /// <summary>Position or rotation is tracked, not both.</summary>
    Partial,
    /// <summary>Position and rotation are both tracked.</summary>
    Tracked,
}

/// <summary>
/// When and where a structured sample was taken: the arrival time on the player's clock (microseconds, Godot's
/// <c>Time.GetTicksUsec</c> by default), the sequence number of the committed sample (0: not committed as a whole),
/// and the device index or finger it came from.
/// </summary>
public readonly struct InputSampleInfo : IEquatable<InputSampleInfo>
{
    /// <summary>Creates sample information.</summary>
    public InputSampleInfo(ulong timestampUsec, uint sequence, int sourceId)
    {
        TimestampUsec = timestampUsec;
        Sequence = sequence;
        SourceId = sourceId;
    }

    /// <summary>When the sample arrived, in microseconds on the player's clock (0: unknown).</summary>
    public ulong TimestampUsec { get; }

    /// <summary>The sample's timestamp in seconds.</summary>
    public double TimestampSeconds => TimestampUsec / 1_000_000.0;

    /// <summary>The sequence number shared by every field committed together (0: fields were not committed as one sample).</summary>
    public uint Sequence { get; }

    /// <summary>The device index or finger the sample came from (meaningful while the value is present).</summary>
    public int SourceId { get; }

    /// <inheritdoc/>
    public bool Equals(InputSampleInfo other) => TimestampUsec == other.TimestampUsec && Sequence == other.Sequence && SourceId == other.SourceId;
    /// <inheritdoc/>
    public override bool Equals(object obj) => obj is InputSampleInfo other && Equals(other);
    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(TimestampUsec, Sequence, SourceId);
    /// <inheritdoc/>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"t={TimestampSeconds:0.######}s seq={Sequence} src={SourceId}");
}

/// <summary>A tracked 3D pose: an XR controller, the headset, a tracked object.</summary>
public readonly struct InputPose
{
    /// <summary>Position (metres for XR, in the tracker's space).</summary>
    public Vector3 Position { get; init; }

    /// <summary>Rotation (identity when untracked).</summary>
    public Quaternion Rotation { get; init; }

    /// <summary>Linear velocity.</summary>
    public Vector3 LinearVelocity { get; init; }

    /// <summary>Angular velocity (radians per second around each axis).</summary>
    public Vector3 AngularVelocity { get; init; }

    /// <summary>Which parts are tracked.</summary>
    public TrackingFlags Tracking { get; init; }

    /// <summary>Tracked, partial or unavailable.</summary>
    public TrackingState State => TrackingStates.Of(Tracking);

    /// <summary>The pose as a transform.</summary>
    public Transform3D Transform => new(new Basis(Rotation == default ? Quaternion.Identity : Rotation), Position);

    /// <inheritdoc/>
    public override string ToString() => $"pose {Position} {Rotation} ({State})";
}

/// <summary>A 2D pose: a position and a heading, with velocities.</summary>
public readonly struct InputPose2D
{
    /// <summary>Position.</summary>
    public Vector2 Position { get; init; }

    /// <summary>Heading in radians.</summary>
    public float Heading { get; init; }

    /// <summary>Linear velocity.</summary>
    public Vector2 Velocity { get; init; }

    /// <summary>Angular velocity in radians per second.</summary>
    public float AngularVelocity { get; init; }

    /// <summary>Which parts are tracked (rotation stands for the heading).</summary>
    public TrackingFlags Tracking { get; init; }

    /// <summary>The pose as a transform.</summary>
    public Transform2D Transform => new(Heading, Position);

    /// <inheritdoc/>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"pose2d {Position} {Mathf.RadToDeg(Heading):0.#}°");
}

/// <summary>A ray: an origin and a unit direction. Intersections are left to the game.</summary>
public readonly struct InputRay
{
    /// <summary>Where the ray starts.</summary>
    public Vector3 Origin { get; init; }

    /// <summary>Which way it points (unit length when valid).</summary>
    public Vector3 Direction { get; init; }

    /// <summary>True when the ray is a real, coherent reading with both an origin and a direction.</summary>
    public bool IsValid { get; init; }

    /// <summary>The origin is a real reading (false: unknown, and <see cref="Origin"/> is zero — not a ray from the origin).</summary>
    public bool HasOrigin { get; init; }

    /// <summary>The direction is a real reading.</summary>
    public bool HasDirection { get; init; }

    /// <summary>The point <paramref name="distance"/> along the ray.</summary>
    public Vector3 PointAt(float distance) => Origin + Direction * distance;

    /// <inheritdoc/>
    public override string ToString() => IsValid ? $"ray {Origin} → {Direction}" : HasDirection ? $"ray from an unknown origin → {Direction}" : "no ray";
}

/// <summary>One finger on a touchscreen as one coherent sample.</summary>
public readonly struct TouchContact
{
    /// <summary>The finger's index as Godot reports it.</summary>
    public int FingerId { get; init; }

    /// <summary>Position in viewport pixels.</summary>
    public Vector2 Position { get; init; }

    /// <summary>Movement since the previous frame, in pixels.</summary>
    public Vector2 Delta { get; init; }

    /// <summary>
    /// Velocity in pixels per second, as Godot reports it. An Ended sample keeps the finger's last velocity if it moved
    /// just before it was lifted (see <see cref="InputSource.ReleaseVelocityWindow"/>), else zero; a Canceled one: zero.
    /// </summary>
    public Vector2 Velocity { get; init; }

    /// <summary>
    /// <see cref="Velocity"/> is a real reading (<see cref="ActionValueFlags.LinearVelocityTracked"/> on the value):
    /// false on a Canceled sample, whose velocity is zero because there is none to report.
    /// </summary>
    public bool VelocityValid { get; init; }

    /// <summary>Pressure 0…1 (0 on screens that do not report it).</summary>
    public float Pressure { get; init; }

    /// <summary>Where the contact is in its life.</summary>
    public ContactPhase Phase { get; init; }

    /// <summary>When the sample arrived, in microseconds on the player's clock.</summary>
    public ulong TimestampUsec { get; init; }

    /// <summary>True from Began until (not including) Ended or Canceled.</summary>
    public bool IsDown => Phase is ContactPhase.Began or ContactPhase.Moved or ContactPhase.Stationary;

    /// <inheritdoc/>
    public override string ToString() => $"finger {FingerId} {Phase} {Position}";
}

/// <summary>A pen or stylus as one coherent sample.</summary>
public readonly struct PenSample
{
    /// <summary>Position in viewport pixels.</summary>
    public Vector2 Position { get; init; }

    /// <summary>Movement since the previous frame, in pixels.</summary>
    public Vector2 Delta { get; init; }

    /// <summary>Pressure 0…1.</summary>
    public float Pressure { get; init; }

    /// <summary>Tilt in X and Y, −1…1.</summary>
    public Vector2 Tilt { get; init; }

    /// <summary>True while the eraser end is used.</summary>
    public bool Eraser { get; init; }

    /// <summary>True while the pen touches.</summary>
    public bool InContact { get; init; }

    /// <summary>True while the pen hovers in range (Godot does not report this; always false with its own events).</summary>
    public bool Hovering { get; init; }

    /// <summary>Barrel rotation in radians (Godot does not report this; always 0 with its own events).</summary>
    public float BarrelRotation { get; init; }

    /// <summary>When the sample arrived, in microseconds on the player's clock.</summary>
    public ulong TimestampUsec { get; init; }

    /// <inheritdoc/>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"pen {Position} p={Pressure:0.##}{(Eraser ? " eraser" : "")}");
}

/// <summary>Helpers for <see cref="TrackingFlags"/>.</summary>
internal static class TrackingStates
{
    /// <summary>Tracked, partial or unavailable.</summary>
    public static TrackingState Of(TrackingFlags flags)
    {
        bool position = (flags & TrackingFlags.Position) != 0, rotation = (flags & TrackingFlags.Rotation) != 0;
        return position && rotation ? TrackingState.Tracked : position || rotation ? TrackingState.Partial : TrackingState.Unavailable;
    }

    /// <summary>Whether position or rotation is tracked: what makes a pose, a joint or a skeleton count as tracked.</summary>
    internal static bool IsTracked(TrackingFlags flags) => (flags & (TrackingFlags.Position | TrackingFlags.Rotation)) != 0;

    /// <summary>
    /// The flags of a pose value: its tracking, present when anything is tracked, and with <paramref name="coherent"/>
    /// coherent, then valid and actuated when position or rotation is tracked.
    /// </summary>
    internal static ActionValueFlags PoseFlags(TrackingFlags tracking, bool coherent)
    {
        var flags = ToValueFlags(tracking);
        if (tracking != TrackingFlags.None) flags |= ActionValueFlags.Present;
        if (coherent) flags |= ActionValueFlags.Coherent;
        if (coherent && IsTracked(tracking)) flags |= ActionValueFlags.Valid | ActionValueFlags.Actuated;
        return flags;
    }

    internal static TrackingFlags FromValueFlags(ActionValueFlags flags)
    {
        var tracking = TrackingFlags.None;
        if ((flags & ActionValueFlags.PositionTracked) != 0) tracking |= TrackingFlags.Position;
        if ((flags & ActionValueFlags.RotationTracked) != 0) tracking |= TrackingFlags.Rotation;
        if ((flags & ActionValueFlags.LinearVelocityTracked) != 0) tracking |= TrackingFlags.LinearVelocity;
        if ((flags & ActionValueFlags.AngularVelocityTracked) != 0) tracking |= TrackingFlags.AngularVelocity;
        return tracking;
    }

    internal static ActionValueFlags ToValueFlags(TrackingFlags tracking)
    {
        var flags = ActionValueFlags.None;
        if ((tracking & TrackingFlags.Position) != 0) flags |= ActionValueFlags.PositionTracked;
        if ((tracking & TrackingFlags.Rotation) != 0) flags |= ActionValueFlags.RotationTracked;
        if ((tracking & TrackingFlags.LinearVelocity) != 0) flags |= ActionValueFlags.LinearVelocityTracked;
        if ((tracking & TrackingFlags.AngularVelocity) != 0) flags |= ActionValueFlags.AngularVelocityTracked;
        return flags;
    }
}

/// <summary>
/// Which <see cref="ValueField"/>s each kind has and where they are stored. Fields are the public shape of a
/// structured value; lanes are only its storage.
/// </summary>
public static class ValueFields
{
    /// <summary>The value kinds grouped by what they are, for pickers (discrete, numerical, rotation, spatial, contact, tracking and devices).</summary>
    internal static readonly (string Group, ActionValueKind[] Kinds)[] Groups =
    {
        ("Discrete", new[] { ActionValueKind.Digital, ActionValueKind.Integer, ActionValueKind.Enum }),
        ("Numerical", new[] { ActionValueKind.Axis1D, ActionValueKind.Axis2D, ActionValueKind.Axis3D, ActionValueKind.Axis4D }),
        ("Rotation", new[] { ActionValueKind.Quaternion, ActionValueKind.Euler }),
        ("Spatial", new[] { ActionValueKind.Pose2D, ActionValueKind.Pose3D, ActionValueKind.Ray3D }),
        ("Contact", new[] { ActionValueKind.TouchContact, ActionValueKind.PenSample }),
        ("Tracking & devices", new[] { ActionValueKind.Skeleton, ActionValueKind.Custom }),
    };

    /// <summary>True for the kinds whose values are records rather than plain numbers.</summary>
    public static bool IsStructured(ActionValueKind kind)
        => kind is ActionValueKind.Pose2D or ActionValueKind.Pose3D or ActionValueKind.Ray3D or ActionValueKind.TouchContact or ActionValueKind.PenSample
            or ActionValueKind.Enum or ActionValueKind.Skeleton or ActionValueKind.Custom;

    /// <summary>True for kinds read from several channels as one sample (poses, rays, contacts, pens).</summary>
    public static bool IsSampled(ActionValueKind kind)
        => kind is ActionValueKind.Pose2D or ActionValueKind.Pose3D or ActionValueKind.Ray3D or ActionValueKind.TouchContact or ActionValueKind.PenSample
            or ActionValueKind.Skeleton or ActionValueKind.Custom;

    /// <summary>True for kinds whose value refers to a record (<see cref="ActionValue.Payload"/>): skeletons and custom values.</summary>
    public static bool HasPayload(ActionValueKind kind) => kind is ActionValueKind.Skeleton or ActionValueKind.Custom;

    /// <summary>The fields a kind has (numeric kinds: only <see cref="ValueField.Primary"/>).</summary>
    public static ValueField Of(ActionValueKind kind) => kind switch
    {
        ActionValueKind.Pose2D => ValueField.Primary | ValueField.Position | ValueField.Heading | ValueField.Velocity | ValueField.AngularVelocity,
        ActionValueKind.Pose3D => ValueField.Primary | ValueField.Position | ValueField.Rotation | ValueField.Velocity | ValueField.AngularVelocity,
        ActionValueKind.Ray3D => ValueField.Primary | ValueField.Direction | ValueField.Origin,
        ActionValueKind.TouchContact => ValueField.Primary | ValueField.Position | ValueField.Delta | ValueField.Velocity | ValueField.Pressure,
        ActionValueKind.PenSample => ValueField.Primary | ValueField.Position | ValueField.Delta | ValueField.Pressure | ValueField.Tilt,
        ActionValueKind.Skeleton => ValueField.Primary | ValueField.Position | ValueField.Rotation,
        ActionValueKind.Custom => ValueField.Primary | ValueField.Lane1 | ValueField.Lane2 | ValueField.Lane3,
        _ => ValueField.Primary,
    };

    /// <summary>The field <see cref="ValueField.Primary"/> stands for in a kind (numeric kinds: Primary itself).</summary>
    public static ValueField PrimaryOf(ActionValueKind kind) => kind switch
    {
        ActionValueKind.Pose2D or ActionValueKind.Pose3D or ActionValueKind.TouchContact or ActionValueKind.PenSample or ActionValueKind.Skeleton => ValueField.Position,
        ActionValueKind.Ray3D => ValueField.Direction,
        _ => ValueField.Primary,
    };

    /// <summary>True for fields that are absolute readings (positions, origins, rotations, headings) rather than amounts.</summary>
    public static bool IsAbsolute(ValueField field)
        => field is ValueField.Primary or ValueField.Position or ValueField.Origin or ValueField.Rotation or ValueField.Heading or ValueField.Direction;

    /// <summary>Resolves <see cref="ValueField.Primary"/> to the kind's primary field.</summary>
    public static ValueField Resolve(ActionValueKind kind, ValueField field) => field == ValueField.Primary ? PrimaryOf(kind) : field;

    /// <summary>A set of fields with <see cref="ValueField.Primary"/> (if in it) replaced by the kind's primary field.</summary>
    internal static ValueField ResolveSet(ActionValueKind kind, ValueField fields)
        => (fields & ValueField.Primary) == 0 ? fields : (fields & ~ValueField.Primary) | PrimaryOf(kind);

    /// <summary>Whether a kind has a field.</summary>
    public static bool Has(ActionValueKind kind, ValueField field) => field != ValueField.None && (Of(kind) & field) == field;

    /// <summary>Lane, first component and component count of a field in a kind; lane −1 when the kind has no such field.</summary>
    internal static (int Lane, int Offset, int Count) Slot(ActionValueKind kind, ValueField field)
    {
        field = Resolve(kind, field);
        switch (kind)
        {
            case ActionValueKind.Pose2D:
                return field switch
                {
                    ValueField.Position => (0, 0, 2),
                    ValueField.Heading => (1, 0, 1),
                    ValueField.AngularVelocity => (1, 1, 1),
                    ValueField.Velocity => (2, 0, 2),
                    _ => (-1, 0, 0),
                };
            case ActionValueKind.Pose3D:
                return field switch
                {
                    ValueField.Position => (0, 0, 3),
                    ValueField.Rotation => (1, 0, 4),
                    ValueField.Velocity => (2, 0, 3),
                    ValueField.AngularVelocity => (3, 0, 3),
                    _ => (-1, 0, 0),
                };
            case ActionValueKind.Ray3D:
                return field switch
                {
                    ValueField.Direction => (0, 0, 3),
                    ValueField.Origin => (1, 0, 3),
                    _ => (-1, 0, 0),
                };
            case ActionValueKind.Skeleton:
                return field switch
                {
                    ValueField.Position => (0, 0, 3),
                    ValueField.Rotation => (1, 0, 4),
                    _ => (-1, 0, 0),
                };
            case ActionValueKind.Custom:
                return field switch
                {
                    ValueField.Primary => (0, 0, 4),
                    ValueField.Lane1 => (1, 0, 4),
                    ValueField.Lane2 => (2, 0, 4),
                    ValueField.Lane3 => (3, 0, 4),
                    _ => (-1, 0, 0),
                };
            case ActionValueKind.TouchContact:
                return field switch
                {
                    ValueField.Position => (0, 0, 2),
                    ValueField.Delta => (1, 0, 2),
                    ValueField.Velocity => (2, 0, 2),
                    ValueField.Pressure => (3, 0, 1),
                    _ => (-1, 0, 0),
                };
            case ActionValueKind.PenSample:
                return field switch
                {
                    ValueField.Position => (0, 0, 2),
                    ValueField.Delta => (1, 0, 2),
                    ValueField.Tilt => (2, 0, 2),
                    ValueField.Pressure => (3, 0, 1),
                    _ => (-1, 0, 0),
                };
            default:
                return field == ValueField.Primary ? (0, 0, 4) : (-1, 0, 0);
        }
    }
}
