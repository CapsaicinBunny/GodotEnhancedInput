using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// #39: what a read gives and why — a usable (possibly neutral) value, no state, an absent or unusable structured value,
/// or a type that does not fit — through <c>TryRead(action, out value, out status)</c> on users and frames.
/// </summary>
[Collection("Godot")]
public sealed class ValuePresenceTests
{
    private sealed class Payload : ICustomInputPayload
    {
        public string TypeId => "test.presence/v1";
        public System.Text.Json.Nodes.JsonNode ToJson() => new System.Text.Json.Nodes.JsonObject();
        public Variant ToVariant() => default;
    }

    [Fact]
    public void ReadStatus_TellsTheCasesApart()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var jump = Make.Action("jump");
            var hand = EnhancedInputAction.Create("hand", ActionValueKind.Pose3D);
            var glove = EnhancedInputAction.Create("glove", ActionValueKind.Custom);
            var unbound = Make.Action("unbound");
            var user = host.CreateUser(InputRoute.Manual());
            user.PushContext(Make.Context("C", Make.Bind(jump, Key.Space), Make.Bind(hand, InputSource.Nothing()), Make.Bind(glove, InputSource.Nothing())));
            host.Tick(Rig.Dt);

            Assert.True(user.TryRead(jump, out bool pressed, out var status));
            Assert.Equal(ReadStatus.Value, status);   // an idle button reads false, and that is a value
            Assert.False(pressed);

            Assert.False(user.TryRead(unbound, out bool _, out status));
            Assert.Equal(ReadStatus.NoState, status);

            Assert.False(user.TryRead(hand, out InputPose _, out status));
            Assert.Equal(ReadStatus.Absent, status);

            user.Inject(glove, ActionValue.FromCustom(null, ActionValueFlags.Present));   // there, but nothing in it
            host.Tick(Rig.Dt);
            Assert.False(user.TryRead(glove, out Payload _, out status));
            Assert.Equal(ReadStatus.Invalid, status);

            Assert.False(user.TryRead(jump, out Vector2 _, out status));
            Assert.Equal(ReadStatus.Incompatible, status);
            Assert.False(user.TryRead(jump, out double _, out status));
            Assert.Equal(ReadStatus.NotSupported, status);

            host.PublishFrames(InputLoop.Process);
            Assert.True(user.Process.TryRead(jump, out bool _, out status));
            Assert.Equal(ReadStatus.Value, status);

            user.Close();
            Assert.False(user.TryRead(jump, out bool _, out status));
            Assert.Equal(ReadStatus.NoState, status);
        }
        finally { host.Free(); }
    }
}
