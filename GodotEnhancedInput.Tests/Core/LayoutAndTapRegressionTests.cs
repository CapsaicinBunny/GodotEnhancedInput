using Godot;

namespace GodotEnhancedInput.Tests;

[Collection("Godot")]
public sealed class LayoutAndTapRegressionTests
{
    [Fact]
    public void AFluentEditInvalidatesAnInheritedLayoutBinding()
    {
        var context = Make.Context("game");
        var action = Make.Action("charge");
        var parent = new InputBindingLayout { Id = "parent" };
        var child = new InputBindingLayout { Id = "child", Parent = parent };
        // Resources loaded from disk populate Added without going through AddBinding.
        var binding = Make.Bind(action, Key.A);
        parent.ContextOverride(context, true).Added.Add(binding);
        using var rig = new Rig().Add(context);
        rig.Player.SetLayout(child);
        rig.Tick();

        binding.Hold(0.25f);
        rig.Press(Key.A).Tick();
        Assert.False(rig.Player.WasTriggered(action));
        rig.Tick(20);
        Assert.True(rig.Player.IsTriggered(action));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FormerIdsMigrateAndResetForLayoutBindings(bool profileFirst)
    {
        var context = Make.Context("game");
        var layout = new InputBindingLayout { Id = "alternate" };
        var binding = Make.Bind(Make.Action("charge"), Key.A).Rebindable("charge_new");
        binding.RebindFormerIds = new[] { "charge_old", "charge_older" };
        layout.AddBinding(context, binding);
        using var rig = new Rig().Add(context);
        var profile = new InputProfile();
        profile.SetOverride("charge_old", InputSource.ForKey(Key.B));
        profile.SetOverride("charge_older", InputSource.ForKey(Key.D));
        if (profileFirst)
        {
            rig.Player.Profile = profile;
            rig.Player.SetLayout(layout);
        }
        else
        {
            rig.Player.SetLayout(layout);
            rig.Player.Profile = profile;
        }

        Assert.Equal(Key.B, rig.Player.GetEffectiveSource(binding).Key);
        Assert.False(profile.TryGetOverride("charge_old", out _));
        Assert.True(profile.TryGetOverride("charge_new", out _));
        Assert.True(rig.Player.Rebind("charge_new", InputSource.ForKey(Key.C)).Applied);

        int notifications = 0;
        profile.Changed += () => notifications++;
        Assert.True(rig.Player.ResetRebind("charge_new"));
        Assert.Equal(Key.A, rig.Player.GetEffectiveSource(binding).Key);
        Assert.False(profile.TryGetOverride("charge_older", out _));
        Assert.Equal(1, notifications);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SplittingOneResourcePreservesItsOverridesInBothContexts(bool repairAll)
    {
        var first = Make.Bind(Make.Action("dash"), Key.A).Rebindable("shared");
        var shared = Make.Bind(Make.Action("jump"), Key.A).Rebindable("shared");
        first.Id = shared.Id = "shared";
        var foot = Make.Context("foot", first, shared);
        var vehicle = Make.Context("vehicle", shared);
        var active = new InputBindingLayout { Id = "editing" };
        var parent = new InputBindingLayout { Id = "parent" };
        var sibling = new InputBindingLayout { Id = "sibling", Parent = parent };
        parent.ContextOverride(foot, true).Bindings.Add(new BindingLayoutOverride
        {
            BindingId = "shared", Fields = BindingOverrideFields.Enabled | BindingOverrideFields.Source,
            Enabled = false, Source = InputSource.ForKey(Key.J),
        });
        parent.ContextOverride(vehicle, true).Bindings.Add(new BindingLayoutOverride
        {
            BindingId = "shared", Fields = BindingOverrideFields.Enabled | BindingOverrideFields.Source,
            Enabled = true, Source = InputSource.ForKey(Key.K),
        });
        var config = new EnhancedInputConfig { Name = "foot" };
        config.Contexts.Add(foot);
        config.Layouts.Add(active);

        Assert.Throws<InvalidOperationException>(() => InputBindingLayout.PinId(foot, shared, new[] { active, sibling }));
        Assert.Equal("shared", shared.Id);
        if (repairAll)
            Assert.Single(InputBindingLayout.SeparateSharedIds(config, new[] { sibling }, new[] { vehicle }));
        else
            InputBindingLayout.PinId(foot, shared, new[] { active, sibling }, new[] { vehicle });
        active.SetSource(foot, shared, InputSource.ForKey(Key.L));

        Assert.Equal("shared", first.Id);
        Assert.Equal("shared", shared.RebindId);
        Assert.Equal(Key.L, active.Resolve(foot, shared).Source.Key);
        Assert.False(sibling.Resolve(foot, shared).Enabled);
        Assert.Equal(Key.J, sibling.Resolve(foot, shared).Source.Key);
        Assert.True(sibling.Resolve(vehicle, shared).Enabled);
        Assert.Equal(Key.K, sibling.Resolve(vehicle, shared).Source.Key);
    }

    // Pairing is decided when the plan is made: a double tap disabled then and switched on later still pairs.
    [Fact]
    public void ADoubleTapEnabledAfterThePlan_StillPairsWithTheSingleTap()
    {
        var select = Make.Action("select");
        var open = Make.Action("open");
        var doubleTap = new TapTrigger { Taps = 2, GapSeconds = 0.25f, MaxDistance = 10, Enabled = false };
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(select, InputSource.ForTouch(TouchChannel.Pressed), new TapTrigger { Exclusive = true, GapSeconds = 0.25f }),
            Make.Bind(open, InputSource.ForTouch(TouchChannel.Pressed), doubleTap)));
        int selections = 0, opens = 0;
        using var s = rig.Player.Bind(select, ActionEvents.Triggered, _ => selections++);
        using var o = rig.Player.Bind(open, ActionEvents.Triggered, _ => opens++);
        rig.Tick();   // the plan is made with the double tap disabled
        doubleTap.Enabled = true;
        foreach (var pos in new[] { new Vector2(10, 10), new Vector2(510, 10) })
        {
            rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Position = pos, Pressed = true });
            rig.Tick(2);
            rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Position = pos, Pressed = false });
            rig.Tick(3);
        }
        rig.Tick(30);
        Assert.Equal(2, selections);   // far apart: two single taps, not a double
        Assert.Equal(0, opens);
    }

    [Theory]
    [InlineData(5, 0, 1, false)]
    [InlineData(500, 2, 0, false)]
    [InlineData(5, 0, 1, true)]
    [InlineData(500, 2, 0, true)]
    public void ExclusiveSingleTapAndDoubleTapUseTheSameDistance(int separation, int expectedSingles, int expectedDoubles, bool inGroups)
    {
        var select = Make.Action("select");
        var open = Make.Action("open");
        InputTrigger Wrap(InputTrigger tap) => inGroups ? TriggerGroup.Of(TriggerGroupMode.All, tap) : tap;   // a group changes nothing
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(select, InputSource.ForTouch(TouchChannel.Pressed), Wrap(new TapTrigger { Exclusive = true, GapSeconds = 0.25f })),
            Make.Bind(open, InputSource.ForTouch(TouchChannel.Pressed), Wrap(new TapTrigger { Taps = 2, GapSeconds = 0.25f, MaxDistance = 10 }))));
        int selections = 0, opens = 0;
        using var s = rig.Player.Bind(select, ActionEvents.Triggered, _ => selections++);
        using var o = rig.Player.Bind(open, ActionEvents.Triggered, _ => opens++);
        rig.Tick();
        foreach (var pos in new[] { new Vector2(10, 10), new Vector2(10 + separation, 10) })
        {
            rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Position = pos, Pressed = true });
            rig.Tick(2);
            rig.Player.FeedEvent(new InputEventScreenTouch { Index = 0, Position = pos, Pressed = false });
            rig.Tick(3);
        }
        rig.Tick(30);
        Assert.Equal(expectedSingles, selections);
        Assert.Equal(expectedDoubles, opens);
    }
}
