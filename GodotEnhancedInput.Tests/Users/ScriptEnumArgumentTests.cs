using System.Linq;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Enum arguments from scripts are 64-bit ints (the owner's U-C): a number the enum cannot hold is refused before
/// anything changes, never cut to its low bits (2^32 + 1 used to arrive as 1); valid values, sentinels (−1: the last
/// used device kind, the detected style; JoyButton.Invalid) and flag combinations (a key with modifiers) arrive as
/// they are.
/// </summary>
[Collection("Godot")]
public sealed class ScriptEnumArgumentTests
{
    private const long Wrapped = (1L << 32) + 1;   // 1 once cut to 32 bits

    private static string[] Errors(System.Action call)
    {
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try { call(); }
        finally { OS.RemoveLogger(log); }
        return log.Entries.Where(e => e.OnMainThread).Select(e => e.Message).ToArray();
    }

    private static (EnhancedInput Host, InputUser User, ActionBinding Key) Hosted()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var user = host.CreateUser(InputRoute.Manual());
        var jump = Make.Action("jump");
        var key = Make.Bind(jump, Key.Space);
        key.RebindId = "jump_key";
        user.PushContext(Make.Context("game", key));
        return (host, user, key);
    }

    [Fact]
    public void Rebind_RefusesAPolicyOrScopeTheEnumCannotHold_AndChangesNothing()
    {
        var (host, user, _) = Hosted();
        try
        {
            var rebinding = user.Rebinding;
            foreach (var (policy, scope) in new[] { (Wrapped, 0L), (0L, Wrapped), (-Wrapped, 0L) })
            {
                Variant answer = default;
                var errors = Errors(() => answer = rebinding.Call("rebind", "jump_key", "key:f", policy, scope));
                Assert.Equal(Variant.Type.Nil, answer.VariantType);
                Assert.Contains(errors, e => e.Contains("rebinding.rebind:", System.StringComparison.Ordinal) && e.Contains("Not a ", System.StringComparison.Ordinal));
                Assert.Equal("key:space", InputSourcePath.Format(user.Rebinding.GetSlot("jump_key").CurrentSource));
                Errors(() => answer = rebinding.Call("rebind_part", "jump_key", 0, "key:f", policy, scope));
                Assert.Equal(Variant.Type.Nil, answer.VariantType);
                Assert.Equal("key:space", InputSourcePath.Format(user.Rebinding.GetSlot("jump_key").CurrentSource));
            }
            // a valid policy and scope still rebind
            Assert.True(rebinding.Call("rebind", "jump_key", "key:f", (long)RebindConflictPolicy.Reject, (long)ConflictScope.SameContext).AsGodotDictionary()["applied"].AsBool());
            Assert.Equal("key:f", InputSourcePath.Format(user.Rebinding.GetSlot("jump_key").CurrentSource));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void FindConflicts_FeedAtStage_AndPublishFrames_RefuseNumbersTheirEnumCannotHold()
    {
        var (host, user, _) = Hosted();
        try
        {
            var found = default(Variant);
            Assert.Contains(Errors(() => found = user.Rebinding.Call("find_conflicts", "jump_key", "key:space", Wrapped)),
                e => e.Contains("find_conflicts", System.StringComparison.Ordinal));
            Assert.Empty(found.AsGodotArray());

            Assert.Contains(Errors(() => found = user.Call("feed_at_stage", Rig.KeyEvent(Key.Space, true), Wrapped)),
                e => e.Contains("no intake stage 4294967297", System.StringComparison.Ordinal));
            Assert.False(found.AsBool());
            host.Tick(Rig.Dt);
            Assert.False(user.IsInputDown(user.FindAction("jump")));   // nothing was fed

            var frame = user.Physics.Epoch;
            Assert.Contains(Errors(() => found = host.Call("publish_frames", Wrapped)), e => e.Contains("4294967297 is not an InputLoop", System.StringComparison.Ordinal));
            Assert.False(found.AsBool());
            Assert.Equal(frame, user.Physics.Epoch);
            Assert.True(host.Call("publish_frames", (long)InputLoop.Physics).AsBool());
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Prompts_RefuseAKindOrStyleTheEnumCannotHold_AndKeepTheirSentinels()
    {
        var (host, user, _) = Hosted();
        try
        {
            var prompts = user.Prompts;
            var answer = default(Variant);
            Assert.NotEmpty(Errors(() => answer = prompts.Call("list", "jump", Wrapped)));
            Assert.Empty(answer.AsGodotArray());
            Assert.NotEmpty(Errors(() => answer = prompts.Call("list_for", "jump", -1L, Wrapped)));
            Assert.Empty(answer.AsGodotArray());
            // −1: the last used kind and the detected style
            Assert.Empty(Errors(() => answer = prompts.Call("list_for", "jump", -1L, -1L)));
            Assert.Single(answer.AsGodotArray());
            Assert.Empty(Errors(() => answer = prompts.Call("list", "jump", (long)InputDeviceKind.KeyboardMouse)));
            Assert.Single(answer.AsGodotArray());
        }
        finally { host.Free(); }
    }

    [Fact]
    public void TriggerResistance_RefusesASideTheEnumCannotHold()
    {
        var (host, user, _) = Hosted();
        try
        {
            var answer = default(Variant);
            Assert.NotEmpty(Errors(() => answer = user.Haptics.Call("set_trigger_resistance", Wrapped, default(Variant))));
            Assert.False(answer.AsBool());
        }
        finally { host.Free(); }
    }

    [Fact]
    public void TheSharedCheck_KeepsFlagCombinationsAndSentinels_AndRefusesOnlyWhatTheEnumCannotHold()
    {
        long shiftA = (long)Key.A | (long)KeyModifierMask.MaskShift;
        Assert.Empty(Errors(() => Assert.True(ScriptArguments.Enum(shiftA, "m", "key", out Key key))));
        Assert.True(ScriptArguments.Enum(shiftA, "m", "key", out Key k) && (long)k == shiftA);
        Assert.True(ScriptArguments.Enum(-1, "m", "button", out JoyButton b) && b == JoyButton.Invalid);
        long events = (long)(ActionEvents.Started | ActionEvents.Triggered);
        Assert.True(ScriptArguments.Enum(events, "m", "events", out ActionEvents e) && (long)e == events);
        Assert.True(ScriptArguments.Enum(int.MaxValue, "m", "loop", out InputLoop _));   // held (C# decides whether it means anything)
        InputLoop refused = InputLoop.Process;
        Assert.Contains(Errors(() => Assert.False(ScriptArguments.Enum(Wrapped, "m", "loop", out refused))),
            m => m.Contains("m: loop is 4294967297, which a InputLoop cannot hold.", System.StringComparison.Ordinal));
        Assert.Equal(default, refused);
    }
}
