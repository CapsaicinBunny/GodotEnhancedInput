using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// #37: continuous injection and virtual controls owned through handles, so several systems feeding one action or one
/// control name never end each other's input; the plain methods keep working as before.
/// </summary>
[Collection("Godot")]
public sealed class InjectionOwnershipTests(EngineFixture fixture)
{
    private static (UserRig Rig, EnhancedInputAction Action) Axis(string source = null)
    {
        var action = Make.Action("throttle", ActionValueKind.Axis1D);
        var rig = new UserRig().Add(Make.Context("C", Make.Bind(action, source == null ? InputSource.Nothing() : InputSource.ForVirtual(source))));
        return (rig, action);
    }

    [Fact]
    public void TwoHandles_OneReleasing_LeavesTheOthersInput()
    {
        var (rig, throttle) = Axis();
        using var _ = rig;
        var low = rig.User.BeginInjection(throttle, 0.5f);
        var high = rig.User.BeginInjection(throttle, 1f);
        rig.Tick();
        rig.User.Read(throttle).Raw.X.Should().Be(1f, "the strongest contributor");

        high.Release();
        rig.Tick();
        rig.User.Read(throttle).Raw.X.Should().Be(0.5f);
        rig.User.IsTriggered(throttle).Should().BeTrue();
        rig.User.WasCompleted(throttle).Should().BeFalse("the other handle still holds it");

        low.Release();
        rig.Tick();
        rig.User.WasCompleted(throttle).Should().BeTrue();
        rig.User.Read(throttle).Raw.X.Should().Be(0f);
        low.IsActive.Should().BeFalse();
        high.IsActive.Should().BeFalse();
    }

    [Fact]
    public void StopInjecting_StopsOnlyThePlainInjection()
    {
        var (rig, throttle) = Axis();
        using var _ = rig;
        rig.User.StartInjecting(throttle, 1f);
        var handle = rig.User.BeginInjection(throttle, 0.25f);
        rig.Tick();
        rig.User.Read(throttle).Raw.X.Should().Be(1f);

        rig.User.StopInjecting(throttle);
        rig.Tick();
        rig.User.Read(throttle).Raw.X.Should().Be(0.25f, "the handle goes on");
        handle.IsActive.Should().BeTrue();

        handle.Release();
        rig.Tick();
        rig.User.WasCompleted(throttle).Should().BeTrue();
    }

    [Fact]
    public void Update_ChangesTheValue_AndAnEndedHandleRefuses()
    {
        var (rig, throttle) = Axis();
        using var _ = rig;
        var handle = rig.User.BeginInjection(throttle, 0.2f);
        rig.Tick();
        handle.Update(0.7f).Should().BeTrue();
        rig.Tick();
        rig.User.Read(throttle).Raw.X.Should().BeApproximately(0.7f, 1e-6f);
        handle.Value.Raw.X.Should().BeApproximately(0.7f, 1e-6f);

        handle.Release();
        handle.Update(1f).Should().BeFalse();
        handle.Release();   // again: nothing
        rig.Tick();
        rig.User.Read(throttle).Raw.X.Should().Be(0f);
    }

    [Fact]
    public void Cancel_CutsOffOnlyWhenNothingElseHolds()
    {
        var (rig, throttle) = Axis();
        using var _ = rig;
        InputEndReason? reason = null;
        rig.User.On(throttle, ActionEvents.Canceled, e => reason = e.EndReason);
        var first = rig.User.BeginInjection(throttle, 1f);
        var second = rig.User.BeginInjection(throttle, 1f);
        rig.Tick();

        first.Cancel(InputEndReason.FocusLost);
        rig.Tick();
        rig.User.IsTriggered(throttle).Should().BeTrue("the second handle still holds it");
        reason.Should().BeNull();

        second.Cancel(InputEndReason.FocusLost);
        rig.Tick();
        rig.User.WasCanceled(throttle).Should().BeTrue();
        rig.User.WasCompleted(throttle).Should().BeFalse("cut off, not let go");
        reason.Should().Be(InputEndReason.FocusLost);
    }

    [Fact]
    public void ClearInput_EndsEveryHandle_AndClosingTheUserToo()
    {
        var (rig, throttle) = Axis("pedal");
        using var _ = rig;
        var injection = rig.User.BeginInjection(throttle, 1f);
        var pedal = rig.User.HoldVirtualControl("pedal", 1f);
        rig.Tick();
        rig.User.ClearInput();
        injection.IsActive.Should().BeFalse();
        pedal.IsActive.Should().BeFalse();
        injection.Update(1f).Should().BeFalse();
        pedal.SetValue(1f).Should().BeFalse();
        rig.Tick();
        rig.User.WasCanceled(throttle).Should().BeTrue();

        var again = rig.User.BeginInjection(throttle, 1f);
        rig.User.Close();
        again.IsActive.Should().BeFalse();
        again.Update(0.5f).Should().BeFalse();
        again.Invoking(h => h.Release()).Should().NotThrow();
    }

    [Fact]
    public void AScope_ReleasesItsHandles()
    {
        var (rig, throttle) = Axis("pedal");
        using var _ = rig;
        var scope = rig.User.CreateScope();
        var injection = scope.Keep(rig.User.BeginInjection(throttle, 1f));
        var pedal = scope.Keep(rig.User.HoldVirtualControl("pedal", 1f));
        rig.Tick();
        rig.User.IsTriggered(throttle).Should().BeTrue();

        scope.Release();
        injection.IsActive.Should().BeFalse("released, and the handle is still usable to ask");
        pedal.IsActive.Should().BeFalse();
        rig.Tick();
        rig.User.WasCompleted(throttle).Should().BeTrue();
    }

    [Fact]
    public void UsingAHandle_ReleasesIt()
    {
        var (rig, throttle) = Axis();
        using var _ = rig;
        using (rig.User.BeginInjection(throttle, 1f)) rig.Tick();
        rig.Tick();
        rig.User.WasCompleted(throttle).Should().BeTrue();
    }

    [Fact]
    public void Numbers_ForAStructuredAction_AreRefused()
    {
        var hand = Make.Action("hand", ActionValueKind.Pose3D);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(hand, InputSource.Nothing())));
        rig.User.Invoking(u => u.BeginInjection(hand, 1f)).Should().Throw<ArgumentException>();
        var handle = rig.User.BeginInjection(hand, ActionValue.FromPose(new InputPose { Position = Vector3.Up, Tracking = TrackingFlags.Position }));
        handle.Invoking(h => h.Update(Vector3.One)).Should().Throw<ArgumentException>();
        rig.Tick();
        rig.User.Read<InputPose>(hand).Position.Should().Be(Vector3.Up);
    }

    [Fact]
    public void StructuredHandles_GiveTheNewestActuatedSample()
    {
        var hand = Make.Action("hand", ActionValueKind.Pose3D);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(hand, InputSource.Nothing())));
        var older = rig.User.BeginInjection(hand, ActionValue.FromPose(new InputPose { Position = Vector3.Up, Tracking = TrackingFlags.Position }));
        var newer = rig.User.BeginInjection(hand, ActionValue.FromPose(new InputPose { Position = Vector3.Right, Tracking = TrackingFlags.Position }));
        rig.Tick();
        rig.User.Read<InputPose>(hand).Position.Should().Be(Vector3.Right);
        newer.Release();
        rig.Tick();
        rig.User.Read<InputPose>(hand).Position.Should().Be(Vector3.Up);
        older.Release();
    }

    [Fact]
    public void VirtualControlHandles_SharingAName_GiveTheStrongest_AndLetGoAlone()
    {
        var (rig, throttle) = Axis("pedal");
        using var _ = rig;
        var light = rig.User.HoldVirtualControl("pedal", 0.3f);
        var hard = rig.User.HoldVirtualControl("pedal", 0.9f);
        rig.Tick();
        rig.User.Read(throttle).Raw.X.Should().BeApproximately(0.9f, 1e-6f);

        hard.Release();
        rig.Tick();
        rig.User.Read(throttle).Raw.X.Should().BeApproximately(0.3f, 1e-6f);
        rig.User.WasCompleted(throttle).Should().BeFalse();

        light.SetValue(0.6f).Should().BeTrue();
        rig.Tick();
        rig.User.Read(throttle).Raw.X.Should().BeApproximately(0.6f, 1e-6f);

        light.Release();
        rig.Tick();
        rig.User.Read(throttle).Raw.X.Should().Be(0f);
        rig.User.WasCompleted(throttle).Should().BeTrue();
    }

    [Fact]
    public void SetVirtualControl_IsOneMoreContributor_AndCancelVirtualControlEndsEveryHandle()
    {
        var (rig, throttle) = Axis("pedal");
        using var _ = rig;
        var handle = rig.User.HoldVirtualControl("pedal", 1f);
        rig.User.SetVirtualControl("pedal", 0f);   // another writer letting go
        rig.Tick();
        rig.User.Read(throttle).Raw.X.Should().Be(1f, "the handle still holds the control");

        rig.User.SetVirtualControl("pedal", 0.4f);
        handle.Release();
        rig.Tick();
        rig.User.Read(throttle).Raw.X.Should().BeApproximately(0.4f, 1e-6f, "the plain value is what is left");

        var again = rig.User.HoldVirtualControl("pedal", 1f);
        rig.User.CancelVirtualControl("pedal", InputEndReason.FocusLost);
        again.IsActive.Should().BeFalse();
        rig.Tick();
        rig.User.WasCanceled(throttle).Should().BeTrue();
    }

    [Fact]
    public void VirtualHandleCancel_CutsOffWhenLast()
    {
        var (rig, throttle) = Axis("pedal");
        using var _ = rig;
        var handle = rig.User.HoldVirtualControl("pedal", 1f);
        rig.Tick();
        handle.Cancel(InputEndReason.SystemCanceled);
        rig.Tick();
        rig.User.WasCanceled(throttle).Should().BeTrue();
        rig.User.WasCompleted(throttle).Should().BeFalse();
    }

    [Fact]
    public void TwoButtons_SharingAControlName_DoNotReleaseEachOther()
    {
        var jump = Make.Action("jump");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(jump, InputSource.ForVirtual("touch_jump"))));
        var left = Place(new VirtualButton { ControlName = "touch_jump" }, rig, Vector2.Zero);
        var right = Place(new VirtualButton { ControlName = "touch_jump" }, rig, new Vector2(200, 0));
        try
        {
            left.HandlePointerEvent(Touch(0, 50, 50)).Should().BeTrue();
            right.HandlePointerEvent(Touch(1, 250, 50)).Should().BeTrue();
            rig.Tick();
            rig.User.IsTriggered(jump).Should().BeTrue();

            left.HandlePointerEvent(Touch(0, 50, 50, pressed: false));
            rig.Tick();
            rig.User.IsTriggered(jump).Should().BeTrue("the right button is still down");
            rig.User.WasCompleted(jump).Should().BeFalse();

            right.HandlePointerEvent(Touch(1, 250, 50, pressed: false));
            rig.Tick();
            rig.User.WasCompleted(jump).Should().BeTrue();
        }
        finally
        {
            Free(left);
            Free(right);
        }
    }

    [Fact]
    public void AButtonHidden_CutsOffOnlyItsOwnHold()
    {
        var jump = Make.Action("jump");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(jump, InputSource.ForVirtual("touch_jump"))));
        var left = Place(new VirtualButton { ControlName = "touch_jump" }, rig, Vector2.Zero);
        var right = Place(new VirtualButton { ControlName = "touch_jump" }, rig, new Vector2(200, 0));
        try
        {
            left.HandlePointerEvent(Touch(0, 50, 50));
            right.HandlePointerEvent(Touch(1, 250, 50));
            rig.Tick();
            left.Hide();   // a cut-off of the left button
            rig.Tick();
            rig.User.IsTriggered(jump).Should().BeTrue("the right button still holds it");
            rig.User.WasCanceled(jump).Should().BeFalse();

            right.Hide();
            rig.Tick();
            rig.User.WasCanceled(jump).Should().BeTrue("the last hold was cut off, not released");
        }
        finally
        {
            Free(left);
            Free(right);
        }
    }

    [Fact]
    public void GDScript_BeginsUpdatesAndReleasesHandles()
    {
        var (rig, throttle) = Axis("pedal");
        using var _ = rig;
        var injection = rig.User.Call("begin_injection", throttle, 0.5).As<InjectionHandle>();
        injection.Should().NotBeNull();
        rig.Tick();
        rig.User.Read(throttle).Raw.X.Should().BeApproximately(0.5f, 1e-6f);
        injection.Call("update", 0.8).AsBool().Should().BeTrue();
        rig.Tick();
        rig.User.Read(throttle).Raw.X.Should().BeApproximately(0.8f, 1e-6f);
        injection.Call("get_action").As<EnhancedInputAction>().Should().BeSameAs(throttle);
        injection.Call("release");
        injection.Call("is_active").AsBool().Should().BeFalse();
        injection.Call("update", 1.0).AsBool().Should().BeFalse();

        var pedal = rig.User.Call("hold_virtual_control", "pedal", 0.6).As<VirtualControlHandle>();
        pedal.Call("get_control_name").AsString().Should().Be("pedal");
        rig.Tick();
        rig.User.Read(throttle).Raw.X.Should().BeApproximately(0.6f, 1e-6f);
        pedal.Call("set_value", 0.2).AsBool().Should().BeTrue();
        pedal.Call("cancel");
        pedal.Call("is_active").AsBool().Should().BeFalse();

        var scope = rig.User.CreateScope();
        var held = scope.Call("begin_injection", throttle, true).As<InjectionHandle>();
        held.IsActive.Should().BeTrue();
        scope.Call("release");
        held.IsActive.Should().BeFalse();
    }

    [Fact]
    public void GDScript_ReportsAValueTheActionCannotTake()
    {
        var hand = Make.Action("hand", ActionValueKind.Pose3D);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(hand, InputSource.Nothing())));
        rig.User.Call("begin_injection", hand, 1.0).VariantType.Should().Be(Variant.Type.Nil, "numbers cannot make a pose");
        var handle = rig.User.Call("begin_injection", hand, new Godot.Collections.Dictionary { ["position"] = Vector3.Up }).As<InjectionHandle>();
        handle.Should().NotBeNull();
        handle.Call("update", "nonsense").AsBool().Should().BeFalse();
        handle.IsActive.Should().BeTrue("a refused update leaves the handle as it was");
    }

    [Fact]
    public void CancelingTheLastActuatedHandle_CutsOff_EvenWithAnIdleOneLeft()
    {
        var (rig, throttle) = Axis();
        using var _ = rig;
        InputEndReason? reason = null;
        rig.User.On(throttle, ActionEvents.Canceled, e => reason = e.EndReason);
        var pushing = rig.User.BeginInjection(throttle, 1f);
        var idle = rig.User.BeginInjection(throttle, 0f);   // an assist that gives nothing now
        rig.Tick();
        pushing.Cancel(InputEndReason.FocusLost);
        rig.Tick();
        rig.User.WasCanceled(throttle).Should().BeTrue();
        rig.User.WasCompleted(throttle).Should().BeFalse("what is left gives no input: a cut, not a release");
        reason.Should().Be(InputEndReason.FocusLost);
        idle.IsActive.Should().BeTrue();
    }

    [Fact]
    public void AVirtualHandleCancel_CutsOff_EvenWithAnIdleHolderLeft()
    {
        var (rig, throttle) = Axis("pedal");
        using var _ = rig;
        var pressed = rig.User.HoldVirtualControl("pedal", 1f);
        rig.User.HoldVirtualControl("pedal", 0f);
        rig.Tick();
        pressed.Cancel(InputEndReason.FocusLost);
        rig.Tick();
        rig.User.WasCanceled(throttle).Should().BeTrue();
        rig.User.WasCompleted(throttle).Should().BeFalse();
    }

    private static List<string> Watch(InputUser user, EnhancedInputAction action)
    {
        var seen = new List<string>();
        user.On(action, ActionEvents.Triggered | ActionEvents.Completed | ActionEvents.Canceled,
            e => seen.Add(e.Event == ActionEvents.Canceled ? $"Canceled:{e.EndReason}" : e.Event.ToString()));
        return seen;
    }

    private static List<string> Replay(EnhancedInput host, EnhancedInputMappingContext context, EnhancedInputAction action, InputRecording recording)
    {
        var replay = host.CreateUser(InputRoute.Manual());
        replay.PushContext(context);
        var seen = Watch(replay, action);
        replay.Recording.StartReplay(InputRecording.FromJson(recording.ToJson()));   // through the file format too
        for (int i = 0; i < 20 && replay.Recording.IsReplaying; i++) host.Tick(Rig.Dt);
        return seen;
    }

    [Fact]
    public void ARecording_ReplaysAHandleCancel_AsACut()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var fire = Make.Action("fire");
            var game = Make.Context("game", Make.Bind(fire, InputSource.Nothing()));
            var source = host.CreateUser(InputRoute.Manual());
            source.PushContext(game);
            var live = Watch(source, fire);
            source.Recording.Start("cut");
            var handle = source.BeginInjection(fire, true);
            host.Tick(Rig.Dt);
            handle.Cancel(InputEndReason.FocusLost);
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            var recording = source.Recording.Stop();
            live.Should().Contain("Canceled:FocusLost").And.NotContain("Completed");

            Replay(host, game, fire, recording).Should().Equal(live);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ARecording_KeepsAHandle_ThroughAGameActionEventsRelease()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("jump");
            var game = Make.Context("game", Make.Bind(jump, InputSource.Nothing()));
            var source = host.CreateUser(InputRoute.Manual());
            source.PushContext(game);
            var live = Watch(source, jump);
            source.Recording.Start("shared");
            var handle = source.BeginInjection(jump, true);
            host.Tick(Rig.Dt);
            source.Feed(new InputEventAction { Action = jump.Id, Pressed = true, Strength = 1f });
            host.Tick(Rig.Dt);
            source.Feed(new InputEventAction { Action = jump.Id, Pressed = false });
            host.Tick(Rig.Dt);
            source.IsTriggered(jump).Should().BeTrue("the handle still holds it live");
            handle.Release();
            host.Tick(Rig.Dt);
            var recording = source.Recording.Stop();
            live.Should().ContainSingle(e => e == "Completed");

            Replay(host, game, jump, recording).Should().Equal(live);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ADefaultHandle_AndAnEndedOne_RefuseUpdates()
    {
        new InjectionHandle().Update(1f).Should().BeFalse();
        new VirtualControlHandle().SetValue(1f).Should().BeFalse();
        var hand = Make.Action("hand", ActionValueKind.Pose3D);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(hand, InputSource.Nothing())));
        var handle = rig.User.BeginInjection(hand, ActionValue.FromPose(new InputPose { Tracking = TrackingFlags.Position }));
        handle.Release();
        handle.Update(Vector4.One).Should().BeFalse("ended: refused before the value is looked at");
    }

    // ---------------------------------------------------------------- PR #51 review

    // Live and replayed, as events with the value of each Triggered (exact count, order and reasons).
    private static List<string> Events(InputUser user, EnhancedInputAction action)
    {
        var seen = new List<string>();
        user.On(action, ActionEvents.Started | ActionEvents.Triggered | ActionEvents.Completed | ActionEvents.Canceled, e => seen.Add(e.Event switch
        {
            ActionEvents.Canceled => $"Canceled:{e.EndReason}",
            ActionEvents.Triggered => $"Triggered:{e.Value.Raw.X:0.###}",
            _ => e.Event.ToString(),
        }));
        return seen;
    }

    // Runs the script on a recording user, then replays the recording (through the file format) into a fresh user:
    // both see the same events.
    private static List<string> RecordAndReplay(ActionValueKind kind, Action<InputUser, EnhancedInputAction, Action> script)
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var action = Make.Action("act", kind);
            var game = Make.Context("game", Make.Bind(action, InputSource.Nothing()));
            var source = host.CreateUser(InputRoute.Manual());
            source.PushContext(game);
            var live = Events(source, action);
            source.Recording.Start("review");
            script(source, action, () => host.Tick(Rig.Dt));
            host.Tick(Rig.Dt);
            var recording = source.Recording.Stop();
            live = live.ToList();   // the host goes on ticking the source while the replay plays

            var replay = host.CreateUser(InputRoute.Manual());
            replay.PushContext(game);
            var replayed = Events(replay, action);
            replay.Recording.StartReplay(InputRecording.FromJson(recording.ToJson()));
            for (int i = 0; i < 40 && replay.Recording.IsReplaying; i++) host.Tick(Rig.Dt);
            replayed.Should().Equal(live, "a replay sees what the live user saw");
            return live;
        }
        finally { host.Free(); }
    }

    [Fact]
    public void B1_CancelThenANewHandle_EndsTheOldActivationBeforeTheNewOneStarts()
    {
        var events = RecordAndReplay(ActionValueKind.Digital, (user, act, tick) =>
        {
            var first = user.BeginInjection(act, true);
            tick();
            first.Cancel(InputEndReason.FocusLost);
            user.BeginInjection(act, true);
            tick();
            tick();
        });
        events.Should().Equal("Started", "Triggered:1", "Canceled:FocusLost", "Started", "Triggered:1", "Triggered:1");
    }

    [Fact]
    public void B1_CancelThenThePlainInjection_AlsoStartsANewActivation()
    {
        var events = RecordAndReplay(ActionValueKind.Digital, (user, act, tick) =>
        {
            var first = user.BeginInjection(act, true);
            tick();
            first.Cancel(InputEndReason.FocusLost);
            user.StartInjecting(act, true);
            tick();
            tick();
            user.StopInjecting(act);
        });
        events.Take(5).Should().Equal("Started", "Triggered:1", "Canceled:FocusLost", "Started", "Triggered:1");
        events.Should().EndWith("Completed");
    }

    [Fact]
    public void B1_CancelThenAnIdleHandleUpdated_EndsCanceledThenStartsAgain()
    {
        var events = RecordAndReplay(ActionValueKind.Axis1D, (user, act, tick) =>
        {
            var pushing = user.BeginInjection(act, 1f);
            var idle = user.BeginInjection(act, 0f);
            tick();
            pushing.Cancel(InputEndReason.FocusLost);
            idle.Update(0.5f);
            tick();
            tick();
            idle.Release();
        });
        events.Should().ContainInOrder("Triggered:1", "Canceled:FocusLost", "Started", "Triggered:0.5", "Completed");
    }

    [Fact]
    public void B1_CancelAndRestartFromACallback_EndsTheOldActivationFirst()
    {
        var events = RecordAndReplay(ActionValueKind.Digital, (user, act, tick) =>
        {
            InjectionHandle first = user.BeginInjection(act, true), second = null;
            var subscription = user.On(act, ActionEvents.Triggered, _ =>
            {
                if (second != null) return;
                first.Cancel(InputEndReason.FocusLost);
                second = user.BeginInjection(act, true);
            });
            tick();
            subscription.Release();
            tick();
            tick();
            second.Release();
        });
        events.Should().ContainInOrder("Triggered:1", "Canceled:FocusLost", "Started", "Triggered:1", "Completed");
        events.Count(e => e == "Canceled:FocusLost").Should().Be(1);
    }

    [Fact]
    public void B2_OverlappingHandlesAndOneShots_ReplayToTheSameEvents()
    {
        var events = RecordAndReplay(ActionValueKind.Axis1D, (user, act, tick) =>
        {
            var strong = user.BeginInjection(act, 1f);
            tick();
            // All within one tick: a weaker handle comes and goes, the strong one lets go, a one-shot is injected.
            var weak = user.BeginInjection(act, 0.3f);
            strong.Release();
            weak.Update(0.4f);
            weak.Release();
            tick();
            user.StartInjecting(act, 0.2f);
            var other = user.BeginInjection(act, 0.6f);
            user.Inject(act, 0.9f);
            tick();
            other.Release();
            user.StopInjecting(act);
            tick();
        });
        events.Should().ContainInOrder("Triggered:1", "Triggered:0.4");
    }

    [Fact]
    public void S2_CancelingAnIdleHandle_DoesNotCutAPhysicalPress()
    {
        var (rig, throttle) = Axis("pedal");
        using var _ = rig;
        var reasons = Watch(rig.User, throttle);
        rig.User.SetVirtualControl("pedal", 1f);   // the bound control, held
        var idle = rig.User.BeginInjection(throttle, 0f);
        var idleHold = rig.User.HoldVirtualControl("pedal", 0f);
        rig.Tick();
        idle.Cancel(InputEndReason.FocusLost);
        idleHold.Cancel(InputEndReason.FocusLost);
        rig.Tick();
        rig.Tick();
        rig.User.IsTriggered(throttle).Should().BeTrue();
        reasons.Should().NotContain(e => e.StartsWith("Canceled"));
    }

    [Fact]
    public void B4_TheLatestUpdatedStructuredSampleWins()
    {
        var hand = Make.Action("hand", ActionValueKind.Pose3D);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(hand, InputSource.Nothing())));
        static ActionValue At(Vector3 p) => ActionValue.FromPose(new InputPose { Position = p, Tracking = TrackingFlags.Position });
        var a = rig.User.BeginInjection(hand, At(Vector3.Up));
        var b = rig.User.BeginInjection(hand, At(Vector3.Right));
        rig.Tick();
        rig.User.Read<InputPose>(hand).Position.Should().Be(Vector3.Right, "b's sample is the newer");
        a.Update(At(Vector3.Back));
        rig.Tick();
        rig.User.Read<InputPose>(hand).Position.Should().Be(Vector3.Back, "a was updated last, though begun first");
        rig.User.StartInjecting(hand, At(Vector3.Down));
        rig.Tick();
        rig.User.Read<InputPose>(hand).Position.Should().Be(Vector3.Down, "the plain injection counts in the same order");
        b.Update(At(Vector3.Forward));
        rig.Tick();
        rig.User.Read<InputPose>(hand).Position.Should().Be(Vector3.Forward);
    }

    [Fact]
    public void S3_AHandleBegunOrChangedDuringATick_CountsFromTheNext()
    {
        var trigger = Make.Action("trigger");
        var follower = Make.Action("follower", ActionValueKind.Axis1D);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(trigger, InputSource.Nothing()), Make.Bind(follower, InputSource.Nothing())));
        InjectionHandle handle = null;
        rig.User.On(trigger, ActionEvents.Started, _ => handle = rig.User.BeginInjection(follower, 1f));
        rig.User.Inject(trigger, true);
        rig.Tick();
        handle.Should().NotBeNull();
        rig.User.Read(follower).Raw.X.Should().Be(0f, "begun during the tick: from the next one");
        rig.Tick();
        rig.User.Read(follower).Raw.X.Should().Be(1f);

        var update = rig.User.On(follower, ActionEvents.Triggered, _ => handle.Update(0.5f));
        rig.Tick();
        rig.User.Read(follower).Raw.X.Should().Be(1f, "changed during the tick: from the next one");
        update.Release();
        rig.Tick();
        rig.User.Read(follower).Raw.X.Should().Be(0.5f);
    }

    [Fact]
    public void B3_RenamingAPressedButton_LetsGoOfTheNameItHeld()
    {
        var jump = Make.Action("jump");
        var interact = Make.Action("interact");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(jump, InputSource.ForVirtual("jump")), Make.Bind(interact, InputSource.ForVirtual("interact"))));
        var button = Place(new VirtualButton { ControlName = "jump" }, rig, Vector2.Zero);
        var stick = Place(new VirtualJoystick { ControlName = "jump", Radius = 50 }, rig, new Vector2(200, 0));
        try
        {
            button.HandlePointerEvent(Touch(0, 50, 50));
            rig.Tick();
            rig.User.IsTriggered(jump).Should().BeTrue();
            button.ControlName = "interact";
            button.HandlePointerEvent(Touch(0, 50, 50, pressed: false));
            rig.Tick();
            rig.User.IsTriggered(jump).Should().BeFalse("the press let go of the name it held");
            rig.User.IsTriggered(interact).Should().BeFalse();

            stick.HandlePointerEvent(Touch(1, 250, 50));
            stick.HandlePointerEvent(new InputEventScreenDrag { Index = 1, Position = new Vector2(290, 50) });
            stick.ControlName = "interact";
            stick.HandlePointerEvent(new InputEventScreenDrag { Index = 1, Position = new Vector2(295, 50) });
            stick.HandlePointerEvent(Touch(1, 295, 50, pressed: false));
            rig.Tick();
            rig.User.IsTriggered(jump).Should().BeFalse("the stick wrote the name it began with, and let it go");
            rig.User.IsTriggered(interact).Should().BeFalse();
        }
        finally
        {
            Free(button);
            Free(stick);
        }
    }

    [Fact]
    public void ClearInput_WithTwoButtonsHeld_CutsBoth_AndAFreshPressHoldsAgain()
    {
        var jump = Make.Action("jump");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(jump, InputSource.ForVirtual("touch_jump"))));
        var left = Place(new VirtualButton { ControlName = "touch_jump" }, rig, Vector2.Zero);
        var right = Place(new VirtualButton { ControlName = "touch_jump" }, rig, new Vector2(200, 0));
        try
        {
            left.HandlePointerEvent(Touch(0, 50, 50));
            right.HandlePointerEvent(Touch(1, 250, 50));
            rig.Tick();
            rig.User.ClearInput();
            rig.Tick();
            rig.User.WasCanceled(jump).Should().BeTrue();
            left.HandlePointerEvent(Touch(0, 50, 50, pressed: false));
            right.HandlePointerEvent(Touch(1, 250, 50, pressed: false));
            rig.Tick();
            rig.User.IsTriggered(jump).Should().BeFalse();
            left.HandlePointerEvent(Touch(2, 50, 50));
            rig.Tick();
            rig.User.IsTriggered(jump).Should().BeTrue("a new press holds the control again");
        }
        finally
        {
            Free(left);
            Free(right);
        }
    }

    [Fact]
    public void S1_TryReadWithStatus_AllocatesNothingOnAnyPath()
    {
        var jump = Make.Action("jump");
        var hand = Make.Action("hand", ActionValueKind.Pose3D);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(jump, InputSource.Nothing()), Make.Bind(hand, InputSource.Nothing())));
        var unknown = Make.Action("unknown");
        rig.Tick();
        void ReadAll()
        {
            rig.User.TryRead(jump, out bool _, out _);            // a value
            rig.User.TryRead(jump, out Vector2 _, out _);         // incompatible
            rig.User.TryRead(jump, out Rect2 _, out _);           // not supported
            rig.User.TryRead(hand, out InputPose _, out _);       // absent
            rig.User.TryRead(unknown, out bool _, out _);         // no state
        }
        ReadAll();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) ReadAll();
        (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
        rig.User.TryRead(jump, out Vector2 _, out var status);
        status.Should().Be(ReadStatus.Incompatible);
        rig.User.TryRead(jump, out Rect2 _, out status);
        status.Should().Be(ReadStatus.NotSupported);
    }

    [Fact]
    public void S8_AScopeBeginsAndHoldsInCSharp()
    {
        var (rig, throttle) = Axis("pedal");
        using var _ = rig;
        var scope = rig.User.CreateScope();
        var injection = scope.BeginInjection(throttle, 0.5f);
        var pedal = scope.HoldVirtualControl("pedal", 0.8f);
        rig.Tick();
        rig.User.Read(throttle).Raw.X.Should().BeApproximately(0.8f, 1e-6f);
        scope.Release();
        injection.IsActive.Should().BeFalse();
        pedal.IsActive.Should().BeFalse();
        scope.Invoking(s => s.BeginInjection(throttle, 1f)).Should().NotThrow("kept after the scope ended: released at once");
    }

    [Fact]
    public void S6_GDScriptCancelsWithAReason()
    {
        var (rig, throttle) = Axis("pedal");
        using var _ = rig;
        InputEndReason? reason = null;
        rig.User.On(throttle, ActionEvents.Canceled, e => reason = e.EndReason);
        var handle = rig.User.BeginInjection(throttle, 1f);
        rig.Tick();
        handle.Call("cancel_with_reason", "nonsense").AsBool().Should().BeFalse();
        handle.Call("cancel_with_reason", "7").AsBool().Should().BeFalse("a number spelled out is no name");
        handle.IsActive.Should().BeTrue();
        handle.Call("cancel_with_reason", "focuslost").AsBool().Should().BeTrue();
        rig.Tick();
        reason.Should().Be(InputEndReason.FocusLost);

        var hold = rig.User.HoldVirtualControl("pedal", 1f);
        rig.Tick();
        hold.Call("cancel_with_reason", (int)InputEndReason.SystemCanceled).AsBool().Should().BeTrue();
        rig.Tick();
        reason.Should().Be(InputEndReason.SystemCanceled);
    }

    // ---------------------------------------------------------------- PR #51 second review

    // Two key presses queued before one tick: the tick evaluates them as two steps, dispatching callbacks (and replanning
    // when a callback changed contexts) between them, and the follower is evaluated again in the second step.
    private static (UserRig Rig, EnhancedInputAction Trigger, EnhancedInputAction Follower) TwoSteps()
    {
        var trigger = Make.Action("trigger");
        var other = Make.Action("other");
        var follower = Make.Action("follower", ActionValueKind.Axis1D);
        var rig = new UserRig().Add(Make.Context("C",
            Make.Bind(trigger, Key.A), Make.Bind(other, Key.B), Make.Bind(follower, InputSource.Nothing())));
        return (rig, trigger, follower);
    }

    private static void PressBoth(UserRig rig)
    {
        rig.User.Feed(Rig.KeyEvent(Key.A, true));
        rig.User.Feed(Rig.KeyEvent(Key.B, true));
    }

    [Fact]
    public void AMidTickReplan_DoesNotShowAHandlesChangeBeforeTheNextTick()
    {
        var (rig, trigger, follower) = TwoSteps();
        using var _ = rig;
        var handle = rig.User.BeginInjection(follower, 1f);
        rig.Tick();
        var values = new List<float>();
        rig.User.On(follower, ActionEvents.Triggered, e => values.Add(e.Value.Raw.X));
        rig.User.On(trigger, ActionEvents.Started, _ =>
        {
            handle.Update(0.5f);
            rig.User.PushContext(Make.Context("vehicle", Make.Bind(Make.Action("steer"), Key.C)));   // the plan goes stale: a replan
        });
        PressBoth(rig);
        rig.Tick();
        values.Should().NotBeEmpty().And.OnlyContain(v => v == 1f, "the change made during the tick waits for the next, replan or not");
        rig.Tick();
        rig.User.Read(follower).Raw.X.Should().Be(0.5f);
    }

    [Fact]
    public void ClearInputDuringATick_CutsAHandlesInputAtOnce()
    {
        var (rig, trigger, follower) = TwoSteps();
        using var _ = rig;
        var reasons = new List<InputEndReason?>();
        rig.User.On(follower, ActionEvents.Canceled, e => reasons.Add(e.EndReason));
        var handle = rig.User.BeginInjection(follower, 1f);
        rig.Tick();
        rig.User.On(trigger, ActionEvents.Started, _ => rig.User.ClearInput(InputEndReason.FocusLost));
        PressBoth(rig);
        rig.Tick();
        handle.IsActive.Should().BeFalse();
        reasons.Should().Equal((InputEndReason?)InputEndReason.FocusLost);
        rig.User.IsTriggered(follower).Should().BeFalse("a cut-off of everything is not deferred like a handle's change");
        rig.Tick();
        reasons.Should().HaveCount(1);
        rig.User.WasCompleted(follower).Should().BeFalse();
    }

    [Fact]
    public void AHandleCutWaitingForTheNextTick_IsMadeByAClearInputBeforeIt()
    {
        var (rig, trigger, follower) = TwoSteps();
        using var _ = rig;
        var events = Events(rig.User, follower);
        var handle = rig.User.BeginInjection(follower, 1f);
        rig.Tick();
        rig.User.On(trigger, ActionEvents.Started, _ =>
        {
            handle.Cancel(InputEndReason.DeviceReassigned);   // during the tick: for the next one
            rig.User.ClearInput(InputEndReason.FocusLost);    // then everything is cut now
        });
        PressBoth(rig);
        rig.Tick();
        rig.Tick();
        rig.Tick();
        events.Should().ContainSingle(e => e.StartsWith("Canceled"));
        events.Should().NotContain("Completed", "it was cut off, never let go");
        events.Should().Contain("Canceled:DeviceReassigned", "the handle's own cut, made with the rest");
    }

    [Fact]
    public void TheTwoArgumentTryRead_AllocatesNothingEither()
    {
        var jump = Make.Action("jump");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(jump, InputSource.Nothing())));
        rig.Tick();
        void ReadAll()
        {
            rig.User.TryRead(jump, out Vector2 _);   // incompatible
            rig.User.TryRead(jump, out Rect2 _);     // not supported
            rig.User.TryRead(jump, out bool _);
        }
        ReadAll();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) ReadAll();
        (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
    }

    // ---------------------------------------------------------------- observer review

    [Fact]
    public void AHandleCanceledDuringAHeldOffTick_DoesNotComeBackAsAPress()
    {
        var events = RecordAndReplay(ActionValueKind.Digital, (user, act, tick) =>
        {
            var first = user.BeginInjection(act, true);
            tick();
            first.Cancel(InputEndReason.FocusLost);
            var second = user.BeginInjection(act, true);   // waits behind the cut
            var sub = user.On(act, ActionEvents.Canceled, _ => second.Cancel(InputEndReason.FocusLost));
            tick();   // held off: ends canceled, and the callback cancels the waiting handle too
            sub.Release();
            tick();
            tick();
        });
        events.Should().Equal("Started", "Triggered:1", "Canceled:FocusLost");
    }

    [Fact]
    public void AHandleCut_OnAPressedTriggerActionHeldButIdle_StillLetsTheNewHandlePress()
    {
        var events = RecordAndReplay(ActionValueKind.Digital, (user, act, tick) =>
        {
            act.Triggers = new Godot.Collections.Array<InputTrigger> { new PressedTrigger() };
            var first = user.BeginInjection(act, true);
            tick();   // fires once, then idle while held
            tick();
            first.Cancel(InputEndReason.FocusLost);
            user.BeginInjection(act, true);
            tick();
            tick();
        });
        events.Count(e => e.StartsWith("Triggered")).Should().Be(2, "the new handle's press fires as a new press");
    }

    [Fact]
    public void ARenamedPressCutOff_DoesNotCutAnotherControlsHoldOnTheNewName()
    {
        var jump = Make.Action("jump");
        var interact = Make.Action("interact");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(jump, InputSource.ForVirtual("jump")), Make.Bind(interact, InputSource.ForVirtual("interact"))));
        var renamed = Place(new VirtualButton { ControlName = "jump" }, rig, Vector2.Zero);
        var other = Place(new VirtualButton { ControlName = "interact" }, rig, new Vector2(200, 0));
        try
        {
            renamed.HandlePointerEvent(Touch(0, 50, 50));
            other.HandlePointerEvent(Touch(1, 250, 50));
            rig.Tick();
            renamed.ControlName = "interact";
            renamed.Hide();   // cut off
            rig.Tick();
            rig.User.WasCanceled(jump).Should().BeTrue("the press's own hold is cut off");
            rig.User.IsTriggered(interact).Should().BeTrue("the other button still holds its name");
            rig.User.WasCanceled(interact).Should().BeFalse();
        }
        finally
        {
            Free(renamed);
            Free(other);
        }
    }

    [Fact]
    public void RecordingInspector_DescribesTheNewRecords()
    {
        RecordingInspector.DeviceOf(new RecordedInput { Kind = RecordedInputKind.InjectHold, Name = "a" }).Should().Be("injected");
        RecordingInspector.DeviceOf(new RecordedInput { Kind = RecordedInputKind.InjectCut, Name = "a" }).Should().Be("injected");
        RecordingInspector.Describe(new RecordedInput { Kind = RecordedInputKind.InjectCut, Name = "a", Reason = InputEndReason.FocusLost }).Should().Contain("cut off injected a");
        RecordingInspector.Describe(new RecordedInput { Kind = RecordedInputKind.InjectHold, Name = "a", Value = Vector4.One }).Should().StartWith("hold a");
    }

    private T Place<T>(T control, UserRig rig, Vector2 position) where T : TouchControl
    {
        control.User = rig.User;
        control.Position = position;
        control.Size = new Vector2(100, 100);
        fixture.Tree.Root.AddChild(control);
        return control;
    }

    private static void Free(Node node)
    {
        node.GetParent()?.RemoveChild(node);
        node.Free();
    }

    private static InputEventScreenTouch Touch(int finger, float x, float y, bool pressed = true)
        => new() { Index = finger, Position = new Vector2(x, y), Pressed = pressed };
}
