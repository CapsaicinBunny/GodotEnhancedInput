using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// STV-23 … STV-28 (review fixes): mixed-device rigs, enum injection and trigger-gated selection, replays from the
/// recorded enum state, the Latest contact hand-over, recordings that skip what they cannot read, the profiler's
/// skipped stages and coherence notes, and the small edges (XR skeletons opt-in, AsInt, joint names, ray parts).
/// </summary>
[Collection("Godot")]
public class StructuredReviewTests
{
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

    private static InputPose Tracked(Vector3 position, Quaternion rotation) => new()
    {
        Position = position, Rotation = rotation,
        Tracking = TrackingFlags.Position | TrackingFlags.Rotation,
    };

    private static InputEventScreenTouch Touch(int finger, bool down, Vector2 at) => new() { Index = finger, Pressed = down, Position = at };

    private static (EnhancedInputAction Gear, EnhancedInputMappingContext Context, ActionBinding First) Gearbox(EnumSelection selection)
    {
        var gear = EnhancedInputAction.Enum("gear", "reverse", "neutral", "first", "second");
        gear.Selection = selection;
        gear.DefaultOptionId = "neutral";
        var first = Make.Bind(gear, Key.Key1).Selects("first");
        var context = Make.Context("C", Make.Bind(gear, Key.R).Selects("reverse"), first, Make.Bind(gear, Key.Key2).Selects("second"));
        return (gear, context, first);
    }

    [Fact]
    public void MixedDevices_AreRefusedWithAReason_UnlessAllowed_ThenEachPartIsReadFromItsOwnDevice()
    {
        var hand = EnhancedInputAction.Pose("hand");
        var source = InputSourcePath.Parse("pose(@ctl[0]:aim/position, @ctl[1]:aim/orientation)");
        var system = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new PoseRig();
        try
        {
            var player = Hosted.Backends(system);
            player.AddContext(Make.Context("C", Make.Bind(hand, source)));
            system.AddBackend(backend);
            var profiler = player.StartProfiling();
            var leftRotation = Quaternion.FromEuler(new Vector3(0, 1.2f, 0));
            var rightRotation = Quaternion.FromEuler(new Vector3(0.3f, 0, 0));

            backend.Pose(0, "aim", Tracked(new Vector3(1, 0, 0), leftRotation));
            backend.Pose(1, "aim", Tracked(new Vector3(2, 0, 0), rightRotation));
            system.Tick(Rig.Dt);
            player.GetValue(hand).Has(ActionValueFlags.Valid).Should().BeFalse("parts on two devices are refused");
            player.GetValue(hand).Has(ActionValueFlags.Coherent).Should().BeFalse();
            var binding = profiler.Frames.SelectMany(f => f.Actions).Where(a => a.Action == "hand").SelectMany(a => a.Bindings).Last();
            binding.Note.Should().Contain("different devices");
            InputProfiler.Describe(profiler.Frames.SelectMany(f => f.Actions).Last(a => a.Action == "hand")).Should().Contain("not coherent");

            source.AllowMixedDevices = true;
            player.RefreshBindings();
            backend.Pose(0, "aim", Tracked(new Vector3(1, 0, 0), leftRotation));
            backend.Pose(1, "aim", Tracked(new Vector3(2, 0, 0), rightRotation));
            system.Tick(Rig.Dt);
            var pose = player.ReadPose(hand);
            pose.Position.Should().Be(new Vector3(1, 0, 0), "the position part names the left device");
            pose.Rotation.IsEqualApprox(rightRotation).Should().BeTrue("the orientation part names the right device");
            player.GetValue(hand).Has(ActionValueFlags.Valid).Should().BeTrue("an allowed rig is a valid reading");
        }
        finally { system.Free(); }
    }

    [Fact]
    public void EnumOptions_CanBeInjected_AsAValueOrAsAnIndex()
    {
        var (gear, context, _) = Gearbox(EnumSelection.Latch);
        using var rig = new Rig().Add(context);
        rig.Player.InjectInput(gear, ActionValue.FromOption(3, actuated: true));
        rig.Tick();
        rig.Player.ReadOptionId(gear).Should().Be("second", "an injected option is selected");
        rig.Player.InjectInput(gear, 2f);
        rig.Tick();
        rig.Player.ReadOptionId(gear).Should().Be("first", "plain numbers are the option index");

        // A structured kind that numbers cannot make: ignored (with a warning), never a "not present" value that does nothing.
        var hand = EnhancedInputAction.Pose("hand");
        using var poseRig = new Rig().Add(Make.Context("P", Make.Bind(hand, InputSource.ForVirtual("p"))));
        poseRig.Invoking(r => { r.Player.InjectInput(hand, 1f); r.Tick(); }).Should().NotThrow();
        poseRig.Player.GetValue(hand).IsPresent.Should().BeFalse();
    }

    [Fact]
    public void EnumSelection_WaitsForTheBindingsTriggers()
    {
        var (gear, context, first) = Gearbox(EnumSelection.Latch);
        first.Triggers.Add(new HoldTrigger { HoldSeconds = 0.5f });
        using var rig = new Rig().Add(context);
        rig.Press(Key.Key1).Tick();
        rig.Player.ReadOptionId(gear).Should().Be("neutral", "a hold-to-switch binding has not switched on the press");
        rig.TickFor(0.6);
        rig.Player.ReadOptionId(gear).Should().Be("first", "it switches once the hold completes");
        rig.Release(Key.Key1).Tick();
        rig.Player.ReadOptionId(gear).Should().Be("first", "latched");

        rig.Press(Key.Key1).Tick().Release(Key.Key1).Tick();
        rig.Press(Key.Key2).Tick().Release(Key.Key2).Tick();
        rig.Player.ReadOptionId(gear).Should().Be("second");
        rig.Press(Key.Key1).TickFor(0.2).Release(Key.Key1).Tick();
        rig.Player.ReadOptionId(gear).Should().Be("second", "a hold given up early never switches");
    }

    [Fact]
    public void Replay_StartsFromTheRecordedEnumState_EvenWhenNothingWasSelected()
    {
        var (gear, context, _) = Gearbox(EnumSelection.Latch);
        using var rig = new Rig().Add(context);
        rig.Tick();   // the action exists, nothing selected
        rig.Player.StartRecording();
        rig.Tick(2);
        var recording = InputRecording.FromJson(rig.Player.StopRecording().ToJson());

        rig.Press(Key.Key2).Tick().Release(Key.Key2).Tick();
        rig.Player.ReadOptionId(gear).Should().Be("second", "latched live");
        rig.Player.StartReplay(recording);
        rig.Tick();
        rig.Player.ReadOptionId(gear).Should().Be("neutral", "the recording began with no option selected");
    }

    [Fact]
    public void LatestContact_EndsTheFollowedFingerFirst_ThenTheNewerOneBegins()
    {
        var finger = EnhancedInputAction.Contact("finger");
        var source = InputSource.ForTouch(TouchChannel.Contact);
        source.ContactSelection = ContactSelection.Latest;
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(finger, source)));
        rig.Player.FeedEvent(Touch(3, true, new Vector2(100, 100)));
        rig.Tick();
        rig.Player.ReadTouch(finger).FingerId.Should().Be(3);

        rig.Player.FeedEvent(Touch(1, true, new Vector2(5, 5)));   // a newer finger, finger 3 still down
        rig.Tick();
        var last = rig.Player.ReadTouch(finger);
        last.FingerId.Should().Be(3, "the followed contact gets its final sample first");
        last.Phase.Should().Be(ContactPhase.Canceled, "it was taken over, not lifted");
        rig.Player.WasCanceled(finger).Should().BeTrue();
        rig.Player.WasCompleted(finger).Should().BeFalse("no release-type trigger fires for a hand-over");
        rig.Player.GetState(finger).EndReason.Should().Be(InputEndReason.TakenOver);

        rig.Tick();
        var next = rig.Player.ReadTouch(finger);
        next.FingerId.Should().Be(1);
        next.Phase.Should().Be(ContactPhase.Began);
    }

    [Fact]
    public void Recordings_SkipWhatTheyCannotRead_AndKeepTheRest()
    {
        const string json = "{\"format\":3,\"ticks\":[{\"dt\":0.016,\"in\":["
                            + "{\"t\":\"inject\",\"name\":\"x\",\"v\":[1,0,0],\"kind\":\"Hologram\"},"
                            + "{\"t\":\"pose\",\"name\":\"aim\",\"dev\":\"not a number\",\"v\":[0,0,0]},"
                            + "{\"t\":\"inject\",\"name\":\"jump\",\"v\":[1,0,0]}]}]}";
        var recording = InputRecording.FromJson(json);
        recording.Should().NotBeNull("one bad entry does not lose the recording");
        recording.Ticks[0].Inputs.Should().ContainSingle("the unknown kind and the malformed pose are skipped")
            .Which.Name.Should().Be("jump");
        InputRecording.FromJson("{\"format\":99,\"ticks\":[]}").Should().BeNull("a newer format is refused");
        InputRecording.FromJson("not json").Should().BeNull();
    }

    [Fact]
    public void Profiler_ShowsModifiersThatWereSkipped()
    {
        var hand = EnhancedInputAction.Pose("hand");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(hand, InputSource.Pose(InputSource.ForVirtual("p"), InputSource.ForVirtual("q")),
            new NormalizeModifier(), new ScaleModifier { Scale = new Vector3(2, 2, 2) })));
        var profiler = rig.Player.StartProfiling();
        rig.Player.SetVirtualControl("p", new Vector3(0.1f, 0.2f, 0.3f));
        rig.Player.SetVirtualControl("q", ActionValue.FromQuaternion(Quaternion.Identity));
        rig.Tick();
        var action = profiler.Frames.SelectMany(f => f.Actions).Last(a => a.Action == "hand");
        var stages = action.Bindings.Last().Modifiers;
        stages.Should().HaveCount(2);
        stages[0].Skipped.Should().BeTrue("Normalize does not work on poses");
        stages[1].Skipped.Should().BeFalse();
        InputProfiler.Describe(action).Should().Contain("skipped");

        var reread = InputProfiler.FromJson(profiler.ToJson());
        reread.Frames.SelectMany(f => f.Actions).Last(a => a.Action == "hand").Bindings.Last().Modifiers[0].Skipped
            .Should().BeTrue("the JSON keeps it");
    }

    [Fact]
    public void SmallEdges_XRSkeletonsAreOptIn_AsIntSaturates_JointNamesAreChecked_RaysTakeTwoParts()
    {
        var xr = new XRInputBackend();
        xr.Skeletons.Should().BeFalse("whole skeletons cost a snapshot a frame: opt-in");
        ((int)xr.TrackerTypes & (int)XRServer.TrackerType.Body).Should().Be(0, "bodies are not tracked unless asked for");

        new ActionValue(ActionValueKind.Integer, new Vector4(3e9f, 0, 0, 0)).AsInt().Should().Be(int.MaxValue);
        new ActionValue(ActionValueKind.Integer, new Vector4(-3e9f, 0, 0, 0)).AsInt().Should().Be(int.MinValue);
        new ActionValue(ActionValueKind.Integer, new Vector4(2.5f, 0, 0, 0)).AsInt().Should().Be(3);

        var builder = new InputSkeleton.Builder(SkeletonLayout.XRHand);
        builder.Invoking(b => b.SetJoint("no_such_joint", Vector3.Zero, Quaternion.Identity, TrackingFlags.Position))
            .Should().Throw<System.ArgumentException>();

        FluentActions.Invoking(() => InputSourcePath.Parse("ray(virtual:a, virtual:b, virtual:c)")).Should().Throw<System.FormatException>();
        InputSourcePath.Parse("ray(virtual:a, virtual:b)").Should().NotBeNull();
    }
}
