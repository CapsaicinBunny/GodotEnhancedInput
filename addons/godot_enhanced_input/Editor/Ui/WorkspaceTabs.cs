#if TOOLS
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The dock's workspace strip: icon tabs on a dark band (the chosen one in the accent colour, underlined), and
/// under it the chosen workspace (the others stay in the tree, hidden, so their state is kept).
/// </summary>
[Tool]
[ExcludeFromCodeCoverage]
internal partial class WorkspaceTabs : VBoxContainer
{
    private readonly TabBar _bar = new() { ClipTabs = false, TabAlignment = TabBar.AlignmentMode.Left, SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly List<Control> _pages = new();
    private readonly Control _stack = new() { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };

    /// <summary>Raised with the new tab's index.</summary>
    public event System.Action<int> TabChanged;

    public WorkspaceTabs() { }

    public WorkspaceTabs(DockUi ui)
    {
        AddThemeConstantOverride("separation", 0);
        var band = new PanelContainer();
        var bandBox = ui.Box(ui.Pane, radius: 0, padX: 12);
        bandBox.BorderColor = ui.Line;
        bandBox.BorderWidthBottom = 1;
        band.AddThemeStyleboxOverride("panel", bandBox);
        band.AddChild(_bar);
        AddChild(band);

        var selected = ui.Box(ui.Surface, radius: 0, padX: 15, padY: 9);
        selected.BorderColor = ui.Accent;
        selected.BorderWidthBottom = ui.Px(2);
        var unselected = ui.Box(Colors.Transparent, radius: 0, padX: 15, padY: 9);
        var hovered = ui.Box(ui.Surface with { A = 0.6f }, radius: 0, padX: 15, padY: 9);
        _bar.AddThemeStyleboxOverride("tab_selected", selected);
        _bar.AddThemeStyleboxOverride("tab_focus", new StyleBoxEmpty());
        _bar.AddThemeStyleboxOverride("tab_unselected", unselected);
        _bar.AddThemeStyleboxOverride("tab_hovered", hovered);
        _bar.AddThemeColorOverride("font_selected_color", ui.Accent);
        _bar.AddThemeColorOverride("font_unselected_color", ui.Muted);
        _bar.AddThemeColorOverride("font_hovered_color", ui.Text);
        _bar.AddThemeColorOverride("icon_selected_color", ui.Accent);
        _bar.AddThemeColorOverride("icon_unselected_color", ui.Muted);
        _bar.AddThemeConstantOverride("h_separation", ui.Px(6));
        _bar.TabChanged += index => Show((int)index);

        AddChild(_stack);
    }

    /// <summary>Adds a workspace (its <see cref="Node.Name"/> stays its identity) as a tab.</summary>
    public void AddWorkspace(Control page, string title, Texture2D icon)
    {
        page.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        page.Visible = _pages.Count == 0;
        _stack.AddChild(page);
        _pages.Add(page);
        _bar.AddTab(title, icon);
    }

    public int CurrentTab
    {
        get => _bar.CurrentTab;
        set
        {
            if (value < 0 || value >= _pages.Count) return;
            if (_bar.CurrentTab != value) _bar.CurrentTab = value;   // raises TabChanged → Show
            else Show(value);
        }
    }

    public Control GetCurrentTabControl() => _bar.CurrentTab >= 0 && _bar.CurrentTab < _pages.Count ? _pages[_bar.CurrentTab] : null;

    public void SetTabTitle(int index, string title)
    {
        if (index >= 0 && index < _bar.TabCount) _bar.SetTabTitle(index, title);
    }

    private void Show(int index)
    {
        for (int i = 0; i < _pages.Count; i++) _pages[i].Visible = i == index;
        TabChanged?.Invoke(index);
    }
}
#endif
