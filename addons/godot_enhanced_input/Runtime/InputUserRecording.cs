using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's recording and replay (api-proposal.md §2.3, module "Recording &amp; replay"): its input and time steps,
/// recorded tick by tick and replayed to the same values, phases and events; live input is ignored during a replay.
/// Explicit owners are not recorded (§2.6): a replay sets them again. A handle under the lifecycle contract of the
/// user's feature objects.
/// </summary>
[GlobalClass]
public sealed partial class InputUserRecording : RefCounted, IUserFeature
{
    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserRecording() => _a = new FeatureAccess(this, null, nameof(InputUserRecording));

    internal InputUserRecording(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserRecording));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => FeatureSignals;

    internal static readonly StringName[] FeatureSignals = { SignalName.ReplayFinished };

    internal static void Forward(InputPlayer runtime, UserState state)
        => runtime.ReplayFinished += () => (state.IsOpen ? state.ExistingFeature<InputUserRecording>() : null)?.EmitSignal(SignalName.ReplayFinished);

    /// <summary>Raised when a replay reached its end (or was stopped).</summary>
    [Signal] public delegate void ReplayFinishedEventHandler();

    /// <summary>The user (its tombstone once closed).</summary>
    public InputUser User => _a.User;

    /// <summary>Whether the user's input is being recorded.</summary>
    public bool IsRecording => _a.Reading?.IsRecording ?? false;

    /// <summary>Whether a recording is being replayed into the user.</summary>
    public bool IsReplaying => _a.Reading?.IsReplaying ?? false;

    /// <summary>How many recorded ticks the replay has played.</summary>
    public int ReplayPosition => _a.Reading?.ReplayPosition ?? 0;

    /// <summary>Starts recording the user's input from the next tick.</summary>
    [UserChange]
    public InputRecording Start(string notes = null) => _a.Changing().StartRecording(notes);

    /// <summary>Stops recording and returns what was recorded (null when nothing was).</summary>
    [UserChange]
    public InputRecording Stop() => _a.Changing().StopRecording();

    /// <summary>Replays a recording into the user, one recorded tick per tick; live input is ignored until it ends.</summary>
    [UserChange]
    public void StartReplay(InputRecording recording)
    {
        ArgumentNullException.ThrowIfNull(recording);
        _a.Changing().StartReplay(recording);
    }

    /// <summary>Stops a replay; what it held is released.</summary>
    [UserChange]
    public void StopReplay() => _a.Changing().StopReplay();

    // ------------------------------------------------------------------
    //  GDScript: recordings travel as files (an InputRecording is a C# object)
    // ------------------------------------------------------------------

    /// <summary>GDScript: the user.</summary>
    [UserRead]
    public InputUser get_user() => User;

    /// <summary>GDScript: whether the user is being recorded.</summary>
    [UserRead]
    public bool is_recording() => IsRecording;

    /// <summary>GDScript: whether a replay runs.</summary>
    [UserRead]
    public bool is_replaying() => IsReplaying;

    /// <summary>GDScript: how many recorded ticks the replay has played.</summary>
    [UserRead]
    public int get_replay_position() => ReplayPosition;

    /// <summary>GDScript: starts recording (<paramref name="notes"/> may be empty). False, with an error, on a closed user.</summary>
    [UserChange]
    public bool start(string notes)
    {
        if (!_a.Open("start")) return false;
        Start(string.IsNullOrEmpty(notes) ? null : notes);
        return true;
    }

    /// <summary>
    /// GDScript: stops recording and saves it to <paramref name="path"/> ("" to drop it). Godot's error code: OK when
    /// saved or dropped, ERR_DOES_NOT_EXIST when nothing was recorded, ERR_UNAVAILABLE on a closed user.
    /// </summary>
    [UserChange]
    public int stop(string path)
    {
        if (!_a.Open("stop")) return (int)Error.Unavailable;
        var recording = Stop();
        if (recording == null) return (int)Error.DoesNotExist;
        return string.IsNullOrEmpty(path) ? (int)Error.Ok : (int)recording.Save(path);
    }

    /// <summary>GDScript: replays a recording file into the user. False, with an error, when it cannot be read.</summary>
    [UserChange]
    public bool replay_file(string path)
    {
        if (!_a.Open("replay_file")) return false;
        var recording = InputRecording.Load(path);
        if (recording == null)
        {
            GD.PushError($"[GodotEnhancedInput] recording.replay_file: no recording could be read from \"{path}\".");
            return false;
        }
        StartReplay(recording);
        return true;
    }

    /// <summary>GDScript: stops a replay.</summary>
    [UserChange]
    public bool stop_replay()
    {
        if (!_a.Open("stop_replay")) return false;
        StopReplay();
        return true;
    }
}
