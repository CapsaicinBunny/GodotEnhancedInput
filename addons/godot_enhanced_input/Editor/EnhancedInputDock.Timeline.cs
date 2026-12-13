#if TOOLS
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// What the Profiler and Recordings workspaces share: an <see cref="InputProfilerView"/> laid out as a timeline
/// workspace — the actions on the left, stat cards, the action timeline and its evaluation events in the middle, and
/// the selected evaluation's numbered pipeline stages on the right.
/// </summary>
public partial class EnhancedInputDock
{
    /// <summary>The parts of one timeline workspace (found again by name after an assembly reload).</summary>
    private sealed class TimelineParts
    {
        public InputProfilerView View;
        public ItemList Actions;
        public Tree Events;
        public Label Title, Tick;
        public ulong LastRefreshMs;
        // What the events table shows (action, sample count, newest time): rebuilt only when that changes, so a
        // selected row and the scroll position survive the refreshes.
        public string EventsShown;
    }

    /// <summary>
    /// Lists the project's mapping contexts (with their priority) in a timeline workspace's context list, keeping the
    /// ones that were selected selected.
    /// </summary>
    private void FillContextList(ItemList list)
    {
        var selected = new HashSet<string>();
        foreach (int i in list.GetSelectedItems()) selected.Add(list.GetItemMetadata(i).AsString());
        list.Clear();
        foreach (var (path, context) in _contexts)
        {
            int i = list.AddItem($"{context}  ({context.DefaultPriority})");
            list.SetItemMetadata(i, path);
            if (selected.Contains(path)) list.Select(i, false);
        }
    }

    /// <summary>
    /// A stat card per caption, added to <paramref name="row"/>; returns their value labels, named
    /// <paramref name="valueName"/> and the card's number (their sub-lines likewise <paramref name="subName"/>, when
    /// given), so a reload finds them again.
    /// </summary>
    private Label[] AddStatCards(Container row, string[] captions, string valueName, string subName = null)
    {
        var values = new Label[captions.Length];
        for (int i = 0; i < captions.Length; i++)
        {
            row.AddChild(_ui.StatCard(captions[i], out var value, out var sub));
            value.Name = $"{valueName}{i}";
            values[i] = value;
            if (subName != null) sub.Name = $"{subName}{i}";
        }
        return values;
    }

    /// <summary>
    /// Lays out a timeline workspace around <paramref name="view"/>: <paramref name="left"/> on top of the actions list,
    /// <paramref name="cards"/> above the timeline, then the evaluation events; the view's pipeline moves to the right.
    /// </summary>
    private Control TimelineWorkspace(string key, InputProfilerView view, Control left, Control cards, TimelineParts parts)
    {
        parts.View = view;

        // Left: what the caller puts there, then the actions recorded.
        var (leftScroll, leftBody) = _ui.ScrollPane(_ui.Pane);
        leftBody.AddChild(left);
        leftBody.AddChild(_ui.Subheading("Actions"));
        parts.Actions = new ItemList { Name = key + "Actions", AutoHeight = true, SizeFlagsVertical = SizeFlags.ExpandFill, TooltipText = "The actions recorded: pick one to see its timeline" };
        parts.Actions.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        parts.Actions.ItemSelected += i =>
        {
            view.Action = parts.Actions.GetItemText((int)i);
            view.Refresh();
            RefreshTimeline(parts, force: true);
        };
        leftBody.AddChild(parts.Actions);

        // Centre: cards, the timeline (the view, without its own action bar: the list on the left picks), the events.
        var (centerScroll, center) = _ui.ScrollPane();
        center.AddThemeConstantOverride("separation", _ui.Px(12));
        center.AddChild(cards);
        if (view.GetChildCount() > 0 && view.GetChild(0) is HBoxContainer bar) bar.Visible = false;
        center.AddChild(_ui.Section("Action timeline", out var timelineBody));
        view.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        timelineBody.AddChild(view);
        center.AddChild(_ui.Section("Evaluation events", out var eventsBody, padded: false));
        parts.Events = DockUi.Table(Tree.SelectModeEnum.Row, "Time", "Action", "Phase", "Value", "Events");
        parts.Events.Name = key + "Events";
        parts.Events.CustomMinimumSize = new Vector2(0, _ui.Px(180));
        parts.Events.SetColumnExpandRatio(3, 2);
        parts.Events.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        eventsBody.AddChild(parts.Events);

        // Right: the selected evaluation, as numbered stages (the view's own pipeline, moved here).
        var (rightScroll, right) = _ui.ScrollPane(_ui.Pane);
        right.AddChild(_ui.Subheading("Selected evaluation"));
        parts.Title = _ui.Heading("—");
        parts.Title.Name = key + "Title";
        right.AddChild(parts.Title);
        parts.Tick = _ui.MutedLabel("No evaluation selected", small: true);
        parts.Tick.Name = key + "Tick";
        right.AddChild(parts.Tick);
        var pipeline = view.Pipeline;
        if (pipeline != null)
        {
            pipeline.GetParent()?.RemoveChild(pipeline);
            right.AddChild(pipeline);
        }
        right.AddChild(_ui.MutedLabel("Stages in the order the input passes them: the raw source, the device profile, each modifier, the triggers, context arbitration, the action.", small: true, wrap: true));

        return _ui.ThreePane(leftScroll, centerScroll, rightScroll, key, leftWidth: 220, rightWidth: 300);
    }

    /// <summary>Refreshes the actions list, the events table and the selected evaluation's title (at most every 0.25 s unless forced).</summary>
    private void RefreshTimeline(TimelineParts parts, bool force = false)
    {
        if (parts?.View == null) return;
        ulong now = Time.GetTicksMsec();
        if (!force && now - parts.LastRefreshMs < 250) return;
        parts.LastRefreshMs = now;
        var profiler = parts.View.Profiler;
        var action = parts.View.Action;

        // The actions recorded.
        var names = profiler?.ActionNames() ?? new System.Collections.Generic.List<string>();
        bool same = names.Count == parts.Actions.ItemCount;
        for (int i = 0; same && i < names.Count; i++) same = parts.Actions.GetItemText(i) == names[i];
        if (!same)
        {
            parts.Actions.Clear();
            var icon = AssetIcon(ActionIconPath, "InputEventAction");
            foreach (var name in names) parts.Actions.SetItemIconModulate(parts.Actions.AddItem(name, icon), _ui.Warning);
        }
        for (int i = 0; i < parts.Actions.ItemCount; i++)
            if (parts.Actions.GetItemText(i) == action && !parts.Actions.IsSelected(i)) parts.Actions.Select(i);

        // The selected evaluation.
        var selected = parts.View.Selected;
        parts.Title.Text = selected?.Action ?? action ?? "—";
        parts.Tick.Text = parts.View.SelectedFrame == null ? "No evaluation selected" : $"Tick {parts.View.SelectedFrame.Tick} · {selected?.Phase}";

        // Its evaluation events: the ticks where it raised events, newest first (in view without scrolling).
        var samples = profiler == null || action == null ? null : profiler.GetTimeline(action);
        string showing = samples == null ? "none" : string.Create(CultureInfo.InvariantCulture,
            $"{action}|{samples.Count}|{(samples.Count > 0 ? samples[^1].Time : 0)}");
        if (showing == parts.EventsShown) return;
        parts.EventsShown = showing;
        parts.Events.Clear();
        var root = parts.Events.CreateItem();
        if (samples == null) return;
        int start = Math.Max(0, samples.Count - 400), shown = 0;
        for (int i = samples.Count - 1; i >= start && shown < 200; i--)
        {
            var s = samples[i];
            if (s.Events == ActionEvents.None) continue;
            shown++;
            var item = parts.Events.CreateItem(root);
            item.SetText(0, s.Time.ToString("0.000", CultureInfo.InvariantCulture));
            item.SetText(1, action);
            item.SetText(2, s.Phase.ToString());
            item.SetCustomColor(2, s.Phase switch { TriggerPhase.Triggered => _ui.Success, TriggerPhase.Ongoing => _ui.Accent, _ => _ui.Muted });
            item.SetText(3, Fmt.VecTrimmed(s.Value, Fmt.Brief));
            if (_ui.MonoFont != null) item.SetCustomFont(3, _ui.MonoFont);
            item.SetText(4, s.Events.ToString());
            item.SetCustomColor(4, _ui.Muted);
        }
        if (shown == 0)
        {
            var none = parts.Events.CreateItem(root);
            none.SetText(0, "No events yet.");
            none.SetCustomColor(0, _ui.Muted);
        }
    }
}
#endif
