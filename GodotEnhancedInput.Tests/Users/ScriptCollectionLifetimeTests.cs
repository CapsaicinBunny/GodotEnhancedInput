using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// #169, the collections the generated script forms return (inventory: /mnt/project-files/issue169/collection-inventory.md
/// in the project, summarized in the PR). What any lifetime policy for them must keep: a collection GDScript holds after
/// the call is the script's, nested dictionaries and arrays included, and its elements are shared, never owned. These
/// pass on alpha 6 and must keep passing whatever releases the C# side.
/// </summary>
[Collection("Godot")]
public sealed class ScriptCollectionLifetimeTests
{
    private static GodotObject Runner(string source)
    {
        var script = new GDScript { SourceCode = source };
        Assert.Equal(Error.Ok, script.Reload());
        var runner = new RefCounted();
        runner.SetScript(script);
        return runner;
    }

    private const string KeeperSource = """
        extends RefCounted
        var kept_state
        var kept_all
        var kept_devices
        func keep(user):
            kept_state = user.get_state("jump")
            kept_all = user.get_all_states()
            kept_devices = user.get_usable_devices()
        func poll(user):
            user.get_state("jump")
            user.get_all_states()
            user.get_usable_devices()
        func check(user) -> Dictionary:
            var record = kept_state["event_log"][0]
            var fresh = user.get_state("jump")
            return {
                "action": kept_state["action"],
                "presses": kept_state["press_count"],
                "lanes": kept_state["value"]["lanes"].size(),
                "record_event": record["event"],
                "record_device_same": record["device"] == fresh["device"],
                "device_name": kept_state["device"].get_display_name() if kept_state["device"] != null else "",
                "all": kept_all.size(),
                "all_action": kept_all[0]["action"] if kept_all.size() > 0 else null,
                "devices": kept_devices.size(),
                "device_names": kept_devices.map(func(d): return d.get_display_name()),
            }
        """;

    private static (EnhancedInput Host, InputUser User, EnhancedInputAction Jump) Pressed()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var jump = Make.Action("jump");
        var game = Make.Context("game", Make.Bind(jump, Key.Space));
        var user = host.CreateUser(InputRoute.Manual());
        user.PushContext(game);
        user.Feed(Rig.KeyEvent(Key.Space, true));
        host.Tick(Rig.Dt);
        return (host, user, jump);
    }

    [Fact]
    public void ACollectionGDScriptKeeps_StaysWhole_NestedValuesIncluded_AfterTheCSharpSideIsCollected()
    {
        var (host, user, jump) = Pressed();
        try
        {
            var runner = Runner(KeeperSource);
            runner.Call("keep", user);
            var before = runner.Call("check", user).AsGodotDictionary();
            LifecycleBoundsTests.Collect();   // every wrapper and temporary the calls left is finalized
            user.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(Rig.Dt);
            var after = runner.Call("check", user).AsGodotDictionary();

            Assert.Equal(jump, after["action"].AsGodotObject());
            Assert.Equal(1, after["presses"].AsInt32());
            Assert.Equal(before["lanes"].AsInt32(), after["lanes"].AsInt32());
            Assert.True(after["lanes"].AsInt32() > 0);
            Assert.Equal(before["record_event"].AsString(), after["record_event"].AsString());
            Assert.True(after["record_device_same"].AsBool());
            Assert.Equal(before["device_name"].AsString(), after["device_name"].AsString());
            Assert.Equal(before["all"].AsInt32(), after["all"].AsInt32());
            Assert.Equal(jump, after["all_action"].AsGodotObject());
            Assert.Equal(before["devices"].AsInt32(), after["devices"].AsInt32());
            Assert.Equal(before["device_names"].AsGodotArray().Count, after["device_names"].AsGodotArray().Count);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void PollingEveryFrame_ThenKeeping_LeavesTheSharedElementsToTheirOwners()
    {
        var (host, user, jump) = Pressed();
        try
        {
            var runner = Runner(KeeperSource);
            var actionRefs = jump.GetReferenceCount();
            for (var i = 0; i < 50; i++) runner.Call("poll", user);
            LifecycleBoundsTests.Collect();
            Assert.Equal(actionRefs, jump.GetReferenceCount());   // what the calls took, they gave back
            Assert.True(IsInstanceValid(jump));
            runner.Call("keep", user);
            LifecycleBoundsTests.Collect();
            Assert.True(jump.GetReferenceCount() > actionRefs);   // the script's kept dictionaries hold the action
        }
        finally { host.Free(); }
    }

    private static bool IsInstanceValid(GodotObject o) => GodotObject.IsInstanceValid(o);
}
