using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// The stage a GDScript writes: a <see cref="PredicateCondition"/> with a <see cref="Callable"/> that takes a
/// <see cref="RuleScope"/> (GDScript cannot subclass the C# stage types). One predicate shared by two users is asked for
/// each with its own scope; a runtime error in the script holds false, is reported by Godot and never escapes into the
/// tick; a non-bool result is read with Godot's truthiness; the script releasing its own context or closing its user
/// from inside the call cuts the action off like the C# API does.
/// </summary>
[Collection("Godot")]
public sealed class ScriptedStageSafetyTests
{
    private const string Source = """
        extends RefCounted
        var mode := "aim"
        var asked := []
        var hold = null
        var result = true
        func check(scope):
            var user = scope.user()
            asked.append(user)
            match mode:
                "aim":
                    return scope.held("sss_aim")
                "error":
                    var nothing = null
                    return nothing.no_such_method()
                "result":
                    return result
                "release":
                    if hold != null and hold.is_active():
                        hold.release()
                    return true
                "close":
                    if user.is_open():
                        user.close()
                    return true
            return false
        """;

    private sealed class World : IDisposable
    {
        public readonly EnhancedInput Host = new() { IsMainHost = false, TickMode = TickMode.Manual };
        public readonly RefCounted Runner = new();
        public readonly PredicateCondition Predicate;

        public World()
        {
            var script = new GDScript { SourceCode = Source };
            Assert.Equal(Error.Ok, script.Reload());
            Runner.SetScript(script);
            Predicate = new PredicateCondition { Callable = new Callable(Runner, "check") };
        }

        public void Tick() => Host.Tick(Rig.Dt);

        public string Mode
        {
            set => Runner.Set("mode", value);
        }

        public void Dispose()
        {
            Predicate.Callable = default;
            Runner.Set("asked", new Godot.Collections.Array());
            Runner.Set("hold", default(Variant));
            Runner.Dispose();
            if (GodotObject.IsInstanceValid(Host)) Host.Free();
        }
    }

    [Fact]
    public void OneGDScriptPredicate_SharedByTwoUsers_IsAskedWithEachUser_AndReadsThatUsersActions()
    {
        using var w = new World();
        var aim = Make.Action("sss_aim");
        var fire = Make.Action("sss_fire");
        var context = Make.Context("sss_shared", Make.Bind(fire, Key.F, new ConditionTrigger { Condition = w.Predicate }), Make.Bind(aim, Key.Q));
        var first = w.Host.CreateUser(InputRoute.Manual());
        var second = w.Host.CreateUser(InputRoute.Manual());
        first.PushContext(context);
        second.PushContext(context);
        w.Tick();
        first.Feed(Rig.KeyEvent(Key.F, true));
        first.Feed(Rig.KeyEvent(Key.Q, true));
        second.Feed(Rig.KeyEvent(Key.F, true));
        w.Tick();
        first.IsTriggered(fire).Should().BeTrue("the first user holds aim");
        second.IsTriggered(fire).Should().BeFalse("the shared script reads the second user's own aim, which is up");
        var asked = w.Runner.Get("asked").AsGodotArray().Select(v => v.AsGodotObject()).ToList();
        asked.Should().Contain(first).And.Contain(second).And.OnlyContain(u => u == first || u == second);
    }

    [Fact]
    public void AGDScriptPredicate_WithARuntimeError_HoldsFalse_IsReported_AndNeverThrowsIntoTheTick()
    {
        using var w = new World();
        var fire = Make.Action("sss_error_fire");
        var bystander = Make.Action("sss_error_bystander");
        var user = w.Host.CreateUser(InputRoute.Manual());
        user.PushContext(Make.Context("sss_error", Make.Bind(fire, Key.F, new ConditionTrigger { Condition = w.Predicate }), Make.Bind(bystander, Key.B)));
        w.Tick();
        w.Mode = "error";
        user.Feed(Rig.KeyEvent(Key.F, true));
        user.Feed(Rig.KeyEvent(Key.B, true));
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            var tick = () => w.Tick();
            tick.Should().NotThrow("a script error stays in the script");
        }
        finally { OS.RemoveLogger(log); }
        log.Entries.Should().Contain(e => e.Message.Contains("no_such_method") || e.Message.Contains("null instance") || e.Message.Contains("Nil"),
            "Godot reports the script's error");
        user.IsTriggered(fire).Should().BeFalse("the failed call's result (null) holds false");
        user.IsTriggered(bystander).Should().BeTrue("the user's other actions are evaluated in the same tick");

        w.Mode = "result";
        w.Tick();
        user.IsTriggered(fire).Should().BeTrue("the next call that works decides again");
    }

    [Theory]
    [InlineData("int_one", true)]
    [InlineData("int_zero", false)]
    [InlineData("null", false)]
    [InlineData("string_no", true)]   // Godot's truthiness: a non-empty string is true, whatever it says
    [InlineData("empty_string", false)]
    public void AGDScriptPredicate_ReturningANonBool_IsReadWithGodotsTruthiness(string result, bool holds)
    {
        using var w = new World();
        var fire = Make.Action("sss_truthy_" + result);
        var user = w.Host.CreateUser(InputRoute.Manual());
        user.PushContext(Make.Context("sss_truthy", Make.Bind(fire, Key.F, new ConditionTrigger { Condition = w.Predicate })));
        w.Mode = "result";
        Variant value = result switch
        {
            "int_one" => 1,
            "int_zero" => 0,
            "string_no" => "no",
            "empty_string" => string.Empty,
            _ => default,
        };
        w.Runner.Set("result", value);
        user.Feed(Rig.KeyEvent(Key.F, true));
        w.Tick();
        user.IsTriggered(fire).Should().Be(holds);
    }

    [Fact]
    public void AGDScriptPredicate_ReleasingItsOwnContext_FromInside_CutsTheActionOff()
    {
        using var w = new World();
        var fire = Make.Action("sss_release_fire");
        var user = w.Host.CreateUser(InputRoute.Manual());
        var hold = user.PushContext(Make.Context("sss_release", Make.Bind(fire, Key.F, new ConditionTrigger { Condition = w.Predicate })));
        var events = new List<string>();
        user.On(fire, ActionEvents.Started | ActionEvents.Triggered | ActionEvents.Completed | ActionEvents.Canceled,
            e => events.Add(e.EndReason is { } r ? $"{e.Event}:{r}" : e.Event.ToString()));
        w.Tick();
        w.Runner.Set("hold", hold);
        w.Mode = "release";
        user.Feed(Rig.KeyEvent(Key.F, true));
        var tick = () => w.Tick();
        tick.Should().NotThrow();
        hold.IsActive.Should().BeFalse();
        events.Should().Equal("Started", "Triggered", "Canceled:ContextRemoved");
        w.Tick();
        events.Should().HaveCount(3);
    }

    [Fact]
    public void AGDScriptPredicate_ClosingItsOwnUser_FromInside_ClosesIt_AndTheHostGoesOn()
    {
        using var w = new World();
        var fire = Make.Action("sss_close_fire");
        var closing = w.Host.CreateUser(InputRoute.Manual());
        var other = w.Host.CreateUser(InputRoute.Manual());
        closing.PushContext(Make.Context("sss_close", Make.Bind(fire, Key.F, new ConditionTrigger { Condition = w.Predicate })));
        other.PushContext(Make.Context("sss_close_other", Make.Bind(fire, Key.F)));
        w.Tick();
        w.Mode = "close";
        closing.Feed(Rig.KeyEvent(Key.F, true));
        other.Feed(Rig.KeyEvent(Key.F, true));
        var tick = () => w.Tick();
        tick.Should().NotThrow();
        closing.IsOpen.Should().BeFalse();
        other.IsTriggered(fire).Should().BeTrue();
        int asked = w.Runner.Get("asked").AsGodotArray().Count;
        w.Tick();
        w.Runner.Get("asked").AsGodotArray().Count.Should().Be(asked, "a closed user's predicate is not asked again");
    }
}
