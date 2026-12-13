using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The joints of a kind of skeleton: their names, their parents (−1: none or unknown) and the root joint.
/// Layouts are shared and immutable, and found by name (recordings refer to them that way). Built in:
/// <see cref="XRHand"/> (Godot's hand joints) and <see cref="XRBody"/> (Godot's body joints).
/// </summary>
public sealed class SkeletonLayout
{
    private static readonly Dictionary<string, SkeletonLayout> Registry = new(StringComparer.Ordinal);
    private readonly string[] _joints;
    private readonly int[] _parents;
    private readonly Dictionary<string, int> _indices = new(StringComparer.Ordinal);

    private SkeletonLayout(string name, string[] joints, int[] parents, int root)
    {
        Name = name;
        _joints = joints;
        _parents = parents;
        Root = root;
        for (int i = 0; i < joints.Length; i++) _indices[joints[i]] = i;
    }

    /// <summary>The layout's name ("xr_hand", "xr_body", or your own).</summary>
    public string Name { get; }

    /// <summary>The joint names, in order (the index is the joint).</summary>
    public IReadOnlyList<string> Joints => _joints;

    /// <summary>Each joint's parent (−1: the root, or not known).</summary>
    public IReadOnlyList<int> Parents => _parents;

    /// <summary>How many joints.</summary>
    public int JointCount => _joints.Length;

    /// <summary>The root joint (the wrist of a hand, the hips of a body).</summary>
    public int Root { get; }

    /// <summary>The index of a joint by name, or −1.</summary>
    public int IndexOf(string joint) => joint != null && _indices.TryGetValue(joint, out var i) ? i : -1;

    /// <summary>
    /// Creates (and registers by name) a layout. <paramref name="parents"/> may be null (no hierarchy known);
    /// <paramref name="root"/> is the joint the skeleton's own position and rotation come from. Throws
    /// <see cref="ArgumentException"/> for a joint without a name or a name used twice, and
    /// <see cref="ArgumentOutOfRangeException"/> for a parent that is not another joint's index or −1.
    /// </summary>
    public static SkeletonLayout Create(string name, IReadOnlyList<string> joints, IReadOnlyList<int> parents = null, int root = 0)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("A layout needs a name.", nameof(name));
        if (joints == null || joints.Count == 0) throw new ArgumentException("A layout needs joints.", nameof(joints));
        var names = new string[joints.Count];
        var parentArray = new int[joints.Count];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < names.Length; i++)
        {
            names[i] = joints[i];
            if (string.IsNullOrEmpty(names[i])) throw new ArgumentException($"Joint {i} has no name.", nameof(joints));
            // IndexOf finds a joint by name: a second joint of the same name could never be found.
            if (!seen.Add(names[i])) throw new ArgumentException($"The joint name \"{names[i]}\" is used twice.", nameof(joints));
            int parent = parents != null && i < parents.Count ? parents[i] : -1;
            if (parent < -1 || parent >= names.Length || parent == i)
                throw new ArgumentOutOfRangeException(nameof(parents), parent, $"Joint {i}'s parent must be another joint's index, or -1.");
            parentArray[i] = parent;
        }
        var layout = new SkeletonLayout(name, names, parentArray, Math.Clamp(root, 0, names.Length - 1));
        lock (Registry) Registry[name] = layout;
        return layout;
    }

    /// <summary>A layout by name (built-in or created), or null.</summary>
    public static SkeletonLayout Find(string name)
    {
        if (name == null) return null;
        if (name == XRHand.Name) return XRHand;
        if (name == XRBody.Name) return XRBody;
        lock (Registry) return Registry.TryGetValue(name, out var layout) ? layout : null;
    }

    private static SkeletonLayout _xrHand, _xrBody;

    /// <summary>
    /// Godot's 26 hand joints (<see cref="XRHandTracker.HandJoint"/>, in that order), rooted at the wrist, with
    /// each finger chained from the wrist to its tip.
    /// </summary>
    public static SkeletonLayout XRHand => _xrHand ??= BuildHand();

    /// <summary>Godot's body joints (<see cref="XRBodyTracker.Joint"/>, in that order), rooted at the hips; no hierarchy is given.</summary>
    public static SkeletonLayout XRBody => _xrBody ??= BuildBody();

    private static SkeletonLayout BuildHand()
    {
        var names = new List<string>();
        foreach (XRHandTracker.HandJoint joint in Enum.GetValues(typeof(XRHandTracker.HandJoint)))
            if (joint != XRHandTracker.HandJoint.Max) names.Add(joint.ToString().ToSnakeCase());
        var parents = new int[names.Count];
        int wrist = (int)XRHandTracker.HandJoint.Wrist;
        for (int i = 0; i < parents.Length; i++) parents[i] = -1;
        parents[(int)XRHandTracker.HandJoint.Palm] = wrist;
        // Thumb: metacarpal, proximal, distal, tip; the other fingers: metacarpal, proximal, intermediate, distal, tip.
        void Chain(XRHandTracker.HandJoint first, XRHandTracker.HandJoint last)
        {
            parents[(int)first] = wrist;
            for (int j = (int)first + 1; j <= (int)last; j++) parents[j] = j - 1;
        }
        Chain(XRHandTracker.HandJoint.ThumbMetacarpal, XRHandTracker.HandJoint.ThumbTip);
        Chain(XRHandTracker.HandJoint.IndexFingerMetacarpal, XRHandTracker.HandJoint.IndexFingerTip);
        Chain(XRHandTracker.HandJoint.MiddleFingerMetacarpal, XRHandTracker.HandJoint.MiddleFingerTip);
        Chain(XRHandTracker.HandJoint.RingFingerMetacarpal, XRHandTracker.HandJoint.RingFingerTip);
        Chain(XRHandTracker.HandJoint.PinkyFingerMetacarpal, XRHandTracker.HandJoint.PinkyFingerTip);
        return new SkeletonLayout("xr_hand", names.ToArray(), parents, wrist);
    }

    private static SkeletonLayout BuildBody()
    {
        var names = new List<string>();
        foreach (XRBodyTracker.Joint joint in Enum.GetValues(typeof(XRBodyTracker.Joint)))
            if (joint != XRBodyTracker.Joint.Max) names.Add(joint.ToString().ToSnakeCase());
        var parents = new int[names.Count];
        for (int i = 0; i < parents.Length; i++) parents[i] = -1;
        int hips = names.IndexOf("hips");
        return new SkeletonLayout("xr_body", names.ToArray(), parents, hips >= 0 ? hips : 0);
    }

    /// <inheritdoc/>
    public override string ToString() => $"{Name} ({JointCount} joints)";
}

/// <summary>One joint of an <see cref="InputSkeleton"/>.</summary>
public readonly struct InputJoint
{
    /// <summary>The joint's index in its layout.</summary>
    public int Index { get; init; }

    /// <summary>The joint's name.</summary>
    public string Name { get; init; }

    /// <summary>Position (metres for XR, in the tracker's space).</summary>
    public Vector3 Position { get; init; }

    /// <summary>Rotation.</summary>
    public Quaternion Rotation { get; init; }

    /// <summary>Radius (hand joints; 0 when not reported).</summary>
    public float Radius { get; init; }

    /// <summary>Linear velocity.</summary>
    public Vector3 LinearVelocity { get; init; }

    /// <summary>Angular velocity.</summary>
    public Vector3 AngularVelocity { get; init; }

    /// <summary>Which parts are tracked.</summary>
    public TrackingFlags Tracking { get; init; }

    /// <summary>True when the position or the rotation is tracked.</summary>
    public bool IsTracked => TrackingStates.IsTracked(Tracking);

    /// <summary>The joint as a transform.</summary>
    public Transform3D Transform => new(new Basis(Rotation), Position);

    /// <inheritdoc/>
    public override string ToString() => $"{Name} {Position}{(IsTracked ? "" : " (untracked)")}";
}

/// <summary>
/// A tracked hand or body: one immutable snapshot of every joint of a <see cref="SkeletonLayout"/>, committed
/// whole by a backend (see <see cref="InputBackend.SetSkeleton"/>). A skeleton action's value refers to the
/// snapshot (<see cref="ActionValue.AsSkeleton"/>); nothing copies it. Build one with a <see cref="Builder"/>.
/// </summary>
public sealed class InputSkeleton
{
    private readonly Vector3[] _positions;
    private readonly Quaternion[] _rotations;
    private readonly float[] _radii;
    private readonly Vector3[] _linear;
    private readonly Vector3[] _angular;
    private readonly TrackingFlags[] _tracking;

    private InputSkeleton(SkeletonLayout layout, Vector3[] positions, Quaternion[] rotations, float[] radii, Vector3[] linear, Vector3[] angular, TrackingFlags[] tracking)
    {
        Layout = layout;
        _positions = positions;
        _rotations = rotations;
        _radii = radii;
        _linear = linear;
        _angular = angular;
        _tracking = tracking;
        for (int i = 0; i < tracking.Length; i++)
            if (TrackingStates.IsTracked(tracking[i])) TrackedJointCount++;
    }

    /// <summary>The joints this skeleton has.</summary>
    public SkeletonLayout Layout { get; }

    /// <summary>How many joints the layout has.</summary>
    public int JointCount => _positions.Length;

    /// <summary>How many joints are tracked (position or rotation).</summary>
    public int TrackedJointCount { get; }

    /// <summary>True when any joint is tracked.</summary>
    public bool IsTracked => TrackedJointCount > 0;

    /// <summary>The root joint (wrist, hips).</summary>
    public InputJoint Root => GetJoint(Layout.Root);

    /// <summary>The root joint as a transform.</summary>
    public Transform3D RootTransform => Root.Transform;

    /// <summary>A joint by index (an out-of-range index gives an untracked joint).</summary>
    public InputJoint GetJoint(int index)
    {
        if (index < 0 || index >= _positions.Length) return new InputJoint { Index = index, Name = string.Empty, Rotation = Quaternion.Identity };
        return new InputJoint
        {
            Index = index, Name = Layout.Joints[index], Position = _positions[index], Rotation = _rotations[index], Radius = _radii[index],
            LinearVelocity = _linear[index], AngularVelocity = _angular[index], Tracking = _tracking[index],
        };
    }

    /// <summary>A joint by name; false when the layout has no such joint.</summary>
    public bool TryGetJoint(string name, out InputJoint joint)
    {
        int index = Layout.IndexOf(name);
        joint = GetJoint(index);
        return index >= 0;
    }

    /// <summary>A joint's transform (identity at the origin when unknown).</summary>
    public Transform3D GetTransform(int index) => GetJoint(index).Transform;

    /// <summary>A joint's transform by name.</summary>
    public Transform3D GetTransform(string name) => GetJoint(Layout.IndexOf(name)).Transform;

    /// <summary>The distance between two joints (a pinch: thumb tip to index tip), or −1 when either is untracked.</summary>
    public float Distance(int a, int b)
    {
        var ja = GetJoint(a);
        var jb = GetJoint(b);
        if ((ja.Tracking & TrackingFlags.Position) == 0 || (jb.Tracking & TrackingFlags.Position) == 0) return -1f;
        return ja.Position.DistanceTo(jb.Position);
    }

    /// <summary>The distance between two joints by name, or −1.</summary>
    public float Distance(string a, string b) => Distance(Layout.IndexOf(a), Layout.IndexOf(b));

    /// <summary>True when every joint is the same as in <paramref name="other"/> (same layout).</summary>
    public bool SameAs(InputSkeleton other)
    {
        if (other == null || other.Layout != Layout) return false;
        for (int i = 0; i < _positions.Length; i++)
            if (_positions[i] != other._positions[i] || _rotations[i] != other._rotations[i] || _radii[i] != other._radii[i]
                || _linear[i] != other._linear[i] || _angular[i] != other._angular[i] || _tracking[i] != other._tracking[i]) return false;
        return true;
    }

    // ------------------------------------------------------------------
    //  JSON (recordings, profiler)
    // ------------------------------------------------------------------

    /// <summary>The skeleton as JSON: its layout's name and its tracked joints.</summary>
    internal JsonObject ToJson()
    {
        var joints = new JsonArray();
        for (int i = 0; i < _positions.Length; i++)
        {
            if (_tracking[i] == TrackingFlags.None) continue;
            Vector3 p = _positions[i], l = _linear[i], a = _angular[i];
            Quaternion q = _rotations[i];
            joints.Add(new JsonArray(i, p.X, p.Y, p.Z, q.X, q.Y, q.Z, q.W, _radii[i], l.X, l.Y, l.Z, a.X, a.Y, a.Z, (int)_tracking[i]));
        }
        return new JsonObject { ["layout"] = Layout.Name, ["joints"] = joints };
    }

    /// <summary>A skeleton from <see cref="ToJson"/>; null when its layout is not known.</summary>
    internal static InputSkeleton FromJson(JsonNode node)
    {
        if (node is not JsonObject o || SkeletonLayout.Find((string)o["layout"]) is not { } layout) return null;
        var builder = new Builder(layout);
        if (o["joints"] is JsonArray joints)
            foreach (var j in joints)
            {
                if (j is not JsonArray a || a.Count < 16) continue;
                float F(int i) => (float)a[i];
                builder.SetJoint((int)a[0], new Vector3(F(1), F(2), F(3)), new Quaternion(F(4), F(5), F(6), F(7)), (TrackingFlags)(int)a[15],
                    F(8), new Vector3(F(9), F(10), F(11)), new Vector3(F(12), F(13), F(14)));
            }
        return builder.Build();
    }

    /// <inheritdoc/>
    public override string ToString() => $"skeleton {Layout.Name} {TrackedJointCount}/{JointCount} joints root={Root.Position}";

    /// <summary>
    /// Fills a skeleton joint by joint, then <see cref="Build"/>s an immutable snapshot. A builder can be reused:
    /// each Build copies its joints, so the builder keeps no reference to the snapshots it made.
    /// </summary>
    public sealed class Builder
    {
        private readonly Vector3[] _positions;
        private readonly Quaternion[] _rotations;
        private readonly float[] _radii;
        private readonly Vector3[] _linear;
        private readonly Vector3[] _angular;
        private readonly TrackingFlags[] _tracking;

        /// <summary>A builder for a layout (every joint starts untracked).</summary>
        public Builder(SkeletonLayout layout)
        {
            Layout = layout ?? throw new ArgumentNullException(nameof(layout));
            int n = layout.JointCount;
            _positions = new Vector3[n];
            _rotations = new Quaternion[n];
            _radii = new float[n];
            _linear = new Vector3[n];
            _angular = new Vector3[n];
            _tracking = new TrackingFlags[n];
            Clear();
        }

        /// <summary>The layout being built.</summary>
        public SkeletonLayout Layout { get; }

        /// <summary>Every joint back to untracked.</summary>
        public Builder Clear()
        {
            Array.Clear(_positions);
            Array.Fill(_rotations, Quaternion.Identity);
            Array.Clear(_radii);
            Array.Clear(_linear);
            Array.Clear(_angular);
            Array.Clear(_tracking);
            return this;
        }

        /// <summary>Sets one joint (an index outside the layout is ignored).</summary>
        public Builder SetJoint(int index, Vector3 position, Quaternion rotation, TrackingFlags tracking,
            float radius = 0f, Vector3 linearVelocity = default, Vector3 angularVelocity = default)
        {
            if (index < 0 || index >= _positions.Length) return this;
            _positions[index] = position;
            _rotations[index] = rotation == default ? Quaternion.Identity : rotation;
            _tracking[index] = tracking;
            _radii[index] = radius;
            _linear[index] = linearVelocity;
            _angular[index] = angularVelocity;
            return this;
        }

        /// <summary>Sets one joint by name. A name the layout does not have throws (a misspelled joint is never dropped quietly).</summary>
        public Builder SetJoint(string name, Vector3 position, Quaternion rotation, TrackingFlags tracking,
            float radius = 0f, Vector3 linearVelocity = default, Vector3 angularVelocity = default)
        {
            int index = Layout.IndexOf(name);
            if (index < 0) throw new System.ArgumentException($"The skeleton layout \"{Layout.Name}\" has no joint \"{name}\".", nameof(name));
            return SetJoint(index, position, rotation, tracking, radius, linearVelocity, angularVelocity);
        }

        /// <summary>True when the joints set now equal <paramref name="snapshot"/>'s (nothing to commit).</summary>
        public bool SameAs(InputSkeleton snapshot)
        {
            if (snapshot == null || snapshot.Layout != Layout) return false;
            for (int i = 0; i < _positions.Length; i++)
                if (_positions[i] != snapshot._positions[i] || _rotations[i] != snapshot._rotations[i] || _radii[i] != snapshot._radii[i]
                    || _linear[i] != snapshot._linear[i] || _angular[i] != snapshot._angular[i] || _tracking[i] != snapshot._tracking[i]) return false;
            return true;
        }

        /// <summary>An immutable snapshot of the joints set so far.</summary>
        public InputSkeleton Build()
            => new(Layout, (Vector3[])_positions.Clone(), (Quaternion[])_rotations.Clone(), (float[])_radii.Clone(),
                (Vector3[])_linear.Clone(), (Vector3[])_angular.Clone(), (TrackingFlags[])_tracking.Clone());
    }
}
