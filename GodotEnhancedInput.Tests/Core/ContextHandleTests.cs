using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>Context handles are counted: a context stays active while anything holds it.</summary>
[Collection("Godot")]
public class ContextHandleTests
{
    private static EnhancedInputMappingContext Vehicle()
    {
        var context = EnhancedInputMappingContext.Create("vehicle");
        context.Bind(EnhancedInputAction.Button("honk"), "key:h");
        return context;
    }

    [Fact]
    public void TwoHandles_ContextKeepsDrivingItsActions_UntilTheLastIsReleased_AndASecondDisposeIsANoOp()
    {
        var vehicle = Vehicle();
        var honk = vehicle.Bindings[0].Action;
        using var rig = new Rig();
        var first = rig.Player.PushContext(vehicle, 10);
        var second = rig.Player.PushContext(vehicle, 10);
        rig.Press(Key.H).Tick();
        rig.Player.IsTriggered(honk).Should().BeTrue();

        first.Release();
        first.IsActive.Should().BeFalse();
        second.IsActive.Should().BeTrue();
        first.Dispose();   // already released: must not take the second handle's hold with it
        rig.Tick();
        rig.Player.HasContext(vehicle).Should().BeTrue("the second handle still holds it");
        rig.Player.IsTriggered(honk).Should().BeTrue("the context still maps the held key");

        second.Dispose();
        rig.Tick();
        rig.Player.HasContext(vehicle).Should().BeFalse();
        rig.Player.IsTriggered(honk).Should().BeFalse();
    }

    [Fact]
    public void TwoScopes_EndingOneKeepsTheContext()
    {
        var vehicle = Vehicle();
        using var rig = new Rig();
        var driver = rig.Player.CreateScope();
        var passenger = rig.Player.CreateScope();
        driver.PushContext(vehicle);
        passenger.PushContext(vehicle);

        driver.Dispose();
        rig.Player.HasContext(vehicle).Should().BeTrue();
        passenger.Dispose();
        rig.Player.HasContext(vehicle).Should().BeFalse();
    }

    [Fact]
    public void AddedDirectly_SurvivesHandles_UntilRemoveContext()
    {
        var vehicle = Vehicle();
        using var rig = new Rig();
        rig.Player.AddContext(vehicle, 5);
        rig.Player.PushContext(vehicle).Dispose();
        rig.Player.HasContext(vehicle).Should().BeTrue("AddContext holds it too");

        var handle = rig.Player.PushContext(vehicle);
        rig.Player.AddContext(vehicle, 5);
        handle.Dispose();
        rig.Player.HasContext(vehicle).Should().BeTrue();
        rig.Player.ForceRemoveContext(vehicle).Should().BeTrue();
        rig.Player.HasContext(vehicle).Should().BeFalse();
    }

    [Fact]
    public void PushingAnActiveContext_KeepsItsPriority()
    {
        var vehicle = Vehicle();
        using var rig = new Rig();
        using var first = rig.Player.PushContext(vehicle, 10);
        using var second = rig.Player.PushContext(vehicle, 99);
        rig.Player.GetContextPriority(vehicle).Should().Be(10);
    }

    [Fact]
    public void RemovedAnotherWay_HandlesGoInactive_AndDoNotRemoveALaterActivation()
    {
        var vehicle = Vehicle();
        using var rig = new Rig();
        var stale = rig.Player.PushContext(vehicle);
        rig.Player.ForceRemoveContext(vehicle);
        stale.IsActive.Should().BeFalse();

        var fresh = rig.Player.PushContext(vehicle);
        stale.Dispose();
        rig.Player.HasContext(vehicle).Should().BeTrue("the stale handle belongs to the earlier activation");
        fresh.IsActive.Should().BeTrue();

        rig.Player.ForceSwitchContext(vehicle, null);
        fresh.IsActive.Should().BeFalse();
        fresh.Dispose();
        rig.Player.HasContext(vehicle).Should().BeFalse();
    }
}
