using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// The value-kind compatibility matrix of the built-in modifiers: what they say they support, what the editor offers,
/// what the validator reports and what the runtime runs all agree, for every kind and field.
/// </summary>
[Collection("Godot")]
public class KindCompatibilityTests
{
    private static readonly ActionValueKind[] Kinds = Enum.GetValues<ActionValueKind>();

    private static readonly ValueField[] SingleFields =
        Enum.GetValues<ValueField>().Where(f => f != ValueField.None).ToArray();

    private static IEnumerable<Type> BuiltInModifiers()
        => BindingEditing.ModifierTypes.Where(t => t.Assembly == typeof(InputModifier).Assembly);

    private static InputModifier New(Type type) => (InputModifier)Activator.CreateInstance(type);

    [Fact]
    public void EveryBuiltInModifier_ClaimsOnlyFieldsItsKindsHave()
    {
        var wrong = new List<string>();
        foreach (var type in BuiltInModifiers())
        {
            var modifier = New(type);
            foreach (var kind in Kinds.Where(ValueFields.IsStructured))
            {
                var extra = ValueFields.ResolveSet(kind, modifier.SupportedFieldsFor(kind)) & ~ValueFields.Of(kind);
                if (extra != ValueField.None) wrong.Add($"{type.Name} on {kind}: {extra}");
            }
        }
        wrong.Should().BeEmpty("a modifier never claims a field its kind does not have");
    }

    [Fact]
    public void Supports_AgreesWithSupportedFields_ForEveryKindAndField()
    {
        foreach (var type in BuiltInModifiers())
        {
            var modifier = New(type);
            foreach (var kind in Kinds)
            {
                var claimed = ValueFields.ResolveSet(kind, modifier.SupportedFieldsFor(kind));
                bool anyField = false;
                foreach (var field in SingleFields)
                {
                    bool expected = ValueFields.IsStructured(kind)
                        ? ValueFields.Has(kind, ValueFields.Resolve(kind, field)) && (claimed & ValueFields.Resolve(kind, field)) != 0
                        : field == ValueField.Primary && (modifier.SupportedFieldsFor(kind) & ValueField.Primary) != 0;
                    modifier.Supports(kind, field).Should().Be(expected, $"{type.Name} on {kind}, field {field}");
                    anyField |= expected;
                }
                modifier.SupportsValueKind(kind).Should().Be(anyField, $"{type.Name} on {kind}: usable exactly when it changes some field");
                BindingEditing.ModifierSupports(type, kind).Should().Be(anyField, $"the editor offers {type.Name} on {kind} exactly when it is usable");
            }
        }
    }

    [Fact]
    public void TheInspectorOffersEveryFieldAModifierCanChange()
    {
        var structuredFields = typeof(InputModifier).GetProperty("StructuredFields", BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (var type in BuiltInModifiers().Where(t => t != typeof(FieldMaskModifier)))   // the mask works on the whole value
        {
            var modifier = New(type);
            var offered = (ValueField)structuredFields.GetValue(modifier)!;
            foreach (var kind in Kinds.Where(k => ValueFields.IsStructured(k) && k != ActionValueKind.Custom))
            {
                var claimed = ValueFields.ResolveSet(kind, modifier.SupportedFieldsFor(kind)) & ValueFields.Of(kind);
                (claimed & ~offered).Should().Be(ValueField.None, $"{type.Name} can change these {kind} fields, so its Field property lists them");
            }
        }
    }

    // ------------------------------------------------------------------
    //  Validator and runtime agree
    // ------------------------------------------------------------------

    /// <summary>Doubles the value; works on one-axis actions only.</summary>
    public partial class OneAxisOnlyModifier : InputModifier
    {
        public override ValueField SupportedFieldsFor(ActionValueKind kind)
            => kind == ActionValueKind.Axis1D ? ValueField.Primary : ValueField.None;

        public override Vector4 Apply(Vector4 value, in ModifierContext context) => value * 2f;
    }

    /// <summary>Doubles the value but names no field a numeric kind has.</summary>
    public partial class NamesTheWrongFieldModifier : InputModifier
    {
        public override ValueField SupportedFieldsFor(ActionValueKind kind) => ValueField.Position;

        public override Vector4 Apply(Vector4 value, in ModifierContext context) => value * 2f;
    }

    [Theory]
    [InlineData(ActionValueKind.Axis1D, true)]
    [InlineData(ActionValueKind.Axis2D, false)]
    [InlineData(ActionValueKind.Axis3D, false)]
    public void AModifierOnAKindItDoesNotSupport_IsSkippedAndReported(ActionValueKind kind, bool supported)
    {
        var action = Make.Action("a", kind);
        var context = Make.Context("C", Make.Bind(action, InputSource.ForVirtual("v"), new OneAxisOnlyModifier()));
        var reported = BindingValidator.Validate(new[] { context }).Any(i => i.Rule == IssueRules.UnsupportedModifier);
        reported.Should().Be(!supported);

        using var rig = new Rig().Add(context);
        rig.Player.SetVirtualControl("v", new Vector4(0.25f, 0.25f, 0.25f, 0f));
        rig.Tick();
        rig.Player.GetValue(action).Raw.X.Should().BeApproximately(supported ? 0.5f : 0.25f, 1e-5f,
            "the runtime runs the modifier exactly when the validator accepts it");
    }

    [Fact]
    public void AModifierThatNamesNoNumericField_DoesNotRunOnANumericAction()
    {
        var modifier = new NamesTheWrongFieldModifier();
        modifier.SupportsValueKind(ActionValueKind.Axis1D).Should().BeFalse("Position is not a field of a number");
        modifier.Supports(ActionValueKind.Axis1D, ValueField.Primary).Should().BeFalse();

        var action = Make.Action("a", ActionValueKind.Axis1D);
        var context = Make.Context("C", Make.Bind(action, InputSource.ForVirtual("v"), modifier));
        BindingValidator.Validate(new[] { context }).Should().Contain(i => i.Rule == IssueRules.UnsupportedModifier);
        using var rig = new Rig().Add(context);
        rig.Player.SetVirtualControl("v", 0.25f);
        rig.Tick();
        rig.Player.ReadFloat(action).Should().BeApproximately(0.25f, 1e-5f);
    }

    [Fact]
    public void AnActionLevelModifier_IsCheckedOnNumericKindsToo()
    {
        var action = Make.Action("a", ActionValueKind.Axis2D);
        action.Modifiers.Add(new FieldMaskModifier());
        var context = Make.Context("C", Make.Bind(action, InputSource.ForVirtual("v")));
        BindingValidator.Validate(new[] { context }).Should().Contain(i => i.Rule == IssueRules.UnsupportedModifier && i.Action == action);
    }

    [Fact]
    public void AModifierInsideABranch_IsCheckedAgainstANumericActionsKind()
    {
        var action = Make.Action("a", ActionValueKind.Axis2D);
        var branch = new BranchModifier { Condition = BranchCondition.Setting, Setting = "x" };
        branch.Then.Add(new FieldMaskModifier());
        branch.Else.Add(new ScaleModifier());
        var context = Make.Context("C", Make.Bind(action, InputSource.ForVirtual("v"), branch));
        var issues = BindingValidator.Validate(new[] { context }).Where(i => i.Rule == IssueRules.UnsupportedModifier).ToList();
        issues.Should().ContainSingle("the mask is skipped there; the scale is not").Which.Subject.Should().Contain("then 1");
    }

    /// <summary>Records the kind it was handed; passes the value through.</summary>
    public partial class KindProbeModifier : InputModifier
    {
        public ActionValueKind? Seen;

        public override bool ReadsOtherActions => false;

        public override Vector4 Apply(Vector4 value, in ModifierContext context)
        {
            Seen = context.Kind;
            return value;
        }
    }

    /// <summary>An unusual set: the whole of a 2D value, a pose's rotation only, a touch's pressure and position.</summary>
    public partial class OddSetModifier : InputModifier
    {
        public override ValueField SupportedFieldsFor(ActionValueKind kind) => kind switch
        {
            ActionValueKind.Axis2D => ValueField.Primary,
            ActionValueKind.Pose3D => ValueField.Rotation,
            ActionValueKind.TouchContact => ValueField.Pressure | ValueField.Position,
            _ => ValueField.None,
        };

        public override Vector4 Apply(Vector4 value, in ModifierContext context) => value;
    }

    /// <summary>Doubles the value; names only Primary, whatever the kind.</summary>
    public partial class PrimaryOnlyModifier : InputModifier
    {
        public override ValueField SupportedFieldsFor(ActionValueKind kind) => ValueField.Primary;

        public override Vector4 Apply(Vector4 value, in ModifierContext context) => value * 2f;
    }

    /// <summary>Names a velocity, which a pen sample does not have.</summary>
    public partial class PenVelocityModifier : InputModifier
    {
        public override ValueField SupportedFieldsFor(ActionValueKind kind) => ValueField.Velocity;

        public override Vector4 Apply(Vector4 value, in ModifierContext context) => value;
    }

    [Fact]
    public void Primary_InAStructuredKindsSet_StandsForItsFirstField_AndRuns()
    {
        var modifier = new PrimaryOnlyModifier();
        foreach (var kind in new[] { ActionValueKind.Pose2D, ActionValueKind.Pose3D, ActionValueKind.Ray3D, ActionValueKind.TouchContact, ActionValueKind.PenSample, ActionValueKind.Skeleton })
        {
            modifier.SupportsValueKind(kind).Should().BeTrue($"{kind}: Primary is its {ValueFields.PrimaryOf(kind)}");
            modifier.Supports(kind, ValueFields.PrimaryOf(kind)).Should().BeTrue();
            var action = Make.Action("a", kind);
            BindingValidator.Validate(new[] { Make.Context("C", Make.Bind(action, InputSource.ForVirtual("v"), new PrimaryOnlyModifier())) })
                .Should().NotContain(i => i.Rule == IssueRules.UnsupportedModifier, kind.ToString());
        }

        var head = Make.Action("head", ActionValueKind.Pose3D);
        head.Modifiers.Add(new PrimaryOnlyModifier());
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("C", Make.Bind(head, InputSource.ForVirtual("v"))));
            user.Inject(head, ActionValue.FromPose(new InputPose
                { Position = new Vector3(1, 2, 3), Rotation = Quaternion.Identity, Tracking = TrackingFlags.Position | TrackingFlags.Rotation }));
            host.Tick(Rig.Dt);
            var position = user.Read(head).GetField(ValueField.Position);
            new Vector3(position.X, position.Y, position.Z).Should().Be(new Vector3(2, 4, 6), "it ran on the pose's position");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AModifierNamingOnlyAFieldTheKindLacks_IsNotSupported_AndReported()
    {
        new PenVelocityModifier().SupportsValueKind(ActionValueKind.PenSample).Should().BeFalse("a pen sample has no velocity");
        new PenVelocityModifier().SupportsValueKind(ActionValueKind.Pose3D).Should().BeTrue();
        var pen = Make.Action("pen", ActionValueKind.PenSample);
        BindingValidator.Validate(new[] { Make.Context("C", Make.Bind(pen, InputSource.ForVirtual("v"), new PenVelocityModifier())) })
            .Should().Contain(i => i.Rule == IssueRules.UnsupportedModifier);
    }

    [Fact]
    public void AModifierWithAnUnusualSet_IsReportedExactlyWhereItDoesNotRun()
    {
        foreach (var kind in Kinds)
            foreach (var field in SingleFields.Append(ValueField.Primary))
            {
                var action = Make.Action("a", kind);
                var context = Make.Context("C", Make.Bind(action, InputSource.ForVirtual("v"), new OddSetModifier { Field = field }));
                bool reported = BindingValidator.Validate(new[] { context }).Any(i => i.Rule == IssueRules.UnsupportedModifier);
                bool runs = ValueFields.IsStructured(kind)
                    ? new OddSetModifier().Supports(kind, ValueFields.Resolve(kind, field))
                    : new OddSetModifier().SupportsValueKind(kind);
                reported.Should().Be(!runs, $"{kind} {field}");
            }
    }

    [Fact]
    public void ADisabledModifier_IsNotReported_AnywhereItWouldBeSkipped()
    {
        var action = Make.Action("a", ActionValueKind.Axis2D);
        var branch = new BranchModifier { Condition = BranchCondition.Setting, Setting = "x" };
        branch.Then.Add(new FieldMaskModifier { Enabled = false });
        var off = new BranchModifier { Condition = BranchCondition.Setting, Setting = "x", Enabled = false };
        off.Else.Add(new FieldMaskModifier());                                 // inside a branch that never runs
        action.Modifiers.Add(new OneAxisOnlyModifier { Enabled = false });
        var pose = Make.Action("p", ActionValueKind.Pose3D);
        var context = Make.Context("C",
            Make.Bind(action, InputSource.ForVirtual("v"), new FieldMaskModifier { Enabled = false }, branch, off),
            Make.Bind(pose, InputSource.ForVirtual("w"), new ScaleModifier { Field = ValueField.Rotation, Enabled = false }));
        BindingValidator.Validate(new[] { context }).Should().NotContain(i => i.Rule == IssueRules.UnsupportedModifier);

        ((FieldMaskModifier)branch.Then[0]).Enabled = true;
        BindingValidator.Validate(new[] { context }).Should().ContainSingle(i => i.Rule == IssueRules.UnsupportedModifier, "enabled again, it is");
    }

    [Fact]
    public void ABranchOnACustomLane_HandsItsChainsTheLanesKind_AndTheValidatorChecksThatKind()
    {
        var glove = Make.Action("glove", ActionValueKind.Custom);
        var probe = new KindProbeModifier();
        var branch = new BranchModifier { Condition = BranchCondition.Setting, Setting = "x", Field = ValueField.Lane1 };
        branch.Else.Add(probe);
        branch.Else.Add(new OneAxisOnlyModifier());   // a lane is four numbers: skipped
        branch.Else.Add(new ScaleModifier { Scale = new Vector3(2f, 2f, 2f) });
        glove.Modifiers.Add(branch);   // the action's own: they run on injected values too
        var context = Make.Context("C", Make.Bind(glove, InputSource.ForVirtual("v")));

        branch.ContextKindFor(ActionValueKind.Custom, ValueField.Lane1).Should().Be(ActionValueKind.Axis4D);
        var issues = BindingValidator.Validate(new[] { context }).Where(i => i.Rule == IssueRules.UnsupportedModifier).ToList();
        issues.Should().ContainSingle().Which.Subject.Should().Contain("else 2");
        issues[0].Message.Should().Contain("Axis4D");

        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(context);
            user.Inject(glove, ActionValue.FromCustom(null, ActionValueFlags.Present | ActionValueFlags.Valid | ActionValueFlags.Actuated,
                lane1: new Vector4(0.1f, 0.2f, 0.3f, 0.4f)));
            host.Tick(Rig.Dt);
            probe.Seen.Should().Be(ActionValueKind.Axis4D, "the runtime hands the chain what the validator checked");
            user.Read(glove).GetField(ValueField.Lane1).X.Should().BeApproximately(0.2f, 1e-5f, "scaled, and not doubled");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AFieldMask_TakesTheWholeValue_WhateverItsFieldSays()
    {
        foreach (var kind in Kinds)
            foreach (var field in SingleFields)
            {
                var action = Make.Action("a", kind);
                var context = Make.Context("C", Make.Bind(action, InputSource.ForVirtual("v"), new FieldMaskModifier { Field = field }));
                bool reported = BindingValidator.Validate(new[] { context }).Any(i => i.Rule == IssueRules.UnsupportedModifier);
                reported.Should().Be(!new FieldMaskModifier().SupportsValueKind(kind), $"{kind} {field}: only the kind counts");
            }

        var head = Make.Action("head", ActionValueKind.Pose3D);
        head.Modifiers.Add(new FieldMaskModifier { Field = ValueField.Pressure, Fields = ValueField.Rotation });   // a pose has no pressure
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("C", Make.Bind(head, InputSource.ForVirtual("v"))));
            user.Inject(head, ActionValue.FromPose(new InputPose
                { Position = new Vector3(0, 1.7f, 0), Rotation = new Quaternion(Vector3.Up, 0.5f), Tracking = TrackingFlags.Position | TrackingFlags.Rotation }));
            host.Tick(Rig.Dt);
            var value = user.Read(head);
            value.Has(ActionValueFlags.RotationTracked).Should().BeFalse("the mask ran on the whole value");
            value.Has(ActionValueFlags.PositionTracked).Should().BeTrue();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void EveryBuiltInModifier_OnANumericKindItSupports_IsNotReported()
    {
        foreach (var type in BuiltInModifiers())
            foreach (var kind in Kinds.Where(k => !ValueFields.IsStructured(k)))
            {
                var action = Make.Action("a", kind);
                var modifier = New(type);
                var context = Make.Context("C", Make.Bind(action, InputSource.ForVirtual("v"), modifier));
                var reported = BindingValidator.Validate(new[] { context }).Any(i => i.Rule == IssueRules.UnsupportedModifier);
                reported.Should().Be(!modifier.SupportsValueKind(kind), $"{type.Name} on {kind}");
            }
    }

    [Fact]
    public void EveryBuiltInTrigger_IsReportedExactlyWhenItLooksAtAMissingField()
    {
        var triggers = BindingEditing.TriggerTypes.Where(t => t.Assembly == typeof(InputTrigger).Assembly && t != typeof(TriggerGroup));
        foreach (var type in triggers)
            foreach (var kind in Kinds.Where(ValueFields.IsStructured))
                foreach (var field in SingleFields)
                {
                    var trigger = (InputTrigger)Activator.CreateInstance(type);
                    trigger.Field = field;
                    var action = Make.Action("a", kind);
                    var context = Make.Context("C", Make.Bind(action, InputSource.ForVirtual("v"), trigger));
                    bool reported = BindingValidator.Validate(new[] { context }).Any(i => i.Rule == IssueRules.MissingTriggerField);
                    bool missing = trigger.SupportsFieldTargeting && !ValueFields.Has(kind, ValueFields.Resolve(kind, field));
                    reported.Should().Be(missing, $"{type.Name} looking at {field} of a {kind}");
                }
    }

    // ------------------------------------------------------------------
    //  Rotations
    // ------------------------------------------------------------------

    [Fact]
    public void EveryBuiltInModifier_OnAQuaternionAction_GivesARotationOrNone()
    {
        var rotations = new[]
        {
            Quaternion.Identity,
            new Quaternion(Vector3.Up, 0.4f),
            new Quaternion(new Vector3(1, 1, 0).Normalized(), 2.5f),
            new Quaternion(Vector3.Right, -1.2f),
        };
        foreach (var type in BuiltInModifiers().Where(t => New(t).SupportsValueKind(ActionValueKind.Quaternion)))
        {
            var aim = Make.Action("aim", ActionValueKind.Quaternion);
            using var rig = new Rig().Add(Make.Context("C", Make.Bind(aim, InputSource.ForVirtual("q"), New(type))));
            foreach (var rotation in rotations)
            {
                rig.Player.SetVirtualControl("q", rotation);
                rig.Tick(3);
                var raw = rig.Player.GetValue(aim).Raw;
                float length = raw.Length();
                (float.IsFinite(raw.X) && float.IsFinite(raw.Y) && float.IsFinite(raw.Z) && float.IsFinite(raw.W))
                    .Should().BeTrue($"{type.Name} keeps a quaternion finite");
                (length < 1e-6f || Mathf.Abs(length - 1f) < 1e-4f).Should().BeTrue($"{type.Name} gives a unit rotation or none (got {raw})");
            }
        }
    }
}
