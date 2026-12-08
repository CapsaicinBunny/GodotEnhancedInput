using System;
using System.Text.Json.Nodes;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// STV-29 … STV-32: binding ownership policies, a touch's release velocity, partial poses on sources tied to no
/// device, and strict typed conversions (a value is read only as what it holds).
/// </summary>
[Collection("Godot")]
public class OwnershipAndConversionTests
{
    private sealed class GloveRig : InputBackend
    {
        public override string Name => "gloves";
        public override void Attached()
        {
            AddDevice("glove", 0, "Left glove", "glove-left");
            AddDevice("glove", 1, "Right glove", "glove-right");
        }
        public void Reading(int device, in ActionValue value) => SetCustom("glove", device, "bends", value);
        public void Lose(int device) => ClearCustom("glove", device, "bends");
        public void Unplug(int device) => RemoveDevice("glove", device);
        public void Orientation(int device, Quaternion rotation) => SetTrackedControl("glove", device, "aim/orientation", new Vector4(rotation.X, rotation.Y, rotation.Z, rotation.W));
        public void Position(int device, Vector3 position) => SetTrackedControl("glove", device, "aim/position", new Vector4(position.X, position.Y, position.Z, 0));
    }

    private sealed class PoseRig : InputBackend
    {
        public override string Name => "poses";
        public override void Attached()
        {
            AddDevice("ctl", 0, "Left", "left-guid");
            AddDevice("ctl", 1, "Right", "right-guid");
        }
        public void Pose(int device, string pose, InputPose value) => SetPose("ctl", device, pose, value);
    }

    private sealed class Bend : ICustomInputPayload
    {
        public string TypeId => "test.ownership/v1";
        public JsonNode ToJson() => new JsonObject();
        public Variant ToVariant() => default;
    }

    // A glove reading: present, and actuated (with this strength) or merely present.
    private static ActionValue Glove(float strength, bool actuated = true)
        => ActionValue.FromCustom(new Bend(),
            ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Coherent | (actuated ? ActionValueFlags.Actuated : ActionValueFlags.None),
            new Vector4(strength, 0, 0, 0));

    // Two gloves bound to one custom action, in priority order: left, then right.
    private static void WithGloves(Action<EnhancedInput, GloveRig, InputPlayer, EnhancedInputAction, ActionBinding, ActionBinding> test)
    {
        var grip = EnhancedInputAction.Custom("grip");
        var left = Make.Bind(grip, InputSourcePath.Parse("@glove0:bends"));
        var right = Make.Bind(grip, InputSourcePath.Parse("@glove1:bends"));
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new GloveRig();
        try
        {
            var player = Hosted.Backends(system);
            player.AddContext(Make.Context("C", left, right));
            system.AddBackend(backend);
            test(system, backend, player, grip, left, right);
        }
        finally { system.Free(); }
    }

    // ------------------------------------------------------------------
    //  STV-29: ownership policies
    // ------------------------------------------------------------------

    [Fact]
    public void Ownership_DefaultsFollowTheKind()
    {
        EnhancedInputAction.DefaultOwnershipFor(ActionValueKind.Pose3D).Should().Be(BindingOwnership.WhilePresent);
        EnhancedInputAction.DefaultOwnershipFor(ActionValueKind.TouchContact).Should().Be(BindingOwnership.WhilePresent);
        EnhancedInputAction.DefaultOwnershipFor(ActionValueKind.PenSample).Should().Be(BindingOwnership.WhilePresent);
        EnhancedInputAction.DefaultOwnershipFor(ActionValueKind.Ray3D).Should().Be(BindingOwnership.WhileActuated);
        var ray = EnhancedInputAction.Ray("aim");
        ray.EffectiveOwnership.Should().Be(BindingOwnership.WhileActuated);
        ray.Ownership = BindingOwnership.Latest;
        ray.EffectiveOwnership.Should().Be(BindingOwnership.Latest);
    }

    [Fact]
    public void Ownership_WhilePresentKeepsAnIdleOwner_WhileActuatedYieldsToAnActiveBinding()
    {
        WithGloves((system, backend, player, grip, left, right) =>
        {
            backend.Reading(0, Glove(0.5f));
            system.Tick(Rig.Dt);
            player.GetState(grip).SourceBinding.Should().BeSameAs(left);

            // The left glove stays tracked but idle while the right one is used.
            backend.Reading(0, Glove(0.5f, actuated: false));
            backend.Reading(1, Glove(0.7f));
            system.Tick(Rig.Dt);
            player.GetState(grip).SourceBinding.Should().BeSameAs(left, "WhilePresent (the default) keeps a present owner");

            grip.Ownership = BindingOwnership.WhileActuated;
            system.Tick(Rig.Dt);
            player.GetState(grip).SourceBinding.Should().BeSameAs(right, "an idle owner yields to an actuated binding");
            player.GetValue(grip).IsActuated.Should().BeTrue();

            // The right glove is lost: the left one, still present, takes the action back rather than nothing.
            backend.Lose(1);
            system.Tick(Rig.Dt);
            player.GetState(grip).SourceBinding.Should().BeSameAs(left);
            player.GetValue(grip).IsPresent.Should().BeTrue();
        });
    }

    [Fact]
    public void Ownership_WhileTriggered_KeepsTheOwnerWhileItsTriggersAreOngoing()
    {
        WithGloves((system, backend, player, grip, left, right) =>
        {
            grip.Ownership = BindingOwnership.WhileTriggered;
            left.Triggers.Add(new HoldTrigger { HoldSeconds = 10f });
            player.RefreshBindings();
            backend.Reading(0, Glove(0.5f));
            system.Tick(Rig.Dt);
            player.GetState(grip).SourceBinding.Should().BeSameAs(left);

            backend.Reading(1, Glove(0.9f));
            system.Tick(Rig.Dt);
            player.GetState(grip).SourceBinding.Should().BeSameAs(left, "its hold is still ongoing");

            backend.Reading(0, Glove(0.5f, actuated: false));   // the hold is let go: its triggers go idle
            system.Tick(Rig.Dt);
            player.GetState(grip).SourceBinding.Should().BeSameAs(right);
        });
    }

    [Fact]
    public void Ownership_StrongestAndLatest_ChooseAfreshEveryFrame()
    {
        WithGloves((system, backend, player, grip, left, right) =>
        {
            grip.Ownership = BindingOwnership.Strongest;
            backend.Reading(0, Glove(0.3f));
            backend.Reading(1, Glove(0.9f));
            system.Tick(Rig.Dt);
            player.GetState(grip).SourceBinding.Should().BeSameAs(right, "the stronger reading wins");
            backend.Reading(0, Glove(0.95f));
            system.Tick(Rig.Dt);
            player.GetState(grip).SourceBinding.Should().BeSameAs(left);

            grip.Ownership = BindingOwnership.Latest;
            backend.Reading(0, Glove(0.5f, actuated: false));
            backend.Reading(1, Glove(0.5f, actuated: false));
            system.Tick(Rig.Dt);
            backend.Reading(1, Glove(0.2f));
            system.Tick(Rig.Dt);
            backend.Reading(0, Glove(0.2f));   // the right one is still held: the left one is newer
            system.Tick(Rig.Dt);
            player.GetState(grip).SourceBinding.Should().BeSameAs(left, "the binding actuated last wins");
            backend.Reading(0, Glove(0.2f, actuated: false));
            system.Tick(Rig.Dt);
            player.GetState(grip).SourceBinding.Should().BeSameAs(right, "the only one still actuated");
        });
    }

    [Fact]
    public void Ownership_Explicit_UsesTheBindingSetInCode_WhateverItsValue()
    {
        WithGloves((system, backend, player, grip, left, right) =>
        {
            grip.Ownership = BindingOwnership.Explicit;
            backend.Reading(0, Glove(0.8f));
            backend.Reading(1, Glove(0.4f, actuated: false));
            system.Tick(Rig.Dt);
            player.GetValue(grip).IsPresent.Should().BeFalse("no owner is set");
            player.GetState(grip).SourceBinding.Should().BeNull();

            player.SetBindingOwner(grip, right);
            system.Tick(Rig.Dt);
            player.GetState(grip).SourceBinding.Should().BeSameAs(right, "even though the left glove is the one actuated");
            player.GetState(grip).ExplicitOwner.Should().BeSameAs(right);
            player.GetValue(grip).IsActuated.Should().BeFalse();

            player.SetBindingOwner(grip, null);
            system.Tick(Rig.Dt);
            player.GetValue(grip).IsPresent.Should().BeFalse();
        });
    }

    // ------------------------------------------------------------------
    //  STV-30: a touch's release velocity
    // ------------------------------------------------------------------

    private static InputEventScreenTouch Touch(int finger, bool down, Vector2 at, bool canceled = false)
        => new() { Index = finger, Pressed = down, Position = at, Canceled = canceled };

    private static InputEventScreenDrag Drag(int finger, Vector2 at, Vector2 relative, Vector2 velocity)
        => new() { Index = finger, Position = at, Relative = relative, Velocity = velocity, Pressure = 0.5f };

    [Fact]
    public void TouchRelease_KeepsTheLastVelocity_UnlessTheFingerWasHeldStill_AndACancelReportsNone()
    {
        var finger = EnhancedInputAction.Contact("finger");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(finger, InputSource.ForTouch(TouchChannel.Contact))));
        ulong now = 1_000_000;
        rig.Player.Clock = () => now;
        void Step(InputEvent e = null)
        {
            if (e != null) rig.Player.FeedEvent(e);
            rig.Tick();
            now += 16_000;
        }

        // A flick: moved, then lifted in the next frame.
        Step(Touch(0, true, new Vector2(10, 10)));
        Step(Drag(0, new Vector2(30, 10), new Vector2(20, 0), new Vector2(1200, 0)));
        rig.Player.ReadTouch(finger).Velocity.Should().Be(new Vector2(1200, 0));
        Step(Touch(0, false, new Vector2(30, 10)));
        var flick = rig.Player.ReadTouch(finger);
        flick.Phase.Should().Be(ContactPhase.Ended);
        flick.Velocity.Should().Be(new Vector2(1200, 0), "the release keeps the movement it ended with");
        flick.VelocityValid.Should().BeTrue();
        rig.Player.GetValue(finger).Has(ActionValueFlags.LinearVelocityTracked).Should().BeTrue();

        // Moved, then held still for half a second before lifting: no stale velocity.
        Step();
        Step(Touch(0, true, new Vector2(10, 10)));
        Step(Drag(0, new Vector2(30, 10), new Vector2(20, 0), new Vector2(900, 0)));
        for (int i = 0; i < 30; i++) Step();
        Step(Touch(0, false, new Vector2(30, 10)));
        var rest = rig.Player.ReadTouch(finger);
        rest.Phase.Should().Be(ContactPhase.Ended);
        rest.Velocity.Should().Be(Vector2.Zero, "a finger held still longer than ReleaseVelocityWindow ends at rest");
        rest.VelocityValid.Should().BeTrue("zero is the real release velocity");

        // Taken away by the system mid-drag: no release movement.
        Step();
        Step(Touch(0, true, new Vector2(10, 10)));
        rig.Player.FeedEvent(Drag(0, new Vector2(30, 10), new Vector2(20, 0), new Vector2(800, 0)));
        Step(Touch(0, false, new Vector2(30, 10), canceled: true));
        var canceled = rig.Player.ReadTouch(finger);
        canceled.Phase.Should().Be(ContactPhase.Canceled);
        canceled.Velocity.Should().Be(Vector2.Zero);
        canceled.Delta.Should().Be(Vector2.Zero);
        canceled.VelocityValid.Should().BeFalse();
        canceled.Position.Should().Be(new Vector2(30, 10), "the last known position");
    }

    // ------------------------------------------------------------------
    //  STV-31: partial poses on sources tied to no device
    // ------------------------------------------------------------------

    [Fact]
    public void RotationOnlyPose_IsReadFromItsDevice_AndAFullyTrackedOneIsPreferred()
    {
        var head = EnhancedInputAction.Pose("head");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new PoseRig();
        try
        {
            var player = Hosted.Backends(system);
            player.AddContext(Make.Context("C", Make.Bind(head, InputSourcePath.Parse("pose(@ctl:aim)"))));
            system.AddBackend(backend);

            var turn = Quaternion.FromEuler(new Vector3(0, 0.7f, 0));
            backend.Pose(1, "aim", new InputPose { Rotation = turn, Tracking = TrackingFlags.Rotation });
            system.Tick(Rig.Dt);
            var value = player.GetValue(head);
            value.IsValid.Should().BeTrue("a rotation-only tracker is a valid, partial pose");
            value.Sample.SourceId.Should().Be(1);
            var pose = player.ReadPose(head);
            pose.State.Should().Be(TrackingState.Partial);
            pose.Tracking.Should().Be(TrackingFlags.Rotation);
            pose.Rotation.IsEqualApprox(turn).Should().BeTrue();
            pose.Position.Should().Be(Vector3.Zero, "a neutral position: Tracking says it is not real");

            // A fully tracked device appears: it has the pose's first part, so it is preferred (never mixed).
            var right = Quaternion.FromEuler(new Vector3(0.2f, 0, 0));
            backend.Pose(0, "aim", new InputPose { Position = new Vector3(1, 2, 3), Rotation = right, Tracking = TrackingFlags.Position | TrackingFlags.Rotation });
            system.Tick(Rig.Dt);
            pose = player.ReadPose(head);
            player.GetValue(head).Sample.SourceId.Should().Be(0);
            pose.Position.Should().Be(new Vector3(1, 2, 3));
            pose.Rotation.IsEqualApprox(right).Should().BeTrue("the rotation comes from the same device as the position");
            pose.State.Should().Be(TrackingState.Tracked);
        }
        finally { system.Free(); }
    }

    // ------------------------------------------------------------------
    //  STV-32: strict typed conversions
    // ------------------------------------------------------------------

    [Fact]
    public void Conversions_ReadOnlyWhatAValueHolds()
    {
        var angles = new Vector3(0.1f, 0.2f, 0.3f);
        ActionValue.From(ActionValueKind.Euler, angles).AsEuler().Should().Be(angles, "an Euler value is returned as it is");
        var q = Quaternion.FromEuler(angles);
        ActionValue.From(ActionValueKind.Quaternion, new Vector4(q.X, q.Y, q.Z, q.W)).AsEuler().DistanceTo(angles).Should().BeLessThan(1e-4f);

        var tracked = ActionValue.FromPose(new InputPose { Rotation = q, Tracking = TrackingFlags.Rotation });
        tracked.TryAsEuler(out var poseAngles).Should().BeTrue();
        poseAngles.DistanceTo(angles).Should().BeLessThan(1e-4f);
        var positionOnly = ActionValue.FromPose(new InputPose { Position = Vector3.One, Tracking = TrackingFlags.Position });
        positionOnly.TryAsEuler(out _).Should().BeFalse("its rotation is not tracked");
        positionOnly.AsEuler().Should().Be(Vector3.Zero);

        foreach (var kind in new[] { ActionValueKind.Axis3D, ActionValueKind.Pose2D, ActionValueKind.Ray3D, ActionValueKind.TouchContact,
                     ActionValueKind.PenSample, ActionValueKind.Skeleton, ActionValueKind.Digital })
        {
            var value = ActionValue.Zero(kind);
            value.Invoking(v => v.AsEuler()).Should().Throw<InvalidOperationException>($"a {kind} value is not a rotation");
            value.Invoking(v => v.AsQuaternion()).Should().Throw<InvalidOperationException>();
            value.TryAsEuler(out _).Should().BeFalse();
            value.TryAsQuaternion(out var identity).Should().BeFalse();
            identity.Should().Be(Quaternion.Identity);
        }

        var vector = ActionValue.From(ActionValueKind.Axis3D, new Vector3(1, 2, 3));
        vector.Invoking(v => v.AsPose()).Should().Throw<InvalidOperationException>("a vector is not a position because of its size");
        vector.TryAsPose(out _).Should().BeFalse();
        ActionValue.Zero(ActionValueKind.Skeleton).Invoking(v => v.AsPose()).Should().Throw<InvalidOperationException>("pick a joint");
        ActionValue.From(ActionValueKind.Axis2D, new Vector4(1, 1, 0, 0)).Invoking(v => v.AsPose2D()).Should().Throw<InvalidOperationException>();
        vector.Invoking(v => v.AsRay()).Should().Throw<InvalidOperationException>();
        vector.Invoking(v => v.AsTouch()).Should().Throw<InvalidOperationException>();
        vector.Invoking(v => v.AsPen()).Should().Throw<InvalidOperationException>();
        vector.TryAsTouch(out var none).Should().BeFalse();
        none.FingerId.Should().Be(-1);

        ActionValue.Zero(ActionValueKind.TouchContact).TryAsTouch(out _).Should().BeFalse("no contact");
        ActionValue.Zero(ActionValueKind.Ray3D).AsRay().IsValid.Should().BeFalse("its own kind, just not valid now");

        // The player's readers: no action reads as nothing; an action of another kind throws.
        using var rig = new Rig();
        rig.Player.ReadPose(null).State.Should().Be(TrackingState.Unavailable);
        rig.Player.ReadRotation(null).Should().Be(Quaternion.Identity);
        var move = EnhancedInputAction.Create("move", ActionValueKind.Axis3D);
        rig.Player.Invoking(p => p.ReadRotation(move)).Should().Throw<InvalidOperationException>();
    }

    // ------------------------------------------------------------------
    //  STV-33 … STV-36: Latest by event order, injected input under the policy, the owner's own lifecycle, partial rays
    // ------------------------------------------------------------------

    [Fact]
    public void Latest_OrdersBindingsByTheEventsOfOneFrame()
    {
        WithGloves((system, backend, player, grip, left, right) =>
        {
            grip.Ownership = BindingOwnership.Latest;
            // Both gloves are actuated in the same frame: the left one's event first, the right one's after it.
            backend.Reading(0, Glove(0.4f));
            backend.Reading(1, Glove(0.4f));
            system.Tick(Rig.Dt);
            player.GetState(grip).SourceBinding.Should().BeSameAs(right, "its event came later in the frame, whatever the priority order");
        });
    }

    [Fact]
    public void InjectedInput_TakesPartInTheOwnershipPolicy()
    {
        WithGloves((system, backend, player, grip, left, right) =>
        {
            // WhilePresent: an injection does not replace a present owner, even an idle one.
            backend.Reading(0, Glove(0.5f));
            system.Tick(Rig.Dt);
            backend.Reading(0, Glove(0.5f, actuated: false));
            player.InjectInput(grip, Glove(0.9f));
            system.Tick(Rig.Dt);
            player.GetState(grip).SourceBinding.Should().BeSameAs(left, "the present owner keeps the action");

            // WhileActuated: the idle owner yields to the actuated injection, which then owns the action.
            grip.Ownership = BindingOwnership.WhileActuated;
            player.InjectInput(grip, Glove(0.9f));
            system.Tick(Rig.Dt);
            player.GetState(grip).SourceBinding.Should().BeNull("the injected input owns it");
            player.GetValue(grip).AsVector4().X.Should().BeApproximately(0.9f, 1e-6f);

            // Strongest: the injection is compared like a binding.
            grip.Ownership = BindingOwnership.Strongest;
            backend.Reading(0, Glove(0.5f));
            player.InjectInput(grip, Glove(0.2f));
            system.Tick(Rig.Dt);
            player.GetState(grip).SourceBinding.Should().BeSameAs(left, "the glove is stronger");
            player.InjectInput(grip, Glove(0.8f));
            system.Tick(Rig.Dt);
            player.GetState(grip).SourceBinding.Should().BeNull("the injection is stronger now");

            // Explicit: injected input reaches the action only when it is the owner set in code.
            grip.Ownership = BindingOwnership.Explicit;
            player.InjectInput(grip, Glove(0.8f));
            system.Tick(Rig.Dt);
            player.GetValue(grip).IsPresent.Should().BeFalse("no owner is set: the injection is not one");
            player.SetInjectedInputOwner(grip);
            player.GetState(grip).ExplicitOwnerIsInjection.Should().BeTrue();
            player.InjectInput(grip, Glove(0.3f));
            system.Tick(Rig.Dt);
            player.GetValue(grip).AsVector4().X.Should().BeApproximately(0.3f, 1e-6f, "the glove is actuated too, but the injection is the owner");
            player.SetBindingOwner(grip, left);
            player.GetState(grip).ExplicitOwnerIsInjection.Should().BeFalse();
        });
    }

    [Fact]
    public void AnotherBindingsDisconnect_DoesNotEndTheOwnersActivation()
    {
        WithGloves((system, backend, player, grip, left, right) =>
        {
            backend.Reading(0, Glove(0.5f));
            backend.Reading(1, Glove(0.5f, actuated: false));
            system.Tick(Rig.Dt);
            player.IsTriggered(grip).Should().BeTrue();
            player.GetState(grip).SourceBinding.Should().BeSameAs(left);

            // The right glove is unplugged as the left one, the owner, is let go: one input event (a hub reporting both).
            player.Raw.BeginEventGroup();
            backend.Unplug(1);
            backend.Reading(0, Glove(0.5f, actuated: false));
            player.Raw.EndEventGroup();
            system.Tick(Rig.Dt);
            player.WasCompleted(grip).Should().BeTrue("the owner was released");
            player.WasCanceled(grip).Should().BeFalse("the other glove's disconnect is not this activation's end");
            player.GetState(grip).EndReason.Should().Be(InputEndReason.Released);
        });
    }

    [Fact]
    public void TheOwnersTrackingLoss_IsNotHiddenByAnotherTrackedBinding()
    {
        WithGloves((system, backend, player, grip, left, right) =>
        {
            grip.Ownership = BindingOwnership.Explicit;
            player.SetBindingOwner(grip, left);
            backend.Reading(0, Glove(0.5f));
            backend.Reading(1, Glove(0.5f));
            system.Tick(Rig.Dt);
            player.IsTriggered(grip).Should().BeTrue();
            player.GetState(grip).IsTracked.Should().BeTrue();

            backend.Lose(0);   // the owner loses tracking; the right glove is still tracked
            system.Tick(Rig.Dt);
            player.GetState(grip).IsTracked.Should().BeFalse("tracking is the owner's");
            player.WasCanceled(grip).Should().BeTrue();
            player.GetState(grip).EndReason.Should().Be(InputEndReason.TrackingLost);
        });
    }

    [Fact]
    public void Ray_WithoutAnOrigin_IsPartial_NotARayFromZero()
    {
        var aim = EnhancedInputAction.Ray("aim");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new GloveRig();
        try
        {
            var player = Hosted.Backends(system);
            player.AddContext(Make.Context("C", Make.Bind(aim, InputSourcePath.Parse("ray(@glove:aim)"))));
            system.AddBackend(backend);

            var turn = Quaternion.FromEuler(new Vector3(0, 0.5f, 0));
            backend.Orientation(0, turn);   // a three-degrees-of-freedom pointer: no position
            system.Tick(Rig.Dt);
            var value = player.GetValue(aim);
            value.IsPresent.Should().BeTrue();
            value.IsValid.Should().BeFalse("a ray needs both an origin and a direction");
            value.IsActuated.Should().BeFalse();
            value.Has(ActionValueFlags.RotationTracked).Should().BeTrue("the direction is real");
            value.Has(ActionValueFlags.PositionTracked).Should().BeFalse("the origin is unknown, not zero");
            var ray = player.ReadRay(aim);
            ray.HasDirection.Should().BeTrue();
            ray.HasOrigin.Should().BeFalse();
            ray.Direction.IsEqualApprox(turn * Vector3.Forward).Should().BeTrue();
            value.TryAsRay(out _).Should().BeFalse();

            backend.Position(0, new Vector3(1, 1, 0));
            system.Tick(Rig.Dt);
            ray = player.ReadRay(aim);
            ray.IsValid.Should().BeTrue();
            ray.HasOrigin.Should().BeTrue();
            ray.Origin.Should().Be(new Vector3(1, 1, 0));
            player.IsTriggered(aim).Should().BeTrue();
        }
        finally { system.Free(); }

        // A direction alone bound to a ray action: partial too.
        var origin = ActionValue.FromRay(Vector3.One, Vector3.Forward, hasOrigin: false);
        origin.AsRay().Origin.Should().Be(Vector3.Zero);
        origin.IsValid.Should().BeFalse();
        ActionValue.FromRay(Vector3.Zero, Vector3.Forward).IsValid.Should().BeTrue("a real origin at zero is still a ray");
    }
}
