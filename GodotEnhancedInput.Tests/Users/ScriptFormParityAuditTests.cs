using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// Script forms that no other test pinned to their C# member's answer. Found by the API and metadata foundations
/// audit by planting a bug in each form and running the whole suite: negating is_action_enabled, returning the linear
/// velocity as get_pose's angular_velocity, and making clear_all_contexts or refresh_bindings do nothing all passed
/// every test. Each test here compares the script form with the C# member on values where every field differs, so a
/// swapped or dropped field fails, and a form that does nothing fails on what the member changes.
/// </summary>
[Collection("Godot")]
public sealed class ScriptFormParityAuditTests
{
    private static (EnhancedInput Host, InputUser User) Host(params EnhancedInputAction[] actions)
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var user = host.CreateUser(InputRoute.Manual());
        var bindings = new ActionBinding[actions.Length];
        for (int i = 0; i < actions.Length; i++) bindings[i] = Make.Bind(actions[i], InputSource.Nothing());
        user.PushContext(Make.Context("C", bindings));
        return (host, user);
    }

    [Fact]
    public void IsActionEnabled_AnswersAsCSharp_InBothStates()
    {
        var jump = Make.Action("jump");
        var (host, user) = Host(jump);
        try
        {
            foreach (bool enabled in new[] { true, false, true })
            {
                user.SetActionEnabled(jump, enabled);
                Assert.Equal(user.IsActionEnabled(jump), user.Call("is_action_enabled", jump).AsBool());
                Assert.Equal(enabled, user.Call("is_action_enabled", "jump").AsBool());
                Assert.True(user.Call("set_action_enabled", jump, !enabled).AsBool());
                Assert.Equal(!enabled, user.IsActionEnabled(jump));
            }
        }
        finally { host.Free(); }
    }

    [Fact]
    public void GetPose_GivesEveryFieldOfTheCSharpPose()
    {
        var hand = EnhancedInputAction.Create("hand", ActionValueKind.Pose3D);
        var (host, user) = Host(hand);
        try
        {
            var all = TrackingFlags.Position | TrackingFlags.Rotation | TrackingFlags.LinearVelocity | TrackingFlags.AngularVelocity;
            user.Inject(hand, ActionValue.FromPose(new InputPose
            {
                Position = new Vector3(1, 2, 3), Rotation = new Quaternion(Vector3.Up, 0.5f),
                LinearVelocity = new Vector3(4, 5, 6), AngularVelocity = new Vector3(7, 8, 9), Tracking = all,
            }));
            host.Tick(Rig.Dt);
            Assert.True(user.Read(hand).TryAsPose(out var pose));
            var data = user.Call("get_pose", hand).AsGodotDictionary();
            Assert.Equal(pose.Position, data["position"].AsVector3());
            Assert.Equal(pose.Rotation, data["rotation"].AsQuaternion());
            Assert.Equal(pose.LinearVelocity, data["linear_velocity"].AsVector3());
            Assert.Equal(pose.AngularVelocity, data["angular_velocity"].AsVector3());
            Assert.Equal((int)pose.Tracking, data["tracking"].AsInt32());
            Assert.Equal(pose.Transform, data["transform"].AsTransform3D());
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ClearAllContexts_ClearsAsCSharp()
    {
        var jump = Make.Action("jump");
        var (host, user) = Host(jump);
        try
        {
            user.PushContext(Make.Context("D", Make.Bind(Make.Action("fire"), InputSource.Nothing())));
            Assert.NotEmpty(user.Contexts);
            Assert.True(user.Call("clear_all_contexts").AsBool());
            Assert.Empty(user.Contexts);
        }
        finally { host.Free(); }
    }

    // refresh_bindings is observable as a compile of the active bindings on the next tick (nothing else changes when the
    // bindings were not edited in place).
    [Fact]
    public void RefreshBindings_CompilesTheBindingsAgain_AsCSharp()
    {
        var jump = Make.Action("jump");
        var (host, user) = Host(jump);
        try
        {
            var runtime = user.State.Runtime;
            host.Tick(Rig.Dt);
            int compiles = runtime.PlanCompileCount;
            host.Tick(Rig.Dt);
            Assert.Equal(compiles, runtime.PlanCompileCount);

            Assert.True(user.Call("refresh_bindings").AsBool());
            host.Tick(Rig.Dt);
            Assert.Equal(compiles + 1, runtime.PlanCompileCount);

            user.RefreshBindings();
            host.Tick(Rig.Dt);
            Assert.Equal(compiles + 2, runtime.PlanCompileCount);
        }
        finally { host.Free(); }
    }
}
