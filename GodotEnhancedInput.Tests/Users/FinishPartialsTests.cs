using System.IO;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// #34: input buffering through a loop's frame; #36: forceful operations stay forceful; #40: profile ids, load
/// diagnostics and the user's devices; #43: how the editor names trigger groups.
/// </summary>
[Collection("Godot")]
public sealed class FinishPartialsTests
{
    private static (EnhancedInput Host, InputUser User, EnhancedInputAction Jump) Setup()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var user = host.CreateUser(InputRoute.Manual());
        var jump = Make.Action("jump");
        user.PushContext(Make.Context("C", Make.Bind(jump, InputSource.Nothing())));
        _ = user.Physics;   // the loop views are made on first use
        _ = user.Process;
        return (host, user, jump);
    }

    // One press: down for a tick, then up for a tick (one activation).
    private static void Press(EnhancedInput host, InputUser user, EnhancedInputAction action)
    {
        user.Inject(action, true);
        host.Tick(Rig.Dt);
        host.Tick(Rig.Dt);
    }

    [Fact]
    public void AFrameConsumesOnlyWhatItPublished_AndConsumptionIsShared()
    {
        var (host, user, jump) = Setup();
        try
        {
            Press(host, user, jump);
            host.PublishFrames(InputLoop.Physics);
            host.PublishFrames(InputLoop.Process);
            Press(host, user, jump);   // a second activation, not published yet
            user.Physics.HasBufferedTrigger(jump, 1.0).Should().BeTrue();

            user.Physics.TryConsumeBufferedTrigger(jump, 1.0).Should().BeTrue("the published activation");
            user.Physics.TryConsumeBufferedTrigger(jump, 1.0).Should().BeFalse("once");
            user.Process.HasBufferedTrigger(jump, 1.0).Should().BeFalse("consumption is the user's: the other loop's frame published the same one");
            user.HasBufferedTrigger(jump, 1.0).Should().BeTrue("the newer activation, unpublished, is still there");

            host.PublishFrames(InputLoop.Physics);
            user.Physics.TryConsumeBufferedTrigger(jump, 1.0).Should().BeTrue("the next publication shows it");
            user.TryConsumeBufferedTrigger(jump, 1.0).Should().BeFalse("and it is used up for the user too");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ConsumingLive_UsesUpWhatAFramePublished()
    {
        var (host, user, jump) = Setup();
        try
        {
            Press(host, user, jump);
            host.PublishFrames(InputLoop.Physics);
            Press(host, user, jump);
            user.TryConsumeBufferedTrigger(jump, 1.0).Should().BeTrue();
            user.Physics.HasBufferedTrigger(jump, 1.0).Should().BeFalse("a newer activation was used: the older one counts as used too");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AFramesWindow_IsMeasuredFromItsPublication()
    {
        var (host, user, jump) = Setup();
        try
        {
            Press(host, user, jump);
            for (int i = 0; i < 10; i++) host.Tick(Rig.Dt);
            host.PublishFrames(InputLoop.Physics);
            user.Physics.HasBufferedTrigger(jump, 0.05).Should().BeFalse("about 0.18 s before the publication");
            user.Physics.HasBufferedTrigger(jump, 0.5).Should().BeTrue();
            user.Physics.Call("has_buffered_trigger", jump, 0.5).AsBool().Should().BeTrue();
            user.Physics.Call("try_consume_buffered_trigger", jump, 0.5).AsBool().Should().BeTrue();

            Press(host, user, jump);
            host.PublishFrames(InputLoop.Physics);
            for (int i = 0; i < 20; i++) host.Tick(Rig.Dt);   // input time moves on; no publication
            user.HasBufferedTrigger(jump, 0.1).Should().BeFalse("live, the press is a third of a second old");
            user.Physics.HasBufferedTrigger(jump, 0.1).Should().BeTrue("the frame measures from its publication, right after the press");

            user.Inject(jump, true);
            host.Tick(Rig.Dt);
            host.PublishFrames(InputLoop.Physics);
            user.Physics.TryConsumeBufferedTrigger(jump, 0).Should().BeTrue("triggered at the publication: no window needed");
            user.Close();
            user.Physics.TryConsumeBufferedTrigger(jump, 1.0).Should().BeFalse("a closed user consumes nothing");
        }
        finally { host.Free(); }
    }

    // The buffer across the user's lifecycle (#34 review): what a frame published is forgotten by a cut-off after the
    // publication, survives what does not cut the action off, and is consumed at most once whatever happens in between.

    [Fact]
    public void ABufferedActivation_IsForgottenWhenItsContextGoesAfterThePublication()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var jump = Make.Action("jump");
            var context = Make.Context("C", Make.Bind(jump, InputSource.Nothing()));
            user.PushContext(context);
            _ = user.Physics;
            Press(host, user, jump);
            host.PublishFrames(InputLoop.Physics);
            user.Physics.HasBufferedTrigger(jump, 1.0).Should().BeTrue();

            user.ForceRemoveContext(context).Should().BeTrue();
            user.Physics.TryConsumeBufferedTrigger(jump, 1.0).Should().BeFalse("removing the context cut the action off");
            user.PushContext(context);
            user.Physics.TryConsumeBufferedTrigger(jump, 1.0).Should().BeFalse("bringing it back does not bring the press back");

            for (int i = 0; i < 40; i++) host.Tick(Rig.Dt);   // long enough for an unbound action's state to be put away
            host.PublishFrames(InputLoop.Physics);
            user.Physics.TryConsumeBufferedTrigger(jump, 1.0).Should().BeFalse();
            Press(host, user, jump);
            host.PublishFrames(InputLoop.Physics);
            user.Physics.TryConsumeBufferedTrigger(jump, 1.0).Should().BeTrue("a new press after it counts");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ABufferedActivation_IsForgottenByClearInputAfterThePublication()
    {
        var (host, user, jump) = Setup();
        try
        {
            Press(host, user, jump);
            host.PublishFrames(InputLoop.Physics);
            host.PublishFrames(InputLoop.Process);
            user.ClearInput();
            user.Physics.TryConsumeBufferedTrigger(jump, 1.0).Should().BeFalse("a clear cuts the action off at once");
            user.Process.HasBufferedTrigger(jump, 1.0).Should().BeFalse();
            user.HasBufferedTrigger(jump, 1.0).Should().BeFalse();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ABufferedActivation_IsKeptAcrossARebind_AndConsumedOnce()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var jump = Make.Action("jump");
            var binding = Make.Bind(jump, InputSource.ForKey(Key.Space));
            binding.RebindId = "jump";
            user.PushContext(Make.Context("C", binding));
            _ = user.Physics;
            _ = user.Process;
            Press(host, user, jump);
            host.PublishFrames(InputLoop.Physics);
            host.PublishFrames(InputLoop.Process);

            user.Rebinding.Rebind("jump", InputSource.ForKey(Key.K));
            user.Physics.TryConsumeBufferedTrigger(jump, 1.0).Should().BeTrue("the press happened; a new key for later presses does not undo it");
            user.Process.TryConsumeBufferedTrigger(jump, 1.0).Should().BeFalse("once, for the user");
            user.TryConsumeBufferedTrigger(jump, 1.0).Should().BeFalse();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void SeveralActivationsInOnePublication_AreConsumedOnce()
    {
        var (host, user, jump) = Setup();
        try
        {
            Press(host, user, jump);
            Press(host, user, jump);
            Press(host, user, jump);
            host.PublishFrames(InputLoop.Physics);
            user.Physics.GetState(jump).ActivationCount.Should().Be(3UL);
            user.Physics.TryConsumeBufferedTrigger(jump, 1.0).Should().BeTrue();
            user.Physics.TryConsumeBufferedTrigger(jump, 1.0).Should().BeFalse("the buffer holds the latest activation, not a queue");
            user.HasBufferedTrigger(jump, 1.0).Should().BeFalse();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AFrameKeptAfterItsUserCloses_ReadsAsEmpty()
    {
        var (host, user, jump) = Setup();
        try
        {
            Press(host, user, jump);
            host.PublishFrames(InputLoop.Physics);
            var frame = user.Physics;
            user.Close();
            frame.HasBufferedTrigger(jump, 1.0).Should().BeFalse();
            frame.TryConsumeBufferedTrigger(jump, 1.0).Should().BeFalse();
            frame.WasTriggered(jump).Should().BeFalse();
            host.Tick(Rig.Dt);
            host.PublishFrames(InputLoop.Physics);
            frame.TryConsumeBufferedTrigger(jump, 1.0).Should().BeFalse("nor after later publications");
        }
        finally { host.Free(); }
    }

    // A frame made after input happened (an internal runtime's view, made on first use) starts with the latest tick's
    // facts, and with that tick's input time: an old press nobody consumed is old, not "within the window". (A user's
    // views exist from its creation and take facts and time together at each publication.)
    [Fact]
    public void AFrameMadeLater_DoesNotTakeAnOldPressAsRecent()
    {
        var jump = Make.Action("jump");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, InputSource.Nothing())));
        rig.Player.StartInjecting(jump, new Vector4(1f, 0f, 0f, 0f));   // held for half a second, never consumed
        for (int i = 0; i < 30; i++) rig.Tick();
        rig.Player.StopInjecting(jump);
        for (int i = 0; i < 5 && !rig.Player.WasCompleted(jump); i++) rig.Tick();   // let go in the latest tick
        rig.Player.WasCompleted(jump).Should().BeTrue();

        var frame = rig.Player.PhysicsFrame;   // made now: it starts with the release
        frame.GetState(jump).ActivationCount.Should().Be(1UL, "the view starts with the latest tick's facts");
        frame.TryConsumeBufferedTrigger(jump, 0.15).Should().BeFalse("the press is half a second old");
        frame.HasBufferedTrigger(jump, 1.0).Should().BeTrue("within a long enough window it is still there");
    }
    [Fact]
    public void LoadWarnings_AreASnapshot_AndABlankNameIsInvalid()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var folder = Path.Combine(Path.GetTempPath(), "gei-profile-snap-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var profiles = host.CreateUser(InputRoute.Manual(), new InputUserOptions { ProfileId = "p" }).Profiles;
            var path = Path.Combine(folder, "partial.json");
            File.WriteAllText(path, "{\"format\": 1, \"overrides\": [{\"source\": {}}]}");
            profiles.Load(path.Replace('\\', '/')).Should().Be(ProfileLoadStatus.Loaded);
            var kept = profiles.LastLoadWarnings;
            kept.Should().HaveCount(1);
            (kept is System.Collections.Generic.List<string>).Should().BeFalse("not the runtime's own list");

            profiles.Load(Path.Combine(folder, "none.json").Replace('\\', '/')).Should().NotBe(ProfileLoadStatus.Loaded);
            kept.Should().HaveCount(1, "a later load does not change what an earlier one reported");
            profiles.LastLoadWarnings.Should().BeEmpty();

            profiles.Load(path.Replace('\\', '/')).Should().Be(ProfileLoadStatus.Loaded);
            profiles.LastLoadWarnings.Should().HaveCount(1);
            profiles.LoadNamed("  ").Should().NotBe(ProfileLoadStatus.Loaded);
            profiles.LastLoadStatus.Should().Be(ProfileLoadStatus.InvalidName);
            profiles.LastLoadWarnings.Should().BeEmpty("a refused load does not keep the previous load's warnings");
            profiles.Call("get_last_load_status").AsInt32().Should().Be(6);
        }
        finally
        {
            host.Free();
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void NamedProfiles_StayInTheUsersFolder()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var alice = host.CreateUser(InputRoute.Manual(), new InputUserOptions { ProfileId = "gei-test-alice" }).Profiles;
        var bob = host.CreateUser(InputRoute.Manual(), new InputUserOptions { ProfileId = "gei-test-bob" }).Profiles;
        var bobsFile = ProjectSettings.GlobalizePath($"{bob.Folder}/main.json");
        try
        {
            bob.SaveAs("main").Should().Be(Error.Ok);
            File.Exists(bobsFile).Should().BeTrue();
            alice.Current.Name = "mine";

            foreach (var name in new[] { "", "  ", null, "../gei-test-bob/main", "..\\gei-test-bob\\main", "a/b", "c:main" })
            {
                alice.LoadNamed(name).Should().NotBe(ProfileLoadStatus.Loaded, name ?? "null");
                alice.LastLoadStatus.Should().Be(ProfileLoadStatus.InvalidName, name ?? "null");
                alice.Delete(name).Should().NotBe(Error.Ok, name ?? "null");
                alice.SaveAs(name).Should().Be(Error.InvalidParameter, name ?? "null");
            }
            alice.Current.Name.Should().Be("mine", "nothing was loaded, and a refused save does not rename");
            File.Exists(bobsFile).Should().BeTrue("another user's profile is out of reach");

            alice.LoadNamed("..").Should().NotBe(ProfileLoadStatus.Loaded);
            alice.LastLoadStatus.Should().Be(ProfileLoadStatus.Missing, "\"..\" alone is a file name in the folder, not a step out of it");
            alice.LoadNamed("main").Should().NotBe(ProfileLoadStatus.Loaded, "alice has no profile of that name");
            alice.LastLoadStatus.Should().Be(ProfileLoadStatus.Missing);
            alice.SaveAs("left-handed").Should().Be(Error.Ok);
            alice.Current.Name.Should().Be("left-handed", "a successful save takes the name");
            alice.LoadNamed("left-handed").Should().Be(ProfileLoadStatus.Loaded);
            alice.Delete("left-handed").Should().Be(Error.Ok);
            alice.SaveAs("my.backup").Should().Be(Error.Ok, "a dot stays in the folder");
            alice.List().Should().Contain("my.backup");
            alice.LoadNamed("my.backup").Should().Be(ProfileLoadStatus.Loaded, "every listed name loads");
            alice.Delete("my.backup").Should().Be(Error.Ok);
            bob.Delete("main").Should().Be(Error.Ok);
        }
        finally
        {
            host.Free();
            foreach (var id in new[] { "gei-test-alice", "gei-test-bob" })
            {
                var dir = ProjectSettings.GlobalizePath($"user://input/{id}");
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void AFailedSaveAs_KeepsTheProfilesName()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var profiles = host.CreateUser(InputRoute.Manual(), new InputUserOptions { ProfileId = "gei-test-blocked" }).Profiles;
        var blocker = ProjectSettings.GlobalizePath(profiles.Folder);   // a file where the folder would go: the save cannot write
        Directory.CreateDirectory(Path.GetDirectoryName(blocker)!);
        File.WriteAllText(blocker, "not a folder");
        try
        {
            profiles.Current.Name = "before";
            profiles.SaveAs("after").Should().NotBe(Error.Ok);
            profiles.Current.Name.Should().Be("before");
        }
        finally
        {
            host.Free();
            File.Delete(blocker);
        }
    }

    [Fact]
    public void TheUsersDeviceLists_MatchModes()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", "Pad 0");
            host.NotifyJoypadConnection(1, true, "guid-1", "serial-1", "Pad 1");
            var pad = host.GetJoypadDevice(1);
            var user = host.CreateUser(InputRoute.ForDevices(pad));
            user.GetOwnedDevices().Should().Contain(pad).And.NotContain(host.GetJoypadDevice(0));
            user.GetUsableDevices().Should().Contain(pad);
            user.GetOwnedDevices().Should().BeEquivalentTo(user.ControlSchemes.GetOwnedDevices());
            user.GetUsableDevices().Should().BeEquivalentTo(user.ControlSchemes.GetUsableDevices());
            user.Call("get_owned_devices").AsGodotArray().Count.Should().Be(user.GetOwnedDevices().Count);
            user.Call("get_usable_devices").AsGodotArray().Count.Should().Be(user.GetUsableDevices().Count);

            host.NotifyJoypadConnection(1, false);
            user.GetOwnedDevices().Should().Contain(pad, "a claimed pad stays the user's while unplugged");
            user.GetUsableDevices().Should().NotContain(pad, "but cannot be used");
            user.GetUsableDevices().Should().BeEquivalentTo(user.ControlSchemes.GetUsableDevices());

            user.Close();
            user.GetOwnedDevices().Should().BeEmpty();
            user.GetUsableDevices().Should().BeEmpty();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AProfileIdIsPersistentOnlyWhenGiven()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            host.CreateUser(InputRoute.Manual()).Profiles.IsIdPersistent.Should().BeFalse();
            var named = host.CreateUser(InputRoute.Manual(), new InputUserOptions { ProfileId = "player_one" });
            named.Profiles.IsIdPersistent.Should().BeTrue();
            named.Profiles.Call("is_id_persistent").AsBool().Should().BeTrue();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ALoadSaysHowItWent()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var folder = Path.Combine(Path.GetTempPath(), "gei-profile-load-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var profiles = host.CreateUser(InputRoute.Manual(), new InputUserOptions { ProfileId = "p" }).Profiles;
            profiles.LastLoadStatus.Should().Be(ProfileLoadStatus.None);

            string Write(string name, string text)
            {
                var path = Path.Combine(folder, name);
                File.WriteAllText(path, text);
                return path.Replace('\\', '/');
            }

            profiles.Load(Path.Combine(folder, "nothing.json").Replace('\\', '/')).Should().NotBe(ProfileLoadStatus.Loaded);
            profiles.LastLoadStatus.Should().Be(ProfileLoadStatus.Missing);

            profiles.Load(Write("text.json", "hello")).Should().NotBe(ProfileLoadStatus.Loaded);
            profiles.LastLoadStatus.Should().Be(ProfileLoadStatus.NotAProfile);
            profiles.LastLoadWarnings.Should().ContainSingle(w => w.StartsWith("not JSON"));

            profiles.Load(Write("future.json", "{\"format\": 999}")).Should().NotBe(ProfileLoadStatus.Loaded);
            profiles.LastLoadStatus.Should().Be(ProfileLoadStatus.UnsupportedFormat);

            profiles.Load(Write("partial.json", "{\"format\": 1, \"overrides\": [{\"source\": {}}]}")).Should().Be(ProfileLoadStatus.Loaded);
            profiles.LastLoadStatus.Should().Be(ProfileLoadStatus.Loaded);
            profiles.LastLoadWarnings.Should().ContainSingle(w => w.Contains("without an id"));
            profiles.Call("get_last_load_status").AsInt32().Should().Be((int)ProfileLoadStatus.Loaded);
            profiles.Call("get_last_load_warnings").AsStringArray().Should().HaveCount(1);
        }
        finally
        {
            host.Free();
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void TheEditorNamesATriggerGroupByItsModeAndTriggers()
    {
        var inner = new TriggerGroup { Mode = TriggerGroupMode.Any };
        inner.Triggers.Add(new TapTrigger { Enabled = false });
        var group = new TriggerGroup { Mode = TriggerGroupMode.All };
        group.Triggers.Add(new HoldTrigger());
        group.Triggers.Add(inner);
        var label = SequenceWorkspace.TriggerLabel(group);
        label.Should().StartWith("All of ").And.Contain("[Any of ").And.Contain("(off)]");
        SequenceWorkspace.TriggerLabel(new TriggerGroup()).Should().Be("All of nothing");

        var cycle = new TriggerGroup();
        cycle.Triggers.Add(cycle);
        SequenceWorkspace.TriggerLabel(cycle).Should().Contain("…", "a group inside itself stops");
    }

    [Fact]
    public void ATriggerGroupsLabel_ShowsItsChildrensRoles()
    {
        var group = TriggerGroup.Of(TriggerGroupMode.All,
            new HoldTrigger(),
            new ConditionTrigger { Mode = ConditionTriggerMode.Require },   // implicit
            new CooldownTrigger { Enabled = false });             // a blocker, off
        var inner = TriggerGroup.Of(TriggerGroupMode.Any, new TapTrigger());
        inner.GroupRole = TriggerRole.Implicit;
        group.Triggers.Add(inner);

        SequenceWorkspace.TriggerLabel(group).Should().Be("All of Hold, Condition (required), Cooldown (off) (blocks), [Any of Tap] (required)");
        SequenceWorkspace.TriggerLabel(TriggerGroup.Of(TriggerGroupMode.All, new HoldTrigger(), new TapTrigger()))
            .Should().Be("All of Hold, Tap", "explicit children need no mark");
    }
}
