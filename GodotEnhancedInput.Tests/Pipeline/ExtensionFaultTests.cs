using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// A project's own stage (a custom modifier, trigger, condition or sequence node, a <see cref="PredicateCondition"/>'s
/// function) that throws, or gives a result it may not give (a number that is not finite in some component, a value that
/// is not a <see cref="TriggerPhase"/>), refuses the evaluation of the binding or action it belongs to, the way a graph
/// nested too deep is refused (<see cref="NestingBudgetTests"/>, <see cref="StructuredNestingCutTests"/>): the binding gives
/// nothing, its stage memories start over, an activation it held ends Canceled with
/// <see cref="InputEndReason.BindingChanged"/> (never released), and input still held when it evaluates again was held
/// all along. Everything else of the player, and every other user, goes on as if nothing happened. An exception out of the
/// plugin's own code is not the project's and still reaches the caller. Owner decisions D1 to D5 of Step 7.
/// </summary>
[Collection("Godot")]
public sealed class ExtensionFaultTests
{
    private sealed class Boom : System.Exception
    {
        public Boom(string message) : base(message) { }
    }

    /// <summary>A modifier of the project's that gives what <see cref="Fn"/> says (the value unchanged without one).</summary>
    public partial class CodeModifier : InputModifier
    {
        public System.Func<Vector4, Vector4> Fn;
        public ValueField Fields = ValueField.None;   // structured fields it supports (none: numeric only)
        public override Vector4 Apply(Vector4 value, in ModifierContext context) => Fn != null ? Fn(value) : value;
        public override ValueField SupportedFieldsFor(ActionValueKind kind)
            => ValueFields.IsStructured(kind) ? Fields : base.SupportedFieldsFor(kind);
    }

    /// <summary>A condition of the project's that holds unless it is set to throw.</summary>
    public partial class CodeCondition : InputCondition
    {
        public bool Throw;
        public override bool Evaluate(in ConditionContext context) => Throw ? throw new Boom("condition") : true;
        public override string Describe() => "code condition";
    }

    /// <summary>A sequence node of the project's: done at once, unless it is set to throw or to give an undefined result.</summary>
    public partial class CodeNode : SequenceNode
    {
        public bool Throw;
        public NodeResult Result = NodeResult.Done;
        public override NodeResult Update(in SequenceContext context, NodeRun run) => Throw ? throw new Boom("node") : Result;
        public override string Describe() => "code node";
    }

    // A built-in modifier failing (a defect of the plugin's, or the engine's): its curve was disposed under it, so
    // sampling it throws from the plugin's own code.
    private static (CurveModifier Modifier, Curve Curve) BuiltInThatWillFail()
    {
        var curve = new Curve();
        curve.AddPoint(new Vector2(0, 0));
        curve.AddPoint(new Vector2(1, 1));
        return (new CurveModifier { CurveX = curve }, curve);
    }

    /// <summary>A modifier of the project's that runs another modifier's chain inside its own (as a wrapper would).</summary>
    public partial class WrappingModifier : InputModifier
    {
        public InputModifier Inner;
        public override Vector4 Apply(Vector4 value, in ModifierContext context) => Inner.Run(value, context);
    }

    private static List<string> Watch(InputPlayer player, EnhancedInputAction action)
    {
        var events = new List<string>();
        player.Bind(action, ActionEvents.Started | ActionEvents.Triggered | ActionEvents.Completed | ActionEvents.Canceled,
            e => events.Add(e.Event switch
            {
                ActionEvents.Started => "Started",
                ActionEvents.Triggered => "Triggered",
                _ => $"{e.Event} {e.EndReason}",
            }));
        return events;
    }

    private static List<string> Edges(List<string> events) => events.FindAll(e => e != "Triggered");

    private static InputEventJoypadMotion Stick(JoyAxis axis, float value) => new() { Axis = axis, AxisValue = value, Device = 0 };

    // --- Numeric bindings -------------------------------------------------------------------------------------------

    [Fact]
    public void MoveCameraAndJump_GoOn_WhileAnotherActionsModifierThrows()
    {
        var move = Make.Action("move", ActionValueKind.Axis2D);
        var camera = Make.Action("camera", ActionValueKind.Axis2D);
        var jump = Make.Action("jump");
        var lean = Make.Action("lean");
        var broken = new CodeModifier { Fn = v => v != Vector4.Zero ? throw new Boom("lean") : v };
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D)),
            Make.Bind(camera, InputSource.ForJoyStick(JoyStickSide.Right)),
            Make.Bind(jump, Key.Space),
            Make.Bind(lean, Key.Q, broken)));
        var jumps = Watch(rig.Player, jump);
        var leans = Watch(rig.Player, lean);
        rig.Press(Key.W).Tick();

        rig.Player.FeedEvent(Stick(JoyAxis.RightX, 0.8f));
        rig.Press(Key.Q).Press(Key.Space).Tick();
        Assert.Equal(new Vector2(0, -1), rig.Player.GetValue(move).AsVector2());
        Assert.Equal(0.8f, rig.Player.GetValue(camera).AsVector2().X, 3);
        Assert.True(rig.Player.IsTriggered(jump));
        Assert.Equal(new[] { "Started", "Triggered" }, jumps);
        Assert.Empty(leans);
        Assert.Equal(TriggerPhase.Idle, rig.Player.GetPhase(lean));

        // Fixed while Q is still down: lean starts once, held all along (not a press).
        broken.Fn = v => v;
        rig.Tick();
        Assert.True(rig.Player.IsTriggered(lean));
        Assert.Equal(new[] { "Started" }, Edges(leans));
        Assert.False(rig.Player.WasPressed(lean));
    }

    [Fact]
    public void AHeldActionWhoseModifierStartsThrowing_EndsCanceled_NeverReleased_AndComesBackHeldAllAlong()
    {
        var move = Make.Action("move", ActionValueKind.Axis2D);
        bool fail = false;
        var modifier = new CodeModifier { Fn = v => fail ? throw new Boom("move") : v };
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D), modifier)));
        var events = Watch(rig.Player, move);
        rig.Press(Key.W).Tick();
        events.Clear();

        fail = true;
        rig.Tick();
        Assert.Equal(new[] { "Canceled BindingChanged" }, events);
        Assert.Equal(Vector2.Zero, rig.Player.GetValue(move).AsVector2());
        Assert.False(rig.Player.WasReleased(move), "refused, not let go");
        events.Clear();
        rig.Press(Key.D).Tick(3);
        Assert.Empty(events);
        Assert.Equal(Vector2.Zero, rig.Player.GetValue(move).AsVector2());

        fail = false;
        rig.Tick();
        Assert.Equal(new[] { "Started", "Triggered" }, events);
        Assert.False(rig.Player.WasPressed(move), "held all along");
        Assert.Equal(new Vector2(1, -1), rig.Player.GetValue(move).AsVector2());
        events.Clear();
        rig.Release(Key.W).Release(Key.D).Tick();
        Assert.Equal(new[] { "Completed Released" }, events);
        Assert.True(rig.Player.WasReleased(move));
    }

    [Fact]
    public void AnActionAtRest_GetsNoEvent_WhileItsStageThrows_EvenWhenItsInputIsPressed()
    {
        var dash = Make.Action("dash");
        var trigger = new CodeTrigger { Rule = _ => throw new Boom("dash") };
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(dash, Key.Shift, trigger)));
        var events = Watch(rig.Player, dash);
        rig.Tick(2);
        rig.Press(Key.Shift).Tick(2);
        rig.Release(Key.Shift).Tick();
        Assert.Empty(events);
        Assert.False(rig.Player.WasPressed(dash));
        Assert.False(rig.Player.WasReleased(dash));
        Assert.Equal(TriggerPhase.Idle, rig.Player.GetPhase(dash));
    }

    [Fact]
    public void AnotherBindingOfTheAction_KeepsItGoing_WithoutABreak()
    {
        var fire = Make.Action("fire");
        bool fail = false;
        var modifier = new CodeModifier { Fn = v => fail ? throw new Boom("enter") : v };
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(fire, Key.Space), Make.Bind(fire, Key.Enter, modifier)));
        var events = Watch(rig.Player, fire);
        rig.Press(Key.Space).Press(Key.Enter).Tick();
        events.Clear();

        fail = true;
        rig.Tick(3);
        Assert.DoesNotContain(events, e => e != "Triggered");
        Assert.True(rig.Player.IsTriggered(fire));
        // Space let go: the action ends as released, since Space carried it to its end (Enter, refused all along, gave
        // nothing since its refusal), as when the other binding of an action cut for nesting is let go.
        events.Clear();
        rig.Release(Key.Space).Tick();
        Assert.Equal(new[] { "Completed Released" }, events);
        fail = false;
        events.Clear();
        rig.Tick();
        Assert.Equal(new[] { "Started", "Triggered" }, events);
        Assert.False(rig.Player.WasPressed(fire), "Enter was held all along");
    }

    public static TheoryData<float, float> NotFinite => new()
    {
        { float.NaN, 0f },
        { float.PositiveInfinity, 0f },
        { float.NegativeInfinity, 0f },
        { 1f, float.NaN },   // one component only: a partial vector is not a value
    };

    [Theory]
    [MemberData(nameof(NotFinite))]
    public void AModifierGivingANumberThatIsNotFinite_IsRefused_NotReadAsZeroOrPublished(float x, float y)
    {
        var aim = Make.Action("aim", ActionValueKind.Axis2D);
        bool bad = false;
        var modifier = new CodeModifier { Fn = v => bad ? new Vector4(x, y, 0, 0) : v };
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(aim, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D), modifier)));
        var events = Watch(rig.Player, aim);
        rig.Press(Key.D).Tick();
        events.Clear();

        bad = true;
        rig.Tick();
        Assert.Equal(new[] { "Canceled BindingChanged" }, events);
        var value = rig.Player.GetValue(aim).AsVector2();
        Assert.Equal(Vector2.Zero, value);
        Assert.False(rig.Player.WasReleased(aim), "not a release of a value read as zero");

        bad = false;
        events.Clear();
        rig.Tick();
        Assert.Equal(new[] { "Started", "Triggered" }, events);
        Assert.False(rig.Player.WasPressed(aim), "held all along: no second press");
    }

    [Fact]
    public void ANotFiniteValueBetweenModifiers_IsRefused_EvenWhenALaterModifierWouldHideIt()
    {
        // The first modifier gives NaN, the next turns NaN into 1: the chain's end looks fine, the binding is still refused.
        var throttle = Make.Action("throttle", ActionValueKind.Axis1D);
        var nan = new CodeModifier { Fn = _ => new Vector4(float.NaN, 0, 0, 0) };
        bool reached = false;
        var mask = new CodeModifier { Fn = v => { reached = true; return float.IsNaN(v.X) ? Vector4.One : v; } };
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(throttle, Key.T, nan, mask)));
        rig.Press(Key.T).Tick(2);
        Assert.False(reached, "the modifiers after a refused result do not run");
        Assert.False(rig.Player.IsTriggered(throttle));
        Assert.Equal(0f, rig.Player.GetValue(throttle).AsFloat());
    }

    [Fact]
    public void ZeroIsAValidResult_AndEndsAHeldActionAsUsual()
    {
        var push = Make.Action("push");
        bool zero = false;
        var modifier = new CodeModifier { Fn = v => zero ? Vector4.Zero : v };
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(push, Key.P, modifier)));
        var events = Watch(rig.Player, push);
        rig.Press(Key.P).Tick();
        events.Clear();
        zero = true;
        rig.Tick();
        Assert.Single(events);
        Assert.StartsWith("Completed", events[0]);
    }

    [Fact]
    public void ATriggerGivingAValueThatIsNotAPhase_IsRefused()
    {
        var use = Make.Action("use");
        var phase = (TriggerPhase)7;
        var trigger = new CodeTrigger { Rule = _ => phase };
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(use, Key.E, trigger)));
        var events = Watch(rig.Player, use);
        rig.Press(Key.E).Tick(2);
        Assert.Empty(events);
        Assert.False(rig.Player.IsTriggered(use));
        phase = TriggerPhase.Triggered;
        rig.Tick();
        Assert.Equal(new[] { "Started", "Triggered" }, events);
    }

    [Fact]
    public void AThrowingConditionOrPredicate_RefusesOnlyItsBinding()
    {
        var gated = Make.Action("gated");
        var asked = Make.Action("asked");
        var plain = Make.Action("plain");
        var condition = new CodeCondition();
        bool predicateThrows = false;
        var predicate = PredicateCondition.Of(_ => predicateThrows ? throw new Boom("predicate") : true);
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(gated, Key.G, new ConditionTrigger { Condition = condition }),
            Make.Bind(asked, Key.H, new ConditionTrigger { Condition = predicate }),
            Make.Bind(plain, Key.P)));
        var gatedEvents = Watch(rig.Player, gated);
        var askedEvents = Watch(rig.Player, asked);
        rig.Press(Key.G).Press(Key.H).Press(Key.P).Tick();
        Assert.True(rig.Player.IsTriggered(gated));
        Assert.True(rig.Player.IsTriggered(asked));
        gatedEvents.Clear();
        askedEvents.Clear();

        condition.Throw = true;
        rig.Tick();
        Assert.Equal(new[] { "Canceled BindingChanged" }, gatedEvents);
        Assert.Equal(new[] { "Triggered" }, askedEvents);
        Assert.True(rig.Player.IsTriggered(plain));

        condition.Throw = false;
        predicateThrows = true;
        gatedEvents.Clear();
        askedEvents.Clear();
        rig.Tick();
        Assert.Equal(new[] { "Started", "Triggered" }, gatedEvents);
        Assert.Equal(new[] { "Canceled BindingChanged" }, askedEvents);
        Assert.True(rig.Player.IsTriggered(plain));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AThrowingOrUndefinedSequenceNode_RefusesItsBinding_NotTheOtherTriggersOfTheGraph(bool undefined)
    {
        var combo = Make.Action("combo");
        var other = Make.Action("other");
        var node = new CodeNode { Result = NodeResult.Waiting };
        var sequence = InputSequence.Chain(node);   // waiting at the node: it is run at every step
        var group = new TriggerGroup { Mode = TriggerGroupMode.Any };
        group.Triggers.Add(new SequenceTrigger { Sequence = sequence });
        group.Triggers.Add(new DownTrigger());
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(combo, Key.C, group), Make.Bind(other, Key.O)));
        var events = Watch(rig.Player, combo);
        rig.Press(Key.C).Press(Key.O).Tick();
        Assert.True(rig.Player.IsTriggered(combo));
        events.Clear();

        if (undefined) node.Result = (NodeResult)9;
        else node.Throw = true;
        rig.Tick(2);
        Assert.Equal(new[] { "Canceled BindingChanged" }, events);
        Assert.True(rig.Player.IsTriggered(other));

        node.Throw = false;
        node.Result = NodeResult.Waiting;
        events.Clear();
        rig.Tick();
        Assert.Equal(new[] { "Started", "Triggered" }, events);
    }

    [Fact]
    public void AnActionLevelModifierThatThrows_RefusesTheAction_AndItComesBackHeldAllAlong()
    {
        var sprint = Make.Action("sprint");
        bool fail = false;
        sprint.Modifiers.Add(new CodeModifier { Fn = v => fail ? throw new Boom("action") : v });
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(sprint, Key.Shift), Make.Bind(sprint, Key.Ctrl)));
        var events = Watch(rig.Player, sprint);
        rig.Press(Key.Shift).Tick();
        events.Clear();

        fail = true;
        rig.Tick();
        Assert.Equal(new[] { "Canceled BindingChanged" }, events);
        rig.Press(Key.Ctrl).Tick(2);   // another binding cannot carry it: the action's own stages are refused
        Assert.Equal(new[] { "Canceled BindingChanged" }, events);
        Assert.False(rig.Player.IsTriggered(sprint));

        fail = false;
        events.Clear();
        rig.Tick();
        Assert.Equal(new[] { "Started", "Triggered" }, events);
        Assert.False(rig.Player.WasPressed(sprint));
    }

    [Fact]
    public void AStageSharedByEveryUser_RefusesOnlyTheUsersItFailsFor()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        try
        {
            var fire = Make.Action("fire");
            var jump = Make.Action("jump");
            var shared = new CodeModifier { Fn = v => v != Vector4.Zero ? throw new Boom("shared") : v };
            var context = Make.Context("game", Make.Bind(fire, Key.F, shared), Make.Bind(jump, Key.Space));
            var users = new[] { host.CreateUser(InputRoute.Manual()), host.CreateUser(InputRoute.Manual()), host.CreateUser(InputRoute.Manual()) };
            foreach (var user in users) user.PushContext(context);
            users[0].Feed(Rig.KeyEvent(Key.F, true));
            users[0].Feed(Rig.KeyEvent(Key.Space, true));
            users[1].Feed(Rig.KeyEvent(Key.Space, true));
            users[2].Feed(Rig.KeyEvent(Key.F, true));
            host.Tick(Rig.Dt);
            Assert.False(users[0].IsTriggered(fire));
            Assert.True(users[0].IsTriggered(jump));
            Assert.True(users[1].IsTriggered(jump));
            Assert.False(users[2].IsTriggered(fire));
            shared.Fn = v => v;
            host.Tick(Rig.Dt);
            Assert.True(users[0].IsTriggered(fire));
            Assert.True(users[2].IsTriggered(fire));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void FiveThousandTicksOfAThrowingStage_LeaveTheRestOfThePlayerWorking()
    {
        var broken = Make.Action("broken");
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(broken, Key.B, new CodeTrigger { Rule = _ => throw new Boom("always") }),
            Make.Bind(jump, Key.Space)));
        var jumps = Watch(rig.Player, jump);
        rig.Press(Key.B);
        for (int i = 0; i < 5_000; i++)
        {
            if (i % 100 == 0) rig.Press(Key.Space);
            else if (i % 100 == 50) rig.Release(Key.Space);
            rig.Tick();
        }
        Assert.Equal(50, jumps.FindAll(e => e == "Started").Count);
        Assert.Equal(TriggerPhase.Idle, rig.Player.GetPhase(broken));
        Assert.False(ReentryGuard.InWork);
    }

    // --- What is not the project's ----------------------------------------------------------------------------------

    [Fact]
    public void ADefectOfThePluginsOwnStage_StillReachesTheCaller()
    {
        var act = Make.Action("act");
        var (curveModifier, curve) = BuiltInThatWillFail();
        var binding = Make.Bind(act, Key.A, curveModifier);
        using var rig = new Rig().Add(Make.Context("game", binding));
        rig.Press(Key.A).Tick();
        Assert.True(rig.Player.IsTriggered(act));
        curve.Dispose();
        Assert.Throws<System.ObjectDisposedException>(() => rig.Tick());
        // Until Step 8 (W3) the exception skipped the end of the binding's evaluation and the window stayed open until the
        // next tick; it is now closed on the way out (owner decision 5 of Step 8).
        Assert.False(ReentryGuard.InWork, "the exception left the binding's evaluation window open");
        binding.Modifiers.Clear();
        rig.Tick();
        Assert.False(ReentryGuard.InWork, "the next tick left a window open");
        Assert.True(rig.Player.IsTriggered(act));
    }

    [Fact]
    public void ADefectOfThePluginsOwnStage_RunInsideAProjectsStage_StillReachesTheCaller()
    {
        var act = Make.Action("act");
        var (curveModifier, curve) = BuiltInThatWillFail();
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(act, Key.A, new WrappingModifier { Inner = curveModifier })));
        rig.Press(Key.A).Tick();
        Assert.True(rig.Player.IsTriggered(act));
        curve.Dispose();
        Assert.Throws<System.ObjectDisposedException>(() => rig.Tick());
    }

    [Fact]
    public void AProjectsStageNestedInTheBuiltInGroups_IsRefusedThere()
    {
        var act = Make.Action("act");
        bool fail = false;
        var inner = new TriggerGroup { Mode = TriggerGroupMode.All };
        inner.Triggers.Add(new DownTrigger());
        inner.Triggers.Add(new CodeTrigger { RoleOf = TriggerRole.Implicit, Rule = c => fail ? throw new Boom("nested") : TriggerPhase.Triggered });
        var outer = new TriggerGroup { Mode = TriggerGroupMode.Any };
        outer.Triggers.Add(inner);
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(act, Key.A, outer)));
        var events = Watch(rig.Player, act);
        rig.Press(Key.A).Tick();
        events.Clear();
        fail = true;
        rig.Tick();
        Assert.Equal(new[] { "Canceled BindingChanged" }, events);
    }

    [Fact]
    public void AFailureTheRuntimeCannotGoOnFrom_IsNotARefusal()
    {
        var act = Make.Action("act");
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(act, Key.A, new CodeModifier { Fn = _ => throw new System.InsufficientExecutionStackException() })));
        rig.Press(Key.A);
        Assert.Throws<System.InsufficientExecutionStackException>(() => rig.Tick());
        Assert.False(StageGuard.InProjectCode, "the call into the project's code was left");
    }

    [Fact]
    public void OutsideAnEvaluation_AStagesExceptionReachesTheCode_ThatRanIt()
    {
        var modifier = new CodeModifier { Fn = _ => throw new Boom("direct") };
        Assert.Throws<Boom>(() => modifier.Run(Vector4.One, default));
    }

    // --- Structured bindings ----------------------------------------------------------------------------------------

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

    private sealed class PoseSetup : System.IDisposable
    {
        public readonly EnhancedInput System = new() { TickMode = TickMode.Manual };
        public readonly InputPlayer Player;
        public readonly PoseRig Poses = new();

        public PoseSetup(EnhancedInputMappingContext context)
        {
            Player = Hosted.Backends(System);
            Player.AddContext(context);
            System.AddBackend(Poses);
        }

        public void Tick(int ticks = 1)
        {
            for (int i = 0; i < ticks; i++)
            {
                Poses.Pose(0, Tracked(new Vector3(1, 0, 0)));
                Poses.Pose(1, Tracked(new Vector3(2, 0, 0)));
                System.Tick(Rig.Dt);
            }
        }

        public void Dispose() => System.Free();
    }

    private static InputPose Tracked(Vector3 position)
        => new() { Position = position, Rotation = Quaternion.Identity, Tracking = TrackingFlags.Position | TrackingFlags.Rotation };

    private static InputSource Aim(int device) => InputSourcePath.Parse($"pose(@ctl[{device}]:aim/*)");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APoseWhoseStageFails_IsCanceled_NotHalfMade_AndComesBackWithoutAPress(bool notFinite)
    {
        var head = EnhancedInputAction.Pose("head");
        bool fail = false;
        var modifier = new CodeModifier
        {
            Fields = ValueField.Position,
            Fn = v => !fail ? v : notFinite ? new Vector4(v.X, float.NaN, v.Z, v.W) : throw new Boom("pose"),
        };
        modifier.Field = ValueField.Position;
        using var s = new PoseSetup(Make.Context("game", Make.Bind(head, Aim(0), modifier)));
        var events = Watch(s.Player, head);
        s.Tick(2);
        Assert.Equal(new Vector3(1, 0, 0), s.Player.ReadPose(head).Position);
        events.Clear();

        fail = true;
        s.Tick();
        Assert.Equal(new[] { "Canceled BindingChanged" }, events);
        Assert.False(s.Player.WasReleased(head));
        var pose = s.Player.ReadPose(head);
        Assert.True(float.IsFinite(pose.Position.Y), "no half-made sample is published");
        events.Clear();

        fail = false;
        s.Tick();
        Assert.Equal(new[] { "Started", "Triggered" }, events);
        Assert.False(s.Player.WasPressed(head), "tracked all along");
        Assert.Equal(new Vector3(1, 0, 0), s.Player.ReadPose(head).Position);
    }

    [Fact]
    public void APoseWhoseOwnerFails_HandsOverToAnotherBindingWithoutABreak()
    {
        var head = EnhancedInputAction.Pose("head");
        bool fail = false;
        var left = Make.Bind(head, Aim(0), new CodeTrigger { Rule = c => fail ? throw new Boom("left") : c.Sample.IsActuated ? TriggerPhase.Triggered : TriggerPhase.Idle });
        var right = Make.Bind(head, Aim(1));
        using var s = new PoseSetup(Make.Context("game", left, right));
        var events = Watch(s.Player, head);
        s.Tick(2);
        Assert.Same(left, s.Player.GetState(head).SourceBinding);
        events.Clear();

        fail = true;
        s.Tick();
        Assert.DoesNotContain(events, e => e != "Triggered");
        Assert.Same(right, s.Player.GetState(head).SourceBinding);
        Assert.Equal(new Vector3(2, 0, 0), s.Player.ReadPose(head).Position);
    }

    [Fact]
    public void ATouchContactWhoseStageThrows_GivesItsCanceledSample_AndANewContactAfterwards()
    {
        var finger = EnhancedInputAction.Contact("finger");
        bool fail = false;
        var trigger = new CodeTrigger { Rule = c => fail ? throw new Boom("touch") : c.Sample.IsActuated ? TriggerPhase.Triggered : TriggerPhase.Idle };
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(finger, InputSource.ForTouch(TouchChannel.Contact), trigger)));
        var events = Watch(rig.Player, finger);
        rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = new Vector2(10, 10) });
        rig.Tick(2);
        Assert.Equal(ContactPhase.Stationary, rig.Player.ReadTouch(finger).Phase);
        events.Clear();

        fail = true;
        rig.Tick();
        Assert.Equal(new[] { "Canceled BindingChanged" }, events);
        Assert.Equal(ContactPhase.Canceled, rig.Player.ReadTouch(finger).Phase);
        Assert.False(rig.Player.WasReleased(finger));
        events.Clear();
        rig.Tick();
        Assert.False(rig.Player.GetValue(finger).IsPresent);
        Assert.Empty(events);

        fail = false;
        rig.Tick();
        Assert.Equal(new[] { "Started", "Triggered" }, events);
        Assert.Equal(ContactPhase.Began, rig.Player.ReadTouch(finger).Phase);
        Assert.False(rig.Player.WasPressed(finger), "down all along: not a press");
    }

    // Step 8 (item E), faulted structured input in a fuller scene: a pose action owned by the binding that follows pad 0's
    // aim, another binding following pad 1's, and an independent key action. The owner's stage fails: the pose hands
    // over to the other binding without a break (no Canceled, no new Started), the key action is untouched throughout, and
    // when the failing stage recovers the pose stays with its new owner, again without an event.
    [Fact]
    public void AFailingPoseOwner_HandsOver_WhileAnIndependentKeyAction_GoesOn_AndRecoveryStartsNothing()
    {
        var head = EnhancedInputAction.Pose("head");
        var jump = Make.Action("jump");
        bool fail = false;
        var left = Make.Bind(head, Aim(0), new CodeTrigger { Rule = c => fail ? throw new Boom("left") : c.Sample.IsActuated ? TriggerPhase.Triggered : TriggerPhase.Idle });
        var right = Make.Bind(head, Aim(1));
        using var s = new PoseSetup(Make.Context("game", left, right, Make.Bind(jump, Key.Space)));
        var events = Watch(s.Player, head);
        var jumps = Watch(s.Player, jump);
        s.Tick(2);
        Assert.Equal(new Vector3(1, 0, 0), s.Player.ReadPose(head).Position);
        events.Clear();

        fail = true;
        s.Player.FeedEvent(Rig.KeyEvent(Key.Space, true));
        s.Tick();
        Assert.DoesNotContain(events, e => e != "Triggered");   // handed over without a break: only its steady events
        Assert.Same(right, s.Player.GetState(head).SourceBinding);
        Assert.Equal(new Vector3(2, 0, 0), s.Player.ReadPose(head).Position);
        Assert.Equal(new[] { "Started", "Triggered" }, jumps);
        jumps.Clear();

        fail = false;
        s.Tick(2);
        Assert.DoesNotContain(events, e => e != "Triggered");   // recovery starts nothing and ends nothing
        Assert.Same(right, s.Player.GetState(head).SourceBinding);   // it stays with the binding that has it
        Assert.False(s.Player.WasPressed(head));
        Assert.DoesNotContain(jumps, e => e != "Triggered");   // the held key goes on, only its steady events
        Assert.True(s.Player.IsTriggered(jump));
        s.Player.FeedEvent(Rig.KeyEvent(Key.Space, false));
        s.Tick();
        Assert.Contains("Completed Released", jumps);
    }

    // ------------------------------------------------------------------
    //  The evaluation window after an exception that is not refused (Step 8, W3)
    // ------------------------------------------------------------------

    // Exceptions that are not refused and leave the tick as they were raised: one the runtime cannot go on from, thrown by
    // a project's stage, and a defect of the plugin's own code (a built-in modifier whose curve was freed under it).
    public static TheoryData<string> Unrefused() => new() { "project stage, no stack left", "plugin's own stage" };

    private static (InputModifier Modifier, System.Action Arm, System.Type Thrown) Failing(string kind)
    {
        if (kind == "plugin's own stage")
        {
            var (modifier, curve) = BuiltInThatWillFail();
            return (modifier, () => curve.Dispose(), typeof(System.ObjectDisposedException));
        }
        bool armed = false;
        var code = new CodeModifier { Fields = ValueField.Position, Fn = v => armed ? throw new System.InsufficientExecutionStackException() : v };
        return (code, () => armed = true, typeof(System.InsufficientExecutionStackException));
    }

    // Once such an exception has left Tick, nothing on this thread is inside an evaluation: a stage the game calls
    // directly before any further tick throws to its caller, as InputModifier.Run documents ("Called from code outside an
    // evaluation … an exception reaches the caller"), instead of being refused as if it ran inside one.
    private static void AssertOutsideAnyEvaluation()
    {
        Assert.False(ReentryGuard.InWork, "an evaluation window was left open");
        Assert.False(StageGuard.Evaluating);
        Assert.False(StageGuard.InProjectCode);
        Assert.Equal(0, ReentryGuard.Depth);
        var direct = new CodeModifier { Fn = _ => throw new Boom("called directly") };
        Assert.Throws<Boom>(() => direct.Run(Vector4.One, default));
    }

    [Theory]
    [MemberData(nameof(Unrefused))]
    public void AnUnrefusedException_OutOfABindingsStage_LeavesNoEvaluationWindowOpen(string kind)
    {
        var act = Make.Action("act");
        var (modifier, arm, thrown) = Failing(kind);
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(act, Key.A, modifier)));
        rig.Press(Key.A).Tick();
        arm();
        Assert.Throws(thrown, () => rig.Tick());
        AssertOutsideAnyEvaluation();
    }

    [Theory]
    [MemberData(nameof(Unrefused))]
    public void AnUnrefusedException_OutOfAnActionsOwnStage_LeavesNoEvaluationWindowOpen(string kind)
    {
        var act = Make.Action("act");
        var (modifier, arm, thrown) = Failing(kind);
        act.Modifiers.Add(modifier);
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(act, Key.A)));
        rig.Press(Key.A).Tick();
        arm();
        Assert.Throws(thrown, () => rig.Tick());
        AssertOutsideAnyEvaluation();
    }

    [Fact]
    public void AnUnrefusedException_OutOfAStructuredBindingsStage_LeavesNoEvaluationWindowOpen()
    {
        var head = EnhancedInputAction.Pose("head");
        var (modifier, arm, thrown) = Failing("project stage, no stack left");
        modifier.Field = ValueField.Position;
        using var s = new PoseSetup(Make.Context("game", Make.Bind(head, Aim(0), modifier)));
        s.Tick(2);
        arm();
        Assert.Throws(thrown, () => s.Tick());
        AssertOutsideAnyEvaluation();
    }

    [Fact]
    public void AnUnrefusedException_OutOfAStructuredActionsOwnStage_LeavesNoEvaluationWindowOpen()
    {
        var head = EnhancedInputAction.Pose("head");
        var (modifier, arm, thrown) = Failing("project stage, no stack left");
        modifier.Field = ValueField.Position;
        head.Modifiers.Add(modifier);
        using var s = new PoseSetup(Make.Context("game", Make.Bind(head, Aim(0))));
        s.Tick(2);
        arm();
        Assert.Throws(thrown, () => s.Tick());
        AssertOutsideAnyEvaluation();
    }

    // A user whose tick fails lets the users after it tick (Step 7, D6). The window its evaluation had open must not follow
    // them: a game handler on the next user's Started, outside any evaluation, gets the exception of a stage it calls.
    [Fact]
    public void AUserWhoseTickFailed_LeavesNoEvaluationWindow_ForTheNextUsersHandlers()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        try
        {
            var broken = Make.Action("window_broken");
            var jump = Make.Action("window_jump");
            var (modifier, curve) = BuiltInThatWillFail();
            var first = host.CreateUser(InputRoute.Manual());
            var second = host.CreateUser(InputRoute.Manual());
            first.PushContext(Make.Context("a", Make.Bind(broken, Key.Space, modifier)));
            second.PushContext(Make.Context("b", Make.Bind(jump, Key.Space)));
            var direct = new CodeModifier { Fn = _ => throw new Boom("from the game's handler") };
            bool? inWork = null, reachedTheHandler = null;
            second.On(jump, ActionEvents.Started, _ =>
            {
                inWork = ReentryGuard.InWork;
                try { direct.Run(Vector4.One, default); reachedTheHandler = false; }
                catch (Boom) { reachedTheHandler = true; }
            });
            curve.Dispose();
            first.Feed(Rig.KeyEvent(Key.Space, true));
            second.Feed(Rig.KeyEvent(Key.Space, true));

            Assert.Throws<System.ObjectDisposedException>(() => host.Tick(Rig.Dt));
            Assert.True(second.WasTriggered(jump), "the second user ticked");
            Assert.False(inWork, "the second user's handler ran inside the first user's evaluation window");
            Assert.True(reachedTheHandler, "the stage's exception was refused instead of reaching the handler");
            AssertOutsideAnyEvaluation();
        }
        finally { host.Free(); }
    }

    // The combination that exposed this on Windows, in a fixed order on one thread: each failure that leaves Tick, then the
    // direct call that must still throw (OutsideAnEvaluation_AStagesExceptionReachesTheCode_ThatRanIt).
    [Fact]
    public void TheFailuresThatLeaveTick_ThenADirectCall_InThatOrder()
    {
        ADefectOfThePluginsOwnStage_RunInsideAProjectsStage_StillReachesTheCaller();
        OutsideAnEvaluation_AStagesExceptionReachesTheCode_ThatRanIt();
        AFailureTheRuntimeCannotGoOnFrom_IsNotARefusal();
        OutsideAnEvaluation_AStagesExceptionReachesTheCode_ThatRanIt();
    }
}
