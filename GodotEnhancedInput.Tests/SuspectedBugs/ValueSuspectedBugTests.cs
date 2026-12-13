using System;
using Godot;

namespace GodotEnhancedInput.Tests.SuspectedBugs;

/// <summary>
/// Suspected production bugs in <see cref="ActionValue"/>'s conversions after 1.0.0-alpha.6 (opt-in: they fail on the
/// current code). Run with <c>-- --explicit only --filter-class "*ValueSuspectedBugTests"</c>.
/// </summary>
public sealed class ValueSuspectedBugTests
{
    // Expected (CHANGELOG 1.0.0-alpha.6: "AsFloat, AsVector2, AsVector3 and AsVector4 follow the value's kind and throw
    // InvalidOperationException for a kind that does not fit"; ActionValue's own comment: "The As… readers follow the
    // value's kind … a kind converts only to the types that keep its meaning, and the others throw. Raw … are the
    // unchecked components"): AsInt and AsOptionIndex throw for a value that is not a whole number or an option, as
    // AsFloat, AsQuaternion, AsPose and AsRay do. Actual: they read the first lane of any kind unchecked (a 2D stick's
    // X rounded, a quaternion's x, a pose's position x), so they are the two As… readers that still convert silently.
    // (The kinds AsFloat reads, a digital value and a 1D axis, may well keep an AsInt: StructuredReviewTests reads a 1D
    // axis with it. This test asks only that the kinds AsFloat refuses are refused.) Production:
    // addons/godot_enhanced_input/Runtime/ActionValue.cs:419 (AsInt) and :428 (AsOptionIndex).
    [Fact(Explicit = true)]
    public void AsInt_AndAsOptionIndex_ThrowForKindsThatAreNotWholeNumbersOrOptions()
    {
        var stick = ActionValue.From(ActionValueKind.Axis2D, new Vector4(0.7f, 0.2f, 0, 0));
        var rotation = new ActionValue(Quaternion.FromEuler(new Vector3(0.3f, 0, 0)));
        var pose = ActionValue.FromPose(new InputPose { Position = new Vector3(5, 0, 0), Rotation = Quaternion.Identity });
        Assert.Throws<InvalidOperationException>(() => stick.AsInt());
        Assert.Throws<InvalidOperationException>(() => rotation.AsInt());
        Assert.Throws<InvalidOperationException>(() => pose.AsInt());
        Assert.Throws<InvalidOperationException>(() => stick.AsOptionIndex());
    }
}
