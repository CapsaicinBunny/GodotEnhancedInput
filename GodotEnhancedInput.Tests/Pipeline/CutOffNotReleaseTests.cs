using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// An action whose input is still held, cut off for another reason than a release, ends with that reason and fires no
/// release behaviour: no ReleasedTrigger (on the binding or the action), no release-fired charge.
/// </summary>
[Collection("Godot")]
public sealed class CutOffNotReleaseTests(EngineFixture fixture)
{
    private sealed class Setup
    {
        public EnhancedInputAction Released, Charge, Drop, Plain;
        public EnhancedInputMappingContext Game, Alt;
        public EnhancedInputConfig Config;
        public EnhancedInputAction[] All => new[] { Released, Charge, Drop, Plain };
    }

    // Each action is bound to Space in "game" and to J in "alt": a cut-off that leaves the J binding still read.
    private static Setup Build()
    {
        var s = new Setup
        {
            Released = Make.Action("released"),
            Charge = Make.Action("charge"),
            Drop = Make.Action("drop"),
            Plain = Make.Action("plain"),
        };
        s.Drop.Triggers.Add(new ReleasedTrigger());
        s.Game = Make.Context("game",
            Make.Bind(s.Released, Key.Space, new ReleasedTrigger()),
            Make.Bind(s.Charge, Key.Space, new HoldTrigger { HoldSeconds = 0.05f, FireOnRelease = true }),
            Make.Bind(s.Drop, Key.Space),
            Make.Bind(s.Plain, Key.Space));
        s.Alt = Make.Context("alt",
            Make.Bind(s.Released, Key.J, new ReleasedTrigger()),
            Make.Bind(s.Charge, Key.J, new HoldTrigger { HoldSeconds = 0.05f, FireOnRelease = true }),
            Make.Bind(s.Drop, Key.J),
            Make.Bind(s.Plain, Key.J));
        s.Config = new EnhancedInputConfig();
        foreach (var a in s.All) s.Config.Actions.Add(a);
        s.Config.Contexts.Add(s.Game);
        s.Config.Contexts.Add(s.Alt);
        s.Config.StartupContexts.Add(s.Game);
        s.Config.StartupContexts.Add(s.Alt);
        var off = new InputBindingLayout { Id = "off" };
        foreach (var binding in s.Game.Bindings) off.SetEnabled(s.Game, binding, false);
        s.Config.Layouts.Add(off);
        return s;
    }

    [Theory]
    [InlineData("layout", InputEndReason.LayoutChanged)]
    [InlineData("context", InputEndReason.ContextRemoved)]
    [InlineData("consumed", InputEndReason.Blocked)]
    [InlineData("disabled", InputEndReason.Blocked)]
    [InlineData("focus", InputEndReason.FocusLost)]
    [InlineData("cleared", InputEndReason.Cleared)]
    [InlineData("paused", InputEndReason.Paused)]
    public void AHeldActionCutOff_EndsWithItsReason_AndFiresNoReleaseBehaviour(string how, InputEndReason reason)
    {
        var s = Build();
        using var rig = new Rig();
        rig.Player.LoadConfiguration(s.Config);
        var menuOk = Make.Action("menu_ok");
        var menu = Make.Context("menu", Make.Bind(menuOk, Key.Space));
        int released = 0;
        foreach (var a in new[] { s.Released, s.Charge, s.Drop })
            rig.Player.Bind(a, ActionEvents.Triggered, _ => released++);
        rig.Press(Key.Space).Tick(10);
        rig.Player.GetPhase(s.Released).Should().Be(TriggerPhase.Ongoing);
        rig.Player.GetPhase(s.Charge).Should().Be(TriggerPhase.Ongoing);
        rig.Player.GetPhase(s.Drop).Should().Be(TriggerPhase.Ongoing);
        rig.Player.IsTriggered(s.Plain).Should().BeTrue();

        try
        {
            switch (how)
            {
                case "layout": rig.Player.SetLayout("off").Should().BeTrue(); break;
                case "context": rig.Player.ForceRemoveContext(s.Game); break;
                case "consumed": rig.Add(menu, 100); break;
                case "disabled": foreach (var a in s.All) rig.Player.SetActionEnabled(a, false); break;
                case "focus": rig.Player.ClearRawInput(InputEndReason.FocusLost); break;
                case "cleared": rig.Player.ClearRawInput(); break;
                case "paused": fixture.Tree.Root.AddChild(rig.Player); fixture.Tree.Paused = true; break;
            }
            rig.Tick();   // Space still held (focus, cleared: the key is held but no longer seen down)

            foreach (var a in s.All)
            {
                rig.Player.WasCanceled(a).Should().BeTrue($"{a.Name} was cut off ({how})");
                rig.Player.GetState(a).EndReason.Should().Be(reason, $"{a.Name} was cut off ({how}), not released");
            }
            released.Should().Be(0, $"no release behaviour fires when the input is cut off ({how})");
            rig.Tick(5);
            released.Should().Be(0);
        }
        finally { fixture.Tree.Paused = false; }
    }

    [Fact]
    public void ADeviceUnpluggedWhileHeld_FiresNoReleaseBehaviour()
    {
        var gas = Make.Action("tester_gas_released");
        var drop = Make.Action("tester_gas_drop");
        drop.Triggers.Add(new ReleasedTrigger());
        using var tester = new InputTester();
        tester.User.PushContext(Make.Context("tester_wheel",
            Make.Bind(gas, InputSource.ForDeviceControl("pedals", "gas"), new ReleasedTrigger()),
            Make.Bind(gas, Key.J, new ReleasedTrigger()),
            Make.Bind(drop, InputSource.ForDeviceControl("pedals", "gas")),
            Make.Bind(drop, Key.J)));
        var pedals = tester.AddDevice("pedals", "Test Pedals", "pedals-1");
        int fired = 0;
        tester.User.On(gas, ActionEvents.Triggered, _ => fired++);
        tester.User.On(drop, ActionEvents.Triggered, _ => fired++);
        tester.SetControl(pedals, "gas", 1f).Tick().Tick();
        tester.User.GetPhase(gas).Should().Be(TriggerPhase.Ongoing);
        tester.RemoveDevice(pedals).Tick();
        tester.User.GetState(gas).EndReason.Should().Be(InputEndReason.DeviceDisconnected);
        tester.User.GetState(drop).EndReason.Should().Be(InputEndReason.DeviceDisconnected);
        fired.Should().Be(0, "an unplugged pedal was not let go");
        tester.Tick();
        fired.Should().Be(0);
    }

    [Fact]
    public void AUserClosedWhileHeld_FiresNoReleaseBehaviour()
    {
        var s = Build();
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(s.Game);
            user.PushContext(s.Alt);
            int released = 0;
            var ends = new System.Collections.Generic.List<InputEndReason>();
            foreach (var a in new[] { s.Released, s.Charge, s.Drop })
                user.On(a, ActionEvents.Triggered, _ => released++);
            user.On(s.Plain, ActionEvents.Canceled | ActionEvents.Completed, e => ends.Add(e.EndReason ?? InputEndReason.Released));
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            user.Close();
            released.Should().Be(0, "closing the user cuts its held input off, never a release");
            ends.Should().NotContain(InputEndReason.Released);
        }
        finally { host.Free(); }
    }

    [Theory]
    [InlineData("scheme", InputEndReason.ControlSchemeChanged)]
    [InlineData("layout", InputEndReason.LayoutChanged)]
    [InlineData("context", InputEndReason.ContextRemoved)]
    public void AHeldContactCutOff_WhileTheActionKeepsAnotherBinding_EndsAsCutOff(string how, InputEndReason reason)
    {
        // Finger 0 owns the contact; finger 1's binding (ungrouped, in another context) keeps the action evaluated.
        var finger = EnhancedInputAction.Contact("finger");
        var lifted = Make.Action("lifted");
        var owner = Make.Bind(finger, InputSource.ForTouch(TouchChannel.Contact, finger: 0)).InGroups("touch");
        var lift = Make.Bind(lifted, InputSource.ForTouch(TouchChannel.Pressed, finger: 0), new ReleasedTrigger()).InGroups("touch");
        var game = Make.Context("game", owner, lift);
        var alt = Make.Context("alt",
            Make.Bind(finger, InputSource.ForTouch(TouchChannel.Contact, finger: 1)),
            Make.Bind(lifted, Key.J, new ReleasedTrigger()));
        var config = new EnhancedInputConfig();
        config.Actions.Add(finger);
        config.Actions.Add(lifted);
        config.Contexts.Add(game);
        config.Contexts.Add(alt);
        config.StartupContexts.Add(game);
        config.StartupContexts.Add(alt);
        var off = new InputBindingLayout { Id = "off" };
        off.SetEnabled(game, owner, false);
        off.SetEnabled(game, lift, false);
        config.Layouts.Add(off);
        var touchScheme = InputControlScheme.Create("Touch", DeviceKinds.Touch, new[] { "touch" }, DeviceKinds.Touch);
        var padScheme = InputControlScheme.Create("Gamepad", DeviceKinds.Joypad, new[] { "pad" }, DeviceKinds.Joypad);
        using var rig = new Rig();
        rig.Player.LoadConfiguration(config);
        rig.Player.ControlSchemes.Add(touchScheme);
        rig.Player.ControlSchemes.Add(padScheme);
        rig.Player.LockMode(touchScheme);
        var ends = new System.Collections.Generic.List<(ActionEvents, InputEndReason?)>();
        rig.Player.Bind(finger, ActionEvents.Completed | ActionEvents.Canceled, e => ends.Add((e.Event, e.EndReason)));
        int liftedFired = 0;
        rig.Player.Bind(lifted, ActionEvents.Triggered, _ => liftedFired++);
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(10, 10) });
        rig.Tick(2);
        rig.Player.GetState(finger).SourceBinding.Should().BeSameAs(owner);
        rig.Player.GetPhase(lifted).Should().Be(TriggerPhase.Ongoing);

        switch (how)
        {
            case "scheme": rig.Player.LockMode(padScheme); break;
            case "layout": rig.Player.SetLayout("off").Should().BeTrue(); break;
            case "context": rig.Player.ForceRemoveContext(game); break;
        }
        rig.Tick();   // finger 0 still down
        ends.Should().Equal(new[] { (ActionEvents.Canceled, (InputEndReason?)reason) }, $"the contact was taken away ({how}), not lifted");
        rig.Player.WasReleased(finger).Should().BeFalse();
        rig.Player.GetState(finger).EndReason.Should().Be(reason);
        rig.Player.GetState(lifted).EndReason.Should().Be(reason);
        liftedFired.Should().Be(0, "the finger was not lifted");
    }
}
