using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// The workload limits (docs/limits.md): what happens past each limit, and a check that the page states every limit
/// with the value the code uses.
/// </summary>
[Collection("Godot")]
public class WorkloadLimitsTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFloodOfChanges_DrainsWithinAFewTicks_AndEndsInTheLastState(bool endsDown)
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        for (int i = 0; i < 10_000; i++) rig.Press(Key.Space).Release(Key.Space);
        if (endsDown) rig.Press(Key.Space);
        rig.Tick(3);   // 256 waiting changes at most, 128 steps a tick
        rig.Player.IsTriggered(jump).Should().Be(endsDown, "the flood ends with the key " + (endsDown ? "down" : "up"));
        rig.Player.Raw.CoalescedChanges.Should().BeGreaterThan(0);
        rig.Tick();
        rig.Player.IsTriggered(jump).Should().Be(endsDown, "nothing is left waiting");
    }

    [Fact]
    public void AStreamFasterThanTheTickRate_FallsBehindByABoundedAmount()
    {
        // 8 kHz at 60 ticks a second: 133 on/off changes a tick, more steps than one tick evaluates. Without a bound the
        // backlog grows every tick (3,000 changes after ten seconds); with it the newest state is read within a few ticks.
        var fire = Make.Action("fire");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(fire, InputSource.ForJoyButton(JoyButton.A))));
        bool down = false;
        for (int tick = 0; tick < 600; tick++)
        {
            for (int i = 0; i < 133; i++)
            {
                down = !down;
                rig.Player.FeedEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = down });
            }
            rig.Tick();
        }
        rig.Tick(3);
        rig.Player.Raw.HasPendingChanges.Should().BeFalse("the backlog is bounded: a few ticks drain it");
        rig.Player.IsTriggered(fire).Should().Be(down, "the newest state is read");
    }

    /// <summary>
    /// An overflowing channel must not move its newest change ahead of what happened on other channels in between.
    /// Space floods its queue and ends held, then K goes down, then Space comes up: K started while Space was still
    /// held, so "fire started" comes before "jump completed".
    /// </summary>
    [Fact]
    public void AnOverflowingChannel_KeepsEventsOnOtherChannelsInOrder()
    {
        var jump = Make.Action("jump");
        var fire = Make.Action("fire");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space), Make.Bind(fire, Key.K)));
        var order = new List<string>();
        rig.Player.ActionEventRaised += e => order.Add($"{e.Action.Name} {e.Event}");
        for (int i = 0; i < 400; i++) rig.Press(Key.Space).Release(Key.Space);
        rig.Press(Key.Space).Press(Key.K).Release(Key.Space);
        rig.Tick(6);
        int fireStarted = order.LastIndexOf("fire Started");
        int jumpCompleted = order.LastIndexOf("jump Completed");
        fireStarted.Should().BeGreaterThan(-1);
        jumpCompleted.Should().BeGreaterThan(fireStarted, "Space came up after K went down: " + string.Join(", ", order.TakeLast(6)));
        rig.Player.IsTriggered(fire).Should().BeTrue();
        rig.Player.IsTriggered(jump).Should().BeFalse();
    }

    /// <summary>
    /// Several channels flooding at once, interleaved, with a steady key in between: every channel ends in its last
    /// state, the order of the steady key's events against the floods holds, and no queue passes the limit.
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
        rig.Player.Raw.LongestQueue.Should().BeLessThanOrEqualTo(256);
        rig.Release(Key.S).Press(Key.B);        // S came up before B's last press
        rig.Tick(10);
        rig.Player.Raw.HasPendingChanges.Should().BeFalse();
        rig.Player.IsTriggered(a).Should().BeTrue();
        rig.Player.IsTriggered(b).Should().BeTrue();
        rig.Player.IsTriggered(steady).Should().BeFalse();
        order.LastIndexOf("b Started").Should().BeGreaterThan(order.LastIndexOf("steady Completed"), "S came up before B's last press");
        order.IndexOf("steady Started").Should().BeGreaterThan(-1, "the steady key's press is never dropped");
    }

    /// <summary>
    /// Cut-offs are kept (an action ends canceled, not released), but they cannot push a queue past its limit:
    /// presses alternating with cut-offs stay within it and still end in the last state.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CutOffs_StayWithinTheQueueLimit(bool endsDown)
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
        rig.Player.Raw.LongestQueue.Should().BeLessThanOrEqualTo(256, "cut-offs count against the limit too");
        if (endsDown) rig.Press(Key.Space);
        rig.Tick(6);
        rig.Player.Raw.HasPendingChanges.Should().BeFalse();
        rig.Player.IsTriggered(jump).Should().Be(endsDown);
        ends.Should().Contain(InputEndReason.DeviceDisconnected, "cut-offs that are kept still end the action as cut off");
    }

    [Fact]
    public void ARecording_StopsGrowingAtItsLimit_AndKeepsWhatItHas()
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        var recording = rig.Player.StartRecording();
        recording.MaxTicks.Should().Be(InputRecording.DefaultMaxTicks);
        recording.MaxTicks = 10;
        for (int i = 0; i < 30; i++) rig.Press(Key.Space).Tick().Release(Key.Space).Tick();
        recording.Ticks.Count.Should().Be(10);
        recording.ReachedLimit.Should().BeTrue();
        rig.Player.IsRecording.Should().BeTrue("it stays the recording until stopped");
        rig.Player.StopRecording().Should().BeSameAs(recording);
    }

    [Fact]
    public void ARecording_StopsGrowingAtItsInputLimit()
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, Key.Space)));
        var recording = rig.Player.StartRecording();
        recording.MaxInputs = 100;
        for (int i = 0; i < 20; i++)
        {
            for (int k = 0; k < 10; k++) rig.Press(Key.Space).Release(Key.Space);
            rig.Tick();
        }
        recording.Ticks.Sum(t => t.Inputs.Count).Should().BeLessThanOrEqualTo(100);
        recording.ReachedLimit.Should().BeTrue();
    }

    /// <summary>
    /// A burst that fills N channels' queues at once is read in arrival order, 128 changes a tick, so it takes about 2N
    /// ticks, and a press after it waits as long (docs/limits.md, MaxStepsPerTick). Nothing is read out of order.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(16)]
    public void ABurstOnManyChannels_IsReadInOrder_WithinTwoTicksPerChannel(int channels)
    {
        var jump = Make.Action("jump");
        var buttons = new List<EnhancedInputAction>();
        var bindings = new List<ActionBinding> { Make.Bind(jump, Key.Space) };
        for (int c = 0; c < channels; c++)
        {
            var action = Make.Action("button" + c);
            buttons.Add(action);
            bindings.Add(Make.Bind(action, InputSource.ForJoyButton((JoyButton)c)));
        }
        using var rig = new Rig().Add(Make.Context("C", bindings.ToArray()));
        var order = new List<string>();
        rig.Player.ActionEventRaised += e => { if (e.Event is ActionEvents.Started or ActionEvents.Completed) order.Add(e.Action.Name); };
        bool down = false;
        for (int i = 0; i < 601; i++)
        {
            down = !down;
            for (int c = 0; c < channels; c++)
                rig.Player.FeedEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = (JoyButton)c, Pressed = down });
        }
        rig.Press(Key.Space);
        int ticks = 0;
        while (!rig.Player.IsTriggered(jump) && ticks < 1000) { rig.Tick(); ticks++; }
        ticks.Should().BeLessThanOrEqualTo(2 * channels + 1, "a burst on N channels is read within 2N ticks");
        order.IndexOf("jump").Should().Be(order.Count - 1, "Space went down after every button change");
        foreach (var button in buttons) rig.Player.IsTriggered(button).Should().BeTrue("every button's burst ended down");
    }

    /// <summary>
    /// Trigger groups nested in groups (ReentryGuard.MaxDepth): up to the limit they run; deeper they stay idle, and a
    /// nesting far deeper than any stack is cut there instead of overflowing it. The validator reports it.
    /// </summary>
    [Theory]
    [InlineData(64, true)]
    [InlineData(65, false)]
    [InlineData(100_000, false)]
    public void NestedTriggerGroups_RunToTheLimit_AndStopThere(int depth, bool fires)
    {
        var jump = Make.Action("jump");
        var outer = new TriggerGroup();
        var group = outer;
        for (int i = 1; i < depth; i++)
        {
            var inner = new TriggerGroup();
            group.Triggers.Add(inner);
            group = inner;
        }
        group.Triggers.Add(new PressedTrigger());
        var context = Make.Context("C", Make.Bind(jump, Key.Space, outer));
        BindingValidator.Validate(new[] { context }).Any(i => i.Rule == IssueRules.NestingTooDeep).Should().Be(!fires);
        using var rig = new Rig().Add(context);
        int triggered = 0;
        rig.Player.ActionEventRaised += e => { if (e.Event == ActionEvents.Triggered) triggered++; };
        rig.Press(Key.Space).Tick(2);
        triggered.Should().Be(fires ? 1 : 0);
    }

    /// <summary>The same for branch modifiers nested in branches: past the limit the value passes through.</summary>
    [Theory]
    [InlineData(64, -1f)]
    [InlineData(65, 1f)]
    [InlineData(100_000, 1f)]
    public void NestedBranches_RunToTheLimit_AndPassTheValueThroughPastIt(int depth, float expected)
    {
        var steer = Make.Action("steer", ActionValueKind.Axis1D);
        var outer = new BranchModifier();
        var branch = outer;
        for (int i = 1; i < depth; i++)
        {
            var inner = new BranchModifier();
            branch.Else.Add(inner);   // no condition holds, so each branch runs its Else
            branch = inner;
        }
        branch.Else.Add(new NegateModifier());
        var binding = Make.Bind(steer, Key.D);
        binding.Modifiers.Add(outer);
        var context = Make.Context("C", binding);
        BindingValidator.Validate(new[] { context }).Any(i => i.Rule == IssueRules.NestingTooDeep).Should().Be(expected > 0);
        using var rig = new Rig().Add(context);
        rig.Press(Key.D).Tick(2);
        rig.Player.GetState(steer).Value.Raw.X.Should().Be(expected);
    }

    /// <summary>
    /// Branches that both chains of their parent share make a graph with 2^depth ways down. The validator checks each
    /// shared branch once, so 60 levels take milliseconds (walking every way took longer than the age of the universe),
    /// and an issue deep inside is still reported.
    /// </summary>
    [Fact]
    public void ValidatingBranchesSharedByBothChains_TakesTimeLinearInTheirCount()
    {
        var steer = Make.Action("steer", ActionValueKind.Axis1D);
        var outer = new BranchModifier();
        var branch = outer;
        for (int i = 1; i < 60; i++)
        {
            var inner = new BranchModifier();
            branch.Then.Add(inner);
            branch.Else.Add(inner);
            branch = inner;
        }
        branch.Else.Add(new CombineModifier());   // reads no action: an error the validator must still find
        var binding = Make.Bind(steer, Key.D);
        binding.Modifiers.Add(outer);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var issues = BindingValidator.Validate(new[] { Make.Context("C", binding) });
        watch.Elapsed.TotalSeconds.Should().BeLessThan(5);
        issues.Count(i => i.Rule == IssueRules.MissingModifierAction && i.Message.StartsWith("A Combine", System.StringComparison.Ordinal)).Should().Be(1, "the shared branch is checked once, where it is first met");
    }

    [Fact]
    public void ThePage_StatesEveryLimit_WithTheValueTheCodeUses()
    {
        string page = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "docs", "limits.md"));
        var stated = Regex.Matches(page, @"`(\w+)\.(\w+)` \| (\d[\d,]*)")
            .ToDictionary(m => $"{m.Groups[1].Value}.{m.Groups[2].Value}", m => long.Parse(m.Groups[3].Value.Replace(",", "")));
        var expected = new Dictionary<string, long>();
        foreach (var type in typeof(InputPlayer).Assembly.GetTypes())
            foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (field.IsLiteral && !field.IsPrivate && IsLimitName(field.Name) && (field.FieldType == typeof(int) || field.FieldType == typeof(long))
                    && type.Namespace == "GodotEnhancedInput" && !type.Name.Contains('<') && !type.Name.Contains('`'))
                    expected[$"{type.Name}.{field.Name}"] = System.Convert.ToInt64(field.GetRawConstantValue(), System.Globalization.CultureInfo.InvariantCulture);
        // A virtual property, not a constant: its default, read from a backend that does not override it.
        var maxPendingPosts = typeof(InputBackend).GetProperty("MaxPendingPosts", BindingFlags.Instance | BindingFlags.NonPublic)!;
        expected["InputBackend.MaxPendingPosts"] = (int)maxPendingPosts.GetValue(new DefaultLimitBackend())!;
        foreach (var (name, value) in expected)
        {
            stated.Should().ContainKey(name, $"docs/limits.md must state {name} and what happens past it");
            stated[name].Should().Be(value, $"docs/limits.md states {name}");
        }
        stated.Keys.Except(expected.Keys).Should().BeEmpty("docs/limits.md states limits the code no longer has");
    }

    // The names a limit goes by: Max…/DefaultMax… (most), …Capacity and …History (kept items), …Limit (a value range).
    private static bool IsLimitName(string name)
        => name.StartsWith("Max", System.StringComparison.Ordinal) || name.StartsWith("DefaultMax", System.StringComparison.Ordinal)
           || name.EndsWith("Capacity", System.StringComparison.Ordinal) || name.EndsWith("History", System.StringComparison.Ordinal)
           || name.EndsWith("Limit", System.StringComparison.Ordinal);

    private sealed class DefaultLimitBackend : InputBackend
    {
        public override string Name => "limits";
    }

    private static string RepoRoot()
    {
        var dir = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "docs", "toc.yml"))) dir = dir.Parent;
        return dir?.FullName ?? throw new System.InvalidOperationException("repository root not found");
    }
}
