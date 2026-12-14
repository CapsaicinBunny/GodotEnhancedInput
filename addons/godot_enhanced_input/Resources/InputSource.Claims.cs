using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

public partial class InputSource
{
    /// <summary>
    /// Adds to <paramref name="into"/> what a consuming binding reading this source takes from the contexts below it
    /// while it uses it, as a flat program in prefix order (<see cref="ClaimNode"/>), compiled with the binding's plan:
    /// <paramref name="scratch"/> is working space (its content is lost).
    /// <list type="bullet">
    /// <item>A plain input (a key, a button, an axis half, scrolling, motion, a sensor, a device control, a virtual
    /// control, an InputMap action): while it reads non-zero, or is tracked.</item>
    /// <item>Several channels read as one sample (a stick, a pen sample, a pose or ray, a touch contact): all of them,
    /// while any is in use.</item>
    /// <item>Key axes and composites of parts: each part that is in use, on its own (opposing keys held together are
    /// both in use whatever their sum).</item>
    /// <item>A key with modifiers (Ctrl + S): every part while all of them are in use, none otherwise.</item>
    /// <item>An input on any device or finger: the one device or finger its reading takes (the strongest, the one it
    /// follows, the first down), not every device that has input.</item>
    /// </list>
    /// </summary>
    internal void CompileClaim(List<ClaimNode> into, List<SourceKey> scratch) => CompileClaim(into, scratch, 0);

    private void CompileClaim(List<ClaimNode> into, List<SourceKey> scratch, int depth)
    {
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
                if (CompositeMode is CompositeMode.Pose or CompositeMode.Pose2D or CompositeMode.Ray)
                {
                    // One sample: every part read from one device.
                    var keys = scratch;
                    keys.Clear();
                    CollectKeys(keys, depth);
                    AddUnit(into, keys, ClaimSelect.Followed);
                    return;
                }
                int at = into.Count;
                into.Add(default);
                foreach (var part in Parts)
                {
                    if (part != null) part.CompileClaim(into, scratch, depth + 1);
                    else into.Add(ClaimNode.Nothing);
                }
                into[at] = new ClaimNode(CompositeMode == CompositeMode.WithModifiers ? ClaimOp.AllOf : ClaimOp.AnyOf, default, ClaimTest.InUse, ClaimSelect.Strongest, into.Count - at);
                return;
            }
            case SourceKind.KeyAxis1D or SourceKind.KeyAxis2D:
            {
                int at = into.Count;
                into.Add(default);
                into.Add(ClaimNode.Leaf(SourceKey.ForKey(PositiveKey, KeyMatch), ClaimTest.InUse));
                into.Add(ClaimNode.Leaf(SourceKey.ForKey(NegativeKey, KeyMatch), ClaimTest.InUse));
                if (_kind == SourceKind.KeyAxis2D)
                {
                    into.Add(ClaimNode.Leaf(SourceKey.ForKey(UpKey, KeyMatch), ClaimTest.InUse));
                    into.Add(ClaimNode.Leaf(SourceKey.ForKey(DownKey, KeyMatch), ClaimTest.InUse));
                }
                into[at] = new ClaimNode(ClaimOp.AnyOf, default, ClaimTest.InUse, ClaimSelect.Strongest, into.Count - at);
                return;
            }
            case SourceKind.JoyAxis:
                into.Add(ClaimNode.Leaf(SourceKey.ForJoyAxis(EffectiveJoyAxis, Device), AxisRange switch
                {
                    JoyAxisRange.Positive => ClaimTest.Positive,
                    JoyAxisRange.Negative => ClaimTest.Negative,
                    _ => ClaimTest.InUse,
                }));
                return;
            case SourceKind.JoyStick:
            {
                var (x, y) = StickAxes(JoyStick);
                scratch.Clear();
                scratch.Add(SourceKey.ForJoyAxis(x, Device));
                scratch.Add(SourceKey.ForJoyAxis(y, Device));
                AddUnit(into, scratch, ClaimSelect.Strongest);
                return;
            }
            case SourceKind.Touch when TouchChannel == TouchChannel.Contact:
            {
                var keys = scratch;
                keys.Clear();
                CollectKeys(keys, depth);
                AddUnit(into, keys, ContactSelection == ContactSelection.Latest ? ClaimSelect.LatestFinger : ClaimSelect.FirstFinger, ClaimTest.FingerDown);
                return;
            }
            case SourceKind.Touch:
                // A finger's channel while that finger is down. On any finger: the finger the reading takes (positions:
                // the lowest-numbered finger down; drags: every finger, summed; the rest: the strongest, then the first down).
                into.Add(new ClaimNode(ClaimOp.Leaf, SourceKey.ForTouch(TouchChannel, TouchIndex), ClaimTest.FingerDown,
                    TouchChannel switch
                    {
                        TouchChannel.Position => ClaimSelect.LowestFinger,
                        TouchChannel.Drag => ClaimSelect.Every,
                        _ => ClaimSelect.Strongest,
                    }, 1));
                return;
            default:
            {
                var keys = scratch;
                keys.Clear();
                CollectKeys(keys, depth);
                if (keys.Count == 0) into.Add(ClaimNode.Nothing);
                else if (keys.Count == 1) into.Add(ClaimNode.Leaf(keys[0], ClaimTest.InUse));
                else AddUnit(into, keys, ClaimSelect.Strongest);   // a pen sample
                return;
            }
        }
    }

    private static void AddUnit(List<ClaimNode> into, List<SourceKey> keys, ClaimSelect select, ClaimTest test = ClaimTest.InUse)
    {
        if (keys.Count == 0)
        {
            into.Add(ClaimNode.Nothing);
            return;
        }
        into.Add(new ClaimNode(ClaimOp.Unit, default, test, select, keys.Count + 1));
        foreach (var key in keys) into.Add(ClaimNode.Leaf(key, test));
    }
}

/// <summary>What a node of a claim program (<see cref="InputSource.CompileClaim"/>) is.</summary>
internal enum ClaimOp : byte
{
    /// <summary>Claims nothing.</summary>
    Nothing,
    /// <summary>One channel (<see cref="ClaimNode.Key"/>), while <see cref="ClaimNode.Test"/> holds; on any device, the device <see cref="ClaimNode.Select"/> takes.</summary>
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

/// <summary>Which device or finger an input on any device takes, as its reading does.</summary>
internal enum ClaimSelect : byte
{
    /// <summary>The device whose reading is strongest; of equals, the one that became active first.</summary>
    Strongest,
    /// <summary>Every device that gives input (the reading sums them: touch drags).</summary>
    Every,
    /// <summary>The device the reading follows while it has input, else the first that has (poses, rays).</summary>
    Followed,
    /// <summary>The finger followed while it is down, else the first finger down (contacts).</summary>
    FirstFinger,
    /// <summary>The finger followed while it is down, else the last finger down (contacts with <see cref="ContactSelection.Latest"/>).</summary>
    LatestFinger,
    /// <summary>The lowest-numbered finger down (touch positions).</summary>
    LowestFinger,
}

/// <summary>A node of a claim program, in prefix order; <see cref="Size"/> counts it and the nodes of its parts.</summary>
internal readonly record struct ClaimNode(ClaimOp Op, SourceKey Key, ClaimTest Test, ClaimSelect Select, int Size)
{
    public static readonly ClaimNode Nothing = new(ClaimOp.Nothing, default, ClaimTest.InUse, ClaimSelect.Strongest, 1);

    public static ClaimNode Leaf(in SourceKey key, ClaimTest test) => new(ClaimOp.Leaf, key, test, ClaimSelect.Strongest, 1);

    /// <summary>Whether the node reads a channel on any device or finger and takes one of them.</summary>
    public bool SelectsDevice => Key.IsPerDevice && Key.Device == SourceKey.AnyDevice && Select != ClaimSelect.Every;
}
