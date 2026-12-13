using System.Collections.Generic;
using System.IO;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// A user's settings object since 1.0.0-alpha.6 (<see cref="InputUser.Settings"/>, GDScript <c>user.settings</c>): where
/// a value comes from (the profile, then the active control scheme, then the configuration, then the fallback), what a
/// change notifies, that it is saved with the profile, that two users never share one, how a closed user answers, and
/// that GDScript answers what C# does.
/// </summary>
[Collection("Godot")]
public sealed class UserSettingsTests
{
    [Fact]
    public void ReadsAndChanges_OfValuesAndFlags()
    {
        // The order of the defaults (profile, scheme, configuration, fallback) is UserFeatureCoverageTests'
        // Modes_Settings_GoProfileThenModeThenConfigurationThenFallback and Alpha5FixtureTests' profile tests.
        using var rig = new UserRig();
        var s = rig.User.Settings;
        Assert.Same(s, rig.User.Settings);   // one object per user
        Assert.Same(rig.User, s.User);
        Assert.Equal(0.0, s.GetValue("unset"));
        Assert.Equal(2.5, s.GetValue("unset", 2.5));
        Assert.Equal(1.5, s.GetValue(null, 1.5));   // a read never throws for a name
        Assert.False(s.Remove("unset"));

        // A flag is a value of 1 or 0; a stored 0 is off, not unset, and any other value reads as on.
        s.SetFlag("aim_assist", true);
        Assert.Equal(1.0, s.GetValue("aim_assist"));
        s.SetFlag("aim_assist", false);
        Assert.Equal(0.0, s.GetValue("aim_assist", 5));
        Assert.False(s.GetFlag("aim_assist", true));
        s.SetValue("aim_assist", -0.5);
        Assert.True(s.GetFlag("aim_assist"));
        Assert.True(s.Remove("aim_assist"));

        // A value that is not a finite number, or a missing name, is refused and stores nothing.
        Assert.Throws<System.ArgumentOutOfRangeException>(() => s.SetValue("x", double.NaN));
        Assert.Throws<System.ArgumentOutOfRangeException>(() => s.SetValue("x", double.NegativeInfinity));
        Assert.Throws<System.ArgumentNullException>(() => s.SetValue(null, 1));
        Assert.Throws<System.ArgumentException>(() => s.SetFlag("", true));
        Assert.Empty(rig.User.Profiles.Current.SettingNames);
    }

    [Fact]
    public void ASettingChange_RaisesBindingsChanged_AndAnUnchangedRemoveRaisesNothing()
    {
        // The settings object has no signal of its own: a change reaches listeners as the profile's change
        // (InputUserRebinding.BindingsChanged, InputProfile.Changed), once per change.
        using var rig = new UserRig();
        var s = rig.User.Settings;
        int bindings = 0, profile = 0;
        rig.User.Rebinding.BindingsChanged += () => bindings++;
        rig.User.Profiles.Current.Changed += () => profile++;
        s.SetValue("speed", 2);
        s.SetFlag("invert", true);
        Assert.True(s.Remove("speed"));
        Assert.False(s.Remove("speed"));
        Assert.Equal(3, bindings);
        Assert.Equal(3, profile);
    }

    [Fact]
    public void ASettingChange_WhileAnActionIsHeld_DoesNotEndIt()
    {
        // A slider moved while the player holds a key (a sensitivity, during play) must not cut the held action, though
        // the change goes through the profile like a rebind does.
        var hold = Make.Action("set_hold");
        using var rig = new UserRig();
        rig.Add(Make.Context("set_ctx", Make.Bind(hold, Key.H))).Tick();
        rig.User.Feed(Rig.KeyEvent(Key.H, true));
        rig.Tick();
        Assert.True(rig.User.IsTriggered(hold));
        int ended = 0;
        using var a = rig.User.OnCompleted(hold, () => ended++);
        using var b = rig.User.OnCanceled(hold, () => ended++);
        rig.User.Settings.SetValue("speed", 2);
        rig.Tick();
        rig.User.Settings.SetFlag("invert", true);
        rig.Tick();
        Assert.True(rig.User.IsTriggered(hold));
        Assert.Equal(0, ended);
    }

    [Fact]
    public void Settings_AreSavedAndLoadedWithTheProfile()
    {
        var crouch = Make.Action("set_save_crouch");
        string dir = Path.Combine(Path.GetTempPath(), "gei-settings-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "p.json").Replace('\\', '/');
        try
        {
            using (var rig = new UserRig())
            {
                rig.User.Settings.SetValue("speed", 0.375);
                rig.User.Settings.SetFlag("invert", true);
                rig.User.Settings.SetHoldToToggle(crouch, true);
                Assert.Equal(Error.Ok, rig.User.Profiles.Save(path));
            }
            using var again = new UserRig();
            Assert.Equal(ProfileLoadStatus.Loaded, again.User.Profiles.Load(path));
            Assert.Equal(0.375, again.User.Settings.GetValue("speed"));
            Assert.True(again.User.Settings.GetFlag("invert"));
            Assert.True(again.User.Settings.IsHoldToToggle(crouch));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void TwoUsers_HaveSettingsOfTheirOwn()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var crouch = Make.Action("set_iso_crouch");
            var a = host.CreateUser(InputRoute.Manual());
            var b = host.CreateUser(InputRoute.Manual());
            Assert.NotSame(a.Settings, b.Settings);
            Assert.NotSame(a.Profiles.Current, b.Profiles.Current);
            a.Settings.SetValue("speed", 4);
            a.Settings.SetFlag("invert", true);
            a.Settings.SetHoldToToggle(crouch, true);
            Assert.Equal(0.0, b.Settings.GetValue("speed"));
            Assert.False(b.Settings.GetFlag("invert"));
            Assert.False(b.Settings.IsHoldToToggle(crouch));
            b.Settings.SetValue("speed", 1);
            Assert.Equal(4.0, a.Settings.GetValue("speed"));
            Assert.True(b.Settings.Remove("speed"));
            Assert.Equal(4.0, a.Settings.GetValue("speed"));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void OnAClosedUser_ReadsAnswerTheFallback_NotTheProfilesValue()
    {
        // That every change throws (and every GDScript change answers false) on a closed user is
        // InputUserFeatureLifecycleTests.OnAClosedUser_ReadsAnswer_AndEveryChangeIsRejected; here, what the reads give.
        var crouch = Make.Action("set_closed_crouch");
        using var rig = new UserRig();
        var s = rig.User.Settings;
        s.SetValue("speed", 4);
        s.SetFlag("invert", true);
        s.SetHoldToToggle(crouch, true);
        rig.User.Close();
        Assert.Same(s, rig.User.Settings);   // a closed user still hands out its feature objects
        Assert.Equal(9.0, s.GetValue("speed", 9));
        Assert.False(s.GetFlag("invert"));
        Assert.False(s.IsHoldToToggle(crouch));
    }

    // ------------------------------------------------------------------
    //  GDScript
    // ------------------------------------------------------------------

    private const string Source = """
        extends RefCounted

        func run(user, action) -> Dictionary:
            var s = user.settings
            var out := {}
            out["same_user"] = s.get_user() == user
            out["unset"] = s.get_value("speed", 1.5)
            out["set"] = s.set_value("speed", 2.25)
            out["read"] = s.get_value("speed", 0.0)
            out["flag_set"] = s.set_flag("invert", true)
            out["flag"] = s.get_flag("invert", false)
            out["toggle_set"] = s.set_hold_to_toggle(action, true)
            out["toggle_by_name"] = s.is_hold_to_toggle(action.Name)
            out["remove"] = s.remove("speed")
            out["remove_again"] = s.remove("speed")
            out["after_remove"] = s.get_value("speed", 8.0)
            out["nan"] = s.set_value("speed", NAN)
            out["empty"] = s.set_value("", 1.0)
            return out
        """;

    private static GodotObject Script()
    {
        var script = new GDScript { SourceCode = Source };
        Assert.Equal(Error.Ok, script.Reload());
        var runner = new RefCounted();
        runner.SetScript(script);
        return runner;
    }

    [Fact]
    public void TheGdscriptForms_AnswerAsCSharpDoes_AndRefuseBadInputWithoutThrowing()
    {
        var crouch = Make.Action("set_gd_crouch");
        using var rig = new UserRig();
        rig.Add(Make.Context("set_gd_ctx", Make.Bind(crouch, Key.C))).Tick();
        var r = Script().Call("run", rig.User, crouch).AsGodotDictionary();
        Assert.True(r["same_user"].AsBool());
        Assert.Equal(1.5, r["unset"].AsDouble());
        Assert.True(r["set"].AsBool());
        Assert.Equal(2.25, r["read"].AsDouble());
        Assert.True(r["flag_set"].AsBool());
        Assert.True(r["flag"].AsBool());
        Assert.True(r["toggle_set"].AsBool());
        Assert.True(r["toggle_by_name"].AsBool());
        Assert.True(r["remove"].AsBool());
        Assert.False(r["remove_again"].AsBool());
        Assert.Equal(8.0, r["after_remove"].AsDouble());
        Assert.False(r["nan"].AsBool());
        Assert.False(r["empty"].AsBool());

        // What GDScript did, as C# reads it.
        var s = rig.User.Settings;
        Assert.True(s.GetFlag("invert"));
        Assert.True(s.IsHoldToToggle(crouch));
        Assert.Equal(7.0, s.GetValue("speed", 7.0));
    }
}
