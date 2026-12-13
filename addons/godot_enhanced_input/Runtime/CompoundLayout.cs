using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// One part of a compound input: an input pushing one way along an axis (<c>−X</c>, <c>+Y</c>, <c>−Pitch</c>), or
/// one field of a pose or a ray (<c>Position</c>, <c>Direction</c>). See <see cref="CompoundLayout"/>.
/// </summary>
public sealed class CompoundSlot
{
    internal CompoundSlot(string label, string direction, int axis, int sign, int stored, params ActionValueKind[] kinds)
    {
        Label = label;
        Direction = direction;
        Axis = axis;
        Sign = sign;
        Stored = stored;
        Kinds = kinds;
    }

    /// <summary>A short label: "−X", "+Y", "−Pitch", "Position".</summary>
    public string Label { get; }

    /// <summary>Where it pushes, in a word or two ("left", "forward", "turn right"), or empty.</summary>
    public string Direction { get; }

    /// <summary>The axis an axis part moves (0 X, 1 Y, 2 Z, 3 W); for a field of a pose or ray, the field's number.</summary>
    public int Axis { get; }

    /// <summary>−1 or +1 for an axis part; 0 for a field of a pose or ray.</summary>
    public int Sign { get; }

    /// <summary>Where the composite keeps it among its parts (an Axis2D composite keeps up, down, left, right).</summary>
    public int Stored { get; }

    /// <summary>What an input here can give: on or off and one axis for an axis part; a position, a rotation… for a field.</summary>
    public IReadOnlyList<ActionValueKind> Kinds { get; }

    /// <summary>True for an input pushing one way along an axis; false for a field of a pose or ray.</summary>
    public bool IsAxisPart => Sign != 0;

    /// <summary>The label and its direction, for sentences: "−X (left)", "+W", "Position".</summary>
    public string Name => Direction.Length == 0 ? Label : $"{Label} ({Direction})";

    /// <summary>Whether a control of the input list can fill this part: one control (not a set or composite) of a fitting kind.</summary>
    public bool CanTake(InputControlEntry entry)
    {
        if (entry == null || !entry.IsSingle) return false;
        foreach (var kind in Kinds)
            if (kind == entry.Kind) return true;
        return false;
    }

    /// <inheritdoc/>
    public override string ToString() => Name;
}

/// <summary>
/// The parts an input is built from for a value of some shape: two for one axis (−X, +X), four for two axes, six for
/// three, eight for four; six for a rotation (pitch, yaw and roll, each way); a pose's position, orientation and
/// velocities; a ray's origin and direction. <see cref="For(ActionValueKind)"/> gives the layout of an action's
/// control type, <see cref="Of(InputSource)"/> the layout of a compound input; <see cref="Place"/> puts an input's
/// parts in a layout's slots, and <see cref="Build"/> makes the input from them. For editors and rebinding menus.
/// </summary>
public sealed class CompoundLayout
{
    private CompoundLayout(CompositeMode mode, bool eulerForQuaternion, params CompoundSlot[] slots)
    {
        Mode = mode;
        NeedsEulerToQuaternion = eulerForQuaternion;
        Slots = slots;
    }

    /// <summary>How the composite built from these parts combines them.</summary>
    public CompositeMode Mode { get; }

    /// <summary>The parts, in the order they are shown and chosen (axis by axis, negative first).</summary>
    public IReadOnlyList<CompoundSlot> Slots { get; }

    /// <summary>True for parts that push along axes; false for the fields of a pose or ray.</summary>
    public bool IsAxes => Mode is CompositeMode.Axis1D or CompositeMode.Axis2D or CompositeMode.Axis3D or CompositeMode.Axis4D;

    /// <summary>
    /// True for a quaternion action's parts: they give Euler angles (pitch, yaw, roll), which a
    /// <see cref="RotationConvertModifier"/> (<see cref="RotationConversion.EulerToQuaternion"/>) turns into the rotation.
    /// </summary>
    public bool NeedsEulerToQuaternion { get; }

    private static readonly ActionValueKind[] Pushes = { ActionValueKind.Digital, ActionValueKind.Axis1D };
    private static readonly ActionValueKind[] Positions = { ActionValueKind.Axis3D, ActionValueKind.Axis2D };
    private static readonly ActionValueKind[] Rotations = { ActionValueKind.Quaternion, ActionValueKind.Euler };

    private static CompoundSlot Push(string label, string direction, int axis, int sign, int stored)
        => new(label, direction, axis, sign, stored, Pushes);

    private static CompoundSlot[] Axes(int count, string[] directions)
    {
        const string names = "XYZW";
        var slots = new CompoundSlot[count * 2];
        for (int axis = 0; axis < count; axis++)
            for (int side = 0; side < 2; side++)
            {
                int i = axis * 2 + side;
                slots[i] = Push($"{(side == 0 ? "−" : "+")}{names[axis]}", directions?[i] ?? string.Empty, axis, side == 0 ? -1 : 1, i);
            }
        return slots;
    }

    private static readonly CompoundLayout Axis1DLayout = new(CompositeMode.Axis1D, false, Axes(1, null));

    // Shown left, right, up, down; an Axis2D composite keeps up, down, left, right (Godot's screen: up is −Y).
    private static readonly CompoundLayout Axis2DLayout = new(CompositeMode.Axis2D, false,
        Push("−X", "left", 0, -1, 2), Push("+X", "right", 0, 1, 3), Push("−Y", "up", 1, -1, 0), Push("+Y", "down", 1, 1, 1));

    // Godot's 3D convention: +Y is up and −Z forward.
    private static readonly CompoundLayout Axis3DLayout = new(CompositeMode.Axis3D, false,
        Axes(3, new[] { "left", "right", "down", "up", "forward", "back" }));

    private static readonly CompoundLayout Axis4DLayout = new(CompositeMode.Axis4D, false, Axes(4, null));

    // Euler angles (X pitch, Y yaw, Z roll): a positive pitch looks up, a positive yaw turns left, a positive roll leans left.
    private static CompoundSlot[] RotationSlots() => new[]
    {
        Push("−Pitch", "look down", 0, -1, 0), Push("+Pitch", "look up", 0, 1, 1),
        Push("−Yaw", "turn right", 1, -1, 2), Push("+Yaw", "turn left", 1, 1, 3),
        Push("−Roll", "lean right", 2, -1, 4), Push("+Roll", "lean left", 2, 1, 5),
    };

    private static readonly CompoundLayout EulerLayout = new(CompositeMode.Axis3D, false, RotationSlots());
    private static readonly CompoundLayout QuaternionLayout = new(CompositeMode.Axis3D, true, RotationSlots());

    private static readonly CompoundLayout PoseLayout = new(CompositeMode.Pose, false,
        new CompoundSlot("Position", string.Empty, 0, 0, 0, Positions),
        new CompoundSlot("Orientation", string.Empty, 1, 0, 1, Rotations),
        new CompoundSlot("Velocity", string.Empty, 2, 0, 2, Positions),
        new CompoundSlot("Angular velocity", string.Empty, 3, 0, 3, ActionValueKind.Axis3D));

    private static readonly CompoundLayout Pose2DLayout = new(CompositeMode.Pose2D, false,
        new CompoundSlot("Position", string.Empty, 0, 0, 0, ActionValueKind.Axis2D, ActionValueKind.Axis3D),
        new CompoundSlot("Heading", string.Empty, 1, 0, 1, ActionValueKind.Axis1D),
        new CompoundSlot("Velocity", string.Empty, 2, 0, 2, ActionValueKind.Axis2D, ActionValueKind.Axis3D),
        new CompoundSlot("Angular velocity", string.Empty, 3, 0, 3, ActionValueKind.Axis1D));

    private static readonly CompoundLayout RayLayout = new(CompositeMode.Ray, false,
        new CompoundSlot("Origin", "or a pointer, for its ray through the camera", 0, 0, 0, Positions),
        new CompoundSlot("Direction", string.Empty, 1, 0, 1, ActionValueKind.Axis3D, ActionValueKind.Quaternion));

    /// <summary>
    /// The parts an action of this control type is built from: −X, +X for Axis1D up to −W, +W for Axis4D; pitch, yaw
    /// and roll for Euler and Quaternion; a pose's or a ray's fields. Null for the kinds one input gives whole (Digital,
    /// Integer, Enum, contacts, pens, skeletons, custom values).
    /// </summary>
    public static CompoundLayout For(ActionValueKind kind) => kind switch
    {
        ActionValueKind.Axis1D => Axis1DLayout,
        ActionValueKind.Axis2D => Axis2DLayout,
        ActionValueKind.Axis3D => Axis3DLayout,
        ActionValueKind.Axis4D => Axis4DLayout,
        ActionValueKind.Euler => EulerLayout,
        ActionValueKind.Quaternion => QuaternionLayout,
        ActionValueKind.Pose2D => Pose2DLayout,
        ActionValueKind.Pose3D => PoseLayout,
        ActionValueKind.Ray3D => RayLayout,
        _ => null,
    };

    /// <summary>The parts of a composite of this mode (null for <see cref="CompositeMode.WithModifiers"/> and <see cref="CompositeMode.AnyOf"/>).</summary>
    public static CompoundLayout ForMode(CompositeMode mode) => mode switch
    {
        CompositeMode.Axis1D => Axis1DLayout,
        CompositeMode.Axis2D => Axis2DLayout,
        CompositeMode.Axis3D => Axis3DLayout,
        CompositeMode.Axis4D => Axis4DLayout,
        CompositeMode.Pose => PoseLayout,
        CompositeMode.Pose2D => Pose2DLayout,
        CompositeMode.Ray => RayLayout,
        _ => null,
    };

    /// <summary>The layout of a compound input (a set of keys, an axis composite, a pose or a ray), or null for any other input.</summary>
    public static CompoundLayout Of(InputSource source) => source?.Kind switch
    {
        SourceKind.KeyAxis1D => Axis1DLayout,
        SourceKind.KeyAxis2D => Axis2DLayout,
        SourceKind.Composite => ForMode(source.CompositeMode),
        _ => null,
    };

    /// <summary>
    /// The parts of <paramref name="source"/> in this layout's slots, in slot order (null where it has none): the
    /// same axis and direction for axis parts (keys:a/d fills −X and +X of a 2D layout), the same field for poses and
    /// rays. <paramref name="left"/> counts the parts with no slot here (the Z parts of a 3D input in a 2D layout).
    /// Any input that is not compound fills nothing.
    /// </summary>
    public InputSource[] Place(InputSource source, out int left)
    {
        var placed = new InputSource[Slots.Count];
        left = 0;
        var own = Of(source);
        if (own == null) return placed;
        var parts = source.GetParts();
        foreach (var slot in own.Slots)
        {
            var part = slot.Stored < parts.Count ? parts[slot.Stored] : null;
            if (part == null || part.Kind == SourceKind.None) continue;
            int at = MatchOf(own, slot);
            if (at < 0) left++;
            else placed[at] = part;
        }
        return placed;
    }

    // The slot here for a part of another layout: the same axis and direction, or the same field of a pose (2D or 3D) or ray.
    private int MatchOf(CompoundLayout other, CompoundSlot slot)
    {
        bool sameFamily = IsAxes ? other.IsAxes
            : Mode == other.Mode || (Mode is CompositeMode.Pose or CompositeMode.Pose2D && other.Mode is CompositeMode.Pose or CompositeMode.Pose2D);
        if (!sameFamily) return -1;
        for (int i = 0; i < Slots.Count; i++)
            if (Slots[i].Axis == slot.Axis && Slots[i].Sign == slot.Sign) return i;
        return -1;
    }

    /// <summary>
    /// The input made of these parts, in slot order (null or <see cref="InputSource.Nothing"/>: not set): plain keys
    /// on one or two axes stay a set of keys (<c>keys:w/s/a/d</c>), anything else becomes the composite
    /// (<c>axis3d(…)</c>, <c>pose(…)</c>). The opposing-input rules and <see cref="InputSource.AllowMixedDevices"/> are
    /// kept from <paramref name="previous"/>. No part at all gives <see cref="InputSource.Nothing"/>.
    /// </summary>
    public InputSource Build(IReadOnlyList<InputSource> parts, InputSource previous = null)
    {
        var stored = new InputSource[Slots.Count];
        bool any = false;
        for (int i = 0; i < Slots.Count; i++)
        {
            var part = parts != null && i < parts.Count ? parts[i] : null;
            bool set = part != null && part.Kind != SourceKind.None;
            any |= set;
            stored[Slots[i].Stored] = set ? (InputSource)part.Duplicate(true) : InputSource.Nothing();
        }
        if (!any) return InputSource.Nothing();

        InputSource result;
        if (Mode is CompositeMode.Axis1D or CompositeMode.Axis2D && Array.TrueForAll(stored, IsPlainKey))
            result = Mode == CompositeMode.Axis1D
                ? InputSource.ForKeyAxis1D(positive: stored[1].Key, negative: stored[0].Key)
                : InputSource.ForKeyAxis2D(stored[0].Key, stored[1].Key, stored[2].Key, stored[3].Key);
        else if (IsAxes)
            result = InputSource.Composite(Mode, stored);
        else
        {
            // A pose or ray lists its fields up to the last one set (a ray of one pointer position is the pointer's ray).
            int count = stored.Length;
            while (count > 1 && stored[count - 1].Kind == SourceKind.None) count--;
            // pose(@xr:aim/*) alone reads as every field of the backend pose: a single backend control keeps a second field.
            if (count == 1 && stored[0].Kind == SourceKind.DeviceControl) count = 2;
            result = InputSource.Composite(Mode, stored[..count]);
        }
        if (previous != null)
        {
            result.Opposing = previous.Opposing;
            result.OpposingVertical = previous.OpposingVertical;
            result.AllowMixedDevices = previous.AllowMixedDevices;
        }
        return result;
    }

    private static bool IsPlainKey(InputSource part)
        => part.Kind == SourceKind.Key && part.KeyMatch == KeyMatch.Physical && part.KeySide == KeyLocation.Unspecified;
}
