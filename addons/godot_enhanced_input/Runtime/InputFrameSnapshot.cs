using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// An immutable copy of every action state a user holds: its tick, input time and delta, and an
/// <see cref="ActionSnapshot"/> per action. <see cref="InputUser.CaptureTick"/> captures the latest completed tick, with
/// that tick's counts and event log; <see cref="InputFrame.Capture"/> captures one loop's latest publication, with the
/// counts and events since the publication before it, exactly as that frame reads (<see cref="IsPublication"/>).
/// Opt-in, and it allocates: for rollback checks, desync reports, debugging and tests. The ordinary reads
/// (<see cref="InputUser.IsTriggered"/>, <see cref="InputUser.Read"/>…) allocate nothing and need none of it.
/// </summary>
/// <remarks>
/// A capture records what the actions were; it does not restore them. A game that rolls back keeps its own state and
/// compares or replays input (<see cref="InputRecording"/>) to reach the same actions again.
/// </remarks>
[GlobalClass]
public sealed partial class InputFrameSnapshot : RefCounted
{
    private readonly UserState _owner;
    private readonly List<ActionSnapshot> _actions;
    private readonly System.Collections.ObjectModel.ReadOnlyCollection<ActionSnapshot> _actionsView;

    /// <summary>For Godot only: an empty capture.</summary>
    public InputFrameSnapshot()
    {
        _actions = new List<ActionSnapshot>();
        _actionsView = _actions.AsReadOnly();
    }

    internal InputFrameSnapshot(UserState owner, ulong tick, double inputTime, double delta, List<ActionSnapshot> actions)
        : this(owner, tick, inputTime, delta, actions, false, InputLoop.Process, 0) { }

    internal InputFrameSnapshot(UserState owner, ulong tick, double inputTime, double delta, List<ActionSnapshot> actions,
        bool publication, InputLoop loop, ulong epoch)
    {
        _owner = owner;
        IsPublication = publication;
        Loop = loop;
        Epoch = epoch;
        Tick = tick;
        InputTime = inputTime;
        Delta = delta;
        _actions = actions ?? new List<ActionSnapshot>();
        _actionsView = _actions.AsReadOnly();   // the list is the capture's own: nothing outside it holds it
    }

    /// <summary>The user captured (its tombstone once closed).</summary>
    public InputUser User => _owner?.View();

    /// <summary>
    /// True when this is a loop's publication (<see cref="InputFrame.Capture"/>): what <see cref="Loop"/>'s frame read,
    /// events since the publication before it. False when it is the latest tick (<see cref="InputUser.CaptureTick"/>).
    /// </summary>
    public bool IsPublication { get; }

    /// <summary>The loop whose publication this is (meaningful only when <see cref="IsPublication"/>).</summary>
    public InputLoop Loop { get; }

    /// <summary>The publication's <see cref="InputFrame.Epoch"/> (0 for a tick capture, and before the first publication).</summary>
    public ulong Epoch { get; }

    /// <summary>The user's tick count when it was captured, or for a publication the tick it was made after (0 before the first tick, and for a closed user).</summary>
    public ulong Tick { get; }

    /// <summary>The user's input time, in seconds (the sum of tick deltas).</summary>
    public double InputTime { get; }

    /// <summary>The latest tick's delta, in seconds.</summary>
    public double Delta { get; }

    /// <summary>Every action the user held a state for (for a publication: when its loop published), in the order the user lists them.</summary>
    public IReadOnlyList<ActionSnapshot> Actions => _actionsView;

    /// <summary>The action's state in this capture, or null when the user held none for it.</summary>
    public ActionSnapshot GetState(EnhancedInputAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        foreach (var snapshot in _actions)
            if (ReferenceEquals(snapshot.Action, action)) return snapshot;
        return null;
    }

    /// <summary>One line per action that is not idle or changed this tick, after a heading with the tick and its time.</summary>
    public string ToText()
    {
        var text = new System.Text.StringBuilder();
        if (IsPublication) text.Append(System.Globalization.CultureInfo.InvariantCulture, $"{Loop} publication {Epoch}, ");
        text.Append(System.Globalization.CultureInfo.InvariantCulture, $"tick {Tick} at {InputTime:0.####}s (delta {Delta:0.####}s)");
        foreach (var snapshot in _actions)
            if (snapshot.Phase != TriggerPhase.Idle || snapshot.Events != ActionEvents.None || snapshot.IsInputDown)
                text.Append('\n').Append(snapshot);
        return text.ToString();
    }

    /// <inheritdoc/>
    public override string ToString() => IsPublication
        ? $"InputFrameSnapshot({Loop} publication {Epoch}, tick {Tick}, {_actions.Count} actions)"
        : $"InputFrameSnapshot(tick {Tick}, {_actions.Count} actions)";

    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    /// <summary>GDScript: the user captured.</summary>
    public InputUser get_user() => User;

    /// <summary>GDScript: <see cref="IsPublication"/>.</summary>
    public bool is_publication() => IsPublication;

    /// <summary>GDScript: <see cref="Loop"/> (0 physics, 1 process).</summary>
    public int get_loop() => (int)Loop;

    /// <summary>GDScript: <see cref="Epoch"/>.</summary>
    public long get_epoch() => (long)Epoch;

    /// <summary>GDScript: the tick it was captured at.</summary>
    public long get_tick() => (long)Tick;

    /// <summary>GDScript: the input time it was captured at.</summary>
    public double get_input_time() => InputTime;

    /// <summary>GDScript: the latest tick's delta.</summary>
    public double get_delta() => Delta;

    /// <summary>
    /// GDScript: an action's state (an action, its id or its name) as <c>user.get_state</c> gives it, or null. A string
    /// is looked up like <see cref="InputUser.FindAction"/>, among the captured actions: an exact id first, then a former
    /// id, then a name; a name two captured actions share is an error (null).
    /// </summary>
    public Godot.Collections.Dictionary get_state(Variant action)
        => ScriptReads.Action(action, Find, "get_state") is { } a && GetState(a) is { } s ? ScriptValues.SnapshotData(s) : null;

    /// <summary>GDScript: every action's state, as Dictionaries.</summary>
    public Godot.Collections.Array get_actions()
    {
        var all = new Godot.Collections.Array();
        foreach (var snapshot in _actions) all.Add(ScriptValues.SnapshotData(snapshot));
        return all;
    }

    /// <summary>GDScript: <see cref="ToText"/>.</summary>
    public string to_text() => ToText();

    // The user's lookup rules over the capture's own actions: an exact id first, then a former id, then a name (an
    // ambiguous name is an ArgumentException, reported as an error by ScriptReads, as it is for the user).
    private EnhancedInputAction Find(string idOrName)
    {
        var candidates = new List<EnhancedInputAction>(_actions.Count);
        foreach (var snapshot in _actions) candidates.Add(snapshot.Action);
        return InputUser.Lookup(candidates, idOrName, a => a?.Id, a => a?.FormerIds, a => a?.Name, "action");
    }
}
