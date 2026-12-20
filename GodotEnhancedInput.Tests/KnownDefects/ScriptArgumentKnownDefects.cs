using Godot;

namespace GodotEnhancedInput.Tests.KnownDefects;

/// <summary>
/// #169, found while measuring option A: an object GDScript passes to a generated form's <c>Variant</c> parameter (the
/// forms that take an action or a context by name or by object: <c>is_pressed(action)</c>, <c>get_state(action)</c>,
/// <c>layouts.get_bindings(context)</c>…) reaches C# as a Variant Godot's glue copies for the call
/// (<c>VariantUtils.ConvertTo&lt;Variant&gt;</c>), which nothing disposes: the .NET finalizer releases the object's
/// reference on its own thread, as it did the returned collections'. A HUD that polls an action object every frame
/// leaves one such release per call. Typed object parameters (an <c>InputDeviceInfo</c>) are not copied and leave
/// nothing. Reported for a decision (a public form's Variant can be its C# caller's, so the form cannot dispose it);
/// not fixed. The measure is ScriptCollectionPollReleaseTests'.
/// </summary>
[Collection("Godot")]
public sealed class ScriptArgumentKnownDefects
{
    private const string PollSource = """
        extends RefCounted
        func poll(user, jump):
            user.is_pressed(jump)
            user.is_triggered(jump)
        """;

    [Fact(Explicit = true)]
    [Trait("KnownDefect", "#169")]
    public void AnActionPassedFromGDScript_LeavesNothingForTheFinalizer()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("jump");
            var game = Make.Context("game", Make.Bind(jump, Key.Space));
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(game);
            host.Tick(Rig.Dt);
            var script = new GDScript { SourceCode = PollSource };
            Assert.Equal(Error.Ok, script.Reload());
            var runner = new RefCounted();
            runner.SetScript(script);

            using (var first = runner.Call("poll", user, jump)) { }
            Users.LifecycleBoundsTests.Collect();
            int inside;
            Assert.True(GC.TryStartNoGCRegion(16 * 1024 * 1024));
            try
            {
                using Variant u = user, j = jump;
                using (var again = runner.Call("poll", u, j)) { }
                inside = jump.GetReferenceCount();
            }
            finally { GC.EndNoGCRegion(); }
            Users.LifecycleBoundsTests.Collect();
            Assert.Equal(inside, jump.GetReferenceCount());
        }
        finally { host.Free(); }
    }
}
