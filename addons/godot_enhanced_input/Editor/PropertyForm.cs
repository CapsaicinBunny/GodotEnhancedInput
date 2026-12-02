#if TOOLS
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using Godot;

namespace GodotEnhancedInput;

/// <summary>What a <see cref="PropertyForm"/> or <see cref="ConditionBuilder"/> needs from where it is shown.</summary>
[ExcludeFromCodeCoverage]
internal sealed class FormContext
{
    /// <summary>The dock's widgets and colours.</summary>
    public DockUi Ui;

    /// <summary>The project's actions, for action dropdowns.</summary>
    public Func<IReadOnlyList<EnhancedInputAction>> Actions = () => Array.Empty<EnhancedInputAction>();

    /// <summary>The project's mapping contexts, for context dropdowns.</summary>
    public Func<IReadOnlyList<EnhancedInputMappingContext>> Contexts = () => Array.Empty<EnhancedInputMappingContext>();

    /// <summary>Sets a property with undo (target, property, value, what the undo step is called).</summary>
    public Action<GodotObject, StringName, Variant, string> Set;

    /// <summary>Captures the next input pressed (null: no Listen buttons).</summary>
    public Action<Action<InputSource>> Listen;

    /// <summary>Opens the searchable list of the types that fit a base type.</summary>
    public Action<Control, Type, Action<Type>> OpenTypeList;

    /// <summary>Opens a resource in the Inspector.</summary>
    public Action<Resource> Inspect;

    /// <summary>Called after a change, to build the form again.</summary>
    public Action Changed;
}

/// <summary>
/// A compact form for a resource's exported properties, made from their C# types: checkboxes, dropdowns for enums,
/// actions and contexts, numbers, text, an input path with Listen, condition builders, and lists. Hidden properties
/// (<c>_ValidateProperty</c>) are left out; <see cref="HelpAttribute"/> lines become tooltips.
/// </summary>
[ExcludeFromCodeCoverage]
internal static class PropertyForm
{
    private static readonly HashSet<string> Skipped = new() { nameof(SequenceNode.Id), nameof(SequenceNode.GraphPosition) };

    /// <summary>A form for <paramref name="target"/>.</summary>
    public static Control Build(Resource target, FormContext context, ICollection<string> skip = null)
    {
        var grid = new GridContainer { Columns = 2, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 8);
        grid.AddThemeConstantOverride("v_separation", 4);
        var below = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        box.AddChild(grid);
        box.AddChild(below);
        if (target == null) return box;

        var type = target.GetType();
        foreach (var info in target.GetPropertyList())
        {
            string name = info["name"].AsString();
            var usage = (PropertyUsageFlags)info["usage"].AsInt64();
            if ((usage & PropertyUsageFlags.Editor) == 0 || Skipped.Contains(name) || (skip != null && skip.Contains(name))) continue;
            var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property == null || property.GetCustomAttribute<ExportAttribute>(true) == null) continue;

            string help = property.GetCustomAttribute<HelpAttribute>(true)?.Text ?? string.Empty;
            var label = new Label { Text = name.Capitalize(), TooltipText = help, MouseFilter = Control.MouseFilterEnum.Pass, VerticalAlignment = VerticalAlignment.Center };
            if (typeof(InputCondition).IsAssignableFrom(property.PropertyType))
            {
                // A condition gets the whole width, under its name.
                below.AddChild(new Label { Text = name.Capitalize(), TooltipText = help });
                var builder = ConditionBuilder.Build(target, name, context);
                var indent = new MarginContainer();
                indent.AddThemeConstantOverride("margin_left", 8);
                indent.AddChild(builder);
                below.AddChild(indent);
                continue;
            }
            if (property.PropertyType == typeof(Curve))
            {
                // A curve gets the whole width: drawn and edited in place, like a node editor's curve field.
                below.AddChild(CurveField(target, name, help, (Curve)property.GetValue(target), context));
                continue;
            }
            var editor = EditorFor(target, property, info, context);
            if (editor == null) continue;
            editor.TooltipText = help;
            editor.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            grid.AddChild(label);
            grid.AddChild(editor);
        }
        return box;
    }

    // A curve's name, its presets and a way to the Inspector, over the curve itself (or a button that makes one).
    private static Control CurveField(Resource target, string name, string help, Curve curve, FormContext context)
    {
        var ui = context.Ui;
        var column = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        column.AddThemeConstantOverride("separation", 4);
        var head = new HBoxContainer();
        head.AddChild(new Label { Text = name.Capitalize(), TooltipText = help, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass });
        var presets = new MenuButton { Text = curve == null ? "Add" : "Preset", Flat = true, TooltipText = curve == null ? "Give it a curve" : "Replace it with a preset shape" };
        string[] shapes = { "linear", "ease in", "ease out", "smooth" };
        foreach (var shape in shapes) presets.GetPopup().AddItem(shape.Capitalize());
        presets.GetPopup().IndexPressed += index => Set(context, target, name, CurveView.Made(shapes[index]));
        head.AddChild(presets);
        if (curve != null)
        {
            if (context.Inspect != null)
            {
                var open = new Button { Flat = true, TooltipText = "Open in the Inspector (tangents, ranges)", Icon = ui?.Icon("Edit") };
                open.Pressed += () => context.Inspect((Resource)target.Get(name));
                head.AddChild(open);
            }
            var clear = new Button { Flat = true, TooltipText = "Remove the curve", Icon = ui?.Icon("Remove") };
            clear.Pressed += () => Set(context, target, name, default(Variant));
            head.AddChild(clear);
        }
        column.AddChild(head);
        if (curve != null)
            column.AddChild(CurveView.Editor(curve, ui?.Modifier ?? Colors.LightGreen, ui?.Px(130) ?? 130, edited =>
            {
                context.Set?.Invoke(target, name, edited, $"Edit {name.Capitalize()}");
                context.Changed?.Invoke();
            }));
        return column;
    }

    private static void Set(FormContext context, GodotObject target, string property, Variant value)
    {
        context.Set?.Invoke(target, property, value, $"Set {property.Capitalize()}");
        context.Changed?.Invoke();
    }

    private static Control EditorFor(Resource target, PropertyInfo property, Godot.Collections.Dictionary info, FormContext context)
    {
        string name = property.Name;
        var type = property.PropertyType;
        object value = property.GetValue(target);

        if (type == typeof(bool))
        {
            var check = new CheckBox { ButtonPressed = (bool)value, Text = "On" };
            check.Toggled += on => Set(context, target, name, on);
            return check;
        }
        if (type.IsEnum)
        {
            var options = new OptionButton { FitToLongestItem = false };
            var values = Enum.GetValues(type);
            for (int i = 0; i < values.Length; i++)
            {
                options.AddItem(Enum.GetName(type, values.GetValue(i)).Capitalize(), i);
                if (Equals(values.GetValue(i), value)) options.Selected = i;
            }
            options.ItemSelected += index => Set(context, target, name, Convert.ToInt64(values.GetValue((int)index)));
            return options;
        }
        if (type == typeof(int) || type == typeof(float) || type == typeof(double))
        {
            var spin = new SpinBox { AllowGreater = true, AllowLesser = true, Step = type == typeof(int) ? 1 : 0.01, MinValue = -100000, MaxValue = 100000, CustomArrowStep = type == typeof(int) ? 1 : 0.1 };
            if ((PropertyHint)info["hint"].AsInt64() == PropertyHint.Range)
            {
                var parts = info["hint_string"].AsString().Split(',');
                if (parts.Length >= 2 && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double min)
                    && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double max))
                {
                    spin.MinValue = min;
                    spin.MaxValue = max;
                    spin.AllowLesser = parts.Contains("or_less");
                    spin.AllowGreater = parts.Contains("or_greater");
                }
                if (parts.Length >= 3 && double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double step)) spin.Step = step;
                var suffix = parts.FirstOrDefault(p => p.StartsWith("suffix:", StringComparison.Ordinal));
                if (suffix != null) spin.TooltipText = $"In {suffix["suffix:".Length..]}";
            }
            spin.Value = Convert.ToDouble(value);
            spin.ValueChanged += v =>
            {
                Variant boxed = type == typeof(int) ? (int)Math.Round(v) : type == typeof(float) ? (float)v : v;
                context.Set?.Invoke(target, name, boxed, $"Set {name.Capitalize()}");   // no rebuild: the spin box keeps focus
            };
            return spin;
        }
        if (type == typeof(string) || type == typeof(StringName))
        {
            string text = value?.ToString() ?? string.Empty;
            if ((PropertyHint)info["hint"].AsInt64() == PropertyHint.MultilineText)
            {
                var area = new TextEdit { Text = text, CustomMinimumSize = new Vector2(0, 54), WrapMode = TextEdit.LineWrappingMode.Boundary };
                area.FocusExited += () => { if (area.Text != text) Set(context, target, name, area.Text); };
                return area;
            }
            var edit = new LineEdit { Text = text, PlaceholderText = name.Capitalize() };
            void Commit(string t) { if (t != text) Set(context, target, name, type == typeof(StringName) ? new StringName(t) : t); }
            edit.TextSubmitted += Commit;
            edit.FocusExited += () => Commit(edit.Text);
            return edit;
        }
        if (type == typeof(string[]))
        {
            // A list of words, written "a, b".
            string joined = string.Join(", ", (string[])value ?? Array.Empty<string>());
            var edit = new LineEdit { Text = joined, PlaceholderText = "a, b" };
            void Commit(string t) { if (t != joined) Set(context, target, name, BindingEditing.ParseGroups(t)); }
            edit.TextSubmitted += Commit;
            edit.FocusExited += () => Commit(edit.Text);
            return edit;
        }
        if (type == typeof(Vector2))
        {
            var v = (Vector2)value;
            var row = new HBoxContainer();
            var x = new SpinBox { MinValue = -1, MaxValue = 1, Step = 0.01, Value = v.X, TooltipText = "x", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            var y = new SpinBox { MinValue = -1, MaxValue = 1, Step = 0.01, Value = v.Y, TooltipText = "y", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            x.ValueChanged += nx => context.Set?.Invoke(target, name, new Vector2((float)nx, (float)y.Value), $"Set {name.Capitalize()}");
            y.ValueChanged += ny => context.Set?.Invoke(target, name, new Vector2((float)x.Value, (float)ny), $"Set {name.Capitalize()}");
            row.AddChild(x);
            row.AddChild(y);
            if (target is MotionNode)
            {
                // Eight directions at a click, as on screen.
                var pick = new OptionButton { FitToLongestItem = false, TooltipText = "Pick one of eight directions" };
                var directions = new[] { Vector2.Up, new Vector2(1, -1), Vector2.Right, new Vector2(1, 1), Vector2.Down, new Vector2(-1, 1), Vector2.Left, new Vector2(-1, -1) };
                pick.AddItem("…");
                foreach (var d in directions) pick.AddItem(MotionNode.DirectionName(d));
                pick.ItemSelected += index => { if (index > 0) Set(context, target, name, directions[index - 1].Normalized()); };
                row.AddChild(pick);
            }
            return row;
        }
        if (type == typeof(EnhancedInputAction)) return ActionPicker((EnhancedInputAction)value, context, picked => Set(context, target, name, picked));
        if (type == typeof(EnhancedInputMappingContext))
        {
            var options = new OptionButton { FitToLongestItem = false };
            var contexts = context.Contexts();
            options.AddItem("(none)");
            for (int i = 0; i < contexts.Count; i++)
            {
                options.AddItem(contexts[i].Name);
                if (contexts[i] == value) options.Selected = i + 1;
            }
            options.ItemSelected += index => Set(context, target, name, index == 0 ? default(Variant) : contexts[(int)index - 1]);
            return options;
        }
        if (type == typeof(InputSource)) return SourceEditor((InputSource)value, context, source => Set(context, target, name, source));
        if (type == typeof(HapticEffect)) return HapticPicker((HapticEffect)value, context, effect => Set(context, target, name, effect));
        if (type == typeof(Godot.Collections.Array<InputSource>))
            return ListEditor(target, name, (Godot.Collections.Array<InputSource>)value, context,
                (item, replace) => SourceEditor(item, context, replace), () => null, "Add input");
        if (type == typeof(Godot.Collections.Array<EnhancedInputAction>))
            return ListEditor(target, name, (Godot.Collections.Array<EnhancedInputAction>)value, context,
                (item, replace) => ActionPicker(item, context, replace), () => null, "Add action");
        if (typeof(Resource).IsAssignableFrom(type))
        {
            var open = new Button { Text = value is Resource r ? BindingEditing.ShortName(r) : "(none)", Disabled = value == null || context.Inspect == null, TooltipText = "Open in the Inspector" };
            open.Pressed += () => context.Inspect?.Invoke((Resource)property.GetValue(target));
            return open;
        }
        return null;
    }

    /// <summary>A dropdown of the project's actions.</summary>
    public static OptionButton ActionPicker(EnhancedInputAction current, FormContext context, Action<EnhancedInputAction> picked)
    {
        var options = new OptionButton { FitToLongestItem = false };
        var actions = context.Actions();
        options.AddItem("(none)");
        bool found = current == null;
        for (int i = 0; i < actions.Count; i++)
        {
            options.AddItem(actions[i].GetDisplayName());
            if (actions[i] == current) { options.Selected = i + 1; found = true; }
        }
        if (!found)
        {
            options.AddItem($"{current.GetDisplayName()} (not in the project)");
            options.Selected = options.ItemCount - 1;
        }
        options.ItemSelected += index => { if (index <= actions.Count) picked(index == 0 ? null : actions[(int)index - 1]); };
        return options;
    }

    /// <summary>An input as a path ("key:a", "pad:left_stick"), checked as typed, with a Listen button.</summary>
    public static Control SourceEditor(InputSource current, FormContext context, Action<InputSource> picked)
    {
        var row = new HBoxContainer();
        var edit = new LineEdit
        {
            Text = current == null || current.Kind == SourceKind.None ? string.Empty : InputSourcePath.Format(current),
            PlaceholderText = "key:a · pad:x · pad:left_stick", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        string shown = edit.Text;
        void Commit(string text)
        {
            if (text == shown) return;
            var source = BindingEditing.TryParsePath(text, out var error);
            if (source == null) { edit.TooltipText = error; edit.AddThemeColorOverride("font_color", new Color(1f, 0.47f, 0.42f)); return; }
            picked(source);
        }
        edit.TextSubmitted += Commit;
        edit.FocusExited += () => Commit(edit.Text);
        row.AddChild(edit);
        if (context.Listen != null)
        {
            var listen = new Button { Text = "Listen", TooltipText = "Press the key, button or stick to use (Esc cancels)" };
            listen.Pressed += () =>
            {
                listen.Text = "Press…";
                context.Listen(source => { if (source != null) picked(source); else listen.Text = "Listen"; });
            };
            row.AddChild(listen);
        }
        return row;
    }

    private static readonly MethodInfo[] HapticPresets = typeof(HapticEffect)
        .GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Where(m => m.ReturnType == typeof(HapticEffect) && m.GetParameters().Length == 0)
        .ToArray();

    private static Control HapticPicker(HapticEffect current, FormContext context, Action<HapticEffect> picked)
    {
        var row = new HBoxContainer();
        var options = new OptionButton { FitToLongestItem = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        options.AddItem(current == null ? "(none)" : "(this effect)");
        foreach (var preset in HapticPresets) options.AddItem(preset.Name.Capitalize());
        options.ItemSelected += index => { if (index > 0) picked((HapticEffect)HapticPresets[index - 1].Invoke(null, null)); };
        row.AddChild(options);
        if (current != null && context.Inspect != null)
        {
            var edit = new Button { Text = "Edit", TooltipText = "Tune the effect in the Inspector" };
            edit.Pressed += () => context.Inspect(current);
            row.AddChild(edit);
        }
        return row;
    }

    private static Control ListEditor<[MustBeVariant] T>(Resource target, string property, Godot.Collections.Array<T> list, FormContext context,
        Func<T, Action<T>, Control> editor, Func<T> make, string addText)
    {
        var box = new VBoxContainer();
        list ??= new Godot.Collections.Array<T>();
        for (int i = 0; i < list.Count; i++)
        {
            int index = i;
            var row = new HBoxContainer();
            var item = editor(list[i], value =>
            {
                var copy = new Godot.Collections.Array<T>(list) { };
                copy[index] = value;
                Set(context, target, property, copy);
            });
            item.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(item);
            var remove = new Button { Text = "✕", Flat = true, TooltipText = "Remove" };
            remove.Pressed += () =>
            {
                var copy = new Godot.Collections.Array<T>(list);
                copy.RemoveAt(index);
                Set(context, target, property, copy);
            };
            row.AddChild(remove);
            box.AddChild(row);
        }
        var add = new Button { Text = "+ " + addText, Flat = true, SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        add.Pressed += () =>
        {
            var copy = new Godot.Collections.Array<T>(list) { make() };
            Set(context, target, property, copy);
        };
        box.AddChild(add);
        return box;
    }
}
#endif
