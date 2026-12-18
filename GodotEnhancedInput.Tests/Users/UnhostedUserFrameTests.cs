using System;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// The owner's Step 4 decision 2 (G4): a user made with <c>new InputUser()</c> belongs to no host and reads as closed,
/// so its <see cref="InputUser.Process"/> and <see cref="InputUser.Physics"/> are null in C# (they threw a
/// NullReferenceException) as in scripts. A host's user keeps its frames, open and after it closes; a disposed handle
/// still throws; an unhosted user does not become a working one.
/// </summary>
[Collection("Godot")]
public sealed class UnhostedUserFrameTests
{
    private const string Source = """
        extends RefCounted
        func frames(user) -> Array:
            return [user.process, user.physics]
        func unhosted() -> Array:
            var user = InputUser.new()
            return [user.process, user.physics, user.is_open()]
        """;

    private static GodotObject Script()
    {
        var script = new GDScript { SourceCode = Source };
        Assert.Equal(Error.Ok, script.Reload());
        var o = new RefCounted();
        o.SetScript(script);
        return o;
    }

    [Fact]
    public void AnUnhostedUser_HasNoFrames_InCSharpAndInScripts()
    {
        var user = new InputUser();
        Assert.Null(user.Process);
        Assert.Null(user.Physics);
        Assert.False(user.IsOpen);
        Assert.Null(user.Process);   // reading does not make it a working user

        using var script = Script();
        var read = script.Call("frames", user).AsGodotArray();
        Assert.Null(read[0].AsGodotObject());
        Assert.Null(read[1].AsGodotObject());
        var made = script.Call("unhosted").AsGodotArray();
        Assert.Null(made[0].AsGodotObject());
        Assert.Null(made[1].AsGodotObject());
        Assert.False(made[2].AsBool());
    }

    [Fact]
    public void AHostsUser_KeepsItsFrames_OpenAndClosed_AndADisposedHandleThrows()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var process = user.Process;
            var physics = user.Physics;
            Assert.NotNull(process);
            Assert.NotNull(physics);
            Assert.NotSame(process, physics);
            Assert.Equal(InputLoop.Process, process.Loop);
            Assert.Equal(InputLoop.Physics, physics.Loop);
            using var script = Script();
            var read = script.Call("frames", user).AsGodotArray();
            Assert.Same(process, read[0].AsGodotObject());
            Assert.Same(physics, read[1].AsGodotObject());

            user.Close();
            Assert.NotNull(user.Process);   // a closed user's frames read as before
            Assert.NotNull(user.Physics);

            var disposed = host.CreateUser(InputRoute.Manual());
            disposed.Dispose();
            Assert.Throws<ObjectDisposedException>(() => disposed.Process);
            Assert.Throws<ObjectDisposedException>(() => disposed.Physics);
        }
        finally { host.Free(); }
    }
}
