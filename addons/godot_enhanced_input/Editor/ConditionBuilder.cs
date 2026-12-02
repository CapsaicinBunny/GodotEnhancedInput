#if TOOLS
using System;
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Conditions as rows instead of nested inspectors: each condition one row (its kind, what it checks, Not, remove) with
/// its settings under it; All of / Any of as indented groups with their own add buttons; "+ And" and "+ Or" wrap what is
/// there in a group. Every change is a property set with undo, on the same <see cref="InputCondition"/> resources.
/// </summary>
[ExcludeFromCodeCoverage]
internal static class ConditionBuilder
{
    /// <summary>The builder for <paramref name="owner"/>'s condition property <paramref name="property"/>.</summary>
    public static Control Build(GodotObject owner, string property, FormContext context)
    {
        var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var root = owner.Get(property).AsGodotObject() as InputCondition;
        if (ConditionGraph.FindCycle(root) is { } cycle)
        {
            // A condition inside itself (made by hand in a file): drawing it would never end, and it never holds.
            var warning = new Label
            {
                Text = $"This condition holds itself ({ConditionGraph.Describe(cycle)}), so it never holds.",
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
            };
            warning.AddThemeColorOverride("font_color", context.Ui?.Error ?? Colors.IndianRed);
            box.AddChild(warning);
            box.AddChild(SmallButton("Remove condition", "Clear it, then build it again", () => Set(context, owner, property, (InputCondition)null)));
            return box;
        }
        Render(box, root, value => Set(context, owner, property, value), context, 0, isRoot: true);
        return box;
    }

    private static void Set(FormContext context, GodotObject owner, string property, InputCondition value)
    {
        context.Set?.Invoke(owner, property, value, value == null ? "Remove condition" : "Change condition");
        context.Changed?.Invoke();
    }

    private static Color Accent(FormContext context) => context.Ui?.Condition ?? new Color(0.74f, 0.62f, 1f);

    private static string NameOf(Type type)
    {
        string name = BindingEditing.ShortName(type);
        return System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z0-9])(?=[A-Z])", " ");
    }

    private static Button SmallButton(string text, string tip, Action pressed)
    {
        var button = new Button { Text = text, Flat = true, TooltipText = tip, FocusMode = Control.FocusModeEnum.None };
        button.Pressed += pressed;
        return button;
    }

    private static void Pick(FormContext context, Control anchor, Action<InputCondition> made)
        => context.OpenTypeList?.Invoke(anchor, typeof(InputCondition), type => made((InputCondition)Activator.CreateInstance(type)));

    // One condition (or none) at a place: replace sets what is at that place.
    private static void Render(VBoxContainer into, InputCondition condition, Action<InputCondition> replace, FormContext context, int depth, bool isRoot = false)
    {
        if (condition == null)
        {
            var empty = new HBoxContainer();
            empty.AddChild(new Label { Text = isRoot ? "Always (no condition)" : "(empty)", Modulate = new Color(1, 1, 1, 0.6f) });
            Button add = null;
            add = SmallButton("+ Condition…", "Pick a condition", () => Pick(context, add, replace));
            empty.AddChild(add);
            into.AddChild(empty);
            return;
        }

        switch (condition)
        {
            case AllOfCondition or AnyOfCondition:
                RenderGroup(into, condition, replace, context, depth);
                break;
            case NotCondition not:
            {
                var head = Header(context, "Not", "Holds while the condition under it does not", depth);
                head.AddChild(SmallButton("Unwrap", "Keep the condition, without Not", () => replace(not.Condition)));
                head.AddChild(SmallButton("✕", "Remove", () => replace(null)));
                into.AddChild(head);
                var inner = Indented(into, depth);
                Render(inner, not.Condition, value => Set(context, not, nameof(NotCondition.Condition), value), context, depth + 1);
                break;
            }
            default:
                RenderLeaf(into, condition, replace, context, depth);
                break;
        }

        if (isRoot)
        {
            // Add next to what is there: both must hold, or either may.
            var more = new HBoxContainer();
            Button and = null, or = null;
            and = SmallButton("+ And…", "Add a condition that must hold too", () => Pick(context, and, added => AddBeside<AllOfCondition>(context, condition, added, replace)));
            or = SmallButton("+ Or…", "Add a condition that may hold instead", () => Pick(context, or, added => AddBeside<AnyOfCondition>(context, condition, added, replace)));
            more.AddChild(and);
            more.AddChild(or);
            into.AddChild(more);
        }
    }

    // Adds next to a condition: into the group that is already there when it is that kind (with undo), else a new group.
    private static void AddBeside<TGroup>(FormContext context, InputCondition existing, InputCondition added, Action<InputCondition> replace)
        where TGroup : InputCondition, new()
    {
        if (existing is TGroup)
        {
            var list = existing.Get("Conditions").AsGodotArray<InputCondition>();
            Set(context, existing, "Conditions", new Godot.Collections.Array<InputCondition>(list) { added });
            return;
        }
        var group = new TGroup();
        group.Set("Conditions", new Godot.Collections.Array<InputCondition> { existing, added });
        replace(group);
    }

    private static HBoxContainer Header(FormContext context, string title, string tip, int depth)
    {
        var row = new HBoxContainer();
        var name = new Label { Text = title, TooltipText = tip, MouseFilter = Control.MouseFilterEnum.Pass };
        name.AddThemeColorOverride("font_color", Accent(context));
        row.AddChild(name);
        return row;
    }

    private static VBoxContainer Indented(VBoxContainer into, int depth)
    {
        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 14);
        var inner = new VBoxContainer();
        margin.AddChild(inner);
        into.AddChild(margin);
        return inner;
    }

    private static void RenderGroup(VBoxContainer into, InputCondition group, Action<InputCondition> replace, FormContext context, int depth)
    {
        bool all = group is AllOfCondition;
        var list = group.Get("Conditions").AsGodotArray<InputCondition>();
        var head = new HBoxContainer();
        var kind = new OptionButton { FitToLongestItem = false, TooltipText = "All of: every one must hold. Any of: one is enough." };
        kind.AddItem("All of");
        kind.AddItem("Any of");
        kind.Selected = all ? 0 : 1;
        kind.ItemSelected += index =>
        {
            InputCondition other = index == 0 ? new AllOfCondition() : new AnyOfCondition();
            other.Set("Conditions", new Godot.Collections.Array<InputCondition>(list));
            replace(other);
        };
        head.AddChild(kind);
        head.AddChild(SmallButton("Not", "Hold when this group does not", () => replace(NotCondition.Of(group))));
        head.AddChild(SmallButton("✕", "Remove the group", () => replace(null)));
        into.AddChild(head);

        var inner = Indented(into, depth);
        for (int i = 0; i < list.Count; i++)
        {
            int index = i;
            Render(inner, list[i], value =>
            {
                var copy = new Godot.Collections.Array<InputCondition>(list);
                if (value == null) copy.RemoveAt(index);
                else copy[index] = value;
                Set(context, group, "Conditions", copy);
            }, context, depth + 1);
        }
        var add = new HBoxContainer();
        Button condition = null;
        condition = SmallButton("+ Condition…", "Add a condition to this group", () => Pick(context, condition, made =>
            Set(context, group, "Conditions", new Godot.Collections.Array<InputCondition>(list) { made })));
        add.AddChild(condition);
        add.AddChild(SmallButton("+ Group", "Add a nested Any of group", () =>
            Set(context, group, "Conditions", new Godot.Collections.Array<InputCondition>(list) { all ? new AnyOfCondition() : new AllOfCondition() })));
        inner.AddChild(add);
    }

    private static void Set(FormContext context, GodotObject owner, string property, Godot.Collections.Array<InputCondition> value)
    {
        context.Set?.Invoke(owner, property, value, "Change conditions");
        context.Changed?.Invoke();
    }

    private static void RenderLeaf(VBoxContainer into, InputCondition condition, Action<InputCondition> replace, FormContext context, int depth)
    {
        var head = new HBoxContainer();
        Button kind = null;
        kind = new Button { Text = NameOf(condition.GetType()), Flat = true, TooltipText = "Change the kind of condition" };
        kind.AddThemeColorOverride("font_color", Accent(context));
        kind.Pressed += () => Pick(context, kind, replace);
        head.AddChild(kind);
        head.AddChild(new Label { Text = condition.Describe(), ClipText = true, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Modulate = new Color(1, 1, 1, 0.7f), TooltipText = condition.Describe(), MouseFilter = Control.MouseFilterEnum.Pass });
        head.AddChild(SmallButton("Not", "Hold when this does not", () => replace(NotCondition.Of(condition))));
        head.AddChild(SmallButton("✕", "Remove", () => replace(null)));
        into.AddChild(head);
        var form = PropertyForm.Build(condition, context);
        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 14);
        margin.AddChild(form);
        into.AddChild(margin);
        if (condition is RuleCondition { Error: { } error })
        {
            var warning = new Label { Text = error, AutowrapMode = TextServer.AutowrapMode.WordSmart };
            warning.AddThemeColorOverride("font_color", new Color(1f, 0.47f, 0.42f));
            into.AddChild(warning);
        }
    }
}
#endif
