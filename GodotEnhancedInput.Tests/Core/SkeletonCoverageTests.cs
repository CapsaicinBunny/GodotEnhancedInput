using System.Text.Json.Nodes;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// STV-21: skeleton layouts and snapshots at their edges — out-of-range and unknown joints, the builder's checks,
/// snapshots independent of their builder, comparison, and the JSON form recordings use.
/// </summary>
[Collection("Godot")]
public class SkeletonCoverageTests
{
    private static SkeletonLayout Layout() => SkeletonLayout.Create("coverage_rig", new[] { "root", "arm", "hand" }, new[] { -1, 0, 1 }, root: 0);

    [Fact]
    public void CreatingALayout_NeedsANameAndJoints_AndClampsItsRoot()
    {
        FluentActions.Invoking(() => SkeletonLayout.Create(null, new[] { "a" })).Should().Throw<ArgumentException>().WithParameterName("name");
        FluentActions.Invoking(() => SkeletonLayout.Create("", new[] { "a" })).Should().Throw<ArgumentException>().WithParameterName("name");
        FluentActions.Invoking(() => SkeletonLayout.Create("x", null)).Should().Throw<ArgumentException>().WithParameterName("joints");
        FluentActions.Invoking(() => SkeletonLayout.Create("x", Array.Empty<string>())).Should().Throw<ArgumentException>().WithParameterName("joints");

        SkeletonLayout.Create("coverage_high_root", new[] { "a", "b" }, root: 9).Root.Should().Be(1);
        SkeletonLayout.Create("coverage_low_root", new[] { "a", "b" }, root: -3).Root.Should().Be(0);
        var flat = SkeletonLayout.Create("coverage_flat", new[] { "a", "b", "c" }, new[] { -1 });
        flat.Parents.Should().Equal(new[] { -1, -1, -1 }, "missing parents mean no hierarchy");
    }

    [Fact]
    public void Layouts_AreFoundByName()
    {
        var layout = Layout();
        SkeletonLayout.Find("coverage_rig").Should().BeSameAs(layout);
        SkeletonLayout.Find("xr_hand").Should().BeSameAs(SkeletonLayout.XRHand);
        SkeletonLayout.Find("xr_body").Should().BeSameAs(SkeletonLayout.XRBody);
        SkeletonLayout.Find("no such layout").Should().BeNull();
        SkeletonLayout.Find(null).Should().BeNull();
        layout.IndexOf("hand").Should().Be(2);
        layout.IndexOf("Hand").Should().Be(-1, "joint names are case-sensitive");
        layout.IndexOf(null).Should().Be(-1);
        layout.ToString().Should().Be("coverage_rig (3 joints)");
    }

    [Fact]
    public void AJointOutsideTheLayout_IsUntrackedAtTheIdentity()
    {
        var skeleton = new InputSkeleton.Builder(Layout())
            .SetJoint(1, new Vector3(1, 2, 3), Quaternion.Identity, TrackingFlags.Position | TrackingFlags.Rotation)
            .Build();

        foreach (int index in new[] { -1, 3, int.MaxValue, int.MinValue })
        {
            var joint = skeleton.GetJoint(index);
            joint.Index.Should().Be(index);
            joint.Name.Should().BeEmpty();
            joint.IsTracked.Should().BeFalse();
            joint.Position.Should().Be(Vector3.Zero);
            joint.Rotation.Should().Be(Quaternion.Identity);
            skeleton.GetTransform(index).Should().Be(Transform3D.Identity);
        }
        skeleton.TryGetJoint("nope", out var unknown).Should().BeFalse();
        unknown.IsTracked.Should().BeFalse();
        skeleton.TryGetJoint(null, out _).Should().BeFalse();
        skeleton.GetTransform("nope").Should().Be(Transform3D.Identity);
        skeleton.TryGetJoint("arm", out var arm).Should().BeTrue();
        arm.Position.Should().Be(new Vector3(1, 2, 3));
        arm.Name.Should().Be("arm");
    }

    [Fact]
    public void Distance_IsMinusOne_UnlessBothJointsHaveATrackedPosition()
    {
        var skeleton = new InputSkeleton.Builder(Layout())
            .SetJoint("root", Vector3.Zero, Quaternion.Identity, TrackingFlags.Position)
            .SetJoint("arm", new Vector3(3, 4, 0), Quaternion.Identity, TrackingFlags.Position)
            .SetJoint("hand", new Vector3(9, 9, 9), Quaternion.Identity, TrackingFlags.Rotation)
            .Build();

        skeleton.Distance("root", "arm").Should().Be(5f);
        skeleton.Distance(0, 1).Should().Be(5f);
        skeleton.Distance("root", "hand").Should().Be(-1f, "the hand's position is not tracked");
        skeleton.Distance("root", "nope").Should().Be(-1f);
        skeleton.Distance(0, 99).Should().Be(-1f);
        skeleton.TrackedJointCount.Should().Be(3, "rotation alone counts as tracked");
        skeleton.IsTracked.Should().BeTrue();
    }

    [Fact]
    public void TheBuilder_RejectsAMisspelledJoint_IgnoresAnIndexOutside_AndNeedsALayout()
    {
        FluentActions.Invoking(() => new InputSkeleton.Builder(null)).Should().Throw<ArgumentNullException>().WithParameterName("layout");

        var builder = new InputSkeleton.Builder(Layout());
        builder.Invoking(b => b.SetJoint("elbow", Vector3.Zero, Quaternion.Identity, TrackingFlags.Position))
            .Should().Throw<ArgumentException>().WithMessage("The skeleton layout \"coverage_rig\" has no joint \"elbow\".*");

        builder.SetJoint(-1, Vector3.One, Quaternion.Identity, TrackingFlags.Position)
            .SetJoint(3, Vector3.One, Quaternion.Identity, TrackingFlags.Position);
        var skeleton = builder.Build();
        skeleton.TrackedJointCount.Should().Be(0);
        skeleton.IsTracked.Should().BeFalse();
        skeleton.JointCount.Should().Be(3);
    }

    [Fact]
    public void ADefaultRotation_IsStoredAsTheIdentity()
    {
        var skeleton = new InputSkeleton.Builder(Layout()).SetJoint(0, Vector3.Zero, default, TrackingFlags.Position).Build();
        skeleton.GetJoint(0).Rotation.Should().Be(Quaternion.Identity);
        skeleton.RootTransform.Should().Be(Transform3D.Identity);
    }

    [Fact]
    public void ASnapshot_IsUnchangedByItsBuilderAfterwards()
    {
        var builder = new InputSkeleton.Builder(Layout()).SetJoint(0, Vector3.One, Quaternion.Identity, TrackingFlags.Position);
        var first = builder.Build();
        builder.SameAs(first).Should().BeTrue();

        builder.SetJoint(0, new Vector3(5, 5, 5), Quaternion.Identity, TrackingFlags.Position);
        var second = builder.Build();

        first.GetJoint(0).Position.Should().Be(Vector3.One);
        second.GetJoint(0).Position.Should().Be(new Vector3(5, 5, 5));
        builder.SameAs(first).Should().BeFalse();
        first.SameAs(second).Should().BeFalse();
        first.SameAs(null).Should().BeFalse();
        builder.SameAs(null).Should().BeFalse();

        builder.Clear();
        builder.Build().IsTracked.Should().BeFalse();
    }

    [Fact]
    public void SameAs_NeedsTheSameLayout()
    {
        var a = new InputSkeleton.Builder(Layout()).Build();
        var b = new InputSkeleton.Builder(SkeletonLayout.Create("coverage_other", new[] { "root", "arm", "hand" })).Build();
        a.SameAs(b).Should().BeFalse();
        a.SameAs(new InputSkeleton.Builder(a.Layout).Build()).Should().BeTrue();
    }

    [Fact]
    public void Json_KeepsTheTrackedJoints_AndRefusesAnUnknownLayout()
    {
        var skeleton = new InputSkeleton.Builder(Layout())
            .SetJoint("arm", new Vector3(1, 2, 3), new Quaternion(0, 0.6f, 0, 0.8f), TrackingFlags.Position | TrackingFlags.Rotation, 0.25f, Vector3.Up, Vector3.Right)
            .Build();

        var json = skeleton.ToJson();
        json["layout"]!.GetValue<string>().Should().Be("coverage_rig");
        json["joints"]!.AsArray().Should().HaveCount(1, "only tracked joints are written");

        var back = InputSkeleton.FromJson(JsonNode.Parse(json.ToJsonString()));
        back.SameAs(skeleton).Should().BeTrue();

        InputSkeleton.FromJson(null).Should().BeNull();
        InputSkeleton.FromJson(new JsonArray()).Should().BeNull();
        InputSkeleton.FromJson(new JsonObject { ["layout"] = "no such layout" }).Should().BeNull();

        var shortJoint = new JsonObject { ["layout"] = "coverage_rig", ["joints"] = new JsonArray(new JsonArray(1, 1f, 2f)) };
        InputSkeleton.FromJson(shortJoint).IsTracked.Should().BeFalse("a joint entry too short to read is skipped");
        InputSkeleton.FromJson(new JsonObject { ["layout"] = "coverage_rig" }).JointCount.Should().Be(3);
    }
}
