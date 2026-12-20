using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Rebinding;

/// <summary>
/// MAP-1, MAP-2, MAP-3, MAP-5, MAP-8, MAP-9 through a user's <see cref="InputUserRebinding"/>: the exact results,
/// signals and failure reasons of every rebinding call, every conflict policy, composite parts, capture edge cases
/// (cancel keys and buttons, timeouts, exclusions, modifiers, device options, a capture replacing another), argument
/// validation, and the GDScript forms of each call with their own validation (bad policies, scopes, paths, contexts).
/// </summary>
[Collection("Godot")]
public sealed class UserRebindingCoverageTests
{
    private sealed class Setup : IDisposable
    {
        public readonly EnhancedInput Host = new() { TickMode = TickMode.Manual };
        public readonly InputUser User;
        public readonly EnhancedInputAction Jump = Make.Action("jump");
        public readonly EnhancedInputAction Fire = Make.Action("fire");
        public readonly EnhancedInputAction Move = Make.Action("move", ActionValueKind.Axis2D);
        public readonly EnhancedInputAction Pause = Make.Action("pause");
        public readonly EnhancedInputMappingContext Game = Make.Context("game");
        public readonly ActionBinding JumpKey, FireKey, MoveKeys, PauseKey;
        public readonly List<RebindResult> Results = new();
        public int Changes;

        public Setup()
        {
            JumpKey = Game.Add(Jump, InputSource.ForKey(Key.Space)).Rebindable("jump_key", "Jump", "Keyboard");
            FireKey = Game.Add(Fire, InputSource.ForKey(Key.F)).Rebindable("fire_key");
            MoveKeys = Game.Add(Move, InputSource.ForKeyAxis2D(Key.W, Key.S, Key.A, Key.D)).Rebindable("move_keys");
            PauseKey = Game.Add(Pause, InputSource.ForKey(Key.Escape));
            User = Host.CreateUser(InputRoute.Manual());
            User.PushContext(Game);
            Rebinding.RebindCompleted += Results.Add;
            Rebinding.BindingsChanged += () => Changes++;
        }

        public InputUserRebinding Rebinding => User.Rebinding;

        public InputSource Current(string id) => Rebinding.GetSlot(id).CurrentSource;

        public bool Feed(InputEvent e) => User.Feed(e);

        public void Dispose() => Host.Free();
    }

    // ------------------------------------------------------------------
    //  Slots and validation
    // ------------------------------------------------------------------

    [Fact]
    public void Slots_DescribeEachRebindableBinding_AndUnknownIdsAreNull()
    {
        using var s = new Setup();
        var slots = s.Rebinding.GetSlots();
        slots.Select(x => x.Id).Should().Equal("jump_key", "fire_key", "move_keys");
        var jump = slots[0];
        jump.DisplayName.Should().Be("Jump");
        jump.Category.Should().Be("Keyboard");
        jump.Action.Should().BeSameAs(s.Jump);
        jump.DefaultSource.Key.Should().Be(Key.Space);
        jump.IsOverridden.Should().BeFalse();
        jump.Bindings.Should().ContainSingle().Which.Should().Be((s.Game, s.JumpKey));
        slots[1].DisplayName.Should().Be("fire", "no display name falls back to the action's");
        slots[1].Category.Should().BeEmpty();

        s.Rebinding.GetSlot("nope").Should().BeNull();
        s.Rebinding.GetSlot(null).Should().BeNull();
        s.Rebinding.GetSlot("").Should().BeNull();
        s.Rebinding.GetSlot("JUMP_KEY").Should().BeNull("rebind ids are case-sensitive");
    }

    [Fact]
    public void NullArguments_AreRejected_WhereARealObjectIsNeeded()
    {
        using var s = new Setup();
        Assert.Throws<ArgumentNullException>(() => s.Rebinding.RegisterContext(null));
        Assert.Throws<ArgumentNullException>(() => s.Rebinding.UnregisterContext(null));
        Assert.Throws<ArgumentNullException>(() => s.User.Layouts.Resolve(s.Game, null).Source);
        Assert.Throws<ArgumentNullException>(() => s.User.Layouts.Resolve(null, s.JumpKey).Source);
        s.Rebinding.FindConflicts("jump_key", null).Should().BeEmpty("no source conflicts with nothing");
        s.Rebinding.FindConflicts("jump_key", InputSource.Nothing()).Should().BeEmpty();
        s.Rebinding.Reset(null).Should().BeFalse();
        s.Rebinding.Reset("").Should().BeFalse();
        s.Rebinding.Reset("jump_key").Should().BeFalse("a slot without an override has nothing to reset");
        s.Changes.Should().Be(0);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nope")]
    public void ARebindOfAnUnknownSlot_FailsWithItsReason_AndChangesNothing(string id)
    {
        using var s = new Setup();
        var result = s.Rebinding.Rebind(id, InputSource.ForKey(Key.J));
        result.Applied.Should().BeFalse();
        result.Id.Should().Be(id);
        result.FailureReason.Should().Be($"no rebindable binding with id '{id}' in the player's contexts");
        result.PreviousSource.Should().BeNull();
        result.Conflicts.Should().BeEmpty();
        s.Results.Should().Equal(result);
        s.Changes.Should().Be(0);
        s.User.Profiles.Current.Count.Should().Be(0);
        result.ToString().Should().Be($"{id} not rebound: {result.FailureReason}");

        var part = s.Rebinding.RebindPart(id, 0, InputSource.ForKey(Key.J));
        part.Applied.Should().BeFalse();
        part.FailureReason.Should().Be($"slot '{id}' has no part 0");
        s.Rebinding.StartCapture(id).Should().BeFalse();
        s.Rebinding.IsCapturing.Should().BeFalse();
    }

    [Fact]
    public void ARebind_ReportsWhatItDid_AndRaisesOneChange()
    {
        using var s = new Setup();
        var result = s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J));
        result.Applied.Should().BeTrue();
        result.FailureReason.Should().BeNull();
        result.Source.Key.Should().Be(Key.J);
        result.PreviousSource.Key.Should().Be(Key.Space);
        result.Conflicts.Should().BeEmpty();
        result.ChangedSlots.Should().BeEmpty();
        result.ToString().Should().Be("jump_key -> Key J (0 conflicts)");
        s.Changes.Should().Be(1);
        s.Results.Should().Equal(result);
        s.Rebinding.GetSlot("jump_key").IsOverridden.Should().BeTrue();
        s.Rebinding.GetSlot("jump_key").ToString().Should().Be("jump_key: Key J *");
        s.User.Layouts.Resolve(s.Game, s.JumpKey).Source.Key.Should().Be(Key.J);

        var source = InputSource.ForKey(Key.K);
        s.Rebinding.Rebind("jump_key", source);
        source.Key = Key.L;   // the profile keeps a copy: a later change of the caller's source is not a rebind
        s.Current("jump_key").Key.Should().Be(Key.K);
    }

    [Fact]
    public void ANoneSource_ClearsTheSlot_LikeNull()
    {
        using var s = new Setup();
        s.Rebinding.Rebind("jump_key", InputSource.Nothing()).Applied.Should().BeTrue();
        s.Current("jump_key").Should().BeNull();
        s.Rebinding.GetSlot("jump_key").IsOverridden.Should().BeTrue();
        s.User.Profiles.Current.TryGetOverride("jump_key", out var stored).Should().BeTrue();
        stored.Should().BeNull("a cleared slot is stored as no source");

        var cleared = s.Rebinding.Clear("fire_key");
        cleared.Applied.Should().BeTrue();
        cleared.Source.Should().BeNull();
        cleared.PreviousSource.Key.Should().Be(Key.F);
        s.Current("fire_key").Should().BeNull();

        s.User.Feed(Rig.KeyEvent(Key.Space, true));
        s.User.Feed(Rig.KeyEvent(Key.F, true));
        s.Host.Tick(Rig.Dt);
        s.User.IsTriggered(s.Jump).Should().BeFalse();
        s.User.IsTriggered(s.Fire).Should().BeFalse();

        s.Rebinding.Reset("jump_key").Should().BeTrue("a cleared slot is an override");
        s.Current("jump_key").Key.Should().Be(Key.Space);
    }

    [Fact]
    public void ResetAll_RaisesOneChange_AndNoneWhenNothingIsOverridden()
    {
        using var s = new Setup();
        s.Rebinding.ResetAll();
        s.Changes.Should().Be(0, "nothing was overridden");

        s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J));
        s.Rebinding.Rebind("fire_key", InputSource.ForKey(Key.G));
        s.Changes = 0;
        s.Rebinding.ResetAll();
        s.Changes.Should().Be(1);
        s.Rebinding.GetSlots().Should().OnlyContain(slot => !slot.IsOverridden);
        s.Current("fire_key").Key.Should().Be(Key.F);
    }

    // ------------------------------------------------------------------
    //  Conflict policies
    // ------------------------------------------------------------------

    [Fact]
    public void Reject_FailsWithTheConflicts_AndChangesNothing()
    {
        using var s = new Setup();
        var result = s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.F), RebindConflictPolicy.Reject);
        result.Applied.Should().BeFalse();
        result.FailureReason.Should().Be("the input is already used");
        result.Conflicts.Should().ContainSingle().Which.RebindId.Should().Be("fire_key");
        result.PreviousSource.Key.Should().Be(Key.Space);
        s.Current("jump_key").Key.Should().Be(Key.Space);
        s.Changes.Should().Be(0);
        s.Results.Should().Equal(result);

        s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.Escape), RebindConflictPolicy.Reject).Applied
            .Should().BeFalse("a fixed binding is a conflict too");
        s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J), RebindConflictPolicy.Reject).Applied
            .Should().BeTrue("no conflict, nothing to reject");
    }

    [Fact]
    public void Swap_WithOnlyAFixedConflict_SwapsNothing_ButStillApplies()
    {
        using var s = new Setup();
        var result = s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.Escape), RebindConflictPolicy.Swap);
        result.Applied.Should().BeTrue();
        result.ChangedSlots.Should().BeEmpty();
        result.Conflicts.Should().ContainSingle().Which.RebindId.Should().BeNull();
        s.Current("jump_key").Key.Should().Be(Key.Escape);
        s.User.Layouts.Resolve(s.Game, s.PauseKey).Source.Key.Should().Be(Key.Escape, "a fixed binding is never changed");
        s.Changes.Should().Be(1);
    }

    [Fact]
    public void Swap_OfAClearedSlot_ClearsTheOther()
    {
        using var s = new Setup();
        s.Rebinding.Clear("jump_key");
        var result = s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.F), RebindConflictPolicy.Swap);
        result.Applied.Should().BeTrue();
        result.PreviousSource.Should().BeNull();
        result.ChangedSlots.Should().Equal("fire_key");
        s.Current("jump_key").Key.Should().Be(Key.F);
        s.Current("fire_key").Should().BeNull("it took the jump slot's old input, which was none");
    }

    [Fact]
    public void Swap_BackToTheDefaults_LeavesNoOverrides()
    {
        using var s = new Setup();
        s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.F), RebindConflictPolicy.Swap);
        s.User.Profiles.Current.Count.Should().Be(2);
        var back = s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.Space), RebindConflictPolicy.Swap);
        back.ChangedSlots.Should().Equal("fire_key");
        s.User.Profiles.Current.Count.Should().Be(0, "both slots are at their defaults again");
        s.Rebinding.GetSlots().Should().OnlyContain(slot => !slot.IsOverridden);
    }

    [Fact]
    public void ClearOthers_ClearsEveryConflictingSlot_ButNeverAFixedBinding()
    {
        using var s = new Setup();
        // Jump and fire both read K; then move's up key takes K too and clears both.
        s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.K), RebindConflictPolicy.Allow);
        s.Rebinding.Rebind("fire_key", InputSource.ForKey(Key.K), RebindConflictPolicy.Allow);
        s.Changes = 0;
        var result = s.Rebinding.RebindPart("move_keys", 0, InputSource.ForKey(Key.K), RebindConflictPolicy.ClearOthers);
        result.Applied.Should().BeTrue();
        result.ChangedSlots.Should().BeEquivalentTo(new[] { "jump_key", "fire_key" });
        s.Current("jump_key").Should().BeNull();
        s.Current("fire_key").Should().BeNull();
        s.Current("move_keys").UpKey.Should().Be(Key.K);
        s.Changes.Should().Be(1, "every change of one rebind reaches listeners as one");

        var onFixed = s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.Escape), RebindConflictPolicy.ClearOthers);
        onFixed.ChangedSlots.Should().BeEmpty();
        onFixed.Conflicts.Should().ContainSingle().Which.Binding.Should().BeSameAs(s.PauseKey);
        s.User.Layouts.Resolve(s.Game, s.PauseKey).Source.Key.Should().Be(Key.Escape);
    }

    [Fact]
    public void APartRebind_IsJudgedByThePartItChanges_NotByAConflictTheOtherPartsAlreadyHad()
    {
        using var s = new Setup();
        // Jump shares D with move's right key on purpose; then move's up key goes to the Up arrow, which nothing uses.
        s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.D), RebindConflictPolicy.Allow).Applied.Should().BeTrue();
        var result = s.Rebinding.RebindPart("move_keys", 0, InputSource.ForKey(Key.Up));
        result.Applied.Should().BeTrue("the default Reject refuses a rebind that makes a conflict; this one makes none");
        result.Conflicts.Should().BeEmpty();
        s.Current("move_keys").UpKey.Should().Be(Key.Up);

        var cleared = s.Rebinding.RebindPart("move_keys", 1, InputSource.ForKey(Key.Down), RebindConflictPolicy.ClearOthers);
        cleared.ChangedSlots.Should().BeEmpty("ClearOthers clears what the new part conflicts with, not jump's shared D");
        s.Current("jump_key").Key.Should().Be(Key.D);

        var refused = s.Rebinding.RebindPart("move_keys", 0, InputSource.ForKey(Key.F));
        refused.Applied.Should().BeFalse("the new part itself is fire's key");
        refused.Conflicts.Should().ContainSingle().Which.RebindId.Should().Be("fire_key");
    }

    [Fact]
    public void Swap_TradesOnlyThePartsInvolved_WithAComposite()
    {
        using var s = new Setup();
        // Move's up key takes fire's F: fire gets W, the part move gave up, and move keeps its other keys.
        var part = s.Rebinding.RebindPart("move_keys", 0, InputSource.ForKey(Key.F), RebindConflictPolicy.Swap);
        part.Applied.Should().BeTrue();
        part.ChangedSlots.Should().Equal("fire_key");
        s.Current("fire_key").Kind.Should().Be(SourceKind.Key);
        s.Current("fire_key").Key.Should().Be(Key.W);
        s.Current("move_keys").UpKey.Should().Be(Key.F);
        s.Current("move_keys").PositiveKey.Should().Be(Key.D);

        // Jump takes move's S: move's down key becomes Space, jump's old key, and stays a four-key composite.
        var whole = s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.S), RebindConflictPolicy.Swap);
        whole.Applied.Should().BeTrue();
        whole.ChangedSlots.Should().Equal("move_keys");
        s.Current("jump_key").Key.Should().Be(Key.S);
        s.Current("move_keys").Kind.Should().Be(SourceKind.KeyAxis2D);
        s.Current("move_keys").DownKey.Should().Be(Key.Space);
        s.Current("move_keys").UpKey.Should().Be(Key.F);
    }

    [Fact]
    public void Conflicts_AreReportedOncePerSlot_WithTheirSourceAndAction()
    {
        using var s = new Setup();
        var swim = Make.Context("swim");
        swim.Add(s.Fire, InputSource.ForKey(Key.F)).Rebindable("fire_key");   // the same slot, in another context
        s.User.PushContext(swim);
        var conflicts = s.Rebinding.FindConflicts("jump_key", InputSource.ForKey(Key.F), ConflictScope.AllContexts);
        conflicts.Should().ContainSingle("fire_key is one slot, however many contexts list it");
        var conflict = conflicts[0];
        conflict.Action.Should().BeSameAs(s.Fire);
        conflict.Source.Key.Should().Be(Key.F);
        conflict.RebindId.Should().Be("fire_key");
        conflict.ToString().Should().Contain("fire_key").And.Contain("Key F");
        s.Rebinding.FindConflicts("jump_key", InputSource.ForKey(Key.Space)).Should().BeEmpty("a slot never conflicts with itself");
    }

    // ------------------------------------------------------------------
    //  Composite parts
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    [InlineData(int.MaxValue)]
    public void APartOutsideTheSlot_FailsWithItsReason(int part)
    {
        using var s = new Setup();
        var result = s.Rebinding.RebindPart("move_keys", part, InputSource.ForKey(Key.Up));
        result.Applied.Should().BeFalse();
        result.FailureReason.Should().Be($"slot 'move_keys' has no part {part}");
        s.Results.Should().Equal(result);
        s.Changes.Should().Be(0);
        s.Current("move_keys").Kind.Should().Be(SourceKind.KeyAxis2D);
    }

    [Fact]
    public void APlainSlot_HasOnePart_ThatReplacesTheWholeSource()
    {
        using var s = new Setup();
        s.Rebinding.RebindPart("jump_key", 0, InputSource.ForMouseButton(MouseButton.Right)).Applied.Should().BeTrue();
        s.Current("jump_key").MouseButton.Should().Be(MouseButton.Right);
        s.Rebinding.RebindPart("jump_key", 1, InputSource.ForKey(Key.J)).Applied.Should().BeFalse();
    }

    [Fact]
    public void APartOfAClearedCompositeSlot_StartsFromItsDefault()
    {
        using var s = new Setup();
        s.Rebinding.Clear("move_keys");
        s.Rebinding.RebindPart("move_keys", 3, InputSource.ForKey(Key.Right)).Applied.Should().BeTrue();
        var current = s.Current("move_keys");
        current.Kind.Should().Be(SourceKind.KeyAxis2D);
        (current.UpKey, current.DownKey, current.NegativeKey, current.PositiveKey).Should().Be((Key.W, Key.S, Key.A, Key.Right));
    }

    [Fact]
    public void ClearingAPart_LeavesTheOtherParts()
    {
        using var s = new Setup();
        s.Rebinding.RebindPart("move_keys", 0, null).Applied.Should().BeTrue();
        var current = s.Current("move_keys");
        current.Kind.Should().Be(SourceKind.Composite);
        current.CompositeMode.Should().Be(CompositeMode.Axis2D);
        current.Parts.Select(p => p.Kind).Should().Equal(SourceKind.None, SourceKind.Key, SourceKind.Key, SourceKind.Key);

        s.User.Feed(Rig.KeyEvent(Key.D, true));
        s.User.Feed(Rig.KeyEvent(Key.W, true));
        s.Host.Tick(Rig.Dt);
        s.User.Read(s.Move).AsVector2().Should().Be(new Vector2(1, 0), "W reads nothing now, D still reads");
    }

    // ------------------------------------------------------------------
    //  Capture
    // ------------------------------------------------------------------

    [Fact]
    public void Capture_RaisesCaptured_ThenCompleted_WithTheResult()
    {
        using var s = new Setup();
        var seen = new List<string>();
        s.Rebinding.RebindCaptured += (id, source) => seen.Add($"captured {id} {source.Describe()}");
        s.Rebinding.RebindCompleted += r => seen.Add($"completed {r.Id} {r.Applied}");
        s.Rebinding.StartCapture("jump_key").Should().BeTrue();
        s.Rebinding.CaptureId.Should().Be("jump_key");
        s.Rebinding.CapturePart.Should().Be(-1);

        s.Feed(Rig.KeyEvent(Key.J, true)).Should().BeTrue();
        seen.Should().Equal("captured jump_key Key J", "completed jump_key True");
        s.Rebinding.IsCapturing.Should().BeFalse();
        s.Rebinding.CaptureId.Should().BeNull();
        s.Rebinding.LastCaptureTimedOut.Should().BeFalse();
        s.Current("jump_key").Key.Should().Be(Key.J);
    }

    [Fact]
    public void Capture_ARejectedPress_IsStillCaptured_ButNotApplied()
    {
        using var s = new Setup();
        var captured = new List<string>();
        s.Rebinding.RebindCaptured += (id, _) => captured.Add(id);
        s.Rebinding.StartCapture("jump_key", new CaptureOptions { ConflictPolicy = RebindConflictPolicy.Reject }).Should().BeTrue();
        s.Feed(Rig.KeyEvent(Key.F, true)).Should().BeTrue("the press is the capture's, even when refused");
        captured.Should().Equal(new[] { "jump_key" }, "the capture ended on the press; RebindCompleted says it was refused");
        s.Rebinding.IsCapturing.Should().BeFalse();
        s.Results.Should().ContainSingle().Which.FailureReason.Should().Be("the input is already used");
        s.Current("jump_key").Key.Should().Be(Key.Space);
    }

    [Fact]
    public void StartingACapture_CancelsTheOneRunning()
    {
        using var s = new Setup();
        var canceled = new List<string>();
        s.Rebinding.RebindCaptureCanceled += (id, reason) => canceled.Add($"{id} {reason}");
        s.Rebinding.StartCapture("jump_key");
        s.Rebinding.StartCapture("fire_key").Should().BeTrue();
        canceled.Should().Equal("jump_key Replaced");
        s.Rebinding.CaptureId.Should().Be("fire_key");

        s.Rebinding.StartCapture("nope").Should().BeFalse();
        s.Rebinding.CaptureId.Should().Be("fire_key", "a capture that cannot start leaves the running one alone");
        canceled.Should().Equal("jump_key Replaced");

        s.Rebinding.ForceCancelCapture();
        s.Rebinding.ForceCancelCapture();   // nothing running: no second signal
        canceled.Should().Equal("jump_key Replaced", "fire_key Canceled");
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(4)]
    [InlineData(100)]
    public void Capture_OfAPartOutsideTheSlot_DoesNotStart(int part)
    {
        using var s = new Setup();
        s.Rebinding.StartCapture("move_keys", null, part).Should().BeFalse();
        s.Rebinding.IsCapturing.Should().BeFalse();
        s.Rebinding.StartCapture("jump_key", null, 1).Should().BeFalse("a plain slot has one part");
        s.Rebinding.StartCapture("jump_key", null, 0).Should().BeTrue();
        s.Rebinding.CapturePart.Should().Be(0);
    }

    [Fact]
    public void Capture_CancelJoyButton_AndOtherCancelKeys()
    {
        using var s = new Setup();
        var canceled = new List<string>();
        s.Rebinding.RebindCaptureCanceled += (id, reason) => { reason.Should().Be(RebindCaptureStatus.Canceled); canceled.Add(id); };
        var options = new CaptureOptions { CancelKeys = new[] { Key.Backspace }, CancelJoyButtons = new[] { JoyButton.B }, ConflictPolicy = RebindConflictPolicy.Allow };

        s.Rebinding.StartCapture("jump_key", options);
        s.Feed(new InputEventJoypadButton { ButtonIndex = JoyButton.B, Pressed = true }).Should().BeTrue();
        canceled.Should().Equal("jump_key");

        s.Rebinding.StartCapture("jump_key", options);
        s.Feed(Rig.KeyEvent(Key.Backspace, true)).Should().BeTrue();
        canceled.Should().Equal("jump_key", "jump_key");

        s.Rebinding.StartCapture("jump_key", options);
        s.Feed(Rig.KeyEvent(Key.Escape, true)).Should().BeTrue("Escape is no cancel key here: it binds");
        s.Current("jump_key").Key.Should().Be(Key.Escape);
        s.Rebinding.LastCaptureTimedOut.Should().BeFalse();

        s.Rebinding.StartCapture("fire_key", new CaptureOptions { CancelKeys = null, CancelJoyButtons = null, ConflictPolicy = RebindConflictPolicy.Allow });
        s.Feed(Rig.KeyEvent(Key.Escape, true)).Should().BeTrue("no cancel keys at all: Escape binds");
        s.Current("fire_key").Key.Should().Be(Key.Escape);
        s.Results.Should().OnlyContain(r => r.Applied);
    }

    [Fact]
    public void Capture_IgnoresReleasesEchoesAndSmallAxisMoves()
    {
        using var s = new Setup();
        s.Rebinding.StartCapture("jump_key", new CaptureOptions { WaitForRelease = false, AxisThreshold = 0.6f });
        s.Feed(Rig.KeyEvent(Key.J, false)).Should().BeFalse("a release binds nothing");
        s.Feed(Rig.KeyEvent(Key.J, true, echo: true)).Should().BeFalse("nor does an echo");
        s.Feed(new InputEventJoypadMotion { Axis = JoyAxis.RightY, AxisValue = 0.55f }).Should().BeFalse("under the threshold");
        s.Feed(new InputEventMouseMotion { Relative = new Vector2(30, 0) }).Should().BeFalse("motion is no press");
        s.Rebinding.IsCapturing.Should().BeTrue();
        s.Feed(new InputEventJoypadMotion { Axis = JoyAxis.RightY, AxisValue = 0.6f }).Should().BeTrue("at the threshold");
        var bound = s.Current("jump_key");
        bound.Kind.Should().Be(SourceKind.JoyAxis);
        bound.JoyAxis.Should().Be(JoyAxis.RightY);
        bound.AxisRange.Should().Be(JoyAxisRange.Positive);
    }

    [Fact]
    public void Capture_TheDeviceOptions_KeepOtherDevicesOut()
    {
        using var s = new Setup();
        s.Rebinding.StartCapture("jump_key", new CaptureOptions { Mouse = false, Joypad = false });
        s.Feed(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true }).Should().BeFalse();
        s.Feed(new InputEventJoypadButton { ButtonIndex = JoyButton.A, Pressed = true }).Should().BeFalse();
        s.Rebinding.IsCapturing.Should().BeTrue();
        s.Feed(Rig.KeyEvent(Key.H, true)).Should().BeTrue();
        s.Current("jump_key").Key.Should().Be(Key.H);
    }

    [Fact]
    public void Capture_AnyJoypadOff_KeepsThePadThatWasPressed()
    {
        using var s = new Setup();
        s.Rebinding.StartCapture("jump_key", new CaptureOptions { AnyJoypad = false });
        s.Feed(new InputEventJoypadButton { ButtonIndex = JoyButton.Y, Pressed = true, Device = 2 }).Should().BeTrue();
        s.Current("jump_key").Device.Should().Be(2);

        s.Rebinding.StartCapture("fire_key");
        s.Feed(new InputEventJoypadButton { ButtonIndex = JoyButton.Y, Pressed = true, Device = 2 });
        s.Current("fire_key").Device.Should().Be(SourceKey.AnyDevice, "by default a capture binds any pad");
    }

    [Fact]
    public void Capture_LogicalKeyMatch_BindsTheLogicalKey()
    {
        using var s = new Setup();
        s.Rebinding.StartCapture("jump_key", new CaptureOptions { KeyMatch = KeyMatch.Logical });
        s.Feed(new InputEventKey { PhysicalKeycode = Key.Q, Keycode = Key.A, Pressed = true }).Should().BeTrue();
        var bound = s.Current("jump_key");
        bound.KeyMatch.Should().Be(KeyMatch.Logical);
        bound.Key.Should().Be(Key.A);
    }

    [Fact]
    public void Capture_AModifierWithoutChords_BindsAsAPlainKey()
    {
        using var s = new Setup();
        s.Rebinding.StartCapture("jump_key");
        s.Feed(Rig.KeyEvent(Key.Shift, true)).Should().BeTrue();
        var bound = s.Current("jump_key");
        bound.Kind.Should().Be(SourceKind.Key);
        bound.Key.Should().Be(Key.Shift);
    }

    [Fact]
    public void Capture_Chords_CollectSeveralModifiers_InTheOrderPressed()
    {
        using var s = new Setup();
        s.Rebinding.StartCapture("jump_key", new CaptureOptions { AllowChords = true, ConflictPolicy = RebindConflictPolicy.Allow });
        s.Feed(Rig.KeyEvent(Key.Shift, true)).Should().BeTrue();
        s.Feed(Rig.KeyEvent(Key.Ctrl, true)).Should().BeTrue();
        s.Feed(Rig.KeyEvent(Key.Shift, true, echo: true)).Should().BeFalse("an echo of a modifier is nothing");
        s.Rebinding.IsCapturing.Should().BeTrue("modifiers wait for their key");
        s.Feed(Rig.KeyEvent(Key.S, true)).Should().BeTrue();
        InputSourcePath.Format(s.Current("jump_key")).Should().Be("key:shift + key:ctrl + key:s");

        s.Rebinding.StartCapture("fire_key", new CaptureOptions { AllowChords = true, WaitForRelease = false, ConflictPolicy = RebindConflictPolicy.Allow });
        s.Feed(Rig.KeyEvent(Key.Alt, false)).Should().BeFalse("a modifier released that was not pressed in the capture binds nothing");
        s.Rebinding.IsCapturing.Should().BeTrue();
        s.Feed(Rig.KeyEvent(Key.Alt, true));
        s.Feed(Rig.KeyEvent(Key.Alt, false)).Should().BeTrue();
        s.Current("fire_key").Key.Should().Be(Key.Alt);
    }

    // Every order of one to three modifiers. A key pressed with them held binds the chord (modifiers in the order
    // pressed); the first modifier released with no key pressed binds every modifier held then: one alone, several as a
    // modifiers-only chord in the order pressed, whichever of them is released.
    [Theory]
    [InlineData("ctrl")]
    [InlineData("shift")]
    [InlineData("alt")]
    [InlineData("ctrl,shift")]
    [InlineData("shift,ctrl")]
    [InlineData("ctrl,alt")]
    [InlineData("alt,ctrl")]
    [InlineData("shift,alt")]
    [InlineData("alt,shift")]
    [InlineData("ctrl,shift,alt")]
    [InlineData("ctrl,alt,shift")]
    [InlineData("shift,ctrl,alt")]
    [InlineData("shift,alt,ctrl")]
    [InlineData("alt,ctrl,shift")]
    [InlineData("alt,shift,ctrl")]
    public void Capture_Chords_BindWhatIsHeld_InEveryOrderOfPressAndRelease(string order)
    {
        using var s = new Setup();
        var names = order.Split(',');
        var mods = Array.ConvertAll(names, n => n switch { "ctrl" => Key.Ctrl, "shift" => Key.Shift, _ => Key.Alt });
        string held = string.Join(" + ", Array.ConvertAll(names, n => "key:" + n));
        var options = new CaptureOptions { AllowChords = true, WaitForRelease = false, ConflictPolicy = RebindConflictPolicy.Allow };

        void PressAll()
        {
            s.Rebinding.StartCapture("jump_key", options).Should().BeTrue();
            foreach (var mod in mods) s.Feed(Rig.KeyEvent(mod, true)).Should().BeTrue("a modifier waits for its key");
            s.Rebinding.IsCapturing.Should().BeTrue();
        }
        void ReleaseAll()
        {
            foreach (var mod in mods) s.Feed(Rig.KeyEvent(mod, false));
            s.Feed(Rig.KeyEvent(Key.S, false));
        }

        PressAll();
        s.Feed(Rig.KeyEvent(Key.S, true)).Should().BeTrue();
        s.Rebinding.IsCapturing.Should().BeFalse();
        InputSourcePath.Format(s.Current("jump_key")).Should().Be(held + " + key:s");
        ReleaseAll();

        foreach (var released in mods)
        {
            PressAll();
            s.Feed(Rig.KeyEvent(released, false)).Should().BeTrue();
            s.Rebinding.IsCapturing.Should().BeFalse();
            InputSourcePath.Format(s.Current("jump_key")).Should().Be(held, $"{released} released first, with {order} held");
            ReleaseAll();
        }
    }

    [Fact]
    public void Capture_Chords_AModifiersOnlyChord_FiresWhicheverModifierIsPressedFirst()
    {
        using var s = new Setup();
        s.Rebinding.StartCapture("jump_key", new CaptureOptions { AllowChords = true, ConflictPolicy = RebindConflictPolicy.Allow });
        s.Feed(Rig.KeyEvent(Key.Ctrl, true));
        s.Feed(Rig.KeyEvent(Key.Shift, true));
        s.Feed(Rig.KeyEvent(Key.Ctrl, false)).Should().BeTrue();
        InputSourcePath.Format(s.Current("jump_key")).Should().Be("key:ctrl + key:shift");
        s.Feed(Rig.KeyEvent(Key.Shift, false));
        s.Host.Tick(Rig.Dt);

        foreach (var (first, second) in new[] { (Key.Ctrl, Key.Shift), (Key.Shift, Key.Ctrl) })
        {
            s.Feed(Rig.KeyEvent(first, true));
            s.Host.Tick(Rig.Dt);
            s.User.IsTriggered(s.Jump).Should().BeFalse($"{first} alone");
            s.Feed(Rig.KeyEvent(second, true));
            s.Host.Tick(Rig.Dt);
            s.User.IsTriggered(s.Jump).Should().BeTrue($"{first} then {second}");
            s.Feed(Rig.KeyEvent(first, false));
            s.Feed(Rig.KeyEvent(second, false));
            s.Host.Tick(Rig.Dt);
        }
    }

    [Fact]
    public void Capture_Chords_AMouseButtonPressedWithModifiersHeld_BindsTheChord()
    {
        using var s = new Setup();
        s.Rebinding.StartCapture("jump_key", new CaptureOptions { AllowChords = true, Mouse = true, ConflictPolicy = RebindConflictPolicy.Allow });
        s.Feed(Rig.KeyEvent(Key.Ctrl, true));
        s.Feed(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true }).Should().BeTrue();
        InputSourcePath.Format(s.Current("jump_key")).Should().Be("key:ctrl + mouse:left", "Ctrl + click, not the click alone");
    }

    [Fact]
    public void Capture_Chords_ModifiersOnly_SkipExcludedAndFilteredModifiers()
    {
        using var s = new Setup();
        // Shift is excluded: Ctrl and Shift held, Shift released: Ctrl alone is what is held and can be bound.
        s.Rebinding.StartCapture("jump_key", new CaptureOptions { AllowChords = true, ExcludedKeys = new[] { Key.Shift }, ConflictPolicy = RebindConflictPolicy.Allow });
        s.Feed(Rig.KeyEvent(Key.Ctrl, true));
        s.Feed(Rig.KeyEvent(Key.Shift, true));
        s.Feed(Rig.KeyEvent(Key.Shift, false)).Should().BeTrue();
        InputSourcePath.Format(s.Current("jump_key")).Should().Be("key:ctrl");
        s.Feed(Rig.KeyEvent(Key.Ctrl, false));

        // The filter refuses the modifiers-only chord: the released modifier is let go, and the capture goes on.
        s.Rebinding.StartCapture("fire_key", new CaptureOptions
        {
            AllowChords = true, ConflictPolicy = RebindConflictPolicy.Allow,
            Filter = source => source.Kind != SourceKind.Composite || source.Parts[^1].Kind != SourceKind.Key || source.Parts[^1].Key is not (Key.Ctrl or Key.Shift or Key.Alt),
        });
        s.Feed(Rig.KeyEvent(Key.Ctrl, true));
        s.Feed(Rig.KeyEvent(Key.Shift, true));
        s.Feed(Rig.KeyEvent(Key.Shift, false)).Should().BeTrue();
        s.Rebinding.IsCapturing.Should().BeTrue("the chord was refused");
        s.Feed(Rig.KeyEvent(Key.G, true)).Should().BeTrue();
        InputSourcePath.Format(s.Current("fire_key")).Should().Be("key:ctrl + key:g", "Shift was let go");
    }

    [Fact]
    public void Capture_ExcludedKeysAndButtons_AreSwallowed_AndCaptureGoesOn()
    {
        using var s = new Setup();
        s.Rebinding.StartCapture("jump_key", new CaptureOptions { ExcludedKeys = new[] { Key.Tab }, ExcludedJoyButtons = new[] { JoyButton.Start } });
        s.Feed(Rig.KeyEvent(Key.Tab, true)).Should().BeTrue("taken, so the menu does not also act on it");
        s.Feed(new InputEventJoypadButton { ButtonIndex = JoyButton.Start, Pressed = true }).Should().BeTrue();
        s.Rebinding.IsCapturing.Should().BeTrue();
        s.Results.Should().BeEmpty();
        s.Feed(new InputEventJoypadButton { ButtonIndex = JoyButton.X, Pressed = true }).Should().BeTrue();
        s.Current("jump_key").JoyButton.Should().Be(JoyButton.X);

        s.Rebinding.StartCapture("fire_key", new CaptureOptions { ExcludedKeys = null, ExcludedJoyButtons = null });
        s.Feed(Rig.KeyEvent(Key.Tab, true)).Should().BeTrue("no exclusions at all");
        s.Current("fire_key").Key.Should().Be(Key.Tab);
    }

    [Fact]
    public void Capture_TimeoutZero_WaitsForever_AndATimeoutIsCountedInTicks()
    {
        using var s = new Setup();
        s.Rebinding.StartCapture("jump_key", new CaptureOptions { TimeoutSeconds = 0 });
        s.Host.Tick(1000.0);
        s.Rebinding.IsCapturing.Should().BeTrue();

        s.Rebinding.StartCapture("jump_key", new CaptureOptions { TimeoutSeconds = 0.5 });
        s.Host.Tick(0.25);
        s.Host.Tick(0.2);
        s.Rebinding.IsCapturing.Should().BeTrue();
        s.Host.Tick(0.05);
        s.Rebinding.IsCapturing.Should().BeFalse("half a second of ticks");
        s.Rebinding.LastCaptureTimedOut.Should().BeTrue();

        s.Rebinding.StartCapture("jump_key").Should().BeTrue();
        s.Rebinding.LastCaptureTimedOut.Should().BeFalse("a new capture starts afresh");
        s.Rebinding.ForceCancelCapture();
        s.Rebinding.LastCaptureTimedOut.Should().BeFalse("a cancel is no timeout");
    }

    [Fact]
    public void Capture_ACapturedPress_ReachesNoAction_AndItsReleaseIsHarmless()
    {
        using var s = new Setup();
        var started = 0;
        s.User.On(s.Fire, ActionEvents.Started, _ => started++);
        s.Rebinding.StartCapture("jump_key");
        s.Feed(Rig.KeyEvent(Key.F, true)).Should().BeTrue();
        s.Host.Tick(Rig.Dt);
        s.User.IsTriggered(s.Fire).Should().BeFalse("the captured F does not reach fire");
        s.User.IsTriggered(s.Jump).Should().BeFalse();
        s.Feed(Rig.KeyEvent(Key.F, false));
        s.Host.Tick(Rig.Dt);
        started.Should().Be(0);
    }

    // ------------------------------------------------------------------
    //  Registered contexts
    // ------------------------------------------------------------------

    [Fact]
    public void RegisteredContexts_AreListedOnce_AndUnregisteringAnActiveOneKeepsIt()
    {
        using var s = new Setup();
        var menu = Make.Context("menu");
        menu.Add(Make.Action("confirm"), InputSource.ForKey(Key.Enter)).Rebindable("confirm_key");
        s.Rebinding.RegisterContext(menu);
        s.Rebinding.RegisterContext(menu);
        s.Rebinding.RegisterContext(s.Game);   // already active
        s.Rebinding.GetKnownContexts().Should().Equal(s.Game, menu);
        s.Rebinding.GetSlot("confirm_key").Should().NotBeNull();
        s.Rebinding.Rebind("confirm_key", InputSource.ForKey(Key.KpEnter)).Applied.Should().BeTrue("an inactive registered context can be rebound");

        s.Rebinding.UnregisterContext(menu);
        s.Rebinding.UnregisterContext(menu);   // not registered any more: nothing happens
        s.Rebinding.GetKnownContexts().Should().Equal(s.Game);
        s.Rebinding.GetSlot("confirm_key").Should().BeNull();
        s.User.Profiles.Current.HasOverride("confirm_key").Should().BeTrue("its rebind is kept for when it comes back");

        s.Rebinding.UnregisterContext(s.Game);
        s.Rebinding.GetKnownContexts().Should().Equal(new[] { s.Game }, "an active context is listed whether registered or not");
    }

    // ------------------------------------------------------------------
    //  Sessions and profile changes
    // ------------------------------------------------------------------

    [Fact]
    public void ASession_OutlivesTheSameProfileSetAgain_AndAFailedLoad_ButNotASuccessfulOne()
    {
        using var s = new Setup();
        var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gei-session-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(folder);
        try
        {
            var session = s.Rebinding.BeginSession();
            s.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J));
            s.User.Profiles.Current = s.User.Profiles.Current;
            session.IsOpen.Should().BeTrue("the same profile again is no replacement");

            s.User.Profiles.Load(System.IO.Path.Combine(folder, "none.json").Replace('\\', '/')).Should().Be(ProfileLoadStatus.Missing);
            session.IsOpen.Should().BeTrue("a load that failed kept the profile");
            session.UndoCount.Should().Be(1);
            s.Rebinding.begin_session(null).Should().BeNull("one session at a time, in GDScript too");

            var file = System.IO.Path.Combine(folder, "p.json");
            System.IO.File.WriteAllText(file, """{ "format": 1 }""");
            s.User.Profiles.Load(file.Replace('\\', '/')).Should().Be(ProfileLoadStatus.Loaded);
            session.IsOpen.Should().BeFalse("a loaded profile replaced the one it covered");
            session.Cancel().Should().BeFalse();
            s.Current("jump_key").Key.Should().Be(Key.Space, "what the load brought stays: the ended session puts nothing back");
            s.Rebinding.begin_session(null).Should().NotBeNull();
        }
        finally { System.IO.Directory.Delete(folder, true); }
    }

    // ------------------------------------------------------------------
    //  GDScript forms
    // ------------------------------------------------------------------

    [Fact]
    public void GDScript_Rebind_TakesASourceAPathOrNull_AndRefusesAnythingElse()
    {
        using var s = new Setup();
        var r = s.Rebinding;
        var byPath = r.ScriptDictionary("rebind", "jump_key", "key:j", (int)RebindConflictPolicy.Allow, (int)ConflictScope.SameContext);
        byPath["applied"].AsBool().Should().BeTrue();
        byPath["id"].AsString().Should().Be("jump_key");
        byPath["source"].As<InputSource>().Key.Should().Be(Key.J);
        byPath["previous_source"].As<InputSource>().Key.Should().Be(Key.Space);
        byPath["failure_reason"].AsString().Should().BeEmpty();
        byPath["conflicts"].AsGodotArray().Should().BeEmpty();
        byPath["changed_slots"].AsStringArray().Should().BeEmpty();

        var byResource = r.ScriptDictionary("rebind", "jump_key", InputSource.ForKey(Key.F), (int)RebindConflictPolicy.Swap, (int)ConflictScope.SameContext);
        byResource["changed_slots"].AsStringArray().Should().Equal("fire_key");
        var conflict = byResource["conflicts"].AsGodotArray()[0].AsGodotDictionary();
        conflict["rebind_id"].AsString().Should().Be("fire_key");
        conflict["context"].As<EnhancedInputMappingContext>().Should().BeSameAs(s.Game);
        conflict["binding"].As<ActionBinding>().Should().BeSameAs(s.FireKey);

        var cleared = r.ScriptDictionary("rebind", "jump_key", default, 0, 0);
        cleared["applied"].AsBool().Should().BeTrue();
        s.Current("jump_key").Should().BeNull("null clears the slot");

        int before = s.Results.Count;
        r.ScriptDictionary("rebind", "jump_key", "not a path at all", 0, 0).Should().BeNull();
        r.ScriptDictionary("rebind", "jump_key", 42, 0, 0).Should().BeNull();
        r.ScriptDictionary("rebind", "jump_key", new RefCounted(), 0, 0).Should().BeNull("an object that is no source");
        r.ScriptDictionary("rebind", "jump_key", "key:k", 99, 0).Should().BeNull("no such policy");
        r.ScriptDictionary("rebind", "jump_key", "key:k", 0, -1).Should().BeNull("no such scope");
        s.Results.Should().HaveCount(before, "a refused call never reaches the rebind");
        s.Current("jump_key").Should().BeNull();

        var unknown = r.ScriptDictionary("rebind", "nope", "key:k", 0, 0);
        unknown["applied"].AsBool().Should().BeFalse();
        unknown["failure_reason"].AsString().Should().Contain("nope");
        unknown["previous_source"].Obj.Should().BeNull();
    }

    [Fact]
    public void GDScript_PartsClearResetAndSlots()
    {
        using var s = new Setup();
        var r = s.Rebinding;
        r.ScriptDictionary("rebind_part", "move_keys", 1, "key:down", 0, 0)["applied"].AsBool().Should().BeTrue();
        s.Current("move_keys").DownKey.Should().Be(Key.Down);
        r.ScriptDictionary("rebind_part", "move_keys", 7, "key:down", 0, 0)["failure_reason"].AsString().Should().Be("slot 'move_keys' has no part 7");
        r.ScriptDictionary("rebind_part", "move_keys", 1, "key:up", 5, 0).Should().BeNull();
        r.ScriptDictionary("rebind_part", "move_keys", 1, Variant.From(1.5f), 0, 0).Should().BeNull();

        var slot = r.ScriptDictionary("get_slot", "move_keys");
        slot["id"].AsString().Should().Be("move_keys");
        slot["display_name"].AsString().Should().Be("move");
        slot["category"].AsString().Should().BeEmpty();
        slot["action"].As<EnhancedInputAction>().Should().BeSameAs(s.Move);
        slot["is_overridden"].AsBool().Should().BeTrue();
        slot["default_source"].As<InputSource>().DownKey.Should().Be(Key.S);
        slot["current_source"].As<InputSource>().DownKey.Should().Be(Key.Down);
        r.ScriptDictionary("get_slot", "nope").Should().BeNull();
        r.ScriptArray<Godot.Collections.Dictionary>("get_slots").Select(d => d["id"].AsString()).Should().Equal("jump_key", "fire_key", "move_keys");

        r.ScriptDictionary("clear", "fire_key")["applied"].AsBool().Should().BeTrue();
        r.ScriptDictionary("get_slot", "fire_key")["current_source"].Obj.Should().BeNull();
        r.ScriptDictionary("clear", "nope")["applied"].AsBool().Should().BeFalse();
        r.reset("fire_key").Should().BeTrue();
        r.reset("fire_key").Should().BeFalse("nothing left to reset");
        r.reset_all().Should().BeTrue();
        r.ScriptDictionary("get_slot", "move_keys")["is_overridden"].AsBool().Should().BeFalse();
    }

    [Fact]
    public void GDScript_FindConflicts_ValidatesItsSourceAndScope()
    {
        using var s = new Setup();
        var r = s.Rebinding;
        var found = r.ScriptArray<Godot.Collections.Dictionary>("find_conflicts", "jump_key", "key:escape", (int)ConflictScope.SameContext);
        found.Should().ContainSingle();
        found[0]["rebind_id"].AsString().Should().BeEmpty("a fixed binding has no rebind id");
        found[0]["source"].As<InputSource>().Key.Should().Be(Key.Escape);
        r.ScriptArray<Godot.Collections.Dictionary>("find_conflicts", "jump_key", "key:escape", 7).Should().BeEmpty("no such scope");
        r.ScriptArray<Godot.Collections.Dictionary>("find_conflicts", "jump_key", default, 0).Should().BeEmpty("no source");
        r.ScriptArray<Godot.Collections.Dictionary>("find_conflicts", "jump_key", "%%%", 0).Should().BeEmpty("not a path");
        r.ScriptArray<Godot.Collections.Dictionary>("find_conflicts", "jump_key", 3, 0).Should().BeEmpty("not a source");
    }

    [Fact]
    public void GDScript_ContextsAreFoundByResourceOrName()
    {
        using var s = new Setup();
        var r = s.Rebinding;
        var menu = Make.Context("menu");
        menu.Add(Make.Action("confirm"), InputSource.ForKey(Key.Enter)).Rebindable("confirm_key");
        r.ScriptCall<bool>("register_context", menu).Should().BeTrue();
        r.ScriptArray<EnhancedInputMappingContext>("get_known_contexts").Should().Equal(s.Game, menu);
        r.ScriptCall<bool>("unregister_context", menu).Should().BeTrue();
        r.ScriptArray<EnhancedInputMappingContext>("get_known_contexts").Should().Equal(s.Game);
        r.ScriptCall<bool>("register_context", "menu").Should().BeFalse("a name the user does not know");
        r.ScriptCall<bool>("register_context", new RefCounted()).Should().BeFalse("an object that is no context");
        r.ScriptCall<bool>("register_context", default(Variant)).Should().BeFalse();
        r.ScriptCall<bool>("unregister_context", 12).Should().BeFalse();

        ResolvedSource(s.User.Layouts.ScriptDictionary("resolve", "game", s.JumpKey)).Key.Should().Be(Key.Space);
        ResolvedSource(s.User.Layouts.ScriptDictionary("resolve", s.Game, s.JumpKey)).Key.Should().Be(Key.Space);
        ResolvedSource(s.User.Layouts.ScriptDictionary("resolve", s.Game, default(Variant))).Should().BeNull();
        ResolvedSource(s.User.Layouts.ScriptDictionary("resolve", "nowhere", s.JumpKey)).Should().BeNull();
    }

    [Fact]
    public void GDScript_Capture_ReadsItsOptionsFromADictionary()
    {
        using var s = new Setup();
        var r = s.Rebinding;
        r.get_current_capture().Should().BeNull();
        r.ScriptCall<RebindCapture>("begin_capture", "nope", default(Variant), -1).Should().BeNull();

        var options = new Godot.Collections.Dictionary { ["keyboard"] = false, ["mouse"] = false, ["any_joypad"] = false, ["axis_threshold"] = 0.9 };
        r.ScriptCall<RebindCapture>("begin_capture", "jump_key", options, -1).Should().NotBeNull();
        r.get_current_capture().get_id().Should().Be("jump_key");
        s.Feed(Rig.KeyEvent(Key.K, true)).Should().BeFalse("the keyboard is off");
        s.Feed(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true }).Should().BeFalse("the mouse is off");
        s.Feed(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = 0.8f, Device = 1 }).Should().BeFalse("under the 0.9 threshold");
        s.Feed(new InputEventJoypadMotion { Axis = JoyAxis.LeftX, AxisValue = -0.95f, Device = 1 }).Should().BeTrue();
        var bound = s.Current("jump_key");
        (bound.JoyAxis, bound.AxisRange, bound.Device).Should().Be((JoyAxis.LeftX, JoyAxisRange.Negative, 1));

        var part = r.ScriptCall<RebindCapture>("begin_capture", "move_keys", default(Variant), 2);
        part.Should().NotBeNull();
        r.get_current_capture().get_part().Should().Be(2);
        r.force_cancel_capture().Should().BeTrue();
        r.get_current_capture().Should().BeNull();
        part.get_status().Should().NotBe(RebindCaptureStatus.TimedOut);
    }

    [Fact]
    public void GDScript_OnAClosedUser_ChangesReportAndReturnNeutral()
    {
        using var s = new Setup();
        var r = s.Rebinding;
        s.User.Close();
        r.ScriptDictionary("rebind", "jump_key", "key:j", 0, 0).Should().BeNull();
        r.ScriptDictionary("rebind_part", "move_keys", 0, "key:j", 0, 0).Should().BeNull();
        r.ScriptDictionary("clear", "jump_key").Should().BeNull();
        r.reset("jump_key").Should().BeFalse();
        r.reset_all().Should().BeFalse();
        r.ScriptCall<bool>("register_context", s.Game).Should().BeFalse();
        r.ScriptCall<RebindCapture>("begin_capture", "jump_key", default(Variant), -1).Should().BeNull();
        r.force_cancel_capture().Should().BeFalse();
        r.begin_session(null).Should().BeNull();
        r.ScriptArray<Godot.Collections.Dictionary>("get_slots").Should().BeEmpty();
        r.ScriptDictionary("get_slot", "jump_key").Should().BeNull();
        r.ScriptArray<EnhancedInputMappingContext>("get_known_contexts").Should().BeEmpty();
        r.get_current_capture().Should().BeNull();
        ResolvedSource(s.User.Layouts.ScriptDictionary("resolve", "game", s.JumpKey)).Should().BeNull("a closed user knows no context by that name");
        ResolvedSource(s.User.Layouts.ScriptDictionary("resolve", s.Game, s.JumpKey)).Should().BeSameAs(s.JumpKey.Source, "the binding's own source, as in C#");
        s.User.Layouts.Resolve(s.Game, s.JumpKey).Source.Should().BeSameAs(s.JumpKey.Source, "C#: the binding's own source");
        Assert.Throws<ObjectDisposedException>(() => r.RebindCompleted += _ => { });
    }

    private static InputSource ResolvedSource(Godot.Collections.Dictionary resolved) => resolved?["source"].As<InputSource>();
}
