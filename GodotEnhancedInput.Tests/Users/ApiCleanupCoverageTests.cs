using System.IO;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// The API cleanup's surface at its edges: what a joining hold reports (<see cref="ContextConflict"/>), priorities set on
/// contexts that are not active, forced switches that remove or add nothing, haptic handles once their effect ended or
/// was stopped, a scope's haptics on release and when its owner leaves the tree, layouts set by a name the configuration
/// lacks, a frame's capture against the latest tick in each loop, each <see cref="ProfileLoadStatus"/> of a named load or
/// a preset and each error of a delete, and the tier of types the tier lists do not name.
/// </summary>
[Collection("Godot")]
public sealed class ApiCleanupCoverageTests(EngineFixture fixture)
{
    private static EnhancedInput Host() => new() { TickMode = TickMode.Manual };

    // ------------------------------------------------------------------
    //  Context conflicts and priorities
    // ------------------------------------------------------------------

    [Fact]
    public void Conflict_ReportsOptionsAlone_AndDefaultOptionsAskForNothing()
    {
        var host = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var game = Make.Context("game");
            var ignoring = new ContextOptions { IgnoreHeldSourcesUntilReleased = true };
            var first = user.PushContext(game, 4, ignoring);
            first.Conflict.Should().Be(ContextConflict.None, "it started the activation, with the options it asked for");

            user.PushContext(game, 4, ignoring).Conflict.Should().Be(ContextConflict.None, "the same options");
            user.PushContext(game, 4).Conflict.Should().Be(ContextConflict.None, "default options ask for nothing, even when the activation has others");
            user.PushContext(game).Conflict.Should().Be(ContextConflict.None);

            var plain = Make.Context("plain");
            user.PushContext(plain, 1);
            var asked = user.PushContext(plain, 1, ignoring);
            asked.Conflict.Should().Be(ContextConflict.Options, "the priority matches: only the options were not applied");
            asked.get_conflict().Should().Be(ContextConflict.Options);
            user.PushContext(plain, 2, ignoring).get_conflict().Should().Be(ContextConflict.Priority | ContextConflict.Options);
            user.GetContextPriority(plain).Should().Be(1);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Conflict_IsFixedAtThePush_AndANewActivationStartsWithNone()
    {
        var host = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var game = Make.Context("game");
            var first = user.PushContext(game, 10);
            var late = user.PushContext(game, 20);
            late.Conflict.Should().Be(ContextConflict.Priority);

            user.SetContextPriority(game, 20).Should().BeTrue();
            late.Conflict.Should().Be(ContextConflict.Priority, "what the push did not get is not rewritten afterwards");
            user.PushContext(game, 20).Conflict.Should().Be(ContextConflict.None, "the activation now has the asked priority");

            user.ForceRemoveContext(game);
            var fresh = user.PushContext(game, 30);
            fresh.Conflict.Should().Be(ContextConflict.None, "a new activation takes what it asks for");
            user.GetContextPriority(game).Should().Be(30);
            first.IsActive.Should().BeFalse();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void SetContextPriority_OnAContextNotActive_ChangesNothing_AndReordersAnActiveOne()
    {
        var host = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var low = Make.Context("low");
            var high = Make.Context("high");
            var known = Make.Context("known");
            var config = new EnhancedInputConfig();
            config.Contexts.Add(known);
            user.LoadConfiguration(config);
            user.PushContext(low, 1);
            user.PushContext(high, 5);
            int changes = 0;
            user.ContextsChanged += () => changes++;

            user.SetContextPriority(known, 3).Should().BeFalse("in the configuration, but not active");
            user.GetContextPriority(known).Should().BeNull();
            user.Contexts.Should().NotContain(known, "setting a priority activates nothing");
            var removed = user.PushContext(Make.Context("gone"), 2);
            user.ForceRemoveContext(removed.Context);
            changes = 0;
            user.SetContextPriority(removed.Context, 9).Should().BeFalse("removed: no longer active");
            changes.Should().Be(0);
            Assert.Throws<ArgumentNullException>(() => user.SetContextPriority(null, 1));

            user.Contexts.Should().Equal(high, low);
            user.SetContextPriority(low, 10).Should().BeTrue();
            host.Tick(Rig.Dt);
            user.Contexts.Should().Equal(low, high);
            user.GetContextPriority(low).Should().Be(10);
            changes.Should().Be(1);
            user.ScriptCall<bool>("set_context_priority", Variant.From(low), Variant.From(-3)).Should().BeTrue();
            host.Tick(Rig.Dt);
            user.Contexts.Should().Equal(high, low);

            user.Close();
            Assert.Throws<ObjectDisposedException>(() => user.SetContextPriority(low, 1));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void SetContextPriority_DecidesWhichContextBlocks()
    {
        var host = Host();
        try
        {
            var walk = Make.Action("walk");
            var menu = Make.Action("menu");
            var game = Make.Context("game", Make.Bind(walk, Key.W));
            var pause = Make.Context("pause", Make.Bind(menu, Key.Escape));
            pause.BlockLowerPriority = true;
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(game, 10);
            user.PushContext(pause, 1);
            user.Feed(Rig.KeyEvent(Key.W, true));
            host.Tick(Rig.Dt);
            user.IsTriggered(walk).Should().BeTrue("the blocking context is below");

            user.SetContextPriority(pause, 20).Should().BeTrue();
            host.Tick(Rig.Dt);
            user.IsTriggered(walk).Should().BeFalse("raised above, the pause context blocks the game");
            user.GetState(walk).EndReason.Should().Be(InputEndReason.Blocked);
        }
        finally { host.Free(); }
    }

    // ------------------------------------------------------------------
    //  Forced switches
    // ------------------------------------------------------------------

    [Fact]
    public void ForceSwitchContext_FromAContextNotActive_OnlyAdds_AndIntoAnActiveOneJoinsIt()
    {
        var host = Host();
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var game = Make.Context("game");
            var menu = Make.Context("menu");
            var hud = Make.Context("hud");
            int changes = 0;
            user.ContextsChanged += () => changes++;

            var toMenu = user.ForceSwitchContext(game, menu, 3);
            toMenu.IsActive.Should().BeTrue("nothing to remove: the switch only adds");
            user.Contexts.Should().Equal(menu);
            user.GetContextPriority(menu).Should().Be(3);
            changes.Should().Be(1);

            var hudHold = user.PushContext(hud, 7);
            changes = 0;
            var joined = user.ForceSwitchContext(game, hud, 8);
            changes.Should().Be(0, "neither removed nor added: no change to report");
            joined.Conflict.Should().Be(ContextConflict.Priority, "the switch joined an activation at another priority");
            hudHold.IsActive.Should().BeTrue("joining keeps the other holds");
            user.GetContextPriority(hud).Should().Be(7);

            Assert.Throws<ArgumentNullException>(() => user.ForceSwitchContext(null, menu));
            Assert.Throws<ArgumentNullException>(() => user.ForceSwitchContext(menu, null));
            user.Contexts.Should().BeEquivalentTo(new[] { menu, hud }, "a refused switch changes nothing");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ForceSwitchContext_IntoItself_StartsAFreshActivation()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var game = Make.Context("game", Make.Bind(jump, Key.Space));
            var user = host.CreateUser(InputRoute.Manual());
            var a = user.PushContext(game, 2);
            var b = user.PushContext(game, 2);
            int changes = 0;
            user.ContextsChanged += () => changes++;

            var again = user.ForceSwitchContext(game, game, 6);
            a.IsActive.Should().BeFalse("removed for every holder first");
            b.IsActive.Should().BeFalse();
            again.IsActive.Should().BeTrue();
            again.Conflict.Should().Be(ContextConflict.None, "a fresh activation, at the asked priority");
            user.GetContextPriority(game).Should().Be(6);
            user.Contexts.Should().Equal(game);
            changes.Should().Be(1, "one change for the switch");

            again.Release();
            user.Contexts.Should().BeEmpty("the new hold was the only one");
        }
        finally { host.Free(); }
    }

    // ------------------------------------------------------------------
    //  Haptic handles
    // ------------------------------------------------------------------

    private sealed class Motors : IHapticsOutput
    {
        public readonly List<string> Log = new();
        public void StartJoypad(int device, float weak, float strong, float seconds) => Log.Add($"start {device}");
        public void StopJoypad(int device) => Log.Add($"stop {device}");
        public void SetJoypadLight(int device, Color color) { }
        public void VibrateHandheld(int milliseconds, float amplitude) { }
    }

    private static (EnhancedInput Host, InputUser User, Motors Output) PadUser()
    {
        var host = Host();
        host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "DualSense Wireless Controller");
        var user = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(0)));
        var output = new Motors();
        user.Haptics.Output = output;
        return (host, user, output);
    }

    [Fact]
    public void AHandle_StopsPlayingWhenItsEffectEnds_AndItsTimeStopsThere()
    {
        var (host, user, _) = PadUser();
        try
        {
            var handle = user.Haptics.Play(HapticEffect.Constant(0.5f, 0.5f, 0.6f));
            handle.Time.Should().Be(0.0);
            handle.IsPlaying.Should().BeTrue();
            host.Tick(0.25);
            host.Tick(0.25);
            handle.Time.Should().Be(0.5);
            handle.IsPlaying.Should().BeTrue();

            host.Tick(0.25);
            handle.IsPlaying.Should().BeFalse("0.75 s is past its 0.6 s");
            handle.Time.Should().Be(0.75);
            handle.get_time().Should().Be(0.75);
            user.Haptics.Playing.Should().BeEmpty();

            host.Tick(0.25);
            handle.Time.Should().Be(0.75, "a finished effect is not advanced");
            handle.Stop();
            handle.IsPlaying.Should().BeFalse("stopping a finished effect does nothing");
            handle.Strength = 3f;
            handle.Strength.Should().Be(1f, "the strength still clamps once finished");
            handle.Strength = -2f;
            handle.Strength.Should().Be(0f);
            handle.ToString().Should().EndWith(" (stopped)");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void StopEffectAndStopAll_EndTheirHandles_AndKeepTheirTime()
    {
        var (host, user, _) = PadUser();
        try
        {
            var engine = HapticEffect.Constant(0.4f, 0.4f, 5f);
            var bump = HapticEffect.Constant(0.2f, 0.2f, 5f);
            var a = user.Haptics.Play(engine, loop: true);
            var b = user.Haptics.Play(engine);
            var c = user.Haptics.Play(bump, 0.5f);
            host.Tick(0.25);

            user.Haptics.StopEffect(engine);
            (a.IsPlaying, b.IsPlaying, c.IsPlaying).Should().Be((false, false, true));
            a.Time.Should().Be(0.25);
            user.Haptics.Playing.Should().Equal(c);
            host.Tick(0.25);
            a.Time.Should().Be(0.25, "a stopped effect is not advanced");
            c.Time.Should().Be(0.5);

            user.Haptics.StopAll();
            c.IsPlaying.Should().BeFalse();
            c.Time.Should().Be(0.5);
            c.Strength.Should().Be(0.5f, "stopping leaves the strength as it was");
            user.Haptics.Playing.Should().BeEmpty();
            user.Haptics.stop_all().Should().BeTrue("nothing left to stop is no error");
            user.Haptics.Stop(c);   // stopped already: nothing happens
            c.IsPlaying.Should().BeFalse();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AScopesHaptics_StopWhenItsOwnerLeavesTheTree_ButAFinishedOneIsLeftAlone()
    {
        var (host, user, _) = PadUser();
        var owner = new Node();
        try
        {
            fixture.Tree.Root.AddChild(owner);
            var scope = user.CreateScope(owner);
            var looping = scope.PlayHaptic(HapticEffect.Constant(0.5f, 0.5f, 1f), 0.7f, loop: true);
            var shortOne = scope.PlayHaptic(HapticEffect.Constant(0.5f, 0.5f, 0.1f));
            var onPad = scope.PlayHaptic(host.GetJoypadDevice(0), HapticEffect.Constant(0.5f, 0.5f, 1f), loop: true);
            looping.IsLooping.Should().BeTrue();
            looping.Strength.Should().Be(0.7f);
            onPad.Device.Should().BeSameAs(host.GetJoypadDevice(0));
            host.Tick(0.25);
            shortOne.IsPlaying.Should().BeFalse("it finished on its own");
            looping.IsPlaying.Should().BeTrue();
            var unscoped = user.Haptics.Play(HapticEffect.Constant(0.5f, 0.5f, 1f), loop: true);

            fixture.Tree.Root.RemoveChild(owner);
            scope.IsActive.Should().BeFalse();
            looping.IsPlaying.Should().BeFalse("the node that started it left");
            onPad.IsPlaying.Should().BeFalse();
            shortOne.Time.Should().Be(0.25, "a finished effect is left as it ended");
            unscoped.IsPlaying.Should().BeTrue("only the scope's own effects stop");
            user.Haptics.Playing.Should().Equal(unscoped);

            var late = scope.PlayHaptic(HapticEffect.Constant(0.5f, 0.5f, 1f), loop: true);
            late.IsPlaying.Should().BeFalse("kept by a scope that ended: stopped at once");
        }
        finally
        {
            if (owner.GetParent() != null) owner.GetParent().RemoveChild(owner);
            owner.Free();
            host.Free();
        }
    }

    [Fact]
    public void AScopesHaptic_OnADeviceNotTheUsers_IsNull_AndAPlayersScopeTakesNoDevice()
    {
        var (host, user, _) = PadUser();
        try
        {
            host.NotifyJoypadConnection(1, true, "guid-1", "serial-1", "DualSense Wireless Controller");
            var scope = user.CreateScope();
            scope.PlayHaptic(host.GetJoypadDevice(1), HapticEffect.Click()).Should().BeNull("not the user's pad");
            scope.Release();

            using var rig = new Rig();
            var playerScope = rig.Player.CreateScope();
            Assert.Throws<InvalidOperationException>(() => playerScope.PlayHaptic(host.GetJoypadDevice(0), HapticEffect.Click()));
        }
        finally { host.Free(); }
    }

    // ------------------------------------------------------------------
    //  Layouts
    // ------------------------------------------------------------------

    [Fact]
    public void Layouts_SetThrowsForANameTheConfigurationLacks_TrySetAnswersFalse_AndNeitherChangesAnything()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var game = Make.Context("game", Make.Bind(jump, Key.Space));
            var lefty = new InputBindingLayout { Id = "left_handed", DisplayName = "Left-handed" };
            var config = new EnhancedInputConfig();
            config.Contexts.Add(game);
            config.Layouts.Add(lefty);
            var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = config });
            var changes = new List<string>();
            user.Layouts.LayoutChanged += changes.Add;

            user.Layouts.TrySet("Left-handed").Should().BeTrue("by its display name");
            user.Layouts.Layout.Should().BeSameAs(lefty);
            user.Layouts.Id.Should().Be("left_handed");
            changes.Should().Equal("left_handed");

            user.Layouts.TrySet("right_handed").Should().BeFalse();
            var e = Assert.Throws<ArgumentException>(() => user.Layouts.Set("right_handed"));
            e.ParamName.Should().Be("idOrName");
            e.Message.Should().Contain("right_handed");
            user.Layouts.ScriptCall<bool>("set_layout", "right_handed").Should().BeFalse();
            user.Layouts.Layout.Should().BeSameAs(lefty, "a name it lacks changes nothing");
            changes.Should().Equal("left_handed");

            user.Layouts.Set("");
            user.Layouts.Layout.Should().BeNull("empty: the base bindings");
            user.Layouts.Id.Should().BeEmpty();
            user.Layouts.TrySet(null).Should().BeTrue("null too");
            user.Layouts.Set("left_handed");
            user.Layouts.Set((InputBindingLayout)null);
            user.Layouts.Layout.Should().BeNull();

            var bare = host.CreateUser(InputRoute.Manual());
            bare.Layouts.TrySet("left_handed").Should().BeFalse("no configuration has no layouts");
            Assert.Throws<ArgumentException>(() => bare.Layouts.Set("left_handed"));
            bare.Layouts.TrySet("").Should().BeTrue();
        }
        finally { host.Free(); }
    }

    // ------------------------------------------------------------------
    //  Frame captures
    // ------------------------------------------------------------------

    [Fact]
    public void Capture_IsEachLoopsOwnPublication_WhileCaptureTickIsTheLatestTick()
    {
        var host = Host();
        try
        {
            var jump = Make.Action("jump");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("game", Make.Bind(jump, Key.Space)));

            var before = user.Process.Capture();
            (before.IsPublication, before.Loop, before.Epoch, before.Tick).Should().Be((true, InputLoop.Process, 0UL, 0UL));
            before.Actions.Should().BeEmpty("nothing was published yet");
            before.GetState(jump).Should().BeNull();

            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(0.25);
            host.PublishFrames(InputLoop.Process);
            user.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(0.25);
            host.PublishFrames(InputLoop.Physics);

            var process = user.Process.Capture();
            var physics = user.Physics.Capture();
            var latest = user.CaptureTick();
            (process.Loop, process.Epoch, process.Tick, process.InputTime).Should().Be((InputLoop.Process, 1UL, 1UL, 0.25));
            process.GetState(jump).IsInputDown.Should().BeTrue("the process loop was published after the press");
            (physics.Loop, physics.Epoch, physics.Tick, physics.InputTime).Should().Be((InputLoop.Physics, 1UL, 2UL, 0.5));
            physics.GetState(jump).IsInputDown.Should().BeFalse("the physics loop was published after the release");
            physics.GetState(jump).PressCount.Should().Be(1, "it saw the press and the release since its last publication");
            physics.GetState(jump).ReleaseCount.Should().Be(1);
            (latest.IsPublication, latest.Epoch, latest.Tick, latest.InputTime, latest.Delta).Should().Be((false, 0UL, 2UL, 0.5, 0.25));
            latest.GetState(jump).IsInputDown.Should().BeFalse();

            host.PublishFrames(InputLoop.Process);
            user.Process.Capture().Epoch.Should().Be(2UL, "each loop counts its own publications");
            user.Physics.Capture().Epoch.Should().Be(1UL);
            process.Epoch.Should().Be(1UL, "a capture does not change");
            process.GetState(jump).IsInputDown.Should().BeTrue();
        }
        finally { host.Free(); }
    }

    // ------------------------------------------------------------------
    //  Profiles: load results and delete errors
    // ------------------------------------------------------------------

    private sealed class ProfileUser : IDisposable
    {
        public readonly EnhancedInput Host = new() { TickMode = TickMode.Manual };
        public readonly InputUser User;
        public readonly string ProfileId = "gei_cleanup_" + Guid.NewGuid().ToString("N");
        public readonly string Scratch = Path.Combine(Path.GetTempPath(), "gei-cleanup-" + Guid.NewGuid().ToString("N"));

        public ProfileUser(EnhancedInputConfig config = null)
        {
            Directory.CreateDirectory(Scratch);
            User = Host.CreateUser(InputRoute.Manual(), new InputUserOptions { ProfileId = ProfileId, Configuration = config });
        }

        public InputUserProfiles Profiles => User.Profiles;

        // A file in the user's own profile folder, as LoadNamed and Delete find it.
        public void WriteNamed(string name, string text)
        {
            var folder = ProjectSettings.GlobalizePath(Profiles.Folder);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, name + ".json"), text);
        }

        public string WriteScratch(string name, string text)
        {
            var path = Path.Combine(Scratch, name);
            File.WriteAllText(path, text);
            return path.Replace('\\', '/');
        }

        public void Dispose()
        {
            Host.Free();
            Directory.Delete(Scratch, true);
            var dir = ProjectSettings.GlobalizePath($"user://input/{ProfileId}");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void LoadNamed_GivesEveryStatusAFileCanGive()
    {
        using var s = new ProfileUser();
        s.WriteNamed("garbage", "{{{");
        s.WriteNamed("future", """{ "format": 2 }""");
        s.WriteNamed("typed", """{ "format": 1.0, "name": "typed" }""");
        s.Profiles.LastLoadStatus.Should().Be(ProfileLoadStatus.None);

        s.Profiles.LoadNamed("nobody").Should().Be(ProfileLoadStatus.Missing);
        s.Profiles.LastLoadStatus.Should().Be(ProfileLoadStatus.Missing);
        s.Profiles.LoadNamed("garbage").Should().Be(ProfileLoadStatus.NotAProfile);
        s.Profiles.LastLoadWarnings.Should().ContainSingle();
        s.Profiles.LoadNamed("future").Should().Be(ProfileLoadStatus.UnsupportedFormat);
        s.Profiles.LastLoadStatus.Should().Be(ProfileLoadStatus.UnsupportedFormat);
        s.Profiles.Current.Name.Should().Be("default", "no failed load replaced the profile");

        s.Profiles.LoadNamed("typed").Should().Be(ProfileLoadStatus.Loaded);
        s.Profiles.Current.Name.Should().Be("typed");
        s.Profiles.LastLoadWarnings.Should().BeEmpty();
        s.Profiles.LoadNamed("a/b").Should().Be(ProfileLoadStatus.InvalidName);
        s.Profiles.LastLoadWarnings.Should().BeEmpty("an invalid name read nothing to warn about");
        s.Profiles.Current.Name.Should().Be("typed");
    }

    [Fact]
    public void ImportAndApplyPreset_GiveEveryStatusAFileCanGive_AndAreNotLoads()
    {
        using var probe = new ProfileUser();
        var garbage = probe.WriteScratch("garbage.json", "not json");
        var future = probe.WriteScratch("future.json", """{ "format": 7 }""");
        var good = probe.WriteScratch("good.json", """{ "format": 1, "settings": { "zoom": 2 } }""");
        var config = new EnhancedInputConfig { ProfilePresets = new[] { garbage, future, good } };
        using var s = new ProfileUser(config);

        s.Profiles.ApplyPreset("garbage").Should().Be(ProfileLoadStatus.NotAProfile, "a preset found by name, that is no profile");
        s.Profiles.ApplyPreset("future").Should().Be(ProfileLoadStatus.UnsupportedFormat);
        s.Profiles.ApplyPreset(future).Should().Be(ProfileLoadStatus.UnsupportedFormat);
        s.Profiles.ApplyPreset(garbage).Should().Be(ProfileLoadStatus.NotAProfile);
        s.Profiles.ApplyPreset("absent").Should().Be(ProfileLoadStatus.Missing, "neither a preset's name nor a file");
        s.Profiles.Current.HasSetting("zoom").Should().BeFalse();

        s.Profiles.ApplyPreset("good").Should().Be(ProfileLoadStatus.Loaded);
        s.Profiles.Current.GetSetting("zoom").Should().Be(2);
        s.Profiles.LastLoadStatus.Should().Be(ProfileLoadStatus.None, "presets are not loads of the user's profile");
        s.Profiles.apply_preset("future", false).Should().Be(ProfileLoadStatus.UnsupportedFormat);
        s.Profiles.apply_preset(garbage, true).Should().Be(ProfileLoadStatus.NotAProfile);
        s.Profiles.Current.GetSetting("zoom").Should().Be(2, "a replace that does not load keeps the profile");
    }

    [Fact]
    public void Delete_SaysWhyItDidNot()
    {
        using var s = new ProfileUser();
        foreach (var name in new[] { null, "", "   ", "a/b", "a\\b", "c:d", "../x" })
        {
            s.Profiles.Delete(name).Should().Be(Error.InvalidParameter, name ?? "null");
            s.Profiles.delete(name).Should().Be(Error.InvalidParameter, name ?? "null");
        }
        s.Profiles.Delete("never_saved").Should().Be(Error.FileNotFound);

        s.WriteNamed("slot", """{ "format": 1 }""");
        s.Profiles.List().Should().Equal("slot");
        s.Profiles.Delete("slot").Should().Be(Error.Ok);
        s.Profiles.List().Should().BeEmpty();
        s.Profiles.Delete("slot").Should().Be(Error.FileNotFound, "gone already");
        s.Profiles.LoadNamed("slot").Should().Be(ProfileLoadStatus.Missing);
    }

    // ------------------------------------------------------------------
    //  API tiers
    // ------------------------------------------------------------------

    [Fact]
    public void ApiTiers_GoByTheOutermostType_AndTheGenericDefinition()
    {
        Assert.Throws<ArgumentNullException>(() => ApiTiers.Of(null));
        ApiTiers.Of(typeof(InputUserLayouts.LayoutChangedEventHandler)).Should().Be(ApiTier.Gameplay, "a nested type is in its outer type's tier");
        ApiTiers.Of(typeof(InputModifier)).Should().Be(ApiTier.Extension);
        ApiTiers.Of(typeof(TriggerMemory)).Should().Be(ApiTier.Extension);
        ApiTiers.Of(typeof(InputControlDescriptor)).Should().Be(ApiTier.Extension, "a listed type");
        ApiTiers.Of(typeof(ApiTiers)).Should().Be(ApiTier.Tooling, "the classification itself is tooling");
        ApiTiers.Of(typeof(EnhancedInputPlugin)).Should().Be(ApiTier.Tooling, "the editor plugin's script");
        ApiTiers.Of(typeof(EnhancedInputDock)).Should().Be(ApiTier.Tooling, "a script under the editor folder");
        ApiTiers.Of(typeof(GodotEnhancedInput.Demo.DemoInput.GameplayContext)).Should().Be(ApiTier.Unsupported, "nested in the demo");
        ApiTiers.Of(typeof(GodotEnhancedInput.Demo.Demo)).Should().Be(ApiTier.Unsupported);
        ApiTiers.Of(typeof(ReentryGuard<BranchModifier>)).Should().Be(ApiTiers.Of(typeof(ReentryGuard<>)), "a constructed generic is its definition's");
        ApiTiers.Of(typeof(HoldTrigger)).Should().Be(ApiTier.Gameplay, "a built-in stage is not the extension contract");
        ApiTiers.Of(typeof(CodeTrigger)).Should().Be(ApiTier.Unsupported, "a type in no list carries no promise until it is classified");
        ApiTiers.IsClassified(typeof(CodeTrigger)).Should().BeFalse();
        ApiTiers.IsClassified(typeof(HoldTrigger)).Should().BeTrue();
        ApiTiers.Of(typeof(string)).Should().Be(ApiTier.Unsupported);
    }
}
