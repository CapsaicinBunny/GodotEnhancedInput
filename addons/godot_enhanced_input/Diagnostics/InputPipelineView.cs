using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// One action evaluation from an <see cref="InputProfiler"/> as numbered stages, in the order the pipeline ran
/// them: the raw source (after the device's <see cref="DeviceProfile"/>, when it has one), each binding modifier
/// with its output, the binding's triggers, context arbitration (the context, its priority, and the bindings left
/// out and why), the action's own modifiers and triggers, and the final action with its phase and events. Tells
/// why the game reacted the way it did; <see cref="InputScopeView"/> tells what the hardware reported.
/// </summary>
[Tool]
[GlobalClass]
public partial class InputPipelineView : VBoxContainer
{
    private static readonly Color ValueColor = new(0.45f, 0.7f, 1f);
    private static readonly Color GoodColor = new(0.4f, 0.85f, 0.45f);
    private static readonly Color WarnColor = new(1f, 0.75f, 0.3f);

    /// <summary>The stages shown, as (title, detail, value) — for tests and tools.</summary>
    public List<(string Title, string Detail, string Value)> Stages { get; } = new();

    /// <summary>Creates the view.</summary>
    public InputPipelineView()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 2);
    }

    private static string V(Vector4 v, int components)
    {
        static string F(float x) => x.ToString("0.000", CultureInfo.InvariantCulture);
        return components switch
        {
            1 => F(v.X),
            2 => $"({F(v.X)}, {F(v.Y)})",
            3 => $"({F(v.X)}, {F(v.Y)}, {F(v.Z)})",
            _ => $"({F(v.X)}, {F(v.Y)}, {F(v.Z)}, {F(v.W)})",
        };
    }

    private static int Components(ActionValueKind kind) => kind switch
    {
        ActionValueKind.Digital or ActionValueKind.Axis1D => 1,
        ActionValueKind.Axis2D => 2,
        ActionValueKind.Axis3D or ActionValueKind.Euler => 3,
        _ => 4,
    };

    private static string Short(string modifier) => modifier.EndsWith("Modifier", StringComparison.Ordinal) ? modifier[..^"Modifier".Length] : modifier.EndsWith("Trigger", StringComparison.Ordinal) ? modifier[..^"Trigger".Length] : modifier;

    /// <summary>The binding that decided the value: the strongest firing one, else the strongest evaluated one.</summary>
    public static ProfiledBinding Deciding(ProfiledAction a)
    {
        ProfiledBinding best = null, any = null;
        float bestMagnitude = -1f, anyMagnitude = -1f;
        foreach (var b in a.Bindings)
        {
            if (b.Status != BindingTraceStatus.Evaluated) continue;
            float m = b.Value.Length();
            if (b.Fires && m > bestMagnitude) { best = b; bestMagnitude = m; }
            if (m > anyMagnitude) { any = b; anyMagnitude = m; }
        }
        return best ?? any ?? (a.Bindings.Count > 0 ? a.Bindings[0] : null);
    }

    /// <summary>Shows an evaluation (null clears the view).</summary>
    public void Show(ProfiledFrame frame, ProfiledAction a)
    {
        Stages.Clear();
        for (int i = GetChildCount() - 1; i >= 0; i--)
        {
            var child = GetChild(i);
            RemoveChild(child);
            child.Free();
        }
        if (a == null) return;
        int n = Components(a.Kind);
        var b = Deciding(a);
        if (b != null)
        {
            Stage("Raw source", b.Source + "  (after the device profile, if any)", V(b.RawValue, n), ValueColor);
            foreach (var m in b.Modifiers) Stage(Short(m.Modifier), "binding modifier", V(m.Output, n), ValueColor);
            foreach (var t in b.Triggers) Stage(Short(t.Trigger), "binding trigger", t.Phase.ToString(), t.Phase == TriggerPhase.Triggered ? GoodColor : WarnColor);
            var left = new List<string>();
            foreach (var other in a.Bindings)
                if (other.Status != BindingTraceStatus.Evaluated)
                    left.Add($"{other.Source} {other.Status}{(other.SuppressedBy.Length > 0 ? " by " + other.SuppressedBy : "")}");
            Stage("Context arbitration", $"{b.Context} · priority {b.ContextPriority}{(a.ConsumesInput ? " · consumes its input" : "")}{(left.Count > 0 ? " · left out: " + string.Join(", ", left) : "")}",
                b.Status == BindingTraceStatus.Evaluated ? "Accepted" : b.Status.ToString(), b.Status == BindingTraceStatus.Evaluated ? GoodColor : WarnColor);
        }
        else Stage("No binding", a.Injected ? "injected value" : "no binding evaluated", "", WarnColor);
        if (a.Bindings.Count > 1) Stage("Combined", $"{a.Bindings.Count} bindings", V(a.Combined, n), ValueColor);
        foreach (var m in a.Modifiers) Stage(Short(m.Modifier), "action modifier", V(m.Output, n), ValueColor);
        foreach (var t in a.Triggers) Stage(Short(t.Trigger), "action trigger", t.Phase.ToString(), t.Phase == TriggerPhase.Triggered ? GoodColor : WarnColor);
        Stage("Action", $"{a.Action} · {a.Kind} · {a.Phase}{(a.Events != ActionEvents.None ? " · " + a.Events : "")}{(a.EndReason.HasValue ? " · ended: " + a.EndReason : "")}",
            V(a.Value, n), a.Phase == TriggerPhase.Triggered ? GoodColor : ValueColor);
        if (frame != null)
        {
            double delay = frame.InputToActionUsec();
            Stage("Tick", string.Create(CultureInfo.InvariantCulture,
                $"#{frame.Tick} · {frame.Events.Count} event(s) · {frame.Steps} step(s){(frame.ProcessUsec > 0 ? $" · processed in {frame.ProcessUsec:0} µs" : "")}{(delay > 0 ? $" · input-to-action up to {delay / 1000.0:0.##} ms" : "")}"),
                string.Create(CultureInfo.InvariantCulture, $"{a.TimeInTick * 1000.0:0.##} ms in"), new Color(1, 1, 1, 0.6f));
        }
    }

    private void Stage(string title, string detail, string value, Color valueColor)
    {
        Stages.Add((title, detail, value));
        var row = new HBoxContainer();
        var number = new Label { Text = Stages.Count.ToString(CultureInfo.InvariantCulture), CustomMinimumSize = new Vector2(24, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var badge = new PanelContainer();
        var style = new StyleBoxFlat { BgColor = new Color(1, 1, 1, 0.08f), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 };
        badge.AddThemeStyleboxOverride("panel", style);
        badge.AddChild(number);
        row.AddChild(badge);
        var text = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        text.AddThemeConstantOverride("separation", 0);
        text.AddChild(new Label { Text = title });
        text.AddChild(new Label { Text = detail, Modulate = new Color(1, 1, 1, 0.6f), ClipText = true, TooltipText = detail, MouseFilter = MouseFilterEnum.Pass });
        row.AddChild(text);
        var shown = new Label { Text = value, VerticalAlignment = VerticalAlignment.Center };
        shown.AddThemeColorOverride("font_color", valueColor);
        row.AddChild(shown);
        AddChild(row);
    }
}
