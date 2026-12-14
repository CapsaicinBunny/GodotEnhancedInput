using System.Linq;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Script answers that generation changed and the owner's Step 4 review restored to what the hand-written forms gave at
/// 412ac615 (every parity row and every hostile-argument call compared between the two): a query on a closed user, a
/// closed user's change reported as closed before an action or context is looked up, and a closed tester's tick_for.
/// </summary>
[Collection("Godot")]
public sealed class GeneratedFormsRegressionTests
{
    private static string[] Errors(System.Action call)
    {
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try { call(); }
        finally { OS.RemoveLogger(log); }
        return log.Entries.Where(e => e.OnMainThread).Select(e => e.Message).ToArray();
    }

    [Fact]
    public void ContextPriority_OnAClosedUser_IsAQuery_AnsweredAsCSharpAnswersIt()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var game = Make.Context("game", Make.Bind(Make.Action("jump"), InputSource.Nothing()));
            user.PushContext(game);
            Assert.Equal(0, user.Call("get_context_priority", game).AsInt32());
            user.Close();
            Assert.Null(user.GetContextPriority(game));
            Variant answer = default;
            Assert.Empty(Errors(() => answer = user.Call("get_context_priority", game)));
            Assert.Equal(Variant.Type.Nil, answer.VariantType);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AClosedUsersFeature_ReportsTheUserClosed_NotAnUnknownName()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("jump");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(jump, InputSource.Nothing())));
            var ownership = user.Ownership;
            var settings = user.Settings;
            var rebinding = user.Rebinding;
            user.Close();
            foreach (var (call, method) in new (System.Func<Variant>, string)[]
                     {
                         (() => ownership.Call("clear", "jump"), "ownership.clear"),
                         (() => ownership.Call("select_injection", "jump"), "ownership.select_injection"),
                         (() => settings.Call("set_hold_to_toggle", "jump", true), "settings.set_hold_to_toggle"),
                         (() => rebinding.Call("register_context", "game"), "rebinding.register_context"),
                         (() => rebinding.Call("unregister_context", "game"), "rebinding.unregister_context"),
                     })
            {
                Variant answer = default;
                var errors = Errors(() => answer = call());
                Assert.False(answer.AsBool(), method);
                Assert.Equal($"[GodotEnhancedInput] {method}: the user is not open.", Assert.Single(errors).Trim());
            }
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AClosedTester_RefusesTickFor_EvenATimeThatTicksNothing()
    {
        using var tester = new InputTester();
        Assert.True(tester.Call("tick_for", 0.0).AsBool());
        tester.Close();
        Variant answer = default;
        var errors = Errors(() => answer = tester.Call("tick_for", 0.0));
        Assert.False(answer.AsBool());
        Assert.Contains("tester.tick_for", Assert.Single(errors));
    }

    // rebind and rebind_part report, as the hand-written forms did: a closed user, then an undefined policy or scope,
    // then the source path (the adapter had parsed the path first).
    [Fact]
    public void Rebind_ReportsAnUndefinedPolicy_BeforeABadSourcePath()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var rebinding = user.Rebinding;
            foreach (var (method, args) in new (string, Variant[])[]
                     {
                         ("rebind", new Variant[] { "jump", "no such path ///", 99, 0 }),
                         ("rebind_part", new Variant[] { "jump", 0, "no such path ///", 99, 0 }),
                     })
            {
                Variant answer = default;
                var errors = Errors(() => answer = rebinding.Call(method, args));
                Assert.Equal(Variant.Type.Nil, answer.VariantType);
                Assert.Contains("RebindConflictPolicy", Assert.Single(errors));
            }
        }
        finally { host.Free(); }
    }
}
