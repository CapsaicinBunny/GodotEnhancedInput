using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.SuspectedBugs;

/// <summary>
/// Suspected production bugs found by the audit of backends, API tiers, UI focus and replays. Each test asserts the
/// behavior the documentation (or the API's own contract) promises, and fails today; they are opt-in
/// (<c>-- --explicit only --filter-class "*SurfacesSuspectedBugTests"</c>) so the default suite stays green. The
/// comment on each says what was expected and what happens instead.
/// </summary>
[Collection("Godot")]
public sealed class SurfacesSuspectedBugTests
{
    private sealed class Reader : InputBackend
    {
        public override string Name => "suspect reader";
        public BackendAttachment AtAttach;
        public bool TokenCanceledInDetached;
        public bool AttachmentActiveInDetached = true;
        public int Detaches;
        public InputDeviceInfo Device;
        public Func<InputEvent, bool> OnEvent;

        public override void Attached()
        {
            AtAttach = Attachment;
            Device = AddDevice("suspect", 0, "Suspect", "suspect-guid");
        }

        public override void Detached()
        {
            Detaches++;
            TokenCanceledInDetached = AtAttach.Token.IsCancellationRequested;
            AttachmentActiveInDetached = AtAttach.IsActive;
        }

        public override bool HandleEvent(InputEvent @event) => OnEvent?.Invoke(@event) ?? false;

        public bool Later(Action write) => Post(write);
        public InputDeviceInfo PlugAgain() => AddDevice("suspect", 0, "Suspect", "suspect-guid");
    }

    // docs/backends.md, Lifecycle: RemoveBackend ends the attachment before Detached ("its Token is canceled"), and
    // "Freeing the host does the same". The documented Detached is `_reader.Join(); // the token is already canceled`.
    // Expected: freeing the host cancels the attachment's token and refuses further posts before Detached runs.
    // Actual: EnhancedInput's NotificationPredelete calls Detached without ending the attachment: the token is never
    // canceled (a reader thread written as documented never stops, and its Join in Detached blocks forever), the
    // attachment stays active, and Post still accepts work for a host that is gone.
    [Fact(Explicit = true)]
    public void FreeingTheHost_EndsTheBackendsAttachment_BeforeDetached()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var backend = new Reader();
        host.AddBackend(backend);
        host.Free();
        backend.Detaches.Should().Be(1);
        backend.TokenCanceledInDetached.Should().BeTrue("Detached may join a reader thread that stops on the token");
        backend.AttachmentActiveInDetached.Should().BeFalse();
        backend.AtAttach.IsActive.Should().BeFalse();
        backend.Later(() => { }).Should().BeFalse("nothing is attached any more");
        backend.System.Should().BeNull();
    }

    // docs/backends.md, Lifecycle: freeing the host does what RemoveBackend does, which "disconnects each of its
    // devices". Expected: a backend's device reports IsDeviceConnected false (and DeviceConnectionChanged false) once
    // its host is freed. Actual: the record keeps IsDeviceConnected true and Backend set to the detached backend.
    [Fact(Explicit = true)]
    public void FreeingTheHost_DisconnectsTheBackendsDevices()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var backend = new Reader();
        host.AddBackend(backend);
        var device = backend.Device;
        host.Free();
        device.IsDeviceConnected.Should().BeFalse();
        device.Backend.Should().BeNull();
    }

    // docs/backends.md, Lifecycle: "HandleEvent(event), once per event, before the users see it" and "A backend may
    // remove itself from Poll". Event handling is the other per-event main-thread callback, and a MIDI-style backend
    // that sees its port close in HandleEvent removes itself there. Expected: removing the backend (or adding another)
    // from HandleEvent is safe, as it is from Poll. Actual: EnhancedInput.FeedEvent iterates _backends with foreach,
    // so the next MoveNext throws InvalidOperationException ("Collection was modified") out of FeedEvent.
    [Fact(Explicit = true)]
    public void ABackendRemovingItselfFromHandleEvent_DoesNotThrow()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var backend = new Reader();
            host.AddBackend(backend);
            backend.OnEvent = _ =>
            {
                host.RemoveBackend(backend);
                return false;
            };
            var feed = () => host.FeedEvent(Rig.KeyEvent(Key.K, true));
            feed.Should().NotThrow();
            backend.Detaches.Should().Be(1);
        }
        finally { host.Free(); }
    }

    // InputBackend.AddDevice for a device that is already connected (same type, index and guid) keeps the record and
    // its ConnectionCount (nothing reconnected). Expected: DeviceConnectionChanged, a change notification, is not
    // raised again, as no connection changed. Actual: it is raised with connected == true a second time, so a handler
    // counting connections (a "controller connected" toast, a join screen) sees a connection that never happened.
    [Fact(Explicit = true)]
    public void AddingAConnectedDeviceAgain_RaisesNoSecondConnection()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var backend = new Reader();
            host.AddBackend(backend);
            var events = new List<bool>();
            host.DeviceConnectionChanged += (_, connected) => events.Add(connected);
            backend.PlugAgain();
            backend.Device.ConnectionCount.Should().Be(1);
            events.Should().BeEmpty("the device was connected all along");
        }
        finally { host.Free(); }
    }

    // docs/backends.md, Lifecycle: "HandleEvent(event), once per event, before the users see it. Return true when the
    // event was the backend's own: the users then do not get it." Expected: under the default GuiPolicy.RespectGui an
    // event a backend took in _Input does not reach the users when Godot offers it again in _UnhandledInput. Actual:
    // EnhancedInput.FeedEvent consults the backends only for stages other than Unhandled (so HandleEvent runs once),
    // but does not remember that the event was taken: the unhandled offer routes it to the users, and since
    // RespectGui reads presses at that stage, a key a backend claimed still presses the users' actions. (MIDI events
    // hide this because no binding reads them.)
    [Fact(Explicit = true)]
    public void AnEventABackendTakes_UnderRespectGui_ReachesNoUser()
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual, ReleaseStuckInput = false };
        root.AddChild(host);
        try
        {
            var key = Make.Action("suspect_claimed_key");
            var user = host.CreateUser(InputRoute.ForWindow(root));
            user.PushContext(Make.Context("suspect_claimed", Make.Bind(key, Key.K)));
            var backend = new Reader { OnEvent = e => e is InputEventKey { PhysicalKeycode: Key.K } };
            host.AddBackend(backend);
            host.Tick(Rig.Dt);
            var press = Rig.KeyEvent(Key.K, true);
            host._Input(press);
            host._UnhandledInput(press);   // no control took it: Godot offers it again
            host.Tick(Rig.Dt);
            user.IsInputDown(key).Should().BeFalse("the backend took the event");
        }
        finally
        {
            root.RemoveChild(host);
            host.Free();
        }
    }

    // InputEndReason.ControlSchemeChanged: "The player's input mode changed and the binding's group is no longer
    // active." Rebinding (MAP-7, BindingChanged) and layouts (LAY-5, LayoutChanged) end a held binding they take away
    // without a release. Expected: a held key whose binding a control-scheme switch takes out of the plan ends the same
    // way: Canceled, no release counted, EndReason ControlSchemeChanged. Actual: when the action keeps another binding
    // in the new scheme (the usual "G on the keyboard, X on the pad"), the key's binding just stops being evaluated, the
    // value falls to zero and that is taken as a release: ReleaseCount 1, the action Completed with EndReason Released
    // (code that acts on Completed acts although the key is still held). Only an action left with no binding at all
    // ends with ControlSchemeChanged (ReplayGuaranteeTests pins that case). A ReleasedTrigger on the key's binding does
    // not fire (its binding is out of the plan). Auto-switching does this whenever a player touches the other device.
    [Fact(Explicit = true)]
    public void ASchemeSwitch_UnderAHeldKey_IsNotARelease()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var keyboard = InputControlScheme.Create("suspect keyboard", DeviceKinds.KeyboardMouse, new[] { "kbm" }, DeviceKinds.KeyboardMouse);
            var pad = InputControlScheme.Create("suspect pad", DeviceKinds.Joypad, new[] { "pad" }, DeviceKinds.Joypad);
            var aim = Make.Action("suspect_aim");
            var context = Make.Context("suspect_schemes");
            context.Add(aim, InputSource.ForKey(Key.G)).InGroups("kbm");
            context.Add(aim, InputSource.ForJoyButton(JoyButton.X)).InGroups("pad");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(context);
            user.State.Runtime.ControlSchemes.Add(keyboard);
            user.State.Runtime.ControlSchemes.Add(pad);
            user.ControlSchemes.Lock(keyboard);
            user.Feed(Rig.KeyEvent(Key.G, true));
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            user.ControlSchemes.Lock(pad);   // G is still held
            host.Tick(Rig.Dt);
            var state = user.GetState(aim);
            $"completed {user.WasCompleted(aim)}, canceled {user.WasCanceled(aim)}, releases {state.ReleaseCount}, end {state.EndReason}"
                .Should().Be("completed False, canceled True, releases 0, end ControlSchemeChanged", "G was never released");
        }
        finally { host.Free(); }
    }

    // docs/concepts.md, Injected input: injections "work whether or not the action is in an active context — useful
    // for AI, replays, tutorials"; docs/recording-and-tools.md: a recording replays "so the same action values, phases
    // and events happen on the same ticks". Expected: an injection into an action that is in none of the user's
    // contexts replays like any other input. Actual: the recording stores the action's id, and the replay looks it up
    // with the runtime's FindAction, which only knows actions of pushed contexts (or ones it already holds a state
    // for); the replaying user never saw the action, so InputPlayer.Play drops the injection silently.
    [Fact(Explicit = true)]
    public void AnInjectionIntoAnActionInNoContext_Replays()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var ai = Make.Action("suspect_ai_steer", ActionValueKind.Axis1D);
            var source = host.CreateUser(InputRoute.Manual());
            source.Recording.Start();
            source.Inject(ai, 0.5f);
            host.Tick(Rig.Dt);
            var recording = source.Recording.Stop();
            source.Read(ai).AsFloat().Should().Be(0.5f, "live, the injection works without a context");

            var replay = host.CreateUser(InputRoute.Manual());
            recording.ReplayInto(replay);
            replay.Read(ai).AsFloat().Should().Be(0.5f);
        }
        finally { host.Free(); }
    }

    // docs/recording-and-tools.md: a recording replays "so the same action values, phases and events happen on the
    // same ticks", and InputRecording.Pads keeps each pad's kind "so a replay limits mappings to controllers as the
    // session did, whatever pads are connected then". Expected: control schemes that auto-switch on the device used
    // switch the same way in a replay, whatever pads the replaying host has (a replay user, a CI run, a bug report
    // replayed on a desktop without the pad). Actual: InputPlayer.SwitchModeFor asks RequiredDevicesAvailable of the
    // live host; replayed on a host with no pad, the recorded pad presses never switch to the pad scheme, the keyboard
    // binding stays in the plan, and every tick from the switch on differs. (With a pad connected on the replay host
    // it matches: ReplayGuaranteeTests.AutoSwitchedSchemes_ReplayIdentically_WhenTheReplayHostHasThePadsTheSchemesNeed.)
    [Fact(Explicit = true)]
    public void AutoSwitchedSchemes_ReplayTheSame_WithoutThePadOnTheReplayHost()
    {
        var keyboard = InputControlScheme.Create("suspect auto keyboard", DeviceKinds.KeyboardMouse, new[] { "kbm" }, DeviceKinds.KeyboardMouse);
        var pad = InputControlScheme.Create("suspect auto pad", DeviceKinds.Joypad, new[] { "pad" }, DeviceKinds.Joypad);
        var aim = Make.Action("suspect_auto_aim");
        var context = Make.Context("suspect_auto");
        context.Add(aim, InputSource.ForKey(Key.H)).InGroups("kbm");
        context.Add(aim, InputSource.ForJoyButton(JoyButton.X)).InGroups("pad");
        var window = new Window { Visible = false };
        ((SceneTree)Engine.GetMainLoop()).Root.AddChild(window);

        // A window route (the keyboard the keyboard scheme needs) that takes any pad (the pad scheme's).
        InputUser NewUser(EnhancedInput host)
        {
            var user = host.CreateUser(InputRoute.ForWindow(window).WithDevices(DeviceFilter.AnyJoypad));
            user.PushContext(context);
            user.State.Runtime.ControlSchemes.Add(keyboard);
            user.State.Runtime.ControlSchemes.Add(pad);
            return user;
        }

        string Print(InputUser user)
        {
            var state = user.GetState(aim);
            return $"{user.ControlSchemes.Active?.Name} {state.Phase} {state.EndReason} p/r {state.PressCount}/{state.ReleaseCount} n {state.StartedCount}/{state.CompletedCount}/{state.CanceledCount}";
        }

        try
        {
            var recordHost = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
            InputRecording recording;
            string live;
            try
            {
                recordHost.NotifyJoypadConnection(0, true, "030000005e040000120b000000000000", null, "Suspect Pad");
                var user = NewUser(recordHost);
                user.Recording.Start();
                user.Feed(Rig.KeyEvent(Key.H, true));
                recordHost.Tick(Rig.Dt);
                user.Feed(new InputEventJoypadButton { ButtonIndex = JoyButton.X, Pressed = true, Device = 0 });
                recordHost.Tick(Rig.Dt);
                live = Print(user);
                recording = user.Recording.Stop();
            }
            finally { recordHost.Free(); }
            live.Should().StartWith("suspect auto pad ", "precondition: live, the pad press switched the scheme");

            var replayHost = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
            try
            {
                var user = NewUser(replayHost);   // no pad on this host
                recording.ReplayInto(user);
                Print(user).Should().Be(live);
            }
            finally { replayHost.Free(); }
        }
        finally { window.Free(); }
    }

    // ApiTiers.Of(MemberInfo), Runtime/ApiTier.cs: "its own ApiTierAttribute when it has one (a property's or event's
    // accessors follow it), else its type's". Expected: the getter of a property marked [ApiTier(ApiTier.Tooling)]
    // (InputSource.CompositeDepth) is Tooling, like the property. Actual: Of reads the attribute off the accessor method
    // itself, which carries none (the attribute is on the property), and answers the type's tier, Gameplay. A tool that
    // classifies what it reflects on by MethodInfo (a call site, a stack frame, an API diff by method) gets the wrong
    // tier. The checked-in listings are not affected: they classify properties, not accessors.
    [Fact(Explicit = true)]
    public void ApiTiersOf_APropertysAccessor_FollowsThePropertysMarking()
    {
        var property = typeof(InputSource).GetProperty(nameof(InputSource.CompositeDepth));
        ApiTiers.Of(property).Should().Be(ApiTier.Tooling, "precondition: the property is marked");
        ApiTiers.Of(property.GetMethod).Should().Be(ApiTier.Tooling);
    }
}
