using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// What the earlier audit left out of a user's features: <see cref="InputUserNode"/>'s manual route, configuration and
/// contexts and its own loops; a user's <see cref="InputUserControlSchemes"/> (locking, groups, the cut a switch makes, in
/// C# and GDScript) and <see cref="InputUserSettings"/> (precedence, hold-to-toggle), and <see cref="InputUserView"/> (overrides over a camera); and an <see cref="ActionSnapshot"/> read
/// directly over a hold's whole life.
/// </summary>
[Collection("Godot")]
public sealed class UserFeatureCoverageTests(EngineFixture fixture)
{
    private static EnhancedInput Host() => new() { TickMode = TickMode.Manual };

    private static void Remove(Node node) => node.GetParent()?.RemoveChild(node);

    // ------------------------------------------------------------------
    //  InputUserNode
    // ------------------------------------------------------------------

    [Fact]
    public void AUserNode_PushesTheStartupContextsThenItsOwn_SkippingEmptySlots_OnAManualRoute()
    {
        var jump = Make.Action("node_jump");
        var startup = Make.Context("startup", Make.Bind(jump, Key.Space));
        var extra = Make.Context("extra");
        var config = new EnhancedInputConfig();
        config.StartupContexts.Add(startup);
        var node = new InputUserNode { OwnHost = true, Route = InputUserNodeRoute.Manual, Configuration = config, ProfileId = "node_cov", Name = "pilot" };
        node.Contexts.Add(null);
        node.Contexts.Add(extra);
        try
        {
            node.User.Should().BeNull("not in the tree yet");
            node.Host.Should().BeNull();
            fixture.Tree.Root.AddChild(node);
            var user = node.User;
            user.Route.IsManual.Should().BeTrue();
            user.Route.Window.Should().BeNull();
            user.Configuration.Should().BeSameAs(config);
            user.Profiles.Id.Should().Be("node_cov");
            user.Name.Should().Be("pilot");
            user.Contexts.Should().BeEquivalentTo(new[] { startup, extra }, "the empty slot is skipped");

            node.Host.ReleaseStuckInput = false;
            node._Input(Rig.KeyEvent(Key.Space, true));
            node._Process(Rig.Dt);
            user.IsTriggered(jump).Should().BeFalse("a manual route takes nothing from Godot, even listened to");
            user.Feed(Rig.KeyEvent(Key.Space, true));
            node._Process(Rig.Dt);
            user.IsTriggered(jump).Should().BeTrue("it is fed");
        }
        finally
        {
            Remove(node);
            node.Free();
        }
    }

    [Fact]
    public void AUserNode_PublishesEachLoopFromItsOwnCallback_AndOutlivesADisposedHandle()
    {
        var jump = Make.Action("node_loop_jump");
        var node = new InputUserNode { OwnHost = true, Route = InputUserNodeRoute.Manual };
        node.Contexts.Add(Make.Context("game", Make.Bind(jump, Key.Space)));
        try
        {
            fixture.Tree.Root.AddChild(node);
            var user = node.User;
            user.Feed(Rig.KeyEvent(Key.Space, true));
            node._Process(Rig.Dt);
            user.Process.Epoch.Should().Be(1UL, "the process callback ticks and publishes the process loop");
            user.Process.WasPressed(jump).Should().BeTrue();
            user.Physics.Epoch.Should().Be(0UL, "not the physics loop");

            node._PhysicsProcess(Rig.Dt);
            user.Physics.Epoch.Should().Be(1UL);
            user.Physics.WasPressed(jump).Should().BeTrue();
            user.CaptureTick().Tick.Should().Be(1UL, "the physics callback publishes but does not tick");

            var id = user.Id;
            user.Dispose();
            node.User.Should().NotBeNull("a disposed handle does not end the user");
            node.User.Id.Should().Be(id);
            node.User.IsOpen.Should().BeTrue();
            node.get_user().Should().BeSameAs(node.User);
            node.get_host().Should().BeSameAs(node.Host);
        }
        finally
        {
            Remove(node);
            node.Free();
        }
    }

    // ------------------------------------------------------------------
    //  ControlSchemes
    // ------------------------------------------------------------------

    private static (EnhancedInput Host, InputUser User, InputControlScheme Keys, InputControlScheme Pad, ActionBinding KeyBinding, ActionBinding PadBinding, EnhancedInputMappingContext Context) ControlSchemes()
    {
        var host = Host();
        var jump = Make.Action("jump");
        var context = Make.Context("C");
        var keyBinding = context.Add(jump, InputSource.ForKey(Key.Space)).InGroups("kbm");
        var padBinding = context.Add(jump, InputSource.ForJoyButton(JoyButton.A)).InGroups("pad");
        var keys = InputControlScheme.Create("Keys", DeviceKinds.KeyboardMouse, new[] { "kbm" }, DeviceKinds.KeyboardMouse);
        keys.SettingDefaults["sensitivity"] = 2.0;
        var pad = InputControlScheme.Create("Pad", DeviceKinds.Joypad, new[] { "pad" }, DeviceKinds.Joypad);
        var config = new EnhancedInputConfig();
        config.Contexts.Add(context);
        config.ControlSchemes.Add(keys);
        config.ControlSchemes.Add(pad);
        config.DefaultSettings["sensitivity"] = 1.0;
        config.DefaultSettings["deadzone"] = 0.2;
        var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = config });
        user.PushContext(context);
        user.ControlSchemes.Active.Should().BeSameAs(keys, "loading a configuration with modes activates its first");
        user.ControlSchemes.Active = null;
        return (host, user, keys, pad, keyBinding, padBinding, context);
    }

    [Fact]
    public void ControlSchemes_LockKeepsASchemeUntilUnlocked_AndEachChangeIsOneEvent()
    {
        var (host, user, keys, pad, keyBinding, padBinding, context) = ControlSchemes();
        try
        {
            user.ControlSchemes.Available.Should().Equal(keys, pad);
            user.ControlSchemes.Active.Should().BeNull();
            user.ControlSchemes.IsBindingActive(context, keyBinding).Should().BeTrue("no mode: every group");
            user.ControlSchemes.IsBindingActive(context, padBinding).Should().BeTrue();
            var changes = new List<InputControlScheme>();
            user.ControlSchemes.ControlSchemeChanged += changes.Add;

            user.ControlSchemes.Lock(pad);
            user.ControlSchemes.IsLocked.Should().BeTrue();
            user.ControlSchemes.Active.Should().BeSameAs(pad);
            user.ControlSchemes.IsBindingActive(context, keyBinding).Should().BeFalse();
            user.ControlSchemes.IsBindingActive(context, padBinding).Should().BeTrue();
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            user.ControlSchemes.Active.Should().BeSameAs(pad, "locked: a key does not switch it");

            user.ControlSchemes.Unlock();
            user.ControlSchemes.IsLocked.Should().BeFalse();
            user.ControlSchemes.Active.Should().BeSameAs(pad, "unlocking keeps the mode until a device switches it");
            user.ControlSchemes.Active = keys;
            user.ControlSchemes.Active = keys;
            changes.Should().Equal(pad, keys);

            Assert.Throws<ArgumentNullException>(() => user.ControlSchemes.IsBindingActive(context, null));
            Assert.Throws<ArgumentNullException>(() => user.ControlSchemes.IsBindingActive(null, keyBinding));
            Assert.Throws<ArgumentNullException>(() => user.ControlSchemes.RequiredDevicesAvailable(null));
        }
        finally { host.Free(); }
    }

    private const string SchemeSource = """
        extends RefCounted
        var seen := []

        func watch(schemes) -> void:
            schemes.ControlSchemeChanged.connect(func(scheme): seen.append(scheme))

        func switch_and_read(user, scheme) -> Array:
            var ok = user.control_schemes.set_active(scheme)
            return [ok, user.control_schemes.get_active() == scheme]

        func end_reason(user, action) -> String:
            return user.get_state(action)["end_reason"]
        """;

    // A user whose jump has one binding, in the keyboard scheme's group: switching to the pad scheme takes it away.
    internal static (EnhancedInput Host, InputUser User, EnhancedInputAction Jump, InputControlScheme Keys, InputControlScheme Pad) SchemeCut(bool padBindingToo = false)
    {
        var host = Host();
        var jump = Make.Action("cut_jump");
        var context = Make.Context("cut");
        context.Add(jump, InputSource.ForKey(Key.Space)).InGroups("kbm");
        if (padBindingToo) context.Add(jump, InputSource.ForJoyButton(JoyButton.A)).InGroups("pad");
        var keys = InputControlScheme.Create("Keys", DeviceKinds.KeyboardMouse, new[] { "kbm" });
        var pad = InputControlScheme.Create("Pad", DeviceKinds.Joypad, new[] { "pad" });
        var config = new EnhancedInputConfig();
        config.Contexts.Add(context);
        config.ControlSchemes.Add(keys);
        config.ControlSchemes.Add(pad);
        var user = host.CreateUser(InputRoute.Manual(), new InputUserOptions { Configuration = config });
        user.PushContext(context);
        user.ControlSchemes.AutoSwitch = false;
        return (host, user, jump, keys, pad);
    }

    [Fact]
    public void ControlSchemes_ASwitchCutsAHeldBindingOfTheOldScheme_WithTheSameReasonAndSignalInCSharpAndGDScript()
    {
        var (host, user, jump, keys, pad) = SchemeCut();
        try
        {
            var script = new GDScript { SourceCode = SchemeSource };
            Assert.Equal(Error.Ok, script.Reload());
            var runner = new RefCounted();
            runner.SetScript(script);
            runner.Call("watch", user.ControlSchemes);
            var changes = new List<InputControlScheme>();
            user.ControlSchemes.ControlSchemeChanged += changes.Add;
            int canceled = 0, completed = 0;
            using var onCanceled = user.OnCanceled(jump, () => canceled++);    // taken away: canceled, not completed
            using var onCompleted = user.OnCompleted(jump, () => completed++);

            // From C#.
            user.ControlSchemes.Active.Should().BeSameAs(keys);
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            user.IsTriggered(jump).Should().BeTrue();
            user.ControlSchemes.Active = pad;
            host.Tick(Rig.Dt);
            user.IsTriggered(jump).Should().BeFalse();
            (canceled, completed).Should().Be((1, 0));
            user.GetState(jump).EndReason.Should().Be(InputEndReason.ControlSchemeChanged);
            runner.Call("end_reason", user, jump).AsString().Should().Be("ControlSchemeChanged");

            // From GDScript: the same cut, once the key is pressed again under the keyboard scheme.
            user.ControlSchemes.Active = keys;
            user.Feed(Rig.KeyEvent(Key.Space, false));
            host.Tick(Rig.Dt);
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            user.IsTriggered(jump).Should().BeTrue();
            var r = runner.Call("switch_and_read", user, pad).AsGodotArray();
            r[0].AsBool().Should().BeTrue();
            r[1].AsBool().Should().BeTrue();
            host.Tick(Rig.Dt);
            (canceled, completed).Should().Be((2, 0));
            user.GetState(jump).EndReason.Should().Be(InputEndReason.ControlSchemeChanged);

            // One signal per change, the same scheme on both sides.
            changes.Should().Equal(pad, keys, pad);
            runner.Get("seen").AsGodotArray().Select(v => v.AsGodotObject()).Should().Equal(pad, keys, pad);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Settings_GoProfileThenSchemeThenConfigurationThenFallback()
    {
        var (host, user, keys, _, _, _, _) = ControlSchemes();
        try
        {
            user.Settings.GetValue("sensitivity", 9).Should().Be(1.0, "no mode: the configuration's default");
            user.ControlSchemes.Active = keys;
            user.Settings.GetValue("sensitivity", 9).Should().Be(2.0, "the mode's default wins over the configuration's");
            user.Settings.GetValue("deadzone", 9).Should().Be(0.2, "the mode has none: the configuration's");
            user.Settings.GetValue("nothing", 9).Should().Be(9.0);
            user.Settings.GetValue("", 4).Should().Be(4.0);

            user.Settings.SetValue("sensitivity", 3.5);
            user.Settings.GetValue("sensitivity").Should().Be(3.5, "the profile's wins over every default");
            user.Profiles.Current.GetSetting("sensitivity").Should().Be(3.5);
            user.Settings.Remove("sensitivity").Should().BeTrue();
            user.Settings.Remove("sensitivity").Should().BeFalse("gone already");
            user.Settings.GetValue("sensitivity").Should().Be(2.0, "the mode's default applies again");

            user.Settings.GetFlag("invert").Should().BeFalse();
            user.Settings.GetFlag("invert", fallback: true).Should().BeTrue();
            user.Settings.SetFlag("invert", true);
            user.Settings.GetFlag("invert").Should().BeTrue();
            user.Settings.GetValue("invert").Should().Be(1.0, "a flag is a setting of 1");

            Assert.Throws<ArgumentException>(() => user.Settings.SetValue("", 1));
            Assert.Throws<ArgumentNullException>(() => user.Settings.SetFlag(null, true));
            Assert.Throws<ArgumentException>(() => user.Settings.Remove(""));

            user.Close();
            user.Settings.GetValue("sensitivity", 7).Should().Be(7.0, "a closed user reads the fallback");
            user.ControlSchemes.Active.Should().BeNull();
            user.ControlSchemes.Available.Should().BeEmpty();
            Assert.Throws<ObjectDisposedException>(() => user.Settings.SetValue("x", 1));
            Assert.Throws<ObjectDisposedException>(() => user.ControlSchemes.Lock(keys));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Settings_HoldToToggle_TurnsAHoldIntoAToggleForThatUserOnly()
    {
        var host = Host();
        try
        {
            var aim = Make.Action("aim");
            var context = Make.Context("C", Make.Bind(aim, Key.A));
            var user = host.CreateUser(InputRoute.Manual());
            var other = host.CreateUser(InputRoute.Manual());
            user.PushContext(context);
            other.PushContext(context);
            user.Settings.SetHoldToToggle(aim, true);
            user.Settings.IsHoldToToggle(aim).Should().BeTrue();
            other.Settings.IsHoldToToggle(aim).Should().BeFalse();

            foreach (var u in new[] { user, other }) { u.Feed(Rig.KeyEvent(Key.A, true)); u.Feed(Rig.KeyEvent(Key.A, false)); }
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            user.IsTriggered(aim).Should().BeTrue("a tap toggled it on");
            other.IsTriggered(aim).Should().BeFalse("a tap is a tap for the other user");

            user.Feed(Rig.KeyEvent(Key.A, true));
            user.Feed(Rig.KeyEvent(Key.A, false));
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            user.IsTriggered(aim).Should().BeFalse("a second tap toggles it off");

            user.Settings.SetHoldToToggle(aim, false);
            user.Settings.IsHoldToToggle(aim).Should().BeFalse();
            Assert.Throws<ArgumentNullException>(() => user.Settings.SetHoldToToggle(null, true));
            Assert.Throws<ArgumentNullException>(() => user.Settings.IsHoldToToggle(null));
        }
        finally { host.Free(); }
    }

    // ------------------------------------------------------------------
    //  View
    // ------------------------------------------------------------------

    [Fact]
    public void View_OverridesWinOverTheCamera_AndClearingFallsBackToIt()
    {
        var host = Host();
        var camera = new Camera3D { Fov = 60f, Basis = new Basis(Vector3.Up, 0.5f) };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            var view = user.View;
            view.ResolveCamera().Should().BeNull();
            view.ResolveBasis().Should().Be(Basis.Identity, "no camera, no override");
            view.ResolveFov().Should().BeNull();
            view.ResolveCanvasTransform().Should().Be(Transform2D.Identity);

            view.Camera = camera;
            view.ResolveCamera().Should().BeSameAs(camera);
            view.ResolveBasis().Should().Be(camera.Basis, "a camera outside the tree gives its own basis");
            view.ResolveFov().Should().Be(60f);

            var turned = new Basis(Vector3.Right, 0.25f);
            view.BasisOverride = turned;
            view.FovOverride = 90f;
            view.ViewportSizeOverride = new Vector2(320, 240);
            var shifted = new Transform2D(0f, new Vector2(10, 20));
            view.CanvasTransformOverride = shifted;
            view.ResolveBasis().Should().Be(turned);
            view.ResolveFov().Should().Be(90f);
            view.ResolveViewportSize().Should().Be(new Vector2(320, 240));
            view.ResolveCanvasTransform().Should().Be(shifted);

            view.ScriptCall<bool>("set_fov_override", Variant.From("wide")).Should().BeFalse("not a number");
            view.FovOverride.Should().Be(90f, "a refused value changes nothing");
            view.ScriptCall<bool>("set_basis_override", default(Variant)).Should().BeTrue("null clears");
            view.ScriptCall<bool>("set_fov_override", default(Variant)).Should().BeTrue();
            view.ResolveBasis().Should().Be(camera.Basis, "back to the camera");
            view.ResolveFov().Should().Be(60f);

            user.Close();
            view.ResolveBasis().Should().Be(Basis.Identity, "a closed user resolves to the defaults");
            view.ResolveViewportSize().Should().Be(Vector2.Zero);
            view.ResolveFov().Should().BeNull();
        }
        finally
        {
            camera.Free();
            host.Free();
        }
    }

    // ------------------------------------------------------------------
    //  ActionSnapshot
    // ------------------------------------------------------------------

    [Fact]
    public void ASnapshot_FollowsAHoldThroughItsLife_AndAnEarlierOneDoesNotChange()
    {
        var host = Host();
        try
        {
            var charge = Make.Action("charge");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("C", Make.Bind(charge, Key.C, new HoldTrigger { HoldSeconds = 0.5f })));

            user.Feed(Rig.KeyEvent(Key.C, true));
            host.Tick(0.25);
            var started = user.GetState(charge);
            started.Action.Should().BeSameAs(charge);
            (started.Phase, started.Events).Should().Be((TriggerPhase.Ongoing, ActionEvents.Started | ActionEvents.Ongoing));
            started.PreviousPhase.Should().Be(TriggerPhase.Ongoing, "its phase before its last evaluation: the press's step made it ongoing");
            (started.PressCount, started.ReleaseCount, started.StartedCount, started.TriggeredCount).Should().Be((1, 0, 1, 0));
            started.IsInputDown.Should().BeTrue();
            started.InputEdges.Should().Be(InputEdges.Pressed);
            started.TriggeredSeconds.Should().Be(0.0);

            host.Tick(0.25);
            var fired = user.GetState(charge);
            (fired.Phase, fired.PreviousPhase).Should().Be((TriggerPhase.Triggered, TriggerPhase.Ongoing));
            fired.Events.Should().Be(ActionEvents.Triggered);
            fired.TriggeredCount.Should().Be(1);
            fired.PressCount.Should().Be(0, "counts are per tick");
            fired.InputEdges.Should().Be(InputEdges.None);
            fired.LastTriggeredTime.Should().Be(0.5);
            (fired.ElapsedSeconds, fired.TriggeredSeconds).Should().Be((0.5, 0.25), "the tick it fired counts as triggered");

            host.Tick(0.25);
            var held = user.GetState(charge);
            held.TriggeredSeconds.Should().Be(0.5, "the tick it fired and the one after, a quarter second each");
            held.ElapsedSeconds.Should().Be(0.75);

            user.Feed(Rig.KeyEvent(Key.C, false));
            host.Tick(0.25);
            var done = user.GetState(charge);
            (done.Phase, done.Events).Should().Be((TriggerPhase.Idle, ActionEvents.Completed));
            done.PreviousPhase.Should().Be(TriggerPhase.Idle, "the release's step already ended it");
            (done.ReleaseCount, done.CompletedCount, done.CanceledCount).Should().Be((1, 1, 0));
            done.IsInputDown.Should().BeFalse();
            done.InputEdges.Should().Be(InputEdges.Released);
            done.LastTriggeredTime.Should().Be(0.5, "when it last became triggered, not the last tick it was");

            (started.Phase, started.PressCount, started.IsInputDown).Should().Be((TriggerPhase.Ongoing, 1, true), "a snapshot is a copy");
            started.ToString().Should().Contain("charge");
        }
        finally { host.Free(); }
    }
}
