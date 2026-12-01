#if TOOLS
using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// An action's type, as two pickers in the mapping and action inspectors: <b>Action type</b> — Button (on or off),
/// Value (a value that changes) or Pass-through (every input event on its own) — and <b>Control type</b>, the shape of
/// the value (Axis1D, Axis2D, Quaternion, Pose3D…). Both write what the action already stores: a button is the Digital
/// value kind, pass-through is the Pass-through evaluation, and the control type is the value kind.
/// </summary>
public partial class EnhancedInputDock
{
    private enum ActionType { Button, Value, PassThrough }

    private static ActionType TypeOf(EnhancedInputAction action)
        => action.Evaluation == ActionEvaluation.PassThrough ? ActionType.PassThrough
            : action.ValueKind == ActionValueKind.Digital ? ActionType.Button : ActionType.Value;

    /// <summary>An action's type in a few words: "Button", "Value · Axis2D", "Pass-through · Axis2D".</summary>
    private static string TypeText(EnhancedInputAction action) => TypeOf(action) switch
    {
        ActionType.Button => "Button",
        ActionType.Value => $"Value · {action.ValueKind}",
        _ => $"Pass-through · {action.ValueKind}",
    };

    /// <summary>The Action type and Control type pickers for the action <paramref name="action"/> returns.</summary>
    private (OptionButton Type, OptionButton Control) BuildTypePickers(Func<EnhancedInputAction> action)
    {
        const string forAll = "\nThis changes the action itself, for all its mappings.";
        var type = new OptionButton { FitToLongestItem = false, TooltipText = "What the action reports." + forAll };
        type.AddItem("Button", (int)ActionType.Button);
        type.SetItemTooltip(type.GetItemIndex((int)ActionType.Button), "On or off: presses and releases (the Digital control type).");
        type.AddItem("Value", (int)ActionType.Value);
        type.SetItemTooltip(type.GetItemIndex((int)ActionType.Value),
            "A value that changes (an axis, a direction, a rotation, a pose…): choose its shape in Control type. When several inputs move it at once, the strongest wins.");
        type.AddItem("Pass-through", (int)ActionType.PassThrough);
        type.SetItemTooltip(type.GetItemIndex((int)ActionType.PassThrough),
            "Every input event of every mapping on its own, with that mapping's value, not only the strongest: for drawing, multi-touch and rhythm input.");
        var control = new OptionButton { FitToLongestItem = false, TooltipText = "The shape of the action's value." + forAll };
        ValueKindProperty.Fill(control);   // grouped: discrete, numerical, rotation, spatial, contact, tracking
        type.ItemSelected += index =>
        {
            if (!_updatingDetail) SetActionType(action(), (ActionType)type.GetItemId((int)index));
        };
        control.ItemSelected += index =>
        {
            if (!_updatingDetail) SetControlType(action(), (ActionValueKind)control.GetItemId((int)index));
        };
        return (type, control);
    }

    /// <summary>Shows an action's type in its pickers (disabled without an action).</summary>
    private static void ShowTypes(OptionButton type, OptionButton control, EnhancedInputAction action)
    {
        type.Disabled = control.Disabled = action == null;
        if (action == null) return;
        var kind = TypeOf(action);
        type.Selected = type.GetItemIndex((int)kind);
        control.Selected = control.GetItemIndex((int)action.ValueKind);
        // A button is on or off; a value is anything else (Digital would make it a button).
        control.Disabled = kind == ActionType.Button;
        control.SetItemDisabled(control.GetItemIndex((int)ActionValueKind.Digital), kind == ActionType.Value);
    }

    /// <summary>
    /// Button makes the value Digital; Value gives a button the Axis1D shape; both leave pass-through, and a button leaves
    /// the Tracked evaluation too (a tracked action fires while tracked, not on presses). Pass-through keeps the shape.
    /// One undo step either way.
    /// </summary>
    private void SetActionType(EnhancedInputAction action, ActionType type)
    {
        if (action == null || TypeOf(action) == type) return;
        var changes = new List<(StringName Property, Variant Value)>();
        bool passThrough = action.Evaluation == ActionEvaluation.PassThrough;
        bool tracked = action.Evaluation == ActionEvaluation.Tracked;
        switch (type)
        {
            case ActionType.Button:
                if (action.ValueKind != ActionValueKind.Digital) changes.Add((EnhancedInputAction.PropertyName.ValueKind, (int)ActionValueKind.Digital));
                if (passThrough || tracked) changes.Add((EnhancedInputAction.PropertyName.Evaluation, (int)ActionEvaluation.Continuous));
                break;
            case ActionType.Value:
                bool wasButton = action.ValueKind == ActionValueKind.Digital;
                if (wasButton) changes.Add((EnhancedInputAction.PropertyName.ValueKind, (int)ActionValueKind.Axis1D));
                if (passThrough || (wasButton && tracked)) changes.Add((EnhancedInputAction.PropertyName.Evaluation, (int)ActionEvaluation.Continuous));
                break;
            case ActionType.PassThrough:
                changes.Add((EnhancedInputAction.PropertyName.Evaluation, (int)ActionEvaluation.PassThrough));
                break;
        }
        ChangeAction($"Set {action.Name} action type", action, changes);
    }

    private void SetControlType(EnhancedInputAction action, ActionValueKind kind)
    {
        if (action == null || kind == action.ValueKind) return;
        ChangeAction($"Set {action.Name} control type", action, EnhancedInputAction.PropertyName.ValueKind, (int)kind);
    }
}
#endif
