using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Testing;

/// <summary>
/// #47: the public test helper (<see cref="InputTester"/>) and whole-frame captures (<see cref="InputFrameSnapshot"/>).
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
        string first = Run();
        first.Split("\n---\n").Should().HaveCount(37, "one capture per tick: 24 + 1 + 12").And.Contain(f => f.Contains("tester_jump"));
        Run().Should().Be(first);
    }

    [Fact]
    public void TheSameScript_GivesTheSameEventsTimestampsAndRecording()
    {
        static (string Events, string Recording) Run()
        {
            var (tester, jump, charge) = Platformer();
            using (tester)
            {
                var log = new List<string>();
                foreach (var action in new[] { jump, charge })
                    tester.User.On(action, ActionEvents.All, e => log.Add($"{e.Action.Name} {e.Event} {e.Timestamp:R} {e.Source} {e.Value.AsFloat():R}"));
                tester.User.Recording.Start();
                tester.Press(Key.C).TickFor(0.4).Press(Key.Space).Tick().Release(Key.Space).Release(Key.C).TickFor(0.2);
                return (string.Join("\n", log), tester.User.Recording.Stop().ToJson());
            }
        }
        var first = Run();
        // Wall-clock time passes between the runs: none of it may show.
        System.Threading.Thread.Sleep(20);
        var second = Run();
        second.Events.Should().Be(first.Events);
        second.Recording.Should().Be(first.Recording);
    }

    [Fact]
    public void Captures_AndTheirActions_CannotBeChangedThroughTheirLists()
    {
        var (tester, jump, _) = Platformer();
        using (tester)
        {
            tester.CaptureEveryTick = true;
            tester.Press(Key.Space).Tick();
            (tester.Captures as List<InputFrameSnapshot>).Should().BeNull();
            Assert.Throws<NotSupportedException>(() => ((IList<InputFrameSnapshot>)tester.Captures).Clear());
            var capture = tester.Captures[0];
            (capture.Actions as List<ActionSnapshot>).Should().BeNull();
            Assert.Throws<NotSupportedException>(() => ((IList<ActionSnapshot>)capture.Actions).Clear());
            capture.GetState(jump).Should().NotBeNull();
        }
    }

    [Fact]
    public void CaptureFrame_FromACallbackDuringATick_IsRefused()
    {
        var (tester, jump, _) = Platformer();
        using (tester)
        {
            Exception refused = null;
            Variant fromScript = default;
            tester.User.On(jump, ActionEvents.Triggered, _ =>
            {
                refused = Record.Exception(() => tester.User.CaptureTick());
                fromScript = tester.User.Call("capture_tick");
            });
            tester.Press(Key.Space).Tick();
            refused.Should().BeOfType<InvalidOperationException>();
            fromScript.Obj.Should().BeNull();
            tester.User.CaptureTick().GetState(jump).Events.HasFlag(ActionEvents.Triggered).Should().BeTrue("between ticks it works");
        }
    }

    [Fact]
    public void TheTester_NeverReachesGodotsInputMap_AndTestersAreIndependent()
    {
        const string mirrored = "tester_mirrored_jump";
        InputMap.AddAction(mirrored);
        try
        {
            var (a, jumpA, _) = Platformer();
            var (b, jumpB, _) = Platformer();
            using (a)
            using (b)
            {
                jumpA.MirrorToInputMap = mirrored;
                a.Press(Key.Space).Tick();
                a.User.IsTriggered(jumpA).Should().BeTrue();
                Input.IsActionPressed(mirrored).Should().BeFalse("a tester's host is not the main host");
                b.Tick();
                b.User.IsInputDown(jumpB).Should().BeFalse("another tester's press");
                a.Host.Should().NotBeSameAs(b.Host);
            }
        }
        finally { InputMap.EraseAction(mirrored); }
    }

    [Fact]
    public void Closing_FromACallbackDuringATick_FreesTheHostOnceTheTickReturns()
    {
        var (tester, jump, _) = Platformer();
        var host = tester.Host;
        int calls = 0;
        tester.User.On(jump, ActionEvents.Triggered, _ => { calls++; tester.Close(); });
        tester.Press(Key.Space).Tick(3);
        calls.Should().Be(1, "the ticks left were not run");
        GodotObject.IsInstanceValid(host).Should().BeFalse();
        Assert.Throws<ObjectDisposedException>(() => tester.Tick());
    }

    [Fact]
    public void EachTick_PublishesTheProcessAndPhysicsViews()
    {
        var (tester, jump, _) = Platformer();
        using (tester)
        {
            tester.Press(Key.Space).Tick();
            tester.User.Process.WasPressed(jump).Should().BeTrue();
            tester.User.Physics.WasPressed(jump).Should().BeTrue();
            tester.Tick();
            tester.User.Process.WasPressed(jump).Should().BeFalse();
            tester.User.Physics.WasPressed(jump).Should().BeFalse();
        }
    }

    [Fact]
    public void TheClock_StaysInLineWithInputTime_OverALongRun()
    {
        using var tester = new InputTester();
        var runtime = tester.User.State.Runtime;
        ulong start = runtime.Clock();
        tester.Tick(36_000);   // ten minutes at 60 Hz: rounding each 16,666.67 µs step would drift by 12 ms
        double clockSeconds = (runtime.Clock() - start) / 1_000_000.0;
        clockSeconds.Should().BeApproximately(tester.User.Diagnostics.InputTime, 1e-6);
        tester.StepSeconds = 1e9;
        Assert.Throws<ArgumentOutOfRangeException>(() => tester.Tick(1000));   // past what the clock holds
    }

    [Fact]
    public void TicksAndTimes_OutOfRange_AreRefused()
    {
        using var tester = new InputTester();
        Assert.Throws<ArgumentOutOfRangeException>(() => tester.Tick(-1));
        foreach (double bad in new[] { double.NaN, double.PositiveInfinity, -0.5, 1e12 })
            Assert.Throws<ArgumentOutOfRangeException>(() => tester.TickFor(bad));
        tester.Tick(0).TickFor(0);
        tester.User.Diagnostics.TickCount.Should().Be(0UL);
    }

    [Fact]
    public void CaptureFrame_OnAnyUser_AndEmptyOnceClosed()
    {
        using var rig = new UserRig();
        var jump = Make.Action("capture_jump");
        rig.Add(Make.Context("capture", Make.Bind(jump, Key.Space)));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        var capture = rig.User.CaptureTick();
        capture.User.Should().BeSameAs(rig.User);
        capture.GetState(jump).IsInputDown.Should().BeTrue();
        capture.Actions.Should().Contain(s => s.Action == jump);
        Assert.Throws<ArgumentNullException>(() => capture.GetState(null));

        rig.User.Close();
        var closed = rig.User.CaptureTick();
        closed.Actions.Should().BeEmpty();
        closed.Tick.Should().Be(0UL);
        capture.GetState(jump).IsInputDown.Should().BeTrue("a capture outlives its user");
    }

    [Fact]
    public void AFramesCapture_IsItsPublication_NotTheLatestTick()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("published_capture_jump");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("published_capture", Make.Bind(jump, Key.Space)));
            var physics = user.Physics;
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            host.PublishFrames(InputLoop.Physics);
            var published = physics.Capture();
            user.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(Rig.Dt);   // not published: the frame, and its capture, still show the press

            published.IsPublication.Should().BeTrue();
            published.Loop.Should().Be(InputLoop.Physics);
            published.Epoch.Should().Be(physics.Epoch);
            published.Tick.Should().Be(1UL);
            published.User.Should().BeSameAs(user);
            published.GetState(jump).IsInputDown.Should().BeTrue();
            published.GetState(jump).PressCount.Should().Be(1);
            physics.Capture().GetState(jump).IsInputDown.Should().BeTrue("the frame has not been published again");

            var latest = user.CaptureTick();
            latest.IsPublication.Should().BeFalse();
            latest.Tick.Should().Be(2UL);
            latest.GetState(jump).IsInputDown.Should().BeFalse();

            host.PublishFrames(InputLoop.Physics);
            var next = physics.Capture();
            next.Epoch.Should().Be(published.Epoch + 1);
            next.GetState(jump).InputEdges.HasFlag(InputEdges.Released).Should().BeTrue();
            published.GetState(jump).IsInputDown.Should().BeTrue("a capture does not change with its frame");
            published.ToText().Should().StartWith("Physics publication");

            var script = user.Physics.Call("capture").AsGodotObject();
            script.Call("is_publication").AsBool().Should().BeTrue();
            script.Call("get_loop").AsInt32().Should().Be((int)InputLoop.Physics);
            script.Call("get_epoch").AsInt64().Should().Be((long)next.Epoch);
            user.CaptureTick().Call("is_publication").AsBool().Should().BeFalse();

            user.Close();
            physics.Capture().Actions.Should().BeEmpty("a closed user's frame reads as empty");
        }
        finally { host.Free(); }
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
        tester.User.Call("capture_tick").AsGodotObject().Should().BeOfType<InputFrameSnapshot>();
        tester.Call("close");
        Assert.Throws<ObjectDisposedException>(() => tester.Host);
    }
}
