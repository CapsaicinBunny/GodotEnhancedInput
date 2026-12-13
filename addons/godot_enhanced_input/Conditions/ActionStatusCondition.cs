using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>What an <see cref="ActionStatusCondition"/> asks about another action's value.</summary>
public enum ActionStatus
{
    /// <summary>A reading exists: a tracked pose, a contact, a pen in contact or in range, a selected option (numbers: not zero).</summary>
    Present,
    /// <summary>The reading's fields are real (a pose with position or rotation tracked, a ray with a direction).</summary>
    Valid,
    /// <summary>The kind's own actuation: a valid pose or ray, a finger down, a pen touching (numbers: not zero).</summary>
    Actuated,
    /// <summary>Position and rotation are both tracked (poses), or any joint is (skeletons).</summary>
    Tracked,
    /// <summary>The position is tracked (poses).</summary>
    PositionTracked,
    /// <summary>The rotation or heading is tracked (poses).</summary>
    RotationTracked,
    /// <summary>The linear velocity is a real reading (poses, contacts).</summary>
    VelocityTracked,
    /// <summary>A pen hovers within range without touching.</summary>
    Hovering,
    /// <summary>A pen's eraser end is in use.</summary>
    Eraser,
    /// <summary>An Enum action keeps its option while nothing selects it.</summary>
    Latched,
    /// <summary>A skeleton's joint (by name) is tracked.</summary>
    JointTracked,
}

/// <summary>
/// Asks about another action's reading rather than its strength: "pen hovering", "pose rotation tracked", "left hand's
/// index tip tracked". It reads the flags every structured value carries (<see cref="ActionValueFlags"/>) and, for
/// skeletons, a joint's tracking, so one condition covers every kind. Numbers in a field (touch pressure above 0.75, a
/// pose's height) are <see cref="ActionValueCondition"/> with its Field; a finger count is an Integer action bound to
/// Touchscreen/Fingers, compared the same way.
/// </summary>
[Tool]
[BuiltInStage("Other actions", "Another action's reading: present, tracked, a pen hovering, a skeleton's joint tracked.")]
public partial class ActionStatusCondition : InputCondition
{
    [IgnoreMember]
    private ActionStatus _status = ActionStatus.Present;

    /// <summary>The action whose reading is asked about.</summary>
    [Help("The action whose reading is asked about.")]
    [Export] public EnhancedInputAction Action { get; set; }

    /// <summary>What is asked.</summary>
    [Help("What to ask: present, tracked, hovering, a joint tracked…")]
    [Export]
    public ActionStatus Status
    {
        get => _status;
        set { _status = value; NotifyPropertyListChanged(); }
    }

    /// <summary>The joint, by name, for <see cref="ActionStatus.JointTracked"/>.</summary>
    [Help("The joint's name in the skeleton's layout (for Joint Tracked).")]
    [Export] public string Joint { get; set; } = string.Empty;

    /// <summary>A condition asking about an action's reading.</summary>
    public static ActionStatusCondition Of(EnhancedInputAction action, ActionStatus status, string joint = "")
        => new() { Action = action, Status = status, Joint = joint ?? string.Empty };

    /// <inheritdoc/>
    public override bool Evaluate(in ConditionContext context)
    {
        if (ActionConditions.Evaluated(context, Action) is not { } player) return false;
        return Holds(player.GetValue(Action), _status, Joint);
    }

    /// <summary>Whether a value has a status (the joint for <see cref="ActionStatus.JointTracked"/>).</summary>
    internal static bool Holds(in ActionValue value, ActionStatus status, string joint = null) => status switch
    {
        ActionStatus.Present => value.IsPresent,
        ActionStatus.Valid => value.IsValid,
        ActionStatus.Actuated => value.IsNonZero,
        ActionStatus.Tracked => value.Kind == ActionValueKind.Skeleton
            ? value.AsSkeleton() is { IsTracked: true }
            : value.Has(ActionValueFlags.PositionTracked) && value.Has(ActionValueFlags.RotationTracked),
        ActionStatus.PositionTracked => value.Has(ActionValueFlags.PositionTracked),
        ActionStatus.RotationTracked => value.Has(ActionValueFlags.RotationTracked),
        ActionStatus.VelocityTracked => value.Has(ActionValueFlags.LinearVelocityTracked),
        ActionStatus.Hovering => value.Has(ActionValueFlags.Hovering),
        ActionStatus.Eraser => value.Has(ActionValueFlags.Eraser),
        ActionStatus.Latched => value.Has(ActionValueFlags.Latched),
        ActionStatus.JointTracked => !string.IsNullOrEmpty(joint) && value.AsSkeleton() is { } skeleton
            && skeleton.TryGetJoint(joint, out var found) && TrackingStates.IsTracked(found.Tracking),
        _ => false,
    };

    /// <summary>A status by name, as rules spell it ("hovering", "rotation_tracked"); false when there is none.</summary>
    internal static bool TryParse(string name, out ActionStatus status)
        => Enum.TryParse((name ?? string.Empty).Replace("_", string.Empty), ignoreCase: true, out status) && Enum.IsDefined(status);

    /// <summary>Whether a status can ever hold for a kind (the validator warns when it cannot).</summary>
    [IgnoreMember]
    internal static bool AppliesTo(ActionStatus status, ActionValueKind kind) => status switch
    {
        ActionStatus.Present or ActionStatus.Valid or ActionStatus.Actuated => true,
        ActionStatus.Tracked => kind is ActionValueKind.Pose3D or ActionValueKind.Pose2D or ActionValueKind.Skeleton,
        ActionStatus.PositionTracked or ActionStatus.RotationTracked => kind is ActionValueKind.Pose3D or ActionValueKind.Pose2D,
        ActionStatus.VelocityTracked => kind is ActionValueKind.Pose3D or ActionValueKind.Pose2D or ActionValueKind.TouchContact,
        ActionStatus.Hovering or ActionStatus.Eraser => kind == ActionValueKind.PenSample,
        ActionStatus.Latched => kind == ActionValueKind.Enum,
        ActionStatus.JointTracked => kind == ActionValueKind.Skeleton,
        _ => false,
    };

    /// <inheritdoc/>
    public override bool ReadsOtherActions => ActionConditions.Reads(this, Action);

    /// <inheritdoc/>
    public override void CollectActions(List<EnhancedInputAction> into) => ActionConditions.Collect(Action, into);

    /// <inheritdoc/>
    public override string Describe() => $"{NameOf(Action)} {StatusWords}";

    /// <summary>The status in words: "hovering", "rotation tracked", "joint index_tip tracked".</summary>
    [IgnoreMember]
    internal string StatusWords => _status switch
    {
        ActionStatus.PositionTracked => "position tracked",
        ActionStatus.RotationTracked => "rotation tracked",
        ActionStatus.VelocityTracked => "velocity tracked",
        ActionStatus.JointTracked => $"joint {(string.IsNullOrEmpty(Joint) ? "(none)" : Joint)} tracked",
        ActionStatus.Eraser => "erasing",
        _ => _status.ToString().ToLowerInvariant(),
    };

    /// <inheritdoc/>
    public override void _ValidateProperty(Godot.Collections.Dictionary property)
    {
        base._ValidateProperty(property);
        PropertyVisibility.HideIf(property, nameof(Joint), _status != ActionStatus.JointTracked);
    }
}
