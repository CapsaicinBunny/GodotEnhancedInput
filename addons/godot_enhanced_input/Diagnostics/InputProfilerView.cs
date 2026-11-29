using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Shows what an <see cref="InputProfiler"/> recorded: pick an action, scrub its timeline (raw input,
/// modified value, phase), and see the pipeline at the chosen moment — each binding's raw value and its
/// value after every modifier as numbered stages (<see cref="InputPipelineView"/>) and bars, each trigger's phase, bindings left out and why, the context and its
/// priority, whether the action consumes its input, and the events raised. Works in a game (add it to a
/// debug screen and set <see cref="Profiler"/>, or <see cref="Player"/> to profile a player) and in the editor
/// (the Enhanced Input debugger tab and the Recordings tab use it).
/// </summary>
[Tool]
[GlobalClass]
public partial class InputProfilerView : VBoxContainer
{
    private OptionButton _actionPicker;
    private CheckBox _follow;
    private Label _header, _footer, _phase;
    private VBoxContainer _bars;
    private InputPipelineView _pipeline;
    private RichTextLabel _detail;
    private InputProfilerTimeline _timeline;
    private List<ProfilerSample> _samples = new();
    private readonly List<string> _actionNames = new();
    private string _action;
    private InputProfiler _profiler;
    private bool _dirty = true;
    private double _sinceRefresh;

    /// <summary>The profiler shown.</summary>
    public InputProfiler Profiler
    {
        get => _profiler;
        set
        {
            if (_profiler != null) _profiler.FrameRecorded -= OnFrame;
            _profiler = value;
            if (_profiler != null) _profiler.FrameRecorded += OnFrame;
            _dirty = true;
        }
    }

    /// <summary>A player to profile: when set, a profiler is attached to it (see <see cref="InputPlayer.StartProfiling"/>) and shown.</summary>
    [Export]
    public InputPlayer Player
    {
        get => _player;
        set
        {
            _player = value;
            if (value != null && !Engine.IsEditorHint()) Profiler = value.StartProfiling();
        }
    }
    private InputPlayer _player;

    /// <summary>How often the view refreshes while new ticks arrive (seconds).</summary>
    [Export] public double RefreshSeconds { get; set; } = 0.1;

    /// <summary>The action shown (null: the first one seen).</summary>
    public string Action
    {
        get => _action;
        set
        {
            _action = value;
            _dirty = true;
        }
    }

    /// <summary>Keep the cursor on the newest tick as ticks arrive.</summary>
    public bool FollowLatest
    {
        get => _follow?.ButtonPressed ?? true;
        set { if (_follow != null) _follow.ButtonPressed = value; }
    }

    /// <summary>The numbered pipeline stages of the evaluation under the cursor.</summary>
    public InputPipelineView Pipeline => _pipeline;

    /// <summary>The evaluation under the cursor, or null.</summary>
    public ProfiledAction Selected { get; private set; }

    /// <summary>The tick the selected evaluation belongs to, or null.</summary>
    public ProfiledFrame SelectedFrame { get; private set; }

    /// <summary>Creates the view.</summary>
    public InputProfilerView()
    {
        SizeFlagsVertical = SizeFlags.ExpandFill;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        // The editor runs constructors again when it reloads the C# assembly, on nodes that already have
        // their children (and get their references back): build only once.
        if (GetChildCount() > 0) return;
        Build();
    }

    private void Build()
    {
        var bar = new HBoxContainer();
        bar.AddChild(new Label { Text = "Action" });
        _actionPicker = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = "The action to inspect" };
        _actionPicker.ItemSelected += i => Action = _actionPicker.GetItemText((int)i);
        bar.AddChild(_actionPicker);
        _follow = new CheckBox { Text = "Follow", ButtonPressed = true, TooltipText = "Keep the cursor on the newest tick" };
        bar.AddChild(_follow);
        var copy = new Button { Text = "Copy", TooltipText = "Copy the recorded ticks of this action as text" };
        copy.Pressed += () => { if (_profiler != null) DisplayServer.ClipboardSet(_profiler.ToText(_action)); };
        bar.AddChild(copy);
        var clear = new Button { Text = "Clear", TooltipText = "Forget the recorded ticks" };
        clear.Pressed += () => { _profiler?.Clear(); _dirty = true; };
        bar.AddChild(clear);
        AddChild(bar);

        var head = new HBoxContainer();
        _header = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill, Text = "Nothing recorded yet.", AutowrapMode = TextServer.AutowrapMode.WordSmart };
        head.AddChild(_header);
        _phase = new Label { Text = "" };
        head.AddChild(_phase);
        AddChild(head);

        _pipeline = new InputPipelineView();
        AddChild(_pipeline);
        _bars = new VBoxContainer();
        AddChild(_bars);

        _timeline = new InputProfilerTimeline { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _timeline.CursorMoved += OnCursorMoved;
        AddChild(_timeline);

        _footer = new Label { Text = "" };
        AddChild(_footer);

        _detail = new RichTextLabel { FitContent = true, SelectionEnabled = true, SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 80) };
        AddChild(_detail);
    }

    private void OnFrame(ProfiledFrame frame) => _dirty = true;

    private void OnCursorMoved(int index)
    {
        FollowLatest = false;
        Select(index);
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        _sinceRefresh += delta;
        if (_dirty && _sinceRefresh >= RefreshSeconds) Refresh();
    }

    /// <summary>Reads the profiler again and redraws.</summary>
    public void Refresh()
    {
        _dirty = false;
        _sinceRefresh = 0;
        if (_profiler == null)
        {
            _samples = new List<ProfilerSample>();
            _timeline.SetSamples(_samples, true);
            Show(null, null);
            return;
        }

        var names = _profiler.ActionNames();
        if (!SameNames(names))
        {
            _actionNames.Clear();
            _actionNames.AddRange(names);
            _actionPicker.Clear();
            foreach (var n in names) _actionPicker.AddItem(n);
        }
        if (string.IsNullOrEmpty(_action) || !names.Contains(_action)) _action = names.Count > 0 ? names[0] : null;
        if (_action != null) _actionPicker.Select(names.IndexOf(_action));

        _samples = _action == null ? new List<ProfilerSample>() : _profiler.GetTimeline(_action);
        _timeline.SetSamples(_samples, FollowLatest);
        Select(_timeline.Cursor);
    }

    private bool SameNames(List<string> names)
    {
        if (names.Count != _actionNames.Count) return false;
        for (int i = 0; i < names.Count; i++)
            if (names[i] != _actionNames[i]) return false;
        return true;
    }

    /// <summary>Moves the cursor to a sample of the timeline and shows its pipeline.</summary>
    public void Select(int index)
    {
        _timeline.SetCursor(index);
        if (_profiler == null || index < 0 || index >= _samples.Count)
        {
            Show(null, null);
            return;
        }
        var sample = _samples[index];
        // Find the evaluation behind the sample: the same tick, the n-th evaluation of the action in it.
        int nth = 0;
        for (int i = index - 1; i >= 0 && _samples[i].Tick == sample.Tick; i--) nth++;
        foreach (var frame in _profiler.Frames)
        {
            if (frame.Tick != sample.Tick) continue;
            int seen = 0;
            foreach (var a in frame.Actions)
                if (a.Action == _action && seen++ == nth)
                {
                    Show(frame, a);
                    return;
                }
        }
        Show(null, null);
    }

    private static string F(float v) => v.ToString("0.00", CultureInfo.InvariantCulture);

    private void Show(ProfiledFrame frame, ProfiledAction a)
    {
        Selected = a;
        SelectedFrame = frame;
        _pipeline?.Show(frame, a);
        // Index loops instead of GetChildren(): no Godot array left for the finalizer (editor reloads).
        for (int i = _bars.GetChildCount() - 1; i >= 0; i--)
        {
            var child = _bars.GetChild(i);
            _bars.RemoveChild(child);
            child.Free();
        }
        if (a == null)
        {
            _header.Text = _profiler == null ? "No profiler." : "Nothing recorded yet.";
            _phase.Text = "";
            _footer.Text = "";
            _detail.Text = "";
            return;
        }

        var source = Strongest(a);
        _header.Text = string.Create(CultureInfo.InvariantCulture,
            $"Player {frame.Player} — tick {frame.Tick} ({a.Step}, {a.TimeInTick * 1000.0:0.##} ms into it) — {(source == null ? a.Action : $"{source.Context} / {a.Action} / {source.Source}")}");
        _phase.Text = a.Phase.ToString();

        int components = a.Kind switch
        {
            ActionValueKind.Digital or ActionValueKind.Axis1D => 1,
            ActionValueKind.Axis2D => 2,
            ActionValueKind.Axis3D or ActionValueKind.Euler => 3,
            _ => 4,
        };
        string[] axis = { "X", "Y", "Z", "W" };
        if (source != null)
        {
            for (int c = 0; c < components; c++) AddBar($"Raw {axis[c]}", source.RawValue[c]);
            foreach (var m in source.Modifiers) AddBar($"After {Short(m.Modifier)}", Primary(m.Output, components));
        }
        foreach (var m in a.Modifiers) AddBar($"Action: {Short(m.Modifier)}", Primary(m.Output, components));
        for (int c = 0; c < components; c++) AddBar($"Final {axis[c]}", a.Value[c]);

        string priority = source == null ? "—" : source.ContextPriority.ToString(CultureInfo.InvariantCulture);
        _footer.Text = string.Create(CultureInfo.InvariantCulture,
            $"Context priority: {priority}    Consumes input: {(a.ConsumesInput ? "yes" : "no")}    Events: {a.Events}    Clock: {a.Clock:0.000} s    Events in tick: {frame.Events.Count}");
        _detail.Text = InputProfiler.Describe(a);
    }

    /// <summary>The binding that decided the value: the strongest firing one, else the strongest evaluated one.</summary>
    private static ProfiledBinding Strongest(ProfiledAction a)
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

    private static float Primary(Vector4 v, int components) => components == 1 ? v.X : (Mathf.Abs(v.X) >= Mathf.Abs(v.Y) && v.X < 0f ? -v.Length() : v.Length());

    private static string Short(string modifier) => modifier.EndsWith("Modifier", StringComparison.Ordinal) ? modifier[..^"Modifier".Length].ToLowerInvariant() : modifier;

    private void AddBar(string label, float value)
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = label, CustomMinimumSize = new Vector2(150, 0), ClipText = true });
        var bar = new ProgressBar
        {
            MinValue = -1, MaxValue = 1, Step = 0.001, Value = Mathf.Clamp(value, -1f, 1f), ShowPercentage = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(120, 12), SizeFlagsVertical = SizeFlags.ShrinkCenter,
            TooltipText = value.ToString("0.####", CultureInfo.InvariantCulture),
        };
        row.AddChild(bar);
        row.AddChild(new Label { Text = F(value), CustomMinimumSize = new Vector2(56, 0), HorizontalAlignment = HorizontalAlignment.Right });
        _bars.AddChild(row);
    }

    /// <summary>The labels of the bars shown (for tests and tools).</summary>
    public List<string> BarLabels()
    {
        var labels = new List<string>();
        for (int i = 0; i < _bars.GetChildCount(); i++)
            if (_bars.GetChild(i) is HBoxContainer row && row.GetChild(0) is Label label) labels.Add(label.Text);
        return labels;
    }

    /// <inheritdoc/>
    public override void _EnterTree()
    {
        if (_profiler == null) return;
        _profiler.FrameRecorded -= OnFrame;
        _profiler.FrameRecorded += OnFrame;
    }

    /// <inheritdoc/>
    public override void _ExitTree()
    {
        if (_profiler != null) _profiler.FrameRecorded -= OnFrame;
    }
}
