using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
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
/// <para>The session covers the rebinds of the user's profile (its overrides), not its settings or its layout. It ends
/// by itself, keeping what was done, when the user closes or another profile replaces the user's (a load). Given a node
/// to close with, it is canceled when that node leaves the tree: a settings screen that closes without saving puts
/// everything back. Disposing it in C# cancels it, so <c>using</c> works.</para>
/// <para>However it ends, a capture still waiting for input is canceled first, so no key pressed after the session
/// ended changes the profile. While a cancel or an undo puts rebinds back, the profile raises
/// <see cref="InputProfile.Changed"/>; calling <see cref="Undo"/>, <see cref="Commit"/> or <see cref="Cancel"/> from a
/// handler of it then throws.</para>
/// <para>One session per user, and one per profile: a profile several users share is one set of rebinds, so a session
/// covers every change made to it, whoever makes it, and no other user can begin one on it until it ends.</para>
/// </remarks>
[GlobalClass]
public sealed partial class InputRebindSession : RefCounted
{
    private readonly UserState _state;
    private InputPlayer _runtime;
    private InputProfile _profile;
    private Dictionary<string, Entry> _begin;
    private readonly List<Dictionary<string, Entry>> _undo = new();
    private Dictionary<string, Entry> _last;
    private Node _closeWith;
    private Callable _onCloseWithLeaving;
    private bool _ended, _restoring, _cancelWhenRestored;

    // One override as it was: the source (null for a cleared slot) and its saved form, to compare.
    private readonly record struct Entry(InputSource Source, string Saved);

    /// <summary>For Godot only: a session made this way is already ended.</summary>
    public InputRebindSession() => _ended = true;

    // The open session on each profile: a profile shared by several users has one at a time.
    private static readonly ConditionalWeakTable<InputProfile, InputRebindSession> OpenOnProfile = new();

    /// <summary>The open session on a profile, whichever user began it, or null.</summary>
    internal static InputRebindSession OpenOn(InputProfile profile)
        => profile != null && OpenOnProfile.TryGetValue(profile, out var session) && session.IsOpen ? session : null;

    internal InputRebindSession(UserState state, Node closeWith)
    {
        _state = state;
        _runtime = state.Runtime;
        _profile = _runtime.Profile;
        _begin = _last = Take(_profile);
        _profile.ChangedFirst += OnProfileChanged;   // before the runtime's BindingsChanged and other Changed handlers
        _runtime.ProfileReplaced += OnProfileReplaced;
        OpenOnProfile.AddOrUpdate(_profile, this);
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
    public bool HasChanges => IsOpen && !Same(_begin, _last);   // _last follows every change: no copy per read

    /// <summary>How many changes <see cref="Undo"/> can take back.</summary>
    public int UndoCount => IsOpen ? _undo.Count : 0;

    /// <summary>The rebind ids whose source differs from when the session began, sorted.</summary>
    public IReadOnlyList<string> GetChangedSlots()
    {
        var changed = new List<string>();
        if (!IsOpen) return changed;
        var now = _last;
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
        ThrowIfRestoring();
        if (!IsOpen || _undo.Count == 0) return false;
        var before = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Restore(before);
        if (_cancelWhenRestored && !_ended) Cancel();   // the screen closed while the undo ran
        return true;
    }

    /// <summary>Ends the session, keeping the rebinds. False when it had already ended.</summary>
    public bool Commit()
    {
        ThrowIfRestoring();
        if (!IsOpen) return false;
        CancelPendingCapture();
        End(committed: true);
        return true;
    }

    /// <summary>Ends the session, putting back the rebinds the user had when it began. False when it had already ended.</summary>
    public bool Cancel()
    {
        ThrowIfRestoring();
        if (!IsOpen) return false;
        CancelPendingCapture();
        if (!IsOpen) return false;   // a capture-canceled handler ended it
        try { Restore(_begin); }
        finally { End(committed: false); }   // ended even when a Changed handler throws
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

    // From the user's close, before its runtime goes: ends it as reading it afterwards would, keeping what was done.
    internal void EndForClose() => End(committed: true);

    private void OnProfileReplaced() => End(committed: true);

    private void ThrowIfRestoring()
    {
        if (_restoring)
            throw new InvalidOperationException("The rebinding session is putting rebinds back: undo, commit or cancel it after the profile's Changed handlers return.");
    }

    // A capture still waiting would change the profile after the session ended: canceled first (it raises
    // RebindCaptureCanceled as usual, as SessionEnded).
    private void CancelPendingCapture()
    {
        if (IsInstanceValid(_runtime) && _runtime.IsCapturing) _runtime.CancelCapture(RebindCaptureCancelReason.SessionEnded);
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
        // From a Changed handler while rebinds are put back: canceled as soon as that is done (a cancel ends anyway).
        if (_restoring)
        {
            _cancelWhenRestored = true;
            return;
        }
        Cancel();
    }

    // A Changed handler may replace the profile or close the user meanwhile, which ends the session: the restore keeps
    // to the profile it began on, and an ended session keeps no snapshot.
    private void Restore(Dictionary<string, Entry> to)
    {
        var profile = _profile;
        _restoring = true;
        try
        {
            profile.Batch(() =>
            {
                foreach (var id in new List<string>(profile.OverriddenIds))
                    if (!to.ContainsKey(id)) profile.RemoveOverride(id);
                foreach (var (id, entry) in to)
                    if (!profile.TryPeekOverride(id, out var current) || Saved(current) != entry.Saved) profile.SetOverride(id, entry.Source);
            });
        }
        finally { _restoring = false; }
        if (!_ended) _last = Take(profile);
    }

    private void End(bool committed)
    {
        if (_ended) return;
        _ended = true;
        // However it ends (a commit, a cancel, the user closing, another profile): a capture still waiting is canceled
        // first, so no key pressed afterwards changes the profile, this one or the one that replaced it.
        CancelPendingCapture();
        if (_profile != null)
        {
            _profile.ChangedFirst -= OnProfileChanged;
            if (OpenOnProfile.TryGetValue(_profile, out var open) && open == this) OpenOnProfile.Remove(_profile);
        }
        if (IsInstanceValid(_runtime)) _runtime.ProfileReplaced -= OnProfileReplaced;
        _runtime = null;
        if (_state?.RebindSession == this) _state.RebindSession = null;
        if (_closeWith != null && IsInstanceValid(_closeWith) && _closeWith.IsConnected(Node.SignalName.TreeExiting, _onCloseWithLeaving))
            _closeWith.Disconnect(Node.SignalName.TreeExiting, _onCloseWithLeaving);
        _closeWith = null;
        // Nothing reads them once ended: let go of the profile and its snapshots.
        _undo.Clear();
        _undo.TrimExcess();
        _profile = null;
        _begin = _last = null;
        EmitSignal(SignalName.Ended, committed);
    }

    private static Dictionary<string, Entry> Take(InputProfile profile)
    {
        var all = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var id in profile.OverriddenIds)
        {
            profile.TryPeekOverride(id, out var source);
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

    /// <summary>GDScript: takes back the latest change. False when there is none (and, with an error, while rebinds are being put back).</summary>
    public bool undo() => NotRestoring("undo") && Undo();

    /// <summary>GDScript: ends the session, keeping the rebinds. False when it had ended (and, with an error, while rebinds are being put back).</summary>
    public bool commit() => NotRestoring("commit") && Commit();

    /// <summary>GDScript: ends the session, putting the rebinds back. False when it had ended (and, with an error, while rebinds are being put back).</summary>
    public bool cancel() => NotRestoring("cancel") && Cancel();

    // C# throws from a profile Changed handler while rebinds are put back; GDScript is told instead.
    private bool NotRestoring(string method)
    {
        if (!_restoring) return true;
        GD.PushError($"[GodotEnhancedInput] rebinding session.{method}: the session is putting rebinds back; call it after the profile's Changed handlers return.");
        return false;
    }
}
