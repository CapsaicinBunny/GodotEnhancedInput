#if TOOLS
using System;
using System.Diagnostics.CodeAnalysis;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The dock's widgets in one design language — section panels, stat cards, key/value grids, notes, pills,
/// toolbars, three-pane layouts — coloured from the editor theme so they follow dark and light themes and the
/// accent colour. Every workspace builds from these, so they all look alike.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class DockUi
{
    private readonly Theme _theme;

    public DockUi(Theme theme)
    {
        _theme = theme;
        Scale = EditorInterface.Singleton?.GetEditorScale() ?? 1f;
    }

    /// <summary>The editor's display scale (1 at 100 %).</summary>
    public float Scale { get; }

    /// <summary>A size in pixels at the editor's scale.</summary>
    public int Px(float pixels) => Mathf.RoundToInt(pixels * Scale);

    // ------------------------------------------------------------------
    //  Colours (roles, from the editor theme)
    // ------------------------------------------------------------------

    public Color EditorColor(string name, Color fallback)
        => _theme != null && _theme.HasColor(name, "Editor") ? _theme.GetColor(name, "Editor") : fallback;

    public Color Accent => EditorColor("accent_color", new Color(0.44f, 0.73f, 0.98f));
    public Color Success => EditorColor("success_color", new Color(0.45f, 0.95f, 0.5f));
    public Color Warning => EditorColor("warning_color", new Color(1f, 0.87f, 0.4f));
    public Color Error => EditorColor("error_color", new Color(1f, 0.47f, 0.42f));
    public Color Text => EditorColor("font_color", new Color(0.88f, 0.88f, 0.88f));
    public Color Muted => EditorColor("font_disabled_color", new Color(1, 1, 1, 0.45f)) with { A = 0.75f };

    /// <summary>Value kinds and action types ("Axis2D", "Digital"): the accent colour.</summary>
    public Color Kind => Accent;

    /// <summary>Triggers ("Pressed", "Hold"): the success colour.</summary>
    public Color Trigger => Success;

    /// <summary>
    /// Modifiers ("Deadzone", "Scale"): pink, apart from value kinds, triggers, warnings and errors. The editor theme
    /// has no pink, so it is fixed, darker on light themes so it stays readable.
    /// </summary>
    public Color Modifier => IsLightTheme ? new Color(0.76f, 0.12f, 0.47f) : new Color(1f, 0.47f, 0.78f);

    /// <summary>Macros (a binding performed as steps): orange, darker on light themes.</summary>
    public Color Macro => IsLightTheme ? new Color(0.78f, 0.38f, 0.04f) : new Color(1f, 0.6f, 0.25f);

    private const char NewLine = (char)10;

    /// <summary>
    /// A tooltip broken into lines of about <paramref name="width"/> characters: Godot shows a tooltip on one line, however
    /// long, so long descriptions would run off the screen.
    /// </summary>
    public static string Wrap(string text, int width = 72)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= width) return text ?? string.Empty;
        var result = new System.Text.StringBuilder();
        foreach (var line in text.Split(NewLine))
        {
            if (result.Length > 0) result.Append(NewLine);
            int column = 0;
            foreach (var word in line.Split(' '))
            {
                if (column > 0 && column + 1 + word.Length > width) { result.Append(NewLine); column = 0; }
                else if (column > 0) { result.Append(' '); column++; }
                result.Append(word);
                column += word.Length;
            }
        }
        return result.ToString();
    }

    /// <summary>Wraps the tooltips of a control and everything under it (see <see cref="Wrap"/>).</summary>
    public static void WrapTooltips(Node root)
    {
        if (root is Control control && control.TooltipText.Length > 72 && !control.TooltipText.Contains(NewLine))
            control.TooltipText = Wrap(control.TooltipText);
        foreach (var child in root.GetChildren(true)) WrapTooltips(child);
    }

    /// <summary>Conditions ("Action Held", "All Of"): violet, apart from modifiers and triggers. Darker on light themes.</summary>
    public Color Condition => IsLightTheme ? new Color(0.45f, 0.3f, 0.85f) : new Color(0.74f, 0.62f, 1f);

    /// <summary>
    /// An axis of a compound input's parts, as the editor colours vectors: X red, Y green, Z blue (the inspector's own
    /// colours when the theme has them), W purple.
    /// </summary>
    public Color AxisColour(int axis) => axis switch
    {
        0 => EditorColor("property_color_x", IsLightTheme ? new Color(0.8f, 0.16f, 0.2f) : new Color(1f, 0.42f, 0.45f)),
        1 => EditorColor("property_color_y", IsLightTheme ? new Color(0.3f, 0.55f, 0.08f) : new Color(0.55f, 0.88f, 0.35f)),
        2 => EditorColor("property_color_z", IsLightTheme ? new Color(0.15f, 0.4f, 0.85f) : new Color(0.42f, 0.65f, 1f)),
        _ => IsLightTheme ? new Color(0.5f, 0.25f, 0.8f) : new Color(0.75f, 0.55f, 1f),
    };

    /// <summary>A field of a pose or ray among its parts: position orange, rotation purple, velocity green, angular velocity blue.</summary>
    public Color FieldColour(int field) => field switch
    {
        0 => IsLightTheme ? new Color(0.75f, 0.38f, 0.05f) : new Color(1f, 0.64f, 0.3f),
        1 => AxisColour(3),
        2 => AxisColour(1),
        _ => AxisColour(2),
    };

    /// <summary>A mapping's controllers ("PlayStation", "DualSense"): orange, apart from kinds, triggers and modifiers.</summary>
    public Color Controller => FieldColour(0);

    /// <summary>Whether the editor theme is a light one (judged by its panel colour).</summary>
    public bool IsLightTheme => Surface.Luminance > 0.5f;

    /// <summary>Behind the side panes.</summary>
    public Color Pane => EditorColor("dark_color_2", new Color(0.13f, 0.14f, 0.16f));

    /// <summary>Behind a section's body and the toolbar.</summary>
    public Color Surface => EditorColor("dark_color_1", new Color(0.15f, 0.16f, 0.18f));

    /// <summary>A section's header and stat cards: a little raised.</summary>
    public Color Raised => EditorColor("base_color", new Color(0.18f, 0.19f, 0.22f));

    /// <summary>Lines between parts (a faint version of the text colour, so it works on dark and light themes).</summary>
    public Color Line => Text with { A = 0.13f };

    /// <summary>A selected row or chosen option.</summary>
    public Color Selection => Accent with { A = 0.28f };

    // ------------------------------------------------------------------
    //  Fonts and text
    // ------------------------------------------------------------------

    public Font MonoFont => _theme != null && _theme.HasFont("source", "EditorFonts") ? _theme.GetFont("source", "EditorFonts") : null;
    public Font BoldFont => _theme != null && _theme.HasFont("bold", "EditorFonts") ? _theme.GetFont("bold", "EditorFonts") : null;
    public int BaseFontSize => _theme != null && _theme.HasFontSize("main_size", "EditorFonts") ? _theme.GetFontSize("main_size", "EditorFonts") : Px(14);

    public Texture2D Icon(string name) => ThemeIcon(_theme, name);

    /// <summary>An editor icon from <paramref name="theme"/>, or null when there is no theme or no icon of that name.</summary>
    public static Texture2D ThemeIcon(Theme theme, string name) => theme != null && theme.HasIcon(name, "EditorIcons") ? theme.GetIcon(name, "EditorIcons") : null;

    /// <summary>A workspace or inspector title (19 px at 100 % scale).</summary>
    public Label Heading(string text)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        label.AddThemeFontSizeOverride("font_size", Mathf.RoundToInt(BaseFontSize * 1.4f));
        if (BoldFont != null) label.AddThemeFontOverride("font", BoldFont);
        return label;
    }

    /// <summary>A pane title: a little larger, bold.</summary>
    public Label Title(string text)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", Mathf.RoundToInt(BaseFontSize * 1.1f));
        if (BoldFont != null) label.AddThemeFontOverride("font", BoldFont);
        return label;
    }

    /// <summary>A small caps label above a group ("MAPPING INSPECTOR").</summary>
    public Label Subheading(string text)
    {
        var label = new Label { Text = text.ToUpperInvariant() };
        label.AddThemeFontSizeOverride("font_size", Mathf.RoundToInt(BaseFontSize * 0.85f));
        label.AddThemeColorOverride("font_color", Muted);
        if (BoldFont != null) label.AddThemeFontOverride("font", BoldFont);
        return label;
    }

    /// <summary>Secondary text.</summary>
    public Label MutedLabel(string text, bool small = false, bool wrap = false)
    {
        var label = new Label { Text = text };
        label.AddThemeColorOverride("font_color", Muted);
        if (small) label.AddThemeFontSizeOverride("font_size", Mathf.RoundToInt(BaseFontSize * 0.85f));
        if (wrap) label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return label;
    }

    /// <summary>Text in the code font (input paths, values).</summary>
    public Label Mono(string text, bool muted = false)
    {
        var label = new Label { Text = text, ClipText = true };
        if (MonoFont != null) label.AddThemeFontOverride("font", MonoFont);
        if (muted) label.AddThemeColorOverride("font_color", Muted);
        return label;
    }

    // ------------------------------------------------------------------
    //  Boxes
    // ------------------------------------------------------------------

    public StyleBoxFlat Box(Color background, Color? border = null, float radius = 5, float padX = 0, float padY = 0, int borderWidth = 1)
    {
        var box = new StyleBoxFlat { BgColor = background };
        box.SetCornerRadiusAll(Px(radius));
        if (border is { } b)
        {
            box.BorderColor = b;
            box.SetBorderWidthAll(borderWidth);
        }
        box.ContentMarginLeft = box.ContentMarginRight = Px(padX);
        box.ContentMarginTop = box.ContentMarginBottom = Px(padY);
        return box;
    }

    public VBoxContainer Column(int gap = 8)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Px(gap));
        return box;
    }

    public HBoxContainer Row(int gap = 8)
    {
        var box = new HBoxContainer();
        box.AddThemeConstantOverride("separation", Px(gap));
        return box;
    }

    private static readonly string[] Sides = { "margin_left", "margin_right", "margin_top", "margin_bottom" };

    /// <summary>Gives a margin container <paramref name="pixels"/> (as given) on each of <paramref name="sides"/>, on all four when none are named.</summary>
    public static MarginContainer Margins(MarginContainer margin, int pixels, params string[] sides)
    {
        foreach (var side in sides.Length == 0 ? Sides : sides) margin.AddThemeConstantOverride(side, pixels);
        return margin;
    }

    /// <summary><paramref name="content"/> in a margin container that fills the room it is given, <paramref name="pixels"/> at the editor's scale on every side.</summary>
    public MarginContainer Padded(Control content, float pixels)
    {
        var margin = Margins(new MarginContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill }, Px(pixels));
        margin.AddChild(content);
        return margin;
    }

    /// <summary><paramref name="content"/> in a margin container that indents it by <paramref name="pixels"/> (as given, not scaled).</summary>
    public static MarginContainer Indent(Control content, int pixels)
    {
        var margin = Margins(new MarginContainer(), pixels, "margin_left");
        margin.AddChild(content);
        return margin;
    }

    public static Control Spacer() => new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };

    public Control Gap(float height) => new() { CustomMinimumSize = new Vector2(0, Px(height)), MouseFilter = Control.MouseFilterEnum.Ignore };

    /// <summary>A thin horizontal rule.</summary>
    public Control Rule()
    {
        var rule = new HSeparator();
        var line = new StyleBoxLine { Color = Line, Thickness = 1 };
        rule.AddThemeStyleboxOverride("separator", line);
        rule.AddThemeConstantOverride("separation", Px(18));
        return rule;
    }

    /// <summary>
    /// A titled panel: a raised header (title, then <paramref name="extra"/> on the right) over a padded body.
    /// Returns the panel; put content in <paramref name="body"/>. With a <paramref name="foldKey"/>, the body starts
    /// folded away and clicking the header brings it back or folds it again; the choice is kept per project under that key.
    /// </summary>
    public PanelContainer Section(string title, out VBoxContainer body, Control extra = null, bool padded = true, string foldKey = null)
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", Box(Surface, Line, padX: 0, padY: 0));
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 0);
        panel.AddChild(column);

        var header = new PanelContainer();
        var headerBox = Box(Raised, padX: 12, padY: 8);
        headerBox.CornerRadiusBottomLeft = headerBox.CornerRadiusBottomRight = 0;
        headerBox.BorderColor = Line;
        headerBox.BorderWidthBottom = 1;
        header.AddThemeStyleboxOverride("panel", headerBox);
        var headerRow = Row();
        TextureRect chevron = null;
        if (foldKey != null)
        {
            chevron = new TextureRect { StretchMode = TextureRect.StretchModeEnum.KeepCentered, MouseFilter = Control.MouseFilterEnum.Ignore };
            headerRow.AddChild(chevron);
        }
        var label = new Label { Text = title };
        if (BoldFont != null) label.AddThemeFontOverride("font", BoldFont);
        headerRow.AddChild(label);
        headerRow.AddChild(Spacer());
        if (extra != null) headerRow.AddChild(extra);
        header.AddChild(headerRow);
        column.AddChild(header);

        var margin = Margins(new MarginContainer(), padded ? Px(12) : 0);
        body = Column();
        margin.AddChild(body);
        column.AddChild(margin);
        if (foldKey != null) MakeFoldable(header, headerBox, chevron, margin, "fold_" + foldKey);
        return panel;
    }

    /// <summary>
    /// A flat card: its title inside it (then <paramref name="extra"/> on the right) over the body, with no header band —
    /// the diagnostics workspaces' panels (Calibration, Live Input, Devices). Put content in <paramref name="body"/>.
    /// </summary>
    public PanelContainer Card(string title, out VBoxContainer body, Control extra = null)
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", Box(Pane, Line, radius: 6, padX: 14, padY: 12));
        var column = Column(10);
        panel.AddChild(column);
        var head = Row();
        var label = new Label { Text = title, VerticalAlignment = VerticalAlignment.Center };
        if (BoldFont != null) label.AddThemeFontOverride("font", BoldFont);
        head.AddChild(label);
        head.AddChild(Spacer());
        if (extra != null) head.AddChild(extra);
        column.AddChild(head);
        body = Column();
        column.AddChild(body);
        return panel;
    }

    // Clicking the header shows or hides the body; folded, the header closes the panel off with its own corners.
    private void MakeFoldable(PanelContainer header, StyleBoxFlat headerBox, TextureRect chevron, Control content, string key)
    {
        var open = Icon("GuiTreeArrowDown");
        var closed = Icon("GuiTreeArrowRight");
        int radius = headerBox.CornerRadiusTopLeft;
        void Apply(bool folded)
        {
            content.Visible = !folded;
            chevron.Texture = folded ? closed : open;
            headerBox.CornerRadiusBottomLeft = headerBox.CornerRadiusBottomRight = folded ? radius : 0;
            headerBox.BorderWidthBottom = folded ? 0 : 1;
            header.TooltipText = folded ? "Click to show." : "Click to fold away.";
        }
        Apply(ProjectSetting(key, true).AsBool());   // folded until opened
        header.MouseFilter = Control.MouseFilterEnum.Stop;
        header.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        header.GuiInput += @event =>
        {
            if (@event is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) return;
            bool folded = content.Visible;
            Apply(folded);
            SaveProjectSetting(key, folded);
            header.AcceptEvent();
        };
    }

    /// <summary>A stat card: a caption, a big number, an optional sub-line.</summary>
    public PanelContainer StatCard(string caption, out Label value, out Label sub)
    {
        var panel = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride("panel", Box(Raised, Line, padX: 13, padY: 10));
        var column = Column(2);
        column.AddChild(MutedLabel(caption, small: true));
        value = new Label { Text = "—" };
        value.AddThemeFontSizeOverride("font_size", Mathf.RoundToInt(BaseFontSize * 1.55f));
        if (BoldFont != null) value.AddThemeFontOverride("font", BoldFont);
        column.AddChild(value);
        sub = MutedLabel(string.Empty, small: true);
        sub.Visible = false;
        column.AddChild(sub);
        panel.AddChild(column);
        return panel;
    }

    /// <summary>A note: a coloured stripe on the left, wrapped text (info in the accent colour, warnings in amber).</summary>
    public PanelContainer Note(string text, bool warning = false)
    {
        var colour = warning ? Warning : Accent;
        var panel = new PanelContainer();
        var box = Box(colour with { A = 0.12f }, padX: 12, padY: 9, radius: 2);
        box.BorderColor = colour;
        box.BorderWidthLeft = Px(2);
        panel.AddThemeStyleboxOverride("panel", box);
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        label.AddThemeFontSizeOverride("font_size", Mathf.RoundToInt(BaseFontSize * 0.9f));
        panel.AddChild(label);
        return panel;
    }

    /// <summary>A small rounded tag ("Axis2D", "Deadzone").</summary>
    public PanelContainer Tag(string text, Color? colour = null)
    {
        var panel = new PanelContainer { SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        panel.AddThemeStyleboxOverride("panel", Box((colour ?? Accent) with { A = 0.16f }, (colour ?? Accent) with { A = 0.35f }, radius: 3, padX: 6, padY: 1));
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", Mathf.RoundToInt(BaseFontSize * 0.8f));
        if (colour != null) label.AddThemeColorOverride("font_color", colour.Value);   // a role's tag reads in its colour
        panel.AddChild(label);
        return panel;
    }

    /// <summary>A label above a control, as in a form.</summary>
    public VBoxContainer Field(string label, Control control)
    {
        var column = Column(4);
        column.AddChild(MutedLabel(label, small: true));
        control.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        column.AddChild(control);
        return column;
    }

    /// <summary>Two fields side by side.</summary>
    public GridContainer Pair(Control left, Control right)
    {
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", Px(10));
        left.SizeFlagsHorizontal = right.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        grid.AddChild(left);
        grid.AddChild(right);
        return grid;
    }

    /// <summary>Muted keys on the left, values on the right.</summary>
    public GridContainer KeyValues()
    {
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", Px(10));
        grid.AddThemeConstantOverride("v_separation", Px(7));
        return grid;
    }

    /// <summary>Adds a row to a <see cref="KeyValues"/> grid; returns the value label.</summary>
    public Label AddKeyValue(GridContainer grid, string key, string value)
    {
        var k = MutedLabel(key, small: true);
        k.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        grid.AddChild(k);
        var v = new Label { Text = value, HorizontalAlignment = HorizontalAlignment.Right, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.Arbitrary };
        v.AddThemeFontSizeOverride("font_size", Mathf.RoundToInt(BaseFontSize * 0.9f));
        grid.AddChild(v);
        return v;
    }

    // ------------------------------------------------------------------
    //  Tables
    // ------------------------------------------------------------------

    /// <summary>A table: a tree without a root, one column per title, the titles showing (left-aligned).</summary>
    public static Tree Table(Tree.SelectModeEnum select, params string[] titles)
    {
        var tree = new Tree { Columns = titles.Length, ColumnTitlesVisible = true, HideRoot = true, SelectMode = select };
        DiagnosticsUi.SetTitles(tree, titles);
        return tree;
    }

    /// <summary>Frames a table as the workspaces' main tables are: a rounded panel, the selected row in the accent.</summary>
    public void FrameTable(Tree tree)
    {
        tree.AddThemeStyleboxOverride("panel", Box(Surface, Line, radius: 5));
        tree.AddThemeStyleboxOverride("selected", Box(Selection, radius: 0));
        tree.AddThemeStyleboxOverride("selected_focus", Box(Selection, Accent with { A = 0.5f }, radius: 0));
    }

    // ------------------------------------------------------------------
    //  Buttons and bars
    // ------------------------------------------------------------------

    public Button Button(string text, Action pressed, string icon = null, string tooltip = null)
    {
        var button = new Button { Text = text, Icon = icon == null ? null : Icon(icon), TooltipText = Wrap(tooltip) };
        if (pressed != null) button.Pressed += pressed;
        return button;
    }

    /// <summary>The workspace's main action (accent background).</summary>
    public Button PrimaryButton(string text, Action pressed, string icon = null, string tooltip = null)
    {
        var button = Button(text, pressed, icon, tooltip);
        var normal = Box(Accent with { A = 0.75f }, Accent, radius: 4, padX: 10, padY: 4);
        button.AddThemeStyleboxOverride("normal", normal);
        button.AddThemeStyleboxOverride("hover", Box(Accent with { A = 0.9f }, Accent, radius: 4, padX: 10, padY: 4));
        button.AddThemeStyleboxOverride("pressed", Box(Accent, Accent, radius: 4, padX: 10, padY: 4));
        button.AddThemeColorOverride("font_color", Colors.White);
        button.AddThemeColorOverride("font_hover_color", Colors.White);
        button.AddThemeColorOverride("icon_normal_color", Colors.White);
        return button;
    }

    /// <summary>A button that stays down while its option is on (filters, pane toggles).</summary>
    public Button ToggleButton(string text, bool on, Action<bool> toggled, string tooltip = null)
    {
        var button = new Button { Text = text, ToggleMode = true, ButtonPressed = on, TooltipText = Wrap(tooltip) };
        button.AddThemeStyleboxOverride("pressed", Box(Selection, Accent with { A = 0.6f }, radius: 4, padX: 9, padY: 4));
        button.AddThemeColorOverride("font_pressed_color", Accent);
        button.Toggled += on2 => toggled?.Invoke(on2);
        return button;
    }

    /// <summary>The bar under the tabs: controls left, <see cref="Spacer"/> then actions right.</summary>
    public (PanelContainer Bar, HBoxContainer Row) Toolbar()
    {
        var panel = new PanelContainer();
        var box = Box(Surface, padX: 12, padY: 7, radius: 0);
        box.BorderColor = Line;
        box.BorderWidthBottom = 1;
        panel.AddThemeStyleboxOverride("panel", box);
        var row = Row(7);
        panel.AddChild(row);
        return (panel, row);
    }

    /// <summary>A padded, scrolling pane (a side panel or the centre).</summary>
    public (ScrollContainer Scroll, VBoxContainer Body) ScrollPane(Color? background = null, float minWidth = 0)
    {
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(Px(minWidth), 0),
        };
        if (background is { } bg) scroll.AddThemeStyleboxOverride("panel", Box(bg, radius: 0));
        var body = Column(10);
        body.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(Padded(body, 14));
        return (scroll, body);
    }

    /// <summary>
    /// Left · centre · right, with draggable dividers. Either side may be null. Side widths are kept per
    /// <paramref name="key"/> in the editor's project metadata, so the layout survives restarts.
    /// </summary>
    public Control ThreePane(Control left, Control center, Control right, string key, float leftWidth = 245, float rightWidth = 315)
    {
        center.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        Control result = center;
        if (right != null)
        {
            var split = new HSplitContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            split.AddChild(center);
            right.CustomMinimumSize = new Vector2(Px(170), 0);
            split.AddChild(right);
            Persist(split, key + "_right", rightWidth, fromRight: true);
            result = split;
        }
        if (left != null)
        {
            var split = new HSplitContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            left.CustomMinimumSize = new Vector2(Px(170), 0);
            split.AddChild(left);
            split.AddChild(result);
            Persist(split, key + "_left", leftWidth, fromRight: false);
            result = split;
        }
        return result;
    }

    private const string MetaSection = "enhanced_input";

    // A split keeps its side pane at a width: after every layout the offset is corrected by what the pane is off by
    // (whatever the offset is measured from). Dragging sets the width, kept in the project's editor metadata.
    private void Persist(HSplitContainer split, string key, float defaultWidth, bool fromRight)
    {
        float width = Px(defaultWidth);
        double saved = ProjectSetting("pane_" + key, -1.0).AsDouble();
        if (saved > 0) width = (float)saved;
        bool dragging = false;
        Control Side() => split.GetChildCount() < 2 ? null : split.GetChild<Control>(fromRight ? 1 : 0);
        split.SortChildren += () =>
        {
            var side = Side();
            if (side == null || split.Size.X <= 0 || !split.IsVisibleInTree()) return;
            if (dragging)
            {
                width = side.Size.X;
                return;
            }
            float delta = side.Size.X - width;
            if (Mathf.Abs(delta) < 2f) return;
            int offset = split.SplitOffsets.Length > 0 ? split.SplitOffsets[0] : 0;
            split.SplitOffsets = new[] { offset + Mathf.RoundToInt(fromRight ? delta : -delta) };
        };
        split.DragStarted += () => dragging = true;
        split.DragEnded += () =>
        {
            dragging = false;
            if (Side() is { } side) width = side.Size.X;
            SaveProjectSetting("pane_" + key, width);
        };
    }

    /// <summary>
    /// A setting of the plugin's kept for this project in the editor settings (not in the project files), or
    /// <paramref name="fallback"/> when it was never saved.
    /// </summary>
    public static Variant ProjectSetting(string key, Variant fallback)
        => EditorInterface.Singleton?.GetEditorSettings()?.GetProjectMetadata(MetaSection, key, fallback) ?? fallback;

    /// <summary>Keeps a setting for this project (see <see cref="ProjectSetting"/>).</summary>
    public static void SaveProjectSetting(string key, Variant value) => EditorInterface.Singleton?.GetEditorSettings()?.SetProjectMetadata(MetaSection, key, value);
}
#endif
