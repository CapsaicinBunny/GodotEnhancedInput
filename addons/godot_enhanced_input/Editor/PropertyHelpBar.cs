#if TOOLS
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A line at the top of the plugin's resources in the Inspector: what the resource is and, as a property is hovered,
/// what that property does (<see cref="HelpAttribute"/>). Godot's own property tooltips read only engine and GDScript
/// documentation, so they would say "No description available" for every C# property.
/// </summary>
[Tool]
[ExcludeFromCodeCoverage]
public partial class PropertyHelpBar : PanelContainer
{
    private readonly GodotObject _target;
    private readonly string _title;
    private readonly string _summary;
    private readonly RichTextLabel _text;
    private readonly HashSet<ulong> _hooked = new();

    /// <summary>For Godot (the editor recreates controls through their parameterless constructor).</summary>
    public PropertyHelpBar() : this(null, string.Empty, string.Empty) { }

    /// <summary>A help line for <paramref name="target"/>, named <paramref name="title"/>, saying <paramref name="summary"/> until a property is hovered.</summary>
    public PropertyHelpBar(GodotObject target, string title, string summary)
    {
        _target = target;
        _title = title;
        _summary = summary;
        var style = new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0.18f), ContentMarginLeft = 8, ContentMarginRight = 8, ContentMarginTop = 4, ContentMarginBottom = 4 };
        style.SetCornerRadiusAll(3);
        AddThemeStyleboxOverride("panel", style);
        _text = new RichTextLabel
        {
            BbcodeEnabled = true, FitContent = true, ScrollActive = false, SelectionEnabled = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(_text);
        ShowSummary();
    }

    /// <inheritdoc/>
    public override void _Ready() => CallDeferred(MethodName.Hook);   // after the inspector has made the property editors

    private void Hook()
    {
        if (_target == null) return;
        Node inspector = this;
        while (inspector != null && inspector is not EditorInspector) inspector = inspector.GetParent();
        if (inspector != null) HookIn(inspector);
    }

    private void HookIn(Node node)
    {
        foreach (var child in node.GetChildren(true))
        {
            if (child is EditorProperty property && property.GetEditedObject() == _target && _hooked.Add(property.GetInstanceId()))
            {
                string name = property.GetEditedProperty();
                property.MouseEntered += () => ShowProperty(name);
                property.MouseExited += ShowSummary;
            }
            if (child is not EditorInspector) HookIn(child);   // a nested inspector has its own line
        }
    }

    private void ShowSummary()
    {
        if (!IsInstanceValid(_text)) return;
        _text.Text = string.IsNullOrEmpty(_summary)
            ? $"[b]{_title}[/b]  [color=#ffffff80]Hover a property to see what it does.[/color]"
            : $"[b]{_title}[/b] — {Escape(_summary)}";
    }

    private void ShowProperty(string property)
    {
        if (!IsInstanceValid(_text) || _target == null) return;
        string help = HelpAttribute.Of(_target.GetType(), property);
        if (string.IsNullOrEmpty(help))
        {
            ShowSummary();
            return;
        }
        _text.Text = $"[b]{Escape(property.Capitalize())}[/b] — {Escape(help)}";
    }

    private static string Escape(string text) => text.Replace("[", "[lb]");
}
#endif
