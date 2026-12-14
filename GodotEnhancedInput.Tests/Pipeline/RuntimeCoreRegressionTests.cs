using FluentAssertions;
using Godot;
using static GodotEnhancedInput.ActionEvents;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>Regressions found hunting the runtime evaluation core before the beta (one test per bug).</summary>
[Collection("Godot")]
public class RuntimeCoreRegressionTests
{
    [Fact]
    public void InjectedInput_OnABoundAction_NamesNoBinding_FromPressToRelease()
    {
        var jump = Make.Action("Jump");
        using var rig = new Rig().Add(Make.Context("Game", Make.Bind(jump, Key.J)));
        var seen = new List<(ActionEvents Event, ActionBinding Binding, SourceKey? Source)>();
        rig.Player.Bind(jump, Started | Triggered | Completed, e => seen.Add((e.Event, e.Binding, e.Source)));

        rig.Player.InjectInput(jump, true);
        rig.Tick();
        rig.Player.GetState(jump).SourceBinding.Should().BeNull("input injected from code has no binding");
        rig.Tick();

        seen.Select(s => s.Event).Should().Equal(Started, Triggered, Completed);
        seen.Should().OnlyContain(s => s.Binding == null && s.Source == null, "the idle Key J binding gave nothing");

        // The binding itself still names itself.
        seen.Clear();
        rig.Press(Key.J).Tick();
        rig.Release(Key.J).Tick();
        seen.Should().OnlyContain(s => s.Binding != null);
    }
}
