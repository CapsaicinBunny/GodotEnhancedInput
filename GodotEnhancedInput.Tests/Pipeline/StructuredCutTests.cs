using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// RTV-12: design RTV-8 ("taken away is not let go") for structured values, as expected results before the runtime is
/// replaced (api-proposal.md §8). A structured action has one owning binding at a time, so hiding a binding is judged by
/// ownership, not by a non-zero value:
/// <list type="bullet">
/// <item>hiding a binding that does not own the action changes nothing;</item>
/// <item>hiding the owner with no other candidate ends the activation as cut off, naming the owner, never as a release;</item>
/// <item>with another candidate, a pose, ray, skeleton or custom value hands over without a break (as when the owner's
/// device is lost), while a contact or a pen stroke ends and the other starts an activation of its own on the next step,
/// so a stroke never goes on with another finger or pen;</item>
/// <item>an option follows its selection policy, without a release.</item>
/// </list>
/// </summary>
[Collection("Godot")]
public sealed class StructuredCutTests(EngineFixture fixture)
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
    }

    private sealed class PoseRig : InputBackend
    {
        public override string Name => "poses";
        public override void Attached()
        {
            AddDevice("ctl", 0, "Left", "left-guid");
            AddDevice("ctl", 1, "Right", "right-guid");
        }
        public void Pose(int device, InputPose value) => SetPose("ctl", device, "aim", value);
    }

    // Two tablets, each with its own pen, giving whole pen samples.
    private sealed class TabletRig : InputBackend
    {
        public override string Name => "tablets";
        public override void Attached()
        {
            AddDevice("tablet", 0, "Left tablet", "tablet-left");
            AddDevice("tablet", 1, "Right tablet", "tablet-right");
        }
        public void Pen(int device, Vector2 position, float pressure)
            => SetCustom("tablet", device, "pen", ActionValue.FromPen(new PenSample { Position = position, Pressure = pressure, InContact = pressure > 0f }));
    }

    private sealed class Bend : ICustomInputPayload
    {
        public string TypeId => "test.structured-cut/v1";
        public JsonNode ToJson() => new JsonObject();
        public Variant ToVariant() => default;
    }

    private static ActionValue Glove(float strength)
        => ActionValue.FromCustom(new Bend(),
            ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Coherent | ActionValueFlags.Actuated,
            new Vector4(strength, 0, 0, 0));

    private sealed record Ended(ActionEvents Event, InputEndReason? Reason, ActionBinding Binding);

    // Two bindings of one structured action in a "game" context, and a "menu" context that takes one of their sources.
    private sealed class Setup : IDisposable
    {
        public readonly EnhancedInput System = new() { TickMode = TickMode.Manual };
        private InputPlayer _player;
        public InputPlayer Player => _player ??= Hosted.Backends(System);
        public readonly List<Ended> Events = new();

        public void Watch(EnhancedInputAction action)
            => Player.Bind(action, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled,
                e => Events.Add(new Ended(e.Event, e.Event == ActionEvents.Started ? null : e.EndReason, e.Binding)));

        public void Tick() => System.Tick(Rig.Dt);

        public void Dispose() => System.Free();
    }

    private static EnhancedInputMappingContext Menu(InputSource taken, int priority = 10)
    {
        var confirm = Make.Action("menu_confirm");
        var menu = Make.Context("menu", Make.Bind(confirm, taken));
        menu.DefaultPriority = priority;
        return menu;
    }

    [Fact]
    public void HidingABindingThatDoesNotOwnTheAction_ChangesNothing()
    {
        var grip = EnhancedInputAction.Custom("grip");
        var left = Make.Bind(grip, InputSourcePath.Parse("@glove[0]:bends"));
        var right = Make.Bind(grip, InputSourcePath.Parse("@glove[1]:bends"));
        using var s = new Setup();
        var gloves = new GloveRig();
        s.Player.AddContext(Make.Context("game", left, right));
        s.System.AddBackend(gloves);
        s.Watch(grip);

        gloves.Reading(0, Glove(0.5f));
        gloves.Reading(1, Glove(0.7f));
        s.Tick();
        Assert.Same(left, s.Player.GetState(grip).SourceBinding);
        s.Events.Clear();

        s.Player.AddContext(Menu(right.Source));
        gloves.Reading(0, Glove(0.5f));
        gloves.Reading(1, Glove(0.7f));
        s.Tick();
        Assert.Empty(s.Events);
        Assert.Same(left, s.Player.GetState(grip).SourceBinding);
        Assert.Null(s.Player.GetState(grip).InputCut);
        Assert.Equal(0.5f, s.Player.GetValue(grip).Raw.X);
    }

    [Fact]
    public void HidingTheOwner_HandsAValueOverWithoutABreak_WhenAnotherBindingCanTakeIt()
    {
        var grip = EnhancedInputAction.Custom("grip");
        var left = Make.Bind(grip, InputSourcePath.Parse("@glove[0]:bends"));
        var right = Make.Bind(grip, InputSourcePath.Parse("@glove[1]:bends"));
        using var s = new Setup();
        var gloves = new GloveRig();
        s.Player.AddContext(Make.Context("game", left, right));
        s.System.AddBackend(gloves);
        s.Watch(grip);

        gloves.Reading(0, Glove(0.5f));
        gloves.Reading(1, Glove(0.7f));
        s.Tick();
        Assert.Same(left, s.Player.GetState(grip).SourceBinding);
        s.Events.Clear();

        s.Player.AddContext(Menu(left.Source));
        gloves.Reading(0, Glove(0.5f));
        gloves.Reading(1, Glove(0.7f));
        s.Tick();
        Assert.Empty(s.Events);                                  // one activation, now from the other glove
        Assert.False(s.Player.WasReleased(grip));
        Assert.Same(right, s.Player.GetState(grip).SourceBinding);
        Assert.Null(s.Player.GetState(grip).InputCut);
        Assert.Equal(0.7f, s.Player.GetValue(grip).Raw.X);

        // With no other candidate, hiding the owner ends the activation as cut off, naming it.
        s.Player.AddContext(Menu(right.Source, priority: 20));
        gloves.Reading(0, Glove(0.5f));
        gloves.Reading(1, Glove(0.7f));
        s.Tick();
        Assert.Equal(new[] { new Ended(ActionEvents.Canceled, InputEndReason.Blocked, right) }, s.Events);
        Assert.False(s.Player.WasReleased(grip));
    }

    [Fact]
    public void HidingTheOwnerOfAPartiallyTrackedPose_IsACut_NotARelease()
    {
        // A rotation-only tracker owns the pose (present, partial). A menu takes its source: cut off as Blocked.
        var head = EnhancedInputAction.Pose("head");
        var binding = Make.Bind(head, InputSourcePath.Parse("pose(@ctl[1]:aim/*)"));
        using var s = new Setup();
        var poses = new PoseRig();
        s.Player.AddContext(Make.Context("game", binding));
        s.System.AddBackend(poses);
        s.Watch(head);

        var partial = new InputPose { Rotation = Quaternion.FromEuler(new Vector3(0, 0.7f, 0)), Tracking = TrackingFlags.Rotation };
        poses.Pose(1, partial);
        s.Tick();
        Assert.Equal(TrackingState.Partial, s.Player.ReadPose(head).State);
        Assert.Equal(TriggerPhase.Triggered, s.Player.GetPhase(head));
        s.Events.Clear();

        s.Player.AddContext(Menu(binding.Source));
        poses.Pose(1, partial);
        s.Tick();
        Assert.Equal(new[] { new Ended(ActionEvents.Canceled, InputEndReason.Blocked, binding) }, s.Events);
        Assert.False(s.Player.WasReleased(head));
        Assert.False(s.Player.GetValue(head).IsPresent);
    }

    [Fact]
    public void HidingATouchContact_GivesItsCanceledTerminalSample_NotARelease()
    {
        var finger = EnhancedInputAction.Contact("finger");
        var touch = Make.Bind(finger, InputSource.ForTouch(TouchChannel.Contact));
        using var rig = new Rig().Add(Make.Context("game", touch));
        var events = new List<Ended>();
        rig.Player.Bind(finger, ActionEvents.Completed | ActionEvents.Canceled, e => events.Add(new Ended(e.Event, e.EndReason, e.Binding)));
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(10, 10) });
        rig.Tick();
        Assert.Equal(ContactPhase.Began, rig.Player.ReadTouch(finger).Phase);

        rig.Add(Menu(touch.Source), priority: 10).Tick();
        Assert.Equal(new[] { new Ended(ActionEvents.Canceled, InputEndReason.Blocked, touch) }, events);
        Assert.False(rig.Player.WasReleased(finger));
        var last = rig.Player.ReadTouch(finger);
        Assert.Equal(ContactPhase.Canceled, last.Phase);   // the terminal sample is delivered, as canceled
    }

    [Fact]
    public void HidingTheOwningContact_NeverSwapsInAnotherContactWithinTheSameActivation()
    {
        // Two contact bindings (finger 0 and finger 1); the owner's source is taken. Its activation ends as cut off; the
        // other finger starts an activation of its own on the next step: a stroke never goes on with another finger.
        var finger = EnhancedInputAction.Contact("finger");
        var first = Make.Bind(finger, InputSource.ForTouch(TouchChannel.Contact, finger: 0));
        var second = Make.Bind(finger, InputSource.ForTouch(TouchChannel.Contact, finger: 1));
        using var rig = new Rig().Add(Make.Context("game", first, second));
        var events = new List<Ended>();
        rig.Player.Bind(finger, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled,
            e => events.Add(new Ended(e.Event, e.Event == ActionEvents.Started ? null : e.EndReason, e.Binding)));
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(10, 10) });
        rig.Tick();
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 1, Pressed = true, Position = new Vector2(50, 50) });
        rig.Tick();
        Assert.Same(first, rig.Player.GetState(finger).SourceBinding);
        events.Clear();

        rig.Add(Menu(first.Source), priority: 10).Tick();
        Assert.Equal(new[] { new Ended(ActionEvents.Canceled, InputEndReason.Blocked, first) }, events);
        Assert.False(rig.Player.WasReleased(finger));
        events.Clear();

        rig.Tick();
        Assert.Equal(new[] { new Ended(ActionEvents.Started, null, second) }, events);
        Assert.Same(second, rig.Player.GetState(finger).SourceBinding);
        Assert.Equal(1, rig.Player.ReadTouch(finger).FingerId);
    }

    [Fact]
    public void AContactsTerminalSample_KeepsTheValueAsGiven_WhenAnotherFingerIsStillRead()
    {
        // The action scales positions by 2. Finger 0 (the owner, at 10,10, given as 20,20) is taken while finger 1 is still
        // read: the final Canceled sample is the value as it was given, not scaled again.
        var finger = EnhancedInputAction.Contact("finger");
        finger.Modifiers.Add(new ScaleModifier { Scale = new Vector3(2, 2, 2), Field = ValueField.Position });
        var first = Make.Bind(finger, InputSource.ForTouch(TouchChannel.Contact, finger: 0));
        var second = Make.Bind(finger, InputSource.ForTouch(TouchChannel.Contact, finger: 1));
        using var rig = new Rig().Add(Make.Context("game", first, second));
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(10, 10) });
        rig.Tick();
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 1, Pressed = true, Position = new Vector2(50, 50) });
        rig.Tick();
        Assert.Equal(new Vector2(20, 20), rig.Player.ReadTouch(finger).Position);

        rig.Add(Menu(first.Source), priority: 10).Tick();
        var last = rig.Player.ReadTouch(finger);
        Assert.Equal(ContactPhase.Canceled, last.Phase);
        Assert.Equal(new Vector2(20, 20), last.Position);
        Assert.Equal(0, last.FingerId);
    }

    [Fact]
    public void PausingTheTree_EndsAContactAsPaused_NamingItsBinding()
    {
        var finger = EnhancedInputAction.Contact("finger");
        var touch = Make.Bind(finger, InputSource.ForTouch(TouchChannel.Contact));
        using var rig = new Rig().Add(Make.Context("game", touch));
        fixture.Tree.Root.AddChild(rig.Player);
        try
        {
            var events = new List<Ended>();
            rig.Player.Bind(finger, ActionEvents.Completed | ActionEvents.Canceled, e => events.Add(new Ended(e.Event, e.EndReason, e.Binding)));
            rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(10, 10) });
            rig.Tick();
            fixture.Tree.Paused = true;
            rig.Tick();
            Assert.Equal(new[] { new Ended(ActionEvents.Canceled, InputEndReason.Paused, touch) }, events);
            Assert.False(rig.Player.WasReleased(finger));
        }
        finally
        {
            fixture.Tree.Paused = false;
            rig.Player.GetParent()?.RemoveChild(rig.Player);
        }
    }

    [Fact]
    public void HidingAnExplicitOwner_EndsTheActivation_WithoutHandingOver()
    {
        // Explicit ownership: only the binding set in code gives the value. Hiding it ends the activation as cut off;
        // the other glove, though actuated, does not take over.
        var grip = EnhancedInputAction.Custom("grip");
        grip.Ownership = BindingOwnership.Explicit;
        var left = Make.Bind(grip, InputSourcePath.Parse("@glove[0]:bends"));
        var right = Make.Bind(grip, InputSourcePath.Parse("@glove[1]:bends"));
        using var s = new Setup();
        var gloves = new GloveRig();
        s.Player.AddContext(Make.Context("game", left, right));
        s.System.AddBackend(gloves);
        s.Player.SetBindingOwner(grip, left);
        s.Watch(grip);
        gloves.Reading(0, Glove(0.5f));
        gloves.Reading(1, Glove(0.7f));
        s.Tick();
        Assert.Same(left, s.Player.GetState(grip).SourceBinding);
        s.Events.Clear();

        s.Player.AddContext(Menu(left.Source));
        gloves.Reading(0, Glove(0.5f));
        gloves.Reading(1, Glove(0.7f));
        s.Tick();
        Assert.Equal(new[] { new Ended(ActionEvents.Canceled, InputEndReason.Blocked, left) }, s.Events);
        Assert.False(s.Player.GetValue(grip).IsPresent);
    }

    [Fact]
    public void HidingTheOwnerOfAPose_HandsOverWithoutABreak_ToAnotherTrackedBinding()
    {
        var hand = EnhancedInputAction.Pose("hand");
        var left = Make.Bind(hand, InputSourcePath.Parse("pose(@ctl[0]:aim/*)"));
        var right = Make.Bind(hand, InputSourcePath.Parse("pose(@ctl[1]:aim/*)"));
        using var s = new Setup();
        var poses = new PoseRig();
        s.Player.AddContext(Make.Context("game", left, right));
        s.System.AddBackend(poses);
        s.Watch(hand);
        var tracked = new InputPose { Position = new Vector3(1, 0, 0), Rotation = Quaternion.Identity, Tracking = TrackingFlags.Position | TrackingFlags.Rotation };
        var other = tracked with { Position = new Vector3(2, 0, 0) };
        poses.Pose(0, tracked);
        poses.Pose(1, other);
        s.Tick();
        Assert.Same(left, s.Player.GetState(hand).SourceBinding);
        s.Events.Clear();

        s.Player.AddContext(Menu(left.Source));
        poses.Pose(0, tracked);
        poses.Pose(1, other);
        s.Tick();
        Assert.Empty(s.Events);
        Assert.Same(right, s.Player.GetState(hand).SourceBinding);
        Assert.Equal(new Vector3(2, 0, 0), s.Player.ReadPose(hand).Position);
        Assert.Null(s.Player.GetState(hand).InputCut);
    }

    [Fact]
    public void InterruptingAPenStroke_IsACut_NotARelease()
    {
        var pen = EnhancedInputAction.Pen("pen");
        var stylus = Make.Bind(pen, InputSource.ForPen(PenChannel.Sample));
        using var rig = new Rig().Add(Make.Context("game", stylus));
        var events = new List<Ended>();
        rig.Player.Bind(pen, ActionEvents.Completed | ActionEvents.Canceled, e => events.Add(new Ended(e.Event, e.EndReason, e.Binding)));
        rig.Player.FeedEvent(new InputEventMouseMotion { Position = new Vector2(50, 60), Pressure = 0.7f });
        rig.Tick();
        Assert.True(rig.Player.ReadPen(pen).InContact);

        rig.Add(Menu(stylus.Source), priority: 10).Tick();
        Assert.Equal(new[] { new Ended(ActionEvents.Canceled, InputEndReason.Blocked, stylus) }, events);
        Assert.False(rig.Player.WasReleased(pen));
    }

    [Fact]
    public void HidingTheOwningPen_EndsItsStroke_AndTheOtherPenStartsItsOwn()
    {
        // Two pens of two tablets, each a binding of one pen action; the first owns the stroke. A menu takes its source:
        // the stroke ends as cut off, naming the first pen, never as a release. The other pen, still in contact, starts a
        // stroke of its own on the next step: a stroke never goes on with another pen.
        var pen = EnhancedInputAction.Pen("pen");
        var left = Make.Bind(pen, InputSourcePath.Parse("@tablet[0]:pen"));
        var right = Make.Bind(pen, InputSourcePath.Parse("@tablet[1]:pen"));
        using var s = new Setup();
        var tablets = new TabletRig();
        s.Player.AddContext(Make.Context("game", left, right));
        s.System.AddBackend(tablets);
        s.Watch(pen);
        void Draw()
        {
            tablets.Pen(0, new Vector2(10, 10), 0.5f);
            tablets.Pen(1, new Vector2(50, 50), 0.6f);
        }

        Draw();
        s.Tick();
        Assert.Same(left, s.Player.GetState(pen).SourceBinding);
        Assert.True(s.Player.ReadPen(pen).InContact);
        Assert.Equal(new[] { new Ended(ActionEvents.Started, null, left) }, s.Events);
        s.Events.Clear();

        // A frame with no new sample is one step. Both pens are still in contact; the second does not take the stroke over
        // in the step that ends it. (A frame with new samples has a step per sample and one at its end, so the second pen
        // may start within the same frame, as the next step.)
        s.Player.AddContext(Menu(left.Source));
        s.Tick();
        Assert.Equal(new[] { new Ended(ActionEvents.Canceled, InputEndReason.Blocked, left) }, s.Events);
        Assert.False(s.Player.WasReleased(pen));
        Assert.Equal(InputEndReason.Blocked, s.Player.GetState(pen).InputCut);
        s.Events.Clear();

        Draw();
        s.Tick();
        Assert.Equal(new[] { new Ended(ActionEvents.Started, null, right) }, s.Events);
        Assert.Same(right, s.Player.GetState(pen).SourceBinding);
        Assert.Equal(new Vector2(50, 50), s.Player.ReadPen(pen).Position);
        Assert.False(s.Player.WasReleased(pen));
    }

    [Theory]
    [InlineData(EnumSelection.Latch, "first")]       // kept after its source is gone, until another is selected
    [InlineData(EnumSelection.WhileHeld, "neutral")] // back to the default once nothing selects
    public void AnOptionWhoseSourceIsTaken_FollowsItsSelectionPolicy(EnumSelection selection, string expected)
    {
        var gear = EnhancedInputAction.Enum("gear", "reverse", "neutral", "first", "second");
        gear.Selection = selection;
        gear.DefaultOptionId = "neutral";
        var first = Make.Bind(gear, Key.Key1).Selects("first");
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(gear, Key.R).Selects("reverse"), first));
        var events = new List<Ended>();
        rig.Player.Bind(gear, ActionEvents.Completed | ActionEvents.Canceled, e => events.Add(new Ended(e.Event, e.EndReason, e.Binding)));
        rig.Press(Key.Key1).Tick();
        Assert.Equal("first", rig.Player.ReadOptionId(gear));

        rig.Add(Menu(InputSource.ForKey(Key.Key1)), priority: 10).Tick();
        Assert.Equal(expected, rig.Player.ReadOptionId(gear));
        Assert.False(rig.Player.WasReleased(gear));
        Assert.DoesNotContain(events, e => e.Event == ActionEvents.Completed);
        Assert.All(events, e => Assert.Equal(InputEndReason.Blocked, e.Reason));
    }
}
