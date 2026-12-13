using Godot;

namespace GodotEnhancedInput.Tests.Rebinding;

/// <summary>
/// 1.0.0-alpha.6 made <see cref="RebindConflictPolicy.Reject"/> the default conflict policy (it was Allow), everywhere a
/// default can come from: <see cref="InputUserRebinding.Rebind"/> and <see cref="InputUserRebinding.RebindPart"/>
/// without a policy, a new <see cref="CaptureOptions"/>, <see cref="InputUserRebinding.BeginCapture"/> without
/// options, and GDScript <c>begin_capture</c> with no options or options that leave the policy out. (No resource saves
/// a conflict policy, and GDScript <c>rebind</c> and <c>rebind_part</c> take the policy as a required argument, so there
/// is no default to load or to leave out there.) Each test checks that the conflicting source is not bound, the slot
/// keeps its source, the profile is unchanged, and the result names the conflict.
/// </summary>
[Collection("Godot")]
public sealed class RejectByDefaultTests
{
    private sealed class Setup : System.IDisposable
    {
        public UserRig Rig { get; } = new();
        public EnhancedInputAction Jump { get; } = Make.Action("rd_jump");
        public EnhancedInputAction Fire { get; } = Make.Action("rd_fire");
        public EnhancedInputAction Move { get; } = Make.Action("rd_move", ActionValueKind.Axis2D);

        public Setup()
        {
            var context = Make.Context("rd_game");
            context.Add(Jump, InputSource.ForKey(Key.Space)).Rebindable("jump_key");
            context.Add(Fire, InputSource.ForKey(Key.F)).Rebindable("fire_key");
            context.Add(Move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D)).Rebindable("move_keys");
            Rig.Add(context).Tick();
        }

        public InputUser User => Rig.User;

        public void AssertUnchanged()
        {
            Assert.Equal(Key.Space, User.Rebinding.GetSlot("jump_key").CurrentSource.Key);
            Assert.False(User.Rebinding.GetSlot("jump_key").IsOverridden);
            Assert.Equal(Key.F, User.Rebinding.GetSlot("fire_key").CurrentSource.Key);
            Assert.Equal(0, User.Profiles.Current.Count);
        }

        public void Dispose() => Rig.Dispose();
    }

    private static void AssertRejected(RebindResult result, string conflictingSlot)
    {
        Assert.NotNull(result);
        Assert.False(result.Applied);
        Assert.False(string.IsNullOrEmpty(result.FailureReason));
        Assert.Contains(result.Conflicts, c => c.RebindId == conflictingSlot);
        Assert.Empty(result.ChangedSlots);
    }

    [Fact]
    public void Rebind_WithoutAPolicy_RejectsASourceAnotherSlotUses()
    {
        using var s = new Setup();
        int changed = 0;
        s.User.Rebinding.BindingsChanged += () => changed++;
        AssertRejected(s.User.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.F)), "fire_key");
        s.AssertUnchanged();
        Assert.Equal(0, changed);

        // A source nobody uses is still bound, and Allow still binds a conflicting one (both slots keep it).
        Assert.True(s.User.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J)).Applied);
        var allowed = s.User.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.F), RebindConflictPolicy.Allow);
        Assert.True(allowed.Applied);
        Assert.Contains(allowed.Conflicts, c => c.RebindId == "fire_key");
        Assert.Equal(Key.F, s.User.Rebinding.GetSlot("jump_key").CurrentSource.Key);
        Assert.Equal(Key.F, s.User.Rebinding.GetSlot("fire_key").CurrentSource.Key);

        // Clearing (a null source) has nothing to conflict with: Reject does not stop it.
        var cleared = s.User.Rebinding.Rebind("jump_key", null);
        Assert.True(cleared.Applied);
        Assert.Empty(cleared.Conflicts);
        Assert.True(s.User.Rebinding.GetSlot("jump_key").IsOverridden);
        Assert.Null(s.User.Rebinding.GetSlot("jump_key").CurrentSource);
    }

    [Fact]
    public void RebindPart_WithoutAPolicy_RejectsAPartAnotherSlotUses()
    {
        using var s = new Setup();
        var before = s.User.Rebinding.GetSlot("move_keys").CurrentSource.GetParts();
        AssertRejected(s.User.Rebinding.RebindPart("move_keys", 0, InputSource.ForKey(Key.Space)), "jump_key");
        s.AssertUnchanged();
        Assert.Equal(before[0].Key, s.User.Rebinding.GetSlot("move_keys").CurrentSource.GetParts()[0].Key);

        Assert.True(s.User.Rebinding.RebindPart("move_keys", 0, InputSource.ForKey(Key.Space), RebindConflictPolicy.Allow).Applied);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BeginCapture_WithoutOptionsOrWithNewOptions_RejectsAConflictingPress(bool newOptions)
    {
        using var s = new Setup();
        var capture = newOptions ? s.User.Rebinding.BeginCapture("jump_key", new CaptureOptions()) : s.User.Rebinding.BeginCapture("jump_key");
        Assert.NotNull(capture);
        InputSource completed = null;
        capture.Completed += source => completed = source;
        Assert.True(s.User.Feed(Rig.KeyEvent(Key.F, true)));

        // The capture ended with the press, and the rebind was refused: the handle says so through its Result.
        Assert.Equal(RebindCaptureStatus.Captured, capture.Status);
        Assert.Equal(Key.F, capture.Source.Key);
        Assert.Equal(Key.F, completed.Key);   // Completed fires for a refused press too: a menu must read Result
        AssertRejected(capture.Result, "fire_key");
        Assert.False(s.User.Rebinding.IsCapturing);
        s.AssertUnchanged();
    }

    private const string Source = """
        extends RefCounted

        func capture(user, options) -> Array:
            var c = user.rebinding.begin_capture("jump_key", options, -1)
            if c == null:
                return [false]
            user.feed(_key(KEY_F))
            return [true, c.get_status(), c.is_applied(), c.get_source().Key]

        func _key(code) -> InputEventKey:
            var e := InputEventKey.new()
            e.physical_keycode = code
            e.pressed = true
            return e
        """;

    [Theory]
    [InlineData("null", false)]
    [InlineData("empty", false)]
    [InlineData("other_keys", false)]
    [InlineData("allow", true)]
    public void GdscriptBeginCapture_RejectsAConflictingPress_UnlessItsOptionsAllowIt(string options, bool applied)
    {
        using var s = new Setup();
        var script = new GDScript { SourceCode = Source };
        Assert.Equal(Error.Ok, script.Reload());
        var runner = new RefCounted();
        runner.SetScript(script);
        // Built here, not in the attribute: discovery runs before the engine (a Godot Dictionary cannot exist yet).
        Variant arg = options switch
        {
            "null" => default,
            "empty" => new Godot.Collections.Dictionary(),
            "other_keys" => new Godot.Collections.Dictionary { ["joypad"] = false, ["wait_for_release"] = false },
            _ => new Godot.Collections.Dictionary { ["conflict_policy"] = (int)RebindConflictPolicy.Allow },
        };
        var r = runner.Call("capture", s.User, arg).AsGodotArray();
        Assert.True(r[0].AsBool(), "begin_capture should start");
        Assert.Equal((int)RebindCaptureStatus.Captured, r[1].AsInt32());
        Assert.Equal((long)Key.F, r[3].AsInt64());
        Assert.Equal(applied, r[2].AsBool());
        if (applied)
        {
            Assert.Equal(Key.F, s.User.Rebinding.GetSlot("jump_key").CurrentSource.Key);   // Allow still binds it
            return;
        }
        s.AssertUnchanged();
    }
}
