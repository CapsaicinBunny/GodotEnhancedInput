using System;
using System.Collections.Generic;
using System.Text;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A debug overlay: shows <see cref="InputUserDiagnostics.DescribeState"/> for one user (<see cref="User"/> set in code,
/// else the <see cref="InputUserNode"/> at <see cref="UserNode"/>) or, with neither set, for every user of its host,
/// refreshed every frame, with the most recent action events underneath. Toggle it with <see cref="ToggleKey"/> (F3 by
/// default); the key is not consumed. Drop it into any scene. An adapter (api-proposal.md §6) built on the public user
/// API only.
/// </summary>
[GlobalClass]
public partial class InputDebugOverlay : CanvasLayer
{
    /// <summary>The <see cref="InputUserNode"/> whose user to show (when <see cref="User"/> is not set); empty: every user of the host.</summary>
    [Export] public NodePath UserNode { get; set; } = new();

    /// <summary>Physical key that shows and hides the overlay. <see cref="Key.None"/> disables it.</summary>
    [Export] public Key ToggleKey { get; set; } = Key.F3;

    /// <summary>Whether the overlay starts visible.</summary>
    [Export] public bool StartVisible { get; set; }

    /// <summary>List only actions that are not idle.</summary>
    [Export] public bool OnlyActiveActions { get; set; }

    /// <summary>How many recent events to keep.</summary>
    [Export(PropertyHint.Range, "0,100,1")] public int HistoryLength { get; set; } = 12;

    /// <summary>Font size of the overlay text.</summary>
    [Export] public int FontSize { get; set; } = 12;

    private UserRef _user;

    /// <summary>The user to show, set in code; wins over <see cref="UserNode"/>. Kept by its id: a disposed handle does not lose it.</summary>
    public InputUser User
    {
        get => _user.Get();
        set => _user = UserRef.Of(value);
    }

    /// <summary>The host whose users are shown when no user is set; defaults to <see cref="EnhancedInput.Instance"/>.</summary>
    public EnhancedInput Host { get; set; }

    /// <summary>The text shown (also when hidden, after <see cref="Refresh"/>).</summary>
    public string Text { get; private set; } = string.Empty;

    /// <summary>Recent events, oldest first.</summary>
    public IReadOnlyList<string> History => _history;

    private readonly List<string> _history = new();
    private readonly Dictionary<InputUserId, (UserRef User, Action<ActionEventArgs> Handler)> _handlers = new();
    private readonly List<InputUser> _targets = new();
    private PanelContainer _panel;
    private Label _label;

    /// <summary>Creates the overlay (it draws above the game's usual layers, on layer 100).</summary>
    public InputDebugOverlay()
    {
        Layer = 100;
    }

    /// <inheritdoc/>
    public override void _Ready()
    {
        _panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Position = new Vector2(8, 8) };
        _panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0f, 0f, 0f, 0.7f), ContentMarginLeft = 8, ContentMarginRight = 8, ContentMarginTop = 6, ContentMarginBottom = 6 });
        _label = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        _label.AddThemeFontSizeOverride("font_size", FontSize);
        var mono = new SystemFont { FontNames = new[] { "monospace", "Consolas", "Menlo", "DejaVu Sans Mono" } };
        _label.AddThemeFontOverride("font", mono);
        _panel.AddChild(_label);
        AddChild(_panel);
        Visible = StartVisible;
    }

    /// <inheritdoc/>
    public override void _ExitTree() => Unwatch(_ => true);

    /// <inheritdoc/>
    public override void _Input(InputEvent @event)
    {
        if (ToggleKey != Key.None && @event is InputEventKey { Pressed: true, Echo: false } key
            && (key.PhysicalKeycode == ToggleKey || key.PhysicalKeycode == Key.None && key.Keycode == ToggleKey))
            Visible = !Visible;
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (Visible) Refresh();
    }

    /// <summary>Rebuilds <see cref="Text"/> (and the label) from the current state.</summary>
    public void Refresh()
    {
        _targets.Clear();
        bool one = _user.IsSet || UserNode != null && !UserNode.IsEmpty;
        var host = Host ?? EnhancedInput.Instance;
        if (one)
        {
            if (InputUserNode.Resolve(this, _user, UserNode) is { } user) _targets.Add(user);
        }
        else if (host != null && IsInstanceValid(host)) _targets.AddRange(host.Users);

        Unwatch(id => !_targets.Exists(u => u.Id == id));
        foreach (var user in _targets) Watch(user);

        var text = new StringBuilder();
        if (_targets.Count == 0)
            text.AppendLine(one ? "No open user." : host == null || !IsInstanceValid(host) ? "No EnhancedInput host." : "No users.");
        foreach (var user in _targets) text.Append(user.Diagnostics.DescribeState(OnlyActiveActions));
        if (HistoryLength > 0 && _history.Count > 0)
        {
            text.AppendLine("recent events:");
            foreach (var line in _history) text.Append("    ").AppendLine(line);
        }
        Text = text.ToString();
        if (_label != null) _label.Text = Text;
    }

    // Watched by id: the user's events reach the overlay whatever becomes of the handle it was found through.
    private void Watch(InputUser user)
    {
        if (_handlers.ContainsKey(user.Id)) return;
        Action<ActionEventArgs> handler = Record;
        _handlers[user.Id] = (UserRef.Of(user), handler);
        user.ActionEvent += handler;
    }

    private void Unwatch(Predicate<InputUserId> which)
    {
        bool any = false;
        foreach (var id in _handlers.Keys)
            if (which(id)) { any = true; break; }
        if (!any) return;   // the usual frame: nothing to let go, nothing allocated
        var gone = new List<InputUserId>();
        foreach (var id in _handlers.Keys)
            if (which(id)) gone.Add(id);
        foreach (var id in gone)
        {
            var (user, handler) = _handlers[id];
            var live = user.Get();
            if (live != null) live.ActionEvent -= handler;   // a closed user dropped it by itself
            _handlers.Remove(id);
        }
    }

    private void Record(ActionEventArgs e)
    {
        if (e.Event == ActionEvents.Ongoing || HistoryLength <= 0) return;
        var user = e.User;
        _history.Add($"{user?.Name} t{user?.Diagnostics.TickCount} {e.Action?.Name} {e.Event} {e.Value}");
        while (_history.Count > HistoryLength) _history.RemoveAt(0);
    }

    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    /// <summary>GDScript: the user set in code, or null.</summary>
    public InputUser get_user() => User;

    /// <summary>GDScript: shows one user (null: the <see cref="UserNode"/>'s, else every user of the host).</summary>
    public void set_user(InputUser user) => User = user;

    /// <summary>GDScript: the host set in code, or null (the autoload).</summary>
    public EnhancedInput get_host() => Host;

    /// <summary>GDScript: the host whose users are shown when no user is set (null: the autoload).</summary>
    public void set_host(EnhancedInput host) => Host = host;

    /// <summary>GDScript: rebuilds the text from the current state (<see cref="Refresh"/>), also while hidden.</summary>
    public void refresh() => Refresh();

    /// <summary>GDScript: the text shown, as of the last refresh (<see cref="Text"/>).</summary>
    public string get_text() => Text;

    /// <summary>GDScript: the recent events, oldest first (<see cref="History"/>), a copy.</summary>
    public string[] get_history() => _history.ToArray();
}
