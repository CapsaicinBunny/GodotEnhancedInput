using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// STV-1 … STV-16: structured value types — Integer, Enum, Pose2D, Pose3D, Ray3D, TouchContact, PenSample — with
/// flags kept apart from numbers, one coherent sample per reading, owners that hold until the final sample, field
/// targeted modifiers and triggers, enum options by id, integer rounding, recording and replay.
/// </summary>
[Collection("Godot")]
public class StructuredValueTests
{
    // ------------------------------------------------------------------
    //  Helpers
    // ------------------------------------------------------------------

    /// <summary>Two XR-like controllers whose poses are committed whole.</summary>
    private sealed class PoseRig : InputBackend
    {
        public override string Name => "poses";
        public override void Attached()
        {
            AddDevice("ctl", 0, "Left", "left-guid");
            AddDevice("ctl", 1, "Right", "right-guid");
        }
        public void Pose(int device, string pose, InputPose value) => SetPose("ctl", device, pose, value);
        public void Lose(int device, string pose) => ClearPose("ctl", device, pose);
        public void Part(int device, string control, Vector4 value) => SetTrackedControl("ctl", device, control, value);
    }

    private static InputPose Tracked(Vector3 position, Quaternion rotation, Vector3? velocity = null) => new()
    {
        Position = position, Rotation = rotation, LinearVelocity = velocity ?? Vector3.Zero, AngularVelocity = Vector3.Zero,
        Tracking = TrackingFlags.Position | TrackingFlags.Rotation | TrackingFlags.LinearVelocity | TrackingFlags.AngularVelocity,
    };

    private static InputEventScreenTouch Touch(int finger, bool down, Vector2 at, bool canceled = false)
        => new() { Index = finger, Pressed = down, Position = at, Canceled = canceled };

    private static InputEventScreenDrag Drag(int finger, Vector2 at, Vector2 relative, float pressure = 0.5f)
        => new() { Index = finger, Position = at, Relative = relative, Velocity = relative * 60f, Pressure = pressure };

    // ------------------------------------------------------------------
    //  STV-1: the value layout
    // ------------------------------------------------------------------

    [Fact]
    public void ExistingKindNumbers_AreUnchanged_AndNewKindsAreAppended()
    {
        // Serialized resources store these numbers: nothing before Euler may move.
        ((int)ActionValueKind.Digital).Should().Be(0);
        ((int)ActionValueKind.Axis1D).Should().Be(1);
        ((int)ActionValueKind.Axis2D).Should().Be(2);
        ((int)ActionValueKind.Axis3D).Should().Be(3);
        ((int)ActionValueKind.Axis4D).Should().Be(4);
        ((int)ActionValueKind.Quaternion).Should().Be(5);
        ((int)ActionValueKind.Euler).Should().Be(6);
        ((int)ActionValueKind.Integer).Should().Be(7);
        ((int)ActionValueKind.PenSample).Should().Be(13);
        ((int)CompositeMode.AnyOf).Should().Be(3);
        ((int)CompositeMode.Pose).Should().Be(4);
        ((int)TouchChannel.Drag).Should().Be(2);
        ((int)TouchChannel.Contact).Should().Be(3);
        ((int)PenChannel.Eraser).Should().Be(2);
        ((int)PenChannel.Sample).Should().Be(3);
        ((int)RawKind.JoyTouchpad).Should().Be(20);
        ((int)RecordedInputKind.Channel).Should().Be(10);
    }

    [Fact]
    public void NumericValues_KeepTheirMeaning_AndHaveNoFlags()
    {
        var v = new ActionValue(ActionValueKind.Axis2D, new Vector3(0.5f, -1f, 0f));
        v.Flags.Should().Be(ActionValueFlags.None);
        v.Lane1.Should().Be(Vector4.Zero);
        v.IsNonZero.Should().BeTrue();
        v.IsPresent.Should().BeTrue();
        v.Should().Be(new ActionValue(ActionValueKind.Axis2D, new Vector3(0.5f, -1f, 0f)));
        v.GetField(ValueField.Primary).Should().Be(new Vector4(0.5f, -1f, 0f, 0f));
        ActionValue.Zero(ActionValueKind.Axis1D).IsNonZero.Should().BeFalse();
    }

    [Fact]
    public void Fields_MapToTheirParts_AndWithFieldKeepsFlags()
    {
        var pose = ActionValue.FromPose(Tracked(new Vector3(1, 2, 3), Quaternion.FromEuler(new Vector3(0, 1, 0)), new Vector3(4, 5, 6)), new InputSampleInfo(42, 7, 1));
        pose.GetField(ValueField.Position).Should().Be(new Vector4(1, 2, 3, 0));
        pose.GetField(ValueField.Primary).Should().Be(new Vector4(1, 2, 3, 0));
        pose.GetField(ValueField.Velocity).Should().Be(new Vector4(4, 5, 6, 0));
        pose.GetField(ValueField.Pressure).Should().Be(Vector4.Zero, "a pose has no pressure");
        var moved = pose.WithField(ValueField.Position, new Vector4(9, 9, 9, 0));
        moved.AsPose().Position.Should().Be(new Vector3(9, 9, 9));
        moved.Flags.Should().Be(pose.Flags);
        moved.Sample.Should().Be(new InputSampleInfo(42, 7, 1));
        moved.AsPose().Rotation.IsEqualApprox(pose.AsPose().Rotation).Should().BeTrue();
    }

    // ------------------------------------------------------------------
    //  STV-2: presence, validity, actuation and magnitude
    // ------------------------------------------------------------------

    [Fact]
    public void PresenceValidityActuationAndMagnitude_AreSeparate()
    {
        // A tracked pose at rest at the origin: present, valid and actuated, with a zero magnitude.
        var rest = ActionValue.FromPose(Tracked(Vector3.Zero, Quaternion.Identity));
        rest.IsPresent.Should().BeTrue();
        rest.IsValid.Should().BeTrue();
        rest.IsActuated.Should().BeTrue();
        rest.Magnitude.Should().Be(0f);

        // An incoherent pose is present but not valid, and not actuated.
        var mixed = ActionValue.FromPose(Tracked(Vector3.One, Quaternion.Identity), coherent: false);
        mixed.IsPresent.Should().BeTrue();
        mixed.IsValid.Should().BeFalse();
        mixed.IsActuated.Should().BeFalse();

        // A contact's final sample is present (it is a reading) but no longer actuated.
        var ended = ActionValue.FromTouch(new TouchContact { FingerId = 0, Position = new Vector2(5, 5), Phase = ContactPhase.Ended });
        ended.IsPresent.Should().BeTrue();
        ended.IsActuated.Should().BeFalse();

        // Option 0 is a real option.
        var first = ActionValue.FromOption(0, actuated: false);
        first.IsPresent.Should().BeTrue();
        first.AsOptionIndex().Should().Be(0);
    }

    // ------------------------------------------------------------------
    //  STV-3, STV-4: one device per sample, committed whole
    // ------------------------------------------------------------------

    [Fact]
    public void Pose_ReadsEveryPartFromOneDevice_NeverMixingControllers()
    {
        var hand = EnhancedInputAction.Pose("hand");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new PoseRig();
        try
        {
            var player = system.GetPlayer(0);
            player.AddContext(Make.Context("C", Make.Bind(hand, InputSourcePath.Parse("pose(@ctl:aim)"))));
            system.AddBackend(backend);

            // The left controller only knows its rotation; the right one is fully tracked. The pose must be the
            // right one's alone — never the left rotation with the right position.
            var leftRotation = Quaternion.FromEuler(new Vector3(0, 1.2f, 0));
            var rightRotation = Quaternion.FromEuler(new Vector3(0.3f, 0, 0));
            backend.Pose(0, "aim", new InputPose { Rotation = leftRotation, Tracking = TrackingFlags.Rotation });
            backend.Pose(1, "aim", Tracked(new Vector3(1, 2, 3), rightRotation));
            system.Tick(Rig.Dt);

            var pose = player.ReadPose(hand);
            pose.Position.Should().Be(new Vector3(1, 2, 3));
            pose.Rotation.IsEqualApprox(rightRotation).Should().BeTrue("both parts come from the right controller");
            player.GetValue(hand).Sample.SourceId.Should().Be(1);
            player.GetValue(hand).Has(ActionValueFlags.Coherent).Should().BeTrue();

            // The left controller gains its position: the reading stays with the controller it follows.
            backend.Pose(0, "aim", Tracked(new Vector3(-1, 0, 0), leftRotation));
            backend.Pose(1, "aim", Tracked(new Vector3(1, 2, 3), rightRotation));
            system.Tick(Rig.Dt);
            player.GetValue(hand).Sample.SourceId.Should().Be(1);
        }
        finally { system.Free(); }
    }

    [Fact]
    public void Pose_CommittedWhole_SharesOneSequence_AndPartsFromTwoSamplesAreNotValid()
    {
        var whole = EnhancedInputAction.Pose("whole");
        var torn = EnhancedInputAction.Pose("torn");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new PoseRig();
        try
        {
            var player = system.GetPlayer(0);
            player.AddContext(Make.Context("C",
                Make.Bind(whole, InputSourcePath.Parse("pose(@ctl0:aim)")),
                // Position of one committed pose, rotation of another: two different measurements.
                Make.Bind(torn, InputSourcePath.Parse("pose(@ctl0:aim/position, @ctl0:grip/orientation)"))));
            system.AddBackend(backend);
            backend.Pose(0, "aim", Tracked(Vector3.One, Quaternion.Identity));
            backend.Pose(0, "grip", Tracked(Vector3.Zero, Quaternion.FromEuler(new Vector3(0, 0.5f, 0))));
            system.Tick(Rig.Dt);

            var value = player.GetValue(whole);
            value.Sample.Sequence.Should().NotBe(0u);
            value.IsValid.Should().BeTrue();
            player.IsTriggered(whole).Should().BeTrue();

            var mixed = player.GetValue(torn);
            mixed.IsPresent.Should().BeTrue();
            mixed.Has(ActionValueFlags.Coherent).Should().BeFalse("its parts carry two different sequences");
            mixed.IsValid.Should().BeFalse();
            player.IsTriggered(torn).Should().BeFalse();
        }
        finally { system.Free(); }
    }

    [Fact]
    public void Pose_TrackingLost_EndsCanceled_NotReleased()
    {
        var hand = EnhancedInputAction.Pose("hand");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new PoseRig();
        try
        {
            var player = system.GetPlayer(0);
            player.AddContext(Make.Context("C", Make.Bind(hand, InputSource.Pose("ctl", "aim"))));
            system.AddBackend(backend);
            backend.Pose(0, "aim", Tracked(Vector3.Zero, Quaternion.Identity));
            system.Tick(Rig.Dt);
            player.IsTriggered(hand).Should().BeTrue("a tracked pose at the origin is input");
            player.ReadPose(hand).State.Should().Be(TrackingState.Tracked);

            backend.Lose(0, "aim");
            system.Tick(Rig.Dt);
            player.WasCanceled(hand).Should().BeTrue();
            player.WasCompleted(hand).Should().BeFalse();
            player.GetState(hand).EndReason.Should().Be(InputEndReason.TrackingLost);
            player.GetValue(hand).IsPresent.Should().BeFalse();
        }
        finally { system.Free(); }
    }

    // ------------------------------------------------------------------
    //  STV-5: touch contacts
    // ------------------------------------------------------------------

    [Fact]
    public void Contact_GoesThroughItsPhases_AndTheFinalSampleCompletesTheAction()
    {
        var finger = EnhancedInputAction.Contact("finger");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(finger, InputSourcePath.Parse("touch:contact"))));
        var phases = new List<ContactPhase>();
        ActionValue completed = default;
        rig.Player.Bind(finger, ActionEvents.Completed, e => completed = e.Value);

        rig.Player.FeedEvent(Touch(0, true, new Vector2(10, 10)));
        rig.Tick();
        phases.Add(rig.Player.ReadTouch(finger).Phase);
        rig.Player.IsTriggered(finger).Should().BeTrue();

        rig.Player.FeedEvent(Drag(0, new Vector2(20, 10), new Vector2(10, 0), pressure: 0.7f));
        rig.Tick();
        var moving = rig.Player.ReadTouch(finger);
        phases.Add(moving.Phase);
        moving.Delta.Should().Be(new Vector2(10, 0));
        moving.Pressure.Should().BeApproximately(0.7f, 1e-6f);
        moving.Velocity.Should().Be(new Vector2(600, 0));

        rig.Tick();
        phases.Add(rig.Player.ReadTouch(finger).Phase);

        rig.Player.FeedEvent(Touch(0, false, new Vector2(20, 10)));
        rig.Tick();
        phases.Should().Equal(ContactPhase.Began, ContactPhase.Moved, ContactPhase.Stationary);
        rig.Player.WasCompleted(finger).Should().BeTrue();
        completed.AsTouch().Phase.Should().Be(ContactPhase.Ended, "the final sample is the one the action ends with");
        completed.AsTouch().Position.Should().Be(new Vector2(20, 10));
        completed.AsTouch().FingerId.Should().Be(0);

        rig.Tick();
        rig.Player.GetValue(finger).IsPresent.Should().BeFalse();
    }

    [Fact]
    public void Contact_StaysWithItsFinger_UntilItsFinalSample()
    {
        var finger = EnhancedInputAction.Contact("finger");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(finger, InputSource.ForTouch(TouchChannel.Contact))));
        rig.Player.FeedEvent(Touch(3, true, new Vector2(100, 100)));
        rig.Tick();
        rig.Player.FeedEvent(Touch(1, true, new Vector2(5, 5)));   // a lower-numbered finger arrives
        rig.Tick();
        rig.Player.ReadTouch(finger).FingerId.Should().Be(3, "a drag never changes hands half-way");

        // Finger 3 lifts while finger 1 is still down: finger 3's Ended sample is delivered first.
        rig.Player.FeedEvent(Touch(3, false, new Vector2(110, 100)));
        rig.Tick();
        var last = rig.Player.ReadTouch(finger);
        last.FingerId.Should().Be(3);
        last.Phase.Should().Be(ContactPhase.Ended);
        rig.Player.WasCompleted(finger).Should().BeTrue();

        rig.Tick();
        var next = rig.Player.ReadTouch(finger);
        next.FingerId.Should().Be(1);
        next.Phase.Should().Be(ContactPhase.Began);
    }

    [Fact]
    public void Contact_TakenByTheSystem_EndsCanceled_WithItsFinalSample()
    {
        var finger = EnhancedInputAction.Contact("finger");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(finger, InputSource.ForTouch(TouchChannel.Contact))));
        rig.Player.FeedEvent(Touch(0, true, new Vector2(10, 10)));
        rig.Tick();
        rig.Player.FeedEvent(Touch(0, false, new Vector2(10, 10), canceled: true));
        rig.Tick();
        rig.Player.WasCanceled(finger).Should().BeTrue();
        rig.Player.WasCompleted(finger).Should().BeFalse();
        rig.Player.GetState(finger).EndReason.Should().Be(InputEndReason.SystemCanceled);
        rig.Player.ReadTouch(finger).Phase.Should().Be(ContactPhase.Canceled);
    }

    [Fact]
    public void Contact_TapWithinOneFrame_IsBeganThenEnded()
    {
        var finger = EnhancedInputAction.Contact("finger");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(finger, InputSource.ForTouch(TouchChannel.Contact))));
        var seen = new List<ContactPhase>();
        rig.Player.Bind(finger, ActionEvents.Started | ActionEvents.Completed, e => seen.Add(e.Value.AsTouch().Phase));
        rig.Player.FeedEvent(Touch(0, true, new Vector2(1, 1)));
        rig.Player.FeedEvent(Touch(0, false, new Vector2(1, 1)));
        rig.Tick();
        seen.Should().Equal(ContactPhase.Began, ContactPhase.Ended);
    }

    [Fact]
    public void TouchCount_FeedsIntegerActions()
    {
        var fingers = EnhancedInputAction.Integer("fingers");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(fingers, InputSourcePath.Parse("touch:count"))));
        rig.Player.FeedEvent(Touch(0, true, Vector2.Zero));
        rig.Player.FeedEvent(Touch(1, true, Vector2.One));
        rig.Tick();
        rig.Player.ReadInt(fingers).Should().Be(2);
        rig.Player.FeedEvent(Touch(1, false, Vector2.One));
        rig.Tick();
        rig.Player.ReadInt(fingers).Should().Be(1);
    }

    // ------------------------------------------------------------------
    //  STV-6: pens
    // ------------------------------------------------------------------

    [Fact]
    public void Pen_IsOneSample_WithPressureTiltAndEraser()
    {
        var pen = EnhancedInputAction.Pen("pen");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(pen, InputSourcePath.Parse("pen:sample"))));
        rig.Player.FeedEvent(new InputEventMouseMotion { Position = new Vector2(40, 30), Relative = new Vector2(2, 1), Pressure = 0.6f, Tilt = new Vector2(0.2f, -0.1f) });
        rig.Tick();
        var sample = rig.Player.ReadPen(pen);
        sample.InContact.Should().BeTrue();
        sample.Position.Should().Be(new Vector2(40, 30));
        sample.Pressure.Should().BeApproximately(0.6f, 1e-6f);
        sample.Tilt.Should().Be(new Vector2(0.2f, -0.1f));
        sample.Eraser.Should().BeFalse();
        sample.Hovering.Should().BeFalse("Godot does not report hovering");
        rig.Player.IsTriggered(pen).Should().BeTrue();

        rig.Player.FeedEvent(new InputEventMouseMotion { Position = new Vector2(41, 30), Pressure = 0.5f, PenInverted = true });
        rig.Tick();
        rig.Player.ReadPen(pen).Eraser.Should().BeTrue();

        rig.Player.FeedEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = new Vector2(41, 30) });
        rig.Tick();
        rig.Player.ReadPen(pen).InContact.Should().BeFalse();
        rig.Player.WasCompleted(pen).Should().BeTrue();
    }

    // ------------------------------------------------------------------
    //  STV-7: rays
    // ------------------------------------------------------------------

    [Fact]
    public void Ray_FromAPose_PointsAlongItsMinusZ()
    {
        var aim = EnhancedInputAction.Ray("aim");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new PoseRig();
        try
        {
            var player = system.GetPlayer(0);
            player.AddContext(Make.Context("C", Make.Bind(aim, InputSourcePath.Parse("ray(@ctl:aim)"))));
            system.AddBackend(backend);
            var turned = Quaternion.FromEuler(new Vector3(0, Mathf.Pi / 2, 0));   // forward (−Z) turned to −X
            backend.Pose(0, "aim", Tracked(new Vector3(0, 1.5f, 0), turned));
            system.Tick(Rig.Dt);
            var ray = player.ReadRay(aim);
            ray.IsValid.Should().BeTrue();
            ray.Origin.Should().Be(new Vector3(0, 1.5f, 0));
            ray.Direction.DistanceTo(Vector3.Left).Should().BeLessThan(1e-5f);
            ray.PointAt(2f).DistanceTo(new Vector3(-2f, 1.5f, 0)).Should().BeLessThan(1e-5f);
        }
        finally { system.Free(); }
    }

    [Fact]
    public void Ray_FromThePointer_IsProjectedOncePerTick_AndRecordedAsSeen()
    {
        var point = EnhancedInputAction.Ray("point");
        var context = Make.Context("C", Make.Bind(point, InputSourcePath.Parse("ray(mouse:position)")));
        using var rig = new Rig().Add(context);
        float yaw = 0f;
        rig.Player.PointerRayProjector = p => (new Vector3(p.X, p.Y, 0), new Vector3(Mathf.Sin(yaw), 0, -Mathf.Cos(yaw)));
        rig.Player.StartRecording();
        rig.Player.FeedEvent(new InputEventMouseMotion { Position = new Vector2(3, 4) });
        rig.Tick();
        var live = rig.Player.ReadRay(point);
        live.IsValid.Should().BeTrue();
        live.Origin.Should().Be(new Vector3(3, 4, 0));
        var recording = rig.Player.StopRecording();

        // The camera turns before the replay: the replay still sees the ray that was seen.
        yaw = 1f;
        using var replay = new Rig().Add(context);
        replay.Player.PointerRayProjector = rig.Player.PointerRayProjector;
        replay.Player.StartReplay(InputRecording.FromJson(recording.ToJson()));
        replay.Tick();
        var replayed = replay.Player.ReadRay(point);
        replayed.Origin.Should().Be(live.Origin);
        replayed.Direction.DistanceTo(live.Direction).Should().BeLessThan(1e-6f);
    }

    // ------------------------------------------------------------------
    //  STV-8: modifiers change fields, never flags
    // ------------------------------------------------------------------

    [Fact]
    public void Modifiers_ChangeOnlyTheirFields_AndUnsupportedOnesAreSkipped()
    {
        var hand = EnhancedInputAction.Pose("hand");
        var binding = Make.Bind(hand, InputSource.Pose(InputSource.ForVirtual("p"), InputSource.ForVirtual("q")),
            new NormalizeModifier(),                                   // not for poses: skipped
            new DeadzoneModifier { Lower = 0.5f },                     // not for positions: skipped
            new ScaleModifier { Scale = new Vector3(2, 2, 2) });       // scales the position
        using var rig = new Rig().Add(Make.Context("C", binding));
        var rotation = Quaternion.FromEuler(new Vector3(0.1f, 0.2f, 0.3f));
        rig.Player.SetVirtualControl("p", new Vector3(0.1f, 0.2f, 0.3f));
        rig.Player.SetVirtualControl("q", ActionValue.FromQuaternion(rotation));
        rig.Tick();
        var value = rig.Player.GetValue(hand);
        value.AsPose().Position.DistanceTo(new Vector3(0.2f, 0.4f, 0.6f)).Should().BeLessThan(1e-6f);
        value.AsPose().Rotation.IsEqualApprox(rotation).Should().BeTrue("only the position was scaled");
        value.IsActuated.Should().BeTrue("flags never pass through a modifier");

        var issues = BindingValidator.Validate(new[] { Make.Context("V", binding) });
        issues.Should().Contain(i => i.Severity == IssueSeverity.Error && i.Message.Contains("NormalizeModifier"));
        issues.Should().Contain(i => i.Severity == IssueSeverity.Error && i.Message.Contains("DeadzoneModifier"));
        issues.Should().NotContain(i => i.Message.Contains("ScaleModifier"));
    }

    [Fact]
    public void RotationModifiers_TurnARayDirection_AndItStaysAUnitVector()
    {
        var aim = EnhancedInputAction.Ray("aim");
        var binding = Make.Bind(aim, InputSource.Ray(InputSource.ForVirtual("o"), InputSource.ForVirtual("d")),
            new ScaleModifier { Scale = new Vector3(3, 1, 1), Field = ValueField.Direction },
            new RotationOffsetModifier { OffsetDegrees = new Vector3(0, 90, 0), Local = false });
        using var rig = new Rig().Add(Make.Context("C", binding));
        rig.Player.SetVirtualControl("o", Vector3.Zero);
        rig.Player.SetVirtualControl("d", Vector3.Forward);
        rig.Tick();
        var ray = rig.Player.ReadRay(aim);
        ray.Direction.Length().Should().BeApproximately(1f, 1e-5f);
        ray.Direction.DistanceTo(Vector3.Left).Should().BeLessThan(1e-4f, "forward turned 90° about Y");
    }

    // ------------------------------------------------------------------
    //  STV-9: triggers
    // ------------------------------------------------------------------

    [Fact]
    public void ChangedTrigger_SeesARotationWithoutMovement()
    {
        var hand = EnhancedInputAction.Pose("hand");
        hand.Triggers.Add(new ChangedTrigger());
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(hand, InputSource.Pose(InputSource.ForVirtual("p"), InputSource.ForVirtual("q")))));
        rig.Player.SetVirtualControl("p", Vector3.One);
        rig.Player.SetVirtualControl("q", ActionValue.FromQuaternion(Quaternion.Identity));
        rig.Tick();
        rig.Tick();
        rig.Player.WasTriggered(hand).Should().BeFalse("nothing changed");
        rig.Player.SetVirtualControl("q", ActionValue.FromQuaternion(Quaternion.FromEuler(new Vector3(0, 0.4f, 0))));
        rig.Tick();
        rig.Player.WasTriggered(hand).Should().BeTrue("the controller turned in place");
    }

    [Fact]
    public void ThresholdTrigger_CanWatchAContactsPressure()
    {
        var press = EnhancedInputAction.Contact("press");
        press.Triggers.Add(new ThresholdTrigger { Threshold = 0.6f, Band = 0f, Direction = CrossingDirection.Rising, Field = ValueField.Pressure });
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(press, InputSource.ForTouch(TouchChannel.Contact))));
        rig.Player.FeedEvent(Touch(0, true, Vector2.Zero));
        rig.Player.FeedEvent(Drag(0, Vector2.One, Vector2.One, pressure: 0.3f));
        rig.Tick();
        rig.Player.WasTriggered(press).Should().BeFalse("a light touch");
        rig.Player.FeedEvent(Drag(0, Vector2.One * 2, Vector2.One, pressure: 0.8f));
        rig.Tick();
        rig.Player.WasTriggered(press).Should().BeTrue("pressed hard");
    }

    [Fact]
    public void PressedAndHold_FollowPresence_NotMagnitude()
    {
        var grab = EnhancedInputAction.Pose("grab");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(grab, InputSource.Pose(InputSource.ForVirtual("p")), new HoldTrigger { HoldSeconds = 0.05f })));
        rig.Player.Raw.MarkTracked(SourceKey.ForVirtual("p"));
        rig.Player.SetVirtualControl("p", Vector3.Zero);   // tracked at the origin: magnitude 0, but present
        rig.Tick();
        rig.Player.GetPhase(grab).Should().Be(TriggerPhase.Ongoing);
        rig.TickFor(0.1);
        rig.Player.IsTriggered(grab).Should().BeTrue();
    }

    // ------------------------------------------------------------------
    //  STV-10: enum options
    // ------------------------------------------------------------------

    private static (EnhancedInputAction Gear, EnhancedInputMappingContext Context) Gearbox(EnumSelection selection)
    {
        var gear = EnhancedInputAction.Enum("gear", "reverse", "neutral", "first", "second");
        gear.Selection = selection;
        gear.DefaultOptionId = "neutral";
        var context = Make.Context("C",
            Make.Bind(gear, Key.R).Selects("reverse"),
            Make.Bind(gear, Key.Key1).Selects("first"),
            Make.Bind(gear, Key.Key2).Selects("second"));
        return (gear, context);
    }

    [Fact]
    public void Enum_WhileHeld_FallsBackToItsDefault()
    {
        var (gear, context) = Gearbox(EnumSelection.WhileHeld);
        using var rig = new Rig().Add(context);
        rig.Tick();
        rig.Player.ReadOptionId(gear).Should().Be("neutral");
        rig.Press(Key.Key1).Tick();
        rig.Player.ReadOptionId(gear).Should().Be("first");
        rig.Player.IsTriggered(gear).Should().BeTrue();
        rig.Release(Key.Key1).Tick();
        rig.Player.ReadOptionId(gear).Should().Be("neutral");
        rig.Player.IsTriggered(gear).Should().BeFalse();
    }

    [Fact]
    public void Enum_Latch_KeepsTheOption_WhileIdle_AndOptionZeroIsReal()
    {
        var (gear, context) = Gearbox(EnumSelection.Latch);
        using var rig = new Rig().Add(context);
        rig.Press(Key.R).Tick().Release(Key.R).Tick();
        rig.Player.ReadOption(gear).Should().Be(0, "reverse is option 0, and it is selected");
        rig.Player.GetValue(gear).IsPresent.Should().BeTrue();
        rig.Player.GetValue(gear).Has(ActionValueFlags.Latched).Should().BeTrue();
        rig.Player.IsTriggered(gear).Should().BeFalse("kept, not held");
    }

    [Fact]
    public void Enum_SwitchingWhileHeld_ChangesTheValue_AndRaisesOnChange()
    {
        var (gear, context) = Gearbox(EnumSelection.WhileHeld);
        gear.Evaluation = ActionEvaluation.OnChange;
        using var rig = new Rig().Add(context);
        int triggered = 0;
        rig.Player.Bind(gear, ActionEvents.Triggered, _ => triggered++);
        rig.Press(Key.Key1).Tick().Tick();
        triggered.Should().Be(1, "held without change: once");
        rig.Press(Key.Key2).Tick();   // first still held
        rig.Player.ReadOptionId(gear).Should().Be("second", "the selector pressed last wins");
        triggered.Should().Be(2);
    }

    [Fact]
    public void Enum_OptionsAreFoundById_SoReorderingKeepsBindings()
    {
        var (gear, context) = Gearbox(EnumSelection.WhileHeld);
        gear.Options.Reverse();   // second, first, neutral, reverse
        using var rig = new Rig().Add(context);
        rig.Press(Key.Key1).Tick();
        rig.Player.ReadOptionId(gear).Should().Be("first");
        rig.Player.ReadOption(gear).Should().Be(1);
    }

    [Fact]
    public void Enum_Direct_ReadsTheIndex_AndInvalidIndicesFollowThePolicy()
    {
        var mode = EnhancedInputAction.Enum("mode", "a", "b", "c");
        mode.Selection = EnumSelection.Direct;
        mode.InvalidOption = InvalidOption.KeepCurrent;
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(mode, InputSource.ForVirtual("dial"))));
        rig.Player.SetVirtualControl("dial", new Vector3(2, 0, 0));
        rig.Tick();
        rig.Player.ReadOptionId(mode).Should().Be("c");
        rig.Player.SetVirtualControl("dial", new Vector3(7, 0, 0));
        rig.Tick();
        rig.Player.ReadOptionId(mode).Should().Be("c", "an index it does not have keeps the current option");
        mode.InvalidOption = InvalidOption.Clamp;
        rig.Player.SetVirtualControl("dial", new Vector3(-3, 0, 0));
        rig.Tick();
        rig.Player.ReadOptionId(mode).Should().Be("a");
    }

    // ------------------------------------------------------------------
    //  STV-11: integers
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(IntegerRounding.Round, 2.5f, 3)]
    [InlineData(IntegerRounding.Round, -2.5f, -3)]
    [InlineData(IntegerRounding.Floor, 2.7f, 2)]
    [InlineData(IntegerRounding.Floor, -2.3f, -3)]
    [InlineData(IntegerRounding.Ceiling, 2.3f, 3)]
    [InlineData(IntegerRounding.Truncate, -2.7f, -2)]
    public void Integer_RoundsTheWayItSays(IntegerRounding rounding, float input, int expected)
    {
        var gear = EnhancedInputAction.Integer("gear");
        gear.IntegerRounding = rounding;
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(gear, InputSource.ForVirtual("g"))));
        rig.Player.SetVirtualControl("g", new Vector3(input, 0, 0));
        rig.Tick();
        rig.Player.ReadInt(gear).Should().Be(expected);
    }

    [Fact]
    public void Integer_ClampsToItsRange_AndSaturatesAtItsLimit()
    {
        var gear = EnhancedInputAction.Integer("gear");
        gear.ClampInteger = true;
        gear.IntegerMinimum = -1;
        gear.IntegerMaximum = 6;
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(gear, InputSource.ForVirtual("g"))));
        rig.Player.SetVirtualControl("g", new Vector3(9, 0, 0));
        rig.Tick();
        rig.Player.ReadInt(gear).Should().Be(6);
        gear.ClampInteger = false;
        rig.Player.SetVirtualControl("g", new Vector3(1e9f, 0, 0));
        rig.Tick();
        rig.Player.ReadInt(gear).Should().Be(EnhancedInputAction.IntegerLimit);
    }

    // ------------------------------------------------------------------
    //  STV-12: injection, recording and replay
    // ------------------------------------------------------------------

    [Fact]
    public void InjectedPose_KeepsEveryLaneAndFlag_ThroughARecording()
    {
        var hand = EnhancedInputAction.Pose("hand");
        var context = Make.Context("C", Make.Bind(hand, InputSource.ForVirtual("unused")));
        var injected = ActionValue.FromPose(Tracked(new Vector3(1, 2, 3), Quaternion.FromEuler(new Vector3(0, 1, 0)), new Vector3(0, 0, -2)), new InputSampleInfo(0, 9, 1));
        using var rig = new Rig().Add(context);
        rig.Player.StartRecording();
        rig.Player.InjectInput(hand, injected);
        rig.Tick();
        rig.Player.GetValue(hand).ContentEquals(injected).Should().BeTrue();
        var json = rig.Player.StopRecording().ToJson();
        json.Should().Contain("\"format\":3");

        using var replay = new Rig().Add(context);
        replay.Player.StartReplay(InputRecording.FromJson(json));
        replay.Tick();
        replay.Player.GetValue(hand).ContentEquals(injected).Should().BeTrue();
        replay.Player.GetValue(hand).Sample.Sequence.Should().Be(9u);
    }

    [Fact]
    public void BackendPose_ReplaysAsOneCommittedSample()
    {
        var hand = EnhancedInputAction.Pose("hand");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new PoseRig();
        try
        {
            var player = system.GetPlayer(0);
            var context = Make.Context("C", Make.Bind(hand, InputSource.Pose("ctl", "aim")));
            player.AddContext(context);
            system.AddBackend(backend);
            player.StartRecording();
            backend.Pose(1, "aim", Tracked(new Vector3(4, 5, 6), Quaternion.FromEuler(new Vector3(0.2f, 0, 0)), Vector3.Up));
            system.Tick(Rig.Dt);
            var live = player.GetValue(hand);
            var recording = InputRecording.FromJson(player.StopRecording().ToJson());
            recording.Ticks.SelectMany(t => t.Inputs).Should().Contain(i => i.Kind == RecordedInputKind.Pose);

            using var replay = new Rig().Add(context);
            replay.Player.StartReplay(recording);
            replay.Tick();
            var replayed = replay.Player.GetValue(hand);
            replayed.ContentEquals(live).Should().BeTrue();
            replayed.Sample.Sequence.Should().Be(live.Sample.Sequence);
            replayed.Sample.SourceId.Should().Be(live.Sample.SourceId);
        }
        finally { system.Free(); }
    }

    [Fact]
    public void TouchAndPenSamples_ReplayIdentically_WithTheirTiming()
    {
        var finger = EnhancedInputAction.Contact("finger");
        var pen = EnhancedInputAction.Pen("pen");
        var context = Make.Context("C",
            Make.Bind(finger, InputSource.ForTouch(TouchChannel.Contact)),
            Make.Bind(pen, InputSource.ForPen(PenChannel.Sample)));
        using var rig = new Rig().Add(context);
        ulong now = 1_000_000;
        rig.Player.Clock = () => now;

        var feed = new List<Action<InputPlayer>>
        {
            p => p.FeedEvent(Touch(2, true, new Vector2(10, 10))),
            p => p.FeedEvent(Drag(2, new Vector2(14, 12), new Vector2(4, 2), 0.4f)),
            p => p.FeedEvent(new InputEventMouseMotion { Position = new Vector2(50, 60), Pressure = 0.7f, Tilt = new Vector2(0.3f, 0.1f) }),
            p => p.FeedEvent(Touch(2, false, new Vector2(14, 12))),
            _ => { },
        };
        var live = new List<(ActionValue Touch, ActionValue Pen)>();
        rig.Player.StartRecording();
        foreach (var step in feed)
        {
            step(rig.Player);
            rig.Player.Tick(Rig.Dt);
            now += (ulong)(Rig.Dt * 1_000_000);
            live.Add((rig.Player.GetValue(finger), rig.Player.GetValue(pen)));
        }
        var recording = InputRecording.FromJson(rig.Player.StopRecording().ToJson());

        using var replay = new Rig().Add(context);
        replay.Player.StartReplay(recording);
        var replayed = new List<(ActionValue Touch, ActionValue Pen)>();
        while (replay.Player.IsReplaying)
        {
            replay.Player.Tick(Rig.Dt);
            replayed.Add((replay.Player.GetValue(finger), replay.Player.GetValue(pen)));
        }

        replayed.Should().HaveCount(live.Count);
        for (int i = 0; i < live.Count; i++)
        {
            replayed[i].Touch.ContentEquals(live[i].Touch).Should().BeTrue($"touch sample {i}: {replayed[i].Touch} vs {live[i].Touch}");
            replayed[i].Touch.Sample.SourceId.Should().Be(live[i].Touch.Sample.SourceId);
            replayed[i].Pen.ContentEquals(live[i].Pen).Should().BeTrue($"pen sample {i}");
        }
        // Sample times keep their spacing (replays stamp each input with its recorded moment).
        long LiveGap(int i) => (long)live[i].Touch.Sample.TimestampUsec - (long)live[0].Touch.Sample.TimestampUsec;
        long ReplayGap(int i) => (long)replayed[i].Touch.Sample.TimestampUsec - (long)replayed[0].Touch.Sample.TimestampUsec;
        ReplayGap(1).Should().BeCloseTo(LiveGap(1), 2);
    }

    [Fact]
    public void EnumLatch_StartsTheReplayFromTheRecordedSelection()
    {
        var (gear, context) = Gearbox(EnumSelection.Latch);
        using var rig = new Rig().Add(context);
        rig.Press(Key.Key2).Tick().Release(Key.Key2).Tick();
        rig.Player.StartRecording();
        rig.Tick(2);
        rig.Press(Key.R).Tick();
        var recording = InputRecording.FromJson(rig.Player.StopRecording().ToJson());

        using var replay = new Rig().Add(context);
        replay.Player.StartReplay(recording);
        replay.Tick();
        replay.Player.ReadOptionId(gear).Should().Be("second", "the replay begins where the recording began");
        replay.Tick(2);
        replay.Player.ReadOptionId(gear).Should().Be("reverse");
    }

    [Fact]
    public void RecordingsOfAnotherFormat_AreRefused()
    {
        string Json(string format) => "{" + format + "\"notes\":\"old\",\"ticks\":[{\"dt\":0.016,\"in\":[{\"t\":\"inject\",\"name\":\"jump\",\"v\":[1,0,0]}]}]}";
        var recording = InputRecording.FromJson(Json($"\"format\":{InputRecording.FormatVersion},"));
        recording.Should().NotBeNull();
        recording.Ticks[0].Inputs[0].Kind.Should().Be(RecordedInputKind.Inject);
        InputRecording.FromJson(Json("\"format\":1,")).Should().BeNull("an older format is refused");
        InputRecording.FromJson(Json("\"format\":2,")).Should().BeNull("an older format is refused");
        InputRecording.FromJson(Json(string.Empty)).Should().BeNull("no format number is taken as the first format");
        InputRecording.FromJson("{\"format\":99,\"ticks\":[]}").Should().BeNull("a newer format is refused");
    }

    // ------------------------------------------------------------------
    //  STV-13: validation
    // ------------------------------------------------------------------

    [Fact]
    public void Validator_ReportsStructuredMistakes()
    {
        var hand = EnhancedInputAction.Pose("hand");
        var gear = EnhancedInputAction.Enum("gear", "a", "b");
        var empty = EnhancedInputAction.Enum("empty");
        var context = Make.Context("C",
            Make.Bind(hand, Key.Space),                                                                         // a key cannot be a pose
            Make.Bind(hand, InputSourcePath.Parse("pose(@ctl0:aim/position, @ctl1:aim/orientation)")),          // two devices
            Make.Bind(gear, Key.A),                                                                             // selects nothing
            Make.Bind(gear, Key.B).Selects("zzz"),                                                              // unknown option
            Make.Bind(empty, Key.C).Selects("x"));
        var issues = BindingValidator.Validate(new[] { context });
        issues.Should().Contain(i => i.Severity == IssueSeverity.Error && i.Message.Contains("cannot give a Pose3D"));
        issues.Should().Contain(i => i.Severity == IssueSeverity.Error && i.Message.Contains("different devices"));
        issues.Should().Contain(i => i.Severity == IssueSeverity.Error && i.Message.Contains("selects no option"));
        issues.Should().Contain(i => i.Severity == IssueSeverity.Error && i.Message.Contains("\"zzz\""));
        issues.Should().Contain(i => i.Severity == IssueSeverity.Error && i.Message.Contains("no options"));
    }

    // ------------------------------------------------------------------
    //  STV-14: readers and GDScript
    // ------------------------------------------------------------------

    [Fact]
    public void GDScript_ReadsStructuredValues()
    {
        var hand = EnhancedInputAction.Pose("hand");
        var gear = EnhancedInputAction.Enum("gear", "low", "high");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var player = system.GetPlayer(0);
            player.AddContext(Make.Context("C", Make.Bind(gear, Key.H).Selects("high")));
            player.InjectInput(hand, ActionValue.FromPose(Tracked(new Vector3(1, 2, 3), Quaternion.Identity)));
            system.FeedEvent(Rig.KeyEvent(Key.H, true));
            system.Tick(Rig.Dt);
            system.get_pose(hand).Origin.Should().Be(new Vector3(1, 2, 3));
            var data = system.get_pose_data(hand);
            data["present"].AsBool().Should().BeTrue();
            data["state"].AsString().Should().Be("Tracked");
            system.get_option(gear).Should().Be(1);
            system.get_option_id(gear).Should().Be("high");
            system.is_present(hand).Should().BeTrue();
            system.get_pose2d_data(hand)["position"].AsVector2().Should().Be(new Vector2(1, 2));
        }
        finally { system.Free(); }
    }

    // ------------------------------------------------------------------
    //  STV-15: text paths
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("touch:contact")]
    [InlineData("touch2:contact")]
    [InlineData("touch:count")]
    [InlineData("pen:sample")]
    [InlineData("ray(mouse:position)")]
    [InlineData("pose2d(virtual:p, virtual:h)")]
    public void Paths_RoundTrip(string path)
        => InputSourcePath.Format(InputSourcePath.Parse(path)).Should().Be(path);

    [Fact]
    public void PoseShorthand_ExpandsToTheParts()
    {
        var pose = InputSourcePath.Parse("pose(@xr:aim)");
        pose.CompositeMode.Should().Be(CompositeMode.Pose);
        InputSourcePath.Format(pose).Should().Be("pose(@xr:aim/position, @xr:aim/orientation, @xr:aim/linear_velocity, @xr:aim/angular_velocity)");
        InputSourcePath.Format(InputSourcePath.Parse("ray(@xr:aim)")).Should().Be("ray(@xr:aim/position, @xr:aim/orientation)");
    }

    // ------------------------------------------------------------------
    //  STV-16: allocation-free
    // ------------------------------------------------------------------

    [Fact]
    public void StructuredTicks_AllocateNothing()
    {
        var hand = EnhancedInputAction.Pose("hand");
        var finger = EnhancedInputAction.Contact("finger");
        var gear = EnhancedInputAction.Enum("gear", "a", "b");
        hand.Triggers.Add(new ChangedTrigger());
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(hand, InputSource.Pose(InputSource.ForVirtual("p"), InputSource.ForVirtual("q")), new ScaleModifier()),
            Make.Bind(finger, InputSource.ForTouch(TouchChannel.Contact)),
            Make.Bind(gear, Key.B).Selects("b")));
        rig.Player.SetVirtualControl("p", Vector3.One);
        rig.Player.SetVirtualControl("q", ActionValue.FromQuaternion(Quaternion.Identity));
        rig.Player.FeedEvent(Touch(0, true, Vector2.One));
        rig.Press(Key.B).Tick(30);

        long before = GC.GetAllocatedBytesForCurrentThread();
        rig.Tick(200);
        long perTick = (GC.GetAllocatedBytesForCurrentThread() - before) / 200;
        perTick.Should().BeLessThan(64, "steady-state structured ticks do not allocate");
        rig.Player.IsTriggered(finger).Should().BeTrue();
    }
}
