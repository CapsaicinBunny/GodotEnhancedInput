using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>COR-1 … COR-9: ordering within a frame, cut-off input, isolation, memory invalidation.</summary>
[Collection("Godot")]
public class CorrectnessTests(EngineFixture fixture)
{
    private sealed class TwoDeviceBackend : InputBackend
    {
        public override string Name => "rig";
        public override void Attached()
        {
            AddDevice("wheel", 0, "Rig Wheel", "wheel-guid");
            AddDevice("pedals", 0, "Rig Pedals", "pedals-guid");
        }
        public void Steer(float v) => SetControl("wheel", 0, "steering", v);
    }

    [Fact]
    public void ReleaseTrigger_DoesNotFire_WhenInputIsCutOff()
    {
        var grenade = Make.Action("throw");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var player = Hosted.Runtime(system);
            player.AddContext(Make.Context("C", Make.Bind(grenade, Key.G, new ReleasedTrigger())));
            player.FeedEvent(Rig.KeyEvent(Key.G, true));
            system.Tick(Rig.Dt);
            player.GetPhase(grenade).Should().Be(TriggerPhase.Ongoing);

            system._Notification((int)Node.NotificationApplicationFocusOut);
            system.Tick(Rig.Dt);
            player.WasTriggered(grenade).Should().BeFalse("alt-tab is not a throw");
            player.WasCanceled(grenade).Should().BeTrue();
            player.GetState(grenade).EndReason.Should().Be(InputEndReason.FocusLost);

            // A genuine release still throws.
            player.FeedEvent(Rig.KeyEvent(Key.G, true));
            system.Tick(Rig.Dt);
            player.FeedEvent(Rig.KeyEvent(Key.G, false));
            system.Tick(Rig.Dt);
            player.WasTriggered(grenade).Should().BeTrue();
        }
        finally { system.Free(); }
    }

    [Fact]
    public void ReleaseTrigger_DoesNotFire_WhenThePadDisconnects_OrIsReassigned()
    {
        var grenade = Make.Action("throw");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            system.NotifyJoypadConnection(0, true, "pad");
            var pad = system.GetJoypadDevice(0);
            var p0 = Hosted.Runtime(system, InputRoute.ForDevices(pad));
            var u1 = system.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice));
            p0.AddContext(Make.Context("C", Make.Bind(grenade, InputSource.ForJoyButton(JoyButton.B), new ReleasedTrigger())));
            system.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.B, Pressed = true, Device = 0 });
            system.Tick(Rig.Dt);
            system.NotifyJoypadConnection(0, false);
            system.Tick(Rig.Dt);
            p0.WasTriggered(grenade).Should().BeFalse();
            p0.GetState(grenade).EndReason.Should().Be(InputEndReason.DeviceDisconnected);

            system.NotifyJoypadConnection(0, true, "pad");
            system.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.B, Pressed = true, Device = 0 });
            system.Tick(Rig.Dt);
            system.TransferDevice(pad, u1);
            system.Tick(Rig.Dt);
            p0.WasTriggered(grenade).Should().BeFalse();
            p0.GetState(grenade).EndReason.Should().Be(InputEndReason.DeviceReassigned);
        }
        finally { system.Free(); }
    }

    [Fact]
    public void ChangesWithinAFrame_KeepTheirOrder_AcrossChannels()
    {
        var a = Make.Action("a");
        var b = Make.Action("b");
        var order = new List<string>();
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(a, Key.A), Make.Bind(b, Key.B)));
        rig.Player.Bind(a, ActionEvents.Started, _ => order.Add("a+"));
        rig.Player.Bind(a, ActionEvents.Completed, _ => order.Add("a-"));
        rig.Player.Bind(b, ActionEvents.Started, _ => order.Add("b+"));
        rig.Player.Bind(b, ActionEvents.Completed, _ => order.Add("b-"));

        // A tapped, then B tapped, all within one frame.
        rig.Press(Key.A).Release(Key.A).Press(Key.B).Release(Key.B).Tick();
        order.Should().Equal("a+", "a-", "b+", "b-");
    }

    [Fact]
    public void ChordPressedInOrder_WithinOneFrame_Fires()
    {
        var shift = Make.Action("shift");
        var dash = Make.Action("dash");
        int dashes = 0;
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(shift, Key.Shift),
            Make.Bind(dash, Key.Space, new PressedTrigger(), new ConditionTrigger { Condition = ActionTriggeredCondition.Of(shift) })));
        rig.Player.Bind(dash, ActionEvents.Triggered, _ => dashes++);
        rig.Press(Key.Shift).Press(Key.Space).Release(Key.Space).Release(Key.Shift).Tick();
        dashes.Should().Be(1);
    }

    [Fact]
    public void DoubleTap_WithinOneFrame_IsADoubleTap()
    {
        var roll = Make.Action("roll");
        int rolls = 0;
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(roll, Key.D, new TapTrigger { Taps = 2 })));
        rig.Player.Bind(roll, ActionEvents.Triggered, _ => rolls++);
        rig.Press(Key.D).Release(Key.D).Press(Key.D).Release(Key.D).Tick();   // a 4 fps frame
        rolls.Should().Be(1);
    }

    [Fact]
    public void MouseMotion_IsInTheFramesFinalState_WhenKeysChangeToo()
    {
        var look = Make.Action("look", ActionValueKind.Axis2D);
        var fire = Make.Action("fire");
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(look, InputSource.ForMouseMotion()), Make.Bind(fire, Key.F)));
        rig.Press(Key.F).Release(Key.F);
        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(4, -2) });
        rig.Tick();
        rig.Player.GetValue(look).AsVector2().Should().Be(new Vector2(4, -2));
        rig.Player.WasTriggered(fire).Should().BeTrue();
    }

    [Fact]
    public void DeviceControls_AreRecorded_AndIgnoredDuringReplay()
    {
        var steer = Make.Action("steer", ActionValueKind.Axis1D);
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new TwoDeviceBackend();
        try
        {
            var player = Hosted.Backends(system);
            player.AddContext(Make.Context("C", Make.Bind(steer, InputSource.ForDeviceControl("wheel", "steering"))));
            system.AddBackend(backend);

            var recording = player.StartRecording();
            backend.Steer(0.5f);
            system.Tick(Rig.Dt);
            backend.Steer(0f);
            system.Tick(Rig.Dt);
            player.StopRecording();
            recording.Ticks[0].Inputs.Should().Contain(i => i.Kind == RecordedInputKind.DeviceControl && i.Value.X == 0.5f);

            player.StartReplay(InputRecording.FromJson(recording.ToJson()));
            backend.Steer(-1f);                      // live: ignored
            system.Tick(Rig.Dt);
            player.GetValue(steer).AsFloat().Should().Be(0.5f, "the recorded value plays, not the live one");
        }
        finally { system.Free(); }
    }

    [Fact]
    public void ExplicitPadIndices_RespectOwnership()
    {
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            system.NotifyJoypadConnection(3, true, "pad");
            system.NotifyJoypadConnection(5, true, "other");
            var p0 = Hosted.Runtime(system, InputRoute.ForDevices(system.GetJoypadDevice(3)));
            var p1 = Hosted.Joypads(system);
            p0.MayUseJoypad(3).Should().BeTrue();
            p1.MayUseJoypad(3).Should().BeFalse("the second user cannot read the first one's gyroscope or rumble it");
            p1.MayUseJoypad(5).Should().BeTrue("an unclaimed pad its filter selects");
            p0.MayUseJoypad(5).Should().BeFalse();
        }
        finally { system.Free(); }
    }

    [Fact]
    public void ActionModifiers_SeeTheBindingsNature()
    {
        var look = Make.Action("look", ActionValueKind.Axis2D);
        look.Modifiers.Add(new ScaleModifier { ByDeltaTime = true });
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(look, InputSource.ForMouseMotion())));
        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(10, 0) });
        rig.Tick();
        rig.Player.GetValue(look).AsVector2().Should().Be(new Vector2(10, 0), "mouse motion is already per frame");
    }

    [Fact]
    public void LosingTheWindow_CutsOffTheUsersFingers()
    {
        var tap = Make.Action("tap");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var window = new Window { Visible = false };
        fixture.Tree.Root.AddChild(window);
        try
        {
            var user = system.CreateUser(InputRoute.ForWindow(window));
            var p0 = user.State.Runtime;
            p0.AddContext(Make.Context("C", Make.Bind(tap, InputSource.ForTouch(TouchChannel.Pressed), new ReleasedTrigger())));
            var relay = window.GetChildren(includeInternal: true).OfType<WindowInputRelay>().Single();
            var finger = new InputEventScreenTouch { Index = 0, Pressed = true };
            relay._Input(finger);
            relay._UnhandledInput(finger);
            system.Tick(Rig.Dt);
            p0.GetPhase(tap).Should().Be(TriggerPhase.Ongoing, "the finger reached the user whose window it touched");
            user.SetRoute(InputRoute.Manual());   // the window is no longer the user's
            system.Tick(Rig.Dt);
            p0.WasTriggered(tap).Should().BeFalse();
            p0.GetState(tap).EndReason.Should().Be(InputEndReason.DeviceReassigned);
        }
        finally { window.Free(); system.Free(); }
    }

    [Fact]
    public void Rebinding_ForgetsHalfDoneHolds()
    {
        var charge = Make.Action("charge");
        var binding = Make.Bind(charge, Key.C, new HoldTrigger { HoldSeconds = 0.5f }).Rebindable("charge");
        using var rig = new Rig().Add(Make.Context("C", binding));
        rig.Press(Key.C).Press(Key.V).TickFor(0.4);
        rig.Player.Rebind("charge", InputSource.ForKey(Key.V));
        rig.TickFor(0.2);
        rig.Player.IsTriggered(charge).Should().BeFalse("the hold restarts on the new key");
        rig.TickFor(0.35);
        rig.Player.IsTriggered(charge).Should().BeTrue();
    }

    [Fact]
    public void Modes_CanRequireSeparateRoles_FromConnectedDevices()
    {
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            system.DeviceProfiles.Add(new DeviceProfile { NameContains = new[] { "Wheel" }, Role = DeviceRole.Wheel });
            system.DeviceProfiles.Add(new DeviceProfile { NameContains = new[] { "Pedals" }, Role = DeviceRole.Pedals });
            var player = Hosted.Backends(system);
            var racing = InputControlScheme.Create("racing", DeviceKinds.None, new[] { "racing" });
            racing.RequiredRoles = DeviceRoles.Wheel | DeviceRoles.Pedals;
            player.RequiredDevicesAvailable(racing).Should().BeFalse();

            var backend = new TwoDeviceBackend();
            system.AddBackend(backend);
            player.RequiredDevicesAvailable(racing).Should().BeTrue();

            system.RemoveBackend(backend);
            player.RequiredDevicesAvailable(racing).Should().BeFalse("disconnected devices do not count");

            var pad = InputControlScheme.Create("pad", DeviceKinds.Joypad, new[] { "pad" });
            player.RequiredDevicesAvailable(pad).Should().BeFalse("the user's route reaches no pad");
        }
        finally { system.Free(); }
    }
}
