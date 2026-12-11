using System;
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
