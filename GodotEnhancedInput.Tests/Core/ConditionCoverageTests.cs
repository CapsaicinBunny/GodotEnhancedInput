using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// CND-1 … CND-10, edges: each condition's exact comparisons (inclusive and exclusive ends), what it reads without a user
/// or an action, its words; the combinations' order of asking, empty and null entries, the depth limit; rules' results
/// of every type and the scope's functions for missing actions; the graph helpers on single conditions.
/// </summary>
[Collection("Godot")]
public class ConditionCoverageTests
{
    private const double Quarter = 0.25;   // a tick length that adds up exactly in binary

    // ------------------------------------------------------------------
    //  Without a user, every condition that reads one is false
    // ------------------------------------------------------------------

    public static TheoryData<string> UserConditions => new()
    {
        "held", "triggered", "event", "value", "status", "option", "time", "context", "scheme", "device", "setting", "rule",
    };

    private static InputCondition Build(string which, EnhancedInputAction action) => which switch
    {
        "held" => ActionHeldCondition.Of(action),
        "triggered" => ActionTriggeredCondition.Of(action),
        "event" => ActionEventCondition.Of(action, ActionEvents.Started | ActionEvents.Triggered | ActionEvents.Ongoing | ActionEvents.Completed | ActionEvents.Canceled),
        "value" => new ActionValueCondition { Action = action, Comparison = ValueComparison.Below, Level = 1f },
        "status" => ActionStatusCondition.Of(action, ActionStatus.Valid),
        "option" => new OptionCondition { Action = action, Option = string.Empty },
        "time" => new TimeCondition { Action = action, Measure = TimeMeasure.SinceTriggered, MinSeconds = 0f },
        "context" => new ContextCondition { Context = Make.Context("C") },
        "scheme" => new ControlSchemeCondition { Scheme = "x" },
        "device" => new DeviceCondition { Kind = InputDeviceKind.KeyboardMouse },
        "setting" => new SettingCondition { Setting = "s", Comparison = ValueComparison.Below, Level = 1f },
        "rule" => RuleCondition.Of("true"),
        _ => throw new ArgumentOutOfRangeException(nameof(which)),
    };

    [Theory]
    [MemberData(nameof(UserConditions))]
    public void WithoutAUser_EveryConditionThatReadsOne_IsFalse(string which)
    {
        // Each of these would hold for a user at rest (a value of 0 is ≤ 1, "since triggered ≥ 0 s" holds for one that
        // never fired, a rule "true"…): false here only because there is no user.
        var condition = Build(which, Make.Action("a"));
        condition.Evaluate(new ConditionContext(Make.Action("asking"))).Should().BeFalse();
        condition.Evaluate((InputUser)null).Should().BeFalse();
    }

    [Theory]
    [InlineData("held")]
    [InlineData("triggered")]
    [InlineData("event")]
    [InlineData("value")]
    [InlineData("status")]
    [InlineData("option")]
    [InlineData("time")]
    public void WithoutAnAction_ActionConditions_AreFalse_ReadNothing_AndSaySo(string which)
    {
        using var rig = new Rig();
        rig.Tick();
        var condition = Build(which, null);
        condition.Evaluate(rig.Player).Should().BeFalse("there is no action to ask about (and no action asking)");
        condition.ReadsOtherActions.Should().BeFalse();
        var actions = new List<EnhancedInputAction>();
        condition.CollectActions(actions);
        actions.Should().BeEmpty();
        if (which != "time") condition.Describe().Should().Contain("(no action)");
    }

    // ------------------------------------------------------------------
    //  Value and setting comparisons: the ends
    // ------------------------------------------------------------------

    private static (Rig Rig, EnhancedInputAction Brake) Brake(float level)
    {
        var brake = Make.Action("brake", ActionValueKind.Axis1D);
        var rig = new Rig().Add(Make.Context("C", Make.Bind(brake, Key.B, new ScaleModifier { Scale = new Vector3(level, level, level) })));
        rig.Press(Key.B).Tick();
        return (rig, brake);
    }

    [Theory]
    // value 0.5 against the level 0.5 and the range 0.5…0.75 (all exact in binary)
    [InlineData(ValueComparison.Above, 0.5f, 1f, true)]
    [InlineData(ValueComparison.Above, 0.75f, 1f, false)]
    [InlineData(ValueComparison.Below, 0.5f, 1f, true)]
    [InlineData(ValueComparison.Below, 0.25f, 1f, false)]
    [InlineData(ValueComparison.Between, 0.5f, 0.75f, true)]
    [InlineData(ValueComparison.Between, 0.25f, 0.5f, true)]
    [InlineData(ValueComparison.Between, 0.75f, 1f, false)]
    [InlineData(ValueComparison.Outside, 0.5f, 0.75f, false)]
    [InlineData(ValueComparison.Outside, 0.25f, 0.5f, false)]
    [InlineData(ValueComparison.Outside, 0.75f, 1f, true)]
    [InlineData(ValueComparison.Outside, 0f, 0.25f, true)]
    public void ActionValue_IncludesTheLevels_AndOutsideExcludesThem(ValueComparison comparison, float level, float upper, bool holds)
    {
        var (rig, brake) = Brake(0.5f);
        using var _ = rig;
        new ActionValueCondition { Action = brake, Comparison = comparison, Level = level, UpperLevel = upper }
            .Evaluate(rig.Player).Should().Be(holds);
    }

    [Theory]
    [InlineData(ValueComparison.Above, 0.5f, 1f, true)]
    [InlineData(ValueComparison.Below, 0.5f, 1f, true)]
    [InlineData(ValueComparison.Between, 0.5f, 0.5f, true)]
    [InlineData(ValueComparison.Outside, 0.5f, 0.5f, false)]
    [InlineData(ValueComparison.Outside, 0.75f, 0.25f, true)]   // an upside-down range: everything is outside it
    [InlineData(ValueComparison.Between, 0.75f, 0.25f, false)]  // … and nothing between
    public void Setting_ComparesLikeAValue(ValueComparison comparison, float level, float upper, bool holds)
    {
        using var rig = new Rig();
        rig.Player.Profile.SetSetting("sensitivity", 0.5);
        new SettingCondition { Setting = "sensitivity", Comparison = comparison, Level = level, UpperLevel = upper }
            .Evaluate(rig.Player).Should().Be(holds);
    }

    [Fact]
    public void Setting_NotSet_ReadsAsZero_AndWithoutAName_NeverHolds()
    {
        using var rig = new Rig();
        new SettingCondition { Setting = "missing", Comparison = ValueComparison.Below, Level = 0f }.Evaluate(rig.Player)
            .Should().BeTrue("a setting that is not set reads 0, which is at or below 0");
        new SettingCondition { Setting = "missing" }.Evaluate(rig.Player).Should().BeFalse("a flag that is not set is off");
        new SettingCondition { Setting = string.Empty, Comparison = ValueComparison.Below, Level = 5f }.Evaluate(rig.Player)
            .Should().BeFalse("no setting named");
    }

    [Fact]
    public void Setting_DescribesAFlag_ARange_AndNothing()
    {
        new SettingCondition { Setting = "precision" }.Describe().Should().Be("precision on");
        new SettingCondition { Setting = "precision", Level = 2f }.Describe().Should().Be("precision Above 2");
        new SettingCondition { Setting = "sens", Comparison = ValueComparison.Below, Level = 1.5f }.Describe().Should().Be("sens Below 1.5");
        new SettingCondition().Describe().Should().Be("(no setting)");
    }

    [Fact]
    public void ActionValue_ReadsOneComponent_OrTheLength()
    {
        var move = Make.Action("move", ActionValueKind.Axis2D);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(move, InputSource.ForVirtual("stick"))));
        rig.Player.InjectInput(move, ActionValue.From(ActionValueKind.Axis2D, new Vector3(0.6f, -0.8f, 0f)));
        rig.Tick();

        new ActionValueCondition { Action = move, Level = 0.99f }.Evaluate(rig.Player).Should().BeTrue("the length is 1");
        new ActionValueCondition { Action = move, Component = 0, Level = 0.6f, Comparison = ValueComparison.Between, UpperLevel = 0.61f }
            .Evaluate(rig.Player).Should().BeTrue("x");
        new ActionValueCondition { Action = move, Component = 1, Level = 0f, Comparison = ValueComparison.Below }
            .Evaluate(rig.Player).Should().BeTrue("y is −0.8: components keep their sign");
        new ActionValueCondition { Action = move, Component = 2, Level = 0f, Comparison = ValueComparison.Between, UpperLevel = 0f }
            .Evaluate(rig.Player).Should().BeTrue("z is 0");
        new ActionValueCondition { Action = move, Component = 7, Level = 0.99f }
            .Evaluate(rig.Player).Should().BeTrue("a component out of range reads the length");
    }

    [Fact]
    public void ActionValue_DescribesEachComparison()
    {
        var brake = Make.Action("brake", ActionValueKind.Axis1D);
        new ActionValueCondition { Action = brake, Level = 0.5f }.Describe().Should().Be("brake ≥ 0.5");
        new ActionValueCondition { Action = brake, Comparison = ValueComparison.Below, Level = 0.25f }.Describe().Should().Be("brake ≤ 0.25");
        new ActionValueCondition { Action = brake, Comparison = ValueComparison.Between, Level = 0.1f, UpperLevel = 0.9f }.Describe().Should().Be("brake in 0.1…0.9");
        new ActionValueCondition { Action = brake, Comparison = ValueComparison.Outside, Level = 0.1f, UpperLevel = 0.9f }.Describe().Should().Be("brake outside 0.1…0.9");
        new ActionValueCondition { Action = brake, Component = 1, Level = 0.5f }.Describe().Should().Be("brake.y ≥ 0.5");
        new ActionValueCondition { Action = brake, Component = 3, Level = 0.5f }.Describe().Should().Be("brake.w ≥ 0.5");
        new ActionValueCondition { Action = brake, Component = 4, Level = 0.5f }.Describe().Should().Be("brake ≥ 0.5", "out of range: the length");
    }

    // ------------------------------------------------------------------
    //  Events
    // ------------------------------------------------------------------

    [Fact]
    public void ActionEvent_HoldsOnlyAtTheStepsItsEventsHappen()
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        var started = ActionEventCondition.Of(jump, ActionEvents.Started);
        var triggered = ActionEventCondition.Of(jump);
        var completed = ActionEventCondition.Of(jump, ActionEvents.Completed);
        var startedOrCompleted = ActionEventCondition.Of(jump, ActionEvents.Started | ActionEvents.Completed);
        var none = ActionEventCondition.Of(jump, ActionEvents.None);

        rig.Tick();
        triggered.Evaluate(rig.Player).Should().BeFalse("nothing happened");

        rig.Press(Key.Space).Tick();
        started.Evaluate(rig.Player).Should().BeTrue();
        triggered.Evaluate(rig.Player).Should().BeTrue();
        completed.Evaluate(rig.Player).Should().BeFalse();
        startedOrCompleted.Evaluate(rig.Player).Should().BeTrue();
        none.Evaluate(rig.Player).Should().BeFalse("no event picked never holds");

        rig.Tick();
        started.Evaluate(rig.Player).Should().BeFalse("it started a step ago");
        triggered.Evaluate(rig.Player).Should().BeTrue("held without triggers: triggered at every step");
        startedOrCompleted.Evaluate(rig.Player).Should().BeFalse();

        rig.Release(Key.Space).Tick();
        completed.Evaluate(rig.Player).Should().BeTrue();
        startedOrCompleted.Evaluate(rig.Player).Should().BeTrue();
        triggered.Evaluate(rig.Player).Should().BeFalse();
        none.Evaluate(rig.Player).Should().BeFalse();

        rig.Tick();
        completed.Evaluate(rig.Player).Should().BeFalse("a step later");
    }

    [Fact]
    public void ActionEvent_DescribesItsEventsInOrder()
    {
        var jump = Make.Action("jump");
        ActionEventCondition.Of(jump).Describe().Should().Be("jump triggers");
        ActionEventCondition.Of(jump, ActionEvents.Canceled | ActionEvents.Started | ActionEvents.Ongoing).Describe()
            .Should().Be("jump starts or is ongoing or is canceled");
        ActionEventCondition.Of(jump, ActionEvents.Completed).Describe().Should().Be("jump completes");
        ActionEventCondition.Of(jump, ActionEvents.None).Describe().Should().Be("jump: no event (never)");
        ActionEventCondition.Of(null).Describe().Should().Be("(no action) triggers");
    }

    // ------------------------------------------------------------------
    //  Time
    // ------------------------------------------------------------------

    [Fact]
    public void Time_WithoutAnAction_MeasuresTheActionAsking()
    {
        var aim = Make.Action("aim");
        var other = Make.Action("other");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(aim, Key.Shift)));
        var heldLong = new TimeCondition { MinSeconds = 0.5f };
        rig.Press(Key.Shift).Tick(3, Quarter);

        heldLong.Evaluate(rig.Player, aim).Should().BeTrue("aim, asking, has been held long enough");
        heldLong.Evaluate(rig.Player, other).Should().BeFalse("other, asking, is idle");
        heldLong.Evaluate(rig.Player).Should().BeFalse("nothing asks, and it names no action");
        heldLong.ReadsOtherActions.Should().BeFalse("it reads only the action asking");
        heldLong.Describe().Should().Be("this action held for ≥ 0.5 s");
    }

    [Fact]
    public void Time_Held_CountsFromThePressStep_AndIncludesBothEnds()
    {
        var aim = Make.Action("aim");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(aim, Key.Shift)));
        rig.Press(Key.Shift).Tick(1, Quarter);
        double held = rig.Player.GetState(aim).ElapsedSeconds;

        // Exactly the time held so far: the minimum and the maximum both count it.
        new TimeCondition { Action = aim, MinSeconds = (float)held }.Evaluate(rig.Player).Should().BeTrue("the minimum is included");
        new TimeCondition { Action = aim, MinSeconds = (float)held + 0.01f }.Evaluate(rig.Player).Should().BeFalse();
        new TimeCondition { Action = aim, MinSeconds = 0f, MaxSeconds = (float)held }.Evaluate(rig.Player).Should().BeTrue("the maximum is included");
        if (held > 0.01) new TimeCondition { Action = aim, MinSeconds = 0f, MaxSeconds = (float)held - 0.01f }.Evaluate(rig.Player).Should().BeFalse();

        rig.Tick(1, Quarter);
        rig.Player.GetState(aim).ElapsedSeconds.Should().BeApproximately(held + Quarter, 1e-9, "each step adds its delta");
        new TimeCondition { Action = aim, MinSeconds = 0f, MaxSeconds = (float)held }.Evaluate(rig.Player).Should().BeFalse("past the maximum now");
    }

    [Fact]
    public void Time_Triggered_NeedsTheActionTriggered_HeldNeedsItUnderWay()
    {
        var charge = Make.Action("charge");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(charge, Key.C, new HoldTrigger { HoldSeconds = 0.5f })));
        var underWay = new TimeCondition { Action = charge, MinSeconds = 0f };
        var firing = new TimeCondition { Action = charge, Measure = TimeMeasure.Triggered, MinSeconds = 0f };
        var quick = new TimeCondition { Action = charge, Measure = TimeMeasure.Triggered, MinSeconds = 0f, MaxSeconds = 0.5f };

        rig.Tick();
        underWay.Evaluate(rig.Player).Should().BeFalse("idle never counts, even with no minimum");
        firing.Evaluate(rig.Player).Should().BeFalse();

        rig.Press(Key.C).Tick(1, Quarter);
        rig.Player.GetPhase(charge).Should().Be(TriggerPhase.Ongoing);
        underWay.Evaluate(rig.Player).Should().BeTrue("ongoing is under way");
        firing.Evaluate(rig.Player).Should().BeFalse("ongoing is not triggered, even with no minimum");
        quick.Evaluate(rig.Player).Should().BeFalse("nor within a maximum");

        rig.Tick(2, Quarter);
        rig.Player.GetPhase(charge).Should().Be(TriggerPhase.Triggered);
        firing.Evaluate(rig.Player).Should().BeTrue();
        quick.Evaluate(rig.Player).Should().BeTrue("it has fired for less than 0.5 s");
        new TimeCondition { Action = charge, Measure = TimeMeasure.Triggered, MinSeconds = 0.6f }.Evaluate(rig.Player)
            .Should().BeFalse("it has fired for less than the whole time held");
        new TimeCondition { Action = charge, MinSeconds = 0.6f }.Evaluate(rig.Player).Should().BeTrue("held 0.75 s");

        rig.Release(Key.C).Tick(1, Quarter);
        underWay.Evaluate(rig.Player).Should().BeFalse();
        firing.Evaluate(rig.Player).Should().BeFalse();
    }

    [Fact]
    public void Time_SinceTriggered_HoldsForeverForAnActionThatNeverFired_UnlessCapped()
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        rig.Tick();
        new TimeCondition { Action = jump, Measure = TimeMeasure.SinceTriggered, MinSeconds = 100f }.Evaluate(rig.Player)
            .Should().BeTrue("never fired: it has been forever");
        new TimeCondition { Action = jump, Measure = TimeMeasure.SinceTriggered, MinSeconds = 0f, MaxSeconds = 100f }.Evaluate(rig.Player)
            .Should().BeFalse("forever is past any maximum");

        // It fires at the start of the press step: three quarter steps have passed since, two of them idle.
        rig.Press(Key.Space).Tick(1, Quarter).Release(Key.Space).Tick(2, Quarter);
        new TimeCondition { Action = jump, Measure = TimeMeasure.SinceTriggered, MinSeconds = 0.75f, MaxSeconds = 0.75f }.Evaluate(rig.Player)
            .Should().BeTrue("both ends are included, and it holds while idle (unlike Held)");
        new TimeCondition { Action = jump, Measure = TimeMeasure.SinceTriggered, MinSeconds = 0.8f }.Evaluate(rig.Player).Should().BeFalse();
        new TimeCondition { Action = jump, Measure = TimeMeasure.SinceTriggered, MinSeconds = 0f, MaxSeconds = 0.7f }.Evaluate(rig.Player).Should().BeFalse();
    }

    [Fact]
    public void Time_DescribesEachMeasure()
    {
        var aim = Make.Action("aim");
        new TimeCondition { Action = aim, MinSeconds = 0.5f }.Describe().Should().Be("aim held for ≥ 0.5 s");
        new TimeCondition { Action = aim, Measure = TimeMeasure.Triggered, MinSeconds = 0.25f, MaxSeconds = 1f }.Describe().Should().Be("aim triggered for 0.25…1 s");
        new TimeCondition { Action = aim, Measure = TimeMeasure.SinceTriggered, MinSeconds = 0f, MaxSeconds = 0.5f }.Describe().Should().Be("aim started firing 0…0.5 s ago");
    }

    // ------------------------------------------------------------------
    //  Player conditions: context, scheme, device, option
    // ------------------------------------------------------------------

    [Fact]
    public void Context_TheResourceWinsOverTheId_AndAnUnknownIdNeverHolds()
    {
        var active = Make.Context("Active");
        var inactive = Make.Context("Inactive");
        using var rig = new Rig().Add(active);

        new ContextCondition { Context = inactive, ContextId = "Active" }.Evaluate(rig.Player)
            .Should().BeFalse("the resource is set, so the id is not asked");
        new ContextCondition { ContextId = "Active" }.Evaluate(rig.Player).Should().BeTrue();
        new ContextCondition { ContextId = "Nowhere" }.Evaluate(rig.Player).Should().BeFalse();
        new ContextCondition().Evaluate(rig.Player).Should().BeFalse("neither is set");

        rig.Player.ForceRemoveContext(active);
        rig.Tick();
        new ContextCondition { Context = active }.Evaluate(rig.Player).Should().BeFalse("removed");

        new ContextCondition { Context = inactive, ContextId = "x" }.Describe().Should().Be("Inactive active");
        new ContextCondition { ContextId = "vehicle" }.Describe().Should().Be("vehicle active");
        new ContextCondition().Describe().Should().Be("(no context) active");
    }

    [Fact]
    public void Scheme_MatchesTheModesIdOrName_AndNothingWithoutOne()
    {
        using var rig = new Rig();
        var mode = InputControlScheme.Create("Gamepad", DeviceKinds.Joypad, new[] { "pad" });
        mode.Id = "gamepad";
        rig.Player.ActiveMode = mode;

        new ControlSchemeCondition { Scheme = "gamepad" }.Evaluate(rig.Player).Should().BeTrue("by id");
        new ControlSchemeCondition { Scheme = "Gamepad" }.Evaluate(rig.Player).Should().BeTrue("by name");
        new ControlSchemeCondition { Scheme = "GAMEPAD" }.Evaluate(rig.Player).Should().BeFalse("ids and names are matched exactly");
        new ControlSchemeCondition().Evaluate(rig.Player).Should().BeFalse("no scheme named");
        new ControlSchemeCondition().Describe().Should().Be("scheme (none)");
        new ControlSchemeCondition { Scheme = "gamepad" }.Describe().Should().Be("scheme gamepad");
    }

    [Fact]
    public void Device_DescribesTheKindOrTheFamily_AndAFamilyNeedsADevice()
    {
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(Make.Action("a"), Key.A)));
        rig.Press(Key.A).Tick();
        new DeviceCondition { Kind = InputDeviceKind.KeyboardMouse, Family = ControllerFamily.PlayStation5 }.Evaluate(rig.Player)
            .Should().BeFalse("the keyboard is no PlayStation controller");
        new DeviceCondition { Kind = InputDeviceKind.KeyboardMouse }.Describe().Should().Be("KeyboardMouse in use");
        new DeviceCondition { Family = ControllerFamily.XboxSeries }.Describe().Should().Be("XboxSeries in use");
    }

    [Fact]
    public void Option_DescribesItself_AndAnEmptyOptionMatchesNoneSelected()
    {
        var mode = EnhancedInputAction.Enum("fire_mode", "single", "burst");
        new OptionCondition { Action = mode, Option = "burst" }.Describe().Should().Be("fire_mode is burst");
        new OptionCondition { Action = mode }.Describe().Should().Be("fire_mode is (no option)");
        new OptionCondition { Action = mode }.ReadsOtherActions.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    //  Status
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(ActionStatus.Present, "present")]
    [InlineData(ActionStatus.Valid, "valid")]
    [InlineData(ActionStatus.Actuated, "actuated")]
    [InlineData(ActionStatus.Tracked, "tracked")]
    [InlineData(ActionStatus.PositionTracked, "position tracked")]
    [InlineData(ActionStatus.RotationTracked, "rotation tracked")]
    [InlineData(ActionStatus.VelocityTracked, "velocity tracked")]
    [InlineData(ActionStatus.Hovering, "hovering")]
    [InlineData(ActionStatus.Eraser, "erasing")]
    [InlineData(ActionStatus.Latched, "latched")]
    [InlineData(ActionStatus.JointTracked, "joint (none) tracked")]
    public void Status_HasWordsForEveryStatus(ActionStatus status, string words)
    {
        ActionStatusCondition.Of(Make.Action("x"), status).StatusWords.Should().Be(words);
        ActionStatusCondition.Of(Make.Action("x"), status).Describe().Should().Be($"x {words}");
    }

    [Fact]
    public void Status_ParsesNamesAsRulesSpellThem_AndNothingElse()
    {
        ActionStatusCondition.TryParse("Position_Tracked", out var status).Should().BeTrue();
        status.Should().Be(ActionStatus.PositionTracked);
        ActionStatusCondition.TryParse("jointtracked", out status).Should().BeTrue();
        status.Should().Be(ActionStatus.JointTracked);
        ActionStatusCondition.TryParse(null, out _).Should().BeFalse();
        ActionStatusCondition.TryParse(string.Empty, out _).Should().BeFalse();
        ActionStatusCondition.TryParse("-1", out _).Should().BeFalse("a number that is no status");
        ActionStatusCondition.TryParse("flying", out _).Should().BeFalse();
    }

    [Fact]
    public void Status_OnNumbers_PresentAndActuatedMeanNotZero_TheRestNeverHold()
    {
        var zero = ActionValue.From(ActionValueKind.Axis1D, new Vector3(0f, 0f, 0f));
        var some = ActionValue.From(ActionValueKind.Axis1D, new Vector3(0.3f, 0f, 0f));
        ActionStatusCondition.Holds(some, ActionStatus.Present).Should().BeTrue();
        ActionStatusCondition.Holds(some, ActionStatus.Actuated).Should().BeTrue();
        ActionStatusCondition.Holds(zero, ActionStatus.Actuated).Should().BeFalse();
        foreach (var status in new[] { ActionStatus.Tracked, ActionStatus.PositionTracked, ActionStatus.Hovering, ActionStatus.Eraser, ActionStatus.Latched })
            ActionStatusCondition.Holds(some, status).Should().BeFalse(status.ToString());
        ActionStatusCondition.Holds(some, ActionStatus.JointTracked, "wrist").Should().BeFalse("not a skeleton");
        ActionStatusCondition.Holds(some, (ActionStatus)999).Should().BeFalse("no such status");
    }

    [Theory]
    [InlineData(ActionStatus.Tracked, ActionValueKind.Pose2D, true)]
    [InlineData(ActionStatus.Tracked, ActionValueKind.Skeleton, true)]
    [InlineData(ActionStatus.Tracked, ActionValueKind.Axis2D, false)]
    [InlineData(ActionStatus.PositionTracked, ActionValueKind.Skeleton, false)]
    [InlineData(ActionStatus.VelocityTracked, ActionValueKind.TouchContact, true)]
    [InlineData(ActionStatus.VelocityTracked, ActionValueKind.PenSample, false)]
    [InlineData(ActionStatus.Eraser, ActionValueKind.PenSample, true)]
    [InlineData(ActionStatus.Latched, ActionValueKind.Enum, true)]
    [InlineData(ActionStatus.Latched, ActionValueKind.Digital, false)]
    [InlineData(ActionStatus.Valid, ActionValueKind.Ray3D, true)]
    [InlineData(ActionStatus.JointTracked, ActionValueKind.Pose3D, false)]
    public void Status_AppliesToTheKindsThatCarryIt(ActionStatus status, ActionValueKind kind, bool applies)
        => ActionStatusCondition.AppliesTo(status, kind).Should().Be(applies);

    // ------------------------------------------------------------------
    //  All of, Any of, Not
    // ------------------------------------------------------------------

    private static PredicateCondition Counted(bool result, List<string> log, string name)
        => PredicateCondition.Of(_ => { log.Add(name); return result; }, name);

    [Fact]
    public void AllOf_AsksInOrder_AndStopsAtTheFirstFalse()
    {
        using var rig = new Rig();
        var log = new List<string>();
        AllOfCondition.Of(Counted(true, log, "a"), Counted(false, log, "b"), Counted(true, log, "c")).Evaluate(rig.Player).Should().BeFalse();
        log.Should().Equal("a", "b");
        log.Clear();
        AllOfCondition.Of(Counted(true, log, "a"), Counted(true, log, "b")).Evaluate(rig.Player).Should().BeTrue();
        log.Should().Equal("a", "b");
    }

    [Fact]
    public void AnyOf_AsksInOrder_AndStopsAtTheFirstTrue()
    {
        using var rig = new Rig();
        var log = new List<string>();
        AnyOfCondition.Of(Counted(false, log, "a"), Counted(true, log, "b"), Counted(true, log, "c")).Evaluate(rig.Player).Should().BeTrue();
        log.Should().Equal("a", "b");
        log.Clear();
        AnyOfCondition.Of(Counted(false, log, "a"), Counted(false, log, "b")).Evaluate(rig.Player).Should().BeFalse();
        log.Should().Equal("a", "b");
    }

    [Fact]
    public void EmptySlots_AreSkipped_AndAListOfOnlyEmptySlotsNeverHolds()
    {
        using var rig = new Rig();
        var yes = PredicateCondition.Of(_ => true, "yes");
        var no = PredicateCondition.Of(_ => false, "no");

        var allWithGap = new AllOfCondition();
        allWithGap.Conditions.Add(null);
        allWithGap.Conditions.Add(yes);
        allWithGap.Evaluate(rig.Player).Should().BeTrue("the empty slot is skipped, and yes holds");

        var allEmpty = new AllOfCondition();
        allEmpty.Conditions.Add(null);
        allEmpty.Evaluate(rig.Player).Should().BeFalse("nothing in it holds, like an empty list");

        var anyWithGap = new AnyOfCondition();
        anyWithGap.Conditions.Add(null);
        anyWithGap.Conditions.Add(no);
        anyWithGap.Evaluate(rig.Player).Should().BeFalse();
        anyWithGap.Conditions.Add(yes);
        anyWithGap.Evaluate(rig.Player).Should().BeTrue();

        allWithGap.Describe().Should().Be("all of (yes)", "empty slots are left out");
        new AllOfCondition().Describe().Should().Be("all of ()");
        AnyOfCondition.Of(yes, no).Describe().Should().Be("any of (yes, no)");
        NotCondition.Of(yes).Describe().Should().Be("not yes");
        new NotCondition().Describe().Should().Be("not (nothing)");
    }

    [Fact]
    public void Composites_ListTheirChildren_InOrder_EmptySlotsIncluded()
    {
        var a = PredicateCondition.Of(_ => true);
        var b = PredicateCondition.Of(_ => true);
        var all = AllOfCondition.Of(a, null, b);
        var children = new List<InputCondition>();
        all.CollectConditions(children);
        children.Should().Equal(a, null, b);

        children.Clear();
        NotCondition.Of(a).CollectConditions(children);
        children.Should().Equal(a);
        children.Clear();
        new NotCondition().CollectConditions(children);
        children.Should().BeEmpty();
        ActionHeldCondition.Of(Make.Action("x")).CollectConditions(children);
        children.Should().BeEmpty("a leaf holds none");

        // A null list (set in code) is not walked.
        var nulled = new AllOfCondition { Conditions = null };
        nulled.CollectConditions(children);
        children.Should().BeEmpty();
        nulled.ReadsOtherActions.Should().BeFalse();
        nulled.Describe().Should().Be("all of ()");
        using var rig = new Rig();
        nulled.Evaluate(rig.Player).Should().BeFalse("a null list holds nothing, like an empty one");
        var nulledAny = new AnyOfCondition { Conditions = null };
        nulledAny.Evaluate(rig.Player).Should().BeFalse();
        nulledAny.Describe().Should().Be("any of ()");
    }

    [Fact]
    public void Not_AroundItself_NeverHolds_InsteadOfTurningTheCycleTrue()
    {
        using var rig = new Rig();
        var not = new NotCondition();
        not.Condition = not;
        not.Evaluate(rig.Player).Should().BeFalse("a condition inside itself never holds, also under a Not");
        not.Describe().Should().Be("not not (…)");
        ConditionGraph.FindCycle(not).Should().Equal(not, not);
        ConditionGraph.WouldCycle(not, not).Should().BeTrue();

        // Asking it left nothing behind: a plain condition asked next is answered as usual.
        NotCondition.Of(PredicateCondition.Of(_ => false)).Evaluate(rig.Player).Should().BeTrue();
    }

    private static InputCondition Nested(int depth, InputCondition inner)
    {
        var condition = inner;
        for (int i = 0; i < depth; i++) condition = AllOfCondition.Of(condition);
        return condition;
    }

    [Fact]
    public void Nesting_UpToTheLimit_Answers_DeeperNeverHolds()
    {
        using var rig = new Rig();
        var yes = PredicateCondition.Of(_ => true, "yes");
        Nested(ConditionGuard.MaxDepth, yes).Evaluate(rig.Player).Should().BeTrue("64 levels are within the limit");
        Nested(ConditionGuard.MaxDepth + 1, yes).Evaluate(rig.Player).Should().BeFalse("deeper is treated as a cycle: the whole ask fails");
        NotCondition.Of(Nested(ConditionGuard.MaxDepth, yes)).Evaluate(rig.Player)
            .Should().BeFalse("the Not is one level more, so the walk goes too deep: the Not must not turn that failure into true");
        NotCondition.Of(Nested(ConditionGuard.MaxDepth - 1, PredicateCondition.Of(_ => false))).Evaluate(rig.Player)
            .Should().BeTrue("64 levels with the Not: within the limit");

        // The failed walk left no state behind.
        Nested(3, yes).Evaluate(rig.Player).Should().BeTrue();
        Nested(ConditionGuard.MaxDepth + 1, yes).Describe().Should().Contain("…");
    }

    // ------------------------------------------------------------------
    //  Predicate
    // ------------------------------------------------------------------

    [Fact]
    public void Predicate_TheFunctionWinsOverTheCallable_AndIsAskedWithoutAUserToo()
    {
        bool callableAsked = false;
        var predicate = new PredicateCondition
        {
            Evaluator = c => c.User == null,
            Callable = Callable.From((RuleScope _) => { callableAsked = true; return false; }),
        };
        predicate.Evaluate(new ConditionContext((EnhancedInputAction)null)).Should().BeTrue("the function decides, and it is asked even without a user");
        callableAsked.Should().BeFalse();
        predicate.Describe().Should().Be("code decides");
    }

    [Fact]
    public void Predicate_SaysWhetherItReadsActions()
    {
        PredicateCondition.Of(_ => true).ReadsOtherActions.Should().BeTrue("on by default: what code reads cannot be known");
        new PredicateCondition { MayReadActions = false }.ReadsOtherActions.Should().BeFalse();
    }

    // ------------------------------------------------------------------
    //  Rules
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("0", false)]
    [InlineData("-3", true)]
    [InlineData("0.0", false)]
    [InlineData("0.25", true)]
    [InlineData("\"yes\"", false)]
    [InlineData("null", false)]
    [InlineData("Vector2(1, 1)", false)]
    public void Rule_HoldsForTrue_OrANumberNotZero_AndNothingElse(string rule, bool holds)
    {
        using var rig = new Rig();
        RuleCondition.Of(rule).Evaluate(rig.Player).Should().Be(holds);
    }

    [Fact]
    public void Rule_Empty_IsAnError_AndChangingItReparses()
    {
        var rule = RuleCondition.Of(null);
        rule.Rule.Should().BeEmpty("null is kept as empty");
        rule.Error.Should().Be("The rule is empty.");
        rule.Describe().Should().Be("(empty rule)");
        rule.ActionNames.Should().BeEmpty();

        rule.Rule = "held(\"a\") and and";
        rule.Error.Should().NotBeNullOrEmpty();
        rule.Rule = "held(\"a\")  \n  and   held(\"b\") and held(\"a\")";
        rule.Error.Should().BeNull("a new rule is parsed again");
        rule.ActionNames.Should().Equal(new[] { "a", "b" }, "each name once, in order");
        rule.Describe().Should().Be("held(\"a\") and held(\"b\") and held(\"a\")", "whitespace runs fold to one space");
    }

    [Fact]
    public void RuleScope_AnActionItDoesNotKnow_ReadsAsNothing()
    {
        using var rig = new Rig();
        rig.Tick();
        foreach (var (rule, holds) in new[]
        {
            ("held(\"ghost\")", false),
            ("triggered(\"ghost\")", false),
            ("value(\"ghost\") == 0", true),
            ("axis(\"ghost\", 0) == 0", true),
            ("option(\"ghost\") == \"\"", true),
            ("held_for(\"ghost\") == 0", true),
            ("triggered_for(\"ghost\") == 0", true),
            ("since_triggered(\"ghost\") > 1000000000", true),
            ("has(\"ghost\", \"present\")", false),
            ("field(\"ghost\", \"position\") == 0", true),
            ("joint_tracked(\"ghost\", \"wrist\")", false),
            ("context(\"ghost\")", false),
        })
            RuleCondition.Of(rule).Evaluate(rig.Player).Should().Be(holds, rule);
    }

    [Fact]
    public void RuleScope_BadArguments_ReadAsNothing()
    {
        var stick = Make.Action("stick", ActionValueKind.Axis2D);
        var pen = Make.Action("pen", ActionValueKind.PenSample);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(stick, InputSource.ForVirtual("s")), Make.Bind(pen, InputSource.ForVirtual("p"))));
        rig.Player.InjectInput(stick, ActionValue.From(ActionValueKind.Axis2D, new Vector3(0.5f, 0.5f, 0f)));
        rig.Player.InjectInput(pen, ActionValue.FromPen(new PenSample { InContact = true, Pressure = 0.8f }));
        rig.Tick();

        RuleCondition.Of("axis(\"stick\", 1) == 0.5").Evaluate(rig.Player).Should().BeTrue("a good index reads");
        RuleCondition.Of("axis(\"stick\", 4) == 0 and axis(\"stick\", -1) == 0").Evaluate(rig.Player).Should().BeTrue("an index out of range reads 0");
        RuleCondition.Of("field(\"pen\", \"no_such_field\") == 0").Evaluate(rig.Player).Should().BeTrue();
        RuleCondition.Of("field_axis(\"pen\", \"pressure\", 0) > 0.75").Evaluate(rig.Player).Should().BeTrue();
        RuleCondition.Of("field_axis(\"pen\", \"pressure\", 4) == 0").Evaluate(rig.Player).Should().BeTrue();
        RuleCondition.Of("has(\"pen\", \"joint_tracked\")").Evaluate(rig.Player).Should().BeFalse("has() refuses the joint status: it needs a joint");
    }

    [Fact]
    public void RuleScope_ReadsTimesTheFamilyTheOptionAndTheUser()
    {
        var mode = EnhancedInputAction.Enum("fire_mode", "single", "burst");
        mode.Selection = EnumSelection.Latch;
        var charge = Make.Action("charge");
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(mode, Key.Key2).Selects("burst"),
            Make.Bind(charge, Key.C)));
        rig.Press(Key.Key2).Press(Key.C).Tick(3, Quarter);

        RuleCondition.Of("option(\"fire_mode\") == \"burst\"").Evaluate(rig.Player).Should().BeTrue();
        RuleCondition.Of("triggered_for(\"charge\") > 0 and triggered_for(\"charge\") <= held_for(\"charge\")").Evaluate(rig.Player).Should().BeTrue();
        RuleCondition.Of($"abs(time() - {rig.Player.InputTime}) < 0.000001").Evaluate(rig.Player).Should().BeTrue("the user's input time");
        RuleCondition.Of("family() == \"Unknown\"").Evaluate(rig.Player).Should().BeTrue("no controller in use");
        RuleCondition.Of("user() == null").Evaluate(rig.Player).Should().BeTrue("a bare runtime has no user");
    }

    // ------------------------------------------------------------------
    //  The graph helpers
    // ------------------------------------------------------------------

    [Fact]
    public void Graph_OnLeaves_AndNamedConditions()
    {
        var leaf = ActionHeldCondition.Of(Make.Action("x"));
        ConditionGraph.FindCycle(leaf).Should().BeNull();
        ConditionGraph.Contains(leaf, leaf).Should().BeTrue("a condition is in itself, for containment");
        ConditionGraph.Contains(leaf, NotCondition.Of(leaf)).Should().BeFalse();
        ConditionGraph.WouldCycle(AllOfCondition.Of(leaf), leaf).Should().BeFalse("putting a leaf in again is sharing it");

        var named = new AllOfCondition { ResourceName = "Aiming" };
        var not = NotCondition.Of(named);
        named.Conditions.Add(not);
        ConditionGraph.Describe(ConditionGraph.FindCycle(named)).Should().Be("Aiming → Not → Aiming", "a named condition by its name");
    }
}
