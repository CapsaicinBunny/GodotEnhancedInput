using System;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// The integer range 1.0.0-alpha.6 set: <see cref="ActionValue.FromInt"/> keeps whole numbers within
/// ±<see cref="EnhancedInputAction.IntegerLimit"/> (2^24, every one exact in a float lane) and saturates beyond it, and
/// an Integer action rounds and saturates whatever reaches it (an injected float, a GDScript int past 32 bits) and reads
/// the same in C# and GDScript. (Which types each kind converts to is ValueTests.TheAsReaders_FollowTheKind_AndRawIsUnchecked;
/// AsInt's own rounding is ValueCoverageTests.AsInt_RoundsHalfAwayFromZero_AndSaturates.)
/// </summary>
[Collection("Godot")]
public sealed class ActionValueRangeTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, -1)]
    [InlineData(16_777_215, 16_777_215)]
    [InlineData(-16_777_215, -16_777_215)]
    [InlineData(16_777_216, 16_777_216)]
    [InlineData(-16_777_216, -16_777_216)]
    [InlineData(16_777_217, 16_777_216)]
    [InlineData(-16_777_217, -16_777_216)]
    [InlineData(int.MaxValue, 16_777_216)]
    [InlineData(int.MinValue, -16_777_216)]
    public void FromInt_KeepsEveryWholeNumberWithinTheLimit_AndSaturatesBeyondIt(int input, int expected)
    {
        Assert.Equal(1 << 24, EnhancedInputAction.IntegerLimit);
        var value = ActionValue.FromInt(input);
        Assert.Equal(ActionValueKind.Integer, value.Kind);
        Assert.Equal(expected, value.AsInt());
        Assert.Equal((float)expected, value.AsFloat());
        Assert.Equal(expected != 0, value.AsBool());
        Assert.Equal(new Vector4(expected, 0f, 0f, 0f), value.Raw);
    }

    private static UserRig IntegerRig(string name, out EnhancedInputAction count)
    {
        count = EnhancedInputAction.Integer(name);
        var rig = new UserRig();
        rig.Add(Make.Context("range_ctx", Make.Bind(count, InputSource.ForVirtual("unused")))).Tick();
        return rig;
    }

    [Theory]
    [InlineData(1e9f, 16_777_216)]
    [InlineData(float.NegativeInfinity, -16_777_216)]
    [InlineData(2.5f, 3)]
    [InlineData(-2.5f, -3)]
    [InlineData(16_777_215f, 16_777_215)]
    [InlineData(float.NaN, 0)]
    public void AnInjectedFloat_IsRoundedAndSaturatedByTheIntegerAction(float injected, int expected)
    {
        using var rig = IntegerRig("range_count", out var count);
        rig.User.Inject(count, injected);
        rig.Tick();
        Assert.Equal(expected, rig.User.Read<int>(count));
        Assert.Equal((float)expected, rig.User.Read<float>(count));
        Assert.Equal(expected != 0, rig.User.Read<bool>(count));
        Assert.Equal(expected, rig.User.Read(count).AsInt());
        // A number, never a vector: the action's Read refuses the vector types its kind does not have.
        Assert.Throws<InvalidCastException>(() => rig.User.Read<Vector2>(count));
        Assert.False(rig.User.TryRead<Vector2>(count, out _, out var status));
        Assert.Equal(ReadStatus.Incompatible, status);
    }

    private const string Source = """
        extends RefCounted

        func inject(user, action, value) -> bool:
            return user.inject(action, value)

        func read(user, action) -> Array:
            return [user.get_int(action), user.get_float(action), user.get_bool(action)]
        """;

    [Theory]
    [InlineData(1L << 40, 16_777_216)]
    [InlineData(-(1L << 40), -16_777_216)]
    [InlineData((long)int.MaxValue + 1, 16_777_216)]
    [InlineData(16_777_215L, 16_777_215)]
    [InlineData(-7L, -7)]
    public void AGdscriptInt_PastThirtyTwoBits_SaturatesAtTheLimit_AsInCSharp(long injected, int expected)
    {
        using var rig = IntegerRig("range_gd", out var count);
        var script = new GDScript { SourceCode = Source };
        Assert.Equal(Error.Ok, script.Reload());
        var runner = new RefCounted();
        runner.SetScript(script);
        Assert.True(runner.Call("inject", rig.User, count, injected).AsBool());
        rig.Tick();
        var r = runner.Call("read", rig.User, count).AsGodotArray();
        Assert.Equal(expected, r[0].AsInt64());
        Assert.Equal(expected, r[1].AsDouble());
        Assert.Equal(expected != 0, r[2].AsBool());
        Assert.Equal(expected, rig.User.Read<int>(count));   // C# reads the same
    }

    [Fact]
    public void ADigitalValuesAsFloat_IsItsStrength_WhereTheActionsReadFloat_IsZeroOrOne()
    {
        // The documented difference (ActionValue.AsFloat): Read<float> asks "is it on", AsFloat gives the number.
        var press = EnhancedInputAction.Create("range_press");
        using var rig = new UserRig();
        rig.Add(Make.Context("range_ctx", Make.Bind(press, InputSource.ForVirtual("unused")))).Tick();
        rig.User.Inject(press, 0.4f);
        rig.Tick();
        Assert.Equal(1f, rig.User.Read<float>(press));
        Assert.Equal(0.4f, rig.User.Read(press).AsFloat(), 5);
    }
}
