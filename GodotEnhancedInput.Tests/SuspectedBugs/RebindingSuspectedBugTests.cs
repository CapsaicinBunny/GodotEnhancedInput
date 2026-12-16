using System.Collections.Generic;
using Godot;

namespace GodotEnhancedInput.Tests.SuspectedBugs;

/// <summary>
/// Suspected production bugs in rebinding after 1.0.0-alpha.6 (opt-in: they fail on the current code). Run with
/// <c>-- --explicit only --filter-class "*RebindingSuspectedBugTests"</c>.
/// </summary>
[Collection("Godot")]
public sealed class RebindingSuspectedBugTests
{
    // Expected (InputUserRebinding.RebindCaptured's documentation): the signal is "raised when a capture turned a press
    // into a slot's source: after the rebind was made (the slot reads it …)". Actual: it is raised for a press the
    // conflict policy refused too, with the refused source, while the slot keeps its old one. With Reject the default
    // since alpha 6, that is now the usual outcome of pressing a key another slot uses, so a menu that relabels a slot
    // on RebindCaptured shows a key the slot does not have. (docs/rebinding.md says the signal "still reports every
    // capture": the two texts disagree; either the signal or its documentation is wrong.)
    [Fact(Explicit = true)]
    public void RebindCaptured_IsNotRaised_ForAPressTheConflictPolicyRefused()
    {
        using var rig = new UserRig();
        var jump = Make.Action("sb_jump");
        var fire = Make.Action("sb_fire");
        var context = Make.Context("sb_game");
        context.Add(jump, InputSource.ForKey(Key.Space)).Rebindable("jump_key");
        context.Add(fire, InputSource.ForKey(Key.F)).Rebindable("fire_key");
        rig.Add(context).Tick();

        var captured = new List<string>();
        rig.User.Rebinding.RebindCaptured += (id, _) => captured.Add(id);
        var capture = rig.User.Rebinding.BeginCapture("jump_key");
        rig.User.Feed(Rig.KeyEvent(Key.F, true));
        Assert.False(capture.Result.Applied);   // refused by the default Reject policy
        Assert.Equal(Key.Space, rig.User.Rebinding.GetSlot("jump_key").CurrentSource.Key);
        Assert.Empty(captured);
    }
}
