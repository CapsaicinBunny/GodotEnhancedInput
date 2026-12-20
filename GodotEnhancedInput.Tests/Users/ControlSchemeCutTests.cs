using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// A control-scheme switch takes a held binding out of the plan without a release (InputEndReason.ControlSchemeChanged:
/// "The player's input mode changed and the binding's group is no longer active"; input taken away is never a release),
/// also when the action keeps another binding in the new scheme (a key for the keyboard, a button for the pad). Found
/// by the PR 99 audit as suspected bugs, fixed since (they pass on recovery/alpha-6), kept as regression tests (Step 8
/// R2). The case of an action left with no binding is UserFeatureCoverageTests.ControlSchemes_ASwitchCutsAHeldBinding….
/// </summary>
[Collection("Godot")]
public sealed class ControlSchemeCutTests
{
    [Fact]
    public void ASchemeSwitch_IsNotARelease_WhenTheActionKeepsABindingInTheNewScheme()
    {
        var (host, user, jump, _, pad) = UserFeatureCoverageTests.SchemeCut(padBindingToo: true);
        try
        {
            jump.Triggers.Add(new ReleasedTrigger());
            int fired = 0;
            using var sub = user.OnTriggered(jump, () => fired++);
            user.Feed(Rig.KeyEvent(Key.Space, true));
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            Assert.Equal(0, fired);
            user.ControlSchemes.Active = pad;   // the key is still held
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            Assert.True(fired == 0 && user.GetState(jump).EndReason == InputEndReason.ControlSchemeChanged,
                $"the switch fired the release trigger {fired} time(s) and ended with {user.GetState(jump).EndReason}");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ASchemeSwitch_UnderAHeldKey_IsNotARelease()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var keyboard = InputControlScheme.Create("cut keyboard", DeviceKinds.KeyboardMouse, new[] { "kbm" }, DeviceKinds.KeyboardMouse);
            var pad = InputControlScheme.Create("cut pad", DeviceKinds.Joypad, new[] { "pad" }, DeviceKinds.Joypad);
            var aim = Make.Action("cut_aim");
            var context = Make.Context("cut_schemes");
            context.Add(aim, InputSource.ForKey(Key.G)).InGroups("kbm");
            context.Add(aim, InputSource.ForJoyButton(JoyButton.X)).InGroups("pad");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(context);
            user.State.Runtime.ControlSchemes.Add(keyboard);
            user.State.Runtime.ControlSchemes.Add(pad);
            user.ControlSchemes.Lock(keyboard);
            user.Feed(Rig.KeyEvent(Key.G, true));
            host.Tick(Rig.Dt);
            host.Tick(Rig.Dt);
            user.ControlSchemes.Lock(pad);   // G is still held
            host.Tick(Rig.Dt);
            var state = user.GetState(aim);
            $"completed {user.WasCompleted(aim)}, canceled {user.WasCanceled(aim)}, releases {state.ReleaseCount}, end {state.EndReason}"
                .Should().Be("completed False, canceled True, releases 0, end ControlSchemeChanged", "G was never released");
        }
        finally { host.Free(); }
    }
}
