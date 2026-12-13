using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>A one-shot IdleTrigger fires once per pause, also when its binding is hidden and shown again within it.</summary>
[Collection("Godot")]
public sealed class IdleOncePerPauseTests
{
    [Theory]
    [InlineData("consumed", false)]
    [InlineData("consumed", true)]
    [InlineData("disabled", false)]
    [InlineData("disabled", true)]
    public void HiddenAndShownAgain_ItDoesNotFireTwiceInOnePause(string how, bool onAction)
    {
        var afk = Make.Action("afk");
        var idle = new IdleTrigger { IdleSeconds = 0.5f };
        var binding = Make.Bind(afk, Key.A);
        if (onAction) afk.Triggers.Add(idle);
        else binding.Triggers.Add(idle);
        var menu = Make.Context("menu", Make.Bind(Make.Action("menu_a"), Key.A));
        using var rig = new Rig().Add(Make.Context("game", binding));
        int fired = 0;
        rig.Player.Bind(afk, ActionEvents.Started, _ => fired++);

        rig.TickFor(0.6);
        fired.Should().Be(1, "the pause is long enough");
        rig.TickFor(0.6);
        fired.Should().Be(1, "once per pause");

        if (how == "consumed") rig.Add(menu, 10);
        else rig.Player.SetActionEnabled(afk, false);
        rig.TickFor(0.2);
        if (how == "consumed") rig.Player.ForceRemoveContext(menu);
        else rig.Player.SetActionEnabled(afk, true);
        rig.TickFor(1.0);
        fired.Should().Be(1, $"no input came: still the same pause ({how})");

        rig.Press(Key.A).Tick().Release(Key.A);
        rig.TickFor(0.6);
        fired.Should().Be(2, "input ended the pause; a new one fires again");
    }
}
