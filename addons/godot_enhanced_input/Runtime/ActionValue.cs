using System;
using Godot;
using System.Globalization;

namespace GodotEnhancedInput;

/// <summary>
/// The value of a game action: its kind, its numbers and — for structured kinds — what it says about itself.
/// <list type="bullet">
/// <item><see cref="Raw"/> (lane 0) carries up to four components; components the kind does not have are zero.
/// A <see cref="ActionValueKind.Quaternion"/> value holds (x, y, z, w) and reads as the identity when zero; an
/// <see cref="ActionValueKind.Euler"/> value holds angles in radians.</item>
/// <item>Structured kinds (poses, rays, contacts, pens, skeletons, custom values) keep their other fields in three
/// more lanes — an enum option uses lane 0 only —
/// (see <see cref="GetField"/>: the lanes are storage, the fields are the shape) and their state in
/// <see cref="Flags"/>, <see cref="Phase"/> and <see cref="Sample"/> — never inside a number, so no modifier and
/// no magnitude ever sees it.</item>
/// </list>
/// Numeric kinds leave the extra lanes zero and the flags <see cref="ActionValueFlags.None"/>, so they behave
/// exactly as before structured values existed.
/// </summary>
public readonly struct ActionValue : IEquatable<ActionValue>
{
    /// <summary>The value's shape.</summary>
    public ActionValueKind Kind { get; }

    /// <summary>Presence, validity, actuation and tracking of a structured value (<see cref="ActionValueFlags.None"/> for numeric kinds).</summary>
    public ActionValueFlags Flags { get; }

    /// <summary>A touch contact's phase (<see cref="ContactPhase.None"/> for every other kind).</summary>
    public ContactPhase Phase { get; }

    /// <summary>The components as stored, unconverted (lane 0, the primary field). For <see cref="ActionValueKind.Digital"/> the strength is in X.</summary>
    public Vector4 Raw { get; }

    /// <summary>Second storage lane of a structured value (see <see cref="GetField"/>).</summary>
    public Vector4 Lane1 { get; }

    /// <summary>Third storage lane of a structured value.</summary>
    public Vector4 Lane2 { get; }

    /// <summary>Fourth storage lane of a structured value.</summary>
    public Vector4 Lane3 { get; }

    /// <summary>When and where a structured sample was taken.</summary>
    public InputSampleInfo Sample { get; }

    /// <summary>
    /// The record a skeleton or custom value refers to (an <see cref="InputSkeleton"/>, an <see cref="ICustomInputPayload"/>);
    /// null for every other kind. Payloads are immutable snapshots: values refer to them, nothing copies them.
    /// </summary>
    public object Payload { get; }

    /// <summary>A value of a kind from four components, stored as given.</summary>
    [ApiTier(ApiTier.Extension)]
    public ActionValue(ActionValueKind kind, Vector4 raw)
    {
        Kind = kind;
        Raw = raw;
        Flags = ActionValueFlags.None;
        Phase = ContactPhase.None;
        Lane1 = Lane2 = Lane3 = Vector4.Zero;
        Sample = default;
        Payload = null;
    }

    /// <summary>A value with every part given (structured kinds; tools, tests and injection).</summary>
    [ApiTier(ApiTier.Extension)]
    public ActionValue(ActionValueKind kind, Vector4 raw, Vector4 lane1, Vector4 lane2, Vector4 lane3,
        ActionValueFlags flags, ContactPhase phase = ContactPhase.None, InputSampleInfo sample = default, object payload = null)
    {
        Kind = kind;
        Raw = raw;
        Lane1 = lane1;
        Lane2 = lane2;
        Lane3 = lane3;
        Flags = flags;
        Phase = phase;
        Sample = sample;
        Payload = payload;
    }

    /// <summary>A value of a kind from three components.</summary>
    [ApiTier(ApiTier.Extension)]
    public ActionValue(ActionValueKind kind, Vector3 raw) : this(kind, new Vector4(raw.X, raw.Y, raw.Z, 0f)) { }

    /// <summary>A quaternion value.</summary>
    public ActionValue(Quaternion rotation) : this(ActionValueKind.Quaternion, new Vector4(rotation.X, rotation.Y, rotation.Z, rotation.W)) { }

    /// <summary>A zero value of the given kind (for a quaternion: no rotation; for a structured kind: not present).</summary>
    public static ActionValue Zero(ActionValueKind kind) => new(kind, Vector4.Zero);

    /// <summary>
    /// Builds a value of the given kind from any vector: keeps only the components the kind has.
    /// A digital value takes the vector's length as its strength.
    /// </summary>
    public static ActionValue From(ActionValueKind kind, Vector4 raw) => new(kind, Shape(kind, raw));

    /// <inheritdoc cref="From(ActionValueKind, Vector4)"/>
    public static ActionValue From(ActionValueKind kind, Vector3 raw) => From(kind, new Vector4(raw.X, raw.Y, raw.Z, 0f));

    /// <summary>
    /// Keeps only the components <paramref name="kind"/> has in its primary lane (see
    /// <see cref="From(ActionValueKind, Vector4)"/>): one for Integer and Enum, two for 2D positions, three for 3D ones.
    /// </summary>
    [ApiTier(ApiTier.Extension)]
    public static Vector4 Shape(ActionValueKind kind, Vector4 raw) => kind switch
    {
        ActionValueKind.Digital => new Vector4(raw.Length(), 0f, 0f, 0f),
        ActionValueKind.Axis1D or ActionValueKind.Integer or ActionValueKind.Enum => new Vector4(raw.X, 0f, 0f, 0f),
        ActionValueKind.Axis2D or ActionValueKind.Pose2D or ActionValueKind.TouchContact or ActionValueKind.PenSample => new Vector4(raw.X, raw.Y, 0f, 0f),
        ActionValueKind.Axis3D or ActionValueKind.Euler or ActionValueKind.Pose3D or ActionValueKind.Ray3D or ActionValueKind.Skeleton => new Vector4(raw.X, raw.Y, raw.Z, 0f),
        _ => raw,
    };

    /// <summary>Keeps only the components <paramref name="kind"/> has, for a three-component value.</summary>
    [ApiTier(ApiTier.Extension)]
    public static Vector3 Shape(ActionValueKind kind, Vector3 raw)
    {
        var shaped = Shape(kind, new Vector4(raw.X, raw.Y, raw.Z, 0f));
        return new Vector3(shaped.X, shaped.Y, shaped.Z);
    }

    /// <summary>
    /// How strongly a value of this kind is actuated: the vector length, or — for a quaternion — the
    /// rotation angle away from the identity as a fraction of half a turn (0…1). For structured kinds this is
    /// the length of the primary field and only informational: their actuation is <see cref="IsActuated"/>.
    /// </summary>
    [ApiTier(ApiTier.Extension)]
    public static float MagnitudeOf(ActionValueKind kind, Vector4 raw)
    {
        if (kind != ActionValueKind.Quaternion) return raw.Length();
        if (raw == Vector4.Zero) return 0f;
        float length = raw.Length();
        float w = Mathf.Clamp(Mathf.Abs(raw.W) / length, 0f, 1f);
        return 2f * Mathf.Acos(w) / Mathf.Pi;
    }

    /// <summary>True when a value of this kind means "no input" (zero; for a quaternion also the identity). Numbers only: structured kinds use their flags.</summary>
    [ApiTier(ApiTier.Extension)]
    public static bool IsZeroOf(ActionValueKind kind, Vector4 raw)
        => raw == Vector4.Zero || (kind == ActionValueKind.Quaternion && raw.X == 0f && raw.Y == 0f && raw.Z == 0f);

    /// <summary>
    /// Per component, whichever of the two is further from zero; a tie keeps <paramref name="a"/>'s. How bindings add up
    /// under <see cref="ValueAccumulation.Strongest"/> and how <see cref="CombineOperation.Strongest"/> mixes two vectors.
    /// </summary>
    internal static Vector4 StrongerPerComponent(Vector4 a, Vector4 b)
        => new(Stronger(a.X, b.X), Stronger(a.Y, b.Y), Stronger(a.Z, b.Z), Stronger(a.W, b.W));

    // Whichever is further from zero; a tie (or NaN) keeps a.
    private static float Stronger(float a, float b) => Mathf.Abs(b) > Mathf.Abs(a) ? b : a;

    /// <summary>
    /// True when the value means input: for numeric kinds any component non-zero (a quaternion other than the
    /// identity); for structured kinds <see cref="IsActuated"/>.
    /// </summary>
    internal bool IsNonZero => ValueFields.IsStructured(Kind) ? (Flags & ActionValueFlags.Actuated) != 0 : !IsZeroOf(Kind, Raw);

    /// <summary>
    /// The length of the primary field (digital: its strength; quaternion: its angle, see <see cref="MagnitudeOf"/>).
    /// Informational for structured kinds: their actuation is <see cref="IsActuated"/>, never a magnitude.
    /// </summary>
    public float Magnitude => MagnitudeOf(Kind, Raw);

    /// <summary>
    /// How strongly the value is actuated, for comparing bindings (<see cref="BindingOwnership.Strongest"/>); 0 when it
    /// is not actuated. A touch contact or pen: its pressure. A pose or skeleton: how many of position, rotation, linear
    /// and angular velocity are tracked (0…4). A ray or an option: 1. Numeric kinds and custom values: <see cref="Magnitude"/>.
    /// </summary>
    public float Strength
    {
        get
        {
            if (!IsActuated) return 0f;
            switch (Kind)
            {
                case ActionValueKind.TouchContact or ActionValueKind.PenSample:
                    return Lane3.X;
                case ActionValueKind.Pose2D or ActionValueKind.Pose3D or ActionValueKind.Skeleton:
                    int tracked = 0;
                    if (Has(ActionValueFlags.PositionTracked)) tracked++;
                    if (Has(ActionValueFlags.RotationTracked)) tracked++;
                    if (Has(ActionValueFlags.LinearVelocityTracked)) tracked++;
                    if (Has(ActionValueFlags.AngularVelocityTracked)) tracked++;
                    return tracked;
                case ActionValueKind.Ray3D or ActionValueKind.Enum:
                    return 1f;
                default:
                    return Magnitude;
            }
        }
    }

    /// <summary>A reading exists (structured kinds, see <see cref="ActionValueFlags.Present"/>); numeric kinds: whether the value is not zero.</summary>
    public bool IsPresent => ValueFields.IsStructured(Kind) ? (Flags & ActionValueFlags.Present) != 0 : !IsZeroOf(Kind, Raw);

    /// <summary>Present, and its fields are real readings (structured kinds, see <see cref="ActionValueFlags.Valid"/>); numeric kinds: whether the value is not zero.</summary>
    public bool IsValid => ValueFields.IsStructured(Kind) ? (Flags & ActionValueFlags.Valid) != 0 : !IsZeroOf(Kind, Raw);

    /// <summary>The kind's own actuation, which triggers use: for structured kinds <see cref="ActionValueFlags.Actuated"/>; for numeric kinds any component non-zero (a quaternion other than the identity).</summary>
    public bool IsActuated => IsNonZero;

    /// <summary>True when the value has any of these flags.</summary>
    public bool Has(ActionValueFlags flags) => (Flags & flags) != 0;

    // The As… readers follow the value's kind, like Read<T> follows the action's: a kind converts only to the types that
    // keep its meaning, and the others throw. Raw, Lane1…Lane3 and GetField are the unchecked components.

    /// <summary>On/off reading, for every kind: true when the value is non-zero (structured kinds: actuated).</summary>
    public bool AsBool() => IsNonZero;

    /// <summary>
    /// The value as a number: a digital value's strength, a 1D axis as it is, an integer as a whole number. Other kinds
    /// throw <see cref="InvalidOperationException"/>; <see cref="Raw"/> gives the components unchecked. (An action's
    /// <c>Read&lt;float&gt;</c> reads a digital action as 0 or 1: it answers "is it on", this gives the value's number.)
    /// </summary>
    public float AsFloat() => Kind switch
    {
        ActionValueKind.Digital or ActionValueKind.Axis1D => Raw.X,
        ActionValueKind.Integer => WholeX(),
        _ => throw NotA("a number", "AsFloat"),
    };

    /// <summary>The value as a 2D vector: a 1D or 2D axis. Other kinds throw <see cref="InvalidOperationException"/> (see <see cref="AsFloat"/>).</summary>
    public Vector2 AsVector2() => Kind is ActionValueKind.Axis1D or ActionValueKind.Axis2D
        ? new Vector2(Raw.X, Raw.Y)
        : throw NotA("a 2D vector", "AsVector2");

    /// <summary>The value as a 3D vector: a 1D, 2D or 3D axis, or Euler angles. Other kinds throw <see cref="InvalidOperationException"/>.</summary>
    public Vector3 AsVector3() => Kind is ActionValueKind.Axis1D or ActionValueKind.Axis2D or ActionValueKind.Axis3D or ActionValueKind.Euler
        ? new Vector3(Raw.X, Raw.Y, Raw.Z)
        : throw NotA("a 3D vector", "AsVector3");

    /// <summary>The value as a 4D vector: an axis of any size. Other kinds throw <see cref="InvalidOperationException"/>.</summary>
    public Vector4 AsVector4() => Kind is ActionValueKind.Axis1D or ActionValueKind.Axis2D or ActionValueKind.Axis3D or ActionValueKind.Axis4D
        ? Raw
        : throw NotA("a 4D vector", "AsVector4");

    /// <summary>True for the kinds that hold a rotation: <see cref="ActionValueKind.Quaternion"/>, <see cref="ActionValueKind.Euler"/> and <see cref="ActionValueKind.Pose3D"/>.</summary>
    [ApiTier(ApiTier.Extension)]
    public static bool HoldsRotation(ActionValueKind kind) => kind is ActionValueKind.Quaternion or ActionValueKind.Euler or ActionValueKind.Pose3D;

    /// <summary>
    /// The value as a rotation: a quaternion value normalized (identity when zero), Euler angles converted, a 3D
    /// pose's rotation (identity while it is not tracked). Other kinds hold no rotation, whatever their size, and
    /// throw <see cref="InvalidOperationException"/>: a 2D pose has <see cref="AsPose2D"/>, a skeleton its joints
    /// (<see cref="AsSkeleton"/>). See <see cref="TryAsQuaternion"/>.
    /// </summary>
    public Quaternion AsQuaternion()
    {
        if (!HoldsRotation(Kind)) throw NotA("a rotation", "AsQuaternion");
        TryAsQuaternion(out var rotation);
        return rotation;
    }

    /// <summary>
    /// The rotation of a value that holds one (see <see cref="AsQuaternion"/>): false for other kinds and for a 3D pose
    /// whose rotation is not tracked (the identity then).
    /// </summary>
    public bool TryAsQuaternion(out Quaternion rotation)
    {
        switch (Kind)
        {
            case ActionValueKind.Quaternion:
                rotation = ToQuaternion(Raw);
                return true;
            case ActionValueKind.Euler:
                rotation = Quaternion.FromEuler(new Vector3(Raw.X, Raw.Y, Raw.Z));
                return true;
            case ActionValueKind.Pose3D:
                bool tracked = Has(ActionValueFlags.RotationTracked);
                rotation = tracked ? ToQuaternion(Lane1) : Quaternion.Identity;
                return tracked;
            default:
                rotation = Quaternion.Identity;
                return false;
        }
    }

    /// <summary>
    /// The value as Euler angles in radians (YXZ order): an Euler value as it is, a quaternion or a 3D pose's rotation
    /// converted (zero while a pose's rotation is not tracked). Other kinds throw <see cref="InvalidOperationException"/>:
    /// a vector is never read as angles because it has three components. See <see cref="TryAsEuler"/>.
    /// </summary>
    public Vector3 AsEuler()
    {
        if (!HoldsRotation(Kind)) throw NotA("a rotation", "AsEuler");
        TryAsEuler(out var angles);
        return angles;
    }

    /// <summary>The Euler angles of a value that holds a rotation (see <see cref="AsEuler"/>); false like <see cref="TryAsQuaternion"/>.</summary>
    public bool TryAsEuler(out Vector3 angles)
    {
        if (Kind == ActionValueKind.Euler)
        {
            angles = new Vector3(Raw.X, Raw.Y, Raw.Z);
            return true;
        }
        bool ok = TryAsQuaternion(out var rotation);
        angles = ok ? rotation.GetEuler() : Vector3.Zero;
        return ok;
    }

    /// <summary>The value as a rotation basis (see <see cref="AsQuaternion"/>; other kinds throw).</summary>
    public Basis AsBasis() => new(AsQuaternion());

    private InvalidOperationException NotA(string what, string accessor)
        => new($"A {Kind} value is not {what}: {accessor} reads only the kinds that hold one (use TryAs… to check, or read the value as its own kind).");

    /// <summary>A stored (x, y, z, w) quaternion, normalized; zero reads as the identity.</summary>
    [ApiTier(ApiTier.Extension)]
    public static Quaternion ToQuaternion(Vector4 raw)
    {
        if (raw == Vector4.Zero) return Quaternion.Identity;
        var q = new Quaternion(raw.X, raw.Y, raw.Z, raw.W);
        float length = q.Length();
        return length < 1e-6f ? Quaternion.Identity : q / length;
    }

    /// <summary>
    /// A stored value <paramref name="weight"/> of the way from <paramref name="from"/> to <paramref name="to"/>: along
    /// the shortest turn for a <paramref name="rotation"/> (slerp), else component by component (lerp).
    /// </summary>
    internal static Vector4 Blend(Vector4 from, Vector4 to, float weight, bool rotation)
        => rotation ? FromQuaternion(ToQuaternion(from).Slerp(ToQuaternion(to), weight)) : from.Lerp(to, weight);

    /// <summary>
    /// A stored rotation with its angle multiplied by <paramref name="factor"/> (same axis). Zero and the
    /// identity stay as they are.
    /// </summary>
    [ApiTier(ApiTier.Extension)]
    public static Vector4 ScaleRotation(Vector4 raw, float factor)
    {
        if (raw == Vector4.Zero) return raw;
        var q = ToQuaternion(raw);
        float angle = q.GetAngle();
        if (angle < 1e-6f) return FromQuaternion(Quaternion.Identity);
        if (angle > Mathf.Pi) { q = -q; angle = q.GetAngle(); }   // take the short way round
        return FromQuaternion(new Quaternion(q.GetAxis().Normalized(), angle * factor));
    }

    /// <summary>A quaternion stored as (x, y, z, w).</summary>
    [ApiTier(ApiTier.Extension)]
    public static Vector4 FromQuaternion(Quaternion q) => new(q.X, q.Y, q.Z, q.W);

    // ------------------------------------------------------------------
    //  Fields
    // ------------------------------------------------------------------

    private Vector4 Lane(int index) => index switch { 0 => Raw, 1 => Lane1, 2 => Lane2, _ => Lane3 };

    /// <summary>
    /// A field of the value as a vector (unused components zero): a pose's position or rotation, a ray's
    /// direction, a contact's pressure in X… <see cref="ValueField.Primary"/> is the kind's first field; numeric
    /// kinds have only that (their whole value). A field the kind does not have reads as zero.
    /// </summary>
    public Vector4 GetField(ValueField field)
    {
        var (lane, offset, count) = ValueFields.Slot(Kind, field);
        if (lane < 0) return Vector4.Zero;
        var source = Lane(lane);
        var result = Vector4.Zero;
        for (int i = 0; i < count; i++) result[i] = source[offset + i];
        return result;
    }

    /// <summary>The value with one field replaced (kind, flags, phase and sample stay). A field the kind does not have is ignored.</summary>
    public ActionValue WithField(ValueField field, Vector4 value)
    {
        var (lane, offset, count) = ValueFields.Slot(Kind, field);
        if (lane < 0) return this;
        var target = Lane(lane);
        for (int i = 0; i < count; i++) target[offset + i] = value[i];
        return new ActionValue(Kind, lane == 0 ? target : Raw, lane == 1 ? target : Lane1, lane == 2 ? target : Lane2, lane == 3 ? target : Lane3, Flags, Phase, Sample, Payload);
    }

    /// <summary>The value with other flags (numbers, phase, sample and payload stay).</summary>
    public ActionValue WithFlags(ActionValueFlags flags) => new(Kind, Raw, Lane1, Lane2, Lane3, flags, Phase, Sample, Payload);

    /// <summary>The value with another primary lane (everything else stays).</summary>
    public ActionValue WithRaw(Vector4 raw) => new(Kind, raw, Lane1, Lane2, Lane3, Flags, Phase, Sample, Payload);

    /// <summary>The value with other sample information (everything else stays).</summary>
    public ActionValue WithSample(InputSampleInfo sample) => new(Kind, Raw, Lane1, Lane2, Lane3, Flags, Phase, sample, Payload);

    /// <summary>
    /// Same kind, numbers, flags, phase and payload (the payload by reference: every committed sample is a new
    /// record); the sample's time, sequence and source are not compared. A NaN number equals a NaN number, so every value
    /// equals itself.
    /// </summary>
    public bool ContentEquals(in ActionValue other)
        => Kind == other.Kind && Same(Raw, other.Raw) && Same(Lane1, other.Lane1) && Same(Lane2, other.Lane2) && Same(Lane3, other.Lane3)
           && Flags == other.Flags && Phase == other.Phase && ReferenceEquals(Payload, other.Payload);

    // Component by component as float.Equals compares (NaN equals NaN, 0 equals −0), which agrees with the hash code.
    private static bool Same(Vector4 a, Vector4 b) => a.X.Equals(b.X) && a.Y.Equals(b.Y) && a.Z.Equals(b.Z) && a.W.Equals(b.W);

    /// <summary>
    /// Like <see cref="ContentEquals"/>, with each number allowed to differ by up to <paramref name="tolerance"/>; the
    /// kind, flags, phase and payload (a new record: a new skeleton, a new device record) must still be the same. A sample
    /// that only has a newer time is the same content.
    /// </summary>
    public bool ContentEqualsWithin(in ActionValue other, float tolerance)
    {
        if (tolerance <= 0f) return ContentEquals(other);
        return Kind == other.Kind && Flags == other.Flags && Phase == other.Phase && ReferenceEquals(Payload, other.Payload)
               && Near(Raw, other.Raw, tolerance) && Near(Lane1, other.Lane1, tolerance) && Near(Lane2, other.Lane2, tolerance) && Near(Lane3, other.Lane3, tolerance);

        static bool Near(Vector4 a, Vector4 b, float tolerance)
        {
            var d = (a - b).Abs();
            return d.X <= tolerance && d.Y <= tolerance && d.Z <= tolerance && d.W <= tolerance;
        }
    }

    // ------------------------------------------------------------------
    //  Structured readings
    // ------------------------------------------------------------------

    /// <summary>
    /// The value as a whole number, for the kinds that hold one (as <c>Read&lt;int&gt;</c> reads them): an
    /// <see cref="ActionValueKind.Integer"/> value, or an <see cref="ActionValueKind.Enum"/> value's option index (0 is a
    /// real option; see <see cref="IsPresent"/>). Other kinds throw <see cref="InvalidOperationException"/>: an axis or a
    /// digital strength is not a count (use <see cref="AsFloat"/>, or <see cref="Raw"/> for the unchecked components).
    /// X is rounded to the nearest, halves away from zero (an Integer action has already rounded it its own way); an
    /// integer is exact within ±<see cref="EnhancedInputAction.IntegerLimit"/> (2^24, the range <see cref="FromInt"/> keeps),
    /// a stored number beyond the int range saturates and NaN reads as 0.
    /// </summary>
    public int AsInt() => Kind is ActionValueKind.Integer or ActionValueKind.Enum ? WholeX() : throw NotA("a whole number", "AsInt");

    /// <summary>An enum action's option index (0 is a real option; see <see cref="IsPresent"/>).</summary>
    internal int AsOptionIndex() => WholeX();

    // X as a whole number, unchecked.
    private int WholeX()
    {
        // Compared in double: as a float, int.MaxValue rounds up to 2^31, which would overflow to int.MinValue.
        double x = Math.Round((double)Raw.X, MidpointRounding.AwayFromZero);
        if (double.IsNaN(x)) return 0;
        return (int)Math.Clamp(x, int.MinValue, int.MaxValue);
    }

    /// <summary>
    /// The value as a 3D pose: a 3D pose as it is, a 2D pose lifted onto the XY plane (its heading a rotation around Z),
    /// a rotation as a rotation-only pose. Other kinds throw <see cref="InvalidOperationException"/>: a vector is never
    /// read as a position because of its size, and a skeleton's pose is one of its joints (<see cref="AsSkeleton"/>).
    /// <see cref="InputPose.Tracking"/> says which fields are real. See <see cref="TryAsPose"/>.
    /// </summary>
    public InputPose AsPose()
    {
        if (Kind is not (ActionValueKind.Pose3D or ActionValueKind.Pose2D or ActionValueKind.Quaternion or ActionValueKind.Euler))
            throw NotA("a pose", "AsPose");
        TryAsPose(out var pose);
        return pose;
    }

    /// <summary>The value as a 3D pose (see <see cref="AsPose"/>): false for other kinds and while neither position nor rotation is tracked.</summary>
    public bool TryAsPose(out InputPose pose)
    {
        switch (Kind)
        {
            case ActionValueKind.Pose3D:
                pose = new InputPose
                {
                    Position = new Vector3(Raw.X, Raw.Y, Raw.Z),
                    Rotation = ToQuaternion(Lane1),
                    LinearVelocity = new Vector3(Lane2.X, Lane2.Y, Lane2.Z),
                    AngularVelocity = new Vector3(Lane3.X, Lane3.Y, Lane3.Z),
                    Tracking = TrackingStates.FromValueFlags(Flags),
                };
                break;
            case ActionValueKind.Pose2D:
            {
                TryAsPose2D(out var p);
                pose = new InputPose
                {
                    Position = new Vector3(p.Position.X, p.Position.Y, 0f),
                    Rotation = new Quaternion(Vector3.Back, p.Heading),
                    LinearVelocity = new Vector3(p.Velocity.X, p.Velocity.Y, 0f),
                    AngularVelocity = new Vector3(0f, 0f, p.AngularVelocity),
                    Tracking = p.Tracking,
                };
                break;
            }
            case ActionValueKind.Quaternion or ActionValueKind.Euler:
                TryAsQuaternion(out var rotation);
                pose = new InputPose { Rotation = rotation, Tracking = IsNonZero ? TrackingFlags.Rotation : TrackingFlags.None };
                break;
            default:
                pose = new InputPose { Rotation = Quaternion.Identity };
                return false;
        }
        return pose.State != TrackingState.Unavailable;
    }

    /// <summary>
    /// The value as a 2D pose: a 2D pose as it is, a 3D pose projected (X, Y, and its roll as the heading). Other kinds
    /// throw <see cref="InvalidOperationException"/>. See <see cref="TryAsPose2D"/>.
    /// </summary>
    public InputPose2D AsPose2D()
    {
        if (Kind is not (ActionValueKind.Pose2D or ActionValueKind.Pose3D)) throw NotA("a pose", "AsPose2D");
        TryAsPose2D(out var pose);
        return pose;
    }

    /// <summary>The value as a 2D pose (see <see cref="AsPose2D"/>): false for other kinds and while neither position nor heading is tracked.</summary>
    public bool TryAsPose2D(out InputPose2D pose)
    {
        if (Kind == ActionValueKind.Pose2D)
            pose = new InputPose2D
            {
                Position = new Vector2(Raw.X, Raw.Y),
                Heading = Lane1.X,
                AngularVelocity = Lane1.Y,
                Velocity = new Vector2(Lane2.X, Lane2.Y),
                Tracking = TrackingStates.FromValueFlags(Flags),
            };
        else if (Kind == ActionValueKind.Pose3D)
        {
            TryAsPose(out var p3);
            pose = new InputPose2D
            {
                Position = new Vector2(p3.Position.X, p3.Position.Y),
                Heading = p3.Rotation.GetEuler().Z,
                Velocity = new Vector2(p3.LinearVelocity.X, p3.LinearVelocity.Y),
                AngularVelocity = p3.AngularVelocity.Z,
                Tracking = p3.Tracking,
            };
        }
        else
        {
            pose = default;
            return false;
        }
        return TrackingStates.IsTracked(pose.Tracking);
    }

    /// <summary>The value as a ray (<see cref="InputRay.IsValid"/> says whether it is one now); other kinds throw <see cref="InvalidOperationException"/>. See <see cref="TryAsRay"/>.</summary>
    public InputRay AsRay()
    {
        if (Kind != ActionValueKind.Ray3D) throw NotA("a ray", "AsRay");
        TryAsRay(out var ray);
        return ray;
    }

    /// <summary>The value as a ray: false for other kinds and while the ray is not valid.</summary>
    public bool TryAsRay(out InputRay ray)
    {
        if (Kind != ActionValueKind.Ray3D)
        {
            ray = new InputRay();
            return false;
        }
        ray = new InputRay
        {
            Direction = new Vector3(Raw.X, Raw.Y, Raw.Z), Origin = new Vector3(Lane1.X, Lane1.Y, Lane1.Z), IsValid = IsValid,
            HasOrigin = Has(ActionValueFlags.PositionTracked), HasDirection = Has(ActionValueFlags.RotationTracked),
        };
        return ray.IsValid;
    }

    /// <summary>The value as a touch contact (no finger: finger −1, phase None); other kinds throw <see cref="InvalidOperationException"/>. See <see cref="TryAsTouch"/>.</summary>
    public TouchContact AsTouch()
    {
        if (Kind != ActionValueKind.TouchContact) throw NotA("a touch contact", "AsTouch");
        TryAsTouch(out var contact);
        return contact;
    }

    /// <summary>The value as a touch contact: false for other kinds and while there is no contact (finger −1).</summary>
    public bool TryAsTouch(out TouchContact contact)
    {
        if (Kind != ActionValueKind.TouchContact)
        {
            contact = new TouchContact { FingerId = -1 };
            return false;
        }
        contact = new TouchContact
        {
            FingerId = IsPresent ? Sample.SourceId : -1,
            Position = new Vector2(Raw.X, Raw.Y),
            Delta = new Vector2(Lane1.X, Lane1.Y),
            Velocity = new Vector2(Lane2.X, Lane2.Y),
            VelocityValid = Has(ActionValueFlags.LinearVelocityTracked),
            Pressure = Lane3.X,
            Phase = Phase,
            TimestampUsec = Sample.TimestampUsec,
        };
        return IsPresent;
    }

    /// <summary>The value as a pen sample (not in contact when there is none); other kinds throw <see cref="InvalidOperationException"/>. See <see cref="TryAsPen"/>.</summary>
    public PenSample AsPen()
    {
        if (Kind != ActionValueKind.PenSample) throw NotA("a pen sample", "AsPen");
        TryAsPen(out var pen);
        return pen;
    }

    /// <summary>The value as a pen sample: false for other kinds and while the pen neither touches nor hovers.</summary>
    public bool TryAsPen(out PenSample pen)
    {
        if (Kind != ActionValueKind.PenSample)
        {
            pen = new PenSample();
            return false;
        }
        pen = new PenSample
        {
            Position = new Vector2(Raw.X, Raw.Y),
            Delta = new Vector2(Lane1.X, Lane1.Y),
            Tilt = new Vector2(Lane2.X, Lane2.Y),
            Pressure = Lane3.X,
            BarrelRotation = Lane3.Y,
            Eraser = Has(ActionValueFlags.Eraser),
            InContact = IsActuated,
            Hovering = Has(ActionValueFlags.Hovering),
            TimestampUsec = Sample.TimestampUsec,
        };
        return pen.InContact || pen.Hovering;
    }

    /// <summary>A skeleton value's snapshot of every joint; null when no skeleton is present (or for other kinds).</summary>
    public InputSkeleton AsSkeleton() => Kind == ActionValueKind.Skeleton && IsPresent ? Payload as InputSkeleton : null;

    /// <summary>A custom value's record as <typeparamref name="T"/>; null when there is none or it is another type.</summary>
    public T AsCustom<T>() where T : class => Kind == ActionValueKind.Custom ? Payload as T : null;

    /// <summary>
    /// A skeleton value referring to <paramref name="skeleton"/>: present while any joint is tracked, valid and
    /// actuated while the root joint is (and the sample is coherent); the root's position and rotation are its fields.
    /// </summary>
    public static ActionValue FromSkeleton(InputSkeleton skeleton, InputSampleInfo sample = default, bool coherent = true)
    {
        if (skeleton == null || !skeleton.IsTracked) return Zero(ActionValueKind.Skeleton);
        var root = skeleton.Root;
        var flags = ActionValueFlags.Present | TrackingStates.ToValueFlags(root.Tracking);
        if (coherent) flags |= ActionValueFlags.Coherent;
        if (coherent && root.IsTracked) flags |= ActionValueFlags.Valid | ActionValueFlags.Actuated;
        return new ActionValue(ActionValueKind.Skeleton, V(root.Position), FromQuaternion(root.Rotation), V(root.LinearVelocity), V(root.AngularVelocity),
            flags, ContactPhase.None, sample, skeleton);
    }

    /// <summary>
    /// A custom value: four numeric lanes the device chooses (modifiers and triggers work on them), its own flags
    /// (<see cref="ActionValueFlags.Present"/>, <see cref="ActionValueFlags.Actuated"/>…) and its record.
    /// </summary>
    public static ActionValue FromCustom(ICustomInputPayload payload, ActionValueFlags flags, Vector4 lane0 = default, Vector4 lane1 = default,
        Vector4 lane2 = default, Vector4 lane3 = default, InputSampleInfo sample = default)
        => new(ActionValueKind.Custom, lane0, lane1, lane2, lane3, flags, ContactPhase.None, sample, payload);

    /// <summary>A 3D pose value. Present when anything is tracked; valid and actuated when coherent with position or rotation tracked.</summary>
    public static ActionValue FromPose(in InputPose pose, InputSampleInfo sample = default, bool coherent = true)
    {
        var flags = TrackingStates.PoseFlags(pose.Tracking, coherent);
        var rotation = pose.Rotation == default ? Quaternion.Identity : pose.Rotation;
        return new ActionValue(ActionValueKind.Pose3D, V(pose.Position), FromQuaternion(rotation), V(pose.LinearVelocity), V(pose.AngularVelocity), flags, ContactPhase.None, sample);
    }

    /// <summary>A 2D pose value (rotation tracking stands for the heading).</summary>
    public static ActionValue FromPose2D(in InputPose2D pose, InputSampleInfo sample = default, bool coherent = true)
    {
        var flags = TrackingStates.PoseFlags(pose.Tracking, coherent);
        return new ActionValue(ActionValueKind.Pose2D, new Vector4(pose.Position.X, pose.Position.Y, 0f, 0f), new Vector4(pose.Heading, pose.AngularVelocity, 0f, 0f),
            new Vector4(pose.Velocity.X, pose.Velocity.Y, 0f, 0f), Vector4.Zero, flags, ContactPhase.None, sample);
    }

    /// <summary>
    /// A ray value (the direction is normalized). Its origin and direction are tracked separately
    /// (<see cref="ActionValueFlags.PositionTracked"/>, <see cref="ActionValueFlags.RotationTracked"/>): a ray is valid
    /// and actuated only with both. A ray whose origin is unknown (<paramref name="hasOrigin"/> false: a direction alone)
    /// or whose direction is zero is present but partial, never a ray from (0, 0, 0).
    /// </summary>
    public static ActionValue FromRay(Vector3 origin, Vector3 direction, InputSampleInfo sample = default, bool coherent = true, bool hasOrigin = true)
    {
        bool hasDirection = direction.LengthSquared() > 1e-12f;
        var flags = ActionValueFlags.Present;
        if (coherent) flags |= ActionValueFlags.Coherent;
        if (hasOrigin) flags |= ActionValueFlags.PositionTracked;
        if (hasDirection) flags |= ActionValueFlags.RotationTracked;
        if (hasOrigin && hasDirection && coherent) flags |= ActionValueFlags.Valid | ActionValueFlags.Actuated;
        if (!hasOrigin) origin = Vector3.Zero;
        return new ActionValue(ActionValueKind.Ray3D, V(hasDirection ? direction.Normalized() : Vector3.Zero), V(origin), Vector4.Zero, Vector4.Zero, flags, ContactPhase.None, sample);
    }

    /// <summary>A touch contact value: present for every phase (including the final Ended or Canceled), actuated while down.</summary>
    public static ActionValue FromTouch(in TouchContact contact)
    {
        var flags = ActionValueFlags.None;
        if (contact.Phase != ContactPhase.None) flags |= ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Coherent | ActionValueFlags.PositionTracked;
        if (contact.IsDown) flags |= ActionValueFlags.Actuated;
        if (contact.Phase != ContactPhase.None && contact.VelocityValid) flags |= ActionValueFlags.LinearVelocityTracked;
        return new ActionValue(ActionValueKind.TouchContact, new Vector4(contact.Position.X, contact.Position.Y, 0f, 0f), new Vector4(contact.Delta.X, contact.Delta.Y, 0f, 0f),
            new Vector4(contact.Velocity.X, contact.Velocity.Y, 0f, 0f), new Vector4(contact.Pressure, 0f, 0f, 0f), flags, contact.Phase,
            new InputSampleInfo(contact.TimestampUsec, 0, contact.FingerId));
    }

    /// <summary>A pen sample value: present and actuated while in contact.</summary>
    public static ActionValue FromPen(in PenSample pen)
    {
        var flags = ActionValueFlags.None;
        if (pen.InContact) flags |= ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated | ActionValueFlags.Coherent | ActionValueFlags.PositionTracked;
        if (pen.Eraser) flags |= ActionValueFlags.Eraser;
        if (pen.Hovering) flags |= ActionValueFlags.Hovering;
        return new ActionValue(ActionValueKind.PenSample, new Vector4(pen.Position.X, pen.Position.Y, 0f, 0f), new Vector4(pen.Delta.X, pen.Delta.Y, 0f, 0f),
            new Vector4(pen.Tilt.X, pen.Tilt.Y, 0f, 0f), new Vector4(pen.Pressure, pen.BarrelRotation, 0f, 0f), flags, ContactPhase.None,
            new InputSampleInfo(pen.TimestampUsec, 0, 0));
    }

    /// <summary>An enum option value: actuated while a selector holds it; otherwise present as a kept or default option.</summary>
    public static ActionValue FromOption(int index, bool actuated, bool latched = false)
    {
        var flags = ActionValueFlags.Present | ActionValueFlags.Valid;
        if (actuated) flags |= ActionValueFlags.Actuated;
        if (latched) flags |= ActionValueFlags.Latched;
        return new ActionValue(ActionValueKind.Enum, new Vector4(index, 0f, 0f, 0f), Vector4.Zero, Vector4.Zero, Vector4.Zero, flags);
    }

    /// <summary>
    /// An integer value, clamped to ±<see cref="EnhancedInputAction.IntegerLimit"/> (2^24): integer actions are counters,
    /// steps and indices, and every whole number in that range is stored exactly. Larger magnitudes are not supported.
    /// </summary>
    public static ActionValue FromInt(int value)
        => new(ActionValueKind.Integer, new Vector4(Math.Clamp(value, -EnhancedInputAction.IntegerLimit, EnhancedInputAction.IntegerLimit), 0f, 0f, 0f));

    private static Vector4 V(Vector3 v) => new(v.X, v.Y, v.Z, 0f);

    /// <summary>Same kind, numbers, flags, phase and sample (numeric kinds: same kind and components).</summary>
    public bool Equals(ActionValue other) => ContentEquals(other) && Sample.Equals(other.Sample);
    /// <inheritdoc/>
    public override bool Equals(object obj) => obj is ActionValue other && Equals(other);
    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine((int)Kind, Raw, Lane1, Lane2, Lane3, (int)Flags, (int)Phase,
        HashCode.Combine(Sample, Payload == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Payload)));
    /// <summary>Same kind, numbers, flags, phase and sample.</summary>
    public static bool operator ==(ActionValue a, ActionValue b) => a.Equals(b);
    /// <summary>Anything differs.</summary>
    public static bool operator !=(ActionValue a, ActionValue b) => !a.Equals(b);

    /// <inheritdoc/>
    public override string ToString() => Kind switch
    {
        ActionValueKind.Digital => string.Create(CultureInfo.InvariantCulture, $"{AsBool()} ({Raw.X:0.###})"),
        ActionValueKind.Axis1D => string.Create(CultureInfo.InvariantCulture, $"{Raw.X:0.###}"),
        ActionValueKind.Axis2D => string.Create(CultureInfo.InvariantCulture, $"({Raw.X:0.###}, {Raw.Y:0.###})"),
        ActionValueKind.Axis3D => string.Create(CultureInfo.InvariantCulture, $"({Raw.X:0.###}, {Raw.Y:0.###}, {Raw.Z:0.###})"),
        ActionValueKind.Euler => string.Create(CultureInfo.InvariantCulture, $"euler ({Mathf.RadToDeg(Raw.X):0.#}°, {Mathf.RadToDeg(Raw.Y):0.#}°, {Mathf.RadToDeg(Raw.Z):0.#}°)"),
        ActionValueKind.Quaternion => string.Create(CultureInfo.InvariantCulture, $"quat ({AsQuaternion().X:0.###}, {AsQuaternion().Y:0.###}, {AsQuaternion().Z:0.###}, {AsQuaternion().W:0.###})"),
        ActionValueKind.Integer => string.Create(CultureInfo.InvariantCulture, $"{AsInt()}"),
        ActionValueKind.Enum => IsPresent ? string.Create(CultureInfo.InvariantCulture, $"option {AsOptionIndex()}{(Has(ActionValueFlags.Latched) ? " (latched)" : "")}") : "no option",
        ActionValueKind.Pose3D => IsPresent ? AsPose().ToString() : "no pose",
        ActionValueKind.Pose2D => IsPresent ? AsPose2D().ToString() : "no pose",
        ActionValueKind.Ray3D => IsPresent ? AsRay().ToString() : "no ray",
        ActionValueKind.TouchContact => IsPresent ? AsTouch().ToString() : "no contact",
        ActionValueKind.PenSample => IsPresent ? AsPen().ToString() : "no pen",
        ActionValueKind.Skeleton => AsSkeleton()?.ToString() ?? "no skeleton",
        ActionValueKind.Custom => IsPresent ? string.Create(CultureInfo.InvariantCulture, $"custom {(Payload as ICustomInputPayload)?.TypeId ?? Payload?.GetType().Name ?? "-"} ({Raw.X:0.###}, {Raw.Y:0.###}, {Raw.Z:0.###}, {Raw.W:0.###})") : "no reading",
        _ => string.Create(CultureInfo.InvariantCulture, $"({Raw.X:0.###}, {Raw.Y:0.###}, {Raw.Z:0.###}, {Raw.W:0.###})"),
    };
}
