using Godot;
using GodotEnhancedInput.Tests.Users;

namespace GodotEnhancedInput.Tests.SuspectedBugs;

/// <summary>
/// Suspected production bugs in control schemes (opt-in: they fail on the current code). Run with
/// <c>-- --explicit only --filter-class "*ControlSchemeSuspectedBugTests"</c>.
/// </summary>
[Collection("Godot")]
public sealed class ControlSchemeSuspectedBugTests
{
    // Expected (InputEndReason.ControlSchemeChanged: "The player's input mode changed and the binding's group is no
    // longer active"; InputPlayer.Evaluate.cs FinishWithoutInput: input taken away "is never a release"): a held key
    // whose binding's group the new scheme does not have is taken away, so the action ends with ControlSchemeChanged and
    // a release trigger does not fire. Actual: when the action keeps another binding in the new scheme (the usual
    // shape: a key for the keyboard scheme, a button for the pad scheme), the held key's value just stops reaching it,
    // the action reads that as a release (EndReason Released) and an action-level ReleasedTrigger fires on the switch,
    // with the key still held. With only the keyboard binding the same switch ends ControlSchemeChanged
    // (UserFeatureCoverageTests.ControlSchemes_ASwitchCutsAHeldBindingOfTheOldScheme_…). Production:
    // addons/godot_enhanced_input/Runtime/InputPlayer.Evaluate.cs:487-494 (the reason is only set when no binding is
    // left to evaluate) and InputPlayer.Modes.cs:30. The same shape applies to the other plan-change reasons
    // (LayoutChanged, BindingChanged, ContextRemoved); not checked here.
    [Fact(Explicit = true)]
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
}
