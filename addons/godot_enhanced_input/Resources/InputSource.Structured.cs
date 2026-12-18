using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Per binding, per user memory of a structured reading: the device or finger it follows, whether that
/// finger was down at the previous reading, and the part keys it resolved. Sources hold no state; this does.
/// </summary>
internal sealed class StructuredReadMemory
{
    /// <summary>The device index or finger the reading follows (−1: none yet).</summary>
    internal int Locked = -1;

    /// <summary>The finger read last time (contacts), and whether it was down then.</summary>
    internal int LastFinger = -1;

    /// <summary>Whether <see cref="LastFinger"/> was down at the previous reading.</summary>
    internal bool WasDown;

    /// <summary>The final sample of the contact followed last (Ended or Canceled), and the frame it was given in.</summary>
    internal ActionValue Terminal;

    /// <summary>The frame <see cref="Terminal"/> was given in (it is given again for the rest of that frame).</summary>
    internal ulong TerminalFrame;

    /// <summary>The frame the followed contact began in (it reads as Began for the rest of that frame).</summary>
    internal ulong BeganFrame;

    /// <summary>
    /// Why the last pose or ray reading was not coherent ("parts on different devices", "parts from different
    /// samples"), or null. Shown by the profiler.
    /// </summary>
    public string Incoherence { get; internal set; }

    // ContactSelection.Latest: a newer finger is taking over the followed one, which first gets its final sample.
    internal bool HandOver;

    // The followed finger's last velocity while down, and when it was reported (its last movement): a lifted finger's
    // Ended sample keeps it if the finger moved within InputSource.ReleaseVelocityWindow of lifting.
    internal Vector2 LastVelocity;
    internal ulong LastVelocityStamp;

    internal InputSource KeysFor;
    internal SourceKey[] PartKeys;      // one channel per part (or a default key when the part has none or several)
    internal bool[] PartSingle;         // the part reads exactly one channel (so another device can be put in its key)

    /// <summary>Forgets what the reading follows.</summary>
    public void Reset()
    {
        Locked = -1;
        LastFinger = -1;
        WasDown = false;
        Terminal = default;
        TerminalFrame = 0;
        BeganFrame = 0;
        Incoherence = null;
        HandOver = false;
        LastVelocity = Vector2.Zero;
        LastVelocityStamp = 0;
    }
}

public partial class InputSource
{
    /// <summary>
    /// Which finger a <see cref="TouchChannel.Contact"/> source on any finger follows. The default keeps the
    /// first finger down until it is lifted, so a drag never changes hands half-way.
    /// </summary>
    [Export] public ContactSelection ContactSelection { get => _contactSelection; set => Edit(ref _contactSelection, value); }
    private ContactSelection _contactSelection = ContactSelection.LockedUntilRelease;

    /// <summary>
    /// For <see cref="TouchChannel.Contact"/> sources: a lifted finger's Ended sample keeps its last velocity (for flicks,
    /// throws and momentum) if the finger last moved at most this many seconds before it was lifted; one held still
    /// longer ends with zero velocity. A Canceled contact always ends with zero velocity and delta.
    /// </summary>
    [Export(PropertyHint.Range, "0,1,0.01,suffix:s")] public float ReleaseVelocityWindow { get => _releaseVelocityWindow; set => Edit(ref _releaseVelocityWindow, value); }
    private float _releaseVelocityWindow = 0.1f;

    /// <summary>
    /// For <see cref="CompositeMode.Pose"/>, <see cref="CompositeMode.Pose2D"/> and <see cref="CompositeMode.Ray"/>
    /// composites: allow parts to name different devices (an intentional rig: a tracker's position with
    /// another's rotation). Each part that names a device is then read from it (the others from the first part's
    /// device), and their sequences are not compared. Off by default: every part is read from one device, resolved
    /// once per reading, and parts naming different devices make the reading invalid.
    /// </summary>
    [Export] public bool AllowMixedDevices { get => _allowMixedDevices; set => Edit(ref _allowMixedDevices, value); }
    private bool _allowMixedDevices;

    /// <summary>True for the composites that build structured samples (poses, rays).</summary>
    public bool IsSampleComposite => Kind == SourceKind.Composite && CompositeMode is CompositeMode.Pose or CompositeMode.Pose2D or CompositeMode.Ray;

    /// <summary>True when the source is a pointer position a ray can be projected from (the mouse, or a finger's position).</summary>
    public bool IsPointerPosition => Kind == SourceKind.MousePosition || (Kind == SourceKind.Touch && TouchChannel == TouchChannel.Position);

    /// <summary>A 3D pose from parts read on one device: position, orientation, linear and angular velocity (later parts optional).</summary>
    [IgnoreMember]
    public static InputSource Pose(params InputSource[] parts) => Composite(CompositeMode.Pose, parts);

    /// <summary>A 3D pose of a backend device: "&lt;pose&gt;/position", "/orientation", "/linear_velocity", "/angular_velocity".</summary>
    [IgnoreMember]
    public static InputSource Pose(string deviceType, string poseName, int device = SourceKey.AnyDevice)
        => Pose(ForDeviceControl(deviceType, poseName + "/position", device), ForDeviceControl(deviceType, poseName + "/orientation", device),
            ForDeviceControl(deviceType, poseName + "/linear_velocity", device), ForDeviceControl(deviceType, poseName + "/angular_velocity", device));

    /// <summary>A 2D pose from parts read on one device: position (X, Y) and heading (radians, in X), then optional velocity and angular velocity.</summary>
    [IgnoreMember]
    public static InputSource Pose2D(params InputSource[] parts) => Composite(CompositeMode.Pose2D, parts);

    /// <summary>A ray from an origin and a direction (or an orientation, pointing along its −Z); or one pointer position projected through the view camera.</summary>
    [IgnoreMember]
    public static InputSource Ray(params InputSource[] parts) => Composite(CompositeMode.Ray, parts);

    /// <summary>A ray along a backend pose: its position and orientation.</summary>
    [IgnoreMember]
    public static InputSource Ray(string deviceType, string poseName, int device = SourceKey.AnyDevice)
        => Ray(ForDeviceControl(deviceType, poseName + "/position", device), ForDeviceControl(deviceType, poseName + "/orientation", device));

    /// <summary>
    /// Reads this source as one coherent sample of a structured kind (see <see cref="ValueFields.IsSampled"/>):
    /// a pose or ray from parts read on one device, a touch contact following one finger, a pen sample. The
    /// result carries its fields, flags (presence, validity, actuation, tracking, coherence), contact phase and
    /// sample information; <paramref name="memory"/> keeps the device or finger followed between readings.
    /// </summary>
    internal ActionValue ReadSample(ISourceReader reader, ActionValueKind kind, StructuredReadMemory memory)
    {
        memory ??= new StructuredReadMemory();
        switch (kind)
        {
            case ActionValueKind.TouchContact:
                return Kind == SourceKind.Touch ? ReadContact(reader, memory) : SampleOf(kind, Read(reader), reader, memory);
            case ActionValueKind.PenSample:
                return Kind == SourceKind.Pen ? ReadPen(reader, memory) : SampleOf(kind, Read(reader), reader, memory);
            case ActionValueKind.Pose3D or ActionValueKind.Pose2D:
                return IsSampleComposite && CompositeMode != CompositeMode.Ray ? ReadPose(reader, kind, memory) : SampleOf(kind, Read(reader), reader, memory);
            case ActionValueKind.Skeleton or ActionValueKind.Custom:
                return Kind == SourceKind.DeviceControl ? ReadPayload(reader, kind, memory) : SampleOf(kind, Read(reader), reader, memory);
            case ActionValueKind.Ray3D:
                if (IsSampleComposite) return ReadRay(reader, memory);
                if (IsPointerPosition) return ReadPointerRay(reader);
                return SampleOf(kind, Read(reader), reader, memory);
            default:
                return new ActionValue(kind, Read(reader));
        }
    }

    // ------------------------------------------------------------------
    //  One source alone: fill what it can
    // ------------------------------------------------------------------

    private bool IsOrientationSource
        => (Kind == SourceKind.Motion && MotionSensor == MotionSensor.Orientation)
           || (Kind == SourceKind.DeviceControl && ControlName != null && ControlName.EndsWith("orientation", System.StringComparison.Ordinal));

    private ActionValue SampleOf(ActionValueKind kind, Vector4 value, ISourceReader reader, StructuredReadMemory memory)
    {
        EnsurePartKeys(memory);
        var key = memory.PartKeys.Length > 0 ? memory.PartKeys[0] : default;
        bool tracked = memory.PartKeys.Length > 0 && memory.PartSingle[0] && reader.IsTracked(key);
        bool present = tracked || value != Vector4.Zero;
        var sample = new InputSampleInfo(memory.PartKeys.Length > 0 && memory.PartSingle[0] ? reader.StampOf(key) : 0, 0, Device);
        switch (kind)
        {
            case ActionValueKind.Pose3D:
                return IsOrientationSource
                    ? ActionValue.FromPose(new InputPose { Rotation = ActionValue.ToQuaternion(value), Tracking = present ? TrackingFlags.Rotation : TrackingFlags.None }, sample)
                    : ActionValue.FromPose(new InputPose { Position = new Vector3(value.X, value.Y, value.Z), Tracking = present ? TrackingFlags.Position : TrackingFlags.None }, sample);
            case ActionValueKind.Pose2D:
                return ActionValue.FromPose2D(new InputPose2D { Position = new Vector2(value.X, value.Y), Tracking = present ? TrackingFlags.Position : TrackingFlags.None }, sample);
            case ActionValueKind.Ray3D:
            {
                if (!present) return ActionValue.Zero(kind);
                // A direction alone: the ray's origin is unknown, so it is partial (bind ray(origin, direction) for a whole one).
                var direction = IsOrientationSource ? ActionValue.ToQuaternion(value) * Vector3.Forward : new Vector3(value.X, value.Y, value.Z);
                return ActionValue.FromRay(Vector3.Zero, direction, sample, hasOrigin: false);
            }
            case ActionValueKind.TouchContact:
                return present
                    ? ActionValue.FromTouch(new TouchContact { Position = new Vector2(value.X, value.Y), Phase = ContactPhase.Stationary, FingerId = 0, TimestampUsec = sample.TimestampUsec })
                    : ActionValue.Zero(kind);
            case ActionValueKind.PenSample:
                return present ? ActionValue.FromPen(new PenSample { Position = new Vector2(value.X, value.Y), Pressure = 1f, InContact = true }) : ActionValue.Zero(kind);
            case ActionValueKind.Custom:
                // Numbers without a record: present (and actuated) while non-zero or tracked.
                return present
                    ? ActionValue.FromCustom(null, ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated | ActionValueFlags.Coherent, value, sample: sample)
                    : ActionValue.Zero(kind);
            case ActionValueKind.Skeleton:
                return ActionValue.Zero(kind);   // only a committed skeleton is a skeleton
            default:
                return new ActionValue(kind, value);
        }
    }

    // ------------------------------------------------------------------
    //  Poses and rays: every part from one device
    // ------------------------------------------------------------------

    private void EnsurePartKeys(StructuredReadMemory memory)
    {
        if (ReferenceEquals(memory.KeysFor, this) && memory.PartKeys != null) return;
        var parts = Kind == SourceKind.Composite ? (IList<InputSource>)Parts : new[] { this };
        var keys = new SourceKey[parts.Count];
        var single = new bool[parts.Count];
        var scratch = new List<SourceKey>();
        for (int i = 0; i < parts.Count; i++)
        {
            scratch.Clear();
            parts[i]?.CollectKeys(scratch);
            single[i] = scratch.Count == 1;
            keys[i] = scratch.Count > 0 ? scratch[0] : default;
        }
        memory.KeysFor = this;
        memory.PartKeys = keys;
        memory.PartSingle = single;
    }

    /// <summary>
    /// The device every part is read from: the one already followed while its first part (a pose's position) is
    /// present, else the first device whose first part is present. When no device has the first part, a partial
    /// tracker (a rotation-only controller, a headset's orientation) is followed while any of its parts is present,
    /// else the first device with a later part. All parts are then read from that one device, never combined across
    /// devices. −2 when the parts name their devices themselves.
    /// </summary>
    private int ResolveDevice(ISourceReader reader, StructuredReadMemory memory, out bool mixed)
    {
        int device = PeekDevice(reader, memory, out mixed, out bool follow);
        if (follow) memory.Locked = device >= 0 ? device : -1;
        return device;
    }

    // ResolveDevice without changing what the reading follows (follow: whether it would): consumption asks it what a
    // binding's reading takes (ReadingDevice).
    private int PeekDevice(ISourceReader reader, StructuredReadMemory memory, out bool mixed, out bool follow)
    {
        follow = false;
        mixed = false;
        int explicitDevice = int.MinValue;
        int primary = -1;
        for (int i = 0; i < memory.PartKeys.Length; i++)
        {
            if (!memory.PartSingle[i] || !memory.PartKeys[i].IsPerDevice) continue;
            if (primary < 0) primary = i;
            int d = memory.PartKeys[i].Device;
            if (d == SourceKey.AnyDevice) continue;
            if (explicitDevice == int.MinValue) explicitDevice = d;
            else if (explicitDevice != d) mixed = true;
        }
        if (primary < 0) return -2;   // nothing per device: read the parts as they are
        if (explicitDevice != int.MinValue) return explicitDevice;

        // A device with the first part (a pose's position) is kept, else the first one that has it.
        if (memory.Locked >= 0 && reader.IsPresent(memory.PartKeys[primary] with { Device = memory.Locked })) return memory.Locked;
        follow = true;
        int found = FirstDeviceWith(reader, memory.PartKeys[primary]);
        if (found >= 0) return found;
        // No device has it: a partial tracker (rotation only, say) is followed while any of its parts is present.
        if (memory.Locked >= 0)
            for (int p = primary + 1; p < memory.PartKeys.Length; p++)
                if (IsDevicePart(memory, p) && reader.IsPresent(memory.PartKeys[p] with { Device = memory.Locked }))
                {
                    follow = false;
                    return memory.Locked;
                }
        for (int p = primary + 1; p < memory.PartKeys.Length; p++)
        {
            if (!IsDevicePart(memory, p)) continue;
            found = FirstDeviceWith(reader, memory.PartKeys[p]);
            if (found >= 0) return found;
        }
        return SourceKey.AnyDevice;
    }

    // The first device the part's own control is present on (backend controls of other types share the kind), or −1.
    private static int FirstDeviceWith(ISourceReader reader, in SourceKey key)
    {
        var devices = reader.DevicesWith(key.Kind);
        for (int i = 0; i < devices.Count; i++)
            if (reader.IsPresent(key with { Device = devices[i] })) return devices[i];
        return -1;
    }

    // A part read from the resolved device: one channel, per device, naming no device itself.
    private static bool IsDevicePart(StructuredReadMemory memory, int index)
        => memory.PartSingle[index] && memory.PartKeys[index].IsPerDevice && memory.PartKeys[index].Device == SourceKey.AnyDevice;

    private struct PartReading
    {
        public Vector4 Value;
        public bool Present;
        public uint Sequence;
        public ulong Stamp;
    }

    private PartReading ReadPart(ISourceReader reader, StructuredReadMemory memory, int index, int device)
    {
        var reading = new PartReading();
        if (index >= Parts.Count || Parts[index] == null) return reading;
        // The resolved device goes into the parts that do not name one; a part that names its own device (an
        // AllowMixedDevices rig) is read from that device.
        if (memory.PartSingle[index] && device >= 0 && memory.PartKeys[index].IsPerDevice && memory.PartKeys[index].Device == SourceKey.AnyDevice)
        {
            var key = memory.PartKeys[index] with { Device = device };
            reading.Value = reader.Read(key);
            reading.Present = reader.IsTracked(key) || reading.Value != Vector4.Zero;
            reading.Sequence = reader.SequenceOf(key);
            reading.Stamp = reader.StampOf(key);
            return reading;
        }
        reading.Value = Parts[index].Read(reader);
        if (memory.PartSingle[index])
        {
            var key = memory.PartKeys[index];
            reading.Present = reader.IsTracked(key) || reading.Value != Vector4.Zero;
            reading.Sequence = key.Device >= 0 || !key.IsPerDevice ? reader.SequenceOf(key) : 0;
            reading.Stamp = reader.StampOf(key);
        }
        else reading.Present = reading.Value != Vector4.Zero;
        return reading;
    }

    // Whether a reading is coherent, remembering why not for the profiler.
    private bool Coherence(StructuredReadMemory memory, bool mixed, bool sameSample)
    {
        memory.Incoherence = mixed && !AllowMixedDevices ? "parts on different devices (AllowMixedDevices is off)"
            : !sameSample ? "parts from different samples"
            : null;
        return memory.Incoherence == null;
    }

    // Every part read with a sequence carries the same one (parts written on their own carry none).
    private static bool SameSequence(uint a, uint b, ref uint common)
    {
        if (a == 0) return true;
        if (common == 0) { common = a; return true; }
        return a == common && (b == 0 || b == common);
    }

    private ActionValue ReadPose(ISourceReader reader, ActionValueKind kind, StructuredReadMemory memory)
    {
        EnsurePartKeys(memory);
        int device = ResolveDevice(reader, memory, out bool mixed);
        if (device == SourceKey.AnyDevice) return ActionValue.Zero(kind);   // no device has this pose

        var position = ReadPart(reader, memory, 0, device);
        var rotation = ReadPart(reader, memory, 1, device);
        var linear = ReadPart(reader, memory, 2, device);
        var angular = ReadPart(reader, memory, 3, device);

        uint sequence = 0;
        // Parts on different devices are refused unless allowed; then each device commits its own samples, so their
        // sequences are not compared.
        bool sameSample = mixed || (SameSequence(position.Sequence, 0, ref sequence) & SameSequence(rotation.Sequence, 0, ref sequence)
                                    & SameSequence(linear.Sequence, 0, ref sequence) & SameSequence(angular.Sequence, 0, ref sequence));
        bool coherent = Coherence(memory, mixed, sameSample);
        var info = new InputSampleInfo(System.Math.Max(System.Math.Max(position.Stamp, rotation.Stamp), System.Math.Max(linear.Stamp, angular.Stamp)), sequence, device < 0 ? 0 : device);

        var tracking = TrackingFlags.None;
        if (position.Present) tracking |= TrackingFlags.Position;
        if (rotation.Present) tracking |= TrackingFlags.Rotation;
        if (linear.Present) tracking |= TrackingFlags.LinearVelocity;
        if (angular.Present) tracking |= TrackingFlags.AngularVelocity;

        if (kind == ActionValueKind.Pose2D && CompositeMode == CompositeMode.Pose2D)
        {
            return ActionValue.FromPose2D(new InputPose2D
            {
                Position = new Vector2(position.Value.X, position.Value.Y),
                Heading = rotation.Value.X,
                Velocity = new Vector2(linear.Value.X, linear.Value.Y),
                AngularVelocity = angular.Value.X,
                Tracking = tracking,
            }, info, coherent);
        }

        var pose = new InputPose
        {
            Position = new Vector3(position.Value.X, position.Value.Y, position.Value.Z),
            Rotation = CompositeMode == CompositeMode.Pose2D ? new Quaternion(Vector3.Back, rotation.Value.X) : ActionValue.ToQuaternion(rotation.Value),
            LinearVelocity = new Vector3(linear.Value.X, linear.Value.Y, linear.Value.Z),
            AngularVelocity = CompositeMode == CompositeMode.Pose2D ? new Vector3(0f, 0f, angular.Value.X) : new Vector3(angular.Value.X, angular.Value.Y, angular.Value.Z),
            Tracking = tracking,
        };
        if (kind == ActionValueKind.Pose3D) return ActionValue.FromPose(pose, info, coherent);
        // A 3D pose read for a 2D action: X and Y, and the turn around Z as the heading.
        var flat = ActionValue.FromPose(pose, info, coherent).AsPose2D();
        return ActionValue.FromPose2D(flat, info, coherent);
    }

    private ActionValue ReadRay(ISourceReader reader, StructuredReadMemory memory)
    {
        // One pointer position: projected through the view camera by the player (recorded, replayed as is).
        if (Parts.Count == 1 && Parts[0] != null && Parts[0].IsPointerPosition) return Parts[0].ReadPointerRay(reader);

        EnsurePartKeys(memory);
        int device = ResolveDevice(reader, memory, out bool mixed);
        if (device == SourceKey.AnyDevice) return ActionValue.Zero(ActionValueKind.Ray3D);
        var origin = ReadPart(reader, memory, 0, device);
        var aim = ReadPart(reader, memory, 1, device);
        if (!origin.Present && !aim.Present) return ActionValue.Zero(ActionValueKind.Ray3D);

        uint sequence = 0;
        bool sameSample = mixed || (SameSequence(origin.Sequence, 0, ref sequence) & SameSequence(aim.Sequence, 0, ref sequence));
        bool coherent = Coherence(memory, mixed, sameSample);
        bool orientation = Parts.Count > 1 && Parts[1] != null && Parts[1].IsOrientationSource;
        var direction = !aim.Present ? Vector3.Zero
            : orientation ? ActionValue.ToQuaternion(aim.Value) * Vector3.Forward
            : new Vector3(aim.Value.X, aim.Value.Y, aim.Value.Z);
        var info = new InputSampleInfo(System.Math.Max(origin.Stamp, aim.Stamp), sequence, device < 0 ? 0 : device);
        return ActionValue.FromRay(new Vector3(origin.Value.X, origin.Value.Y, origin.Value.Z), direction, info, coherent, hasOrigin: origin.Present);
    }

    /// <summary>The pointer's ray through the view camera, as the user wrote it this tick (mouse: code 0, touch: code 1).</summary>
    private ActionValue ReadPointerRay(ISourceReader reader)
    {
        long code = Kind == SourceKind.Touch ? 1 : 0;
        var originKey = SourceKey.ForPointerRay(false, code);
        var directionKey = SourceKey.ForPointerRay(true, code);
        if (!reader.IsPresent(directionKey)) return ActionValue.Zero(ActionValueKind.Ray3D);
        var origin = reader.Read(originKey);
        var direction = reader.Read(directionKey);
        uint sequence = reader.SequenceOf(directionKey);
        bool coherent = sequence == reader.SequenceOf(originKey);
        var info = new InputSampleInfo(reader.StampOf(directionKey), sequence, (int)code);
        return ActionValue.FromRay(new Vector3(origin.X, origin.Y, origin.Z), new Vector3(direction.X, direction.Y, direction.Z), info, coherent,
            hasOrigin: reader.IsPresent(originKey));
    }

    // ------------------------------------------------------------------
    //  Skeletons and custom values: a committed record on a backend control
    // ------------------------------------------------------------------

    private ActionValue ReadPayload(ISourceReader reader, ActionValueKind kind, StructuredReadMemory memory)
    {
        EnsurePartKeys(memory);
        int device = ResolveDevice(reader, memory, out _);
        if (device == SourceKey.AnyDevice) return ActionValue.Zero(kind);   // no device has it
        var key = device >= 0 ? memory.PartKeys[0] with { Device = device } : memory.PartKeys[0];
        var payload = reader.PayloadOf(key);
        var info = new InputSampleInfo(reader.StampOf(key), reader.SequenceOf(key), device < 0 ? 0 : device);
        if (kind == ActionValueKind.Skeleton)
            return payload is InputSkeleton skeleton ? ActionValue.FromSkeleton(skeleton, info) : ActionValue.Zero(kind);
        return payload is CustomCommit commit ? commit.Value.WithSample(info) : ActionValue.Zero(kind);
    }

    // ------------------------------------------------------------------
    //  Touch contacts: one finger, followed until its final sample
    // ------------------------------------------------------------------

    private bool Down(ISourceReader reader, int finger) => reader.Read(SourceKey.ForTouch(TouchChannel.Pressed, finger)) != Vector4.Zero;

    // follow false: only which finger, without marking a hand-over (consumption asks it: ReadingDevice).
    private int ChooseFinger(ISourceReader reader, StructuredReadMemory memory, bool follow = true)
    {
        if (TouchIndex >= 0) return TouchIndex;
        // The finger followed so far stays until its final sample was given (Ended or Canceled).
        if (memory.LastFinger >= 0 && memory.WasDown)
        {
            bool stillDown = Down(reader, memory.LastFinger);
            if (!stillDown || ContactSelection != ContactSelection.Latest) return memory.LastFinger;
            // Latest: a newer finger takes over, but the followed contact first gets its final sample (Canceled:
            // it was not lifted); the newer one begins in the next frame.
            if (follow && PickFinger(reader) != memory.LastFinger) memory.HandOver = true;
            return memory.LastFinger;
        }
        return PickFinger(reader);
    }

    // The finger down first (or, with Latest, last).
    private int PickFinger(ISourceReader reader)
    {
        int best = -1;
        ulong bestOrder = 0;
        var fingers = reader.DevicesWith(RawKind.TouchPressed);
        for (int i = 0; i < fingers.Count; i++)
        {
            int finger = fingers[i];
            if (!Down(reader, finger)) continue;
            ulong order = reader.PressOrder(SourceKey.ForTouch(TouchChannel.Pressed, finger));
            bool better = best < 0
                || (ContactSelection == ContactSelection.Latest ? order > bestOrder : order < bestOrder);
            if (better) { best = finger; bestOrder = order; }
        }
        return best;
    }

    private ActionValue ReadContact(ISourceReader reader, StructuredReadMemory memory)
    {
        // A contact's final sample stays the reading for the rest of its frame: frame-based code sees it end,
        // and another finger only takes over in the next frame.
        ulong frame = reader.Frame;
        if (frame != 0 && memory.TerminalFrame == frame && memory.Terminal.IsPresent) return memory.Terminal;
        int finger = ChooseFinger(reader, memory);
        if (finger < 0)
        {
            memory.Reset();
            return ActionValue.Zero(ActionValueKind.TouchContact);
        }
        var pressedKey = SourceKey.ForTouch(TouchChannel.Pressed, finger);
        bool down = reader.Read(pressedKey) != Vector4.Zero;
        bool wasDown = memory.WasDown && memory.LastFinger == finger;
        var delta = reader.Read(SourceKey.ForTouch(TouchChannel.Drag, finger));
        bool handOver = memory.HandOver;
        memory.HandOver = false;
        ContactPhase phase;
        // A contact that began this frame reads as Began until the frame ends, so frame-based code sees it start.
        if (handOver)
        {
            phase = ContactPhase.Canceled;   // taken over by a newer finger (Latest): it ends here
            down = false;
        }
        else if (down)
        {
            phase = !wasDown || (frame != 0 && memory.BeganFrame == frame) ? ContactPhase.Began
                : delta != Vector4.Zero ? ContactPhase.Moved : ContactPhase.Stationary;
            if (!wasDown) memory.BeganFrame = frame;
        }
        else if (wasDown) phase = reader.WasCanceled(pressedKey, out _) ? ContactPhase.Canceled : ContactPhase.Ended;
        else phase = ContactPhase.None;

        memory.LastFinger = finger;
        memory.WasDown = down;
        memory.Locked = down ? finger : -1;
        if (phase == ContactPhase.None) return ActionValue.Zero(ActionValueKind.TouchContact);

        var positionKey = SourceKey.ForTouch(TouchChannel.Position, finger);
        var position = reader.Read(positionKey);
        var velocityKey = SourceKey.ForTouch(TouchChannel.Velocity, finger);
        var raw = reader.Read(velocityKey);
        var velocity = new Vector2(raw.X, raw.Y);
        float pressure = reader.Read(SourceKey.ForTouch(TouchChannel.Pressure, finger)).X;
        ulong stamp = System.Math.Max(reader.StampOf(pressedKey), reader.StampOf(positionKey));
        bool velocityValid = true;
        if (phase is ContactPhase.Began or ContactPhase.Moved or ContactPhase.Stationary)
        {
            memory.LastVelocity = velocity;
            memory.LastVelocityStamp = reader.StampOf(velocityKey);
        }
        else if (phase == ContactPhase.Ended)
        {
            // The system clears a lifted finger's velocity: the release keeps the last one, unless the finger was held
            // still for longer than the window before it was lifted.
            ulong released = reader.StampOf(pressedKey);
            ulong moved = memory.LastVelocityStamp;
            bool recent = moved != 0 && released >= moved && (released - moved) <= (ulong)(System.Math.Max(0f, ReleaseVelocityWindow) * 1_000_000.0);
            velocity = recent ? memory.LastVelocity : Vector2.Zero;
        }
        else
        {
            // Canceled: not lifted, so there is no release movement to report.
            velocity = Vector2.Zero;
            delta = Vector4.Zero;
            pressure = 0f;
            velocityValid = false;
        }
        var sample = ActionValue.FromTouch(new TouchContact
        {
            FingerId = finger,
            Position = new Vector2(position.X, position.Y),
            Delta = new Vector2(delta.X, delta.Y),
            Velocity = velocity,
            VelocityValid = velocityValid,
            Pressure = pressure,
            Phase = phase,
            TimestampUsec = stamp,
        });
        if (phase is ContactPhase.Ended or ContactPhase.Canceled)
        {
            memory.Terminal = sample;
            memory.TerminalFrame = frame;
        }
        return sample;
    }

    // ------------------------------------------------------------------
    //  Pens
    // ------------------------------------------------------------------

    private static ActionValue ReadPen(ISourceReader reader, StructuredReadMemory memory)
    {
        var pressureKey = SourceKey.ForPen(PenChannel.Pressure);
        float pressure = reader.Read(pressureKey).X;
        var tilt = reader.Read(SourceKey.ForPen(PenChannel.Tilt));
        bool eraser = reader.Read(SourceKey.ForPen(PenChannel.Eraser)) != Vector4.Zero;
        var position = reader.Read(SourceKey.MousePosition);
        var delta = reader.Read(SourceKey.MouseMotion);
        bool contact = pressure > 0f;
        memory.WasDown = contact;
        ulong stamp = System.Math.Max(reader.StampOf(pressureKey), reader.StampOf(SourceKey.MousePosition));
        return ActionValue.FromPen(new PenSample
        {
            Position = new Vector2(position.X, position.Y),
            Delta = new Vector2(delta.X, delta.Y),
            Pressure = pressure,
            Tilt = new Vector2(tilt.X, tilt.Y),
            Eraser = eraser,
            InContact = contact,
            TimestampUsec = stamp,
        });
    }
}
