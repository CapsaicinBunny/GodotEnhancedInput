using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// A user's recording and replay: its input and time steps,
/// recorded tick by tick and replayed to the same values, phases and events; live input is ignored during a replay.
/// Explicit owners are not recorded (§2.6): a replay sets them again. A handle under the lifecycle contract of the
/// user's feature objects.
/// </summary>
[GlobalClass]
public sealed partial class InputUserRecording : RefCounted, IUserFeature
{
    // Before Godot's constructor: the first plugin object holds the plugin's scripts (ScriptRetention,
    // a workaround for godotengine/godot#109711).
    [IgnoreMember] private readonly bool _pluginScriptsHeld = ScriptRetention.Ensure();

    private readonly FeatureAccess _a;

    /// <summary>For Godot only: belongs to no user.</summary>
    public InputUserRecording() => _a = new FeatureAccess(this, null, nameof(InputUserRecording));

    internal InputUserRecording(UserState state) => _a = new FeatureAccess(this, state, nameof(InputUserRecording));

    FeatureAccess IUserFeature.Access => _a;

    StringName[] IUserFeature.Signals => FeatureSignals;

    internal static readonly StringName[] FeatureSignals = { SignalName.ReplayFinished };

    internal static void Forward(InputPlayer runtime, UserState state)
        => runtime.ReplayFinished += () => FeatureAccess.Signaled<InputUserRecording>(state)?.EmitSignal(SignalName.ReplayFinished);

    /// <summary>Raised when a replay reached its end (or was stopped).</summary>
    [Signal] public delegate void ReplayFinishedEventHandler();

    /// <summary>The user (its tombstone once closed).</summary>
    [IgnoreMember]
    public InputUser User => _a.User;

    /// <summary>Whether the user's input is being recorded.</summary>
    [IgnoreMember]
    public bool IsRecording => _a.Reading?.IsRecording ?? false;

    /// <summary>Whether a recording is being replayed into the user.</summary>
    [IgnoreMember]
    public bool IsReplaying => _a.Reading?.IsReplaying ?? false;

    /// <summary>How many recorded ticks the replay has played.</summary>
    [IgnoreMember]
    public int ReplayPosition => _a.Reading?.ReplayPosition ?? 0;

    /// <summary>Starts recording the user's input from the next tick.</summary>
    [UserChange]
    [ScriptBind("start", Via = nameof(ScriptStart))]
    public InputRecording Start(string notes = null) => _a.Changing().StartRecording(notes);

    /// <summary>Stops recording and returns what was recorded (null when nothing was).</summary>
    [UserChange]
    [ScriptBind("stop", Via = nameof(ScriptStop), Refused = "Error.Unavailable")]
    public InputRecording Stop() => _a.Changing().StopRecording();

    /// <summary>Replays a recording into the user, one recorded tick per tick; live input is ignored until it ends.</summary>
    [UserChange]
    [ScriptBind("replay_file", Via = nameof(ScriptReplayFile))]
    public void StartReplay(InputRecording recording)
    {
        ArgumentNullException.ThrowIfNull(recording);
        _a.Changing().StartReplay(recording);
    }

    /// <summary>Stops a replay; what it held is released.</summary>
    [IgnoreMember]
    [UserChange]
    public void StopReplay() => _a.Changing().StopReplay();

    // ------------------------------------------------------------------
    //  GDScript: InputRecording is a plain C# object, so scripts record to and replay from files. Generated from the
    //  members above through these adapters; a closed user answers false or ERR_UNAVAILABLE, with an error.
    // ------------------------------------------------------------------

    // start: notes may be empty (none); whether recording started.
    [IgnoreMember]
    private bool ScriptStart(string notes, string method)
    {
        Start(string.IsNullOrEmpty(notes) ? null : notes);
        return true;
    }

    // stop: stops recording and saves it to path ("": not saved); ERR_DOES_NOT_EXIST when nothing was recorded, else the save's error code.
    [IgnoreMember]
    private Error ScriptStop(string path, string method)
    {
        var recording = Stop();
        if (recording == null) return Error.DoesNotExist;
        return string.IsNullOrEmpty(path) ? Error.Ok : recording.Save(path);
    }

    // replay_file: replays a recording read from a file; false, with an error, when none could be read.
    [IgnoreMember]
    private bool ScriptReplayFile(string path, string method)
    {
        _a.Changing();
        if (InputRecording.Load(path) is not { } recording)
        {
            _a.Error(method, $"no recording could be read from \"{path}\".");
            return false;
        }
        StartReplay(recording);
        return true;
    }
}
