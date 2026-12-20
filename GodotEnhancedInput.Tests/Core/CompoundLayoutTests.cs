using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>EDT-2, SRC-2: the parts an input is built from for each control type, and the 3D and 4D axis composites.</summary>
[Collection("Godot")]
public class CompoundLayoutTests
{
    private static string Labels(CompoundLayout layout) => string.Join(" ", layout.Slots.Select(s => s.Label));

    private static string Paths(InputSource[] parts) => string.Join(" ", parts.Select(p => p == null ? "-" : InputSourcePath.Format(p)));

    [Fact]
    public void EachControlType_HasItsParts_TwoPerAxis()
    {
        Labels(CompoundLayout.For(ActionValueKind.Axis1D)).Should().Be("−X +X");
        Labels(CompoundLayout.For(ActionValueKind.Axis2D)).Should().Be("−X +X −Y +Y");
        Labels(CompoundLayout.For(ActionValueKind.Axis3D)).Should().Be("−X +X −Y +Y −Z +Z");
        Labels(CompoundLayout.For(ActionValueKind.Axis4D)).Should().Be("−X +X −Y +Y −Z +Z −W +W");
        Labels(CompoundLayout.For(ActionValueKind.Euler)).Should().Be("−Pitch +Pitch −Yaw +Yaw −Roll +Roll");
        Labels(CompoundLayout.For(ActionValueKind.Quaternion)).Should().Be("−Pitch +Pitch −Yaw +Yaw −Roll +Roll");
        Labels(CompoundLayout.For(ActionValueKind.Pose3D)).Should().Be("Position Orientation Velocity Angular velocity");
        Labels(CompoundLayout.For(ActionValueKind.Pose2D)).Should().Be("Position Heading Velocity Angular velocity");
        Labels(CompoundLayout.For(ActionValueKind.Ray3D)).Should().Be("Origin Direction");
        foreach (var whole in new[] { ActionValueKind.Digital, ActionValueKind.Integer, ActionValueKind.Enum, ActionValueKind.TouchContact,
                     ActionValueKind.PenSample, ActionValueKind.Skeleton, ActionValueKind.Custom })
            CompoundLayout.For(whole).Should().BeNull($"one input gives a whole {whole}");

        CompoundLayout.For(ActionValueKind.Quaternion).NeedsEulerToQuaternion.Should().BeTrue();
        CompoundLayout.For(ActionValueKind.Euler).NeedsEulerToQuaternion.Should().BeFalse();
        CompoundLayout.For(ActionValueKind.Axis2D).Slots.Select(s => s.Name).Should().Equal("−X (left)", "+X (right)", "−Y (up)", "+Y (down)");
        CompoundLayout.For(ActionValueKind.Axis3D).Slots[4].Name.Should().Be("−Z (forward)");
        CompoundLayout.For(ActionValueKind.Pose3D).IsAxes.Should().BeFalse();
    }

    [Fact]
    public void Axis3DAndAxis4D_ReadEachAxisFromItsPair()
    {
        var fly = Make.Action("fly", ActionValueKind.Axis3D);
        var four = Make.Action("four", ActionValueKind.Axis4D);
        using var rig = new Rig().Add(Make.Context("C",
            Make.Bind(fly, InputSourcePath.Parse("axis3d(key:a, key:d, key:q, key:e, key:w, key:s)")),
            Make.Bind(four, InputSourcePath.Parse("axis4d(key:j, key:l, key:k, key:i, key:u, key:o, key:z, key:x)"))));
        rig.Press(Key.D).Press(Key.E).Press(Key.W).Press(Key.X).Press(Key.J).Tick();
        rig.Player.ReadVector3(fly).Should().Be(new Vector3(1, 1, -1));
        rig.Player.GetValue(four).AsVector4().Should().Be(new Vector4(-1, 0, 0, 1));

        // Opposing parts follow the source's rules: X, Z and W by Opposing, Y by OpposingVertical.
        rig.Press(Key.A).Press(Key.Q).Tick();
        rig.Player.ReadVector3(fly).Should().Be(new Vector3(0, 0, -1));
    }

    [Fact]
    public void AxisPaths_RoundTrip_WithPartsNotSetYet()
    {
        foreach (var path in new[]
                 {
                     "axis3d(key:a, key:d, key:q, key:e, key:w, key:s)",
                     "axis4d(pad:left_x-, pad:left_x+, pad:left_y-, pad:left_y+, pad:right_x-, pad:right_x+, pad:trigger_left, pad:trigger_right)",
                     "axis2d(key:w, none, key:a, key:d)",
                     "axis3d(none, none, none, none, key:w, key:s)",
                 })
            InputSourcePath.Format(InputSourcePath.Parse(path)).Should().Be(path);
        InputSourcePath.ParseOrNull("axis3d(key:a, key:d)").Should().BeNull("a 3D axis needs six parts");
        InputSourcePath.ParseOrNull("axis4d(key:a, key:d, key:q, key:e, key:w, key:s)").Should().BeNull("a 4D axis needs eight parts");

        var partial = InputSourcePath.Parse("axis2d(key:w, none, key:a, key:d)");
        InputPrompts.GetName(partial).Should().Be("W/A/D", "a part not set says nothing");
        InputGlyphs.GetGlyphPaths(partial).Should().HaveCount(3);
        InputGlyphs.GetGlyphPaths(InputSourcePath.Parse("axis2d(none, none, none, none)")).Should().BeEmpty();
    }

    [Fact]
    public void Place_PutsAnInputsPartsWhereTheyPush()
    {
        int left;
        var twoD = CompoundLayout.For(ActionValueKind.Axis2D);
        Paths(twoD.Place(InputSourcePath.Parse("keys:w/s/a/d"), out left)).Should().Be("key:a key:d key:w key:s");
        left.Should().Be(0);
        Paths(twoD.Place(InputSourcePath.Parse("keys:a/d"), out left)).Should().Be("key:a key:d - -");
        Paths(twoD.Place(InputSourcePath.Parse("pad:left_stick"), out left)).Should().Be("- - - -", "a whole input has no parts");
        left.Should().Be(0);

        var threeD = CompoundLayout.For(ActionValueKind.Axis3D);
        Paths(threeD.Place(InputSourcePath.Parse("keys:w/s/a/d"), out left)).Should().Be("key:a key:d key:w key:s - -", "a 2D up is −Y");
        Paths(CompoundLayout.For(ActionValueKind.Axis1D).Place(InputSourcePath.Parse("axis3d(key:a, key:d, key:q, key:e, key:w, key:s)"), out left))
            .Should().Be("key:a key:d");
        left.Should().Be(4, "Y and Z have no place in one axis");
        Paths(CompoundLayout.For(ActionValueKind.Euler).Place(InputSourcePath.Parse("axis3d(key:a, key:d, key:q, key:e, key:w, key:s)"), out _))
            .Should().Be("key:a key:d key:q key:e key:w key:s", "pitch, yaw and roll are X, Y and Z");

        var pose = CompoundLayout.For(ActionValueKind.Pose3D);
        Paths(pose.Place(InputSourcePath.Parse("pose(@xr:aim/*)"), out _))
            .Should().Be("@xr:aim/position @xr:aim/orientation @xr:aim/linear_velocity @xr:aim/angular_velocity");
        Paths(pose.Place(InputSourcePath.Parse("ray(@xr:aim/*)"), out left)).Should().Be("- - - -");
        left.Should().Be(2, "a ray's fields are not a pose's");
        Paths(CompoundLayout.For(ActionValueKind.Ray3D).Place(InputSourcePath.Parse("ray(mouse:position)"), out _)).Should().Be("mouse:position -");
    }

    [Fact]
    public void Build_KeepsKeySets_AndWritesWhatIsNotSetAsNone()
    {
        var twoD = CompoundLayout.For(ActionValueKind.Axis2D);
        var a = InputSource.ForKey(Key.A);
        var d = InputSource.ForKey(Key.D);
        var w = InputSource.ForKey(Key.W);
        var s = InputSource.ForKey(Key.S);
        var built = twoD.Build(new[] { a, d, w, s });
        built.Kind.Should().Be(SourceKind.KeyAxis2D);
        InputSourcePath.Format(built).Should().Be("keys:w/s/a/d");
        InputSourcePath.Format(twoD.Build(new[] { a, d, w, null })).Should().Be("axis2d(key:w, none, key:a, key:d)");
        InputSourcePath.Format(CompoundLayout.For(ActionValueKind.Axis1D).Build(new[] { a, InputSource.ForJoyButton(JoyButton.A) }))
            .Should().Be("axis1d(key:a, pad:a)");
        InputSourcePath.Format(CompoundLayout.For(ActionValueKind.Axis3D).Build(new[] { a, d, null, null, w, s }))
            .Should().Be("axis3d(key:a, key:d, none, none, key:w, key:s)");
        twoD.Build(new InputSource[4]).Kind.Should().Be(SourceKind.None);

        // The opposing rules stay with the input.
        var previous = InputSourcePath.Parse("keys:w/s/a/d");
        previous.Opposing = OpposingInputs.LastWins;
        twoD.Build(new[] { a, d, w, InputSource.ForJoyButton(JoyButton.DpadDown) }, previous).Opposing.Should().Be(OpposingInputs.LastWins);

        // A pose lists its fields up to the last one set, and never alone as one backend control (that is the whole pose).
        var pose = CompoundLayout.For(ActionValueKind.Pose3D);
        var position = InputSourcePath.Parse("@xr:aim/position");
        var orientation = InputSourcePath.Parse("@xr:aim/orientation");
        InputSourcePath.Format(pose.Build(new[] { position, orientation, null, null })).Should().Be("pose(@xr:aim/position, @xr:aim/orientation)");
        string alone = InputSourcePath.Format(pose.Build(new[] { position }));
        alone.Should().Be("pose(@xr:aim/position, none)");
        InputSourcePath.Parse(alone).Parts[0].ControlName.Should().Be("aim/position", "it reads back as it was written");
        InputSourcePath.Format(CompoundLayout.For(ActionValueKind.Ray3D).Build(new[] { InputSource.ForMousePosition(), null }))
            .Should().Be("ray(mouse:position)", "one pointer position is the pointer's ray");
    }

    [Fact]
    public void RotationParts_TurnTheWayTheirNamesSay()
    {
        var look = Make.Action("look", ActionValueKind.Quaternion);
        var layout = CompoundLayout.For(ActionValueKind.Quaternion);
        var keys = new[] { Key.Down, Key.Up, Key.Right, Key.Left, Key.E, Key.Q };
        var source = layout.Build(keys.Select(k => InputSource.ForKey(k)).ToArray());
        InputSourcePath.Format(source).Should().Be("axis3d(key:down, key:up, key:right, key:left, key:e, key:q)");
        using var rig = new Rig().Add(Make.Context("C", Make.Bind(look, source, new RotationConvertModifier { Conversion = RotationConversion.EulerToQuaternion })));

        rig.Press(Key.Up).Tick();
        (rig.Player.ReadRotation(look) * Vector3.Forward).Y.Should().BeGreaterThan(0.5f, "+Pitch looks up");
        rig.Release(Key.Up).Press(Key.Left).Tick();
        (rig.Player.ReadRotation(look) * Vector3.Forward).X.Should().BeLessThan(-0.5f, "+Yaw turns left");
        rig.Release(Key.Left).Press(Key.Q).Tick();
        (rig.Player.ReadRotation(look) * Vector3.Up).X.Should().BeLessThan(-0.5f, "+Roll leans left");
    }

    [Fact]
    public void EachPart_TakesOnlyInputsThatFitIt()
    {
        var push = CompoundLayout.For(ActionValueKind.Axis2D).Slots[0];
        push.CanTake(InputControlCatalog.Find("pad:a")).Should().BeTrue();
        push.CanTake(InputControlCatalog.Find("pad:left_x-")).Should().BeTrue();
        push.CanTake(InputControlCatalog.Find("pad:left_stick")).Should().BeFalse("a stick is two axes");
        push.CanTake(InputControlCatalog.Find("keys:w/s/a/d")).Should().BeFalse("a set of keys is not one input");

        var orientation = CompoundLayout.For(ActionValueKind.Pose3D).Slots[1];
        orientation.CanTake(InputControlCatalog.Find("@xr:aim/orientation")).Should().BeTrue();
        orientation.CanTake(InputControlCatalog.Find("@xr:aim/position")).Should().BeFalse();
        orientation.CanTake(InputControlCatalog.Find("pose(@xr:aim/position, @xr:aim/orientation, @xr:aim/linear_velocity, @xr:aim/angular_velocity)"))
            .Should().BeFalse("a whole pose is not one field");
    }

    [Fact]
    public void Validator_CountsTheAxesOfAxisComposites()
    {
        var move = Make.Action("move", ActionValueKind.Axis2D);
        var fly = Make.Action("fly", ActionValueKind.Axis3D);
        var issues = BindingValidator.Validate(new[]
        {
            Make.Context("C",
                Make.Bind(move, InputSourcePath.Parse("axis1d(pad:lt, pad:rt)")),
                Make.Bind(fly, InputSourcePath.Parse("axis3d(key:a, key:d, key:q, key:e, key:w, key:s)"))),
        });
        issues.Where(i => i.Rule == IssueRules.FewerAxes).Should().ContainSingle().Which.Message.Should().Contain("axis1d");
    }
}
