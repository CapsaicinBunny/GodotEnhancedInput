using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput;

internal partial class InputPlayer
{
    /// <summary>Emitted when a replay started with <see cref="StartReplay"/> has played its last tick (or was stopped).</summary>
    [Signal] public delegate void ReplayFinishedEventHandler();

    private InputRecording _recording;
    private RecordedTick _recordingPending;
    private List<RecordedInput> PendingRecordingInputs => (_recordingPending ??= new()).Inputs;
    private InputRecording _replay;
    [IgnoreMember]
    private int _replayIndex;
    [IgnoreMember]
    private bool _replayFeeding;
    [IgnoreMember]
    private bool _replayEndsThisTick;
    [IgnoreMember]
    private double _replayClock;   // seconds of the replay played so far (stamps replayed samples)

    /// <summary>Whether input is being recorded.</summary>
    public bool IsRecording => _recording != null;

    /// <summary>Whether a recording is being replayed (live input is ignored meanwhile).</summary>
    public bool IsReplaying => _replay != null;

    /// <summary>The next tick of the replay to play (0-based).</summary>
    public int ReplayPosition => _replayIndex;

    /// <summary>
    /// The kind of controller of a joypad (by index): from the recording being replayed when it names it, else the
    /// connected pad's. Mappings limited to some controllers read only theirs (see <see cref="ActionBinding.Controllers"/>).
    /// </summary>
    [IgnoreMember]
    private ControllerFamily PadFamily(int joypad)
    {
        if (_replay != null && _replay.Pads.TryGetValue(joypad, out var recorded)) return recorded;
        return (GetParent() as EnhancedInput)?.GetJoypadDevice(joypad)?.Family ?? ControllerFamily.Unknown;
    }

    /// <summary>The kind of an XR controller (by index): from the recording being replayed when it names it, else the connected one's.</summary>
    [IgnoreMember]
    private ControllerFamily XRFamily(int index)
    {
        if (_replay != null && _replay.XRControllers.TryGetValue(index, out var recorded)) return recorded;
        return (GetParent() as EnhancedInput)?.GetCustomDevice(XRInputBackend.DeviceType, index)?.Family ?? ControllerFamily.Unknown;
    }

    // Keeps each connected pad's and XR controller's kind in the recording, so a replay limits mappings the same way.
    [IgnoreMember]
    private void NoteRecordedPads()
    {
        if (_recording == null || GetParent() is not EnhancedInput system) return;
        var devices = system.Devices;
        for (int i = 0; i < devices.Count; i++)
        {
            var device = devices[i];
            if (!device.IsDeviceConnected || device.Index < 0) continue;
            if (device.Kind == DeviceKind.Joypad) _recording.Pads.TryAdd(device.Index, device.Family);
            else if (device.DeviceType == XRInputBackend.DeviceType && device.Family != ControllerFamily.Unknown) _recording.XRControllers[device.Index] = device.Family;
        }
    }

    /// <summary>
    /// Starts recording everything this player receives (events, virtual controls, injections) and the
    /// time step of every tick. For an exact replay, start while nothing is held (e.g. at level start)
    /// and replay into a player with the same contexts, mode, profile and settings.
    /// </summary>
    public InputRecording StartRecording(string notes = null)
    {
        _recording = new InputRecording { Notes = notes ?? string.Empty, SetupFingerprint = InputFingerprint.OfUser(this) };
        _recordingPending = null;
        NoteRecordedPads();
        // Enum actions remember their option between ticks: the replay starts from the same selections (−1: none yet).
        foreach (var state in GetAllStates())
            if (state.Action.ValueKind == ActionValueKind.Enum)
                PendingRecordingInputs.Add(new RecordedInput { Kind = RecordedInputKind.EnumInitial, Name = state.Action.Id, ValueKind = state.EnumIndex, Stamp = Raw.Clock() });
        return _recording;
    }

    private static bool WouldPassLimit(InputRecording recording, int inputs)
        => (recording.MaxTicks > 0 && recording.Ticks.Count >= recording.MaxTicks)
           || (recording.MaxInputs > 0 && recording.InputCount + inputs > recording.MaxInputs);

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
        // A replay reproduces what was recorded only with the same contexts and profile: said, not refused (a test may
        // replay into a changed setup on purpose).
        if (!string.IsNullOrEmpty(recording.SetupFingerprint) && recording.SetupFingerprint != InputFingerprint.OfUser(this))
            GD.PushWarning("[GodotEnhancedInput] The replay's user has other active contexts, priorities or profile than the recording's "
                           + $"(setup {InputFingerprint.OfUser(this)}, recorded {recording.SetupFingerprint}): it may not play back the same.");
        ClearRawInput(InputEndReason.Replay);
        Raw.Frozen = true;   // live cut-offs (disconnects, focus loss) do not reach the replayed state
        // Enum selections start over: the recording says which options were selected when it started.
        foreach (var state in GetAllStates()) state.EnumIndex = -1;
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

    [IgnoreMember]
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
    internal void ReceiveDeviceControl(in SourceKey key, Vector4 value, bool tracked = false, ulong arrivedUsec = 0)
    {
        if (LiveInputBlocked) return;
        if (_recording != null) PendingRecordingInputs.Add(new RecordedInput { Kind = RecordedInputKind.DeviceControl, Name = key.Name, Device = key.Device, Value = value, Tracked = tracked, Stamp = arrivedUsec != 0 ? arrivedUsec : Raw.Clock() });
        if (tracked) Raw.MarkTracked(key);
        if (arrivedUsec == 0) Raw.Set(key, value);
        else
        {
            // The hardware's own moment: placed within the tick by it, and the sample stamped with it.
            ulong stamp = Raw.StampOverride;
            Raw.ArrivalOverride = arrivedUsec;
            Raw.StampOverride = arrivedUsec;
            try { Raw.Set(key, value); }
            finally
            {
                Raw.ArrivalOverride = 0;
                Raw.StampOverride = stamp;
            }
        }
        if (!tracked) TrackCustomDevice(key, value);
    }

    [IgnoreMember]
    private uint _poseSequence;
    private readonly System.Collections.Generic.Dictionary<(string Type, string Pose, int Device), PoseChannels> _poseKeys = new();

    private sealed class PoseChannels(SourceKey[] keys)
    {
        public readonly SourceKey[] Keys = keys;
        private Quaternion _rotation;
        private Vector4 _euler;

        public Vector4 Euler(Quaternion rotation)
        {
            if (_rotation != rotation)
            {
                _rotation = rotation;
                _euler = V4(rotation.GetEuler());
            }
            return _euler;
        }
    }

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
            PendingRecordingInputs.Add(new RecordedInput
            {
                Kind = RecordedInputKind.Pose, Name = RecordedName(deviceType, poseName), Device = device,
                Value = V4(pose.Position), Lane1 = ActionValue.FromQuaternion(pose.Rotation == default ? Quaternion.Identity : pose.Rotation),
                Lane2 = V4(pose.LinearVelocity), Lane3 = V4(pose.AngularVelocity), Flags = (int)pose.Tracking, Sequence = sequence, Stamp = Raw.Clock(),
            });
        ApplyPose(deviceType, device, poseName, pose, sequence);
    }

    private void ApplyPose(string deviceType, int device, string poseName, in InputPose pose, uint sequence)
    {
        if (!_poseKeys.TryGetValue((deviceType, poseName, device), out var channels))
        {
            var newKeys = new SourceKey[PoseParts.Length];
            for (int i = 0; i < newKeys.Length; i++)
                newKeys[i] = SourceKey.ForDeviceControl(deviceType, poseName + PoseParts[i], device);
            _poseKeys[(deviceType, poseName, device)] = channels = new PoseChannels(newKeys);
        }
        var keys = channels.Keys;
        var rotation = pose.Rotation == default ? Quaternion.Identity : pose.Rotation;
        var tracking = pose.Tracking;
        bool hasRotation = (tracking & TrackingFlags.Rotation) != 0;
        Raw.BeginSample(sequence);
        try
        {
            PosePart(keys[0], (tracking & TrackingFlags.Position) != 0, V4(pose.Position));
            PosePart(keys[1], hasRotation, ActionValue.FromQuaternion(rotation));
            PosePart(keys[2], hasRotation, hasRotation ? channels.Euler(rotation) : default);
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
        else CutTrackingLost(key);
    }

    // An untracked part, skeleton or custom value: what its channel held ends as lost.
    private void CutTrackingLost(in SourceKey key)
    {
        if (Raw.IsPresent(key)) Raw.Cancel(key, InputEndReason.TrackingLost);
    }

    // A skeleton or custom commit: its record and value on the channel as one sample with one sequence.
    private void CommitPayload(in SourceKey key, uint sequence, object payload, Vector4 value)
    {
        Raw.BeginSample(sequence);
        try
        {
            Raw.MarkTracked(key);
            Raw.SetPayload(key, payload);
            Raw.Set(key, value);
        }
        finally
        {
            Raw.EndSample();
        }
    }

    [IgnoreMember]
    private static Vector4 V4(Vector3 v) => new(v.X, v.Y, v.Z, 0f);

    private readonly System.Collections.Generic.Dictionary<(string Type, string Name, int Device), SourceKey> _payloadKeys = new();

    private SourceKey PayloadKey(string deviceType, string name, int device)
    {
        if (!_payloadKeys.TryGetValue((deviceType, name, device), out var key))
            _payloadKeys[(deviceType, name, device)] = key = SourceKey.ForDeviceControl(deviceType, name, device);
        return key;
    }

    /// <summary>
    /// A backend committed a whole skeleton: the snapshot is attached to the control "&lt;name&gt;" with its root position as
    /// the value, as one sample with one sequence; no skeleton (or no tracked joint) cuts it off. Recorded while recording.
    /// </summary>
    internal void ReceiveSkeleton(string deviceType, int device, string name, InputSkeleton skeleton)
    {
        if (LiveInputBlocked) return;
        uint sequence = ++_poseSequence;
        if (_recording != null)
            PendingRecordingInputs.Add(new RecordedInput
            {
                Kind = RecordedInputKind.Skeleton, Name = RecordedName(deviceType, name), Device = device, Payload = skeleton, Sequence = sequence, Stamp = Raw.Clock(),
            });
        ApplySkeleton(deviceType, device, name, skeleton, sequence);
    }

    private void ApplySkeleton(string deviceType, int device, string name, InputSkeleton skeleton, uint sequence)
    {
        var key = PayloadKey(deviceType, name, device);
        if (skeleton == null || !skeleton.IsTracked) CutTrackingLost(key);
        else CommitPayload(key, sequence, skeleton, V4(skeleton.Root.Position));
    }

    /// <summary>
    /// A backend committed a custom value: its record is attached to the control with its first lane as the value, as
    /// one sample with one sequence; a value that is not present cuts it off. Recorded while recording.
    /// </summary>
    internal void ReceiveCustom(string deviceType, int device, string control, in ActionValue sample)
    {
        if (LiveInputBlocked) return;
        uint sequence = ++_poseSequence;
        if (_recording != null)
            PendingRecordingInputs.Add(new RecordedInput
            {
                Kind = RecordedInputKind.Custom, Name = RecordedName(deviceType, control), Device = device, Value = sample.Raw, Lane1 = sample.Lane1,
                Lane2 = sample.Lane2, Lane3 = sample.Lane3, Flags = (int)sample.Flags, Payload = sample.Payload, Sequence = sequence, Stamp = Raw.Clock(),
            });
        ApplyCustom(deviceType, device, control, sample, sequence);
    }

    private void ApplyCustom(string deviceType, int device, string control, in ActionValue sample, uint sequence)
    {
        var key = PayloadKey(deviceType, control, device);
        if ((sample.Flags & ActionValueFlags.Present) == 0) CutTrackingLost(key);
        else CommitPayload(key, sequence, new CustomCommit(sample), sample.Raw);
    }

    /// <summary>A backend device control lost its value (tracking lost): cut off, recorded like other cut-offs.</summary>
    internal void ClearDeviceControl(in SourceKey key)
    {
        if (LiveInputBlocked) return;
        Raw.Cancel(key, InputEndReason.TrackingLost);
    }

    /// <summary>A polled sensor value (recorded while recording; replays play it back instead of polling).</summary>
    [IgnoreMember]
    internal void ReceiveSensor(MotionSensor sensor, int device, Vector4 value)
    {
        if (LiveInputBlocked) return;
        var key = SourceKey.ForMotion(sensor, device);
        if (_recording != null && Raw.GetCurrent(key) != value)
            PendingRecordingInputs.Add(new RecordedInput { Kind = RecordedInputKind.Sensor, Sensor = sensor, Device = device, Value = value, Stamp = Raw.Clock() });
        Raw.Set(key, value);
    }

    /// <summary>A polled value of any channel (a joypad touchpad): recorded while recording; replays play it back.</summary>
    internal void ReceiveChannel(in SourceKey key, Vector4 value)
    {
        if (LiveInputBlocked) return;
        if (_recording != null && Raw.GetCurrent(key) != value)
            PendingRecordingInputs.Add(new RecordedInput { Kind = RecordedInputKind.Channel, ChannelKind = key.Kind, Code = key.Code, Device = key.Device, Name = key.Name, Value = value, Stamp = Raw.Clock() });
        Raw.Set(key, value);
    }

    /// <summary>True when live input must be ignored because a replay is running.</summary>
    [IgnoreMember]
    private bool LiveInputBlocked => _replay != null && !_replayFeeding;

    private void Record(RecordedInput input)
    {
        if (_recording == null || _replayFeeding) return;
        input.Stamp = Raw.Clock();
        PendingRecordingInputs.Add(input);
    }

    [IgnoreMember]
    private void RecordEvent(InputEvent @event, IntakeStage stage)
    {
        if (_recording == null || _replayFeeding) return;
        if (@event.Duplicate() is InputEvent copy)
            PendingRecordingInputs.Add(new RecordedInput { Kind = RecordedInputKind.Event, Event = copy, Stage = stage, Stamp = Raw.Clock() });
    }

    /// <summary>Records a cut-off of raw input (one channel, or everything when <paramref name="key"/> is null).</summary>
    private void RecordCutOff(SourceKey? key, InputEndReason reason)
    {
        if (_recording == null || _replayFeeding) return;
        PendingRecordingInputs.Add(key is { } k
            ? new RecordedInput { Kind = RecordedInputKind.Cancel, ChannelKind = k.Kind, Code = k.Code, Device = k.Device, Name = k.Name, Reason = reason, Stamp = Raw.Clock() }
            : new RecordedInput { Kind = RecordedInputKind.ClearAll, Reason = reason, Stamp = Raw.Clock() });
    }

    /// <summary>
    /// Called at the start of a tick (after live sensors were polled): closes the recorded tick — placing
    /// each input at the moment within it that it arrived — or feeds the next replayed one at its recorded
    /// moments. Returns the delta to use.
    /// </summary>
    [IgnoreMember]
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
                if (tick.ExistingInputs is { } inputs)
                    foreach (var input in inputs)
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
            var tick = _recordingPending ?? new RecordedTick();
            if (tick.ExistingInputs is { } inputs)
                foreach (var input in inputs)
                    input.At = UseEventTimes && now > start && input.Stamp > start ? System.Math.Min(1.0, (double)(input.Stamp - start) / (now - start)) : 0.0;
            tick.Delta = delta;
            int inputCount = tick.ExistingInputs?.Count ?? 0;
            if (!_recording.ReachedLimit && WouldPassLimit(_recording, inputCount))
            {
                _recording.ReachedLimit = true;
                GD.PushWarning($"[GodotEnhancedInput] InputPlayer {PlayerIndex}: the recording reached its limit ({_recording.Ticks.Count} ticks, {_recording.InputCount} inputs) and records nothing more; raise InputRecording.MaxTicks or MaxInputs for longer sessions.");
            }
            if (!_recording.ReachedLimit)
            {
                _recording.Ticks.Add(tick);
                _recording.InputCount += inputCount;
                NoteRecordedPads();
            }
            _recordingPending = null;
        }
        return delta;
    }

    // A backend's commit (pose, skeleton, custom value) is recorded under "<device type>/<control>".
    [IgnoreMember]
    private static string RecordedName(string deviceType, string control) => deviceType + "/" + control;

    [IgnoreMember]
    private static bool SplitRecordedName(string recorded, out string deviceType, out string control)
    {
        int slash = recorded.IndexOf('/');
        if (slash <= 0)
        {
            deviceType = control = null;
            return false;
        }
        deviceType = recorded.Substring(0, slash);
        control = recorded.Substring(slash + 1);
        return true;
    }

    // A replayed commit keeps its recorded sequence (commits after it number on from there); one recorded without gets the next.
    [IgnoreMember]
    private uint ReplayedSequence(uint recorded)
    {
        if (recorded > _poseSequence) _poseSequence = recorded;
        return recorded != 0 ? recorded : ++_poseSequence;
    }

    [IgnoreMember]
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
                if (!SplitRecordedName(input.Name, out string type, out string poseName)) break;
                var pose = new InputPose
                {
                    Position = new Vector3(input.Value.X, input.Value.Y, input.Value.Z), Rotation = ActionValue.ToQuaternion(input.Lane1),
                    LinearVelocity = new Vector3(input.Lane2.X, input.Lane2.Y, input.Lane2.Z), AngularVelocity = new Vector3(input.Lane3.X, input.Lane3.Y, input.Lane3.Z),
                    Tracking = (TrackingFlags)input.Flags,
                };
                ApplyPose(type, input.Device, poseName, pose, ReplayedSequence(input.Sequence));
                break;
            }
            case RecordedInputKind.Skeleton:
            case RecordedInputKind.Custom:
            {
                if (!SplitRecordedName(input.Name, out string type, out string name)) break;
                uint sequence = ReplayedSequence(input.Sequence);
                if (input.Kind == RecordedInputKind.Skeleton) ApplySkeleton(type, input.Device, name, input.Payload as InputSkeleton, sequence);
                else ApplyCustom(type, input.Device, name, new ActionValue(ActionValueKind.Custom, input.Value, input.Lane1, input.Lane2, input.Lane3,
                    (ActionValueFlags)input.Flags, ContactPhase.None, default, input.Payload), sequence);
                break;
            }
            case RecordedInputKind.EnumInitial:
            {
                var action = FindAction(input.Name);
                if (action == null || action.ValueKind != ActionValueKind.Enum) break;
                int index = input.ValueKind;
                if (index < -1 || index >= (action.Options?.Count ?? 0))
                {
                    GD.PushWarning($"[GodotEnhancedInput] The recording starts {action} at option {index}, which it does not have; it starts with no option instead.");
                    index = -1;
                }
                GetOrCreateState(action).EnumIndex = index;
                break;
            }
            case RecordedInputKind.InjectStop:
                StopInjecting(FindAction(input.Name));
                break;
            case RecordedInputKind.InjectHold:
            {
                var action = FindAction(input.Name);
                if (action != null) HoldInjected(action, input.InjectedValue(action.ValueKind));
                break;
            }
            case RecordedInputKind.InjectCut:
            {
                var action = FindAction(input.Name);
                if (action != null) CutInjection(action, input.Reason);
                break;
            }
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

/// <summary>A committed custom value as it sits on its channel (lanes, flags and record).</summary>
internal sealed class CustomCommit
{
    public CustomCommit(in ActionValue value) => Value = value;
    public readonly ActionValue Value;
}
