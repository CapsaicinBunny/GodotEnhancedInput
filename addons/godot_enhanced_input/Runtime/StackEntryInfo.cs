using System;
using System.Collections.Generic;

namespace GodotEnhancedInput;

/// <summary>
/// What a modifier, trigger or condition type is for, for lists that add one: its category ("Deadzones and calibration",
/// "Timing") and a line saying what it does. The project's own types are in <see cref="OwnCategory"/>, without a line.
/// </summary>
public static class StackEntryInfo
{
    /// <summary>The category of modifiers and triggers that are not the plugin's own.</summary>
    public const string OwnCategory = "Your own";

    /// <summary>The modifier categories, in the order lists show them.</summary>
    public static IReadOnlyList<string> ModifierCategories { get; } = new[]
    {
        "Deadzones and calibration", "Response curves", "Scale and sensitivity", "Smoothing", "Axes and space",
        "Position and movement", "Rotation", "Other actions and logic", OwnCategory,
    };

    /// <summary>The trigger categories, in the order lists show them.</summary>
    public static IReadOnlyList<string> TriggerCategories { get; } = new[]
    {
        "Press and release", "Timing", "Other actions and conditions", "Motion and pointing", OwnCategory,
    };

    /// <summary>The condition categories, in the order lists show them.</summary>
    public static IReadOnlyList<string> ConditionCategories { get; } = new[]
    {
        "Other actions", "Player", "Rules and code", "Combine", OwnCategory,
    };

    /// <summary>The sequence step categories, in the order lists show them.</summary>
    public static IReadOnlyList<string> SequenceNodeCategories { get; } = new[]
    {
        "Inputs", "Motion", "Timing", "Logic", "Events", OwnCategory,
    };

    /// <summary>The categories of the types that derive from <paramref name="baseType"/> (modifiers, triggers, conditions), or null.</summary>
    public static IReadOnlyList<string> CategoriesFor(Type baseType)
    {
        if (baseType == null) return null;
        if (typeof(InputModifier).IsAssignableFrom(baseType)) return ModifierCategories;
        if (typeof(InputTrigger).IsAssignableFrom(baseType)) return TriggerCategories;
        if (typeof(InputCondition).IsAssignableFrom(baseType)) return ConditionCategories;
        if (typeof(SequenceNode).IsAssignableFrom(baseType)) return SequenceNodeCategories;
        return null;
    }

    private static readonly Dictionary<string, (string Category, string Summary)> Known = new()
    {
        // Modifiers
        [nameof(DeadzoneModifier)] = ("Deadzones and calibration", "Ignores small values and rescales the rest; can learn a drifting stick's rest point."),
        [nameof(AdaptiveDeadzoneModifier)] = ("Deadzones and calibration", "A radial deadzone that learns where a drifting stick rests."),
        [nameof(AntiDeadzoneModifier)] = ("Deadzones and calibration", "Lifts small values, to cancel a deadzone applied later."),
        [nameof(CalibrationModifier)] = ("Deadzones and calibration", "Corrects an axis that does not read −1…1 around its centre."),
        [nameof(GyroCalibrationModifier)] = ("Deadzones and calibration", "Removes gyroscope drift while the device is still."),
        [nameof(HysteresisModifier)] = ("Deadzones and calibration", "Holds the output until the input moves past a band: no jitter."),
        [nameof(ExponentCurveModifier)] = ("Response curves", "Bends each component with a power curve."),
        [nameof(CurveModifier)] = ("Response curves", "A response curve per component or on the length: drawn (Bezier, pieces) or a power curve."),
        [nameof(RemapModifier)] = ("Response curves", "Maps each component from one range to another."),
        [nameof(ClampModifier)] = ("Response curves", "Keeps each component between a lowest and a highest value."),
        [nameof(QuantizeModifier)] = ("Response curves", "Snaps to steps or to a few directions (only near them, if set), or keeps the strongest axis."),
        [nameof(NormalizeModifier)] = ("Response curves", "Scales to length 1 (diagonals not faster), or turns a round stick gate square or back."),
        [nameof(ScaleModifier)] = ("Scale and sensitivity", "Multiplies each component; can also scale by screen DPI, camera FOV or delta time."),
        [nameof(NegateModifier)] = ("Scale and sensitivity", "Flips the sign of chosen components: invert X or Y (inverts a rotation)."),
        [nameof(SensitivityModifier)] = ("Scale and sensitivity", "Scales by the player's sensitivity setting; can invert X or Y."),
        [nameof(AccelerationModifier)] = ("Scale and sensitivity", "Faster movement amplified more, or turning speeds up while a stick is held at its edge."),
        [nameof(DpiScaleModifier)] = ("Scale and sensitivity", "Pointer motion the same on any screen density."),
        [nameof(FovScaleModifier)] = ("Scale and sensitivity", "Scales by the camera's field of view, so zoomed aiming feels the same."),
        [nameof(DeltaTimeScaleModifier)] = ("Scale and sensitivity", "Multiplies by delta time: a rate into an amount per tick."),
        [nameof(SmoothingModifier)] = ("Smoothing", "Average, median, low-pass, rate limit, high-pass or adaptive (1€); rotations too; can predict."),
        [nameof(SpringDamperModifier)] = ("Smoothing", "Follows the input like a mass on a spring."),
        [nameof(SwizzleModifier)] = ("Axes and space", "Reorders or swaps the axes (puts a key's X on Y)."),
        [nameof(WorldAxesModifier)] = ("Axes and space", "Places a 2D input on a 3D plane (the ground, or upright)."),
        [nameof(ViewRelativeModifier)] = ("Axes and space", "Turns a direction with the camera or a node: forward is away from it."),
        [nameof(FieldMaskModifier)] = ("Axes and space", "Drops fields of a pose, ray, touch or pen sample (rotation, pressure…)."),
        [nameof(CombineModifier)] = ("Other actions and logic", "With another action: scaled, offset, blended, the stronger, gated or blocked."),
        [nameof(BranchModifier)] = ("Other actions and logic", "Runs a chain by a condition or an option (one per case), or blends two by a weight."),
        [nameof(LatchModifier)] = ("Other actions and logic", "Keeps the last non-zero value, the recent peak, or a sample while held."),
        [nameof(PointerSpaceModifier)] = ("Axes and space", "A pointer position in another space: normalized, a rect, the 2D world."),
        [nameof(IntegrateModifier)] = ("Position and movement", "Relative to absolute: adds the value up into a position."),
        [nameof(DifferentiateModifier)] = ("Position and movement", "Absolute to relative: how much the value changed since the last tick."),
        [nameof(RotationConvertModifier)] = ("Rotation", "Converts between Euler angles, quaternions and rotation vectors."),
        [nameof(RotationOffsetModifier)] = ("Rotation", "Turns a rotation by a fixed offset (a grip angle, recentring)."),
        [nameof(RotationSmoothingModifier)] = ("Rotation", "Smooths a rotation along the shortest arc."),

        // Triggers
        [nameof(DownTrigger)] = ("Press and release", "While actuated."),
        [nameof(PressedTrigger)] = ("Press and release", "Once, when pressed."),
        [nameof(ReleasedTrigger)] = ("Press and release", "Once, when released."),
        [nameof(ToggleTrigger)] = ("Press and release", "Each press turns it on or off (toggle crouch, toggle aim)."),
        [nameof(HysteresisTrigger)] = ("Press and release", "Like Down, with separate on and off thresholds: no flicker."),
        [nameof(ThresholdTrigger)] = ("Press and release", "When the value crosses a threshold (rising, falling, both), or while it is above: no flicker."),
        [nameof(ChangedTrigger)] = ("Press and release", "Every tick the value changes, its return to zero too."),
        [nameof(HoldTrigger)] = ("Timing", "After being held for a time, once or every tick; or on release, a charge."),
        [nameof(HoldReleaseTrigger)] = ("Timing", "On release, if it was held long enough."),
        [nameof(TapTrigger)] = ("Timing", "On a quick release; a double tap or more; mashing."),
        [nameof(MultiTapTrigger)] = ("Timing", "A double tap, or more."),
        [nameof(PulseTrigger)] = ("Timing", "In pulses while held; with a first delay, repeats like a key in a text field."),
        [nameof(RepeatTrigger)] = ("Timing", "Repeats while held, like a key in a text field."),
        [nameof(BufferTrigger)] = ("Timing", "Keeps a press for a moment, so an early press is not lost."),
        [nameof(CooldownTrigger)] = ("Timing", "Cannot fire again for a while after it fired."),
        [nameof(ConditionTrigger)] = ("Other actions and conditions", "Requires, blocks on or fires by a condition: chords, \"not while aiming\", \"only with a gamepad\"."),
        [nameof(ChordTrigger)] = ("Other actions and conditions", "Only while another action fires (Shift + Space)."),
        [nameof(ChordBlockerTrigger)] = ("Other actions and conditions", "Quiet while another action fires (Space alone, not Shift + Space)."),
        [nameof(SequenceTrigger)] = ("Other actions and conditions", "A macro: a graph of presses, chords, stick motions, waits and events, edited in the Graph tab."),
        [nameof(ComboTrigger)] = ("Other actions and conditions", "A sequence of actions in order, each in its time."),
        [nameof(DirectionTrigger)] = ("Motion and pointing", "While a 2D value points into a sector (up-attack, 8-way)."),
        [nameof(FlickTrigger)] = ("Motion and pointing", "A stick pushed from rest to full travel quickly."),
        [nameof(DistanceTrigger)] = ("Motion and pointing", "Once movement adds up to a distance (drag 20 px first)."),
        [nameof(ReleaseVelocityTrigger)] = ("Motion and pointing", "On release, if it was moving fast (a throw, a fling)."),
        [nameof(DwellTrigger)] = ("Motion and pointing", "Holding still on a spot selects it (eye gaze, head pointers)."),
        [nameof(PredicateTrigger)] = ("Other actions and conditions", "A C# function decides."),

        // Sequence steps
        [nameof(PressNode)] = ("Inputs", "A key, button or action: pressed, let go, or held for a time."),
        [nameof(ChordNode)] = ("Inputs", "Several inputs pressed together, in any order, within a window."),
        [nameof(MotionNode)] = ("Motion", "A stick motion: direction, quarter or half circle, rotation, flick, charge."),
        [nameof(TriggerNode)] = ("Inputs", "Any trigger as a step: hold, tap, double-tap, pulse, threshold, flick…"),
        [nameof(ModifierNode)] = ("Inputs", "A modifier wired into a step's value: a deadzone, an inverted axis, a scale."),
        [nameof(WaitNode)] = ("Timing", "Wait a time before the next step can count."),
        [nameof(ConditionNode)] = ("Logic", "Wait until a condition holds."),
        [nameof(EventNode)] = ("Events", "Raise a named event, fire an action, or play a haptic effect."),
        [nameof(EndNode)] = ("Events", "Done: the macro's action fires."),
        [nameof(StartNode)] = ("Events", "Where the sequence begins."),

        // Conditions
        [nameof(ActionHeldCondition)] = ("Other actions", "Another action's input is held (Aim is held)."),
        [nameof(ActionTriggeredCondition)] = ("Other actions", "Another action is triggered (Sprint activated)."),
        [nameof(ActionEventCondition)] = ("Other actions", "Another action starts, triggers, completes or is canceled at this very step (the moment Block triggers)."),
        [nameof(ActionValueCondition)] = ("Other actions", "Another action's value, or one field of it, is above, below or between levels (Brake above 50 %, touch pressure above 0.75)."),
        [nameof(ActionStatusCondition)] = ("Other actions", "Another action's reading: present, tracked, a pen hovering, a skeleton's joint tracked."),
        [nameof(OptionCondition)] = ("Other actions", "An Enum action has an option (fire mode is burst)."),
        [nameof(TimeCondition)] = ("Other actions", "An action held, triggered or idle for a time (held longer than 500 ms)."),
        [nameof(DeviceCondition)] = ("Player", "The device in use (a controller, a PlayStation controller)."),
        [nameof(ControlSchemeCondition)] = ("Player", "The control scheme or input mode (keyboard and mouse)."),
        [nameof(ContextCondition)] = ("Player", "A mapping context is active (the vehicle context)."),
        [nameof(SettingCondition)] = ("Player", "A player setting or flag (precision mode on)."),
        [nameof(AllOfCondition)] = ("Combine", "Every condition holds."),
        [nameof(AnyOfCondition)] = ("Combine", "At least one condition holds."),
        [nameof(NotCondition)] = ("Combine", "The condition does not hold."),
        [nameof(RuleCondition)] = ("Rules and code", "A logic rule typed as an expression: held(\"aim\") and value(\"brake\") > 0.5."),
        [nameof(PredicateCondition)] = ("Rules and code", "Code decides (C# or a GDScript callable)."),
    };

    /// <summary>The category of a modifier or trigger type; <see cref="OwnCategory"/> for the project's own.</summary>
    public static string CategoryOf(Type type) => IsBuiltIn(type) && Known.TryGetValue(type.Name, out var info) ? info.Category : OwnCategory;

    /// <summary>What a modifier or trigger type does, in a line; empty for the project's own.</summary>
    public static string SummaryOf(Type type) => IsBuiltIn(type) && Known.TryGetValue(type.Name, out var info) ? info.Summary : string.Empty;

    private static bool IsBuiltIn(Type type) => type != null && type.Assembly == typeof(StackEntryInfo).Assembly && type.Namespace == typeof(StackEntryInfo).Namespace;

    /// <summary>
    /// Whether a search text finds a type: every word of it in the type's short name, its line or its category
    /// ("dead", "stick drift", "timing").
    /// </summary>
    public static bool Matches(Type type, string search)
    {
        if (string.IsNullOrWhiteSpace(search)) return true;
        string haystack = $"{BindingEditing.ShortName(type)} {SummaryOf(type)} {CategoryOf(type)}".ToLowerInvariant();
        foreach (var word in search.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (!haystack.Contains(word, StringComparison.Ordinal)) return false;
        return true;
    }
}
