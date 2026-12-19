using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Players;

/// <summary>
/// TCH-3 … TCH-6, edges: a control's edges, a finger lifted outside, fingers that are not followed, a stick's travel and its
/// one finger, a zone's second finger, the user changed or the app losing focus while pressed (cut off, never released),
/// the safe area shrinking a control, and touch layouts: bad JSON, the size scale, files, and dragging in edit mode.
/// </summary>
[Collection("Godot")]
public class TouchCoverageTests(EngineFixture fixture)
{
    private T Place<T>(T control, UserRig rig, Vector2 position, Vector2 size) where T : TouchControl
    {
        control.User = rig?.User;
        control.KeepInSafeArea = false;
        control.Position = position;
        control.Size = size;
        fixture.Tree.Root.AddChild(control);
        return control;
    }

    private static void Free(Node node)
    {
        node.GetParent()?.RemoveChild(node);
        node.Free();
    }

    private static InputEventScreenTouch Touch(int finger, float x, float y, bool pressed = true)
        => new() { Index = finger, Position = new Vector2(x, y), Pressed = pressed };

    private static InputEventScreenDrag Drag(int finger, float x, float y, float dx = 0, float dy = 0)
        => new() { Index = finger, Position = new Vector2(x, y), Relative = new Vector2(dx, dy) };

    private static float Raw(UserRig rig, string name) => rig.User.Diagnostics.ReadRaw(SourceKey.ForVirtual(name)).X;

    // ------------------------------------------------------------------
    //  Buttons
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(100f, 100f, true)]      // the top-left corner is inside
    [InlineData(199.5f, 199.5f, true)]
    [InlineData(200f, 150f, false)]     // the right edge is outside
    [InlineData(150f, 200f, false)]     // the bottom edge is outside
    [InlineData(99.5f, 150f, false)]
    public void Button_TakesFingersInsideItsRect(float x, float y, bool inside)
    {
        using var rig = new UserRig();
        var button = Place(new VirtualButton { ControlName = "b" }, rig, new Vector2(100, 100), new Vector2(100, 100));
        try
        {
            button.HandlePointerEvent(Touch(0, x, y)).Should().Be(inside);
            button.IsPressed.Should().Be(inside);
        }
        finally { Free(button); }
    }

    [Fact]
    public void Button_AFingerLiftedOutside_IsStillARelease()
    {
        var jump = Make.Action("jump");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(jump, InputSource.ForVirtual("touch_jump"))));
        var ends = new List<(ActionEvents, InputEndReason?)>();
        rig.User.On(jump, ActionEvents.Completed | ActionEvents.Canceled, e => ends.Add((e.Event, e.EndReason)));
        var button = Place(new VirtualButton { ControlName = "touch_jump" }, rig, Vector2.Zero, new Vector2(100, 100));
        try
        {
            button.HandlePointerEvent(Touch(0, 50, 50));
            rig.Tick();
            button.HandlePointerEvent(Drag(0, 400, 400)).Should().BeTrue("the finger is followed wherever it goes");
            button.IsPressed.Should().BeTrue("a button stays pressed while its finger is down, even off it");
            button.HandlePointerEvent(Touch(0, 400, 400, pressed: false)).Should().BeTrue();
            rig.Tick();
            button.IsPressed.Should().BeFalse();
            ends.Should().Equal((ActionEvents.Completed, InputEndReason.Released));
        }
        finally { Free(button); }
    }

    [Fact]
    public void AFingerThatStartedOutside_IsNeverFollowed()
    {
        using var rig = new UserRig();
        var button = Place(new VirtualButton { ControlName = "b" }, rig, Vector2.Zero, new Vector2(100, 100));
        try
        {
            button.HandlePointerEvent(Touch(3, 300, 300)).Should().BeFalse();
            button.HandlePointerEvent(Drag(3, 50, 50)).Should().BeFalse("dragged in: still not this control's");
            button.HandlePointerEvent(Touch(3, 50, 50, pressed: false)).Should().BeFalse("lifted inside: still not this control's");
            button.HandlePointerEvent(new InputEventScreenTouch { Index = 3, Canceled = true }).Should().BeFalse("canceled: not this control's either");
            button.IsPressed.Should().BeFalse();
            Raw(rig, "b").Should().Be(0f);
        }
        finally { Free(button); }
    }

    [Fact]
    public void APressStartedByTheSameFingerTwice_IsOnePress()
    {
        using var rig = new UserRig();
        var button = Place(new VirtualButton { ControlName = "b" }, rig, Vector2.Zero, new Vector2(100, 100));
        try
        {
            button.HandlePointerEvent(Touch(0, 50, 50)).Should().BeTrue();
            button.HandlePointerEvent(Touch(0, 60, 60)).Should().BeTrue("a repeated down of a followed finger is used, not taken twice");
            button.HandlePointerEvent(Touch(0, 60, 60, pressed: false));
            button.IsPressed.Should().BeFalse("one lift ends it");
            rig.Tick();
            Raw(rig, "b").Should().Be(0f);
        }
        finally { Free(button); }
    }

    // ------------------------------------------------------------------
    //  Sticks and zones
    // ------------------------------------------------------------------

    [Fact]
    public void Joystick_WritesAtOnce_FromTheMiddle_AndClampsDiagonals()
    {
        using var rig = new UserRig();
        var stick = Place(new VirtualJoystick { Radius = 50 }, rig, Vector2.Zero, new Vector2(200, 200));
        try
        {
            stick.HandlePointerEvent(Touch(0, 125, 100));
            stick.Value.Should().Be(new Vector2(0.5f, 0f), "a fixed stick measures from its middle at once");
            stick.HandlePointerEvent(Drag(0, 200, 200));
            stick.Value.Length().Should().BeApproximately(1f, 1e-5f, "beyond the radius: full travel");
            stick.Value.X.Should().BeApproximately(stick.Value.Y, 1e-5f, "in the finger's direction");
            stick.HandlePointerEvent(Drag(0, 150, 100));
            stick.Value.Should().Be(new Vector2(1f, 0f), "exactly the radius is full travel");
        }
        finally { Free(stick); }
    }

    [Fact]
    public void Joystick_OnlyItsOwnFingerMovesOrReleasesIt_ThenAnotherCanTakeIt()
    {
        var move = Make.Action("move", ActionValueKind.Axis2D);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(move, InputSource.ForVirtual("touch_move"))));
        var stick = Place(new VirtualJoystick { Radius = 50 }, rig, Vector2.Zero, new Vector2(200, 200));
        try
        {
            stick.HandlePointerEvent(Touch(0, 100, 100)).Should().BeTrue();
            stick.HandlePointerEvent(Touch(1, 150, 100)).Should().BeFalse("one finger at a time");
            stick.HandlePointerEvent(Drag(1, 150, 150)).Should().BeFalse();
            stick.HandlePointerEvent(Drag(0, 100, 50));
            stick.HandlePointerEvent(Touch(1, 150, 150, pressed: false)).Should().BeFalse("the other finger lifted: not followed");
            rig.Tick();
            rig.User.Read(move).AsVector2().Should().Be(new Vector2(0, -1));

            stick.HandlePointerEvent(Touch(0, 100, 50, pressed: false));
            rig.Tick();
            rig.User.Read(move).AsVector2().Should().Be(Vector2.Zero);
            stick.HandlePointerEvent(Touch(1, 100, 150)).Should().BeTrue("free again");
            rig.Tick();
            rig.User.Read(move).AsVector2().Should().Be(new Vector2(0, 1));
        }
        finally { Free(stick); }
    }

    [Fact]
    public void Joystick_DrivenByTheMouse_WhileTheButtonIsDown()
    {
        using var rig = new UserRig();
        var stick = Place(new VirtualJoystick { Radius = 50 }, rig, Vector2.Zero, new Vector2(200, 200));
        try
        {
            stick.HandlePointerEvent(new InputEventMouseMotion { Position = new Vector2(150, 100) }).Should().BeFalse("not pressed: not followed");
            stick.HandlePointerEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = new Vector2(100, 100) }).Should().BeFalse("only the left button");
            stick.HandlePointerEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(100, 100) }).Should().BeTrue();
            stick.HandlePointerEvent(new InputEventMouseMotion { Position = new Vector2(75, 100) }).Should().BeTrue();
            stick.Value.Should().Be(new Vector2(-0.5f, 0f));
            stick.HandlePointerEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = new Vector2(75, 100) }).Should().BeTrue();
            stick.Value.Should().Be(Vector2.Zero);
        }
        finally { Free(stick); }
    }

    [Fact]
    public void Zone_FollowsOneFinger_AndLetsGoOfItsPressedControl()
    {
        var look = Make.Action("look", ActionValueKind.Axis2D);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(look, InputSource.ForVirtual("touch_look"))));
        var zone = Place(new TouchZone { Sensitivity = 2f, PressedControlName = "touching" }, rig, Vector2.Zero, new Vector2(400, 400));
        try
        {
            zone.HandlePointerEvent(Touch(0, 100, 100)).Should().BeTrue();
            zone.HandlePointerEvent(Touch(1, 200, 200)).Should().BeFalse("the zone follows one finger");
            zone.HandlePointerEvent(Drag(1, 210, 200, 10, 0)).Should().BeFalse();
            zone.HandlePointerEvent(Drag(0, 103, 100, 3, 0));
            rig.Tick();
            rig.User.Read(look).AsVector2().Should().Be(new Vector2(6, 0), "only the zone's finger moves the look, times the sensitivity");
            Raw(rig, "touching").Should().Be(1f);

            zone.HandlePointerEvent(Touch(0, 103, 100, pressed: false));
            rig.Tick();
            Raw(rig, "touching").Should().Be(0f, "let go with the finger");
        }
        finally { Free(zone); }
    }

    [Fact]
    public void Zone_RenamedWhileDragged_KeepsMovingTheNameItBeganWith()
    {
        var look = Make.Action("look", ActionValueKind.Axis2D);
        var other = Make.Action("other", ActionValueKind.Axis2D);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(look, InputSource.ForVirtual("touch_look")), Make.Bind(other, InputSource.ForVirtual("touch_other"))));
        var zone = Place(new TouchZone(), rig, Vector2.Zero, new Vector2(400, 400));
        try
        {
            zone.HandlePointerEvent(Touch(0, 100, 100)).Should().BeTrue();
            zone.ControlName = "touch_other";
            zone.HandlePointerEvent(Drag(0, 103, 100, 3, 0));
            rig.Tick();
            rig.User.Read(look).AsVector2().Should().Be(new Vector2(3, 0), "the drag writes the name it began with, as the cut-off cancels");
            rig.User.Read(other).AsVector2().Should().Be(Vector2.Zero);

            zone.HandlePointerEvent(Touch(0, 103, 100, pressed: false));
            zone.HandlePointerEvent(Touch(0, 100, 100)).Should().BeTrue();
            zone.HandlePointerEvent(Drag(0, 104, 100, 4, 0));
            rig.Tick();
            rig.User.Read(other).AsVector2().Should().Be(new Vector2(4, 0), "the next drag writes the new name");
        }
        finally { Free(zone); }
    }

    // ------------------------------------------------------------------
    //  Cut off, never released
    // ------------------------------------------------------------------

    [Fact]
    public void ChangingTheUserWhilePressed_CutsTheOldUserOff()
    {
        var jump = Make.Action("jump");
        using var first = new UserRig().Add(Make.Context("C", Make.Bind(jump, InputSource.ForVirtual("touch_jump"))));
        using var second = new UserRig().Add(Make.Context("C", Make.Bind(jump, InputSource.ForVirtual("touch_jump"))));
        var ends = new List<(ActionEvents, InputEndReason?)>();
        first.User.On(jump, ActionEvents.Completed | ActionEvents.Canceled, e => ends.Add((e.Event, e.EndReason)));
        var button = Place(new VirtualButton { ControlName = "touch_jump" }, first, Vector2.Zero, new Vector2(100, 100));
        try
        {
            button.HandlePointerEvent(Touch(0, 50, 50));
            first.Tick();
            first.User.IsTriggered(jump).Should().BeTrue();

            button.User = second.User;
            button.IsPressed.Should().BeFalse("the press ended with the change");
            first.Tick();
            ends.Should().Equal((ActionEvents.Canceled, InputEndReason.DeviceReassigned));

            button.HandlePointerEvent(Touch(0, 50, 50, pressed: false)).Should().BeFalse("that finger is no longer followed");
            second.Tick();
            second.User.Read(jump).AsBool().Should().BeFalse("the new user got nothing from the old press");

            button.HandlePointerEvent(Touch(0, 50, 50));
            second.Tick();
            second.User.IsTriggered(jump).Should().BeTrue("a new press writes to the new user");

            button.User = second.User;
            button.IsPressed.Should().BeTrue("setting the same user changes nothing");
        }
        finally { Free(button); }
    }

    [Theory]
    [InlineData((int)Node.NotificationApplicationFocusOut, InputEndReason.FocusLost)]
    [InlineData((int)Node.NotificationWMWindowFocusOut, InputEndReason.FocusLost)]
    [InlineData((int)Node.NotificationApplicationPaused, InputEndReason.ApplicationSuspended)]
    public void LosingFocusOrSuspending_CutsTheControlOff(int notification, InputEndReason reason)
    {
        var jump = Make.Action("jump");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(jump, InputSource.ForVirtual("touch_jump"))));
        var ends = new List<(ActionEvents, InputEndReason?)>();
        rig.User.On(jump, ActionEvents.Completed | ActionEvents.Canceled, e => ends.Add((e.Event, e.EndReason)));
        var button = Place(new VirtualButton { ControlName = "touch_jump" }, rig, Vector2.Zero, new Vector2(100, 100));
        try
        {
            button.HandlePointerEvent(Touch(0, 50, 50));
            rig.Tick();
            button._Notification(notification);
            button.IsPressed.Should().BeFalse();
            rig.Tick();
            ends.Should().Equal((ActionEvents.Canceled, reason));
            button._Notification(notification);
            rig.Tick();
            ends.Should().HaveCount(1, "nothing pressed: nothing more to cut off");
        }
        finally { Free(button); }
    }

    [Fact]
    public void ReleaseAll_IsARelease()
    {
        var jump = Make.Action("jump");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(jump, InputSource.ForVirtual("touch_jump"))));
        var ends = new List<(ActionEvents, InputEndReason?)>();
        rig.User.On(jump, ActionEvents.Completed | ActionEvents.Canceled, e => ends.Add((e.Event, e.EndReason)));
        var button = Place(new VirtualButton { ControlName = "touch_jump" }, rig, Vector2.Zero, new Vector2(100, 100));
        try
        {
            button.HandlePointerEvent(Touch(0, 50, 50));
            button.HandlePointerEvent(Touch(1, 60, 60));
            rig.Tick();
            button.ReleaseAll();
            button.IsPressed.Should().BeFalse();
            rig.Tick();
            ends.Should().Equal((ActionEvents.Completed, InputEndReason.Released));
            button.ReleaseAll();   // nothing held: nothing happens
            rig.Tick();
            ends.Should().HaveCount(1);
        }
        finally { Free(button); }
    }

    [Fact]
    public void AControlWithoutAUser_FollowsFingers_AndWritesNothing()
    {
        var button = Place(new VirtualButton { ControlName = "b" }, null, Vector2.Zero, new Vector2(100, 100));
        try
        {
            button.TargetUser.Should().BeNull();
            button.HandlePointerEvent(Touch(0, 50, 50)).Should().BeTrue();
            button.IsPressed.Should().BeTrue();
            button.HandlePointerEvent(Touch(0, 50, 50, pressed: false)).Should().BeTrue();
            button.IsPressed.Should().BeFalse();
        }
        finally { Free(button); }
    }

    // ------------------------------------------------------------------
    //  The safe area
    // ------------------------------------------------------------------

    [Fact]
    public void SafeArea_ShrinksAControlLargerThanIt_AndLeavesOneInsideAlone()
    {
        var big = Place(new VirtualButton(), null, new Vector2(10, 10), new Vector2(500, 300));
        var inside = Place(new VirtualButton(), null, new Vector2(100, 100), new Vector2(80, 80));
        try
        {
            big.SafeAreaOverride = new Rect2(20, 40, 200, 100);
            big.GetSafeArea().Should().Be(new Rect2(20, 40, 200, 100));
            big.FitToSafeArea();
            big.GlobalPosition.Should().Be(new Vector2(20, 40));
            big.Size.Should().Be(new Vector2(200, 100));

            inside.SafeAreaOverride = new Rect2(0, 0, 600, 400);
            inside.FitToSafeArea();
            inside.GlobalPosition.Should().Be(new Vector2(100, 100));
            inside.Size.Should().Be(new Vector2(80, 80));

            inside.SafeAreaOverride = new Rect2(0, 0, 0, 0);
            inside.FitToSafeArea();
            inside.GlobalPosition.Should().Be(new Vector2(100, 100), "an empty safe area moves nothing");
        }
        finally { Free(big); Free(inside); }
    }

    // ------------------------------------------------------------------
    //  Layouts
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("[1, 2]")]
    [InlineData("42")]
    public void Layout_FromTextThatIsNoLayout_IsNull(string text) => TouchLayout.FromJson(text).Should().BeNull();

    [Theory]
    [InlineData("{\"scale\": 1, \"scale\": 2}")]
    [InlineData("{\"rects\": {\"a\": [0, 0, 1, 1], \"a\": [0, 0, 1, 1]}}")]
    public void Layout_FromTextThatRepeatsAKey_IsNull_NotThrown(string text)
    {
        TouchLayout layout = null;
        var act = () => layout = TouchLayout.FromJson(text);
        act.Should().NotThrow("a hand-edited layout file is damaged, not a crash");
        layout.Should().BeNull();
    }

    [Fact]
    public void Layout_ReadsWhatItCan_AndKeepsDefaultsForTheRest()
    {
        var layout = TouchLayout.FromJson("{\"format\": 1, \"scale\": \"big\", \"rects\": {\"a\": [0.1, 0.2, 0.3, 0.4], \"short\": [1, 2, 3], \"word\": \"x\", \"text\": [0.1, \"a\", 0.2, 0.2], \"gap\": [0.5, 0.5, null, 0.1]}}");
        layout.Should().NotBeNull();
        layout.Scale.Should().Be(1f, "a scale that is no number is ignored");
        layout.Opacity.Should().Be(1f, "missing: the default");
        layout.Rects.Keys.Should().Equal("a");
        layout.Rects["a"].Should().Be(new Rect2(0.1f, 0.2f, 0.3f, 0.4f));
    }

    [Fact]
    public void Layout_SavesAndLoadsAFile()
    {
        var path = $"user://gei_tests/touch_layout_{Guid.NewGuid():N}.json";
        var layout = new TouchLayout { Scale = 1.5f, Opacity = 0.75f };
        layout.Rects["Stick"] = new Rect2(0.05f, 0.6f, 0.25f, 0.35f);
        try
        {
            layout.SaveJson(path).Should().Be(Error.Ok);
            var back = TouchLayout.LoadJson(path);
            back.Should().NotBeNull();
            back.Scale.Should().Be(1.5f);
            back.Opacity.Should().Be(0.75f);
            back.Rects["Stick"].Should().Be(layout.Rects["Stick"]);
        }
        finally { DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path)); }
        TouchLayout.LoadJson("user://gei_tests/no_such_layout.json").Should().BeNull();
    }

    [Fact]
    public void Layout_TheScaleGrowsControlsAroundTheirCentre_AndCaptureUndoesIt()
    {
        var root = new TouchLayoutRoot { Size = new Vector2(1000, 500) };
        var stick = new VirtualJoystick { Name = "Stick", KeepInSafeArea = false };
        var untouched = new VirtualButton { Name = "NotInLayout", KeepInSafeArea = false, Position = new Vector2(5, 5), Size = new Vector2(10, 10) };
        root.AddChild(stick);
        root.AddChild(untouched);
        root.AddChild(new Node { Name = "NotAControl" });
        fixture.Tree.Root.AddChild(root);
        try
        {
            root.Controls().Should().Equal(stick, untouched);
            var layout = new TouchLayout { Scale = 2f, Opacity = 0.4f };
            layout.Rects["Stick"] = new Rect2(0.1f, 0.2f, 0.2f, 0.2f);   // 200 × 100 px, centred at (200, 150)
            root.Layout = layout;
            root.Apply();
            stick.Size.DistanceTo(new Vector2(400, 200)).Should().BeLessThan(1e-3f);
            stick.Position.DistanceTo(new Vector2(0, 50)).Should().BeLessThan(1e-3f, "grown around its centre");
            untouched.Position.Should().Be(new Vector2(5, 5), "a control the layout does not name stays where it is");
            untouched.Modulate.A.Should().BeApproximately(0.4f, 1e-5f, "but takes the opacity");

            var captured = root.Capture();
            captured.Rects["Stick"].Position.DistanceTo(new Vector2(0.1f, 0.2f)).Should().BeLessThan(1e-5f);
            captured.Rects["Stick"].Size.DistanceTo(new Vector2(0.2f, 0.2f)).Should().BeLessThan(1e-5f, "the scale is taken out again");
            captured.Rects.Should().ContainKey("NotInLayout", "capture records every control");
        }
        finally { Free(root); }
    }

    [Fact]
    public void Layout_OutOfTheTree_WithNoSize_PlacesAndCapturesNothing_WithoutAnEngineError()
    {
        // A root with no size of its own measures the viewport, which it has only in the tree. Out of it (built in code,
        // before it is added), apply and capture have no area: they leave the controls and the layout as they are, and
        // ask Godot for no viewport (which reports an error out of the tree and answers an empty rect).
        var root = new TouchLayoutRoot();
        var stick = new VirtualJoystick { Name = "Stick", KeepInSafeArea = false, Position = new Vector2(5, 6) };
        root.AddChild(stick);
        var size = stick.Size;
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            var layout = new TouchLayout { Scale = 1f, Opacity = 0.4f };
            layout.Rects["Stick"] = new Rect2(0.1f, 0.2f, 0.2f, 0.2f);
            root.Layout = layout;
            root.Apply();
            stick.Position.Should().Be(new Vector2(5, 6), "with no area there is nowhere to place it");
            stick.Size.Should().Be(size);
            stick.Modulate.A.Should().BeApproximately(0.4f, 1e-5f, "the opacity needs no area");

            root.Capture().Should().BeSameAs(layout);
            layout.Rects.Should().ContainSingle().Which.Value.Should().Be(new Rect2(0.1f, 0.2f, 0.2f, 0.2f), "nothing is captured");
        }
        finally
        {
            OS.RemoveLogger(log);
            Free(root);
        }
        log.Entries.Where(e => e.OnMainThread).Select(e => e.Message).Should().BeEmpty();

        // Once in the tree it is placed in the viewport, as before.
        var placed = new TouchLayoutRoot();
        var button = new VirtualButton { Name = "Button", KeepInSafeArea = false };
        placed.AddChild(button);
        placed.Layout = new TouchLayout { Scale = 1f };
        placed.Layout.Rects["Button"] = new Rect2(0.5f, 0.5f, 0.25f, 0.25f);
        fixture.Tree.Root.AddChild(placed);
        try
        {
            var viewport = placed.GetViewportRect().Size;
            placed.Size = Vector2.Zero;
            placed.Apply();
            button.Size.DistanceTo(viewport * 0.25f).Should().BeLessThan(1e-3f, "a root with no size of its own measures the viewport");
        }
        finally { Free(placed); }
    }

    [Fact]
    public void Layout_EditMode_DragsTheTopmostControl_WithOneFinger()
    {
        var root = new TouchLayoutRoot { Size = new Vector2(1000, 500) };
        var under = new VirtualButton { Name = "Under", KeepInSafeArea = false, Position = new Vector2(100, 100), Size = new Vector2(100, 100) };
        var over = new VirtualButton { Name = "Over", KeepInSafeArea = false, Position = new Vector2(150, 150), Size = new Vector2(100, 100) };
        root.AddChild(under);
        root.AddChild(over);
        fixture.Tree.Root.AddChild(root);
        try
        {
            root.HandleEditEvent(Touch(0, 175, 175)).Should().BeFalse("not in edit mode");
            root.EditMode = true;
            under.Editing.Should().BeTrue();
            root.HandleEditEvent(Touch(0, 900, 400)).Should().BeFalse("no control there");
            root.HandleEditEvent(Touch(0, 175, 175)).Should().BeTrue();
            root.HandleEditEvent(Touch(1, 120, 120)).Should().BeFalse("one drag at a time");
            root.HandleEditEvent(Drag(1, 0, 0, 50, 50)).Should().BeFalse("not the dragging finger");
            root.HandleEditEvent(Drag(0, 0, 0, 10, 20)).Should().BeTrue();
            root.HandleEditEvent(Touch(1, 0, 0, pressed: false)).Should().BeFalse();
            root.HandleEditEvent(Touch(0, 0, 0, pressed: false)).Should().BeTrue();
            over.Position.Should().Be(new Vector2(160, 170), "the one drawn on top, the later child, moved");
            under.Position.Should().Be(new Vector2(100, 100));
            root.HandleEditEvent(Touch(0, 0, 0, pressed: false)).Should().BeFalse("nothing is dragged now");

            root.EditMode = false;
            under.Editing.Should().BeFalse();
        }
        finally { Free(root); }
    }

    [Fact]
    public void Layout_EditMode_IgnoresTheMouseEmulatedFromTouch_AsTheControlsDo()
    {
        var root = new TouchLayoutRoot { Size = new Vector2(1000, 500) };
        var button = new VirtualButton { Name = "Button", KeepInSafeArea = false, Position = new Vector2(100, 100), Size = new Vector2(100, 100) };
        root.AddChild(button);
        fixture.Tree.Root.AddChild(root);
        try
        {
            root.EditMode = true;
            // Godot sends the emulated click before the touch it comes from.
            var emulated = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(150, 150), Device = (int)InputEvent.DeviceIdEmulation };
            root.HandleEditEvent(emulated).Should().BeFalse("a click emulated from a touch is not a mouse: the touch drags");
            root.HandleEditEvent(Touch(0, 150, 150)).Should().BeTrue("the finger drags the control, and its events are used");
            root.HandleEditEvent(new InputEventMouseMotion { Relative = new Vector2(30, 0), Device = (int)InputEvent.DeviceIdEmulation }).Should().BeFalse();
            root.HandleEditEvent(Drag(0, 0, 0, 10, 20)).Should().BeTrue();
            root.HandleEditEvent(Touch(0, 0, 0, pressed: false)).Should().BeTrue();
            button.Position.Should().Be(new Vector2(110, 120));
        }
        finally { Free(root); }
    }

    [Fact]
    public void Layout_EditMode_DoesNotDragAHiddenControl()
    {
        var root = new TouchLayoutRoot { Size = new Vector2(1000, 500) };
        var shown = new VirtualButton { Name = "Shown", KeepInSafeArea = false, Position = new Vector2(100, 100), Size = new Vector2(100, 100) };
        var hidden = new VirtualButton { Name = "Hidden", KeepInSafeArea = false, Position = new Vector2(100, 100), Size = new Vector2(100, 100), Visible = false };
        root.AddChild(shown);
        root.AddChild(hidden);   // drawn on top, were it shown
        fixture.Tree.Root.AddChild(root);
        try
        {
            root.EditMode = true;
            root.HandleEditEvent(Touch(0, 150, 150)).Should().BeTrue();
            root.HandleEditEvent(Drag(0, 0, 0, 10, 0)).Should().BeTrue();
            root.HandleEditEvent(Touch(0, 0, 0, pressed: false)).Should().BeTrue();
            hidden.Position.Should().Be(new Vector2(100, 100), "a control the player cannot see is not picked up");
            shown.Position.Should().Be(new Vector2(110, 100));
        }
        finally { Free(root); }
    }
}
