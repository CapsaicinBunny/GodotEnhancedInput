using System.IO;
using System.Linq;
using Godot;

namespace GodotEnhancedInput.Tests.Compatibility;

/// <summary>
/// Files saved by 1.0.0-alpha.5 (deb5536, see Fixtures/Alpha5/README.md) load with the current code with every field,
/// behave as they did, and, saved again, are written with the current names and load the same once more: a
/// configuration's "Modes" and "DefaultMode", the InputMode resource script, a branch modifier's "InputMode", a
/// recording's "ModeChanged" cut, and a profile's settings, flags and hold-to-toggle choices.
/// </summary>
[Collection("Godot")]
public sealed class Alpha5FixtureTests
{
    internal const string Folder = "res://GodotEnhancedInput.Tests/Fixtures/Alpha5";

    // The resource fixtures as the editor saves them: every script reference carries its uid, which is how a renamed
    // script (InputMode.cs is InputControlScheme.cs, same .uid) is still found. The same files without uids (as
    // ResourceSaver writes them at run time) are SuspectedBugs/CompatibilitySuspectedBugTests'.
    internal const string Editor = Folder + "/editor";

    private static T Fresh<T>(string path) where T : Resource
    {
        var loaded = ResourceLoader.Load(path, null, ResourceLoader.CacheMode.IgnoreDeep);
        Assert.True(loaded is T, $"{path} should load as {typeof(T).Name}, got {loaded?.GetType().Name ?? "null"}");
        return (T)loaded;
    }

    private static string FixtureText(string name) => File.ReadAllText(ProjectSettings.GlobalizePath($"{Folder}/{name}"));

    // Saves with the current code into a folder of its own and loads that copy fresh: the round trip.
    private static (T Loaded, string Text) Resave<T>(T resource, string fileName) where T : Resource
    {
        var dir = Path.Combine(Path.GetTempPath(), "gei-alpha5-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName).Replace('\\', '/');
        try
        {
            Assert.Equal(Error.Ok, ResourceSaver.Save(resource, path));
            string text = File.ReadAllText(path);
            return (Fresh<T>(path), text);
        }
        finally { Directory.Delete(dir, true); }
    }

    // ------------------------------------------------------------------
    //  What every alpha-5 configuration fixture holds (Alpha5FixtureWriter's Build)
    // ------------------------------------------------------------------

    private static void AssertKeyboardMouse(InputControlScheme s)
    {
        Assert.IsType<InputControlScheme>(s);
        Assert.Equal("keyboard_mouse", s.Id);
        Assert.Equal("Keyboard & mouse", s.Name);
        Assert.Equal(DeviceKinds.KeyboardMouse, s.RequiredDevices);
        Assert.Equal(DeviceKinds.KeyboardMouse, s.SwitchOn);
        Assert.Equal(DeviceKinds.Pen, s.OptionalDevices);
        Assert.Equal(DeviceRoles.None, s.RequiredRoles);
        Assert.Equal(ControllerFeatures.None, s.RequiredFeatures);
        Assert.Equal(new[] { "kbm" }, s.Groups);
        Assert.Equal(2, s.SettingDefaults.Count);
        Assert.Equal(1.5, s.SettingDefaults["look_speed"]);
        Assert.Equal(1.0, s.SettingDefaults["invert_y"]);
    }

    private static void AssertGamepad(InputControlScheme s)
    {
        Assert.IsType<InputControlScheme>(s);
        Assert.Equal("gamepad", s.Id);
        Assert.Equal("Gamepad", s.Name);
        Assert.Equal(DeviceKinds.Joypad, s.RequiredDevices);
        Assert.Equal(DeviceKinds.Joypad, s.SwitchOn);
        Assert.Equal(DeviceKinds.Pen, s.OptionalDevices);
        Assert.Equal(DeviceRoles.Gamepad, s.RequiredRoles);
        Assert.Equal(ControllerFeatures.Rumble, s.RequiredFeatures);
        Assert.Equal(new[] { "pad", "shared" }, s.Groups);
        Assert.Equal(2, s.SettingDefaults.Count);
        Assert.Equal(3.25, s.SettingDefaults["look_speed"]);
        Assert.Equal(1.0, s.SettingDefaults["invert_y"]);
    }

    private static void AssertBranch(BranchModifier branch, string scheme, bool withElse)
    {
        Assert.Equal(BranchCondition.ControlScheme, branch.Condition);
        Assert.Equal(scheme, branch.ControlScheme);
        Assert.Equal(BranchMix.Switch, branch.Mix);
        Assert.IsType<NegateModifier>(Assert.Single(branch.Then));
        if (withElse)
            Assert.Equal(new Vector3(2f, 1f, 1f), Assert.IsType<ScaleModifier>(Assert.Single(branch.Else)).Scale);
        else
            Assert.Empty(branch.Else);
        Assert.Equal(string.Empty, branch.Setting);
        Assert.Equal(string.Empty, branch.Option);
    }

    private static void AssertConfig(EnhancedInputConfig config, bool withDefault = true)
    {
        Assert.Equal(2, config.ControlSchemes.Count);
        AssertKeyboardMouse(config.ControlSchemes[0]);
        AssertGamepad(config.ControlSchemes[1]);
        if (withDefault)
            Assert.Same(config.ControlSchemes[1], config.DefaultControlScheme);   // the same resource, not a copy
        else
            Assert.Null(config.DefaultControlScheme);
        Assert.Same(config.ControlSchemes[1], config.FindControlScheme("gamepad"));
        Assert.Same(config.ControlSchemes[0], config.FindControlScheme("Keyboard & mouse"));
        Assert.Equal(2, config.DefaultSettings.Count);
        Assert.Equal(0.75, config.DefaultSettings["look_speed"]);
        Assert.Equal(0.2, config.DefaultSettings["deadzone"]);

        Assert.Equal(new[] { "jump", "look" }, config.Actions.Select(a => a.Id));
        Assert.Equal(ActionValueKind.Axis1D, config.Actions[1].ValueKind);
        var gameplay = Assert.Single(config.Contexts);
        Assert.Same(gameplay, Assert.Single(config.StartupContexts));
        Assert.Equal(3, gameplay.Bindings.Count);
        Assert.Equal("jump_key", gameplay.Bindings[0].RebindId);
        Assert.Equal(new[] { "kbm" }, gameplay.Bindings[0].Groups);
        Assert.Equal(Key.Space, gameplay.Bindings[0].Source.Key);
        Assert.Equal("jump_pad", gameplay.Bindings[1].RebindId);
        Assert.Equal(new[] { "pad" }, gameplay.Bindings[1].Groups);
        Assert.Equal(JoyButton.A, gameplay.Bindings[1].Source.JoyButton);
        // The same action (a fresh deep load of a split configuration loads each file its own time: compare ids).
        Assert.Equal(config.Actions[1].Id, gameplay.Bindings[2].Action.Id);
        Assert.Equal(ActionValueKind.Axis1D, gameplay.Bindings[2].Action.ValueKind);
        AssertBranch(Assert.IsType<BranchModifier>(Assert.Single(gameplay.Bindings[2].Modifiers)), "gamepad", withElse: true);
    }

    private static void AssertSavedWithNewNames(string text)
    {
        Assert.Contains("ControlSchemes = ", text);
        Assert.Contains("InputControlScheme.cs", text);
        Assert.DoesNotContain("\nModes = ", text);
        Assert.DoesNotContain("\nDefaultMode = ", text);
        Assert.DoesNotContain("InputMode.cs", text);
        Assert.DoesNotContain("\nInputMode = ", text);
    }

    // ------------------------------------------------------------------
    //  Configurations
    // ------------------------------------------------------------------

    [Fact]
    public void TheFixtures_AreAlpha5Files()
    {
        // Guards the fixtures themselves: they must keep the old names, or the tests below prove nothing.
        string embedded = FixtureText("config_embedded.tres");
        Assert.Contains("\nModes = ", embedded);
        Assert.Contains("\nDefaultMode = ", embedded);
        Assert.Contains("Resources/InputMode.cs", embedded);
        Assert.Contains("\nInputMode = \"gamepad\"", embedded);
        Assert.DoesNotContain("ControlScheme", embedded);
        Assert.Contains("Resources/InputMode.cs", FixtureText("split/schemes/gamepad.tres"));
        Assert.Contains("\nInputMode = \"keyboard_mouse\"", FixtureText("branch_modifier.tres"));
        Assert.Contains("\"why\":\"ModeChanged\"", FixtureText("recording_cuts.json"));
        Assert.Contains("\nModes = ", FixtureText("scene.tscn"));

        // The editor copies name InputMode.cs by the uid its .uid file had in alpha 5; the renamed script must keep it,
        // or every configuration the editor saved in alpha 5 stops loading.
        const string Uid = "uid://bsp413l17pos0";
        Assert.Contains($"uid=\"{Uid}\" path=\"res://addons/godot_enhanced_input/Resources/InputMode.cs\"", FixtureText("editor/config_embedded.tres"));
        Assert.Contains($"uid=\"{Uid}\" path=\"res://addons/godot_enhanced_input/Resources/InputMode.cs\"", FixtureText("editor/split/schemes/gamepad.tres"));
        Assert.Equal(Uid, File.ReadAllText(ProjectSettings.GlobalizePath("res://addons/godot_enhanced_input/Resources/InputControlScheme.cs.uid")).Trim());
        Assert.False(File.Exists(ProjectSettings.GlobalizePath("res://addons/godot_enhanced_input/Resources/InputMode.cs")));
    }

    [Fact]
    public void AnEmbeddedConfiguration_LoadsEveryField()
        => AssertConfig(Fresh<EnhancedInputConfig>($"{Editor}/config_embedded.tres"));

    [Fact]
    public void AnEmbeddedConfiguration_SavedAgain_KeepsEveryFieldUnderTheNewNames()
    {
        var (again, text) = Resave(Fresh<EnhancedInputConfig>($"{Editor}/config_embedded.tres"), "config.tres");
        AssertSavedWithNewNames(text);
        Assert.Contains("DefaultControlScheme = ", text);
        AssertConfig(again);
    }

    [Fact]
    public void ASplitConfiguration_LoadsItsSchemeFiles()
    {
        var config = Fresh<EnhancedInputConfig>($"{Editor}/split/config.tres");
        AssertConfig(config);
        Assert.EndsWith("split/schemes/keyboard_mouse.tres", config.ControlSchemes[0].ResourcePath);
        Assert.EndsWith("split/schemes/gamepad.tres", config.DefaultControlScheme.ResourcePath);
        Assert.EndsWith("split/gameplay.tres", config.Contexts[0].ResourcePath);
    }

    [Fact]
    public void ASplitConfiguration_SavedAgain_StillPointsAtItsSchemeFiles()
    {
        var (again, text) = Resave(Fresh<EnhancedInputConfig>($"{Editor}/split/config.tres"), "config.tres");
        Assert.Contains("ControlSchemes = ", text);
        Assert.Contains("DefaultControlScheme = ExtResource(", text);
        Assert.DoesNotContain("\nModes = ", text);
        Assert.DoesNotContain("\nDefaultMode = ", text);
        AssertConfig(again);
    }

    [Fact]
    public void AnAlpha5SchemeFile_LoadsAsAControlScheme_AndSavesWithTheNewScript()
    {
        AssertKeyboardMouse(Fresh<InputControlScheme>($"{Editor}/split/schemes/keyboard_mouse.tres"));
        var pad = Fresh<InputControlScheme>($"{Editor}/split/schemes/gamepad.tres");
        AssertGamepad(pad);
        var (again, text) = Resave(pad, "gamepad.tres");
        Assert.Contains("Resources/InputControlScheme.cs", text);
        Assert.DoesNotContain("InputMode.cs", text);
        AssertGamepad(again);
    }

    [Fact]
    public void ConfigurationsWithoutSchemesOrADefault_LoadAsTheyWere()
    {
        var empty = Fresh<EnhancedInputConfig>($"{Editor}/config_no_modes.tres");
        Assert.Equal("cfg_empty", empty.Id);
        Assert.Empty(empty.ControlSchemes);
        Assert.Null(empty.DefaultControlScheme);

        var noDefault = Fresh<EnhancedInputConfig>($"{Editor}/config_no_default.tres");
        AssertConfig(noDefault, withDefault: false);
        var (again, text) = Resave(noDefault, "config.tres");
        AssertSavedWithNewNames(text);
        AssertConfig(again, withDefault: false);
    }

    // ------------------------------------------------------------------
    //  Branch modifiers
    // ------------------------------------------------------------------

    [Fact]
    public void AStandaloneBranchModifier_LoadsItsScheme_AndSavesItAsControlScheme()
    {
        var branch = Fresh<BranchModifier>($"{Editor}/branch_modifier.tres");
        AssertBranch(branch, "keyboard_mouse", withElse: false);
        var (again, text) = Resave(branch, "branch.tres");
        Assert.Contains("\nControlScheme = \"keyboard_mouse\"", text);
        Assert.DoesNotContain("\nInputMode = ", text);
        AssertBranch(again, "keyboard_mouse", withElse: false);
    }

    [Fact]
    public void ALoadedBranchModifier_StillSwitchesOnTheActiveScheme()
    {
        var config = Fresh<EnhancedInputConfig>($"{Editor}/config_embedded.tres");
        using var rig = new UserRig();
        rig.User.LoadConfiguration(config);
        var look = config.Actions[1];
        var schemes = rig.User.ControlSchemes;
        schemes.AutoSwitch = false;   // a key press must not switch it

        // The alpha-5 default scheme is the gamepad (the second): Then (negate) runs.
        Assert.Same(config.ControlSchemes[1], schemes.Active);
        rig.User.State.Runtime.FeedEvent(Rig.KeyEvent(Key.L, true));
        rig.Tick();
        Assert.Equal(-1f, rig.User.Read(look).AsFloat(), 4);

        schemes.Active = config.ControlSchemes[0];
        rig.Tick();
        Assert.Equal(2f, rig.User.Read(look).AsFloat(), 4);   // Else (scale ×2)
    }

    // ------------------------------------------------------------------
    //  Scenes
    // ------------------------------------------------------------------

    [Fact]
    public void AnAlpha5Scene_LoadsItsUserNodeConfiguration_AndItsContextNodeBranch()
    {
        var packed = Fresh<PackedScene>($"{Editor}/scene.tscn");
        var root = packed.Instantiate();
        try
        {
            var user = Assert.IsType<InputUserNode>(root.GetNode("User"));
            Assert.Equal("p1", user.ProfileId);
            AssertConfig(user.Configuration);
            var ctx = Assert.IsType<EnhancedInputContextNode>(root.GetNode("Ctx"));
            Assert.Same(user.Configuration.Contexts[0], ctx.Context);   // one sub-resource, shared as it was saved

            var again = new PackedScene();
            Assert.Equal(Error.Ok, again.Pack(root));
            var (reloaded, text) = Resave(again, "scene.tscn");
            AssertSavedWithNewNames(text);
            var root2 = reloaded.Instantiate();
            try { AssertConfig(root2.GetNode<InputUserNode>("User").Configuration); }
            finally { root2.Free(); }
        }
        finally { root.Free(); }
    }

    // ------------------------------------------------------------------
    //  Recordings
    // ------------------------------------------------------------------

    [Fact]
    public void ARecordingsCuts_WrittenAsModeChanged_ReadAsControlSchemeChanged_AndAreWrittenWithTheNewName()
    {
        var recording = InputRecording.FromJson(FixtureText("recording_cuts.json"));
        Assert.NotNull(recording);
        Assert.Equal("alpha5 cuts", recording.Notes);
        void Check(InputRecording r)
        {
            var inputs = Assert.Single(r.Ticks).Inputs;
            Assert.Equal(4, inputs.Count);
            Assert.Equal(RecordedInputKind.InjectCut, inputs[0].Kind);
            Assert.Equal("act_jump", inputs[0].Name);
            Assert.Equal(InputEndReason.ControlSchemeChanged, inputs[0].Reason);
            Assert.Equal(RecordedInputKind.Cancel, inputs[1].Kind);
            Assert.Equal(RawKind.PhysicalKey, inputs[1].ChannelKind);
            Assert.Equal((long)Key.Space, inputs[1].Code);
            Assert.Equal(InputEndReason.ControlSchemeChanged, inputs[1].Reason);
            Assert.Equal(RecordedInputKind.ClearAll, inputs[2].Kind);
            Assert.Equal(InputEndReason.ControlSchemeChanged, inputs[2].Reason);
            Assert.Equal(InputEndReason.LayoutChanged, inputs[3].Reason);   // other names are untouched
        }
        Check(recording);

        string json = recording.ToJson();
        Assert.Contains("\"ControlSchemeChanged\"", json);
        Assert.DoesNotContain("ModeChanged", json);
        Check(InputRecording.FromJson(json));
    }

    [Fact]
    public void ALiveAlpha5Recording_ReplaysTheSamePresses()
    {
        var recording = InputRecording.FromJson(FixtureText("recording_live.json"));
        Assert.NotNull(recording);
        Assert.Equal("alpha5 live", recording.Notes);
        Assert.Equal(5, recording.Ticks.Count);
        Assert.Equal(2, recording.Ticks.Sum(t => t.Inputs.Count));

        var config = Fresh<EnhancedInputConfig>($"{Editor}/config_embedded.tres");
        using var rig = new UserRig();
        rig.User.LoadConfiguration(config);
        rig.User.ControlSchemes.Active = config.ControlSchemes[0];   // the space key's group (kbm)
        rig.User.ControlSchemes.AutoSwitch = false;
        var jump = config.Actions[0];
        int triggered = 0;
        using var sub = rig.User.OnTriggered(jump, () => triggered++);
        rig.User.Recording.StartReplay(recording);
        rig.Tick(6);
        Assert.Equal(1, triggered);
    }

    // ------------------------------------------------------------------
    //  Profiles: settings, flags, hold-to-toggle, overrides
    // ------------------------------------------------------------------

    private static void AssertProfileSettings(InputUser user, EnhancedInputAction jump)
    {
        var s = user.Settings;
        Assert.Equal(4.5, s.GetValue("look_speed"));
        Assert.Equal(0.125, s.GetValue("deadzone"));
        Assert.False(s.GetFlag("invert_y", true));   // the profile's 0 wins over the scheme's default of 1
        Assert.True(s.GetFlag("aim_assist"));
        Assert.True(s.IsHoldToToggle(jump));
        var slot = user.Rebinding.GetSlot("jump_key");
        Assert.True(slot.IsOverridden);
        Assert.Equal(Key.J, slot.CurrentSource.Key);
    }

    [Fact]
    public void AnAlpha5Profile_LoadsItsSettingsIntoUserSettings_InCSharpAndGDScript()
    {
        var config = Fresh<EnhancedInputConfig>($"{Editor}/config_embedded.tres");
        using var rig = new UserRig();
        rig.User.LoadConfiguration(config);
        Assert.Equal(ProfileLoadStatus.Loaded, rig.User.Profiles.Load($"{Folder}/profile.json"));
        Assert.Empty(rig.User.Profiles.LastLoadWarnings);
        AssertProfileSettings(rig.User, config.Actions[0]);

        var script = new GDScript
        {
            SourceCode = """
                extends RefCounted
                func read(user, action) -> Array:
                    var s = user.settings
                    return [s.get_value("look_speed", 0.0), s.get_value("deadzone", 0.0), s.get_flag("invert_y", true),
                        s.get_flag("aim_assist", false), s.is_hold_to_toggle(action), s.is_hold_to_toggle("jump"),
                        s.get_value("missing", 7.0)]
                """,
        };
        Assert.Equal(Error.Ok, script.Reload());
        var runner = new RefCounted();
        runner.SetScript(script);
        var r = runner.Call("read", rig.User, config.Actions[0]).AsGodotArray();
        Assert.Equal(4.5, r[0].AsDouble());
        Assert.Equal(0.125, r[1].AsDouble());
        Assert.False(r[2].AsBool());
        Assert.True(r[3].AsBool());
        Assert.True(r[4].AsBool());
        Assert.True(r[5].AsBool());
        Assert.Equal(7.0, r[6].AsDouble());
    }

    [Fact]
    public void AnAlpha5Profile_SavedAgain_IsTheSameFile_AndLoadsTheSame()
    {
        var config = Fresh<EnhancedInputConfig>($"{Editor}/config_embedded.tres");
        string original = FixtureText("profile.json").Replace("\r\n", "\n");
        var dir = Path.Combine(Path.GetTempPath(), "gei-alpha5-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "profile.json").Replace('\\', '/');
        try
        {
            using (var rig = new UserRig())
            {
                rig.User.LoadConfiguration(config);
                Assert.Equal(ProfileLoadStatus.Loaded, rig.User.Profiles.Load($"{Folder}/profile.json"));
                Assert.Equal(Error.Ok, rig.User.Profiles.Save(path));
            }
            Assert.Equal(original, File.ReadAllText(path).Replace("\r\n", "\n"));   // the format did not change

            using var again = new UserRig();
            again.User.LoadConfiguration(config);
            Assert.Equal(ProfileLoadStatus.Loaded, again.User.Profiles.Load(path));
            AssertProfileSettings(again.User, config.Actions[0]);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void AnAlpha5Profile_RemovingASetting_FallsBackToTheActiveSchemesDefault_ThenTheConfigurations()
    {
        var config = Fresh<EnhancedInputConfig>($"{Editor}/config_embedded.tres");
        using var rig = new UserRig();
        rig.User.LoadConfiguration(config);
        rig.User.ControlSchemes.AutoSwitch = false;
        Assert.Equal(ProfileLoadStatus.Loaded, rig.User.Profiles.Load($"{Folder}/profile.json"));
        var s = rig.User.Settings;
        Assert.True(s.Remove("look_speed"));
        Assert.Equal(3.25, s.GetValue("look_speed"));   // the gamepad scheme's default
        rig.User.ControlSchemes.Active = config.ControlSchemes[0];
        Assert.Equal(1.5, s.GetValue("look_speed"));    // the keyboard scheme's
        Assert.True(s.Remove("deadzone"));
        Assert.Equal(0.2, s.GetValue("deadzone"));      // no scheme sets it: the configuration's default
        Assert.True(s.Remove("invert_y"));
        Assert.True(s.GetFlag("invert_y"));             // the scheme's 1
        Assert.False(s.Remove("invert_y"));
    }
}
