# Writing a backend

An `InputBackend` brings in hardware that Godot does not deliver as keyboard, mouse or joypad input: a wheel or
flight stick read through a vendor library, XR trackers, an eye tracker, network or replay input. It registers
devices, writes the values of their named controls, and receives vibration and force feedback for them. Bindings read
those controls with `DeviceControl` sources (`@wheel:steering`), and routes give the devices to users like pads
([sources and devices](sources-and-devices.md#backends)). This page is the contract a backend can rely on, and the
one it must keep.

## Lifecycle

| When | What the host does |
|---|---|
| `EnhancedInput.AddBackend(backend)` | sets `backend.Host` and calls `Attached()`. If `Attached` throws, the backend is removed again (its devices disconnected) and the exception is rethrown. A backend belongs to one host at a time. |
| Every host tick | before any user is ticked: runs what the backend [posted](#threads), then calls `Poll(delta)`. An exception from `Poll` is logged ([once per run](#when-a-backend-call-fails)); the other backends are still polled, and this one is polled again next tick. A backend may remove itself, or add or remove another backend, from `Poll` or from an action it posted. The tick polls the backends that were attached when it began and still are: one removed meanwhile is not polled, and one added meanwhile, or removed and added again (a new [attachment](#threads)), is first polled next tick, with that tick's `delta`. |
| Every input event | `HandleEvent(event)`, once per event, before the users see it. Return true when the event was the backend's own (MIDI): the users then do not get it. One that throws has not taken the event: the other backends and the users still get it. A backend may remove itself, or add or remove another backend, from `HandleEvent`. The event goes on to the backends that were attached when it came and still are: one removed meanwhile is offered no more events, and one added meanwhile, or removed and added again (a new [attachment](#threads)), starts with the next event. What a backend that removed itself returned for the event still counts: true takes it. |
| Haptics | `Rumble(device, weak, strong, seconds)`, `Rumble(..., frequency)` and `SetForceFeedback(device, force)` for its devices, when the user that owns the device plays them. |
| `EnhancedInput.RemoveBackend(backend)` | disconnects each of its devices (actions reading them end), forgets its indices, calls `Detached()`, clears `Host` and drops what it posted and the host has not run yet. Freeing the host does the same, after stopping force feedback on its devices. |

`Attached` usually registers the devices already plugged in; `Detached` closes the vendor library.

## Threads

Every member of a backend is called on the main thread: the thread that ticks the host. The protected methods that
register devices and write controls (`AddDevice`, `RemoveDevice`, `SetControl`, `SetPose`, `SetSkeleton`,
`SetCustom`, `SetDeviceFeatures` and the `Clear…` methods) must be called from that thread too, from `Poll`,
`HandleEvent` or another main-thread callback. Nothing in the host is locked, so a write from another thread races
with a tick.

A backend that reads hardware on a thread of its own (a driver's callback, a socket) hands its readings over with
`Post(action)`. `Post` is safe from any thread. The action runs on the main thread when the host next polls the
backend, just before `Poll`, in the order posted. A failing action is reported and the others still run; one posted
from a posted action waits for the next poll. An action that removes its backend ends the attachment: its
other actions are dropped, `Poll` is not called, and what is posted to the backend added again runs when that new
attachment is first polled, next tick.

Posting is open only while the backend is attached: from `AddBackend` (`Attached` included) until `RemoveBackend`.
Each attachment is an object of its own, `Attachment` (a `BackendAttachment`). When the backend is removed, that
attachment ends before `Detached` is called: its `Token` is canceled, and every post through it is refused, even if
the backend is added again at once. What is still waiting is dropped. A thread the backend starts takes the attachment
along, posts through it and stops when its token is canceled, so it can never write into a later attachment.
The backend extension type is C#. In this example the driver's blocking read
accepts the cancellation token and throws when that token cancels. Its
timestamps are unsigned microseconds, and each scalar reading goes in X of
the vector passed to `SetControl`.

```csharp
public override void Attached()
{
    var attachment = Attachment;   // this attachment's, not the next one's
    _reader = new Thread(() => ReadLoop(attachment)) { IsBackground = true };
    _reader.Start();
}

private void ReadLoop(BackendAttachment attachment)
{
    try
    {
        while (!attachment.Token.IsCancellationRequested)
        {
            var report = _driver.Read(attachment.Token);
            attachment.PostLatest("steering", () =>
                SetControl("wheel", 0, "steering", new Vector4(report.Steering, 0, 0, 0), report.TimestampUsec));
            if (report.ButtonChanged)
                attachment.Post(() =>
                    SetControl("wheel", 0, "horn", new Vector4(report.Horn ? 1f : 0f, 0, 0, 0), report.TimestampUsec));
        }
    }
    catch (OperationCanceledException) when (attachment.Token.IsCancellationRequested) { }
}

public override void Detached() => _reader.Join();   // the token is already canceled
```

`Post` and `PostLatest` on the backend post through the current attachment, and return false when it is not attached.

### How much can wait

A thread that posts faster than the host polls (a 1 kHz device in a 60 Hz game) builds a backlog. Choose per kind of
reading:

| Reading | Post with | What waits |
| --- | --- | --- |
| Button edges, connection changes, anything a trigger counts | `Post` | every action, in order |
| An absolute value (a stick, a pose, a gaze point) | `PostLatest(key, action)` | only the latest per key, in the place of the first one still waiting |
| Relative motion | your own accumulator, posted with `PostLatest` | one action that writes the sum |

`PendingPosts` says how many actions wait, and a poll that finds more than 4,096 warns once. The backlog is bounded:
once `MaxPendingPosts` actions (65,536 by default; override it) wait, a further post is refused. It returns false,
`RefusedPosts` counts it, and the host warns once per attachment. Nothing already waiting is dropped, so a refused post
is the only input a backlog can lose, and the backend can see it.

A refused post may have been a release, so a backend that sees a refusal (`Post` returned false, or `RefusedPosts` grew)
writes the current state of its controls at its next `Poll`: the latest reading of each control its thread knows, not a
replay of what was refused. The host does not do this for it, because only the backend knows what the device reports
now: this is an obligation of every backend that posts, a third-party one included, and no host API does it for
it. Writing a value a control already has changes nothing, so this invents no input: a control the device released
meanwhile ends with a real release, and one held all along stays held, without a second press or a cut-off. A backend
that ignores refusals can leave a control held until the device next changes it.

What that asks of a backend, case by case (each is tested in `BackendContractTests`):

| Backend | What it does after a refusal |
|---|---|
| Writes its whole cached state in every `Poll` | Nothing more: the next poll writes the current state anyway. |
| Posts only changes from its thread | In `Poll`, read `RefusedPosts` first; if it grew since the last poll, write the latest reading of every control. Many refusals in a row, or new ones after a recovery, need nothing more: each poll that sees the count grow writes the current state once. Reading the count before writing means a refusal that happens during the write is seen at the next poll. |
| Is removed with a refusal not yet recovered | Nothing: the removal ends its devices' input as cut off (`DeviceDisconnected`), never as a release, and drops what was posted. Added again, it is a new attachment whose refusals count from zero, and its devices start at rest. |
| Has a thread still holding an old `BackendAttachment` | Nothing: posts through it are refused, are not counted against the new attachment and never reach a device. |

The built-in backends (XR, eye tracker, MIDI) write on the main thread in `Poll` or `HandleEvent` and never post, so a
refused post cannot happen to them.

A backend that only reads in `Poll` needs no `Post`.

## Time

A control written during `Poll` arrives when it is written: just before the users are ticked. A user that places
changes by their arrival (it does unless the host is ticked manually, `TickMode.Manual`) evaluates time up to each change,
so a press and a release written in the same poll would be no time apart.

When the hardware says when a change happened, pass it: `SetControl(type, index, control, value, timestampUsec)`,
in microseconds on Godot's monotonic clock (`Time.GetTicksUsec`). The change is then placed within the tick at that
moment, and its sample carries that time. A moment before the tick's start counts as the start, so a stale timestamp
never moves input into the past. Convert the device's own clock to Godot's once, when it connects (the difference
between the two readings), rather than for every report.

Timestamps place changes in time; they never reorder them. A tick takes changes in the order they were written, and a
change whose timestamp is earlier than the one before it happens at that one's moment, not before it. Recordings keep
that order and those moments, so a replay gives the same events. Write changes in the order the hardware reported
them.

Within one tick, an analog control keeps its turning points (see `AnalogSampling` in
[sources and devices](sources-and-devices.md)), so writing every report, rather than only the latest, keeps a quick
squeeze and release visible.

## Units and ranges

| Control | Write | Value |
|---|---|---|
| Button | `SetControl(..., float)` | 0 released, 1 pressed (or the pressure, 0…1, for an analog button) |
| Axis | `SetControl(..., float)` | −1…1 for a centred axis (a stick, a wheel), 0…1 for one that rests at an end (a pedal, a trigger) |
| Vector | `SetControl(..., Vector2/Vector3/Vector4)` | each component as an axis; a position in the unit the device describes (a gaze point: 0…1 of the screen) |
| Rotation | `SetControl(..., Quaternion)` | stored as x, y, z, w |
| Tracked value | `SetTrackedControl` / `ClearControl` | counts as input while it has a value, even at the origin or the identity; cleared when tracking is lost (actions end with `TrackingLost`) |
| Pose, skeleton, custom value | `SetPose`, `SetSkeleton`, `SetCustom` and their `Clear…` | one whole sample, never half of one |

An untracked control at zero is released. Write normalized values: the host does not rescale backend controls. Say
what the controls are in `DescribeDevice` (below): each `InputControlDescriptor` gives its value kind, range
(`Minimum`, `Maximum`) and `Unit`.

### Invalid samples and failing devices

A sample that is not finite (NaN or infinite, in any component) is dropped where it arrives, and the control keeps
its last valid value. This holds for Godot's own events, backend controls, poses and sensors; virtual controls and
injections refuse such a value with an error instead. Validate skeleton joints
and custom payload lanes in the backend before submitting them.

The host never guesses that a device has failed: it has no timeout and no count of bad samples, because a quiet
device and a broken one look the same from here, and noise must not become presses and releases. So a device that
sends only invalid samples after a valid one keeps reading that valid value, and a button it held stays held. A
backend that can tell its device has failed must say so with what it already has:

| What happened | Write | Actions reading it |
|---|---|---|
| A tracked value, pose or skeleton lost its fix | `ClearControl`, `ClearPose`, `ClearSkeleton` | end canceled with `InputEndReason.TrackingLost` |
| The device is gone or unusable | `RemoveDevice` | end canceled with `InputEndReason.DeviceDisconnected` |
| Only some controls are unreliable | their resting value (`SetControl(..., 0)` for a button) | release as usual |

Each case keeps its own reason, so a game can tell lost tracking from a disconnect.

## Identity

`AddDevice(type, index, name, guid)` registers a device and returns its `InputDeviceInfo`:

- **`index`** is the backend's own number for the device, the one it passes to every write. When another backend uses
  the same type and index, the device gets another runtime index (`InputDeviceInfo.Index`, the one bindings and
  channels see), and the backend keeps using its own.
- **`guid`** identifies the hardware. With one, the device's id is `type:guid` and stays the same across reconnections,
  runs and backends: profiles, saved routes and assignments find it again. Without one, the id is `type:index`.
- **Namespaces**: when another live backend already has the id, the new device gets `type:namespace:guid` (then
  `#2`, `#3`…), from `InputBackend.Namespace` (the class name by default). Override `Namespace` to keep ids stable when
  the class is renamed.
- **Reconnecting**: `AddDevice` with the same type, index and guid after `RemoveDevice` brings back the same record
  (`ConnectionCount` goes up), owned by the same user. A device that reconnects through a replacement backend is taken
  over by it. Writes for a device that was removed, or that another backend took over, are ignored.

## Capabilities and discovery

- **Features**: `AddDevice(type, index, name, guid, features)` says what a device has (`ControllerFeatures.Rumble`,
  `Light`, `MotionSensors`…) as it connects, so `DeviceConnectionChanged` handlers see it; they are reported as
  `InputDeviceInfo.HardwareFeatures`, `CanVibrate`, `HasLight` and `HasMotionSensors`. A backend device has none until
  its backend says so. `SetDeviceFeatures(type, index, features)` changes them later; no event says so.
- **Controls**: override `DescribeDevice(device)` to return an `InputDeviceLayout`. It is the device's
  `InputDeviceInfo.Layout`, which tools and rebinding menus list; `InputControlDescriptor.CreateSource()`
  makes a binding's source from one.
- **Rebinding capture** (`user.Rebinding.BeginCapture`) listens to keyboard, mouse and joypad events. It does not
  capture backend controls yet: a menu offers the controls of the device's layout instead.
- **Profiles**: a `DeviceProfile` matched by name or guid sets the device's role and display name. Its axis
  calibration and inversion apply to joypad axes; calibrate a backend control in the backend, or with a
  `CalibrationModifier` on the binding.

## Output

Vibration and force feedback go to the devices of the user that plays them: `user.Haptics.Rumble` reaches
`Rumble` for each backend device the user owns, and `SetForceFeedback` likewise. Ignore a request a device cannot
do. Motor commands are repeated while they last (`user.Haptics.RefreshSeconds`), so a backend may let each one expire
on its own.

A backend device that no user's route takes still reaches the host: a control pushed past halfway raises
`UnclaimedDeviceUsed`, for a "press a button to join" screen.

### When a backend call fails

The host calls a backend's `Poll`, `HandleEvent` and `DescribeDevice`, and a user's haptics call its `Rumble` and
`SetForceFeedback`. When one of them throws, the call counts as not made, as each one's own convention says, and the
rest goes on:

| Call | When it throws |
|---|---|
| `Poll` | the other backends are polled; this one is polled again next tick. A backend that removed itself during the call is logged, and nothing of the failure is kept for a later attachment |
| `HandleEvent` | the event was not taken: the other backends and the users get it. A backend that removed itself during the call is logged, and nothing of the failure is kept for a later attachment |
| `DescribeDevice` | the device is not described (`Layout` is null, as for a backend that does not describe its devices) |
| `Rumble`, `SetForceFeedback` | the command was not sent: `SetForceFeedback` does not count the device, and the next refresh sends rumble again; what was started is still stopped when it ends, and a stop that throws is tried again each tick while it is the same device connection |

The same holds for a user's `HapticsOutput` (`IHapticsOutput`, `IForceFeedbackOutput`, `IAdaptiveTriggerOutput`): a
command that throws counts as not sent (`SetTriggerResistance`, `SetForceFeedback` and `SetLight` count only the
devices it went to, `VibrateHandheld` returns false), and the haptics go on with the next device.

Each failure is logged once when a call starts failing, and once when that same call works again. The same failure
coming back after that is logged once more, and then no longer; a different failure is logged as new. Calls are told
apart by backend (or output) and by operation, so a `Poll` that fails is not taken for recovered because the same
backend's `DescribeDevice` works. Removing the backend, or replacing the output, forgets them. `AddBackend` and
`RemoveBackend` keep their own rule: an exception from `Attached` or `Detached` reaches their caller (see
[lifecycle](#lifecycle)). There are no retries, timeouts or failure counts beyond this: a backend that can tell its
device failed says so ([failing devices](#invalid-samples-and-failing-devices)).

## Recording and replay

Control writes are recorded with a user's input and replayed with it; while a replay plays, live input from backends
is ignored for that user. A backend needs nothing extra for either.

## Built-in backends

`XRInputBackend`, `EyeTrackerBackend` and `MidiInputBackend` follow this contract and are good examples: XR polls
Godot's trackers and commits poses, the eye tracker wraps a vendor SDK behind `IEyeTracker`, and MIDI reads Godot's
MIDI events in `HandleEvent` ([sources and devices](sources-and-devices.md#xr)).
