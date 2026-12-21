using System.Reflection;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// A frame's capture (<see cref="InputFrame.Capture"/>) is its own publication's, actions included: the actions listed
/// are the ones the publication held, in its order, so a tick since (an action added, a context removed, an action
/// retired) changes neither the list nor a value until that loop publishes again, and each loop's capture is its own.
/// The frame reads an action the publication did not hold as having no state, as the capture leaves it out. A capture's
/// GDScript lookup follows the user's rules: an exact id anywhere first, then a former id, then a name, refused when
/// ambiguous.
/// </summary>
[Collection("Godot")]
public sealed class FrameCaptureMembershipTests
{
    private static readonly FieldInfo LiveStates = typeof(InputPlayer).GetField("_states", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static bool IsRetired(InputUser user, EnhancedInputAction action)
        => !((System.Collections.IDictionary)LiveStates.GetValue(user.State.Runtime)!).Contains(action);

    // Everything a capture says about its actions, in order.
    private static string Describe(InputFrameSnapshot capture)
        => string.Join("\n", capture.Actions.Select(s =>
            $"{s.Action.Name} {s.Phase} down={s.IsInputDown} value={s.Value} presses={s.PressCount} " +
            $"releases={s.ReleaseCount} activations={s.ActivationCount} events={s.Events} log={s.EventLog.Count}"));

    // The frame's own answer to "is there a state" (GDScript's read status: NoState when there is none).
    private static bool HasState(InputFrame frame, EnhancedInputAction action) => frame.ScriptCall<ReadStatus>("get_read_status", action) != ReadStatus.NoState;

    private static string[] Names(InputFrameSnapshot capture) => capture.Actions.Select(s => s.Action.Name).ToArray();

    [Fact]
    public void BeforeTheFirstPublication_AUsersCaptureIsEmpty_HoweverTheRuntimeMoved()
    {
        using var rig = new UserRig();
        var jump = Make.Action("m_jump");
        rig.Add(Make.Context("game", Make.Bind(jump, Key.Space)));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick(3);

        var physics = rig.User.Physics;
        physics.Epoch.Should().Be(0UL);
        physics.Capture().Actions.Should().BeEmpty("the frame was made with the user, before it held any state");
        HasState(physics, jump).Should().BeFalse("the frame reads it as the capture lists it: no state");
        rig.User.CaptureTick().GetState(jump).Should().NotBeNull("the latest tick does hold it");
    }

    [Fact]
    public void BeforeTheFirstPublication_APlayersCaptureIsWhatItsFrameStartedWith()
    {
        using var rig = new Rig();
        var jump = Make.Action("m_seed_jump");
        var dash = Make.Action("m_seed_dash");
        rig.Add(Make.Context("game", Make.Bind(jump, Key.Space)));
        rig.Press(Key.Space).Tick();

        var frame = rig.Player.PhysicsFrame;   // made now: it starts with the latest tick
        var first = frame.Capture();
        first.Epoch.Should().Be(0UL);
        Names(first).Should().Equal("m_seed_jump");
        first.GetState(jump).IsInputDown.Should().BeTrue();

        rig.Add(Make.Context("more", Make.Bind(dash, Key.D)));
        rig.Release(Key.Space).Press(Key.D).Tick(2);
        Describe(frame.Capture()).Should().Be(Describe(first), "nothing was published since the frame was made");
        HasState(frame, dash).Should().BeFalse();
        frame.Capture().GetState(dash).Should().BeNull();

        rig.Player.PublishFrameIfUsed(InputLoop.Physics);
        var published = frame.Capture();
        Names(published).Should().Equal("m_seed_jump", "m_seed_dash");
        published.GetState(dash).IsInputDown.Should().BeTrue();
        published.GetState(jump).IsInputDown.Should().BeFalse();
    }

    [Fact]
    public void AnActionAddedBetweenPhysicsPublications_IsNotInThePhysicsCapture()
    {
        using var rig = new UserRig();
        var jump = Make.Action("m_add_jump");
        var dash = Make.Action("m_add_dash");
        rig.Add(Make.Context("game", Make.Bind(jump, Key.Space)));
        rig.Tick();
        rig.Host.PublishFrames(InputLoop.Physics);
        var physics = rig.User.Physics;
        var before = physics.Capture();
        Names(before).Should().Equal("m_add_jump");

        rig.Add(Make.Context("more", Make.Bind(dash, Key.D)));
        rig.User.Feed(Rig.KeyEvent(Key.D, true));
        rig.Tick(2);
        rig.User.CaptureTick().GetState(dash).Should().NotBeNull("the runtime holds it now");

        var again = physics.Capture();
        again.Epoch.Should().Be(before.Epoch);
        Describe(again).Should().Be(Describe(before), "physics did not publish since the action was added");
        again.GetState(dash).Should().BeNull();
        HasState(physics, dash).Should().BeFalse("the frame reads an action its publication did not hold as having no state");
        physics.IsInputDown(dash).Should().BeFalse();

        rig.Host.PublishFrames(InputLoop.Physics);
        var next = physics.Capture();
        Names(next).Should().Equal("m_add_jump", "m_add_dash");
        next.GetState(dash).IsInputDown.Should().BeTrue();
        HasState(physics, dash).Should().BeTrue();
    }

    [Fact]
    public void AContextRemovedBetweenPublications_ChangesNeitherTheListNorItsOrderNorAValue()
    {
        using var rig = new UserRig();
        var jump = Make.Action("m_remove_jump");
        var fire = Make.Action("m_remove_fire");
        var game = rig.User.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
        rig.Add(Make.Context("combat", Make.Bind(fire, Key.F)));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        rig.Host.PublishFrames(InputLoop.Physics);
        var physics = rig.User.Physics;
        var before = physics.Capture();
        Names(before).Should().Equal("m_remove_jump", "m_remove_fire");
        before.GetState(jump).IsInputDown.Should().BeTrue();

        game.Release();
        rig.Tick(4);   // jump is cut off, then retired: the runtime now lists it after fire
        IsRetired(rig.User, jump).Should().BeTrue();
        rig.User.CaptureTick().Actions.Select(s => s.Action.Name).Should().Equal("m_remove_fire", "m_remove_jump");

        var again = physics.Capture();
        Describe(again).Should().Be(Describe(before), "physics did not publish since the context was removed");
        physics.GetState(jump).IsInputDown.Should().BeTrue("the frame still reads its publication");

        rig.Host.PublishFrames(InputLoop.Physics);
        var next = physics.Capture();
        Names(next).Should().Equal("m_remove_fire", "m_remove_jump");
        next.GetState(jump).IsInputDown.Should().BeFalse();
    }

    [Fact]
    public void AnActionRetiredBetweenPublications_StaysAsItWas_AndOneMadeAndRetiredSinceIsLeftOut()
    {
        using var rig = new UserRig();
        var jump = Make.Action("m_retire_jump");
        var temp = Make.Action("m_retire_temp");
        jump.KeepBufferedWhenCanceled = true;
        var game = rig.User.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        rig.Host.PublishFrames(InputLoop.Physics);
        var physics = rig.User.Physics;
        var before = physics.Capture();
        before.GetState(jump).Phase.Should().Be(TriggerPhase.Triggered);

        rig.User.PushContext(Make.Context("menu"));
        game.Release();
        var temporary = rig.User.PushContext(Make.Context("temp", Make.Bind(temp, Key.T)));
        rig.Tick();
        temporary.Release();
        rig.Tick(4);
        IsRetired(rig.User, jump).Should().BeTrue();
        IsRetired(rig.User, temp).Should().BeTrue("made and retired since the publication");

        var again = physics.Capture();
        Describe(again).Should().Be(Describe(before));
        again.GetState(temp).Should().BeNull();
        HasState(physics, temp).Should().BeFalse("the publication held no state for it");
        physics.GetState(jump).Phase.Should().Be(TriggerPhase.Triggered);

        rig.Host.PublishFrames(InputLoop.Physics);
        var next = physics.Capture();
        Names(next).Should().BeEquivalentTo(new[] { "m_retire_jump", "m_retire_temp" }, "both are held, retired, at this publication");
        next.GetState(temp).Should().NotBeNull();
        HasState(physics, temp).Should().BeTrue();
        next.GetState(jump).Phase.Should().NotBe(TriggerPhase.Triggered);
        next.GetState(jump).ActivationCount.Should().Be(1UL, "a retired action keeps its history");
    }

    [Fact]
    public void RepeatedCapturesOfOneEpoch_AreEqual_WhateverTheRuntimeDidBetweenThem()
    {
        using var rig = new UserRig();
        var jump = Make.Action("m_repeat_jump");
        var move = Make.Action("m_repeat_move", ActionValueKind.Axis1D);
        var game = rig.User.PushContext(Make.Context("game", Make.Bind(jump, Key.Space), Make.Bind(move, Key.D)));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.User.Feed(Rig.KeyEvent(Key.D, true));
        rig.Tick();
        rig.Host.PublishFrames(InputLoop.Process);
        var process = rig.User.Process;
        var first = process.Capture();

        var texts = new List<string> { Describe(first) };
        rig.User.Feed(Rig.KeyEvent(Key.Space, false));
        rig.Tick();
        texts.Add(Describe(process.Capture()));
        rig.Add(Make.Context("extra", Make.Bind(Make.Action("m_repeat_extra"), Key.E)));
        rig.Tick();
        texts.Add(Describe(process.Capture()));
        game.Release();
        rig.Tick(4);
        texts.Add(Describe(process.Capture()));
        rig.Host.PublishFrames(InputLoop.Physics);   // the other loop's publication
        var last = process.Capture();
        texts.Add(Describe(last));

        last.Epoch.Should().Be(first.Epoch);
        (last.Tick, last.InputTime).Should().Be((first.Tick, first.InputTime));
        texts.Should().OnlyContain(t => t == texts[0]);
        Describe(first).Should().Be(texts[0], "a capture never changes");
    }

    [Fact]
    public void ProcessAndPhysicsCaptures_AreEachTheirOwnPublications()
    {
        using var rig = new UserRig();
        var jump = Make.Action("m_loops_jump");
        var dash = Make.Action("m_loops_dash");
        var game = rig.User.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));
        rig.Tick();
        rig.Host.PublishFrames(InputLoop.Physics);

        rig.Add(Make.Context("more", Make.Bind(dash, Key.D)));
        rig.Tick();
        rig.Host.PublishFrames(InputLoop.Process);

        var physics = rig.User.Physics.Capture();
        var process = rig.User.Process.Capture();
        Names(physics).Should().Equal("m_loops_jump");
        Names(process).Should().Equal("m_loops_jump", "m_loops_dash");

        game.Release();
        rig.Tick(4);
        rig.Host.PublishFrames(InputLoop.Physics);
        Names(rig.User.Physics.Capture()).Should().Equal("m_loops_dash", "m_loops_jump");
        Describe(rig.User.Process.Capture()).Should().Be(Describe(process), "process did not publish again");
        HasState(rig.User.Process, jump).Should().BeTrue();
    }

    // ------------------------------------------------------------------
    //  GDScript lookup: the user's rules over the capture's actions
    // ------------------------------------------------------------------

    [Fact]
    public void ACapturesLookup_TakesAnExactIdOverAnEarlierName_AndAFormerId()
    {
        using var rig = new UserRig();
        var named = Make.Action("dash");   // listed first, named what the other's id is
        named.Id = "m_lookup_named";
        var byId = Make.Action("Dash (id)");
        byId.Id = "dash";
        var renamed = Make.Action("Jump");
        renamed.Id = "jump_v2";
        renamed.FormerIds = new[] { "jump" };
        rig.Add(Make.Context("game", Make.Bind(named, Key.A), Make.Bind(byId, Key.B), Make.Bind(renamed, Key.C)));
        rig.Tick();
        rig.Host.PublishFrames(InputLoop.Process);
        var capture = rig.User.Process.Capture();
        Names(capture).Should().StartWith("dash", "the name match comes first in the capture");

        Assert.Same(byId, rig.User.FindAction("dash"));
        Assert.Same(byId, capture.Call("get_state", "dash").AsGodotDictionary()["action"].AsGodotObject());
        Assert.Same(renamed, rig.User.FindAction("jump"));
        Assert.Same(renamed, capture.Call("get_state", "jump").AsGodotDictionary()["action"].AsGodotObject());
        Assert.Same(named, capture.Call("get_state", "m_lookup_named").AsGodotDictionary()["action"].AsGodotObject());
        Assert.Same(renamed, rig.User.CaptureTick().Call("get_state", "jump").AsGodotDictionary()["action"].AsGodotObject());
    }

    [Fact]
    public void AnExactId_WinsOverAnotherActionsFormerId_InTheUsersLookupAndTheCaptures()
    {
        using var rig = new UserRig();
        var old = Make.Action("Old");   // indexed first, with a former id another action now has as its id
        old.Id = "m_old_v2";
        old.FormerIds = new[] { "m_shared" };
        var current = Make.Action("Current");
        current.Id = "m_shared";
        rig.Add(Make.Context("game", Make.Bind(old, Key.A), Make.Bind(current, Key.B)));
        rig.Tick();
        rig.Host.PublishFrames(InputLoop.Process);

        Assert.Same(current, rig.User.FindAction("m_shared"));
        Assert.Same(current, rig.User.Process.Capture().Call("get_state", "m_shared").AsGodotDictionary()["action"].AsGodotObject());
    }

    [Fact]
    public void AnAmbiguousName_IsRefusedByTheCapture_ExactlyAsByTheUser()
    {
        using var rig = new UserRig();
        var a = Make.Action("fire");
        a.Id = "m_fire_a";
        var b = Make.Action("fire");
        b.Id = "m_fire_b";
        rig.Add(Make.Context("one", Make.Bind(a, Key.A)));
        rig.Add(Make.Context("two", Make.Bind(b, Key.B)));
        rig.Tick();
        rig.Host.PublishFrames(InputLoop.Process);
        var capture = rig.User.Process.Capture();
        Assert.Throws<ArgumentException>(() => rig.User.FindAction("fire"));

        var log = new EngineErrorLog();
        OS.AddLogger(log);
        Variant user, captured, latest;
        try
        {
            user = rig.User.Call("get_state", "fire");
            captured = capture.Call("get_state", "fire");
            latest = rig.User.CaptureTick().Call("get_state", "fire");
        }
        finally { OS.RemoveLogger(log); }

        user.VariantType.Should().Be(Variant.Type.Nil);
        captured.VariantType.Should().Be(Variant.Type.Nil);
        latest.VariantType.Should().Be(Variant.Type.Nil);
        log.Entries.Should().HaveCount(3);
        log.Entries.Select(e => e.Message).Distinct().Should().ContainSingle("the same report, word for word")
            .Which.Should().Contain("\"fire\" names more than one action: use its id.");
        Assert.Same(a, capture.Call("get_state", "m_fire_a").AsGodotDictionary()["action"].AsGodotObject());
    }
}
