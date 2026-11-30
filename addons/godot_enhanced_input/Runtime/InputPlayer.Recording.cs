using Godot;

namespace GodotEnhancedInput;

public partial class InputPlayer
{
    /// <summary>Emitted when a replay started with <see cref="StartReplay"/> has played its last tick (or was stopped).</summary>
    [Signal] public delegate void ReplayFinishedEventHandler();

    private InputRecording _recording;
    private RecordedTick _recordingPending;
    private InputRecording _replay;
    private int _replayIndex;
    private bool _replayFeeding;
    private bool _replayEndsThisTick;
    private double _replayClock;   // seconds of the replay played so far (stamps replayed samples)

    /// <summary>Whether input is being recorded.</summary>
    public bool IsRecording => _recording != null;

    /// <summary>Whether a recording is being replayed (live input is ignored meanwhile).</summary>
    public bool IsReplaying => _replay != null;

    /// <summary>The next tick of the replay to play (0-based).</summary>
    public int ReplayPosition => _replayIndex;

    /// <summary>
    /// Starts recording everything this player receives (events, virtual controls, injections) and the
    /// time step of every tick. For an exact replay, start while nothing is held (e.g. at level start)
    /// and replay into a player with the same contexts, mode, profile and settings.
    /// </summary>
    public InputRecording StartRecording(string notes = null)
    {
        _recording = new InputRecording { Notes = notes ?? string.Empty };
        _recordingPending = new RecordedTick();
        // Enum actions remember their option between ticks: the replay starts from the same selections.
        foreach (var pair in _states)
            if (pair.Key.ValueKind == ActionValueKind.Enum && pair.Value.EnumIndex >= 0)
                _recordingPending.Inputs.Add(new RecordedInput { Kind = RecordedInputKind.EnumInitial, Name = pair.Key.Id, ValueKind = pair.Value.EnumIndex, Stamp = Raw.Clock() });
        return _recording;
    }

    /// <summary>Stops recording and returns the recording (input received after the last tick is dropped).</summary>
    public InputRecording StopRecording()
    {
        var recording = _recording;
        _recording = null;
        _recordingPending = null;
        return recording;
    }

    /// <summary>
    /// Plays a recording back from the next tick on: each <see cref="Tick"/> feeds one recorded tick's
    /// input and uses its recorded time step instead of the one passed in. Raw input is cleared first;
    /// live input, motion sensors and InputMap polling are ignored until the replay ends.
    /// </summary>
    public void StartReplay(InputRecording recording)
    {
        if (recording == null) return;
        StopRecording();
        ClearRawInput(InputEndReason.Replay);
        Raw.Frozen = true;   // live cut-offs (disconnects, focus loss) do not reach the replayed state
        _replayClock = 0;
        _replay = recording;
        _replayIndex = 0;
        _replayEndsThisTick = false;
        if (recording.Ticks.Count == 0) FinishReplay();
    }

    /// <summary>Stops a replay early. Live input is accepted again.</summary>
    public void StopReplay()
    {
        if (_replay == null) return;
        FinishReplay();
    }

    private void FinishReplay()
    {
        // Whatever the replay still held ends, as cut off by the replay (natural end or stopped early).
        Raw.Frozen = false;
        if (_replay != null) ClearRawInput(InputEndReason.Replay);
        _replay = null;
        _replayIndex = 0;
        _replayEndsThisTick = false;
        EmitSignal(SignalName.ReplayFinished);
    }

    /// <summary>
    /// A backend device control reaching this player: ignored during a replay, recorded while recording,
    /// like every other input.
    /// </summary>
    internal void ReceiveDeviceControl(in SourceKey key, Vector4 value, bool tracked = false)
    {
        if (LiveInputBlocked) return;
        if (_recording != null) _recordingPending.Inputs.Add(new RecordedInput { Kind = RecordedInputKind.DeviceControl, Name = key.Name, Device = key.Device, Value = value, Tracked = tracked, Stamp = Raw.Clock() });
        if (tracked) Raw.MarkTracked(key);
        Raw.Set(key, value);
        if (!tracked) TrackCustomDevice(key, value);
    }

    private uint _poseSequence;
    private readonly System.Collections.Generic.Dictionary<(string Type, string Pose, int Device), SourceKey[]> _poseKeys = new();

    private static readonly string[] PoseParts = { "/position", "/orientation", "/rotation", "/linear_velocity", "/angular_velocity" };

    /// <summary>
    /// A backend committed a whole pose: every part is written as one sample with one sequence number (see
    /// <see cref="RawInputState.BeginSample"/>); untracked parts are cut off. Ignored during a replay, recorded while recording.
    /// </summary>
    internal void ReceivePose(string deviceType, int device, string poseName, in InputPose pose)
    {
        if (LiveInputBlocked) return;
        uint sequence = ++_poseSequence;
        if (_recording != null)
            _recordingPending.Inputs.Add(new RecordedInput
            {
                Kind = RecordedInputKind.Pose, Name = deviceType + "/" + poseName, Device = device,
                Value = V4(pose.Position), Lane1 = ActionValue.FromQuaternion(pose.Rotation == default ? Quaternion.Identity : pose.Rotation),
                Lane2 = V4(pose.LinearVelocity), Lane3 = V4(pose.AngularVelocity), Flags = (int)pose.Tracking, Sequence = sequence, Stamp = Raw.Clock(),
            });
        ApplyPose(deviceType, device, poseName, pose, sequence);
    }

    private void ApplyPose(string deviceType, int device, string poseName, in InputPose pose, uint sequence)
    {
        if (!_poseKeys.TryGetValue((deviceType, poseName, device), out var keys))
        {
            keys = new SourceKey[PoseParts.Length];
            for (int i = 0; i < keys.Length; i++) keys[i] = SourceKey.ForDeviceControl(deviceType, poseName + PoseParts[i], device);
            _poseKeys[(deviceType, poseName, device)] = keys;
        }
        var rotation = pose.Rotation == default ? Quaternion.Identity : pose.Rotation;
        var tracking = pose.Tracking;
        Raw.BeginSample(sequence);
        try
        {
            PosePart(keys[0], (tracking & TrackingFlags.Position) != 0, V4(pose.Position));
            PosePart(keys[1], (tracking & TrackingFlags.Rotation) != 0, ActionValue.FromQuaternion(rotation));
            PosePart(keys[2], (tracking & TrackingFlags.Rotation) != 0, V4(rotation.GetEuler()));
            PosePart(keys[3], (tracking & TrackingFlags.LinearVelocity) != 0, V4(pose.LinearVelocity));
            PosePart(keys[4], (tracking & TrackingFlags.AngularVelocity) != 0, V4(pose.AngularVelocity));
        }
        finally
        {
            Raw.EndSample();
        }
    }

    private void PosePart(in SourceKey key, bool tracked, Vector4 value)
    {
        if (tracked)
        {
            Raw.MarkTracked(key);
            Raw.Set(key, value);
        }
        else if (Raw.IsPresent(key)) Raw.Cancel(key, InputEndReason.TrackingLost);
    }

    private static Vector4 V4(Vector3 v) => new(v.X, v.Y, v.Z, 0f);

    /// <summary>A backend device control lost its value (tracking lost): cut off, recorded like other cut-offs.</summary>
    internal void ClearDeviceControl(in SourceKey key)
    {
        if (LiveInputBlocked) return;
        Raw.Cancel(key, InputEndReason.TrackingLost);
    }

    /// <summary>A polled sensor value (recorded while recording; replays play it back instead of polling).</summary>
    internal void ReceiveSensor(MotionSensor sensor, int device, Vector4 value)
    {
        if (LiveInputBlocked) return;
        var key = SourceKey.ForMotion(sensor, device);
        if (_recording != null && Raw.GetCurrent(key) != value)
            _recordingPending.Inputs.Add(new RecordedInput { Kind = RecordedInputKind.Sensor, Sensor = sensor, Device = device, Value = value, Stamp = Raw.Clock() });
        Raw.Set(key, value);
    }

    /// <summary>A polled value of any channel (a joypad touchpad): recorded while recording; replays play it back.</summary>
    internal void ReceiveChannel(in SourceKey key, Vector4 value)
    {
        if (LiveInputBlocked) return;
        if (_recording != null && Raw.GetCurrent(key) != value)
            _recordingPending.Inputs.Add(new RecordedInput { Kind = RecordedInputKind.Channel, ChannelKind = key.Kind, Code = key.Code, Device = key.Device, Name = key.Name, Value = value, Stamp = Raw.Clock() });
        Raw.Set(key, value);
    }

    /// <summary>True when live input must be ignored because a replay is running.</summary>
    private bool LiveInputBlocked => _replay != null && !_replayFeeding;

    private void Record(RecordedInput input)
    {
        if (_recording == null || _replayFeeding) return;
        input.Stamp = Raw.Clock();
        _recordingPending.Inputs.Add(input);
    }

    private void RecordEvent(InputEvent @event, IntakeStage stage)
    {
        if (_recording == null || _replayFeeding) return;
        if (@event.Duplicate() is InputEvent copy)
            _recordingPending.Inputs.Add(new RecordedInput { Kind = RecordedInputKind.Event, Event = copy, Stage = stage, Stamp = Raw.Clock() });
    }

    /// <summary>Records a cut-off of raw input (one channel, or everything when <paramref name="key"/> is null).</summary>
    private void RecordCutOff(SourceKey? key, InputEndReason reason)
    {
        if (_recording == null || _replayFeeding) return;
        _recordingPending.Inputs.Add(key is { } k
            ? new RecordedInput { Kind = RecordedInputKind.Cancel, ChannelKind = k.Kind, Code = k.Code, Device = k.Device, Name = k.Name, Reason = reason, Stamp = Raw.Clock() }
            : new RecordedInput { Kind = RecordedInputKind.ClearAll, Reason = reason, Stamp = Raw.Clock() });
    }

    /// <summary>
    /// Called at the start of a tick (after live sensors were polled): closes the recorded tick — placing
    /// each input at the moment within it that it arrived — or feeds the next replayed one at its recorded
    /// moments. Returns the delta to use.
    /// </summary>
    private double BeginTickRecording(double delta, ulong now)
    {
        if (_replay != null)
        {
            var tick = _replay.Ticks[_replayIndex++];
            _replayFeeding = true;
            bool frozen = Raw.Frozen;
            Raw.Frozen = false;
            try
            {
                foreach (var input in tick.Inputs)
                {
                    Raw.FractionOverride = input.At;
                    // Samples are stamped with the input's recorded moment (microseconds since the replay began).
                    Raw.StampOverride = 1 + (ulong)System.Math.Round((_replayClock + input.At * tick.Delta) * 1_000_000.0);
                    Play(input);
                }
                _replayClock += tick.Delta;
            }
            finally
            {
                Raw.FractionOverride = double.NaN;
                Raw.StampOverride = 0;
                Raw.Frozen = frozen;
                _replayFeeding = false;
            }
            if (_replayIndex >= _replay.Ticks.Count) _replayEndsThisTick = true;
            return tick.Delta;
        }

        if (_recording != null)
        {
            ulong start = _lastFrameUsec;
            foreach (var input in _recordingPending.Inputs)
                input.At = UseEventTimes && now > start && input.Stamp > start ? System.Math.Min(1.0, (double)(input.Stamp - start) / (now - start)) : 0.0;
            _recordingPending.Delta = delta;
            _recording.Ticks.Add(_recordingPending);
            _recordingPending = new RecordedTick();
        }
        return delta;
    }

    private void EndTickRecording()
    {
        if (_replayEndsThisTick) FinishReplay();
    }

    private void Play(RecordedInput input)
    {
        switch (input.Kind)
        {
            case RecordedInputKind.Event:
                if (input.Event != null) FeedEvent(input.Event, input.Stage);
                break;
            case RecordedInputKind.Virtual:
                SetVirtualControl(input.Name, input.Value);
                break;
            case RecordedInputKind.VirtualDelta:
                AddToVirtualControl(input.Name, input.Value);
                break;
            case RecordedInputKind.Inject:
            {
                var action = FindAction(input.Name);
                if (action != null) InjectInput(action, input.InjectedValue(action.ValueKind));
                break;
            }
            case RecordedInputKind.InjectStart:
            {
                var action = FindAction(input.Name);
                if (action != null) StartInjecting(action, input.InjectedValue(action.ValueKind));
                break;
            }
            case RecordedInputKind.Pose:
            {
                int slash = input.Name.IndexOf('/');
                if (slash <= 0) break;
                var pose = new InputPose
                {
                    Position = new Vector3(input.Value.X, input.Value.Y, input.Value.Z), Rotation = ActionValue.ToQuaternion(input.Lane1),
                    LinearVelocity = new Vector3(input.Lane2.X, input.Lane2.Y, input.Lane2.Z), AngularVelocity = new Vector3(input.Lane3.X, input.Lane3.Y, input.Lane3.Z),
                    Tracking = (TrackingFlags)input.Flags,
                };
                if (input.Sequence > _poseSequence) _poseSequence = input.Sequence;
                ApplyPose(input.Name.Substring(0, slash), input.Device, input.Name.Substring(slash + 1), pose, input.Sequence != 0 ? input.Sequence : ++_poseSequence);
                break;
            }
            case RecordedInputKind.EnumInitial:
            {
                var action = FindAction(input.Name);
                if (action != null && action.ValueKind == ActionValueKind.Enum) GetOrCreateState(action).EnumIndex = input.ValueKind;
                break;
            }
            case RecordedInputKind.InjectStop:
                StopInjecting(FindAction(input.Name));
                break;
            case RecordedInputKind.DeviceControl:
            {
                var key = new SourceKey(RawKind.DeviceControl, 0, input.Device, input.Name);
                if (input.Tracked) Raw.MarkTracked(key);
                Raw.Set(key, input.Value);
                break;
            }
            case RecordedInputKind.Sensor:
            {
                var key = SourceKey.ForMotion(input.Sensor, input.Device);
                if (input.Sensor == MotionSensor.Orientation) Raw.MarkTracked(key);   // a replayed orientation is tracked input too
                Raw.Set(key, input.Value);
                break;
            }
            case RecordedInputKind.Channel:
                // Unnamed channels (a touchpad's) have no name: an empty one would be another channel.
                Raw.Set(new SourceKey(input.ChannelKind, input.Code, input.Device, string.IsNullOrEmpty(input.Name) ? null : input.Name), input.Value);
                break;
            case RecordedInputKind.Cancel:
                Raw.Cancel(new SourceKey(input.ChannelKind, input.Code, input.Device, input.Name), input.Reason);
                break;
            case RecordedInputKind.ClearAll:
                ClearRawInput(input.Reason);
                break;
        }
    }
}
