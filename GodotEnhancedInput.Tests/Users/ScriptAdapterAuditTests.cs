using System;
using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// The shared adapters every generated script form goes through, pinned where planting a bug in them passed every
/// other test (Step 4 mutation run): an action resource resolved by its name instead of as itself, and the call guard
/// taking any exception for a caller error.
/// </summary>
[Collection("Godot")]
public sealed class ScriptAdapterAuditTests
{
    // Two actions may share a name. A resource argument is that action, as in C#; only a String is looked up by name.
    [Fact]
    public void AnActionResource_IsThatAction_NotTheOneWithItsName()
    {
        var bound = Make.Action("jump");
        var other = Make.Action("jump");
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var user = host.CreateUser(InputRoute.Manual());
        try
        {
            user.PushContext(Make.Context("C", Make.Bind(bound, InputSource.Nothing())));
            user.SetActionEnabled(bound, false);
            Assert.False(user.IsActionEnabled(bound));
            Assert.True(user.IsActionEnabled(other));

            Assert.Equal(user.IsActionEnabled(other), user.Call("is_action_enabled", other).AsBool());
            Assert.Equal(user.IsActionEnabled(bound), user.Call("is_action_enabled", bound).AsBool());
            Assert.False(user.Call("is_action_enabled", "jump").AsBool());   // the name finds the bound one

            Assert.True(user.Call("set_action_enabled", other, false).AsBool());
            Assert.False(user.IsActionEnabled(other));
            Assert.True(user.Call("set_action_enabled", bound, true).AsBool());
            Assert.True(user.IsActionEnabled(bound));
        }
        finally { host.Free(); }
    }

    // D7: a caller error is reported to the script and answered with the neutral value; any other exception is not
    // caught, so a bug inside the plugin is never hidden as a refused call.
    [Fact]
    public void OnlyCallerErrors_AreRefusedCalls()
    {
        foreach (var e in new Exception[]
                 {
                     new ArgumentException("x"), new ArgumentNullException("x"), new ArgumentOutOfRangeException("x"),
                     new InvalidOperationException("x"), new ObjectDisposedException("x"),
                 })
            Assert.True(UserChanges.IsCallerError(e), e.GetType().Name);
        foreach (var e in new Exception[]
                 {
                     new NullReferenceException(), new KeyNotFoundException(), new IndexOutOfRangeException(),
                     new NotImplementedException(), new FormatException(), new Exception("x"),
                 })
            Assert.False(UserChanges.IsCallerError(e), e.GetType().Name);
    }
}
