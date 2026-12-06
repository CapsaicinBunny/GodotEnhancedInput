using System.Globalization;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// The shared text helpers keep the outputs their copies had: <see cref="NameStyle"/>'s variants each turn an
/// identifier into the id or label its callers rely on, and <see cref="Fmt"/> formats numbers and vectors the same
/// whatever the current culture.
/// </summary>
[Collection("Godot")]
public class TextHelperTests
{
    [Fact]
    public void NameStyle_Variants_KeepTheirDocumentedOutputs()
    {
        NameStyle.Snake("Paddle1").Should().Be("paddle1");
        NameStyle.Snake("Page Up").Should().Be("page_up");
        NameStyle.Snake("LeftShoulder").Should().Be("left_shoulder");
        NameStyle.SnakeSeparateNumbers("Paddle1").Should().Be("paddle_1");
        NameStyle.SnakeSeparateNumbers("DpadUp").Should().Be("dpad_up");
        NameStyle.SentenceWords("HDHaptics").Should().Be("HD haptics");
        NameStyle.SentenceWords("TriggerRumble").Should().Be("Trigger rumble");
        NameStyle.TitleWords("TwoFingerDrag").Should().Be("Two Finger Drag");
        NameStyle.TitleWords("aim").Should().Be("Aim");
    }

    [Fact]
    public void Fmt_Vectors_ShowTheirComponents()
    {
        Fmt.VecTrimmed(new Vector4(0f, 0f, 1f, 0f), Fmt.Brief).Should().Be("(0, 0, 1)");
        Fmt.VecTrimmed(new Vector4(0.5f, 0f, 0f, 0f), Fmt.Brief).Should().Be("0.5");
        Fmt.Vec(new Vector4(0.5f, 1f, 0f, 0f), 2, Fmt.Fixed3).Should().Be("(0.500, 1.000)");
        Fmt.Vec(new Vector4(1f, 2f, 3f, 4f), 0, Fmt.Brief).Should().Be("(1, 2, 3, 4)");
        Fmt.Components(new Vector3(0.5f, 1f, 2f), 2, Fmt.Fixed4).Should().Be("0.5000, 1.0000");
        Fmt.CompactComponents(new Vector3(0.5f, 150f, 2000f), 3).Should().Be("0.500, 150.0, 2000");
    }

    [Fact]
    public void Fmt_CompactAndPercentages_KeepTheirRules()
    {
        Fmt.Compact(0.125).Should().Be("0.125");
        Fmt.Compact(12.5).Should().Be("12.50");
        Fmt.Compact(125).Should().Be("125.0");
        Fmt.Compact(1250).Should().Be("1250");
        Fmt.SignedCompact(0.25).Should().Be("+0.250");
        Fmt.SignedCompact(-0.25).Should().Be("-0.250");
        Fmt.SignedCompact(0).Should().Be("+0.000");
        Fmt.WholePercent(0.937f).Should().Be("93%", "a share is never rounded up to what it has not reached");
        Fmt.WholePercent(1.5f).Should().Be("100%");
        Fmt.Percent(0.125f, Fmt.Brief2).Should().Be("12.5%");
    }

    [Fact]
    public void Fmt_IgnoresTheCurrentCulture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Fmt.Num(1.5f, Fmt.Brief).Should().Be("1.5");
            Fmt.Percent(0.125f, Fmt.Brief2).Should().Be("12.5%");
            Fmt.Vec(new Vector4(0.5f, 1.25f, 0f, 0f), 2, Fmt.Fixed2).Should().Be("(0.50, 1.25)");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
