using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The colours, fonts and scale the diagnostics screens (<see cref="CalibrationWizard"/>, <see cref="InputScopeView"/>)
/// draw with. The editor dock fills it from its own theme colours; <see cref="FromTheme"/> reads the editor theme's
/// colours when there is one, else dark defaults (in a game).
/// </summary>
public sealed class DiagnosticsPalette
{
    /// <summary>The current step, selections, primary buttons, raw readings and progress.</summary>
    public Color Accent { get; set; } = new(0.44f, 0.73f, 0.98f);

    /// <summary>Corrected readings, finished steps and checks, a running capture.</summary>
    public Color Success { get; set; } = new(0.45f, 0.95f, 0.5f);

    /// <summary>What is still missing ("More coverage needed"), warnings and notices.</summary>
    public Color Warning { get; set; } = new(1f, 0.87f, 0.4f);

    /// <summary>
    /// The offset a correction makes, shaded between the raw and corrected lines of a graph; also the measured
    /// stick's coverage ring.
    /// </summary>
    public Color Offset { get; set; } = new(1f, 0.6f, 0.25f);

    /// <summary>Pink, for what needs telling apart from the other colours.</summary>
    public Color Pink { get; set; } = new(1f, 0.47f, 0.78f);

    /// <summary>The corrected stick's coverage ring.</summary>
    public Color Purple { get; set; } = new(0.74f, 0.62f, 1f);

    /// <summary>Text.</summary>
    public Color Text { get; set; } = new(0.88f, 0.88f, 0.88f);

    /// <summary>Secondary text and captions.</summary>
    public Color Muted { get; set; } = new(0.88f, 0.88f, 0.88f, 0.6f);

    /// <summary>Behind a screen.</summary>
    public Color Card { get; set; } = new(0.15f, 0.16f, 0.18f);

    /// <summary>Behind panels and graphs (a little darker than <see cref="Card"/>).</summary>
    public Color Panel { get; set; } = new(0.13f, 0.14f, 0.16f);

    /// <summary>Behind steps and stat cards (a little lighter than <see cref="Card"/>).</summary>
    public Color Raised { get; set; } = new(0.18f, 0.19f, 0.22f);

    /// <summary>Lines between parts: a faint version of <see cref="Text"/>, so it works on dark and light backgrounds.</summary>
    public Color Line => Text with { A = 0.13f };

    /// <summary>A selected row or chosen option.</summary>
    public Color Selection => Accent with { A = 0.28f };

    /// <summary>Whether the colours are for a light background.</summary>
    public bool IsLight => Card.Luminance > 0.5f;

    /// <summary>The bold font for headings (null: the theme's font, emboldened).</summary>
    public Font BoldFont { get; set; }

    /// <summary>The base font size (0: the theme's).</summary>
    public int FontSize { get; set; }

    /// <summary>The display scale sizes are multiplied by (the editor's scale in the editor).</summary>
    public float Scale { get; set; } = 1f;

    /// <summary>Breaks a long tooltip into lines (Godot shows a tooltip on one line); null leaves it as it is.</summary>
    public Func<string, string> Wrap { get; set; }

    /// <summary>A size in pixels at <see cref="Scale"/>.</summary>
    public int Px(float pixels) => Mathf.RoundToInt(pixels * Scale);

    /// <summary>The editor theme's colours as <paramref name="control"/> sees them (in the editor), else the defaults.</summary>
    public static DiagnosticsPalette FromTheme(Control control)
    {
        var palette = new DiagnosticsPalette();
        if (control == null) return palette;
        Color Editor(string name, Color fallback) => control.HasThemeColor(name, "Editor") ? control.GetThemeColor(name, "Editor") : fallback;
        palette.Accent = Editor("accent_color", palette.Accent);
        palette.Success = Editor("success_color", palette.Success);
        palette.Warning = Editor("warning_color", palette.Warning);
        palette.Text = Editor("font_color", palette.Text);
        if (control.HasThemeColor("font_disabled_color", "Editor")) palette.Muted = control.GetThemeColor("font_disabled_color", "Editor") with { A = 0.75f };
        palette.Card = Editor("dark_color_1", palette.Card);
        palette.Panel = Editor("dark_color_2", palette.Panel);
        palette.Raised = Editor("base_color", palette.Raised);
        if (palette.IsLight)
        {
            // Darker on light themes, so they stay readable.
            palette.Offset = new Color(0.78f, 0.38f, 0.04f);
            palette.Pink = new Color(0.76f, 0.12f, 0.47f);
            palette.Purple = new Color(0.45f, 0.3f, 0.85f);
        }
        if (control.HasThemeFont("bold", "EditorFonts")) palette.BoldFont = control.GetThemeFont("bold", "EditorFonts");
        if (control.HasThemeFontSize("main_size", "EditorFonts")) palette.FontSize = control.GetThemeFontSize("main_size", "EditorFonts");
#if TOOLS
        if (Engine.IsEditorHint() && EditorInterface.Singleton != null) palette.Scale = EditorInterface.Singleton.GetEditorScale();
#endif
        return palette;
    }
}

/// <summary>
/// How the diagnostics screens build and style their controls, in one design language: flat panels, small uppercase
/// captions, colour only where it means something. A control is given a role (and a gap or a minimum size at 100 %
/// scale) when it is built, kept on the node so it survives an assembly reload; <see cref="Style"/> then styles it
/// from a <see cref="DiagnosticsPalette"/>, again whenever the palette changes.
/// </summary>
internal static class DiagnosticsUi
{
    public const string RoleKey = "diagnostics_role", GapKey = "diagnostics_gap", MinKey = "diagnostics_min";

    /// <summary>Gives a control its role (see <see cref="Style"/>).</summary>
    public static TControl As<TControl>(TControl control, string role) where TControl : Control
    {
        control.SetMeta(RoleKey, role);
        return control;
    }

    /// <summary>The gap between a container's children, at 100 % scale.</summary>
    public static TControl Gap<TControl>(TControl box, int gap) where TControl : Container
    {
        box.SetMeta(GapKey, gap);
        return box;
    }

    /// <summary>A control's minimum size, at 100 % scale.</summary>
    public static TControl Min<TControl>(TControl control, float width, float height) where TControl : Control
    {
        control.SetMeta(MinKey, new Vector2(width, height));
        return control;
    }

    /// <summary>A label with a role.</summary>
    public static Label Text(string text, string role, bool wrap = false) => As(new Label
    {
        Text = text,
        AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
        VerticalAlignment = VerticalAlignment.Center,
    }, role);

    /// <summary>Adds <paramref name="button"/> to <paramref name="parent"/>; <paramref name="pressed"/> runs when it is pressed.</summary>
    public static TButton AddButton<TButton>(Node parent, TButton button, Action pressed) where TButton : BaseButton
    {
        button.Pressed += pressed;
        parent.AddChild(button);
        return button;
    }

    /// <summary>Titles a table's columns, one per title, each aligned by <paramref name="align"/> (left when null).</summary>
    public static void SetTitles(Tree tree, string[] titles, Func<int, HorizontalAlignment> align = null)
    {
        for (int i = 0; i < titles.Length; i++)
        {
            tree.SetColumnTitle(i, titles[i]);
            tree.SetColumnTitleAlignment(i, align?.Invoke(i) ?? HorizontalAlignment.Left);
        }
    }

    /// <summary>Whether a tooltip is long enough to break into lines, and has no line breaks of its own yet.</summary>
    public static bool NeedsWrap(string tooltip) => tooltip.Length > 72 && !tooltip.Contains((char)10);

    /// <summary>Takes the room left in a row.</summary>
    public static Control Spacer() => new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };

    /// <summary>A rounded box at the palette's scale.</summary>
    public static StyleBoxFlat Box(DiagnosticsPalette p, Color background, Color? border = null, float radius = 6, float padX = 0, float padY = 0)
    {
        var box = new StyleBoxFlat { BgColor = background };
        box.SetCornerRadiusAll(p.Px(radius));
        if (border is { } b)
        {
            box.BorderColor = b;
            box.SetBorderWidthAll(1);
        }
        box.ContentMarginLeft = box.ContentMarginRight = p.Px(padX);
        box.ContentMarginTop = box.ContentMarginBottom = p.Px(padY);
        return box;
    }

    /// <summary>The theme's font, emboldened (when the palette has no bold font).</summary>
    public static Font FallbackBold(Control control) => new FontVariation { BaseFont = control.GetThemeDefaultFont(), VariationEmbolden = 0.6f };

    /// <summary>
    /// Styles a control by its gap, minimum size and role. Returns false for a role it does not know (the screen
    /// styles those itself).
    /// </summary>
    public static bool Style(Control c, DiagnosticsPalette p, int size, Font bold, Func<string, string> tip)
    {
        if (c.HasMeta(GapKey))
        {
            int gap = p.Px(c.GetMeta(GapKey).AsInt32());
            if (c is FlowContainer or GridContainer)
            {
                c.AddThemeConstantOverride("h_separation", gap);
                c.AddThemeConstantOverride("v_separation", p.Px(6));
            }
            else c.AddThemeConstantOverride("separation", gap);
        }
        if (c.HasMeta(MinKey)) c.CustomMinimumSize = c.GetMeta(MinKey).AsVector2() * p.Scale;
        if (tip != null && NeedsWrap(c.TooltipText)) c.TooltipText = tip(c.TooltipText);
        if (!c.HasMeta(RoleKey)) return true;
        void Look(float scale, Color colour, bool isBold = false)
        {
            c.AddThemeFontSizeOverride("font_size", Mathf.RoundToInt(size * scale));
            c.AddThemeColorOverride("font_color", colour);
            if (isBold) c.AddThemeFontOverride("font", bold);
        }
        StyleBoxFlat Clear(float padX = 0, float padY = 0) => Box(p, new Color(0, 0, 0, 0), radius: 0, padX: padX, padY: padY);
        switch (c.GetMeta(RoleKey).AsString())
        {
            // Boxes.
            case "card": c.AddThemeStyleboxOverride("panel", Box(p, p.Card, p.Line, radius: 8, padX: 16, padY: 14)); break;
            case "panel": c.AddThemeStyleboxOverride("panel", Box(p, p.Panel, p.Line, radius: 6, padX: 12, padY: 10)); break;
            case "stat": c.AddThemeStyleboxOverride("panel", Box(p, p.Raised, p.Line, radius: 6, padX: 14, padY: 10)); break;
            case "bar_band":
            {
                var band = Clear(padX: 2, padY: 4);
                band.BorderColor = p.Line;
                band.BorderWidthBottom = 1;
                c.AddThemeStyleboxOverride("panel", band);
                break;
            }
            case "footer":
            {
                var line = Clear();
                line.BorderColor = p.Line;
                line.BorderWidthTop = 1;
                line.ContentMarginTop = p.Px(12);
                c.AddThemeStyleboxOverride("panel", line);
                break;
            }
            case "row":
            {
                var line = Clear(padX: 2, padY: 7);
                line.BorderColor = p.Line;
                line.BorderWidthBottom = 1;
                c.AddThemeStyleboxOverride("panel", line);
                break;
            }
            case "bar":
                c.AddThemeStyleboxOverride("background", Box(p, p.Text with { A = 0.12f }, radius: 3));
                c.AddThemeStyleboxOverride("fill", Box(p, p.Accent, radius: 3));
                break;
            case "tree":
            {
                // A flat list on the panel: no frame, the selection in the accent, quiet column titles.
                var none = Clear();
                c.AddThemeStyleboxOverride("panel", none);
                c.AddThemeStyleboxOverride("focus", none);
                c.AddThemeStyleboxOverride("selected", Box(p, p.Selection, radius: 4));
                c.AddThemeStyleboxOverride("selected_focus", Box(p, p.Selection, radius: 4));
                c.AddThemeStyleboxOverride("cursor", none);
                c.AddThemeStyleboxOverride("cursor_unfocused", none);
                var title = Clear(padX: 4, padY: 4);
                title.BorderColor = p.Line;
                title.BorderWidthBottom = 1;
                c.AddThemeStyleboxOverride("title_button_normal", title);
                c.AddThemeStyleboxOverride("title_button_hover", title);
                c.AddThemeStyleboxOverride("title_button_pressed", title);
                c.AddThemeColorOverride("title_button_color", p.Muted);
                c.AddThemeColorOverride("font_color", p.Text);
                c.AddThemeColorOverride("font_selected_color", p.Text);
                c.AddThemeConstantOverride("draw_relationship_lines", 0);
                c.AddThemeConstantOverride("draw_guides", 0);
                c.AddThemeConstantOverride("v_separation", p.Px(5));
                c.AddThemeConstantOverride("item_margin", p.Px(14));
                c.AddThemeFontSizeOverride("font_size", Mathf.RoundToInt(size * 0.95f));
                c.AddThemeFontSizeOverride("title_button_font_size", Mathf.RoundToInt(size * 0.85f));
                break;
            }
            // Buttons.
            case "primary":
                c.AddThemeStyleboxOverride("normal", Box(p, p.Accent with { A = 0.75f }, p.Accent, radius: 4, padX: 12, padY: 5));
                c.AddThemeStyleboxOverride("hover", Box(p, p.Accent with { A = 0.9f }, p.Accent, radius: 4, padX: 12, padY: 5));
                c.AddThemeStyleboxOverride("pressed", Box(p, p.Accent, p.Accent, radius: 4, padX: 12, padY: 5));
                c.AddThemeStyleboxOverride("disabled", Box(p, p.Raised, p.Line, radius: 4, padX: 12, padY: 5));
                c.AddThemeColorOverride("font_color", Colors.White);
                c.AddThemeColorOverride("font_hover_color", Colors.White);
                c.AddThemeColorOverride("font_pressed_color", Colors.White);
                c.AddThemeColorOverride("font_disabled_color", p.Muted);
                break;
            case "tool":
                // A quiet toolbar button: no frame until hovered; a toggle stays down in the accent.
                c.AddThemeStyleboxOverride("normal", Clear(padX: 8, padY: 4));
                c.AddThemeStyleboxOverride("hover", Box(p, p.Text with { A = 0.08f }, radius: 4, padX: 8, padY: 4));
                c.AddThemeStyleboxOverride("pressed", Box(p, p.Selection, p.Accent with { A = 0.6f }, radius: 4, padX: 8, padY: 4));
                c.AddThemeStyleboxOverride("hover_pressed", Box(p, p.Selection, p.Accent with { A = 0.8f }, radius: 4, padX: 8, padY: 4));
                c.AddThemeStyleboxOverride("focus", Clear());
                c.AddThemeColorOverride("font_color", p.Text);
                c.AddThemeColorOverride("font_pressed_color", p.Accent);
                c.AddThemeColorOverride("icon_normal_color", p.Text);
                c.AddThemeColorOverride("icon_pressed_color", p.Accent);
                break;
            // Text.
            case "heading": Look(1.3f, p.Text, isBold: true); break;
            case "subject": Look(1f, p.Muted); break;
            case "caption": Look(0.82f, p.Muted, isBold: true); break;
            case "label": Look(1f, p.Text); break;
            case "muted": Look(0.92f, p.Muted); break;
            case "small": Look(0.85f, p.Muted); break;
            case "instruction": Look(1.08f, p.Text, isBold: true); break;
            case "warning": Look(0.95f, p.Warning); break;
            case "panel_title": Look(1f, p.Text, isBold: true); break;
            case "big": Look(1.45f, p.Text, isBold: true); break;
            case "stat_value": Look(1.5f, p.Text, isBold: true); break;
            case "row_head": Look(0.92f, p.Muted); break;
            case "cell": Look(0.95f, p.Text); break;
            case "key": Look(0.92f, p.Muted); break;
            case "value": Look(0.95f, p.Text); break;
            case "check": Look(0.9f, p.Muted); break;
            case "hint": Look(0.95f, p.Muted); break;
            case "state": Look(1f, p.Success, isBold: true); break;
            case "step_mark": Look(0.92f, p.Muted, isBold: true); break;
            case "step_name": Look(0.95f, p.Muted); break;
            // Graphs.
            case "history":
            {
                var plot = (AxisHistoryPlot)c;
                plot.TextColor = p.Text;
                plot.GridColor = p.Text with { A = 0.2f };
                plot.PlateColor = p.Text with { A = 0.035f };
                plot.RawColor = p.Accent;
                plot.CorrectedColor = p.Success;
                plot.OffsetColor = p.Offset;
                plot.QueueRedraw();
                break;
            }
            default: return false;
        }
        return true;
    }

    /// <summary>
    /// Runs a screen's <paramref name="style"/> on <paramref name="root"/> (when it is a control) and on every control
    /// under it, a parent before its children, children in order. Internal children are left out.
    /// </summary>
    public static void StyleTree(Node root, Action<Control> style)
    {
        if (root is Control control) style(control);
        foreach (var child in root.GetChildren()) StyleTree(child, style);
    }

    /// <summary>
    /// For a screen kept across an assembly reload: when it holds controls built by another version of its layout
    /// (<paramref name="built"/> is not <paramref name="current"/>), takes every child out and frees it, so the screen
    /// can build again. Returns whether it did (false when the layout is current or nothing is built yet).
    /// </summary>
    public static bool ClearStaleLayout(Node screen, int built, int current)
    {
        if (built == current || screen.GetChildCount() == 0) return false;
        screen.ClearChildren(immediate: false);
        return true;
    }

    /// <summary>Sets a font colour only when it changes (theme overrides re-lay out the control).</summary>
    public static void Paint(Control control, Color colour)
    {
        if (control.HasThemeColorOverride("font_color") && control.GetThemeColor("font_color") == colour) return;
        control.AddThemeColorOverride("font_color", colour);
    }

    /// <summary>Sets a panel's box only when it changes.</summary>
    public static void SetBox(Control control, StyleBox box)
    {
        if (control.HasThemeStyleboxOverride("panel") && control.GetThemeStylebox("panel") == box) return;
        control.AddThemeStyleboxOverride("panel", box);
    }
}
