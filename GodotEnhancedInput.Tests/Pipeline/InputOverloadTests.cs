using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// Step 6 D7/D8 (#125): waiting input stays bounded. A channel keeps at most <see cref="RawInputState.MaxQueuedChanges"/>
/// changes waiting, and input a tick's step budget leaves waiting is evaluated by the next tick. Past either bound,
/// consecutive input events are merged: each merged event is applied whole, nothing is applied ahead of later input,
/// every channel keeps its newest state, cut-offs still end actions as cut off, and nothing is invented. Ordinary
/// input never reaches either bound.
/// </summary>
[Collection("Godot")]
public class InputOverloadTests
{
    // ------------------------------------------------------------------
    //  Floods on one channel
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFloodOfTaps_StaysBounded_DrainsInTwoTicks_AndEndsInTheLastState(bool endsDown)
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        int longest = 0;
        for (int i = 0; i < 10_000; i++)
        {
            rig.Press(Key.Space).Release(Key.Space);
            longest = System.Math.Max(longest, rig.Player.Raw.LongestQueue);
        }
        if (endsDown) rig.Press(Key.Space);
        longest.Should().BeLessThanOrEqualTo(RawInputState.MaxQueuedChanges);
        rig.Tick(2);
        rig.Player.Raw.HasPendingChanges.Should().BeFalse("nothing waits more than one extra tick");
        rig.Player.IsTriggered(jump).Should().Be(endsDown, "the flood ends with the key " + (endsDown ? "down" : "up"));
        rig.Player.Raw.CoalescedChanges.Should().BeGreaterThan(0);
        rig.Player.Raw.LostTransitions.Should().BeGreaterThan(0, "taps inside the flood are the input lost, and they are counted");
        rig.Player.Raw.Overloads.Should().Be(1, "one overload, warned once");
    }

    [Fact]
    public void AStreamFasterThanTheTickRate_StaysAtMostOneTickBehind()
    {
        // 133 on/off changes a tick (8 kHz polling at 60 ticks a second), more steps than a tick evaluates, for ten
        // seconds. Without bounds the backlog grows every tick; with them it never holds input older than a tick.
        var fire = Make.Action("fire");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(fire, InputSource.ForJoyButton(JoyButton.A))));
        bool down = false;
        for (int tick = 0; tick < 600; tick++)
        {
            for (int i = 0; i < 133; i++)
            {
                down = !down;
                rig.Player.FeedEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = down, Pressure = down ? 1f : 0f });
            }
            rig.Tick();
            rig.Player.Raw.LongestQueue.Should().BeLessThanOrEqualTo(2 * 133, "at most this tick's input and the last one's");
        }
        rig.Tick();
        rig.Player.Raw.HasPendingChanges.Should().BeFalse();
        rig.Player.IsTriggered(fire).Should().Be(down, "the newest state is read");
    }

    /// <summary>
    /// Space floods its queue and ends held, then K goes down, then Space comes up: K started while Space was still
    /// held, so "fire started" comes before "jump completed", however the flood is merged.
    /// </summary>
    [Fact]
    public void AnOverflowingChannel_KeepsTheOrderAgainstOtherChannels()
    {
        var jump = Make.Action("jump");
        var fire = Make.Action("fire");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space), Make.Bind(fire, Key.K)));
        var order = new List<string>();
        rig.Player.ActionEventRaised += e => order.Add($"{e.Action.Name} {e.Event}");
        for (int i = 0; i < 400; i++) rig.Press(Key.Space).Release(Key.Space);
        rig.Press(Key.Space).Press(Key.K).Release(Key.Space);
        rig.Tick(3);
        int fireStarted = order.LastIndexOf("fire Started");
        int jumpCompleted = order.LastIndexOf("jump Completed");
        fireStarted.Should().BeGreaterThan(-1);
        jumpCompleted.Should().BeGreaterThan(fireStarted, "Space came up after K went down: " + string.Join(", ", order.TakeLast(6)));
        rig.Player.IsTriggered(fire).Should().BeTrue();
        rig.Player.IsTriggered(jump).Should().BeFalse();
    }

    /// <summary>
    /// Two channels flooding at once with a steady key between: every channel ends in its last state, the steady key's
    /// press and release are both evaluated, and its order against the floods holds.
    /// </summary>
    [Fact]
    public void InterleavedFloods_KeepEveryChannelsLastState_AndTheOrderAroundThem()
    {
        var a = Make.Action("a");
        var b = Make.Action("b");
        var steady = Make.Action("steady");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(a, Key.A), Make.Bind(b, Key.B), Make.Bind(steady, Key.S)));
        var order = new List<string>();
        rig.Player.ActionEventRaised += e => order.Add($"{e.Action.Name} {e.Event}");
        for (int i = 0; i < 300; i++)
        {
            rig.Press(Key.A).Press(Key.B).Release(Key.A).Release(Key.B);
            if (i == 150) rig.Press(Key.S);
        }
        rig.Press(Key.A);                       // A ends held, B ends up
        rig.Player.Raw.LongestQueue.Should().BeLessThanOrEqualTo(RawInputState.MaxQueuedChanges);
        rig.Release(Key.S).Press(Key.B);        // S came up before B's last press
        rig.Tick(2);
        rig.Player.Raw.HasPendingChanges.Should().BeFalse();
        rig.Player.IsTriggered(a).Should().BeTrue();
        rig.Player.IsTriggered(b).Should().BeTrue();
        rig.Player.IsTriggered(steady).Should().BeFalse();
        order.Should().Contain("steady Started", "the steady key was pressed for half the flood");
        order.LastIndexOf("b Started").Should().BeGreaterThan(order.LastIndexOf("steady Completed"), "S came up before B's last press");
    }

    /// <summary>
    /// More cut-offs than a queue holds (presses alternating with disconnects): the queue stays within its bound, the
    /// action ends in the last state, the newest cut-offs still end it as cut off, and no release is reported for a
    /// cut-off.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CutOffsPastTheBound_StayBounded_AndStillEndActionsAsCutOff(bool endsDown)
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        var ends = new List<InputEndReason?>();
        rig.Player.Bind(jump, ActionEvents.Completed | ActionEvents.Canceled, e => ends.Add(e.EndReason));
        var key = SourceKey.ForKey(Key.Space);
        for (int i = 0; i < 2_000; i++)
        {
            rig.Press(Key.Space);
            rig.Player.Raw.Cancel(key, InputEndReason.DeviceDisconnected);
        }
        rig.Player.Raw.LongestQueue.Should().BeLessThanOrEqualTo(RawInputState.MaxQueuedChanges, "cut-offs count against the bound too");
        if (endsDown) rig.Press(Key.Space);
        rig.Tick(2);
        rig.Player.Raw.HasPendingChanges.Should().BeFalse();
        rig.Player.IsTriggered(jump).Should().Be(endsDown);
        ends.Should().NotBeEmpty();
        ends.Should().OnlyContain(r => r == InputEndReason.DeviceDisconnected, "every end in this input is a cut-off, never a release");
    }

    // ------------------------------------------------------------------
    //  The step budget: many channels, sustained
    // ------------------------------------------------------------------

    [Fact]
    public void SustainedInputPastTheStepBudget_IsNeverMoreThanOneTickLate()
    {
        // 200 input events a tick on four keys, tick after tick, against 128 steps a tick: without the step-budget
        // bound the backlog grows by 72 events a tick and a probe press is seen later and later.
        var probe = Make.Action("probe");
        var noise = Make.Action("noise");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(probe, Key.P),
            Make.Bind(noise, Key.Q), Make.Bind(noise, Key.W), Make.Bind(noise, Key.E), Make.Bind(noise, Key.R)));
        var keys = new[] { Key.Q, Key.W, Key.E, Key.R };
        for (int tick = 0; tick < 120; tick++)
        {
            for (int i = 0; i < 100; i++) rig.Press(keys[i % 4]).Release(keys[i % 4]);
            if (tick % 4 == 0) rig.Press(Key.P);
            if (tick % 4 == 2) rig.Release(Key.P);
            rig.Tick();
            // Pressed before tick t: seen by the end of tick t + 1 at the latest, and so is the release.
            if (tick % 4 == 1) rig.Player.IsTriggered(probe).Should().BeTrue($"the probe pressed before tick {tick - 1} is evaluated within one extra tick");
            if (tick % 4 == 3) rig.Player.IsTriggered(probe).Should().BeFalse($"the probe released before tick {tick - 1} is evaluated within one extra tick");
        }
        rig.Player.Raw.LostTransitions.Should().BeGreaterThan(0, $"this is a genuine overload: taps are merged, and counted (merged {rig.Player.Raw.CoalescedChanges}, steps {rig.Player.LastTickSteps})");
    }

    [Fact]
    public void OrdinaryInput_OnSeveralDevices_LosesNothing()
    {
        // A keyboard and two pads at human rates with a 1 kHz analog control sampled with every value, at 20 ticks a
        // second: every press is evaluated and nothing is merged.
        var keys = new[] { Key.W, Key.A, Key.S, Key.D, Key.Space, Key.E, Key.Q, Key.R };
        var buttons = new[] { JoyButton.A, JoyButton.B, JoyButton.X, JoyButton.Y };
        var actions = new Dictionary<string, EnhancedInputAction>();
        var bindings = new List<ActionBinding>();
        foreach (var key in keys) bindings.Add(Make.Bind(actions[$"k{key}"] = Make.Action($"k{key}"), key));
        foreach (int pad in new[] { 0, 1 })
            foreach (var button in buttons)
                bindings.Add(Make.Bind(actions[$"p{pad}{button}"] = Make.Action($"p{pad}{button}"), InputSource.ForJoyButton(button, pad)));
        var gyro = Make.Action("gyro", ActionValueKind.Axis1D);
        bindings.Add(Make.Bind(gyro, InputSource.ForVirtual("gyro")));
        using var rig = new Rig().Add(Make.Context("C", bindings.ToArray()));
        rig.Player.AnalogSampling = AnalogSampling.All;
        var started = new Dictionary<string, int>();
        rig.Player.ActionEventRaised += e => { if (e.Event == ActionEvents.Started) started[e.Action.Name] = started.GetValueOrDefault(e.Action.Name) + 1; };

        int presses = 0;
        for (int tick = 0; tick < 200; tick++)
        {
            bool down = tick % 2 == 0;   // every control pressed one tick, released the next: 10 presses a second each
            foreach (var key in keys) { if (down) rig.Press(key); else rig.Release(key); }
            foreach (int pad in new[] { 0, 1 })
                foreach (var button in buttons)
                    rig.Player.FeedEvent(new InputEventJoypadButton { Device = pad, ButtonIndex = button, Pressed = down, Pressure = down ? 1f : 0f });
            for (int i = 0; i < 50; i++) rig.Player.SetVirtualControl("gyro", 0.1f + 0.8f * ((tick * 50 + i) % 97) / 97f);
            if (down) presses++;
            rig.Tick(1, 0.05);
        }
        rig.Player.Raw.CoalescedChanges.Should().Be(0, "ordinary input never reaches a bound");
        foreach (var (name, _) in actions) started.GetValueOrDefault(name).Should().Be(presses, $"{name}: every press is evaluated");
    }

    [Fact]
    public void OneLongHitch_IsMergedWithoutLosingAPress()
    {
        // One frame that piles up 300 analog samples between a few presses (a loading hitch): more than two ticks of steps.
        // What is merged is analog values between the presses; every press and release is still evaluated.
        var press = Make.Action("press");
        var axis = Make.Action("axis", ActionValueKind.Axis1D);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(press, Key.J), Make.Bind(axis, InputSource.ForVirtual("axis"))));
        rig.Player.AnalogSampling = AnalogSampling.All;
        int started = 0;
        rig.Player.ActionEventRaised += e => { if (e.Action == press && e.Event == ActionEvents.Started) started++; };
        for (int i = 0; i < 300; i++)
        {
            rig.Player.SetVirtualControl("axis", 0.1f + (i % 50) / 100f);
            if (i % 60 == 0) rig.Press(Key.J);
            if (i % 60 == 30) rig.Release(Key.J);
        }
        rig.Release(Key.J);
        rig.Tick(3);
        started.Should().Be(5);
        rig.Player.Raw.LostTransitions.Should().Be(0);
        rig.Player.Raw.HasPendingChanges.Should().BeFalse();
    }

    [Fact]
    public void AHitchThatIsMerged_KeepsTheOrderOfPressesOnDifferentKeys()
    {
        // K goes down before L inside a hitch of analog samples. "Second" is bound first, so if both presses were merged
        // into one step it would start first; they stay in their own steps, in order.
        var first = Make.Action("first");
        var second = Make.Action("second");
        var axis = Make.Action("axis", ActionValueKind.Axis1D);
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(second, Key.L), Make.Bind(first, Key.K), Make.Bind(axis, InputSource.ForVirtual("axis"))));
        rig.Player.AnalogSampling = AnalogSampling.All;
        var order = new List<string>();
        rig.Player.ActionEventRaised += e => { if (e.Event == ActionEvents.Started && e.Action != axis) order.Add(e.Action.Name); };
        for (int i = 0; i < 600; i++)
        {
            rig.Player.SetVirtualControl("axis", 0.1f + (i % 50) / 100f);
            if (i == 290) rig.Press(Key.K);
            if (i == 291) rig.Press(Key.L);
        }
        rig.Tick(3);
        rig.Player.Raw.CoalescedChanges.Should().BeGreaterThan(0);
        order.Should().Equal("first", "second");
    }

    // ------------------------------------------------------------------
    //  What a merge may and may not do, on the raw state
    // ------------------------------------------------------------------

    /// <summary>
    /// Random interleaved input events (one to three channels each, taps, analog moves and cut-offs) far past the
    /// bound. Every evaluation step must show the channels exactly as they were after some whole input event, never
    /// earlier than the step before: no event applied in part, nothing applied ahead of later input, and no value that
    /// was never written. The last step shows the final state.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void EveryStep_ShowsTheStateAfterAWholeEarlierEvent_InOrder(int seed)
    {
        var random = new System.Random(seed);
        // Every value is queued (AnalogSampling.All), so the state after each event is what a step can show.
        var raw = new RawInputState { AnalogSampling = AnalogSampling.All };
        var channels = Enumerable.Range(0, 5).Select(i => SourceKey.ForVirtual($"c{i}")).ToArray();
        var state = new float[channels.Length];
        var afterEvent = new List<float[]> { (float[])state.Clone() };
        for (int e = 0; e < 3_000; e++)
        {
            int count = 1 + random.Next(3);
            var picked = channels.Select((key, i) => i).OrderBy(_ => random.Next()).Take(count).ToArray();
            raw.BeginEventGroup();
            foreach (int c in picked)
            {
                int roll = random.Next(10);
                if (roll == 0 && state[c] != 0f) { raw.Cancel(channels[c], InputEndReason.DeviceDisconnected); state[c] = 0f; }
                else
                {
                    float value = roll < 5 ? (state[c] == 0f ? 1f : 0f) : (float)System.Math.Round(0.1 + random.NextDouble() * 0.9, 2);
                    raw.Set(channels[c], new Vector4(value, 0, 0, 0));
                    state[c] = value;
                }
            }
            raw.EndEventGroup();
            afterEvent.Add((float[])state.Clone());
            raw.LongestQueue.Should().BeLessThanOrEqualTo(RawInputState.MaxQueuedChanges);
        }
        raw.CoalescedChanges.Should().BeGreaterThan(0, "the input is far past the bound");

        var changed = new List<SourceKey>();
        int at = 0;
        int steps = 0;
        while (raw.NextEventStep(changed, out _))
        {
            var seen = channels.Select(key => raw.Read(key).X).ToArray();
            int match = at;
            while (match < afterEvent.Count && !afterEvent[match].SequenceEqual(seen)) match++;
            match.Should().BeLessThan(afterEvent.Count, $"step {steps} shows [{string.Join(", ", seen)}], the state after no whole event at or after event {at}");
            at = match;
            raw.EndStep();
            steps++;
        }
        at.Should().Be(afterEvent.Count - 1, "the last step shows the final state");
    }

    [Fact]
    public void AGroupedSample_IsNeverSplit_WhenItsChannelsOverflow()
    {
        // Two channels written together as one sample, 2,000 times, alternating between pressed values and zero: in
        // every step both show the same sample.
        var raw = new RawInputState();
        var a = SourceKey.ForVirtual("a");
        var b = SourceKey.ForVirtual("b");
        for (int i = 1; i <= 2_000; i++)
        {
            float value = i % 3 == 0 ? 0f : i;
            raw.BeginEventGroup();
            raw.Set(a, new Vector4(value, 0, 0, 0));
            raw.Set(b, new Vector4(value, 0, 0, 0));
            raw.EndEventGroup();
        }
        raw.CoalescedChanges.Should().BeGreaterThan(0);
        var changed = new List<SourceKey>();
        while (raw.NextEventStep(changed, out _))
        {
            raw.Read(a).X.Should().Be(raw.Read(b).X, "one sample, applied whole");
            raw.EndStep();
        }
        raw.BeginFinalStep();
        raw.Read(a).X.Should().Be(2_000f, "the frame shows the last sample");
        raw.Read(b).X.Should().Be(2_000f);
        raw.EndStep();
    }

    [Fact]
    public void APressReleaseAndPressInOneEvent_IsNotMergedAwayByTheAnalogFloodAfterIt()
    {
        // One input event changes the channel three times (down, up, down); then the same channel floods with analog
        // values. Merging the flood loses nothing, so the three changes before it are still evaluated one by one.
        var raw = new RawInputState { AnalogSampling = AnalogSampling.All };
        var c = SourceKey.ForVirtual("c");
        raw.BeginEventGroup();
        raw.Set(c, new Vector4(1f, 0, 0, 0));
        raw.Set(c, Vector4.Zero);
        raw.Set(c, new Vector4(1f, 0, 0, 0));
        raw.EndEventGroup();
        for (int i = 0; i < 400; i++) raw.Set(c, new Vector4(0.2f + (i % 50) / 100f, 0, 0, 0));
        raw.CoalescedChanges.Should().BeGreaterThan(0);
        raw.LostTransitions.Should().Be(0);
        var seen = new List<float>();
        var changed = new List<SourceKey>();
        while (raw.NextEventStep(changed, out _) && seen.Count < 3)
        {
            seen.Add(raw.Read(c).X);
            raw.EndStep();
        }
        seen.Should().Equal(1f, 0f, 1f);
    }

    /// <summary>
    /// D7: under "latest" sampling, a newer analog value used to overwrite the channel's queued change in place, so it
    /// was evaluated before input on another channel that came between the two. It is now a change of its own.
    /// </summary>
    [Fact]
    public void ALatestSampledValue_IsNeverEvaluatedAheadOfInputThatCameBeforeIt()
    {
        var raw = new RawInputState { AnalogSampling = AnalogSampling.Latest };
        var stick = SourceKey.ForVirtual("stick");
        var button = SourceKey.ForVirtual("button");
        raw.Set(stick, new Vector4(0.3f, 0, 0, 0));   // queued: it leaves zero
        raw.Set(button, new Vector4(1f, 0, 0, 0));
        raw.Set(stick, new Vector4(0.9f, 0, 0, 0));   // after the button
        raw.Set(stick, new Vector4(0.7f, 0, 0, 0));   // nothing between: replaces the one before
        var seen = new List<(float Stick, float Button)>();
        var changed = new List<SourceKey>();
        while (raw.NextEventStep(changed, out _))
        {
            seen.Add((raw.Read(stick).X, raw.Read(button).X));
            raw.EndStep();
        }
        seen.Should().Equal((0.3f, 0f), (0.3f, 1f), (0.7f, 1f));
    }

    // ------------------------------------------------------------------
    //  A global flood: many devices and channels at once (Step 6 follow-ups, owner decision 6)
    // ------------------------------------------------------------------

    /// <summary>
    /// Eight pads (four buttons, six axes each) and forty keys, every channel changed 400 times before one tick, with
    /// pad 7 cut off (disconnected) half way while its buttons are down: 48,000 input events. The backlog stays within
    /// a channel's bound on every channel (so the whole backlog within channels × 256), is gone two ticks later, every
    /// channel ends in the last state written, no action starts more often than its input was pressed (merging invents
    /// nothing), and pad 7's held buttons end as cut off, not released. Measured figures go to the test output.
    /// </summary>
    [Fact]
    public void AGlobalFlood_OnManyDevicesAndChannels_StaysBounded_DrainsInTwoTicks_AndEndsInEveryChannelsLastState()
    {
        const int Pads = 8, Rounds = 400, CutRound = 200, CutPad = 7;
        var buttons = new[] { JoyButton.A, JoyButton.B, JoyButton.X, JoyButton.Y };
        var axes = new[] { JoyAxis.LeftX, JoyAxis.LeftY, JoyAxis.RightX, JoyAxis.RightY, JoyAxis.TriggerLeft, JoyAxis.TriggerRight };
        var keys = Enumerable.Range(0, 26).Select(i => Key.A + i).Concat(Enumerable.Range(0, 10).Select(i => Key.Key0 + i))
            .Concat(new[] { Key.F1, Key.F2, Key.F3, Key.F4 }).ToArray();
        int channels = Pads * (buttons.Length + axes.Length) + keys.Length;

        var context = Make.Context("Flood");
        var keyActions = keys.Select(k => (Key: k, Action: Make.Action($"key {k}"))).ToArray();
        foreach (var (key, action) in keyActions) context.Add(action, InputSource.ForKey(key));
        var padActions = new List<(int Pad, JoyButton Button, EnhancedInputAction Action)>();
        for (int pad = 0; pad < Pads; pad++)
            foreach (var button in buttons)
            {
                var action = Make.Action($"pad {pad} {button}");
                context.Add(action, InputSource.ForJoyButton(button, pad));
                padActions.Add((pad, button, action));
            }
        using var rig = new Rig().Add(context);
        var started = new Dictionary<EnhancedInputAction, int>();
        var lastEnd = new Dictionary<EnhancedInputAction, InputEndReason?>();
        foreach (var action in keyActions.Select(k => k.Action).Concat(padActions.Select(p => p.Action)))
        {
            started[action] = 0;
            rig.Player.Bind(action, ActionEvents.Started | ActionEvents.Completed | ActionEvents.Canceled, e =>
            {
                if (e.Event == ActionEvents.Started) started[action]++;
                else lastEnd[action] = e.EndReason;
            });
        }
        rig.Tick();

        long memoryBefore = System.GC.GetTotalMemory(forceFullCollection: true);
        int mostWaiting = 0, mostOnOneChannel = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int round = 0; round < Rounds; round++)
        {
            bool down = round % 2 == 0;   // after round r a button has toggled r + 1 times
            float value = (round % 10) / 10f;
            for (int pad = 0; pad < Pads; pad++)
            {
                if (pad == CutPad && round > CutRound) continue;   // pad 7 is gone
                foreach (var button in buttons)
                    rig.Player.FeedEvent(new InputEventJoypadButton { Device = pad, ButtonIndex = button, Pressed = down, Pressure = down ? 1f : 0f });
                foreach (var axis in axes)
                    rig.Player.FeedEvent(new InputEventJoypadMotion { Device = pad, Axis = axis, AxisValue = value });
                if (pad == CutPad && round == CutRound)
                {
                    foreach (var button in buttons) rig.Player.Raw.Cancel(SourceKey.ForJoyButton(button, pad), InputEndReason.DeviceDisconnected);
                    foreach (var axis in axes) rig.Player.Raw.Cancel(SourceKey.ForJoyAxis(axis, pad), InputEndReason.DeviceDisconnected);
                }
            }
            foreach (var key in keys)
                if (down) rig.Press(key);
                else rig.Release(key);
            mostWaiting = System.Math.Max(mostWaiting, rig.Player.Raw.QueuedChanges);
            mostOnOneChannel = System.Math.Max(mostOnOneChannel, rig.Player.Raw.LongestQueue);
        }
        long feedTicks = watch.ElapsedTicks;
        long memoryFlooded = System.GC.GetTotalMemory(forceFullCollection: true);
        int waitingChannels = rig.Player.Raw.QueuedChannels;

        int ticks = 0;
        watch.Restart();
        while (rig.Player.Raw.HasPendingChanges && ticks < 10)
        {
            rig.Tick();
            ticks++;
        }
        long drainTicks = watch.ElapsedTicks;
        rig.Tick();

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"global flood: {channels} channels, {Rounds} changes each; most waiting {mostWaiting} (bound {channels * RawInputState.MaxQueuedChanges}), " +
            $"most on one channel {mostOnOneChannel}, channels waiting {waitingChannels}; managed memory {memoryBefore / 1024} KiB -> {memoryFlooded / 1024} KiB; " +
            $"feeding {feedTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F1} ms, drained in {ticks} ticks ({drainTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F1} ms); " +
            $"merged {rig.Player.Raw.CoalescedChanges} changes, lost {rig.Player.Raw.LostTransitions} transitions, overloads {rig.Player.Raw.Overloads}");

        mostOnOneChannel.Should().BeLessThanOrEqualTo(RawInputState.MaxQueuedChanges);
        mostWaiting.Should().BeLessThanOrEqualTo(channels * RawInputState.MaxQueuedChanges);
        ticks.Should().BeLessThanOrEqualTo(2, "input waits at most one extra tick");
        rig.Player.Raw.Overloads.Should().BeGreaterThan(0);

        bool lastDown = (Rounds - 1) % 2 == 0;
        float lastValue = ((Rounds - 1) % 10) / 10f;
        foreach (var (key, action) in keyActions)
        {
            rig.Player.IsTriggered(action).Should().Be(lastDown, $"{key} ends as last written");
            started[action].Should().BeInRange(1, Rounds / 2, $"{key}: merging invents no press");
        }
        foreach (var (pad, button, action) in padActions)
        {
            started[action].Should().BeLessThanOrEqualTo(Rounds / 2, "merging invents no press");
            if (pad == CutPad)
            {
                rig.Player.IsTriggered(action).Should().BeFalse($"pad {pad} was cut off");
                lastEnd.GetValueOrDefault(action).Should().Be(InputEndReason.DeviceDisconnected, $"pad {pad} {button} was down when it was cut off: never a release");
                continue;
            }
            rig.Player.IsTriggered(action).Should().Be(lastDown, $"pad {pad} {button} ends as last written");
            foreach (var axis in axes)
                rig.Player.Raw.Read(SourceKey.ForJoyAxis(axis, pad)).X.Should().BeApproximately(lastValue, 1e-6f, $"pad {pad} {axis} ends as last written");
        }
    }
}
