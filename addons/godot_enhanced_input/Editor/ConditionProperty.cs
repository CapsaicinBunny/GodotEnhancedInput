#if TOOLS
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The Inspector's editor for a condition property (a Condition trigger's condition, a Branch's When, a sequence step's
/// Only…): the <see cref="ConditionBuilder"/>'s rows, under the property, with what the condition checks beside its name.
/// </summary>
[Tool]
[ExcludeFromCodeCoverage]
public partial class ConditionProperty : EditorProperty
{
    private readonly VBoxContainer _rows = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly Label _summary = new() { ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly FormContext _context;

    /// <summary>For Godot (the editor recreates editors through their parameterless constructor).</summary>
    public ConditionProperty() : this(new FormContext()) { }

    internal ConditionProperty(FormContext context)
    {
        _context = context;
        AddChild(_summary);
        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 10);
        margin.AddChild(_rows);
        AddChild(margin);
        SetBottomEditor(margin);
    }

    /// <inheritdoc/>
    public override void _UpdateProperty()
    {
        var target = GetEditedObject();
        string property = GetEditedProperty();
        var condition = target?.Get(property).AsGodotObject() as InputCondition;
        _summary.Text = condition?.Describe() ?? "Always";
        _summary.TooltipText = _summary.Text;
        foreach (var child in _rows.GetChildren()) child.QueueFree();
        if (target != null) _rows.AddChild(ConditionBuilder.Build(target, property, _context));
    }
}
#endif
