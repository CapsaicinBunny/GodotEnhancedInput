using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>Regression tests for bugs the dogfood games found: one test per fix.</summary>
[Collection("Godot")]
public sealed class DogfoodRegressionTests
{
    private static Window Root => ((SceneTree)Engine.GetMainLoop()).Root;

    [Fact]
    public void AutoTick_TimesTriggersByTheFrameDelta_NotTheWallClock()
    {
        // A stepped run (--fixed-fps, a movie render, a headless test) whose frames take no real time.
        var charge = Make.Action("dogfood_charge");
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Auto };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("dogfood_auto", Make.Bind(charge, Key.C, new HoldTrigger { HoldSeconds = 0.5f })));
            void Frame()
            {
                host._PhysicsProcess(Rig.Dt);
                host._Process(Rig.Dt);
            }

            Frame();
            user.Feed(Rig.KeyEvent(Key.C, true));
            for (int i = 0; i < 15; i++) Frame();
            user.GetPhase(charge).Should().Be(TriggerPhase.Ongoing);
            user.Diagnostics.LastDelta.Should().BeApproximately(Rig.Dt, 1e-9, "a tick is one frame of game time");
            user.GetState(charge).ElapsedSeconds.Should().BeApproximately(15 * Rig.Dt, 2 * Rig.Dt, "15 frames of 1/60 s, not the few ms they took");

            for (int i = 0; i < 16; i++) Frame();
            user.IsTriggered(charge).Should().BeTrue("31 frames of 1/60 s is past the 0.5 s hold");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AutoTick_FollowsTheScaledFrameDelta()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Auto };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            host._Process(0.05);   // Godot's process delta is already scaled by Engine.TimeScale
            host._Process(0.05);
            user.Diagnostics.LastDelta.Should().BeApproximately(0.05, 1e-9);
            host._Process(5.0);   // a long hitch is capped at a second of game time
            user.Diagnostics.LastDelta.Should().BeApproximately(1.0, 1e-9);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ACapture_IsRecordedByTheSession_BeforeItsHandlersRun()
    {
        var crouch = Make.Action("dogfood_crouch");
        using var tester = new InputTester();
        var context = Make.Context("dogfood_rebind");
        context.Add(crouch, InputSource.ForKey(Key.C)).Rebindable("crouch_key");
        tester.User.PushContext(context);
        tester.Tick();
        var rebinding = tester.User.Rebinding;
        var session = rebinding.BeginSession();
        var seen = new List<string>();
        rebinding.RebindCaptured += (id, source) =>
            seen.Add($"captured {id} {source.Key} undo={session.UndoCount} now={rebinding.GetSlot(id).CurrentSource.Key}");
        rebinding.BindingsChanged += () => seen.Add($"changed undo={session.UndoCount}");
        rebinding.RebindCompleted += r => seen.Add($"completed {r.Id} undo={session.UndoCount}");

        rebinding.StartCapture("crouch_key").Should().BeTrue();
        tester.Tap(Key.X);

        session.UndoCount.Should().Be(1);
        seen.Should().NotBeEmpty();
        seen.Should().OnlyContain(s => s.Contains("undo=1"), "the session has the step before anyone hears of the change");
        seen.Should().ContainInOrder(new[] { "captured crouch_key X undo=1 now=X", "completed crouch_key undo=1" },
            "the slot is rebound when the capture is reported, and the capture is reported before it completes");
        session.Undo();
        rebinding.GetSlot("crouch_key").CurrentSource.Key.Should().Be(Key.C);
        session.Cancel();
    }

    [Fact]
    public void TheDeviceCheck_KeepsAPadOnlyTheGameReported_AndLogsNothing()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual, DeviceCheckSeconds = 0.1 };
        var log = new EngineErrorLog();
        Root.AddChild(host);
        OS.AddLogger(log);
        try
        {
            host.NotifyJoypadConnection(5, true, "dogfood-fake-pad", "fake", "Fake Pad");
            var pad = host.GetJoypadDevice(5);
            pad.IsDeviceConnected.Should().BeTrue();
            var user = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyJoypad));
            user.Feed(new InputEventJoypadButton { Device = 5, ButtonIndex = JoyButton.A, Pressed = true });
            for (int i = 0; i < 20; i++) host.Tick(Rig.Dt);   // past three device checks

            pad.IsDeviceConnected.Should().BeTrue("Godot never reported the pad, so its absence from Godot's list says nothing");
            log.Entries.Select(e => e.Message).Should().BeEmpty();

            host.VerifyConnectedDevices();   // asked for: drops every pad Godot does not report
            pad.IsDeviceConnected.Should().BeFalse();
        }
        finally
        {
            OS.RemoveLogger(log);
            Root.RemoveChild(host);
            host.Free();
        }
    }

    [Fact]
    public void APadOnlyTheGameReported_GivesPromptsAndDetection_WithoutAskingGodotAboutIt()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var log = new EngineErrorLog();
        Root.AddChild(host);
        OS.AddLogger(log);
        try
        {
            host.NotifyJoypadConnection(6, true, "dogfood-fake-pad-6", "fake", "Fake Pad 6");
            Input.GetConnectedJoypads().Should().NotContain(6, "Godot was never told about the pad");
            var user = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyJoypad));
            user.Feed(new InputEventJoypadButton { Device = 6, ButtonIndex = JoyButton.A, Pressed = true });
            host.Tick(Rig.Dt);

            _ = user.Prompts.JoypadStyle;
            _ = ControllerDetection.Detect(6);
            ControllerDetection.ReadIds(6).Should().Be((0, 0));
            log.Entries.Select(e => e.Message).Should().BeEmpty("Godot raises an error when asked about a pad it does not list");
        }
        finally
        {
            OS.RemoveLogger(log);
            Root.RemoveChild(host);
            host.Free();
        }
    }
}
