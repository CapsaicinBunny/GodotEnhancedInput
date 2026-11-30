using System.Text.Json.Nodes;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// STV-17 … STV-22: skeletons (tracked hands and bodies, one immutable snapshot per committed sample) and custom
/// values (a third-party device's record with numeric lanes and its own flags).
/// </summary>
[Collection("Godot")]
public class SkeletonAndCustomTests
{
    // ------------------------------------------------------------------
    //  Helpers
    // ------------------------------------------------------------------

    /// <summary>Two gloves that commit hands and custom readings.</summary>
    private sealed class GloveRig : InputBackend
    {
        public override string Name => "gloves";
        public override void Attached()
        {
            AddDevice("glove", 0, "Left glove", "glove-left");
            AddDevice("glove", 1, "Right glove", "glove-right");
        }
        public void Hand(int device, InputSkeleton hand) => SetSkeleton("glove", device, "hand", hand);
        public void Lose(int device) => ClearSkeleton("glove", device, "hand");
        public void Reading(int device, in ActionValue value) => SetCustom("glove", device, "bends", value);
        public void LoseReading(int device) => ClearCustom("glove", device, "bends");
    }

    /// <summary>A glove's finger bends, as a custom record.</summary>
    private sealed class Bends : ICustomInputPayload
    {
        public const string Type = "test.glove/v1";
        public Bends(params float[] values) => Values = values;
        public float[] Values { get; }
        public string TypeId => Type;
        public JsonNode ToJson() { var a = new JsonArray(); foreach (var v in Values) a.Add(v); return a; }
        public Variant ToVariant() => new Godot.Collections.Array { Values.Length > 0 ? Values[0] : 0f };
        public static Bends Read(JsonNode node)
        {
            var list = new List<float>();
            if (node is JsonArray a) foreach (var v in a) list.Add((float)v);
            return new Bends(list.ToArray());
        }
    }

    private const TrackingFlags All = TrackingFlags.Position | TrackingFlags.Rotation | TrackingFlags.LinearVelocity | TrackingFlags.AngularVelocity;

    private static InputSkeleton Hand(Vector3 wrist, float spread = 0.05f)
    {
        var builder = new InputSkeleton.Builder(SkeletonLayout.XRHand);
        builder.SetJoint("wrist", wrist, Quaternion.Identity, All, 0.02f, new Vector3(0.1f, 0, 0), Vector3.Zero);
        builder.SetJoint("palm", wrist + new Vector3(0, 0.05f, 0), Quaternion.Identity, All, 0.03f);
        builder.SetJoint("thumb_tip", wrist + new Vector3(-spread, 0.1f, 0), Quaternion.Identity, All, 0.008f);
        builder.SetJoint("index_finger_tip", wrist + new Vector3(spread, 0.15f, 0), Quaternion.Identity, All, 0.007f);
        return builder.Build();
    }

    private static ActionValue Reading(float bend, bool actuated = true, Bends record = null)
        => ActionValue.FromCustom(record ?? new Bends(bend, bend * 0.5f),
            ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Coherent | (actuated ? ActionValueFlags.Actuated : ActionValueFlags.None),
            new Vector4(bend, 0, 0, 0), new Vector4(bend * 0.5f, 0, 0, 0));

    // ------------------------------------------------------------------
    //  STV-17: skeletons
    // ------------------------------------------------------------------

    [Fact]
    public void Skeleton_IsOneSnapshot_ReadWhole_AndNeverCopied()
    {
        var hand = EnhancedInputAction.Skeleton("hand");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new GloveRig();
        try
        {
            var player = system.GetPlayer(0);
            player.AddContext(Make.Context("C", Make.Bind(hand, InputSourcePath.Parse("@glove:hand"))));
            InputSkeleton fromEvent = null;
            player.Bind(hand, ActionEvents.Triggered, e => fromEvent = e.Value.AsSkeleton());
            system.AddBackend(backend);

            var committed = Hand(new Vector3(0, 1, 0));
            backend.Hand(1, committed);
            system.Tick(Rig.Dt);

            var skeleton = player.ReadSkeleton(hand);
            skeleton.Should().BeSameAs(committed, "a value refers to the committed snapshot");
            fromEvent.Should().BeSameAs(committed, "events carry the same snapshot");
            skeleton.Layout.Should().BeSameAs(SkeletonLayout.XRHand);
            skeleton.JointCount.Should().Be(26);
            skeleton.TrackedJointCount.Should().Be(4);
            skeleton.TryGetJoint("index_finger_tip", out var tip).Should().BeTrue();
            tip.Radius.Should().BeApproximately(0.007f, 1e-6f);
            skeleton.Root.Name.Should().Be("wrist");
            skeleton.Root.LinearVelocity.Should().Be(new Vector3(0.1f, 0, 0));
            skeleton.Distance("thumb_tip", "index_finger_tip").Should().BeApproximately(new Vector3(0.1f, 0.05f, 0).Length(), 1e-5f);
            skeleton.TryGetJoint("ring_finger_tip", out var ring).Should().BeTrue();
            ring.IsTracked.Should().BeFalse();
            skeleton.Distance("ring_finger_tip", "wrist").Should().Be(-1f, "an untracked joint has no distance");

            var value = player.GetValue(hand);
            value.AsVector3().Should().Be(new Vector3(0, 1, 0), "the root's position is the value's position field");
            value.Invoking(v => v.AsPose()).Should().Throw<System.InvalidOperationException>("a skeleton's pose is one of its joints, picked explicitly");
            value.Sample.SourceId.Should().Be(1);
            value.Sample.Sequence.Should().NotBe(0u);
            player.IsTriggered(hand).Should().BeTrue();
        }
        finally { system.Free(); }
    }

    [Fact]
    public void Skeleton_LosingTracking_Cancels()
    {
        var hand = EnhancedInputAction.Skeleton("hand");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new GloveRig();
        try
        {
            var player = system.GetPlayer(0);
            player.AddContext(Make.Context("C", Make.Bind(hand, InputSource.ForDeviceControl("glove", "hand"))));
            system.AddBackend(backend);
            backend.Hand(0, Hand(Vector3.Zero));
            system.Tick(Rig.Dt);
            player.IsTriggered(hand).Should().BeTrue("a hand at the origin is tracked input");

            backend.Lose(0);
            system.Tick(Rig.Dt);
            player.WasCanceled(hand).Should().BeTrue();
            player.GetState(hand).EndReason.Should().Be(InputEndReason.TrackingLost);
            player.ReadSkeleton(hand).Should().BeNull();
        }
        finally { system.Free(); }
    }

    [Fact]
    public void TwoHands_AreNeverMixed_AndEachCanBeBoundByDevice()
    {
        var any = EnhancedInputAction.Skeleton("any");
        var right = EnhancedInputAction.Skeleton("right");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new GloveRig();
        try
        {
            var player = system.GetPlayer(0);
            player.AddContext(Make.Context("C",
                Make.Bind(any, InputSourcePath.Parse("skeleton(@glove:hand)")),
                Make.Bind(right, InputSourcePath.Parse("@glove1:hand"))));
            system.AddBackend(backend);
            var left = Hand(new Vector3(-0.3f, 1, 0));
            var rightHand = Hand(new Vector3(0.3f, 1, 0));
            backend.Hand(0, left);
            backend.Hand(1, rightHand);
            system.Tick(Rig.Dt);
            player.ReadSkeleton(any).Should().BeSameAs(left, "any device: the lowest-numbered hand, whole");
            player.ReadSkeleton(right).Should().BeSameAs(rightHand);

            // The followed hand stays followed while it is there, even when the other updates.
            var rightMoved = Hand(new Vector3(0.4f, 1, 0));
            backend.Hand(1, rightMoved);
            system.Tick(Rig.Dt);
            player.ReadSkeleton(any).Should().BeSameAs(left);
            player.ReadSkeleton(right).Should().BeSameAs(rightMoved);
        }
        finally { system.Free(); }
    }

    [Fact]
    public void Skeleton_ScaleChangesOnlyTheRoot_AndOtherModifiersAreSkipped()
    {
        var hand = EnhancedInputAction.Skeleton("hand");
        var binding = Make.Bind(hand, InputSource.ForDeviceControl("glove", "hand"), new ScaleModifier { Scale = new Vector3(2, 2, 2) }, new DeadzoneModifier());
        var issues = BindingValidator.Validate(new[] { Make.Context("V", binding) });
        issues.Should().Contain(i => i.Severity == IssueSeverity.Error && i.Message.Contains("DeadzoneModifier"));
        issues.Should().NotContain(i => i.Message.Contains("ScaleModifier"));
        new ScaleModifier().Supports(ActionValueKind.Skeleton, ValueField.Position).Should().BeTrue();
        new ScaleModifier().Supports(ActionValueKind.Skeleton, ValueField.Rotation).Should().BeFalse();
    }

    // ------------------------------------------------------------------
    //  STV-18: XR hands and bodies
    // ------------------------------------------------------------------

    [Fact]
    public void XRHandAndBody_BecomeSkeletons_CommittedOnlyWhenTheyChange()
    {
        var hand = EnhancedInputAction.Skeleton("hand");
        var body = EnhancedInputAction.Skeleton("body");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var handTracker = new XRHandTracker { Name = "/user/hand_tracker/gei_skeleton", Type = XRServer.TrackerType.Hand, HasTrackingData = true };
        var bodyTracker = new XRBodyTracker { Name = "/user/body_tracker/gei", Type = XRServer.TrackerType.Body, HasTrackingData = true };
        // Whole skeletons are opt-in (Skeletons), and bodies are not among the default tracker types.
        var backend = new XRInputBackend { Skeletons = true, TrackerTypes = XRServer.TrackerType.Hand | XRServer.TrackerType.Body };
        try
        {
            var player = system.GetPlayer(0);
            player.AddContext(Make.Context("C",
                Make.Bind(hand, InputSourcePath.Parse("@xr:hand")),
                Make.Bind(body, InputSourcePath.Parse("@xr:body"))));
            system.AddBackend(backend);
            for (int j = 0; j < SkeletonLayout.XRHand.JointCount; j++)
            {
                var joint = (XRHandTracker.HandJoint)j;
                handTracker.SetHandJointTransform(joint, new Transform3D(Basis.Identity, new Vector3(0, 1, -0.01f * j)));
                handTracker.SetHandJointFlags(joint, XRHandTracker.HandJointFlags.PositionValid | XRHandTracker.HandJointFlags.OrientationValid);
                handTracker.SetHandJointRadius(joint, 0.01f);
            }
            bodyTracker.SetJointTransform(XRBodyTracker.Joint.Hips, new Transform3D(Basis.Identity, new Vector3(0, 0.9f, 0)));
            bodyTracker.SetJointFlags(XRBodyTracker.Joint.Hips, XRBodyTracker.JointFlags.PositionValid | XRBodyTracker.JointFlags.OrientationValid);
            bodyTracker.SetJointTransform(XRBodyTracker.Joint.Head, new Transform3D(Basis.Identity, new Vector3(0, 1.7f, 0)));
            bodyTracker.SetJointFlags(XRBodyTracker.Joint.Head, XRBodyTracker.JointFlags.PositionValid | XRBodyTracker.JointFlags.OrientationValid);
            XRServer.AddTracker(handTracker);
            XRServer.AddTracker(bodyTracker);
            system.Tick(Rig.Dt);

            var skeleton = player.ReadSkeleton(hand);
            skeleton.Should().NotBeNull();
            skeleton.TrackedJointCount.Should().Be(26, "every joint of the hand, not only the seven per-joint channels");
            skeleton.GetJoint((int)XRHandTracker.HandJoint.PinkyFingerTip).Radius.Should().BeApproximately(0.01f, 1e-6f);
            skeleton.Root.Name.Should().Be("wrist");

            var bodySkeleton = player.ReadSkeleton(body);
            bodySkeleton.Should().NotBeNull();
            bodySkeleton.Layout.Should().BeSameAs(SkeletonLayout.XRBody);
            bodySkeleton.Root.Name.Should().Be("hips");
            bodySkeleton.Root.Position.Should().Be(new Vector3(0, 0.9f, 0));
            bodySkeleton.Distance("hips", "head").Should().BeApproximately(0.8f, 1e-5f);

            uint sequence = player.GetValue(hand).Sample.Sequence;
            system.Tick(Rig.Dt);
            player.ReadSkeleton(hand).Should().BeSameAs(skeleton, "nothing changed: no new snapshot");
            player.GetValue(hand).Sample.Sequence.Should().Be(sequence);
        }
        finally
        {
            XRServer.RemoveTracker(handTracker);
            XRServer.RemoveTracker(bodyTracker);
            system.Free();
        }
    }

    // ------------------------------------------------------------------
    //  STV-19: custom values
    // ------------------------------------------------------------------

    [Fact]
    public void Custom_LanesAndFlagsDriveTriggers_ModifiersChangeChosenLanes_AndTheRecordIsKept()
    {
        var grip = EnhancedInputAction.Custom("grip");
        grip.Triggers.Add(new ThresholdTrigger { Threshold = 0.6f, Band = 0f, Direction = CrossingDirection.Rising, Field = ValueField.Lane1 });
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new GloveRig();
        try
        {
            var player = system.GetPlayer(0);
            player.AddContext(Make.Context("C", Make.Bind(grip, InputSourcePath.Parse("@glove:bends"),
                new ScaleModifier { Scale = new Vector3(2, 2, 2), Field = ValueField.Lane1 })));
            system.AddBackend(backend);

            var record = new Bends(0.2f, 0.1f);
            backend.Reading(0, Reading(0.2f, record: record));
            system.Tick(Rig.Dt);
            var value = player.GetValue(grip);
            player.ReadCustom<Bends>(grip).Should().BeSameAs(record);
            value.GetField(ValueField.Primary).X.Should().BeApproximately(0.2f, 1e-6f, "lane 0 untouched");
            value.GetField(ValueField.Lane1).X.Should().BeApproximately(0.2f, 1e-6f, "lane 1 doubled by the scale");
            player.WasTriggered(grip).Should().BeFalse();

            backend.Reading(0, Reading(0.8f));   // lane 1: 0.4 → 0.8 after the scale
            system.Tick(Rig.Dt);
            player.WasTriggered(grip).Should().BeTrue("the threshold watches lane 1");
        }
        finally { system.Free(); }
    }

    [Fact]
    public void Custom_ActuationIsTheDevicesOwnFlag()
    {
        var touchy = EnhancedInputAction.Custom("touchy");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new GloveRig();
        try
        {
            var player = system.GetPlayer(0);
            player.AddContext(Make.Context("C", Make.Bind(touchy, InputSource.ForDeviceControl("glove", "bends"))));
            system.AddBackend(backend);
            backend.Reading(0, Reading(0.9f, actuated: false));
            system.Tick(Rig.Dt);
            player.GetValue(touchy).IsPresent.Should().BeTrue();
            player.IsTriggered(touchy).Should().BeFalse("large numbers, but the device does not say actuated");
            backend.Reading(0, Reading(0.1f, actuated: true));
            system.Tick(Rig.Dt);
            player.IsTriggered(touchy).Should().BeTrue();
            backend.LoseReading(0);
            system.Tick(Rig.Dt);
            player.WasCanceled(touchy).Should().BeTrue();
            player.GetValue(touchy).IsPresent.Should().BeFalse();
        }
        finally { system.Free(); }
    }

    // ------------------------------------------------------------------
    //  STV-20: recording and replay
    // ------------------------------------------------------------------

    [Fact]
    public void SkeletonsAndCustomValues_ReplayIdentically()
    {
        CustomPayloads.Register(Bends.Type, Bends.Read);
        var hand = EnhancedInputAction.Skeleton("hand");
        var grip = EnhancedInputAction.Custom("grip");
        var context = Make.Context("C",
            Make.Bind(hand, InputSource.ForDeviceControl("glove", "hand")),
            Make.Bind(grip, InputSource.ForDeviceControl("glove", "bends")));
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new GloveRig();
        try
        {
            var player = system.GetPlayer(0);
            player.AddContext(context);
            system.AddBackend(backend);
            player.StartRecording();
            backend.Hand(0, Hand(new Vector3(0, 1.2f, -0.3f)));
            backend.Reading(0, Reading(0.7f));
            system.Tick(Rig.Dt);
            var liveHand = player.GetValue(hand);
            var liveGrip = player.GetValue(grip);
            backend.Lose(0);
            system.Tick(Rig.Dt);
            var json = player.StopRecording().ToJson();
            json.Should().Contain("\"format\":3");

            using var replay = new Rig().Add(context);
            replay.Player.StartReplay(InputRecording.FromJson(json));
            replay.Tick();
            var replayedHand = replay.Player.GetValue(hand);
            replayedHand.AsSkeleton().SameAs(liveHand.AsSkeleton()).Should().BeTrue("every joint comes back");
            replayedHand.Sample.Sequence.Should().Be(liveHand.Sample.Sequence);
            replay.Player.ReadCustom<Bends>(grip).Values.Should().Equal(liveGrip.AsCustom<Bends>().Values);
            replay.Player.GetValue(grip).GetField(ValueField.Lane1).Should().Be(liveGrip.GetField(ValueField.Lane1));
            replay.Tick();
            replay.Player.WasCanceled(hand).Should().BeTrue("the lost hand is replayed too");
        }
        finally { system.Free(); }
    }

    [Fact]
    public void UnknownPayloadTypes_AreSkipped_AndOlderFormatsStillLoad()
    {
        var json = "{\"format\":3,\"ticks\":[{\"dt\":0.016,\"in\":[{\"t\":\"custom\",\"name\":\"glove/bends\",\"dev\":0,\"v\":[1,0,0],\"flags\":15,\"seq\":4,"
                   + "\"payload\":{\"type\":\"nobody.knows/v9\",\"data\":[1]}},{\"t\":\"virtual\",\"name\":\"x\",\"v\":[1,0,0]}]}]}";
        var recording = InputRecording.FromJson(json);
        recording.Should().NotBeNull("an unknown payload type does not break the recording");
        recording.Ticks[0].Inputs.Should().ContainSingle(i => i.Kind == RecordedInputKind.Virtual, "only the unreadable entry is skipped");
        InputRecording.FromJson("{\"format\":2,\"ticks\":[{\"dt\":0.016}]}").Should().NotBeNull();
        InputRecording.FromJson("{\"format\":4,\"ticks\":[]}").Should().BeNull();
    }

    [Fact]
    public void InjectedSkeleton_KeepsItsJoints_ThroughARecording()
    {
        var hand = EnhancedInputAction.Skeleton("hand");
        var context = Make.Context("C", Make.Bind(hand, InputSource.ForDeviceControl("glove", "hand")));
        var skeleton = Hand(new Vector3(1, 2, 3));
        using var rig = new Rig().Add(context);
        rig.Player.StartRecording();
        rig.Player.InjectInput(hand, ActionValue.FromSkeleton(skeleton));
        rig.Tick();
        rig.Player.ReadSkeleton(hand).Should().BeSameAs(skeleton);
        var recording = InputRecording.FromJson(rig.Player.StopRecording().ToJson());

        using var replay = new Rig().Add(context);
        replay.Player.StartReplay(recording);
        replay.Tick();
        replay.Player.ReadSkeleton(hand).SameAs(skeleton).Should().BeTrue();
    }

    // ------------------------------------------------------------------
    //  STV-21: GDScript, validation, paths
    // ------------------------------------------------------------------

    [Fact]
    public void GDScript_ReadsSkeletonsAndCustomValues()
    {
        var hand = EnhancedInputAction.Skeleton("hand");
        var grip = EnhancedInputAction.Custom("grip");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var player = system.GetPlayer(0);
            player.InjectInput(hand, ActionValue.FromSkeleton(Hand(new Vector3(0, 1, 0))));
            player.InjectInput(grip, Reading(0.5f));
            system.Tick(Rig.Dt);
            var data = system.get_skeleton(hand);
            data["layout"].AsString().Should().Be("xr_hand");
            data["joints"].AsGodotArray().Count.Should().Be(26);
            data["present"].AsBool().Should().BeTrue();
            system.get_joint(hand, "index_finger_tip").Origin.Should().Be(new Vector3(0.05f, 1.15f, 0));
            var custom = system.get_custom(grip);
            custom["type"].AsString().Should().Be(Bends.Type);
            custom["lanes"].AsGodotArray()[1].AsVector4().X.Should().BeApproximately(0.25f, 1e-6f);
            custom["payload"].AsGodotArray()[0].AsSingle().Should().BeApproximately(0.5f, 1e-6f);
        }
        finally { system.Free(); }
    }

    [Fact]
    public void Validator_ReportsSkeletonAndCustomMistakes()
    {
        var hand = EnhancedInputAction.Skeleton("hand");
        var grip = EnhancedInputAction.Custom("grip");
        var issues = BindingValidator.Validate(new[]
        {
            Make.Context("C",
                Make.Bind(hand, Key.H),
                Make.Bind(hand, InputSource.ForVirtual("v")),
                Make.Bind(grip, InputSource.ForMouseMotion())),
        });
        issues.Should().Contain(i => i.Severity == IssueSeverity.Error && i.Message.Contains("cannot give a skeleton"));
        issues.Should().Contain(i => i.Severity == IssueSeverity.Warning && i.Message.Contains("carries no record") && i.Message.Contains("Skeleton"));
        issues.Should().Contain(i => i.Severity == IssueSeverity.Warning && i.Message.Contains("carries no record") && i.Message.Contains("Custom"));
    }

    [Fact]
    public void SkeletonPath_IsTheBackendControl()
    {
        var source = InputSourcePath.Parse("skeleton(@xr1:hand)");
        source.Kind.Should().Be(SourceKind.DeviceControl);
        source.DeviceType.Should().Be("xr");
        source.ControlName.Should().Be("hand");
        source.Device.Should().Be(1);
        FluentActions.Invoking(() => InputSourcePath.Parse("skeleton(key:a)")).Should().Throw<FormatException>();
    }

    // ------------------------------------------------------------------
    //  STV-22: allocation-free while held
    // ------------------------------------------------------------------

    [Fact]
    public void HeldSkeletonsAndCustomValues_AllocateNothingPerTick()
    {
        var hand = EnhancedInputAction.Skeleton("hand");
        var grip = EnhancedInputAction.Custom("grip");
        grip.Triggers.Add(new ChangedTrigger());
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new GloveRig();
        try
        {
            var player = system.GetPlayer(0);
            player.AddContext(Make.Context("C",
                Make.Bind(hand, InputSource.ForDeviceControl("glove", "hand"), new ScaleModifier()),
                Make.Bind(grip, InputSource.ForDeviceControl("glove", "bends"))));
            system.AddBackend(backend);
            backend.Hand(0, Hand(Vector3.One));
            backend.Reading(0, Reading(0.5f));
            for (int i = 0; i < 30; i++) system.Tick(Rig.Dt);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 200; i++) player.Tick(Rig.Dt);
            long perTick = (GC.GetAllocatedBytesForCurrentThread() - before) / 200;
            perTick.Should().BeLessThan(64, "a held skeleton or custom value is read by reference, never copied");
            player.IsTriggered(hand).Should().BeTrue();
        }
        finally { system.Free(); }
    }
}
