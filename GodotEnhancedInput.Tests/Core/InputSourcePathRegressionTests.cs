using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// Source path regressions found by the PR 99 audit as suspected bugs, fixed since (they pass on recovery/alpha-6) and
/// kept here as ordinary regression tests (Step 8 R2). The grammar they follow is docs/sources-and-devices.md, "Paths".
/// Audit findings already covered by InputSourcePathGrammarTests (a device type ending in a digit, key axes keeping their
/// match, keys without names, names with delimiters or spaces) were not repeated.
/// </summary>
[Collection("Godot")]
public sealed class InputSourcePathRegressionTests
{
    private static InputSource RoundTrip(InputSource source) => InputSourcePath.Parse(InputSourcePath.Format(source));

    // A backend's device type is a name the project chooses and is kept exactly, case included: the path names the same
    // control as the factory, and a backend reporting that type drives both bindings.
    [Fact]
    public void APathsDeviceType_NamesTheSameControlAsTheFactory()
    {
        var byPath = Make.Action("sb_case_path", ActionValueKind.Axis1D);
        var byCode = Make.Action("sb_case_code", ActionValueKind.Axis1D);
        using var tester = new InputTester();
        tester.User.PushContext(Make.Context("sb_case",
            Make.Bind(byPath, InputSourcePath.Parse("@Pedals:gas")), Make.Bind(byCode, InputSource.ForDeviceControl("Pedals", "gas"))));
        var pedals = tester.AddDevice("Pedals", "Case Pedals", "case-pedals");
        tester.SetControl(pedals, "gas", 0.5f).Tick();
        tester.User.Read<float>(byCode).Should().BeApproximately(0.5f, 1e-6f, "the factory's source reads the device");
        tester.User.Read<float>(byPath).Should().BeApproximately(0.5f, 1e-6f, "the path names the same control");
    }

    // A button or axis number is a number of one: a sign is refused, as "pad:button" without one is (it used to name the
    // default control: pad:button-1 was the A button).
    [Theory]
    [InlineData("pad:button-1")]
    [InlineData("pad:axis-1")]
    [InlineData("pad[2]:button-5")]
    public void ANegativeButtonOrAxisNumber_IsRefused(string path)
        => InputSourcePath.ParseOrNull(path).Should().BeNull();

    // A backend control needs a device type: "@:x" is refused, as "key:" without a control is. (A device type of digits,
    // "@1:x", is a valid name: device indices are written in brackets.)
    [Fact]
    public void ABackendControl_WithoutADeviceType_IsRefused()
        => InputSourcePath.ParseOrNull("@:x").Should().BeNull();

    // A held modifier on "the strongest of" two keys (Ctrl + (S or D)) formats to a path that parses to the same tree,
    // so D alone never fires the binding.
    [Fact]
    public void AStrongestOf_InsideHeldModifiers_RoundTrips()
    {
        var source = InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.Ctrl),
            InputSource.Composite(CompositeMode.AnyOf, InputSource.ForKey(Key.S), InputSource.ForKey(Key.D)));
        var back = RoundTrip(source);
        back.CompositeMode.Should().Be(CompositeMode.WithModifiers);
        back.Parts.Should().HaveCount(2);
        back.Parts[1].CompositeMode.Should().Be(CompositeMode.AnyOf);
    }
}
