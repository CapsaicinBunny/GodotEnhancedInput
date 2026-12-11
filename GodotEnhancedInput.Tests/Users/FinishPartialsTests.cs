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
            user.Physics.WasTriggeredWithin(jump, 1.0).Should().BeTrue();

            user.Physics.ConsumeTriggered(jump, 1.0).Should().BeTrue("the published activation");
            user.Physics.ConsumeTriggered(jump, 1.0).Should().BeFalse("once");
            user.Process.WasTriggeredWithin(jump, 1.0).Should().BeFalse("consumption is the user's: the other loop's frame published the same one");
            user.WasTriggeredWithin(jump, 1.0).Should().BeTrue("the newer activation, unpublished, is still there");

            host.PublishFrames(InputLoop.Physics);
            user.Physics.ConsumeTriggered(jump, 1.0).Should().BeTrue("the next publication shows it");
            user.ConsumeTriggered(jump, 1.0).Should().BeFalse("and it is used up for the user too");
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
            user.ConsumeTriggered(jump, 1.0).Should().BeTrue();
            user.Physics.WasTriggeredWithin(jump, 1.0).Should().BeFalse("a newer activation was used: the older one counts as used too");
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
            user.Physics.WasTriggeredWithin(jump, 0.05).Should().BeFalse("about 0.18 s before the publication");
            user.Physics.WasTriggeredWithin(jump, 0.5).Should().BeTrue();
            user.Physics.Call("was_triggered_within", jump, 0.5).AsBool().Should().BeTrue();
            user.Physics.Call("consume_triggered", jump, 0.5).AsBool().Should().BeTrue();

            user.Inject(jump, true);
            host.Tick(Rig.Dt);
            host.PublishFrames(InputLoop.Physics);
            user.Close();
            user.Physics.ConsumeTriggered(jump, 1.0).Should().BeFalse("a closed user consumes nothing");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void TheUsersDeviceLists_MatchModes()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.GetOwnedDevices().Should().BeEquivalentTo(user.Modes.GetOwnedDevices());
            user.GetUsableDevices().Should().BeEquivalentTo(user.Modes.GetUsableDevices());
            user.Call("get_owned_devices").AsGodotArray().Count.Should().Be(user.GetOwnedDevices().Count);
            user.Call("get_usable_devices").AsGodotArray().Count.Should().Be(user.GetUsableDevices().Count);
            user.Close();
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

            profiles.Load(Path.Combine(folder, "nothing.json").Replace('\\', '/')).Should().BeFalse();
            profiles.LastLoadStatus.Should().Be(ProfileLoadStatus.Missing);

            profiles.Load(Write("text.json", "hello")).Should().BeFalse();
            profiles.LastLoadStatus.Should().Be(ProfileLoadStatus.NotAProfile);
            profiles.LastLoadWarnings.Should().ContainSingle(w => w.StartsWith("not JSON"));

            profiles.Load(Write("future.json", "{\"format\": 999}")).Should().BeFalse();
            profiles.LastLoadStatus.Should().Be(ProfileLoadStatus.UnsupportedFormat);

            profiles.Load(Write("partial.json", "{\"format\": 1, \"overrides\": [{\"source\": {}}]}")).Should().BeTrue();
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
}
