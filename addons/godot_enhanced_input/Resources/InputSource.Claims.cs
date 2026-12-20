using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

public partial class InputSource
{
    /// <summary>
    /// Adds to <paramref name="into"/> what a consuming binding reading this source as <paramref name="kind"/> takes from
    /// the contexts below it while it uses it, as a flat program in prefix order (<see cref="ClaimNode"/>), compiled with
    /// the binding's plan: <paramref name="scratch"/> is working space (its content is lost).
    /// <list type="bullet">
    /// <item>A plain input (a key, a button, an axis half, scrolling, motion, a sensor, a device control, a virtual
    /// control, an InputMap action): while it reads non-zero, or is tracked.</item>
    /// <item>Several channels read as one sample (a stick, a pen sample, a pose or ray, a touch contact): all of them,
    /// while any is in use.</item>
    /// <item>Key axes and composites of parts: each part that is in use, on its own (opposing keys held together are
    /// both in use whatever their sum).</item>
    /// <item>A key with modifiers (Ctrl + S): every part while all of them are in use, none otherwise.</item>
    /// <item>An input on any device or finger: the one device or finger its reading takes, asked of the source itself
    /// (<see cref="ReadingDevice"/>, the same choice its reading makes), not every device that has input.</item>
    /// </list>
    /// </summary>
    internal void CompileClaim(List<ClaimNode> into, List<SourceKey> scratch, ActionValueKind kind) => CompileClaim(into, scratch, kind, sample: true, 0);

    private void CompileClaim(List<ClaimNode> into, List<SourceKey> scratch, ActionValueKind kind, bool sample, int depth)
    {
        // Read as one structured sample (ReadSample): only the binding's own source, for the kinds that read it so.
        sample &= ReadsAsSample(kind);
        switch (_kind)
        {
            case SourceKind.None:
                into.Add(ClaimNode.Nothing);
                return;
            case SourceKind.Composite:
            {
                if (depth >= MaxCompositeDepth || Parts.Count == 0)
                {
                    into.Add(ClaimNode.Nothing);
                    return;
                }
                if (IsSampleComposite)
                {
                    // One sample: every part, from the one device the reading takes (also when it is read as numbers,
                    // a pose's position or a ray's direction: a sample is never taken in part).
                    var keys = scratch;
                    keys.Clear();
                    CollectKeys(keys, depth);
                    AddUnit(into, keys, this, sample);
                    return;
                }
                int at = into.Count;
                into.Add(default);
                foreach (var part in Parts)
                {
                    if (part != null) part.CompileClaim(into, scratch, kind, sample: false, depth + 1);
                    else into.Add(ClaimNode.Nothing);
                }
                into[at] = new ClaimNode(CompositeMode == CompositeMode.WithModifiers ? ClaimOp.AllOf : ClaimOp.AnyOf, default, ClaimTest.InUse, null, false, into.Count - at);
                return;
            }
            case SourceKind.KeyAxis1D or SourceKind.KeyAxis2D:
            {
                int at = into.Count;
                into.Add(default);
                into.Add(ClaimNode.Leaf(SourceKey.ForKey(PositiveKey, KeyMatch), ClaimTest.InUse, this));
                into.Add(ClaimNode.Leaf(SourceKey.ForKey(NegativeKey, KeyMatch), ClaimTest.InUse, this));
                if (_kind == SourceKind.KeyAxis2D)
                {
                    into.Add(ClaimNode.Leaf(SourceKey.ForKey(UpKey, KeyMatch), ClaimTest.InUse, this));
                    into.Add(ClaimNode.Leaf(SourceKey.ForKey(DownKey, KeyMatch), ClaimTest.InUse, this));
                }
                into[at] = new ClaimNode(ClaimOp.AnyOf, default, ClaimTest.InUse, null, false, into.Count - at);
                return;
            }
            case SourceKind.JoyAxis:
                into.Add(ClaimNode.Leaf(SourceKey.ForJoyAxis(EffectiveJoyAxis, Device), AxisRange switch
                {
                    JoyAxisRange.Positive => ClaimTest.Positive,
                    JoyAxisRange.Negative => ClaimTest.Negative,
                    _ => ClaimTest.InUse,
                }, this));
                return;
            case SourceKind.JoyStick:
            {
                var (x, y) = StickAxes(JoyStick);
                scratch.Clear();
                scratch.Add(SourceKey.ForJoyAxis(x, Device));
                scratch.Add(SourceKey.ForJoyAxis(y, Device));
                AddUnit(into, scratch, this, sample);
                return;
            }
            case SourceKind.Touch when TouchChannel == TouchChannel.Contact:
            {
                var keys = scratch;
                keys.Clear();
                CollectKeys(keys, depth);
                AddUnit(into, keys, this, sample, ClaimTest.FingerDown);
                return;
            }
            case SourceKind.Touch:
                // A finger's channel while that finger is down; on any finger, the finger (or, for drags, the fingers)
                // the reading takes.
                into.Add(ClaimNode.Leaf(SourceKey.ForTouch(TouchChannel, TouchIndex), ClaimTest.FingerDown, this, sample));
                return;
            default:
            {
                var keys = scratch;
                keys.Clear();
                CollectKeys(keys, depth);
                if (keys.Count == 0) into.Add(ClaimNode.Nothing);
                else if (keys.Count == 1) into.Add(ClaimNode.Leaf(keys[0], ClaimTest.InUse, this, sample));
                else AddUnit(into, keys, this, sample);   // a pen sample
                return;
            }
        }
    }

    private static void AddUnit(List<ClaimNode> into, List<SourceKey> keys, InputSource source, bool sample, ClaimTest test = ClaimTest.InUse)
    {
        if (keys.Count == 0)
        {
            into.Add(ClaimNode.Nothing);
            return;
        }
        into.Add(new ClaimNode(ClaimOp.Unit, default, test, source, sample, keys.Count + 1));
        foreach (var key in keys) into.Add(ClaimNode.Leaf(key, test, source, sample));
    }

    // Whether ReadSample reads this source as one structured sample of the kind (else as numbers, through Read).
    [IgnoreMember]
    private bool ReadsAsSample(ActionValueKind kind) => kind switch
    {
        ActionValueKind.TouchContact => Kind == SourceKind.Touch,
        ActionValueKind.Pose3D or ActionValueKind.Pose2D => IsSampleComposite && CompositeMode != CompositeMode.Ray,
        ActionValueKind.Skeleton or ActionValueKind.Custom => Kind == SourceKind.DeviceControl,
        ActionValueKind.Ray3D => IsSampleComposite,
        _ => false,
    };

    /// <summary>What <see cref="ReadingDevice"/> gives for a reading that sums every device or finger (touch drags).</summary>
    internal const int EveryDevice = -3;

    /// <summary>
    /// The device or finger this source's reading takes now, through <paramref name="reader"/> (a binding's view of the
    /// input: what is hidden from it, its controllers), asked of the same code its reading uses, without changing what
    /// it follows: a stick or an input on any pad, the strongest (of equals, the lowest-numbered pad); a position on any
    /// finger, the lowest-numbered finger down; read as a sample, a contact's followed finger (else the first down, or
    /// the last with <see cref="ContactSelection.Latest"/>), a pose's or ray's followed device (else the first that has
    /// its first part). <see cref="EveryDevice"/> for drags on any finger (summed); −1 when none, or when the source does
    /// not name a device itself (<paramref name="memory"/>: what a sample reading follows).
    /// </summary>
    internal int ReadingDevice(ISourceReader reader, bool sample, StructuredReadMemory memory)
    {
        if (sample)
        {
            if (_kind == SourceKind.Touch) return ChooseFinger(reader, memory, follow: false);
            if (IsSampleComposite && Parts.Count == 1 && Parts[0] != null && Parts[0].IsPointerPosition) return SourceKey.AnyDevice;   // the pointer's ray
            EnsurePartKeys(memory);
            int device = PeekDevice(reader, memory, out _, out _);
            return device >= 0 ? device : SourceKey.AnyDevice;
        }
        switch (_kind)
        {
            case SourceKind.Composite when IsSampleComposite:
            {
                // Read as numbers: a pose is its position, a ray its direction (ReadComposite).
                int read = CompositeMode == CompositeMode.Ray && Parts.Count > 1 ? 1 : 0;
                return Parts.Count > read && Parts[read] != null ? Parts[read].ReadingDevice(reader, false, null) : SourceKey.AnyDevice;
            }
            case SourceKind.JoyStick:
            {
                if (Device >= 0) return Device;
                var (x, y) = StickAxes(JoyStick);
                return reader.SelectedStick(x, y);
            }
            case SourceKind.Touch:
                if (TouchIndex >= 0) return TouchIndex;
                return TouchChannel == TouchChannel.Drag ? EveryDevice : reader.SelectedDevice(SourceKey.ForTouch(TouchChannel, TouchIndex));
            case SourceKind.JoyButton:
                return reader.SelectedDevice(SourceKey.ForJoyButton(EffectiveJoyButton, Device));
            case SourceKind.JoyAxis:
                return reader.SelectedDevice(SourceKey.ForJoyAxis(EffectiveJoyAxis, Device));
            case SourceKind.Motion:
                return reader.SelectedDevice(SourceKey.ForMotion(MotionSensor, MotionDevice));
            case SourceKind.JoyTouchpad:
                return reader.SelectedDevice(SourceKey.ForTouchpad(TouchpadChannel, Device, TouchpadIndex));
            case SourceKind.DeviceControl:
                return reader.SelectedDevice(SourceKey.ForDeviceControl(DeviceType, ControlName, Device));
            default:
                return SourceKey.AnyDevice;
        }
    }
}

/// <summary>What a node of a claim program (<see cref="InputSource.CompileClaim(List{ClaimNode}, List{SourceKey}, ActionValueKind)"/>) is.</summary>
internal enum ClaimOp : byte
{
    /// <summary>Claims nothing.</summary>
    Nothing,
    /// <summary>One channel (<see cref="ClaimNode.Key"/>), while <see cref="ClaimNode.Test"/> holds; on any device (<see cref="ClaimNode.SelectsDevice"/>), the device its <see cref="ClaimNode.Source"/> reads.</summary>
    Leaf,
    /// <summary>The leaves that follow, read as one sample from one device: all of them while any is in use.</summary>
    Unit,
    /// <summary>The parts that follow, all of them while every one is in use (a key with modifiers).</summary>
    AllOf,
    /// <summary>The parts that follow, each one that is in use.</summary>
    AnyOf,
}

/// <summary>When a claimed channel counts as in use.</summary>
internal enum ClaimTest : byte
{
    /// <summary>It reads non-zero, or is tracked.</summary>
    InUse,
    /// <summary>A joypad axis read as its positive half: above zero.</summary>
    Positive,
    /// <summary>A joypad axis read as its negative half: below zero.</summary>
    Negative,
    /// <summary>A finger's channel: while the finger is down.</summary>
    FingerDown,
}

/// <summary>A node of a claim program, in prefix order; <see cref="Size"/> counts it and the nodes of its parts.</summary>
internal readonly record struct ClaimNode(ClaimOp Op, SourceKey Key, ClaimTest Test, InputSource Source, bool Sample, int Size)
{
    public static readonly ClaimNode Nothing = new(ClaimOp.Nothing, default, ClaimTest.InUse, null, false, 1);

    /// <summary>A leaf read by <paramref name="source"/> (<paramref name="sample"/>: as one structured sample), which says which device its reading takes.</summary>
    public static ClaimNode Leaf(in SourceKey key, ClaimTest test, InputSource source, bool sample = false) => new(ClaimOp.Leaf, key, test, source, sample, 1);

    /// <summary>Whether the node reads a channel on any device or finger: its source's reading takes one of them (or, for drags, all).</summary>
    public bool SelectsDevice => Key.IsPerDevice && Key.Device == SourceKey.AnyDevice;
}
