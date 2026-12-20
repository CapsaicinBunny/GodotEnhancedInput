using Godot;

namespace GodotEnhancedInput.Tests.KnownDefects;

/// <summary>
/// #169. <see cref="AnActionPassedFromGDScript_LeavesNothingForTheFinalizer"/>: an object GDScript passes to a generated
/// form's <c>Variant</c> parameter (an action or context by name or by object: <c>is_pressed(action)</c>,
/// <c>get_state(action)</c>…) reaches C# as a Variant Godot's glue copies for the call (<c>VariantUtils.ConvertTo</c>),
/// which nothing else disposes. Fixed by option B (the form disposes it when it returns); kept as the measure's control.
/// <para>
/// <see cref="ADeviceArrayPassedFromGDScript_LeavesNothingForTheFinalizer"/>: a form that takes a typed Godot collection
/// (<c>InputRoute.with_devices(Array)</c>, <c>without_devices</c>, <c>EnhancedInput.set_device_pose(Dictionary)</c>) gets
/// a C# wrapper of it made by Godot's glue, which nothing else disposes: the finalizer released the array, and with it
/// the devices it holds, on its own thread. Fixed the same way (the form disposes the wrapper when it returns, the owner's
/// 2026-12-20 decision); kept as the measure's control, which fails again if the generated release is removed.
/// </para>
/// </summary>
[Collection("Godot")]
public sealed class ScriptArgumentKnownDefects
{
    private const string PollSource = """
        extends RefCounted
        func poll(user, jump):
            user.is_input_down(jump)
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
                Variant u = user, j = jump;
                try
                {
                    using (var again = runner.Call("poll", u, j)) { }
                }
                finally { u.Dispose(); j.Dispose(); }   // the test's own references, released before the count
                inside = jump.GetReferenceCount();
            }
            finally { GC.EndNoGCRegion(); }
            Users.LifecycleBoundsTests.Collect();
            Assert.Equal(inside, jump.GetReferenceCount());
        }
        finally { host.Free(); }
    }

    private const string WithDevicesSource = """
        extends RefCounted
        func route(route, pad):
            return route.with_devices([pad])
        """;

    [Fact(Explicit = true)]
    [Trait("KnownDefect", "#169")]
    public void ADeviceArrayPassedFromGDScript_LeavesNothingForTheFinalizer()
    {
        using var w = new Api.Behavior.ParityWorld();
        var pad = w.Pad;
        var route = InputRoute.ForDevices();
        var script = new GDScript { SourceCode = WithDevicesSource };
        Assert.Equal(Error.Ok, script.Reload());
        var runner = new RefCounted();
        runner.SetScript(script);
        Variant r = route, p = pad;
        try
        {
            using (var first = runner.Call("route", r, p)) { }
            Users.LifecycleBoundsTests.Collect();
            int inside;
            Assert.True(GC.TryStartNoGCRegion(16 * 1024 * 1024));
            try
            {
                using (var again = runner.Call("route", r, p)) { }
                inside = pad.GetReferenceCount();
            }
            finally { GC.EndNoGCRegion(); }
            Users.LifecycleBoundsTests.Collect();
            Assert.Equal(inside, pad.GetReferenceCount());
        }
        finally { r.Dispose(); p.Dispose(); }
    }
}
