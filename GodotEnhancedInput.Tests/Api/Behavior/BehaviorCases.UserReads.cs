using Godot;

namespace GodotEnhancedInput.Tests.Api.Behavior;

public static partial class BehaviorCases
{
    // A user's action reads, on the tick jump went down (Space).
    [CaseSet]
    private static IEnumerable<BehaviorCase> UserReads()
    {
        static void Pressed(ParityWorld w) => w.Press(w.User, Key.Space, true);

        yield return Case.Same("InputUser.is_triggered", "is_triggered by resource, on a press",
            w => w.User.IsTriggered(w.Jump), "return w.user.is_triggered(w.jump)", Pressed);
        yield return Case.Same("InputUser.is_triggered", "is_triggered by name, on a press",
            w => w.User.IsTriggered(w.Jump), "return w.user.is_triggered(\"jump\")", Pressed);
        yield return Case.Same("InputUser.was_pressed", "was_pressed on a press",
            w => w.User.WasPressed(w.Jump), "return w.user.was_pressed(w.jump)", Pressed);
        yield return Case.Same("InputUser.was_pressed", "was_pressed of an unknown action name",
            w => w.User.WasPressed(w.User.FindAction("no_such_action")), "return w.user.was_pressed(\"no_such_action\")", Pressed);
    }
}
