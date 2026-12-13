using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Mutation;

/// <summary>
/// Context masks (CTX: ignore-held-until-released, consumption): cases that no other test pinned, found by mutation
/// testing. Each test names the source change it kills.
/// </summary>
[Collection("Godot")]
public class ContextMutationTests
{
    // Kills: ChannelHidden matching an ignored channel only in its any-device form (a binding to one pad's button was
    // never ignored; keys, being of no device, hid the gap).
    [Theory]
    [InlineData(SourceKey.AnyDevice)]
    [InlineData(1)]
    public void APadButtonHeldWhenTheContextCameIn_IsIgnoredUntilReleased(int boundDevice)
    {
        var jump = Make.Action("jump");
        var context = Make.Context("C", Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A, device: boundDevice)));
        using var rig = new Rig();
        InputEventJoypadButton Pad(bool pressed) => new() { ButtonIndex = JoyButton.A, Pressed = pressed, Device = 1 };

        rig.Player.FeedEvent(Pad(true));
        rig.Tick();
        rig.Add(context, 0, new ContextOptions { IgnoreHeldSourcesUntilReleased = true });
        rig.Tick(3);
        rig.Player.IsTriggered(jump).Should().BeFalse("the button was already held when the context came in");

        rig.Player.FeedEvent(Pad(false));
        rig.Tick();
        rig.Player.FeedEvent(Pad(true));
        rig.Tick();
        rig.Player.IsTriggered(jump).Should().BeTrue("a new press");
    }

    // Kills: the block rank taken from the last blocking context instead of the first (a blocking context under another
    // blocking context was not blocked).
    [Fact]
    public void ABlockingContextUnderAnother_IsBlockedToo()
    {
        var pause = Make.Action("pause");
        var menu = Make.Action("menu");
        var jump = Make.Action("jump");
        var top = Make.Context("top", Make.Bind(pause, Key.P));
        var middle = Make.Context("middle", Make.Bind(menu, Key.M));
        var bottom = Make.Context("bottom", Make.Bind(jump, Key.Space));
        top.BlockLowerPriority = middle.BlockLowerPriority = true;
        using var rig = new Rig().Add(top, 20).Add(middle, 10).Add(bottom, 0);

        rig.Press(Key.P).Press(Key.M).Press(Key.Space).Tick();
        rig.Player.IsTriggered(pause).Should().BeTrue();
        rig.Player.IsTriggered(menu).Should().BeFalse("under the top context, which blocks everything below it");
        rig.Player.IsTriggered(jump).Should().BeFalse();
    }
}
