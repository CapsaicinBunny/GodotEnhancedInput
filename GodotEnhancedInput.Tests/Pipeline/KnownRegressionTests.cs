using Godot;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// RTV-1 … RTV-3, RTV-8 … RTV-11, RTV-13: expected results for the regressions the PR #18 follow-up found (architecture.md §7.1), pinned before
/// the runtime is rebuilt. Each case states what the contract says, independently of how the current runtime gets there.
/// </summary>
[Collection("Godot")]
public sealed class KnownRegressionTests
{
    // ------------------------------------------------------------------
    //  RTV-1: a rebind slot a layout gives a binding in one context is read through that context
    // ------------------------------------------------------------------

    // One binding resource shared by two contexts; the layout gives it a rebind slot of its own in each.
    private static (InputBindingLayout Layout, EnhancedInputMappingContext Ground, EnhancedInputMappingContext Swim, EnhancedInputAction Jump) SharedBindingWithSlotPerContext()
    {
        var jump = Make.Action("jump");
        var binding = Make.Bind(jump, Key.Space);
        binding.RebindId = "jump";
        binding.EnsureId();
        var ground = Make.Context("ground", binding);
        var swim = Make.Context("swim", binding);
        var layout = new InputBindingLayout { Id = "split" };
        layout.ContextOverride(ground, true).Bindings.Add(new BindingLayoutOverride
        { BindingId = binding.Id, Fields = BindingOverrideFields.RebindId, RebindId = "jump_ground" });
        layout.ContextOverride(swim, true).Bindings.Add(new BindingLayoutOverride
        { BindingId = binding.Id, Fields = BindingOverrideFields.RebindId, RebindId = "jump_swim" });
        return (layout, ground, swim, jump);
    }

    [Fact]
    public void ContextSpecificRebindSlot_IsListedOncePerContext()
    {
        var (layout, ground, swim, _) = SharedBindingWithSlotPerContext();
        using var rig = new Rig().Add(ground).Add(swim);
        rig.Player.SetLayout(layout);

        var slots = rig.Player.GetRebindSlots();
        Assert.Equal(new[] { "jump_ground", "jump_swim" }, slots.ConvertAll(s => s.Id).OrderBy(id => id).ToArray());
        Assert.Equal(new[] { ground }, rig.Player.GetRebindSlot("jump_ground").Bindings.Select(b => b.Context).ToArray());
        Assert.Equal(new[] { swim }, rig.Player.GetRebindSlot("jump_swim").Bindings.Select(b => b.Context).ToArray());
        var binding = ground.Bindings[0];
        Assert.Equal("jump_ground", rig.Player.GetEffectiveRebindId(binding, ground));
        Assert.Equal("jump_swim", rig.Player.GetEffectiveRebindId(binding, swim));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ContextSpecificRebindSlot_DrivesOnlyItsOwnContext(bool reboundSwim)
    {
        var (layout, ground, swim, jump) = SharedBindingWithSlotPerContext();
        // Only one context is active at a time: each reads the profile override of its own slot.
        using var rig = new Rig().Add(reboundSwim ? swim : ground);
        rig.Player.SetLayout(layout);
        rig.Player.Profile.SetOverride(reboundSwim ? "jump_swim" : "jump_ground", InputSource.ForKey(Key.S));
        rig.Tick();

        rig.Press(Key.S).Tick();
        Assert.True(rig.Player.IsTriggered(jump), "the slot of the active context is rebound to S");
        rig.Release(Key.S).Tick().Press(Key.Space).Tick();
        Assert.False(rig.Player.IsTriggered(jump), "Space no longer drives the rebound slot");

        var binding = ground.Bindings[0];
        var active = reboundSwim ? swim : ground;
        var other = reboundSwim ? ground : swim;
        Assert.Equal(Key.S, rig.Player.GetEffectiveSource(binding, active).Key);
        Assert.Equal(Key.Space, rig.Player.GetEffectiveSource(binding, other).Key);
    }

    [Fact]
    public void ARebindSlotOverriddenInOneContextOnly_DoesNotReachTheOtherContext()
    {
        // RTV-13: a layout override belongs to its context. Swim has none of its own, so it keeps the binding's slot.
        var jump = Make.Action("jump");
        var binding = Make.Bind(jump, Key.Space);
        binding.RebindId = "jump";
        binding.EnsureId();
        var ground = Make.Context("ground", binding);
        var swim = Make.Context("swim", binding);
        var layout = new InputBindingLayout { Id = "split" };
        layout.ContextOverride(ground, true).Bindings.Add(new BindingLayoutOverride
        { BindingId = binding.Id, Fields = BindingOverrideFields.RebindId, RebindId = "jump_ground" });
        using var rig = new Rig().Add(swim);
        rig.Player.SetLayout(layout);
        rig.Player.Profile.SetOverride("jump_ground", InputSource.ForKey(Key.S));

        Assert.Equal("jump", rig.Player.GetEffectiveRebindId(binding, swim));
        Assert.Equal("jump_ground", rig.Player.GetEffectiveRebindId(binding, ground));
        rig.Tick().Press(Key.S).Tick();
        Assert.False(rig.Player.IsTriggered(jump), "the ground slot's rebind does not reach swim");
        rig.Release(Key.S).Tick().Press(Key.Space).Tick();
        Assert.True(rig.Player.IsTriggered(jump));
    }

    [Fact]
    public void AChildsOverrideForAnotherContext_DoesNotHideTheParentsOverrideForThisContext()
    {
        var (parent, ground, swim, jump) = SharedBindingWithSlotPerContext();
        var binding = ground.Bindings[0];
        // The child changes only the ground slot; swim keeps the slot its parent gives it there.
        var child = new InputBindingLayout { Id = "child", Parent = parent };
        child.ContextOverride(ground, true).Bindings.Add(new BindingLayoutOverride
        { BindingId = binding.Id, Fields = BindingOverrideFields.RebindId, RebindId = "jump_ground_child" });

        var inSwim = child.Resolve(swim, binding);
        Assert.Equal("jump_swim", inSwim.RebindId);
        Assert.Equal(BindingOverrideFields.RebindId, inSwim.Inherited);
        Assert.Equal(BindingOverrideFields.None, inSwim.Overridden);
        var inGround = child.Resolve(ground, binding);
        Assert.Equal("jump_ground_child", inGround.RebindId);
        Assert.Equal(BindingOverrideFields.RebindId, inGround.Overridden);

        using var rig = new Rig().Add(swim);
        rig.Player.SetLayout(child);
        rig.Player.Profile.SetOverride("jump_swim", InputSource.ForKey(Key.S));
        rig.Tick().Press(Key.S).Tick();
        Assert.True(rig.Player.IsTriggered(jump));
    }

    [Fact]
    public void ALayoutsOverrideForAContext_IsNeverMixedWithItsOverrideForAnother()
    {
        // One layout: the ground override sets the slot, the swim override the key. Ground takes its own override whole.
        var (_, ground, swim, _) = SharedBindingWithSlotPerContext();
        var binding = ground.Bindings[0];
        var layout = new InputBindingLayout { Id = "one" };
        layout.ContextOverride(ground, true).Bindings.Add(new BindingLayoutOverride
        { BindingId = binding.Id, Fields = BindingOverrideFields.RebindId, RebindId = "jump_ground" });
        layout.ContextOverride(swim, true).Bindings.Add(new BindingLayoutOverride
        { BindingId = binding.Id, Fields = BindingOverrideFields.Source, Source = InputSource.ForKey(Key.S) });

        var inGround = layout.Resolve(ground, binding);
        Assert.Equal(Key.Space, inGround.Source.Key);
        Assert.Equal(BindingOverrideFields.RebindId, inGround.Overridden);
        var inSwim = layout.Resolve(swim, binding);
        Assert.Equal(Key.S, inSwim.Source.Key);
        Assert.Equal("jump", inSwim.RebindId);
    }

    // ------------------------------------------------------------------
    //  RTV-2: an action's own acceleration does not depend on an idle alternate binding's events
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ActionAcceleration_UsesTheFullTick_WhenAnIdleAlternateBindingHasAnEvent(bool screenSpace)
    {
        float ReadLook(bool pressKey, ulong tickUsec)
        {
            ulong now = 1_000_000;
            var look = Make.Action("look", ActionValueKind.Axis2D);
            look.Modifiers.Add(new AccelerationModifier { Acceleration = 0.01f, MaxGain = 20f });
            var source = screenSpace ? InputSource.ForMouseScreenMotion() : InputSource.ForMouseMotion();
            using var rig = new Rig().Add(Make.Context("game", Make.Bind(look, source), Make.Bind(look, Key.A)));
            rig.Player.Clock = () => now;
            rig.Player.UseEventTimes = true;
            rig.Tick();

            now += tickUsec * 3 / 4;
            if (pressKey) rig.Press(Key.A).Release(Key.A);
            now = 1_000_000 + tickUsec;
            float motion = tickUsec / 10_000f;   // 100 pixels/s at every tick rate
            rig.Player.FeedEvent(new InputEventMouseMotion
            {
                Relative = new Vector2(motion * (screenSpace ? 3f : 1f), 0f),
                ScreenRelative = new Vector2(motion * (screenSpace ? 1f : 3f), 0f),
            });
            rig.Tick(1, tickUsec / 1_000_000.0);
            return rig.Player.GetValue(look).AsVector2().X;
        }

        foreach (ulong tickUsec in new[] { 10_000ul, 20_000ul, 40_000ul })
        {
            // Gain 1 + 0.01 · 100 px/s = 2, whatever the tick rate and whether the key moved.
            float expected = 2f * tickUsec / 10_000f;
            Assert.InRange(ReadLook(false, tickUsec), expected - 0.0001f, expected + 0.0001f);
            Assert.InRange(ReadLook(true, tickUsec), expected - 0.0001f, expected + 0.0001f);
        }
    }

    [Fact]
    public void ActionAcceleration_TreatsMotionAndAHeldKeyTogetherAsHeldState()
    {
        // While both the motion and the key give the action a value, the combined value is held state (mixed natures):
        // its speed is measured over the step since the key went down (25 ms), not over the tick.
        ulong now = 1_000_000;
        var look = Make.Action("look", ActionValueKind.Axis1D);
        look.Modifiers.Add(new AccelerationModifier { Acceleration = 0.01f, MaxGain = 20f });
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(look, InputSource.ForMouseMotion()), Make.Bind(look, Key.A)));
        rig.Player.Clock = () => now;
        rig.Player.UseEventTimes = true;
        rig.Tick();
        now += 10_000;
        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(2f, 0f), ScreenRelative = new Vector2(2f, 0f) });
        now += 65_000;
        rig.Press(Key.A);
        now += 25_000;
        rig.Tick(1, 0.1);
        // The stronger of 2 (motion) and 1 (key) is 2: as held state it is a rate already, speed 2, gain 1.02, so 2.04 at
        // any frame rate. Taking the nature of the strongest binding (motion, over 0.1 s) would give speed 20, gain 1.2, so 2.4.
        Assert.InRange(rig.Player.GetValue(look).AsFloat(), 2.04f - 0.0001f, 2.04f + 0.0001f);
    }

    [Fact]
    public void ActionScaleByDeltaTime_LeavesMotionAlone_AndScalesItWhileAStickAlsoGivesAValue()
    {
        // An action-level Scale by delta time turns rates into per-tick amounts and leaves per-tick amounts (motion) alone.
        // With motion and a stick both giving a value, the combined value is held state and is scaled (mixed natures);
        // scale on each binding instead when the two must be told apart.
        var look = Make.Action("look", ActionValueKind.Axis1D);
        look.Modifiers.Add(new ScaleModifier { ByDeltaTime = true });
        using var rig = new Rig().Add(Make.Context("game",
            Make.Bind(look, InputSource.ForMouseMotion()), Make.Bind(look, InputSource.ForVirtual("stick"))));
        rig.Tick(1, 0.1);

        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(2f, 0f), ScreenRelative = new Vector2(2f, 0f) });
        rig.Tick(1, 0.1);
        Assert.InRange(rig.Player.GetValue(look).AsFloat(), 2f - 0.0001f, 2f + 0.0001f);

        rig.Player.SetVirtualControl("stick", 1f);
        rig.Tick(1, 0.1);
        Assert.InRange(rig.Player.GetValue(look).AsFloat(), 0.1f - 0.0001f, 0.1f + 0.0001f);

        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(2f, 0f), ScreenRelative = new Vector2(2f, 0f) });
        rig.Tick(1, 0.1);
        Assert.InRange(rig.Player.GetValue(look).AsFloat(), 0.2f - 0.0001f, 0.2f + 0.0001f);
    }

    // ------------------------------------------------------------------
    //  RTV-3: modifiers wired into a macro step sample once per tick and measure deltas over the tick
    // ------------------------------------------------------------------

    // A macro waiting for a press of a virtual control through the given modifier; the action's second binding (A, held
    // for a hold that never completes) makes every key event an evaluation step of the macro's action.
    private static (Rig Rig, EnhancedInputAction Special) MacroThrough(InputModifier modifier, InputSource input)
    {
        var sequence = new InputSequence();
        var start = sequence.Add(new StartNode());
        var press = sequence.Add(PressNode.Of(input));
        var wired = sequence.Add(ModifierNode.Of(modifier));
        var end = sequence.Add(new EndNode());
        sequence.Link(start.Id, press.Id);
        sequence.Link(press.Id, end.Id);
        sequence.LinkValue(wired.Id, press.Id);
        var special = Make.Action("special");
        var rig = new Rig().Add(Make.Context("C",
            Make.Bind(special, InputSource.Nothing(), new SequenceTrigger { Sequence = sequence }),
            Make.Bind(special, Key.A, new HoldTrigger { HoldSeconds = 100f })));
        return (rig, special);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MacroSmoothing_CountsOneSamplePerTick(bool keyEvents)
    {
        // A three-sample average of a held 1: 1/3, then 2/3 — the press (0.5) is reached on the second tick only.
        var (rig, special) = MacroThrough(new SmoothingModifier { Mode = SmoothingMode.Average, Samples = 3 }, InputSource.ForVirtual("push"));
        using var _ = rig;
        rig.Tick(2);
        rig.Player.SetVirtualControl("push", 1f);
        if (keyEvents) rig.Press(Key.A).Release(Key.A);
        rig.Tick();
        Assert.False(rig.Player.WasTriggered(special), "one sample: 1/3");
        if (keyEvents) rig.Press(Key.A).Release(Key.A);
        rig.Tick();
        Assert.True(rig.Player.WasTriggered(special), "two samples: 2/3");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MacroAcceleration_MeasuresMotionOverTheWholeTick(bool keyEvent)
    {
        // 0.2 px in a 20 ms tick is 10 px/s: gain 1 + 0.1 · 10 = 2, so the step sees 0.4 — short of a press (0.5).
        // Measured over the quarter tick after the key, it would read 40 px/s and press.
        ulong now = 1_000_000;
        var (rig, special) = MacroThrough(new AccelerationModifier { Acceleration = 0.1f, MaxGain = 20f }, InputSource.ForMouseMotion());
        using var _ = rig;
        rig.Player.Clock = () => now;
        rig.Player.UseEventTimes = true;
        rig.Tick();
        now += 15_000;
        if (keyEvent) rig.Press(Key.A).Release(Key.A);
        now = 1_020_000;
        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(0.2f, 0f), ScreenRelative = new Vector2(0.2f, 0f) });
        rig.Tick(1, 0.02);
        Assert.False(rig.Player.WasTriggered(special));

        // The macro does press when the motion is enough: 0.3 px in 20 ms is 15 px/s, gain 2.5, so 0.75.
        now = 1_040_000;
        rig.Player.FeedEvent(new InputEventMouseMotion { Relative = new Vector2(0.3f, 0f), ScreenRelative = new Vector2(0.3f, 0f) });
        rig.Tick(1, 0.02);
        Assert.True(rig.Player.WasTriggered(special));
    }

    // ------------------------------------------------------------------
    //  Found by the trace harness (RTV-8 … RTV-10)
    // ------------------------------------------------------------------

    [Fact]
    public void RTV8_ABindingTakenAwayWhileAnotherIsStillRead_IsCutOff_NotReleased()
    {
        // Jump on Space and on a pad button; a menu that takes Space opens while Space is held. The pad binding is still
        // read, but the action's input was taken away: canceled as Blocked, with no Released edge (AUD-17).
        var jump = Make.Action("jump");
        var confirm = Make.Action("confirm");
        var menu = Make.Context("menu", Make.Bind(confirm, Key.Space));
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space), Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A))));
        var events = new List<(ActionEvents Event, InputEndReason? Reason)>();
        rig.Player.Bind(jump, ActionEvents.Completed | ActionEvents.Canceled, e => events.Add((e.Event, e.EndReason)));
        rig.Press(Key.Space).Tick();
        Assert.True(rig.Player.IsTriggered(jump));

        rig.Add(menu, priority: 10).Tick();
        Assert.Equal(new[] { (ActionEvents.Canceled, (InputEndReason?)InputEndReason.Blocked) }, events);
        Assert.False(rig.Player.WasReleased(jump));
        Assert.Equal(TriggerPhase.Idle, rig.Player.GetPhase(jump));
    }

    [Fact]
    public void RTV8_ABindingThatGaveNothing_IsNotACut_WhenHidden()
    {
        // Jump on Space and on a trigger axis with a deadzone. The trigger rests inside its deadzone (it adds nothing) while
        // Space is held; a menu that takes the trigger opens, and Space is let go in the same step: a release, not a cut.
        var jump = Make.Action("jump");
        var confirm = Make.Action("confirm");
        var trigger = InputSource.ForJoyAxis(JoyAxis.TriggerRight);
        var menu = Make.Context("menu", Make.Bind(confirm, trigger));
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space),
            Make.Bind(jump, trigger, new DeadzoneModifier { Shape = DeadzoneShape.Axial, Lower = 0.2f, Upper = 1f })));
        var events = new List<(ActionEvents Event, InputEndReason? Reason)>();
        rig.Player.Bind(jump, ActionEvents.Completed | ActionEvents.Canceled, e => events.Add((e.Event, e.EndReason)));
        rig.Player.FeedEvent(new InputEventJoypadMotion { Axis = JoyAxis.TriggerRight, AxisValue = 0.1f });
        rig.Press(Key.Space).Tick();
        Assert.True(rig.Player.IsTriggered(jump));

        rig.Add(menu, priority: 10).Release(Key.Space).Tick();
        Assert.Equal(new[] { (ActionEvents.Completed, (InputEndReason?)InputEndReason.Released) }, events);
        Assert.True(rig.Player.WasReleased(jump));
    }

    [Fact]
    public void RTV8_ABindingTakenAwayWhileAnotherStillGivesInput_LeavesTheActionHeld_WithoutACut()
    {
        // Jump on Space and on a pad button, both held; a menu takes Space. The pad still holds jump: no event, no cut.
        var jump = Make.Action("jump");
        var confirm = Make.Action("confirm");
        var menu = Make.Context("menu", Make.Bind(confirm, Key.Space));
        using var rig = new Rig().Add(Make.Context("game", Make.Bind(jump, Key.Space), Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A))));
        var events = new List<ActionEvents>();
        rig.Player.Bind(jump, ActionEvents.Completed | ActionEvents.Canceled, e => events.Add(e.Event));
        rig.Player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true });
        rig.Press(Key.Space).Tick();

        rig.Add(menu, priority: 10).Tick();
        Assert.Empty(events);
        Assert.True(rig.Player.IsTriggered(jump));
        Assert.True(rig.Player.TryPeekState(jump, out var state));
        Assert.Null(state.InputCut);
    }

    [Fact]
    public void RTV9_AnEndNamesTheBindingThatWasLetGo()
    {
        // Two bindings; the second (a pad button) is pressed and let go. Its Completed names it, not the first one listed.
        var jump = Make.Action("jump");
        var key = Make.Bind(jump, Key.Space);
        var pad = Make.Bind(jump, InputSource.ForJoyButton(JoyButton.A));
        using var rig = new Rig().Add(Make.Context("game", key, pad));
        var ends = new List<ActionBinding>();
        rig.Player.Bind(jump, ActionEvents.Completed, e => ends.Add(e.Binding));
        rig.Player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true });
        rig.Tick();
        rig.Player.FeedEvent(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = false });
        rig.Tick();
        Assert.Equal(new[] { pad }, ends);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RTV10_AHeldBindingChangedByALayoutSwitch_EndsAsLayoutChanged_AndByARebindAsBindingChanged(bool layout)
    {
        var jump = Make.Action("jump");
        var binding = Make.Bind(jump, Key.Space);
        binding.RebindId = "jump";
        binding.EnsureId();
        var game = Make.Context("game", binding);
        var alt = new InputBindingLayout { Id = "alt" };
        alt.SetSource(game, binding, InputSource.ForKey(Key.J));
        using var rig = new Rig().Add(game);
        var ends = new List<InputEndReason?>();
        rig.Player.Bind(jump, ActionEvents.Completed | ActionEvents.Canceled, e => ends.Add(e.EndReason));
        rig.Press(Key.Space).Tick();

        // Both change the held binding's input to J: a cut, with the reason of what changed it.
        if (layout) rig.Player.SetLayout(alt);
        else rig.Player.Rebind("jump", InputSource.ForKey(Key.J));
        rig.Tick();
        Assert.Equal(new InputEndReason?[] { layout ? InputEndReason.LayoutChanged : InputEndReason.BindingChanged }, ends);
    }

    // ------------------------------------------------------------------
    //  RTV-11: prompts draw the controllers the layout gives a binding (one effective binding, api-proposal §2.7)
    // ------------------------------------------------------------------

    [Fact]
    public void RTV11_PromptGlyphs_FollowTheControllersTheLayoutGivesTheBindingInItsContext()
    {
        // An XR trigger mapping for any controller draws the Quest set. The layout limits it to the Valve Index in one
        // context and keeps it for any controller in the other: each prompt's strip and icon follow its own context.
        var grab = Make.Action("grab");
        var binding = Make.Bind(grab, InputSource.ForDeviceControl("xr", "trigger"));
        binding.EnsureId();
        var game = Make.Context("game", binding);
        var menu = Make.Context("menu", binding);
        var layout = new InputBindingLayout { Id = "index" };
        layout.SetControllers(game, binding, ControllerFamilies.ValveIndex);   // the menu context keeps the binding's own
        using var rig = new Rig().Add(game);
        rig.Player.SetLayout(layout);

        var prompt = Assert.Single(rig.Player.GetPrompts(grab));
        Assert.Equal(ControllerFamilies.ValveIndex, prompt.Controllers);
        var index = InputGlyphs.RenderStrip(new List<string> { InputGlyphs.PathOf("valve_index/index_rt") }, 24, GlyphTone.Light, Colors.White);
        Assert.NotNull(index);
        Assert.Same(index, InputGlyphs.RenderStrip(prompt, 24, GlyphTone.Light, Colors.White));

        // The binding's own glyph for the Index family wins in the icon set, as for any family.
        var own = InputGlyphs.LoadGlyph(InputGlyphs.PathOf("xbox/xbox_button_y"));
        binding.PromptGlyphsByFamily["valve_index"] = own;
        Assert.Same(own, new PromptIconSet().GetIcon(Assert.Single(rig.Player.GetPrompts(grab))));

        // In the other context the layout keeps it for any controller: the Quest set, and no Index glyph.
        rig.Player.ForceRemoveContext(game);
        rig.Add(menu);
        var plain = Assert.Single(rig.Player.GetPrompts(grab));
        Assert.Equal(ControllerFamilies.None, plain.Controllers);
        Assert.Null(new PromptIconSet().GetIcon(plain));
    }

    [Fact]
    public void RTV11_ALayoutsAutomaticGlyph_IsDrawnForTheControllersItGives()
    {
        // The layout sets the glyph to automatic (none of its own) and limits the mapping to the Valve Index.
        var grab = Make.Action("grab");
        var binding = Make.Bind(grab, InputSource.ForDeviceControl("xr", "trigger"));
        binding.EnsureId();
        binding.PromptGlyph = InputGlyphs.LoadGlyph(InputGlyphs.PathOf("xbox/xbox_button_y"));
        var game = Make.Context("game", binding);
        var layout = new InputBindingLayout { Id = "index" };
        layout.ContextOverride(game, true).Bindings.Add(new BindingLayoutOverride
        {
            BindingId = binding.Id, Fields = BindingOverrideFields.Glyph | BindingOverrideFields.Controllers,
            PromptGlyph = null, Controllers = ControllerFamilies.ValveIndex,
        });
        using var rig = new Rig().Add(game);
        rig.Player.SetLayout(layout);

        var prompt = Assert.Single(rig.Player.GetPrompts(grab));
        Assert.True(prompt.LayoutSetsGlyph);
        var index = InputGlyphs.RenderStrip(new List<string> { InputGlyphs.PathOf("valve_index/index_rt") }, 24, GlyphTone.Light, Colors.White);
        Assert.Same(index, InputGlyphs.RenderStrip(prompt, 24, GlyphTone.Light, Colors.White));
    }
}
