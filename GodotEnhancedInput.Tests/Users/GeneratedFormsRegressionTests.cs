using System.Linq;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Script answers that generation changed and the owner's Step 4 review restored to what the hand-written forms gave at
/// 412ac615 (every parity row and every hostile-argument call compared between the two): a query on a closed user, a
/// closed user's change reported as closed before an action or context is looked up, a closed tester's tick_for, and
/// (decision 4) a closed tester's add_device, feed, get_host and get_user and haptics.play_on's argument-first order.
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
    // Decision 4: a closed tester reports itself closed before it looks at the device type or the event, as the
    // hand-written forms did (412ac615); open, the argument is still refused as before.
    [Fact]
    public void AClosedTester_ReportsItselfClosed_BeforeTheDeviceTypeOrTheEvent()
    {
        using var tester = new InputTester();
        foreach (var (method, args, refused) in new (string, Variant[], Variant.Type)[]
                 {
                     ("add_device", new Variant[] { default, "", "" }, Variant.Type.Nil),
                     ("feed", new Variant[] { default }, Variant.Type.Bool),
                 })
        {
            Variant open = default;
            var openErrors = Errors(() => open = tester.Call(method, args));
            Assert.Equal(refused, open.VariantType);
            Assert.False(open.AsBool(), method);
            Assert.DoesNotContain("closed", Assert.Single(openErrors));
        }
        Assert.True(tester.Call("feed", new InputEventKey { Keycode = Key.A, Pressed = true }).AsBool());
        Assert.NotNull(tester.Call("add_device", "gamepad", "", "").AsGodotObject());

        tester.Close();
        foreach (var (method, args) in new (string, Variant[])[]
                 {
                     ("add_device", new Variant[] { default, "", "" }),
                     ("add_device", new Variant[] { "gamepad", "", "" }),
                     ("feed", new Variant[] { default }),
                     ("feed", new Variant[] { new InputEventKey { Keycode = Key.A, Pressed = true } }),
                 })
        {
            Variant answer = default;
            var errors = Errors(() => answer = tester.Call(method, args));
            Assert.False(answer.AsBool(), method);
            Assert.Equal($"[GodotEnhancedInput] tester.{method}: the tester is closed.", Assert.Single(errors).Trim());
        }
    }

    // Decision 4: get_host and get_user are reads; a closed tester answers null without printing, as at 412ac615.
    [Fact]
    public void AClosedTester_AnswersNullHostAndUser_Quietly()
    {
        using var tester = new InputTester();
        Assert.Same(tester.Host, tester.Call("get_host").AsGodotObject());
        Assert.Same(tester.User, tester.Call("get_user").AsGodotObject());
        tester.Close();
        Assert.Throws<System.ObjectDisposedException>(() => tester.Host);
        foreach (var method in new[] { "get_host", "get_user" })
        {
            Variant answer = default;
            Assert.Empty(Errors(() => answer = tester.Call(method)));
            Assert.Equal(Variant.Type.Nil, answer.VariantType);
        }
    }

    // Decision 4: play_on looks at the effect first, so a missing effect is reported as such whatever the user's state;
    // with an effect, a closed user is reported closed.
    [Fact]
    public void PlayOn_ReportsAMissingEffect_BeforeAClosedUser()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var haptics = user.Haptics;
            var effect = new HapticEffect { Duration = 0.1f };
            foreach (var closed in new[] { false, true })
            {
                if (closed) user.Close();
                Variant answer = default;
                var errors = Errors(() => answer = haptics.Call("play_on", default(Variant), default(Variant), 1.0, false));
                Assert.Equal(Variant.Type.Nil, answer.VariantType);
                Assert.Equal("[GodotEnhancedInput] haptics.play_on: no effect.", Assert.Single(errors).Trim());
            }
            Variant late = default;
            var lateErrors = Errors(() => late = haptics.Call("play_on", default(Variant), effect, 1.0, false));
            Assert.Equal(Variant.Type.Nil, late.VariantType);
            Assert.Contains("closed", Assert.Single(lateErrors));
            Assert.DoesNotContain("effect", lateErrors[0]);
        }
        finally { host.Free(); }
    }
}
