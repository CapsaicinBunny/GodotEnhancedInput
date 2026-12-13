using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// RTV-13: a layout override belongs to one binding address, a context plus a binding id. One binding resource shared
/// by two contexts is the shared base: editing it changes both. A layout override for one context never applies to,
/// is edited through, or is reset through the other. A rebind slot is the sharing players see: a profile rebind
/// reaches every binding whose effective slot it is. Order, highest first: profile by effective slot, the selected
/// layout, its parents (same address only), the base binding; per field.
/// </summary>
[Collection("Godot")]
public sealed class ContextLocalOverrideTests
{
    private static (ActionBinding Jump, EnhancedInputMappingContext Gameplay, EnhancedInputMappingContext Vehicle, EnhancedInputAction Action) SharedJump()
    {
        var action = Make.Action("jump");
        var jump = Make.Bind(action, Key.A);
        jump.RebindId = "jump";
        jump.EnsureId();
        return (jump, Make.Context("gameplay", jump), Make.Context("vehicle", jump), action);
    }

    [Fact]
    public void EditingOneContext_LeavesTheOtherContextUntouched()
    {
        var (jump, gameplay, vehicle, _) = SharedJump();
        var southpaw = new InputBindingLayout { Id = "southpaw" };
        southpaw.SetSource(gameplay, jump, InputSource.ForKey(Key.Y));

        Assert.Equal(Key.Y, southpaw.Resolve(gameplay, jump).Source.Key);
        Assert.Equal(Key.A, southpaw.Resolve(vehicle, jump).Source.Key);
        Assert.Equal(BindingOverrideFields.None, southpaw.Resolve(vehicle, jump).Overridden);
        Assert.Null(southpaw.FindOverride(vehicle, jump));
        Assert.Null(southpaw.GetOverride(vehicle, jump, create: false));
    }

    [Fact]
    public void SettingTheOtherContext_MakesItsOwnOverride()
    {
        var (jump, gameplay, vehicle, _) = SharedJump();
        var southpaw = new InputBindingLayout { Id = "southpaw" };
        southpaw.SetSource(gameplay, jump, InputSource.ForKey(Key.Y));
        southpaw.SetSource(vehicle, jump, InputSource.ForKey(Key.X));

        Assert.Equal(Key.Y, southpaw.Resolve(gameplay, jump).Source.Key);
        Assert.Equal(Key.X, southpaw.Resolve(vehicle, jump).Source.Key);
        Assert.NotSame(southpaw.FindOverride(gameplay, jump), southpaw.FindOverride(vehicle, jump));
    }

    [Fact]
    public void Reset_RemovesOnlyTheGivenContextsOverride()
    {
        var (jump, gameplay, vehicle, _) = SharedJump();
        var southpaw = new InputBindingLayout { Id = "southpaw" };
        southpaw.SetEnabled(gameplay, jump, false);

        Assert.False(southpaw.Reset(vehicle, jump), "vehicle has nothing of its own to reset");
        Assert.False(southpaw.Resolve(gameplay, jump).Enabled);
        Assert.True(southpaw.Reset(gameplay, jump));
        Assert.True(southpaw.Resolve(gameplay, jump).Enabled);
    }

    [Fact]
    public void ParentLayouts_AreInheritedPerField_ForTheSameContextOnly()
    {
        var (jump, gameplay, vehicle, _) = SharedJump();
        var parent = new InputBindingLayout { Id = "parent" };
        parent.SetSource(gameplay, jump, InputSource.ForKey(Key.Y));
        parent.SetEnabled(vehicle, jump, false);
        var child = new InputBindingLayout { Id = "child", Parent = parent };
        child.SetGroups(gameplay, jump, new[] { "pad" });

        var inGameplay = child.Resolve(gameplay, jump);
        Assert.Equal(Key.Y, inGameplay.Source.Key);
        Assert.Equal(new[] { "pad" }, inGameplay.Groups);
        Assert.True(inGameplay.Enabled, "the parent's vehicle override never applies to gameplay");
        Assert.Equal(BindingOverrideFields.Groups, inGameplay.Overridden);
        Assert.Equal(BindingOverrideFields.Source, inGameplay.Inherited);

        var inVehicle = child.Resolve(vehicle, jump);
        Assert.Equal(Key.A, inVehicle.Source.Key);
        Assert.False(inVehicle.Enabled);
        Assert.Equal(BindingOverrideFields.Enabled, inVehicle.Inherited);
    }

    [Fact]
    public void EditingTheSharedBaseResource_ChangesEveryContextThatDoesNotOverrideIt()
    {
        var (jump, gameplay, vehicle, _) = SharedJump();
        var southpaw = new InputBindingLayout { Id = "southpaw" };
        southpaw.SetSource(gameplay, jump, InputSource.ForKey(Key.Y));
        jump.Source = InputSource.ForKey(Key.B);

        Assert.Equal(Key.Y, southpaw.Resolve(gameplay, jump).Source.Key);
        Assert.Equal(Key.B, southpaw.Resolve(vehicle, jump).Source.Key);
    }

    [Fact]
    public void AProfileRebind_ReachesEveryBindingOfItsEffectiveSlot_AboveTheLayout()
    {
        var (jump, gameplay, vehicle, _) = SharedJump();
        var southpaw = new InputBindingLayout { Id = "southpaw" };
        southpaw.SetSource(gameplay, jump, InputSource.ForKey(Key.Y));
        using var rig = new Rig().Add(gameplay).Add(vehicle);
        rig.Player.SetLayout(southpaw);
        rig.Player.Profile.SetOverride("jump", InputSource.ForKey(Key.Z));

        Assert.Equal(Key.Z, rig.Player.GetEffectiveSource(jump, gameplay).Key);
        Assert.Equal(Key.Z, rig.Player.GetEffectiveSource(jump, vehicle).Key);
    }

    [Fact]
    public void WithoutAContext_TheLayoutResolvesTheBase_AndThePlayerUsesTheContextThatHoldsTheBinding()
    {
        var (jump, gameplay, vehicle, _) = SharedJump();
        var southpaw = new InputBindingLayout { Id = "southpaw" };
        southpaw.SetSource(vehicle, jump, InputSource.ForKey(Key.X));
        Assert.Equal(Key.A, southpaw.Resolve(null, jump).Source.Key);
        Assert.Null(southpaw.FindOverride(null, jump));

        using var rig = new Rig().Add(vehicle);
        rig.Player.SetLayout(southpaw);
        Assert.Equal(Key.X, rig.Player.GetEffectiveSource(jump).Key);
        rig.Player.ForceRemoveContext(vehicle);
        rig.Add(gameplay);
        Assert.Equal(Key.A, rig.Player.GetEffectiveSource(jump).Key);
    }

    [Fact]
    public void AnActionNamesTheContextItsInputCameFrom_SoLookupsReadThatContextsOverride()
    {
        // Both contexts hold Jump. Gameplay (higher priority) disables it; Vehicle gives it a hold of its own. The input
        // comes from Vehicle, so its lookups must name Vehicle: without a context, the player takes the first that holds it.
        var (jump, gameplay, vehicle, action) = SharedJump();
        var southpaw = new InputBindingLayout { Id = "southpaw" };
        southpaw.SetEnabled(gameplay, jump, false);
        southpaw.SetTriggers(vehicle, jump, new InputTrigger[] { new HoldTrigger { HoldSeconds = 2f } });
        using var rig = new Rig().Add(gameplay, priority: 10).Add(vehicle);
        rig.Player.SetLayout(southpaw);
        rig.Tick().Press(Key.A).Tick();

        var state = rig.Player.GetState(action);
        Assert.Same(jump, state.SourceBinding);
        Assert.Same(vehicle, state.SourceContext);
        var hold = Assert.IsType<HoldTrigger>(Assert.Single(rig.Player.GetEffectiveTriggers(state.SourceBinding, state.SourceContext)));
        Assert.Equal(2f, hold.HoldSeconds);
        Assert.Empty(rig.Player.GetEffectiveTriggers(state.SourceBinding));   // gameplay's: the binding's own, none
    }
}
