using FluentAssertions;
using Godot;
using GodotEnhancedInput.Tests.Core;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Context options left out are not the same as options given (<see cref="ContextConflict.Options"/>): a push that asks
/// for nothing joins any activation without a conflict, while one that asks for the defaults, explicitly, is told when
/// the activation it joined ignores held sources. The same through every member of the push family (push, switch,
/// forced switch, a scope, the generated wrappers) and in GDScript, where null asks for nothing and a Dictionary, even
/// <c>{}</c>, asks for exactly its options. Also: a forced switch of a context into itself, and a conflict once the
/// priority was settled, from GDScript.
/// </summary>
[Collection("Godot")]
public sealed class ContextOptionIntentTests
{
    private static readonly ContextOptions Ignoring = new() { IgnoreHeldSourcesUntilReleased = true };
    private static readonly ContextOptions Defaults = new() { IgnoreHeldSourcesUntilReleased = false };

    private static EnhancedInput Host() => new() { TickMode = TickMode.Manual };

    [Fact]
    public void ExplicitDefaults_ConflictWithAnActivationThatIgnoresHeldSources_WhereLeavingThemOutDoesNot()
    {
        var host = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var menu = Make.Context("menu");
            user.PushContext(menu, 5, Ignoring).Conflict.Should().Be(ContextConflict.None, "it started the activation");

            user.PushContext(menu).Conflict.Should().Be(ContextConflict.None, "options left out ask for nothing");
            user.PushContext(menu, 5, null).Conflict.Should().Be(ContextConflict.None);
            user.PushContext(menu, 5, Defaults).Conflict.Should().Be(ContextConflict.Options, "IgnoreHeldSourcesUntilReleased = false, asked for and not applied");
            user.PushContext(menu, 5, new ContextOptions()).Conflict.Should().Be(ContextConflict.Options, "new ContextOptions() asks for the defaults");
            user.PushContext(menu, 5, Ignoring).Conflict.Should().Be(ContextConflict.None, "the options it has");
            user.PushContext("menu", 5, Defaults).Conflict.Should().Be(ContextConflict.Options, "by name as well");

            // An activation with the defaults: asking for them explicitly gets them; asking to ignore does not.
            var plain = Make.Context("plain");
            user.PushContext(plain, 1);
            user.PushContext(plain, 1, Defaults).Conflict.Should().Be(ContextConflict.None);
            user.PushContext(plain, 1).Conflict.Should().Be(ContextConflict.None);
            user.PushContext(plain, 1, Ignoring).Conflict.Should().Be(ContextConflict.Options);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void SwitchesAndScopes_TellExplicitDefaultsFromNone()
    {
        var host = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var menu = Make.Context("menu");
            var game = Make.Context("game");
            var other = Make.Context("other");
            user.PushContext(menu, 2, Ignoring);

            user.SwitchContext(user.PushContext(game), menu).Conflict.Should().Be(ContextConflict.None);
            user.SwitchContext(user.PushContext(game), menu, null, Defaults).Conflict.Should().Be(ContextConflict.Options);
            user.SwitchContext(user.PushContext(game), menu, null, Ignoring).Conflict.Should().Be(ContextConflict.None);

            user.ForceSwitchContext(other, menu).Conflict.Should().Be(ContextConflict.None, "joining the activation, asking for nothing");
            user.ForceSwitchContext(other, menu, 2, Defaults).Conflict.Should().Be(ContextConflict.Options);

            var scope = user.CreateScope();
            scope.PushContext(menu).Conflict.Should().Be(ContextConflict.None);
            scope.PushContext(menu, null, Defaults).Conflict.Should().Be(ContextConflict.Options);
            scope.PushContext(menu, null, Ignoring).Conflict.Should().Be(ContextConflict.None);
            scope.Release();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void GeneratedWrappers_PassOptionsLeftOutAsNone()
    {
        var host = Host();
        try
        {
            var config = CodeGenCoverageTests.ClashConfig();
            var input = new ClashInput(config);
            var user = host.CreateUser(InputRoute.Manual());
            user.LoadConfiguration(config);
            input.Main.Push(user, null, Ignoring).Conflict.Should().Be(ContextConflict.None);

            input.Main.Push(user).Conflict.Should().Be(ContextConflict.None, "Push(user) asks for no options");
            input.Main.Push(user, null, null).Conflict.Should().Be(ContextConflict.None);
            input.Main.Push(user, null, Defaults).Conflict.Should().Be(ContextConflict.Options);
            var view = input.For2(user);
            view.PushMain().Conflict.Should().Be(ContextConflict.None);
            view.PushMain(options: new ContextOptions()).Conflict.Should().Be(ContextConflict.Options);
        }
        finally { host.Free(); }
    }

    // A new activation takes the options given; left out, the defaults.
    [Fact]
    public void ANewActivation_TakesTheOptionsGiven_OrTheDefaults()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var held = Make.Context("held", Make.Bind(jump, Key.Space));
            var user = host.CreateUser(InputRoute.Manual());
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);

            var ignoring = user.PushContext(held, null, Ignoring);
            host.Tick(Rig.Dt);
            user.IsTriggered(jump).Should().BeFalse("the key held when it was pushed reads as released");
            ignoring.Release();
            host.Tick(Rig.Dt);

            user.PushContext(held);
            host.Tick(Rig.Dt);
            user.IsTriggered(jump).Should().BeTrue("left out, the options are the defaults");
        }
        finally { host.Free(); }
    }

    private const string Source = """
        extends RefCounted

        func pushes(user, menu) -> Dictionary:
            var first = user.push_context_at(menu, 4, {"ignore_held_sources_until_released": true})
            return {
                "first": first.get_conflict(),
                "plain_push": user.push_context(menu).get_conflict(),
                "null": user.push_context_at(menu, null, null).get_conflict(),
                "explicit_false": user.push_context_at(menu, null, {"ignore_held_sources_until_released": false}).get_conflict(),
                "empty": user.push_context_at(menu, null, {}).get_conflict(),
                "explicit_true": user.push_context_at(menu, null, {"ignore_held_sources_until_released": true}).get_conflict(),
                "switch_null": user.switch_context_at(user.push_context("game"), menu, null, null).get_conflict(),
                "switch_empty": user.switch_context_at(user.push_context("game"), menu, null, {}).get_conflict(),
                "force_null": user.force_switch_context_at("other", menu, null, null).get_conflict(),
                "force_false": user.force_switch_context_at("other", menu, null, {"ignore_held_sources_until_released": false}).get_conflict(),
            }

        func scope_pushes(scope, menu) -> Dictionary:
            return {
                "null": scope.push_context_at(menu, null, null).get_conflict(),
                "empty": scope.push_context_at(menu, null, {}).get_conflict(),
                "explicit_true": scope.push_context_at(menu, null, {"ignore_held_sources_until_released": true}).get_conflict(),
            }

        func restart(user, game) -> Dictionary:
            var a = user.push_context_at(game, 2, null)
            var b = user.push_context(game)
            var again = user.force_switch_context_at(game, game, 6, null)
            return {
                "a": a.is_active(),
                "b": b.is_active(),
                "again": again.is_active(),
                "conflict": again.get_conflict(),
                "priority": user.get_context_priority(game),
            }

        func settle(user, game) -> Dictionary:
            user.push_context_at(game, 10, null)
            var late = user.push_context_at(game, 20, null)
            var before = late.get_conflict()
            var settled = user.set_context_priority(game, 20)
            return {"before": before, "settled": settled, "after": late.get_conflict(), "priority": user.get_context_priority(game)}
        """;

    private static GodotObject Script()
    {
        var script = new GDScript { SourceCode = Source };
        Assert.Equal(Error.Ok, script.Reload());
        var reader = new RefCounted();
        reader.SetScript(script);
        return reader;
    }

    private static int Conflict(Godot.Collections.Dictionary result, string key)
    {
        Assert.True(result.ContainsKey(key), key);
        Assert.True(result[key].VariantType == Variant.Type.Int, $"{key} is {result[key].VariantType}: the push failed");
        return result[key].AsInt32();
    }

    [Fact]
    public void Gdscript_NullOptionsAskForNothing_AndADictionaryAsksForExactlyItsOptions()
    {
        var host = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var config = new EnhancedInputConfig();
            var menu = Make.Context("menu");
            config.Contexts.Add(menu);
            config.Contexts.Add(Make.Context("game"));
            config.Contexts.Add(Make.Context("other"));
            user.LoadConfiguration(config);
            var script = Script();

            var result = script.Call("pushes", user, menu).AsGodotDictionary();
            const int none = (int)ContextConflict.None, options = (int)ContextConflict.Options;
            Conflict(result, "first").Should().Be(none);
            Conflict(result, "plain_push").Should().Be(none);
            Conflict(result, "null").Should().Be(none, "null options ask for nothing");
            Conflict(result, "explicit_false").Should().Be(options, "false, asked for and not applied");
            Conflict(result, "empty").Should().Be(options, "{} asks for the defaults");
            Conflict(result, "explicit_true").Should().Be(none);
            Conflict(result, "switch_null").Should().Be(none);
            Conflict(result, "switch_empty").Should().Be(options);
            Conflict(result, "force_null").Should().Be(none);
            Conflict(result, "force_false").Should().Be(options);

            var scope = user.CreateScope();
            var scoped = script.Call("scope_pushes", scope, menu).AsGodotDictionary();
            Conflict(scoped, "null").Should().Be(none);
            Conflict(scoped, "empty").Should().Be(options);
            Conflict(scoped, "explicit_true").Should().Be(none);
            scope.Release();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Gdscript_ForceSwitchingAContextIntoItself_EndsEveryHold_AndSettlingAPriorityKeepsTheConflict()
    {
        var host = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var script = Script();

            var restart = script.Call("restart", user, Make.Context("game")).AsGodotDictionary();
            restart["a"].AsBool().Should().BeFalse("every hold on the context ends");
            restart["b"].AsBool().Should().BeFalse();
            restart["again"].AsBool().Should().BeTrue("the returned handle holds the new activation");
            restart["conflict"].AsInt32().Should().Be((int)ContextConflict.None, "a fresh activation, at the asked priority");
            restart["priority"].AsInt32().Should().Be(6);

            var settle = script.Call("settle", user, Make.Context("level")).AsGodotDictionary();
            settle["before"].AsInt32().Should().Be((int)ContextConflict.Priority);
            settle["settled"].AsBool().Should().BeTrue();
            settle["priority"].AsInt32().Should().Be(20);
            settle["after"].AsInt32().Should().Be((int)ContextConflict.Priority, "the push's result, not the activation's state");
        }
        finally { host.Free(); }
    }

    // In C#: the forced switch of a context into itself ends its activation for every holder and starts a new one
    // with the options given (ApiCleanupCoverageTests covers the holds and the priority).
    [Fact]
    public void ForceSwitchingAContextIntoItself_StartsTheNewActivationWithTheOptionsGiven()
    {
        var host = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var game = Make.Context("game");
            var holder = user.PushContext(game, 3, Ignoring);
            var again = user.ForceSwitchContext(game, game);
            holder.IsActive.Should().BeFalse();
            again.Conflict.Should().Be(ContextConflict.None);
            user.GetContextPriority(game).Should().Be(game.DefaultPriority, "without a priority, the context's default");
            user.PushContext(game, null, Defaults).Conflict.Should().Be(ContextConflict.None, "the new activation has the defaults: the old options went with it");
            user.PushContext(game, null, Ignoring).Conflict.Should().Be(ContextConflict.Options);
        }
        finally { host.Free(); }
    }
}
