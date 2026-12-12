using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Testing;

/// <summary>
/// #47: the public test helper (<see cref="InputTester"/>) and whole-frame captures (<see cref="InputFrameCapture"/>).
/// </summary>
[Collection("Godot")]
public sealed class InputTesterTests
{
    private static (InputTester Tester, EnhancedInputAction Jump, EnhancedInputAction Charge) Platformer()
    {
        var jump = Make.Action("tester_jump");
        var charge = Make.Action("tester_charge");
        var tester = new InputTester();
        tester.User.PushContext(Make.Context("tester_platformer",
            Make.Bind(jump, Key.Space, new PressedTrigger()),
            Make.Bind(charge, Key.C, new HoldTrigger { HoldSeconds = 0.5f })));
        tester.Tick();
        return (tester, jump, charge);
    }

    [Fact]
    public void KeysTapAndHold_InFixedSteps()
    {
        var (tester, jump, charge) = Platformer();
        using (tester)
        {
            tester.Press(Key.Space).Tick();
            tester.User.WasTriggered(jump).Should().BeTrue();
            tester.Release(Key.Space).Tick();
            tester.Tap(Key.Space);
            tester.User.GetState(jump).TriggeredCount.Should().Be(0, "the tap's release tick has no press");

            tester.Press(Key.C).TickFor(0.25);
            tester.User.GetPhase(charge).Should().Be(TriggerPhase.Ongoing);
            tester.TickFor(0.3);
            tester.User.IsTriggered(charge).Should().BeTrue("held 0.55 s of fixed steps");
            tester.User.Diagnostics.LastDelta.Should().Be(tester.StepSeconds);
        }
    }

    [Fact]
    public void PadsMouseAndEvents_ReachTheUser()
    {
        var fire = Make.Action("tester_fire");
        var steer = Make.Action("tester_steer", ActionValueKind.Axis1D);
        var click = Make.Action("tester_click");
        var look = Make.Action("tester_look", ActionValueKind.Axis2D);
        using var tester = new InputTester();
        tester.User.PushContext(Make.Context("tester_devices",
            Make.Bind(fire, InputSource.ForJoyButton(JoyButton.A)),
            Make.Bind(steer, InputSource.ForJoyAxis(JoyAxis.LeftX)),
            Make.Bind(click, InputSource.ForMouseButton(MouseButton.Left)),
            Make.Bind(look, InputSource.ForMouseMotion())));
        tester.Tick();

        tester.Press(JoyButton.A, pad: 1).SetAxis(JoyAxis.LeftX, -0.75f, pad: 1).Press(MouseButton.Left).MoveMouse(new Vector2(4, -2)).Tick();
        tester.User.IsTriggered(fire).Should().BeTrue();
        tester.User.Read(steer).AsFloat().Should().BeApproximately(-0.75f, 1e-6f);
        tester.User.IsTriggered(click).Should().BeTrue();
        tester.User.Read(look).AsVector2().Should().Be(new Vector2(4, -2));

        tester.Release(JoyButton.A, pad: 1).Release(MouseButton.Left).Tick();
        tester.User.IsTriggered(fire).Should().BeFalse();
        tester.User.Read(look).AsVector2().Should().Be(Vector2.Zero, "motion lasts the tick it came in");
    }

    [Fact]
    public void VirtualDevices_DriveDeviceControls_AndUnpluggingEndsTheirActions()
    {
        var gas = Make.Action("tester_gas", ActionValueKind.Axis1D);
        using var tester = new InputTester();
        tester.User.PushContext(Make.Context("tester_wheel", Make.Bind(gas, InputSource.ForDeviceControl("pedals", "gas"))));
        var pedals = tester.AddDevice("pedals", "Test Pedals", "pedals-1");
        pedals.Id.Should().Be("pedals:pedals-1");
        tester.Host.GetDeviceUsers(pedals).Should().Equal(tester.User);

        tester.SetControl(pedals, "gas", 0.6f).Tick();
        tester.User.Read(gas).AsFloat().Should().BeApproximately(0.6f, 1e-6f);
        tester.RemoveDevice(pedals).Tick();
        tester.User.Read(gas).AsFloat().Should().Be(0f);
        tester.User.GetState(gas).EndReason.Should().Be(InputEndReason.DeviceDisconnected);
        Assert.Throws<ArgumentException>(() => tester.SetControl(pedals, "gas", 1f));
    }

    [Fact]
    public void CaptureEveryTick_KeepsAnImmutableFramePerTick()
    {
        var (tester, jump, _) = Platformer();
        using (tester)
        {
            tester.CaptureEveryTick = true;
            tester.Press(Key.Space).Tick().Release(Key.Space).Tick(2);
            tester.Captures.Should().HaveCount(3);
            tester.Captures.Select(c => c.Tick).Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();

            var pressed = tester.Captures[0];
            pressed.GetState(jump).Events.HasFlag(ActionEvents.Triggered).Should().BeTrue();
            pressed.InputTime.Should().BeApproximately((double)pressed.Tick * tester.StepSeconds, 1e-9);
            pressed.Delta.Should().Be(tester.StepSeconds);
            tester.Captures[2].GetState(jump).Phase.Should().Be(TriggerPhase.Idle);
            pressed.GetState(jump).Events.HasFlag(ActionEvents.Triggered).Should().BeTrue("a later tick does not change an earlier capture");
            pressed.ToText().Should().Contain("tester_jump");

            tester.ClearCaptures();
            tester.Captures.Should().BeEmpty();
        }
    }

    [Fact]
    public void TheSameScript_GivesTheSameFrames()
    {
        static string Run()
        {
            var (tester, _, _) = Platformer();
            using (tester)
            {
                tester.CaptureEveryTick = true;
                tester.Press(Key.C).TickFor(0.4).Press(Key.Space).Tick().Release(Key.Space).Release(Key.C).TickFor(0.2);
                return string.Join("\n---\n", tester.Captures.Select(c => c.ToText()));
            }
        }
        Run().Should().Be(Run());
    }

    [Fact]
    public void CaptureFrame_OnAnyUser_AndEmptyOnceClosed()
    {
        using var rig = new UserRig();
        var jump = Make.Action("capture_jump");
        rig.Add(Make.Context("capture", Make.Bind(jump, Key.Space)));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        var capture = rig.User.CaptureFrame();
        capture.User.Should().BeSameAs(rig.User);
        capture.GetState(jump).IsInputDown.Should().BeTrue();
        capture.Actions.Should().Contain(s => s.Action == jump);
        Assert.Throws<ArgumentNullException>(() => capture.GetState(null));

        rig.User.Close();
        var closed = rig.User.CaptureFrame();
        closed.Actions.Should().BeEmpty();
        closed.Tick.Should().Be(0UL);
        capture.GetState(jump).IsInputDown.Should().BeTrue("a capture outlives its user");
    }

    [Fact]
    public void Closing_FreesTheHost_AndTheTesterThrowsAfterwards()
    {
        var tester = new InputTester();
        var host = tester.Host;
        tester.Close();
        GodotObject.IsInstanceValid(host).Should().BeFalse();
        Assert.Throws<ObjectDisposedException>(() => tester.Tick());
        Assert.Throws<ObjectDisposedException>(() => tester.User);
        tester.Close();   // again: nothing

        var disposed = new InputTester();
        var other = disposed.Host;
        disposed.Dispose();
        GodotObject.IsInstanceValid(other).Should().BeFalse();
        Assert.Throws<ArgumentOutOfRangeException>(() => new InputTester().StepSeconds = -1);
    }

    [Fact]
    public void GDScript_DrivesTheTester_AndReadsCaptures()
    {
        var jump = Make.Action("tester_gd_jump");
        var gas = Make.Action("tester_gd_gas", ActionValueKind.Axis1D);
        using var tester = new InputTester();
        tester.User.PushContext(Make.Context("tester_gd",
            Make.Bind(jump, Key.Space), Make.Bind(gas, InputSource.ForDeviceControl("pedals", "gas"))));
        tester.Call("set_step_seconds", 0.1);
        tester.Call("set_capture_every_tick", true);
        tester.Call("press_key", (long)Key.Space);
        var pedals = tester.Call("add_device", "pedals", "", "").AsGodotObject() as InputDeviceInfo;
        tester.Call("set_control", pedals, "gas", 0.5).AsBool().Should().BeTrue();
        tester.Call("set_control", pedals, "gas", "full").AsBool().Should().BeFalse();
        tester.Call("tick", 2);
        tester.Call("get_user").AsGodotObject().Should().BeSameAs(tester.User);
        tester.User.IsInputDown(jump).Should().BeTrue();
        tester.User.Read(gas).AsFloat().Should().BeApproximately(0.5f, 1e-6f);

        var captures = tester.Call("get_captures").AsGodotArray();
        captures.Count.Should().Be(2);
        var last = captures[1].AsGodotObject();
        last.Call("get_delta").AsDouble().Should().BeApproximately(0.1, 1e-9);
        last.Call("get_state", "tester_gd_jump").AsGodotDictionary()["is_input_down"].AsBool().Should().BeTrue();
        last.Call("get_actions").AsGodotArray().Count.Should().BeGreaterThan(0);
        tester.User.Call("capture_frame").AsGodotObject().Should().BeOfType<InputFrameCapture>();
        tester.Call("close");
        Assert.Throws<ObjectDisposedException>(() => tester.Host);
    }
}
