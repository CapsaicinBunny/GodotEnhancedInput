using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Makes XR trackers devices of type "xr": controllers, hands, the headset, the face and eyes (VR, AR
/// and mixed reality alike — whatever the active XR interface reports).
/// <list type="bullet">
/// <item><b>Controllers and the head</b>: every button, trigger and thumbstick as a control with the
/// name XR uses ("trigger", "grip", "primary", "ax_button"…); every pose as "&lt;pose&gt;/position",
/// "&lt;pose&gt;/orientation" (quaternion), "&lt;pose&gt;/rotation" (Euler angles),
/// "&lt;pose&gt;/linear_velocity" and "&lt;pose&gt;/angular_velocity". Eye gaze from the XR runtime is a
/// tracker with a pose too (see <see cref="Poses"/>).</item>
/// <item><b>Hands</b> (hand tracking): "hand/&lt;joint&gt;/position" and "…/orientation" for the wrist, palm and
/// fingertips, "hand/pinch" (thumb to index, 0…1), "hand/grab" (fingers curled, 0…1) and "hand/tracked".</item>
/// <item><b>Skeletons</b>: "hand" — every one of a hand's 26 joints with radius and velocities, as one
/// <see cref="InputSkeleton"/> (<c>@xr:hand</c>, for <see cref="ActionValueKind.Skeleton"/> actions) — and "body" for body
/// trackers (<c>@xr:body</c>). A new snapshot is committed only when the joints changed.</item>
/// <item><b>Face</b>: "eyes/gaze" (where both eyes look, −1…1, right and down positive),
/// "eyes/closed_left", "eyes/closed_right", "eyes/wide", "jaw_open".</item>
/// </list>
/// Bind with <c>InputSource.ForDeviceControl("xr", "trigger")</c> or the path <c>@xr:hand/pinch</c>. Device
/// indices are stable per tracker name (<see cref="IndexOf"/>). Vibration goes to the controller it is
/// played on (per hand) at the effect's frequency. Add it with
/// <c>EnhancedInput.Instance.AddBackend(new XRInputBackend())</c>.
/// </summary>
public sealed class XRInputBackend : InputBackend
{
    /// <summary>Device type of XR trackers ("xr"), as in the source path <c>@xr:trigger</c>.</summary>
    public const string DeviceType = "xr";

    private readonly Dictionary<string, int> _indices = new();
    private readonly Dictionary<string, XRTracker> _trackers = new();
    private readonly List<(XRPositionalTracker Tracker, System.Delegate[] Handlers)> _subscriptions = new();

    /// <summary>Which tracker kinds become devices.</summary>
    public XRServer.TrackerType TrackerTypes { get; set; } =
        XRServer.TrackerType.Controller | XRServer.TrackerType.Camera | XRServer.TrackerType.Hand | XRServer.TrackerType.Face;

    /// <summary>
    /// Commit whole skeletons: a hand's 26 joints as <c>@xr:hand</c> and a body as <c>@xr:body</c> (add
    /// <see cref="XRServer.TrackerType.Body"/> to <see cref="TrackerTypes"/> for bodies). Off by default: a new
    /// snapshot is built every frame the joints move (about 1.8 KB a hand, 5 KB a body) and recorded whole, so turn it
    /// on when a <see cref="ActionValueKind.Skeleton"/> action reads them. Pinch, grab and the joint controls do not
    /// need it.
    /// </summary>
    public bool Skeletons { get; set; }

    /// <summary>Poses read every tick (controllers report "default", "aim", "grip", "palm"; eye gaze is often "eye_gaze_pose").</summary>
    public string[] Poses { get; set; } = { "default", "aim", "grip", "palm", "eye_gaze_pose" };

    /// <summary>Name of the XR action used for vibration.</summary>
    public string HapticAction { get; set; } = "haptic";

    /// <summary>Thumb-to-index distance (metres) that counts as a full pinch, and one that counts as none.</summary>
    public Vector2 PinchRange { get; set; } = new(0.015f, 0.05f);

    /// <summary>Average fingertip-to-palm distance (metres) that counts as a full grab, and one that counts as none.</summary>
    public Vector2 GrabRange { get; set; } = new(0.04f, 0.09f);

    /// <inheritdoc/>
    public override string Name => "XR";

    /// <summary>The device index a tracker name maps to (assigned on first sight, then stable).</summary>
    public int IndexOf(string trackerName)
    {
        if (!_indices.TryGetValue(trackerName, out var index))
            _indices[trackerName] = index = _indices.Count;
        return index;
    }

    /// <inheritdoc/>
    public override void Attached()
    {
        XRServer.TrackerAdded += OnTrackerAdded;
        XRServer.TrackerRemoved += OnTrackerRemoved;
        foreach (var pair in XRServer.GetTrackers((int)TrackerTypes))
            if (pair.Value.AsGodotObject() is XRTracker tracker) Add(tracker);
    }

    /// <inheritdoc/>
    public override void Detached()
    {
        XRServer.TrackerAdded -= OnTrackerAdded;
        XRServer.TrackerRemoved -= OnTrackerRemoved;
        foreach (var (tracker, handlers) in _subscriptions) DisconnectSignals(tracker, handlers);
        _subscriptions.Clear();
        _trackers.Clear();
        _skeletons.Clear();
        _posesSet.Clear();
    }

    private void OnTrackerAdded(StringName name, long type)
    {
        if (((int)type & (int)TrackerTypes) == 0) return;
        if (XRServer.GetTracker(name) is XRTracker tracker) Add(tracker);
    }

    private void OnTrackerRemoved(StringName name, long type)
    {
        string key = name;
        if (!_trackers.Remove(key, out var removed)) return;
        int index = IndexOf(key);
        _skeletons.Remove(index);   // a tracker that comes back commits its skeleton again
        ForgetPoses(index);
        for (int i = _subscriptions.Count - 1; i >= 0; i--)
        {
            var (tracker, handlers) = _subscriptions[i];
            if (tracker != removed && GodotObject.IsInstanceValid(tracker)) continue;
            DisconnectSignals(tracker, handlers);
            _subscriptions.RemoveAt(i);
        }
        RemoveDevice(DeviceType, index);
    }

    private static void DisconnectSignals(XRPositionalTracker tracker, System.Delegate[] handlers)
    {
        if (!GodotObject.IsInstanceValid(tracker)) return;
        tracker.ButtonPressed -= (XRPositionalTracker.ButtonPressedEventHandler)handlers[0];
        tracker.ButtonReleased -= (XRPositionalTracker.ButtonReleasedEventHandler)handlers[1];
        tracker.InputFloatChanged -= (XRPositionalTracker.InputFloatChangedEventHandler)handlers[2];
        tracker.InputVector2Changed -= (XRPositionalTracker.InputVector2ChangedEventHandler)handlers[3];
        tracker.ProfileChanged -= (XRPositionalTracker.ProfileChangedEventHandler)handlers[4];
    }

    private void Add(XRTracker tracker)
    {
        string trackerName = tracker.Name;
        if (_trackers.ContainsKey(trackerName)) return;
        _trackers[trackerName] = tracker;
        int index = IndexOf(trackerName);
        var host = System;
        var device = AddDevice(DeviceType, index, trackerName, trackerName);

        // DeviceConnectionChanged handlers can remove this backend or tracker before registration returns.
        if (!ReferenceEquals(host, System) || !_trackers.TryGetValue(trackerName, out var registered)
            || !ReferenceEquals(tracker, registered) || !GodotObject.IsInstanceValid(tracker)) return;
        if (tracker is not XRPositionalTracker positional || tracker is XRHandTracker) return;
        // Which controller it is, from the interaction profile (it can change: a runtime switching controllers).
        if (device != null) device.Family = ControllerDetection.FromXRProfile(positional.Profile);
        XRPositionalTracker.ProfileChangedEventHandler profileChanged = _ =>
        {
            if (device != null && GodotObject.IsInstanceValid(positional)) device.Family = ControllerDetection.FromXRProfile(positional.Profile);
        };
        XRPositionalTracker.ButtonPressedEventHandler pressed = n => SetControl(DeviceType, index, n, 1f);
        XRPositionalTracker.ButtonReleasedEventHandler released = n => SetControl(DeviceType, index, n, 0f);
        XRPositionalTracker.InputFloatChangedEventHandler floatChanged = (n, v) => SetControl(DeviceType, index, n, (float)v);
        XRPositionalTracker.InputVector2ChangedEventHandler vectorChanged = (n, v) => SetControl(DeviceType, index, n, new Vector3(v.X, v.Y, 0f));
        positional.ButtonPressed += pressed;
        positional.ButtonReleased += released;
        positional.InputFloatChanged += floatChanged;
        positional.InputVector2Changed += vectorChanged;
        positional.ProfileChanged += profileChanged;
        _subscriptions.Add((positional, new System.Delegate[] { pressed, released, floatChanged, vectorChanged, profileChanged }));
    }

    private static readonly (XRHandTracker.HandJoint Joint, string Name)[] Joints =
    {
        (XRHandTracker.HandJoint.Wrist, "wrist"), (XRHandTracker.HandJoint.Palm, "palm"),
        (XRHandTracker.HandJoint.ThumbTip, "thumb_tip"), (XRHandTracker.HandJoint.IndexFingerTip, "index_tip"),
        (XRHandTracker.HandJoint.MiddleFingerTip, "middle_tip"), (XRHandTracker.HandJoint.RingFingerTip, "ring_tip"),
        (XRHandTracker.HandJoint.PinkyFingerTip, "pinky_tip"),
    };

    /// <inheritdoc/>
    public override void Poll(double delta)
    {
        foreach (var pair in _trackers)
        {
            var tracker = pair.Value;
            if (!GodotObject.IsInstanceValid(tracker)) continue;
            int index = IndexOf(pair.Key);
            switch (tracker)
            {
                case XRHandTracker hand: PollHand(hand, index); break;
                case XRFaceTracker face: PollFace(face, index); break;
                case XRBodyTracker body: PollBody(body, index); break;
                case XRPositionalTracker positional: PollPoses(positional, index); break;
            }
        }
    }

    // The poses committed and not cleared since, per device index: an untracked pose is cleared once, not every tick.
    private readonly HashSet<(int Index, string Pose)> _posesSet = new();

    private void ForgetPoses(int index) => _posesSet.RemoveWhere(p => p.Index == index);

    private void PollPoses(XRPositionalTracker tracker, int index)
    {
        foreach (var poseName in Poses)
        {
            var pose = tracker.HasPose(poseName) ? tracker.GetPose(poseName) : null;
            if (pose == null || !pose.HasTrackingData)
            {
                // Not tracked: the pose has no value (not "at the origin").
                if (_posesSet.Remove((index, poseName))) ClearPose(DeviceType, index, poseName);
                continue;
            }
            _posesSet.Add((index, poseName));
            // One committed sample: position, rotation and velocities always belong to the same measurement.
            var transform = pose.Transform;
            SetPose(DeviceType, index, poseName, new InputPose
            {
                Position = transform.Origin,
                Rotation = transform.Basis.GetRotationQuaternion(),
                LinearVelocity = pose.LinearVelocity,
                AngularVelocity = pose.AngularVelocity,
                Tracking = TrackingFlags.Position | TrackingFlags.Rotation | TrackingFlags.LinearVelocity | TrackingFlags.AngularVelocity,
            });
        }
    }

    // Reused per tracker: a new snapshot is only built when the joints changed.
    private readonly Dictionary<int, (InputSkeleton.Builder Builder, InputSkeleton Last)> _skeletons = new();

    private (InputSkeleton.Builder Builder, InputSkeleton Last) SkeletonOf(int index, SkeletonLayout layout)
    {
        if (!_skeletons.TryGetValue(index, out var entry) || entry.Builder.Layout != layout) _skeletons[index] = entry = (new InputSkeleton.Builder(layout), null);
        return entry;
    }

    // Commits the joints set in the builder when they changed since the last commit (no new snapshot otherwise).
    private void CommitSkeleton(int index, string name, InputSkeleton.Builder builder, InputSkeleton last)
    {
        if (builder.SameAs(last)) return;
        var snapshot = builder.Build();
        _skeletons[index] = (builder, snapshot);
        SetSkeleton(DeviceType, index, name, snapshot);
    }

    private void LoseSkeleton(int index, string name)
    {
        if (_skeletons.TryGetValue(index, out var entry) && entry.Last != null)
        {
            _skeletons[index] = (entry.Builder, null);
            ClearSkeleton(DeviceType, index, name);
        }
    }

    /// <summary>The whole hand as one skeleton ("hand", read as <c>@xr:hand</c>): all 26 joints with radius and velocities.</summary>
    private void PollHandSkeleton(XRHandTracker hand, int index)
    {
        var (builder, last) = SkeletonOf(index, SkeletonLayout.XRHand);
        builder.Clear();
        for (int j = 0; j < SkeletonLayout.XRHand.JointCount; j++)
        {
            var joint = (XRHandTracker.HandJoint)j;
            var flags = hand.GetHandJointFlags(joint);
            var tracking = TrackingFlags.None;
            if ((flags & XRHandTracker.HandJointFlags.PositionValid) != 0) tracking |= TrackingFlags.Position;
            if ((flags & XRHandTracker.HandJointFlags.OrientationValid) != 0) tracking |= TrackingFlags.Rotation;
            if ((flags & XRHandTracker.HandJointFlags.LinearVelocityValid) != 0) tracking |= TrackingFlags.LinearVelocity;
            if ((flags & XRHandTracker.HandJointFlags.AngularVelocityValid) != 0) tracking |= TrackingFlags.AngularVelocity;
            if (tracking == TrackingFlags.None) continue;
            var t = hand.GetHandJointTransform(joint);
            builder.SetJoint(j, t.Origin, t.Basis.GetRotationQuaternion(), tracking, hand.GetHandJointRadius(joint),
                hand.GetHandJointLinearVelocity(joint), hand.GetHandJointAngularVelocity(joint));
        }
        CommitSkeleton(index, "hand", builder, last);
    }

    /// <summary>The whole body as one skeleton ("body", read as <c>@xr:body</c>).</summary>
    private void PollBody(XRBodyTracker body, int index)
    {
        if (!body.HasTrackingData || !Skeletons)
        {
            LoseSkeleton(index, "body");
            return;
        }
        var (builder, last) = SkeletonOf(index, SkeletonLayout.XRBody);
        builder.Clear();
        for (int j = 0; j < SkeletonLayout.XRBody.JointCount; j++)
        {
            var joint = (XRBodyTracker.Joint)j;
            var flags = body.GetJointFlags(joint);
            var tracking = TrackingFlags.None;
            if ((flags & XRBodyTracker.JointFlags.PositionValid) != 0) tracking |= TrackingFlags.Position;
            if ((flags & XRBodyTracker.JointFlags.OrientationValid) != 0) tracking |= TrackingFlags.Rotation;
            if (tracking == TrackingFlags.None) continue;
            var t = body.GetJointTransform(joint);
            builder.SetJoint(j, t.Origin, t.Basis.GetRotationQuaternion(), tracking);
        }
        CommitSkeleton(index, "body", builder, last);
    }

    private void PollHand(XRHandTracker hand, int index)
    {
        bool tracked = hand.HasTrackingData;
        SetControl(DeviceType, index, "hand/tracked", tracked ? 1f : 0f);
        if (tracked && Skeletons) PollHandSkeleton(hand, index);
        else LoseSkeleton(index, "hand");
        if (!tracked)
        {
            foreach (var (_, name) in Joints)
            {
                ClearControl(DeviceType, index, $"hand/{name}/position");
                ClearControl(DeviceType, index, $"hand/{name}/orientation");
            }
            ClearControl(DeviceType, index, "hand/pinch");
            ClearControl(DeviceType, index, "hand/grab");
            return;
        }
        foreach (var (joint, name) in Joints)
        {
            var flags = hand.GetHandJointFlags(joint);
            var t = hand.GetHandJointTransform(joint);
            if ((flags & XRHandTracker.HandJointFlags.PositionValid) != 0) SetTrackedControl(DeviceType, index, $"hand/{name}/position", t.Origin);
            else ClearControl(DeviceType, index, $"hand/{name}/position");
            if ((flags & XRHandTracker.HandJointFlags.OrientationValid) != 0) SetTrackedControl(DeviceType, index, $"hand/{name}/orientation", t.Basis.GetRotationQuaternion());
            else ClearControl(DeviceType, index, $"hand/{name}/orientation");
        }
        Vector3 Pos(XRHandTracker.HandJoint j) => hand.GetHandJointTransform(j).Origin;
        float pinchDistance = Pos(XRHandTracker.HandJoint.ThumbTip).DistanceTo(Pos(XRHandTracker.HandJoint.IndexFingerTip));
        SetControl(DeviceType, index, "hand/pinch", Closeness(pinchDistance, PinchRange));
        var palm = Pos(XRHandTracker.HandJoint.Palm);
        float curl = (palm.DistanceTo(Pos(XRHandTracker.HandJoint.IndexFingerTip)) + palm.DistanceTo(Pos(XRHandTracker.HandJoint.MiddleFingerTip))
            + palm.DistanceTo(Pos(XRHandTracker.HandJoint.RingFingerTip)) + palm.DistanceTo(Pos(XRHandTracker.HandJoint.PinkyFingerTip))) * 0.25f;
        SetControl(DeviceType, index, "hand/grab", Closeness(curl, GrabRange));
    }

    /// <summary>1 at or below range.X, 0 at or beyond range.Y, linear in between.</summary>
    private static float Closeness(float distance, Vector2 range)
        => range.Y <= range.X ? (distance <= range.X ? 1f : 0f) : Mathf.Clamp((range.Y - distance) / (range.Y - range.X), 0f, 1f);

    private void PollFace(XRFaceTracker face, int index)
    {
        float B(XRFaceTracker.BlendShapeEntry e) => face.GetBlendShape(e);
        // Each eye looks out (away from the nose) or in; average both eyes into one gaze direction.
        float right = (B(XRFaceTracker.BlendShapeEntry.EyeLookOutRight) - B(XRFaceTracker.BlendShapeEntry.EyeLookInRight)
            + B(XRFaceTracker.BlendShapeEntry.EyeLookInLeft) - B(XRFaceTracker.BlendShapeEntry.EyeLookOutLeft)) * 0.5f;
        float down = (B(XRFaceTracker.BlendShapeEntry.EyeLookDownRight) - B(XRFaceTracker.BlendShapeEntry.EyeLookUpRight)
            + B(XRFaceTracker.BlendShapeEntry.EyeLookDownLeft) - B(XRFaceTracker.BlendShapeEntry.EyeLookUpLeft)) * 0.5f;
        SetTrackedControl(DeviceType, index, "eyes/gaze", new Vector3(right, down, 0f));
        SetControl(DeviceType, index, "eyes/closed_left", B(XRFaceTracker.BlendShapeEntry.EyeClosedLeft));
        SetControl(DeviceType, index, "eyes/closed_right", B(XRFaceTracker.BlendShapeEntry.EyeClosedRight));
        SetControl(DeviceType, index, "eyes/wide", Mathf.Max(B(XRFaceTracker.BlendShapeEntry.EyeWideLeft), B(XRFaceTracker.BlendShapeEntry.EyeWideRight)));
        SetControl(DeviceType, index, "jaw_open", B(XRFaceTracker.BlendShapeEntry.JawOpen));
    }

    /// <inheritdoc/>
    public override InputDeviceLayout DescribeDevice(InputDeviceInfo device)
    {
        if (device == null || !_trackers.TryGetValue(device.Guid, out var tracker)) return null;
        var controls = new System.Collections.Generic.List<InputControlDescriptor>();
        string P(string control) => $"@{DeviceType}:{control}";
        switch (tracker)
        {
            case XRBodyTracker:
                controls.Add(new(P("body"), "body", "Body", ActionValueKind.Skeleton, ValueNature.Absolute, float.MinValue, float.MaxValue, false, isTracked: true, unit: "m"));
                break;
            case XRHandTracker:
                controls.Add(new(P("hand"), "hand", "Hand", ActionValueKind.Skeleton, ValueNature.Absolute, float.MinValue, float.MaxValue, false, isTracked: true, unit: "m"));
                controls.Add(new(P("hand/pinch"), "hand/pinch", "Pinch", ActionValueKind.Axis1D, ValueNature.State, 0f, 1f));
                controls.Add(new(P("hand/grab"), "hand/grab", "Grab", ActionValueKind.Axis1D, ValueNature.State, 0f, 1f));
                controls.Add(new(P("hand/tracked"), "hand/tracked", "Hand Tracked", ActionValueKind.Digital, ValueNature.State, 0f, 1f, isRebindable: false));
                foreach (var (_, name) in Joints)
                {
                    controls.Add(new(P($"hand/{name}/position"), $"hand/{name}/position", $"{name} position", ActionValueKind.Axis3D, ValueNature.Absolute, float.MinValue, float.MaxValue, false, isTracked: true, unit: "m"));
                    controls.Add(new(P($"hand/{name}/orientation"), $"hand/{name}/orientation", $"{name} orientation", ActionValueKind.Quaternion, ValueNature.Absolute, -1f, 1f, false, isTracked: true));
                }
                break;
            case XRFaceTracker:
                controls.Add(new(P("eyes/gaze"), "eyes/gaze", "Eye Gaze", ActionValueKind.Axis2D, ValueNature.Absolute, -1f, 1f, false, isNoisy: true, isTracked: true));
                foreach (var name in new[] { "eyes/closed_left", "eyes/closed_right", "eyes/wide", "jaw_open" })
                    controls.Add(new(P(name), name, name, ActionValueKind.Axis1D, ValueNature.State, 0f, 1f, isNoisy: true));
                break;
            default:
                foreach (var name in new[] { "trigger", "grip", "primary_click", "secondary_click", "ax_button", "by_button", "menu_button" })
                    controls.Add(new(P(name), name, name, name is "trigger" or "grip" ? ActionValueKind.Axis1D : ActionValueKind.Digital, ValueNature.State, 0f, 1f));
                controls.Add(new(P("primary"), "primary", "Thumbstick", ActionValueKind.Axis2D, ValueNature.State, -1f, 1f, isNoisy: true));
                foreach (var pose in Poses)
                {
                    controls.Add(new(P($"{pose}/position"), $"{pose}/position", $"{pose} position", ActionValueKind.Axis3D, ValueNature.Absolute, float.MinValue, float.MaxValue, false, isTracked: true, unit: "m"));
                    controls.Add(new(P($"{pose}/orientation"), $"{pose}/orientation", $"{pose} orientation", ActionValueKind.Quaternion, ValueNature.Absolute, -1f, 1f, false, isTracked: true));
                    controls.Add(new(P($"{pose}/rotation"), $"{pose}/rotation", $"{pose} rotation", ActionValueKind.Euler, ValueNature.Absolute, -Mathf.Pi, Mathf.Pi, false, isTracked: true, unit: "rad"));
                }
                break;
        }
        return new InputDeviceLayout(device.Name, controls);
    }

    /// <inheritdoc/>
    public override void Rumble(InputDeviceInfo device, float weak, float strong, float seconds)
        => Rumble(device, weak, strong, seconds, 0f);

    /// <inheritdoc/>
    public override void Rumble(InputDeviceInfo device, float weak, float strong, float seconds, float frequency)
    {
        var xr = XRServer.PrimaryInterface;
        if (xr == null || device == null) return;
        xr.TriggerHapticPulse(HapticAction, device.Name, frequency, Mathf.Max(weak, strong), seconds, 0.0);
    }
}
