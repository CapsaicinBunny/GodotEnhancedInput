using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// Consumption between contexts (owner decisions D1/D2, alpha 6 Step 6): a consuming binding takes from the contexts
/// below only the input it is using, while it uses it; on any device, only the device its reading takes. Higher priority
/// wins (at equal priority, the context added last); actions are independent; nothing is pressed or released by a
/// handover. The expectations here are written from those rules, not from a run of the code.
/// </summary>
[Collection("Godot")]
public class ConsumptionArbitrationTests(EngineFixture fixture)
{
    private const ActionEvents Phases = ActionEvents.Started | ActionEvents.Triggered | ActionEvents.Completed | ActionEvents.Canceled;

    private sealed record Seen(string Action, ActionEvents Event, InputEndReason? Reason, ulong Tick);

    private static List<Seen> Record(Rig rig, params EnhancedInputAction[] actions)
    {
        var log = new List<Seen>();
        foreach (var action in actions)
        {
            var name = action.Name;
            rig.Player.Bind(action, Phases, e => log.Add(new Seen(name, e.Event, e.EndReason, rig.Player.TickCount)));
        }
        return log;
    }

    private static InputEventJoypadButton Pad(int device, JoyButton button, bool pressed) => new() { Device = device, ButtonIndex = button, Pressed = pressed };

    [Fact]
    public void ALowerCtrlQ_Works_WhileTheUpperCtrlSIsPartial_AndIsCutOnlyWhenCtrlSCompletes()
    {
        var save = Make.Action("save");
        var quit = Make.Action("quit");
        using var rig = new Rig()
            .Add(Make.Context("Menu", Make.Bind(quit, InputSource.WithModifiers(Key.Q, Key.Ctrl))), 0)
            .Add(Make.Context("Editor", Make.Bind(save, InputSource.WithModifiers(Key.S, Key.Ctrl))), 10);
        var log = Record(rig, save, quit);

        rig.Press(Key.Ctrl).Press(Key.Q).Tick();
        rig.Player.IsTriggered(quit).Should().BeTrue("Ctrl alone is only part of Ctrl + S: nobody above uses it");
        rig.Player.IsTriggered(save).Should().BeFalse();

        rig.Press(Key.S).Tick();
        rig.Player.IsTriggered(save).Should().BeTrue();
        rig.Player.IsTriggered(quit).Should().BeFalse("the completed Ctrl + S claims Ctrl");
        rig.Player.GetState(quit).EndReason.Should().Be(InputEndReason.Blocked, "Ctrl was taken away, not let go");

        rig.Release(Key.S).Tick();
        rig.Player.IsTriggered(quit).Should().BeTrue("Ctrl and Q are still held and nobody above uses them");
        log.Where(s => s.Action == "quit" && s.Event != ActionEvents.Triggered).Select(s => (s.Event, s.Reason)).Should().Equal(
            (ActionEvents.Started, (InputEndReason?)null), (ActionEvents.Canceled, InputEndReason.Blocked), (ActionEvents.Started, null));
    }

    [Fact]
    public void IndependentActions_InOneContext_AllSeeTheSameKey()
    {
        var jump = Make.Action("jump");
        var shout = Make.Action("shout");
        var lower = Make.Action("lower");
        using var rig = new Rig()
            .Add(Make.Context("Base", Make.Bind(lower, Key.Space)), 0)
            .Add(Make.Context("Play", Make.Bind(jump, Key.Space), Make.Bind(shout, Key.Space)), 10);

        rig.Press(Key.Space).Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue();
        rig.Player.IsTriggered(shout).Should().BeTrue("bindings of one context never take input from each other");
        rig.Player.IsTriggered(lower).Should().BeFalse("the context above is using Space");
    }

    [Fact]
    public void AnyPadAbove_ClaimsOnlyThePadItsReadingTakes_TheOtherPadReachesTheContextBelow()
    {
        var upper = Make.Action("upper");
        var lower = Make.Action("lower");
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(lower, InputSource.ForJoyButton(JoyButton.A))), 0)
            .Add(Make.Context("Upper", Make.Bind(upper, InputSource.ForJoyButton(JoyButton.A))), 10);
        var log = Record(rig, upper, lower);

        rig.Player.FeedEvent(Pad(0, JoyButton.A, true));
        rig.Tick();
        rig.Player.IsTriggered(upper).Should().BeTrue();
        rig.Player.IsTriggered(lower).Should().BeFalse("pad 0 is the press the reading above takes");

        rig.Player.FeedEvent(Pad(1, JoyButton.A, true));
        rig.Tick();
        rig.Player.IsTriggered(upper).Should().BeTrue();
        rig.Player.IsTriggered(lower).Should().BeTrue("pad 1's press is not what the binding above reads: it keeps pad 0, the first");

        rig.Player.FeedEvent(Pad(1, JoyButton.A, false));
        rig.Tick();
        rig.Player.IsTriggered(lower).Should().BeFalse();
        rig.Player.GetState(lower).EndReason.Should().Be(InputEndReason.Released, "pad 1 was let go");
        log.Where(s => s.Action == "upper").Count(s => s.Event == ActionEvents.Started).Should().Be(1, "the action above was held throughout");
    }

    [Fact]
    public void AnyPadAbove_TakingTheOtherPadWhenItsFirstIsLetGo_CutsTheContextBelow_WithoutAFreshPressAbove()
    {
        var upper = Make.Action("upper");
        var lower = Make.Action("lower");
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(lower, InputSource.ForJoyButton(JoyButton.A))), 0)
            .Add(Make.Context("Upper", Make.Bind(upper, InputSource.ForJoyButton(JoyButton.A), new PressedTrigger())), 10);
        var log = Record(rig, upper, lower);

        rig.Player.FeedEvent(Pad(0, JoyButton.A, true));
        rig.Player.FeedEvent(Pad(1, JoyButton.A, true));
        rig.Tick();
        rig.Player.IsTriggered(lower).Should().BeTrue("pad 1 is nobody's above");

        rig.Player.FeedEvent(Pad(0, JoyButton.A, false));
        rig.Tick();
        rig.Player.IsTriggered(lower).Should().BeFalse("the reading above now takes pad 1, still held");
        rig.Player.GetState(lower).EndReason.Should().Be(InputEndReason.Blocked, "pad 1 was taken away, not let go");
        log.Where(s => s.Action == "upper").Count(s => s.Event == ActionEvents.Triggered).Should().Be(1,
            "the binding above read a held button all along: a handover is no new press");
    }

    [Fact]
    public void AnyPadAbove_PressedOnTwoPads_KeepsTheFirstPressed_NotTheLowestNumbered()
    {
        var upper = Make.Action("upper");
        var lower = Make.Action("lower");
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(lower, InputSource.ForJoyButton(JoyButton.A))), 0)
            .Add(Make.Context("Upper", Make.Bind(upper, InputSource.ForJoyButton(JoyButton.A))), 10);

        rig.Player.FeedEvent(Pad(1, JoyButton.A, true));
        rig.Tick();
        rig.Player.FeedEvent(Pad(0, JoyButton.A, true));
        rig.Tick();
        rig.Player.IsTriggered(lower).Should().BeTrue("pad 0's press came second: the binding above keeps pad 1, its first");

        rig.Player.FeedEvent(Pad(0, JoyButton.A, false));
        rig.Tick();
        rig.Player.IsTriggered(lower).Should().BeFalse();
        rig.Player.GetState(lower).EndReason.Should().Be(InputEndReason.Released, "what it had, pad 0, was let go; pad 1 never was its");
    }

    [Fact]
    public void AnExactPadAbove_ClaimsThatPadOnly_AndAnyPadAboveTakesTheStrongestStick()
    {
        var steer = Make.Action("steer", ActionValueKind.Axis2D);
        var look = Make.Action("look", ActionValueKind.Axis2D);
        using var rig = new Rig()
            .Add(Make.Context("OnFoot", Make.Bind(look, InputSource.ForJoyStick(JoyStickSide.Left))), 0)
            .Add(Make.Context("Vehicle", Make.Bind(steer, InputSource.ForJoyStick(JoyStickSide.Left))), 10);

        rig.Player.FeedEvent(new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.LeftX, AxisValue = 0.4f });
        rig.Player.FeedEvent(new InputEventJoypadMotion { Device = 1, Axis = JoyAxis.LeftY, AxisValue = 0.9f });
        rig.Tick();
        rig.Player.GetValue(steer).AsVector2().Y.Should().BeApproximately(0.9f, 1e-4f, "the stick pushed furthest");
        rig.Player.GetValue(look).AsVector2().X.Should().BeApproximately(0.4f, 1e-4f, "pad 0's stick is not what the reading above takes");
        rig.Player.GetValue(look).AsVector2().Y.Should().Be(0f, "pad 1's whole stick is claimed above, its resting X axis too");
    }

    [Fact]
    public void ABindingAbove_LimitedToOtherControllers_ClaimsNothingFromThisPad()
    {
        var upper = Make.Action("upper");
        var lower = Make.Action("lower");
        var limited = Make.Bind(upper, InputSource.ForJoyButton(JoyButton.A));
        limited.Controllers = ControllerFamilies.PlayStation5;
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(lower, InputSource.ForJoyButton(JoyButton.A))), 0)
            .Add(Make.Context("Upper", limited), 10);

        rig.Player.FeedEvent(Pad(0, JoyButton.A, true));   // a pad of no known family
        rig.Tick();
        rig.Player.IsTriggered(upper).Should().BeFalse();
        rig.Player.IsTriggered(lower).Should().BeTrue("the binding above does not read this pad, so it does not use it");
    }

    [Fact]
    public void AVirtualControlAbove_IsClaimedWhileItIsNonZero()
    {
        var upper = Make.Action("upper");
        var lower = Make.Action("lower");
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(lower, InputSource.ForVirtual("stick"))), 0)
            .Add(Make.Context("Upper", Make.Bind(upper, InputSource.ForVirtual("stick"))), 10);

        rig.Player.SetVirtualControl("stick", new Vector2(1f, 0f));
        rig.Tick();
        rig.Player.IsTriggered(upper).Should().BeTrue();
        rig.Player.IsTriggered(lower).Should().BeFalse("the control is in use above");
        rig.Player.SetVirtualControl("stick", Vector2.Zero);
        rig.Tick();
        rig.Player.GetState(lower).InputCut.Should().BeNull("at rest the control is nobody's, and it never was the lower one's");
    }

    [Fact]
    public void AnInjectedAction_IsNoInputChannel_NothingAboveClaimsIt()
    {
        var upper = Make.Action("upper");
        var lower = Make.Action("lower");
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(lower, Key.E)), 0)
            .Add(Make.Context("Upper", Make.Bind(upper, Key.E)), 10);

        rig.Press(Key.E).Tick();
        rig.Player.IsTriggered(lower).Should().BeFalse();
        rig.Player.InjectInput(lower, true);
        rig.Tick();
        rig.Player.IsTriggered(lower).Should().BeTrue("an injection gives the action its value directly, past every binding");
    }

    [Fact]
    public void ALayoutThatDisablesTheClaimWhileHeld_GivesTheKeyBackAsHeldAllAlong()
    {
        var save = Make.Action("save");
        var back = Make.Action("back");
        var onFoot = Make.Context("OnFoot", Make.Bind(back, Key.S, new PressedTrigger()));
        var chord = Make.Bind(save, InputSource.WithModifiers(Key.S, Key.Ctrl));
        var vehicle = Make.Context("Vehicle", chord);
        var config = new EnhancedInputConfig();
        config.Actions.Add(save);
        config.Actions.Add(back);
        config.Contexts.Add(onFoot);
        config.Contexts.Add(vehicle);
        var off = new InputBindingLayout { Id = "off" };
        off.SetEnabled(vehicle, chord, false);
        config.Layouts.Add(off);
        using var rig = new Rig();
        rig.Player.LoadConfiguration(config);
        rig.Add(onFoot, 0).Add(vehicle, 10);
        var log = Record(rig, save, back);

        rig.Press(Key.Ctrl).Press(Key.S).Tick();
        rig.Player.IsTriggered(save).Should().BeTrue();
        rig.Player.SetLayout("off").Should().BeTrue();
        rig.Tick();
        rig.Player.IsTriggered(save).Should().BeFalse();
        rig.Player.GetState(save).EndReason.Should().Be(InputEndReason.LayoutChanged);
        rig.Player.GetState(back).IsInputDown.Should().BeTrue("S is nobody's above now, and still held");
        log.Should().NotContain(s => s.Action == "back" && s.Event == ActionEvents.Triggered,
            "S was held all along: a one-shot does not fire because a claim ended");
    }

    [Fact]
    public void ADisableFromACallback_EndsItsClaimFromTheNextEvent()
    {
        var grab = Make.Action("grab");
        var use = Make.Action("use");
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(use, Key.E)), 0)
            .Add(Make.Context("Upper", Make.Bind(grab, Key.E)), 10);
        rig.Player.Bind(grab, ActionEvents.Started, _ => rig.Player.SetActionEnabled(grab, false));

        rig.Press(Key.E).Press(Key.F).Tick();
        rig.Player.IsTriggered(grab).Should().BeFalse("its callback disabled it");
        rig.Player.GetState(use).IsInputDown.Should().BeTrue("a disabled action uses no input: E reaches the context below");
    }

    [Fact]
    public void RepeatedPressesInOneTick_NeverReachTheContextBelow()
    {
        var upper = Make.Action("upper");
        var lower = Make.Action("lower");
        using var rig = new Rig()
            .Add(Make.Context("Lower", Make.Bind(lower, Key.E)), 0)
            .Add(Make.Context("Upper", Make.Bind(upper, Key.E)), 10);
        var log = Record(rig, upper, lower);

        for (int i = 0; i < 3; i++) rig.Press(Key.E).Release(Key.E);
        rig.Tick();
        log.Where(s => s.Action == "upper").Count(s => s.Event == ActionEvents.Started).Should().Be(3);
        log.Should().NotContain(s => s.Action == "lower", "each press is in use above from its own event");
    }

    [Fact]
    public void APadUnpluggedAbove_EndsOnlyThatPadsClaim_TheOtherPadBelowGoesOn()
    {
        var system = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var window = new Window { Visible = false };
        fixture.Tree.Root.AddChild(window);
        try
        {
            var upper = Make.Action("upper");
            var lower = Make.Action("lower");
            system.NotifyJoypadConnection(0, true, "pad 0");
            system.NotifyJoypadConnection(1, true, "pad 1");
            var user = system.CreateUser(InputRoute.ForWindow(window).WithDevices(DeviceFilter.AnyJoypad));
            user.PushContext(Make.Context("Lower", Make.Bind(lower, InputSource.ForJoyButton(JoyButton.A))), 0);
            user.PushContext(Make.Context("Upper", Make.Bind(upper, InputSource.ForJoyButton(JoyButton.A, device: 0))), 10);
            var events = new List<(string, ActionEvents)>();
            user.On(lower, Phases, e => events.Add(("lower", e.Event)));

            system.FeedEvent(Pad(0, JoyButton.A, true));
            system.FeedEvent(Pad(1, JoyButton.A, true));
            system.Tick(Rig.Dt);
            user.IsTriggered(upper).Should().BeTrue();
            user.IsTriggered(lower).Should().BeTrue("pad 1 is nobody's above");

            system.NotifyJoypadConnection(0, false);
            system.Tick(Rig.Dt);
            user.GetState(upper).EndReason.Should().Be(InputEndReason.DeviceDisconnected);
            user.IsTriggered(lower).Should().BeTrue("pad 1 is still held");
            events.Count(e => e.Item2 == ActionEvents.Started).Should().Be(1, "unplugging pad 0 changes nothing pad 1 gives");
        }
        finally
        {
            system.Free();
            fixture.Tree.Root.RemoveChild(window);
            window.Free();
        }
    }

    [Fact]
    public void TwoUsers_ClaimOnlyFromTheirOwnContexts()
    {
        using var first = new Rig();
        using var second = new Rig();
        var upper = Make.Action("upper");
        var lower = Make.Action("lower");
        first.Add(Make.Context("Upper", Make.Bind(upper, Key.E)), 10);
        second.Add(Make.Context("Lower", Make.Bind(lower, Key.E)), 0);
        first.Press(Key.E).Tick();
        second.Press(Key.E).Tick();
        first.Player.IsTriggered(upper).Should().BeTrue();
        second.Player.IsTriggered(lower).Should().BeTrue("another user's contexts are not above this one's");
    }

    // ------------------------------------------------------------------
    //  Randomized: keys and chords in three contexts, against the rules written out (Expected), and against a
    //  player that evaluates every action at every event (what a claim's dependents are meant to narrow down).
    // ------------------------------------------------------------------

    private static readonly Key[] Keys = { Key.A, Key.S, Key.D, Key.Ctrl, Key.Shift };
    private static readonly Key[] Plain = { Key.A, Key.S, Key.D, Key.Ctrl };
    private static readonly Key[] Modifier = { Key.Ctrl, Key.Shift };

    private sealed record Planned(int Context, Key Key, Key? With, bool Consumes);

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomKeysAndChords_MatchTheRules_AndEvaluatingEveryActionAtEachEvent(int seed)
    {
        var random = new Random(seed);
        var planned = new List<Planned>();
        for (int context = 0; context < 3; context++)
            for (int n = random.Next(1, 4); n > 0; n--)
                planned.Add(new Planned(context, Plain[random.Next(Plain.Length)], random.Next(3) == 0 ? Modifier[random.Next(Modifier.Length)] : null, random.Next(5) != 0));
        planned.RemoveAll(p => p.With == p.Key);

        Rig Build(out List<EnhancedInputAction> actions, out List<Seen> log)
        {
            var rig = new Rig();
            actions = new List<EnhancedInputAction>();
            var contexts = new[] { Make.Context("C0"), Make.Context("C1"), Make.Context("C2") };
            foreach (var p in planned)
            {
                var action = Make.Action($"a{actions.Count}");
                action.ConsumeInput = p.Consumes;
                contexts[p.Context].Add(action, p.With is { } with ? InputSource.WithModifiers(p.Key, with) : InputSource.ForKey(p.Key));
                actions.Add(action);
            }
            for (int c = 0; c < 3; c++) rig.Add(contexts[c], c * 5);   // C2 has the highest priority
            log = Record(rig, actions.ToArray());
            return rig;
        }

        using var rig = Build(out var actions, out var log);
        using var everything = Build(out var actionsToo, out var logToo);
        everything.Player.EvaluateEveryActionAtEachEvent = true;

        var held = new HashSet<Key>();
        for (int tick = 0; tick < 60; tick++)
        {
            for (int n = random.Next(0, 4); n > 0; n--)
            {
                var key = Keys[random.Next(Keys.Length)];
                bool press = held.Add(key);
                if (!press) held.Remove(key);
                if (press) { rig.Press(key); everything.Press(key); }
                else { rig.Release(key); everything.Release(key); }
            }
            rig.Tick();
            everything.Tick();

            var expected = Expected(planned, held);
            for (int i = 0; i < planned.Count; i++)
                rig.Player.GetState(actions[i]).IsInputDown.Should().Be(expected[i],
                    $"seed {seed}, tick {tick}, {Describe(planned[i])}, held {string.Join("+", held)}");
        }
        log.Select(s => (s.Action, s.Event, s.Reason, s.Tick)).Should().Equal(logToo.Select(s => (s.Action, s.Event, s.Reason, s.Tick)),
            $"seed {seed}: the actions evaluated at each event are all the ones a claim can change");
    }

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(1, 40).Select(s => new object[] { s });

    private static string Describe(Planned p) => $"C{p.Context} {(p.With is { } w ? $"{w}+" : "")}{p.Key}{(p.Consumes ? "" : " (not consuming)")}";

    // The rules: contexts from the highest priority down; a binding sees a held key no context above uses; a chord reads
    // while it sees both keys. A consuming binding uses a key while it sees it held (a chord: both, only while it sees
    // both); what it uses is hidden from every context below, never from its own.
    private static bool[] Expected(List<Planned> planned, HashSet<Key> held)
    {
        var down = new bool[planned.Count];
        var used = new HashSet<Key>();
        for (int context = 2; context >= 0; context--)
        {
            var usedHere = new List<Key>();
            for (int i = 0; i < planned.Count; i++)
            {
                var p = planned[i];
                if (p.Context != context) continue;
                bool Sees(Key key) => held.Contains(key) && !used.Contains(key);
                down[i] = Sees(p.Key) && (p.With is not { } with || Sees(with));
                if (!p.Consumes || !down[i]) continue;
                usedHere.Add(p.Key);
                if (p.With is { } m) usedHere.Add(m);
            }
            used.UnionWith(usedHere);
        }
        return down;
    }
}
