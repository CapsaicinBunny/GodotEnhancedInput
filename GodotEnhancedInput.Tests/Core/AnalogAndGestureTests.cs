using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// GES-1 … GES-9: analog input and gestures — rates and shapes of changing values, where a tap lands, how fast a release
/// was, dwelling, noisy analog presses, single versus double taps, steering rates and flicks.
/// </summary>
[Collection("Godot")]
public class AnalogAndGestureTests
{
    private static TriggerPhase[] Run(InputTrigger trigger, double dt, params float[] values)
    {
        var memory = new TriggerMemory();
        return values.Select(v => trigger.Evaluate(new TriggerContext(new Vector3(v, 0, 0), ActionValueKind.Axis1D, dt, null, memory))).ToArray();
    }

    private static TriggerPhase[] Run(InputTrigger trigger, double dt, params Vector2[] values)
    {
        var memory = new TriggerMemory();
        return values.Select(v => trigger.Evaluate(new TriggerContext(new Vector3(v.X, v.Y, 0), ActionValueKind.Axis2D, dt, null, memory))).ToArray();
    }

    private static InputEventScreenTouch Touch(int finger, bool down, Vector2 at) => new() { Index = finger, Pressed = down, Position = at };

    // ------------------------------------------------------------------
    //  GES-1: Differentiate per second keeps its unit at input events
    // ------------------------------------------------------------------

    [Fact]
    public void DifferentiatePerSecond_DividesAQueuedChange_ByTheTimeItTook()
    {
        var speed = Make.Action("speed", ActionValueKind.Axis1D);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(speed, InputSource.ForVirtual("pos"), new DifferentiateModifier { PerSecond = true })));
        rig.Player.SetVirtualControl("pos", 0f);
        rig.Tick(1, 0.02);   // the baseline
        rig.Player.GetValue(speed).AsFloat().Should().Be(0f);

        rig.Player.SetVirtualControl("pos", 0.5f);
        rig.Tick(1, 0.02);
        rig.Player.GetValue(speed).AsFloat().Should().BeApproximately(25f, 1e-3f, "0.5 in 20 ms is 25 per second, not 0.5");

        rig.Player.SetVirtualControl("pos", 0.7f);
        rig.Player.SetVirtualControl("pos", 1f);
        rig.Tick(1, 0.02);
        rig.Player.GetValue(speed).AsFloat().Should().BeApproximately(25f, 1e-3f, "two changes in one interval each count once");

        rig.Tick(1, 0.02);
        rig.Player.GetValue(speed).AsFloat().Should().BeApproximately(0f, 1e-4f, "no movement: no speed");
    }

    // ------------------------------------------------------------------
    //  GES-2: a radial curve keeps a 4D vector's direction
    // ------------------------------------------------------------------

    [Fact]
    public void ARadialCurve_ShapesTheWholeLength_OfAFourAxisValue()
    {
        var curve = new CurveModifier { Shape = CurveShape.Exponent, Radial = true, Exponent = new Vector3(2, 2, 2) };
        Vector4 On(ActionValueKind kind, Vector4 v) => curve.Run(v, new ModifierContext(kind, Rig.Dt, null, new ModifierMemory()));

        var shaped = On(ActionValueKind.Axis4D, new Vector4(0.5f, 0, 0, 0.5f));
        shaped.X.Should().BeApproximately(0.35355f, 1e-4f);
        shaped.W.Should().BeApproximately(0.35355f, 1e-4f, "W is shaped with the rest: the direction stays");
        On(ActionValueKind.Axis4D, new Vector4(0, 0, 0, 0.5f)).W.Should().BeApproximately(0.25f, 1e-5f);
        On(ActionValueKind.Axis4D, Vector4.Zero).Should().Be(Vector4.Zero);
        var stick = On(ActionValueKind.Axis2D, new Vector4(0.5f, 0.5f, 0, 0));
        stick.X.Should().BeApproximately(0.35355f, 1e-4f);
        stick.Y.Should().BeApproximately(0.35355f, 1e-4f);
    }

    // ------------------------------------------------------------------
    //  GES-3: a tap's distance is measured at the pointer that made it
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(9f, true)]
    [InlineData(11f, false)]
    public void ADoubleTapOnTouch_IsMeasuredAtTheFinger_NotTheMouse(float apart, bool counts)
    {
        var open = Make.Action("open");
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(open, InputSource.ForTouch(TouchChannel.Pressed, 0), new TapTrigger { Taps = 2, MaxDistance = 10f })));
        rig.Player.FeedEvent(Touch(0, true, new Vector2(100, 100)));
        rig.Tick();
        rig.Player.FeedEvent(Touch(0, false, new Vector2(100, 100)));
        rig.Tick();
        rig.Player.FeedEvent(Touch(0, true, new Vector2(100 + apart, 100)));
        rig.Tick();
        rig.Player.FeedEvent(Touch(0, false, new Vector2(100 + apart, 100)));
        rig.Tick();
        rig.Player.WasTriggered(open).Should().Be(counts, $"{apart} px apart with a 10 px limit (the mouse never moved)");
    }

    [Fact]
    public void ATapOnAnyFinger_UsesTheFingerThatPressed_AndNoLimitMeansAnywhere()
    {
        var open = Make.Action("open");
        var near = new TapTrigger { Taps = 2, MaxDistance = 10f };
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(open, InputSource.ForTouch(TouchChannel.Pressed), near)));
        void TapAt(int finger, Vector2 at)
        {
            rig.Player.FeedEvent(Touch(finger, true, at));
            rig.Tick();
            rig.Player.FeedEvent(Touch(finger, false, at));
            rig.Tick();
        }
        TapAt(2, new Vector2(300, 300));
        TapAt(2, new Vector2(800, 300));
        rig.Player.WasTriggered(open).Should().BeFalse("500 px apart");
        rig.Tick(30);
        TapAt(1, new Vector2(50, 50));
        TapAt(1, new Vector2(55, 50));
        rig.Player.WasTriggered(open).Should().BeTrue();

        rig.Tick(30);
        near.MaxDistance = 0f;
        TapAt(0, new Vector2(10, 10));
        TapAt(0, new Vector2(510, 10));
        rig.Player.WasTriggered(open).Should().BeTrue("0: anywhere");
    }

    [Theory]
    [InlineData(9f, true)]
    [InlineData(11f, false)]
    public void ADoubleClick_StillUsesTheMouse(float apart, bool counts)
    {
        var open = Make.Action("open");
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(open, InputSource.ForMouseButton(MouseButton.Left), new TapTrigger { Taps = 2, MaxDistance = 10f })));
        void ClickAt(Vector2 at)
        {
            rig.Player.FeedEvent(new InputEventMouseMotion { Position = at });
            rig.Player.FeedEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = at });
            rig.Tick();
            rig.Player.FeedEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = at });
            rig.Tick();
        }
        ClickAt(new Vector2(100, 100));
        ClickAt(new Vector2(100 + apart, 100));
        rig.Player.WasTriggered(open).Should().Be(counts);
    }

    // ------------------------------------------------------------------
    //  GES-4: release velocity does not depend on the input rate
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(60, 0.3, true)]
    [InlineData(240, 0.3, true)]
    [InlineData(60, 0.6, false)]
    [InlineData(240, 0.6, false)]
    public void AFastMoveInsideTheWindow_CountsAtAnyRate(int samplesPerSecond, double pause, bool fires)
    {
        var flingAction = Make.Action("fling", ActionValueKind.Axis1D);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(flingAction, InputSource.ForVirtual("s"),
            new ReleaseVelocityTrigger { MinSpeed = 4f, WindowSeconds = 0.5f })));
        double dt = 1.0 / samplesPerSecond;
        rig.Player.SetVirtualControl("s", 0.6f);
        rig.Tick(1, dt);
        int moveSteps = (int)Math.Round(0.05 / dt);
        for (int i = 1; i <= moveSteps; i++)
        {
            rig.Player.SetVirtualControl("s", 0.6f + 0.4f * i / moveSteps);   // 8 per second
            rig.Tick(1, dt);
        }
        rig.Tick((int)Math.Round(pause / dt), dt);
        rig.Player.SetVirtualControl("s", 0f);
        rig.Tick(1, dt);
        rig.Player.WasTriggered(flingAction).Should().Be(fires, $"at {samplesPerSecond} samples/s, after a {pause} s pause");
    }

    // ------------------------------------------------------------------
    //  GES-5: dwell at the origin when the sample says it is there
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void ATouchHeldStill_Dwells_EvenAtTheOrigin(float at)
    {
        var select = Make.Action("select", ActionValueKind.TouchContact);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(select, InputSource.ForTouch(TouchChannel.Contact, 0),
            new DwellTrigger { Radius = 5f, DwellSeconds = 0.3f })));
        rig.Player.FeedEvent(Touch(0, true, new Vector2(at, at)));
        bool fired = false;
        for (int i = 0; i < 30; i++) { rig.Tick(); fired |= rig.Player.WasTriggered(select); }
        fired.Should().BeTrue($"a finger down at ({at}, {at}) is there");

        rig.Player.FeedEvent(Touch(0, false, new Vector2(at, at)));
        rig.Tick();
        rig.Player.FeedEvent(Touch(0, true, new Vector2(at, at)));
        rig.Tick(5);
        rig.Player.IsTriggered(select).Should().BeFalse("lifting the finger started the dwell over");
    }

    // ------------------------------------------------------------------
    //  GES-6: separate press and release thresholds
    // ------------------------------------------------------------------

    [Fact]
    public void AReleaseThreshold_KeepsANoisyAnalogInputPressed()
    {
        static int Fires(InputTrigger trigger) => Run(trigger, Rig.Dt, 0f, 0.6f, 0.49f, 0.51f, 0.48f, 0.6f, 0f).Count(p => p == TriggerPhase.Triggered);
        Fires(new PressedTrigger()).Should().Be(3, "one threshold: every crossing of 0.5 is a new press");
        Fires(new PressedTrigger { ActuationThreshold = 0.55f, ReleaseThreshold = 0.45f }).Should().Be(1);

        // A hold keeps its progress through the noise; a tap ends on the lower crossing.
        var hold = new HoldTrigger { HoldSeconds = 0.1f, OneShot = true, ActuationThreshold = 0.55f, ReleaseThreshold = 0.45f };
        Run(hold, 0.04, 0.6f, 0.5f, 0.6f, 0.5f).Should().Contain(TriggerPhase.Triggered);
        var tap = new TapTrigger { TapSeconds = 0.5f, ActuationThreshold = 0.55f, ReleaseThreshold = 0.45f };
        Run(tap, Rig.Dt, 0.6f, 0.5f, 0.4f).Should().Equal(TriggerPhase.Ongoing, TriggerPhase.Ongoing, TriggerPhase.Triggered);
        new PressedTrigger().ReleaseThreshold.Should().Be(0f, "omitted, it releases where it presses");
    }

    // ------------------------------------------------------------------
    //  GES-7: an exclusive single tap never fires with a double tap
    // ------------------------------------------------------------------

    private static (Rig Rig, EnhancedInputAction Select, EnhancedInputAction Open, EnhancedInputMappingContext Context) TapPair()
    {
        var select = Make.Action("select");
        var open = Make.Action("open");
        var context = Make.Context("C",
            Make.Bind(select, Key.Space, new TapTrigger { Exclusive = true, GapSeconds = 0.25f }),
            Make.Bind(open, Key.Space, new TapTrigger { Taps = 2, GapSeconds = 0.25f }));
        return (new Rig().Add(context), select, open, context);
    }

    private static (int Select, int Open) Count(Rig rig, EnhancedInputAction select, EnhancedInputAction open, int ticks, Action<int> atTick = null)
    {
        int s = 0, o = 0;
        for (int i = 0; i < ticks; i++)
        {
            atTick?.Invoke(i);
            rig.Tick();
            if (rig.Player.WasTriggered(select)) s++;
            if (rig.Player.WasTriggered(open)) o++;
        }
        return (s, o);
    }

    [Fact]
    public void OneTap_Selects_AfterTheWindow_AndTwoTaps_OnlyOpen()
    {
        var (rig, select, open, _) = TapPair();
        using (rig)
        {
            bool early = false;
            var one = Count(rig, select, open, 40, i =>
            {
                if (i == 0) rig.Press(Key.Space);
                if (i == 3) rig.Release(Key.Space);
                if (i == 8) early = rig.Player.GetState(select).TriggerCount > 0;
            });
            one.Should().Be((1, 0));
            early.Should().BeFalse("the single tap waits for the double tap's window");

            var two = Count(rig, select, open, 40, i =>
            {
                if (i == 0 || i == 6) rig.Press(Key.Space);
                if (i == 3 || i == 9) rig.Release(Key.Space);
            });
            two.Should().Be((0, 1), "a second tap makes it a double tap: only open fires");
        }
    }

    [Fact]
    public void APendingTap_IsForgottenWhenItsContextGoes_AndPlayersKeepTheirOwn()
    {
        var (rig, select, open, context) = TapPair();
        using var second = new Rig().Add(context);
        using (rig)
        {
            rig.Press(Key.Space).Tick(3).Release(Key.Space).Tick();
            second.Press(Key.Space).Tick(3).Release(Key.Space).Tick();
            rig.Player.ForceRemoveContext(context);
            Count(rig, select, open, 30).Should().Be((0, 0), "the context went before the window ended");
            Count(second, select, open, 30).Should().Be((1, 0), "the other player's tap is its own");
        }
    }

    // ------------------------------------------------------------------
    //  GES-8: rise and return rates
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(30)]
    [InlineData(120)]
    public void KeyboardSteering_RisesIn0_3s_AndCentresIn0_1s(int hz)
    {
        var smoothing = new SmoothingModifier { Mode = SmoothingMode.RateLimit, MaxRate = 1f / 0.3f, ReturnRate = 10f };
        var memory = new ModifierMemory();
        double dt = 1.0 / hz;
        Vector4 Step(float target) => smoothing.Run(new Vector4(target, 0, 0, 0), new ModifierContext(ActionValueKind.Axis1D, dt, null, memory));
        double TimeTo(float target)
        {
            int steps = 0;
            while (Math.Abs(Step(target).X - target) > 1e-4f && steps < 1000) steps++;
            return (steps + 1) * dt;
        }
        Step(0f);
        TimeTo(1f).Should().BeApproximately(0.3, dt + 1e-9, "full lock");
        TimeTo(0f).Should().BeApproximately(0.1, dt + 1e-9, "back to the centre");
        TimeTo(1f);
        TimeTo(-1f).Should().BeApproximately(0.4, dt + 1e-9, "the other way: back at the return rate, then out at the rise");
        new SmoothingModifier().ReturnRate.Should().Be(0f, "existing resources keep one rate both ways");
    }

    // ------------------------------------------------------------------
    //  GES-9: directional flicks, the same in triggers and macros
    // ------------------------------------------------------------------

    [Fact]
    public void AFlickRight_Fires_ButLeftSlowOrAlreadyHeld_DoesNot()
    {
        FlickTrigger Right() => new() { Direction = Vector2.Right, MaxSeconds = 0.1f };
        Run(Right(), 0.02, Vector2.Zero, new Vector2(0.5f, 0), new Vector2(1, 0)).Should().Contain(TriggerPhase.Triggered);
        Run(Right(), 0.02, Vector2.Zero, new Vector2(-0.5f, 0), new Vector2(-1, 0)).Should().NotContain(TriggerPhase.Triggered, "left");
        Run(Right(), 0.05, Vector2.Zero, new Vector2(0.3f, 0), new Vector2(0.5f, 0), new Vector2(0.7f, 0), new Vector2(1, 0))
            .Should().NotContain(TriggerPhase.Triggered, "too slow");
        Run(Right(), 0.02, new Vector2(1, 0), new Vector2(1, 0), new Vector2(0.95f, 0)).Should().NotContain(TriggerPhase.Triggered, "held when it started watching");
        Run(new FlickTrigger(), 0.02, Vector2.Zero, new Vector2(0, -1)).Should().Contain(TriggerPhase.Triggered, "no direction: any way");
    }

    [Theory]
    [InlineData(1f, true)]
    [InlineData(-1f, false)]
    public void AMacroFlickStep_TowardsADirection_UsesTheSameRules(float x, bool fires)
    {
        var dodge = Make.Action("dodge");
        var step = new MotionNode { Input = InputSource.ForJoyStick(JoyStickSide.Left), Kind = MotionKind.Flick, FlickTowardsDirection = true, Direction = Vector2.Right };
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(dodge, InputSource.Nothing(), new SequenceTrigger { Sequence = InputSequence.Chain(step) })));
        rig.Tick();
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = x * 0.5f, Device = 0 });
        rig.Tick();
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = x, Device = 0 });
        rig.Tick();
        rig.Player.WasTriggered(dodge).Should().Be(fires);
    }

    [Fact]
    public void DifferentiatesThreeComponents_CalledDirectly()
    {
        var differentiate = new DifferentiateModifier();
        var memory = new ModifierMemory();
        var context = new ModifierContext(ActionValueKind.Axis3D, 0.02, null, memory);
        differentiate.Apply(new Vector3(1, 2, 3), context).Should().Be(Vector3.Zero, "the baseline");
        differentiate.Apply(new Vector3(1.5f, 2, 2), context).Should().Be(new Vector3(0.5f, 0, -1));
        var perSecond = new DifferentiateModifier { PerSecond = true };
        var rates = new ModifierMemory();
        perSecond.Apply(Vector3.Zero, new ModifierContext(ActionValueKind.Axis3D, 0.02, null, rates));
        perSecond.Apply(new Vector3(0.5f, 0, 0), new ModifierContext(ActionValueKind.Axis3D, 0.02, null, rates)).X.Should().BeApproximately(25f, 1e-3f);
    }

    [Theory]
    [InlineData(5f, true)]
    [InlineData(500f, false)]
    public void AnActionsOwnTap_IsMeasuredAtTheFingerOfItsBinding(float apart, bool counts)
    {
        var open = Make.Action("open");
        open.Triggers.Add(new TapTrigger { Taps = 2, MaxDistance = 10f });
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(open, InputSource.ForTouch(TouchChannel.Pressed, 0))));
        rig.Player.FeedEvent(Touch(0, true, new Vector2(100, 100)));
        rig.Tick();
        rig.Player.FeedEvent(Touch(0, false, new Vector2(100, 100)));
        rig.Tick();
        rig.Player.FeedEvent(Touch(0, true, new Vector2(100 + apart, 100)));
        rig.Tick();
        rig.Player.FeedEvent(Touch(0, false, new Vector2(100 + apart, 100)));
        rig.Tick();
        rig.Player.WasTriggered(open).Should().Be(counts, $"{apart} px apart, a 10 px limit on the action itself");
    }

    [Fact]
    public void ATapThenAHold_Selects_ForTheHoldIsNoSecondTap()
    {
        var (rig, select, open, _) = TapPair();
        using (rig)
        {
            var counts = Count(rig, select, open, 40, i =>
            {
                if (i == 0 || i == 5) rig.Press(Key.Space);
                if (i == 3 || i == 30) rig.Release(Key.Space);
            });
            counts.Should().Be((1, 0), "one tap, then a press too long to be a tap");
        }
    }
}
