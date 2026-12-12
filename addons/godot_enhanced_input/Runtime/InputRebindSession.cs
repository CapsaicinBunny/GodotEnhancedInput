using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A transaction around a user's rebinds, for a settings menu: begun with
/// <see cref="InputUserRebinding.BeginSession"/>, ended with <see cref="Commit"/> or <see cref="Cancel"/>. Rebind as
/// always while it is open, through <see cref="InputUserRebinding"/> (rebinds, captures, clears, resets, the swaps and
/// clears a conflict policy makes): every change applies at once, so slots, conflicts and prompts preview it, and each
/// one is a step <see cref="Undo"/> takes back. <see cref="Cancel"/> puts back the rebinds the user had when the
/// session began; <see cref="Commit"/> keeps them (save them with <see cref="InputUserProfiles.Save"/>).
/// </summary>
/// <remarks>
/// The session covers the rebinds of the user's profile (its overrides), not its settings or its layout. It ends by
/// itself, keeping what was done, when the user closes or another profile replaces the user's (a load). Given a node
/// to close with, it is canceled when that node leaves the tree: a settings screen that closes without saving puts
/// everything back. One session per user at a time. Disposing it in C# cancels it, so <c>using</c> works.
/// </remarks>
[GlobalClass]
public sealed partial class InputRebindSession : RefCounted
{
    private readonly UserState _state;
    private readonly InputProfile _profile;
    private readonly Dictionary<string, Entry> _begin;
    private readonly List<Dictionary<string, Entry>> _undo = new();
    private Dictionary<string, Entry> _last;
    private Node _closeWith;
    private Callable _onCloseWithLeaving;
    private bool _ended, _restoring;

    // One override as it was: the source (null for a cleared slot) and its saved form, to compare.
    private readonly record struct Entry(InputSource Source, string Saved);

    /// <summary>For Godot only: a session made this way is already ended.</summary>
    public InputRebindSession() => _ended = true;

    internal InputRebindSession(UserState state, Node closeWith)
    {
        _state = state;
        _profile = state.Runtime.Profile;
        _begin = _last = Take(_profile);
        _profile.Changed += OnProfileChanged;
        if (closeWith != null && IsInstanceValid(closeWith))
        {
            _closeWith = closeWith;
            _onCloseWithLeaving = Callable.From(OnCloseWithLeaving);
            closeWith.Connect(Node.SignalName.TreeExiting, _onCloseWithLeaving, (uint)ConnectFlags.OneShot);
        }
    }

    /// <summary>Raised once when the session ends: <paramref name="committed"/> is false for a cancel.</summary>
    [Signal] public delegate void EndedEventHandler(bool committed);

    /// <summary>The user (its tombstone once closed); null for a session made by Godot.</summary>
    public InputUser User => _state?.View();

    /// <summary>
    /// True until <see cref="Commit"/>, <see cref="Cancel"/>, the user closing or another profile replacing the user's.
    /// </summary>
    public bool IsOpen => CheckOpen();

    /// <summary>Whether the rebinds differ from those the user had when the session began.</summary>
    public bool HasChanges => IsOpen && !Same(_begin, Take(_profile));

    /// <summary>How many changes <see cref="Undo"/> can take back.</summary>
    public int UndoCount => IsOpen ? _undo.Count : 0;

    /// <summary>The rebind ids whose source differs from when the session began, sorted.</summary>
    public IReadOnlyList<string> GetChangedSlots()
    {
        var changed = new List<string>();
        if (!IsOpen) return changed;
        var now = Take(_profile);
        foreach (var (id, entry) in now)
            if (!_begin.TryGetValue(id, out var before) || before.Saved != entry.Saved) changed.Add(id);
        foreach (var id in _begin.Keys)
            if (!now.ContainsKey(id)) changed.Add(id);
        changed.Sort(StringComparer.Ordinal);
        return changed;
    }

    /// <summary>Takes back the latest change made while the session was open. False when there is none.</summary>
    public bool Undo()
    {
        if (!IsOpen || _undo.Count == 0) return false;
        var before = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Restore(before);
        return true;
    }

    /// <summary>Ends the session, keeping the rebinds. False when it had already ended.</summary>
    public bool Commit()
    {
        if (!IsOpen) return false;
        End(committed: true);
        return true;
    }

    /// <summary>Ends the session, putting back the rebinds the user had when it began. False when it had already ended.</summary>
    public bool Cancel()
    {
        if (!IsOpen) return false;
        Restore(_begin);
        End(committed: false);
        return true;
    }

    // ------------------------------------------------------------------

    private bool CheckOpen()
    {
        if (_ended) return false;
        // The user closed, or a load replaced its profile: what was done stays, and the session is over.
        if (_state is not { IsOpen: true } || !ReferenceEquals(_state.Runtime?.Profile, _profile))
        {
            End(committed: true);
            return false;
        }
        return true;
    }

    private void OnProfileChanged()
    {
        if (_restoring || !CheckOpen()) return;
        var now = Take(_profile);
        if (Same(_last, now)) return;   // a setting or the layout: not a rebind
        _undo.Add(_last);
        _last = now;
    }

    private void OnCloseWithLeaving()
    {
        _closeWith = null;
        Cancel();
    }

    private void Restore(Dictionary<string, Entry> to)
    {
        _restoring = true;
        try
        {
            _profile.Batch(() =>
            {
                foreach (var id in new List<string>(_profile.OverriddenIds))
                    if (!to.ContainsKey(id)) _profile.RemoveOverride(id);
                foreach (var (id, entry) in to)
                    if (!_profile.TryGetOverride(id, out var current) || Saved(current) != entry.Saved) _profile.SetOverride(id, entry.Source);
            });
        }
        finally { _restoring = false; }
        _last = Take(_profile);
    }

    private void End(bool committed)
    {
        if (_ended) return;
        _ended = true;
        _profile.Changed -= OnProfileChanged;
        if (_state?.RebindSession == this) _state.RebindSession = null;
        if (_closeWith != null && IsInstanceValid(_closeWith) && _closeWith.IsConnected(Node.SignalName.TreeExiting, _onCloseWithLeaving))
            _closeWith.Disconnect(Node.SignalName.TreeExiting, _onCloseWithLeaving);
        _closeWith = null;
        _undo.Clear();
        EmitSignal(SignalName.Ended, committed);
    }

    private static Dictionary<string, Entry> Take(InputProfile profile)
    {
        var all = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var id in profile.OverriddenIds)
        {
            profile.TryGetOverride(id, out var source);
            all[id] = new Entry(source == null ? null : (InputSource)source.Duplicate(true), Saved(source));
        }
        return all;
    }

    private static string Saved(InputSource source) => source == null ? string.Empty : InputSourceJson.ToJson(source)?.ToJsonString() ?? string.Empty;

    private static bool Same(Dictionary<string, Entry> a, Dictionary<string, Entry> b)
    {
        if (a.Count != b.Count) return false;
        foreach (var (id, entry) in a)
            if (!b.TryGetValue(id, out var other) || other.Saved != entry.Saved) return false;
        return true;
    }

    /// <summary>Cancels an open session, then disposes the wrapper (Godot's), so <c>using</c> cancels it.</summary>
    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing && !_ended) Cancel();
        }
        finally { base.Dispose(disposing); }
    }

    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    /// <summary>GDScript: the user.</summary>
    public InputUser get_user() => User;

    /// <summary>GDScript: whether the session is open (see <see cref="IsOpen"/>).</summary>
    public bool is_open() => IsOpen;

    /// <summary>GDScript: whether the rebinds differ from when it began.</summary>
    public bool has_changes() => HasChanges;

    /// <summary>GDScript: how many changes <c>undo()</c> can take back.</summary>
    public int get_undo_count() => UndoCount;

    /// <summary>GDScript: the rebind ids changed since it began.</summary>
    public string[] get_changed_slots() => new List<string>(GetChangedSlots()).ToArray();

    /// <summary>GDScript: takes back the latest change.</summary>
    public bool undo() => Undo();

    /// <summary>GDScript: ends the session, keeping the rebinds.</summary>
    public bool commit() => Commit();

    /// <summary>GDScript: ends the session, putting the rebinds back.</summary>
    public bool cancel() => Cancel();
}
