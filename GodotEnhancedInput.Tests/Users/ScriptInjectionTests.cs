using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// #38: GDScript injects structured samples as dictionaries with the keys its getters return, so a value read can be
/// injected back as it is, and gets what C# gets.
/// </summary>
[Collection("Godot")]
public sealed class ScriptInjectionTests
{
    private static (EnhancedInput Host, InputUser User) Host(params EnhancedInputAction[] actions)
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var user = host.CreateUser(InputRoute.Manual());
        var bindings = new ActionBinding[actions.Length];
        for (int i = 0; i < actions.Length; i++) bindings[i] = Make.Bind(actions[i], InputSource.Nothing());
        user.PushContext(Make.Context("C", bindings));
        return (host, user);
    }

    [Fact]
    public void EveryStructuredKind_RoundTripsThroughItsDictionary()
    {
        var samples = new (ActionValueKind Kind, ActionValue Value, string Getter)[]
        {
            (ActionValueKind.Pose3D, ActionValue.FromPose(new InputPose { Position = new Vector3(1, 2, 3), Rotation = new Quaternion(Vector3.Up, 0.5f), LinearVelocity = Vector3.Right, Tracking = TrackingFlags.Position | TrackingFlags.Rotation | TrackingFlags.LinearVelocity }), "get_pose"),
            (ActionValueKind.Pose2D, ActionValue.FromPose2D(new InputPose2D { Position = new Vector2(4, 5), Heading = 0.25f, Tracking = TrackingFlags.Position | TrackingFlags.Rotation }), "get_pose2d"),
            (ActionValueKind.Ray3D, ActionValue.FromRay(new Vector3(0, 1, 0), new Vector3(0, 0, -1)), "get_ray"),
            (ActionValueKind.TouchContact, ActionValue.FromTouch(new TouchContact { FingerId = 2, Position = new Vector2(10, 20), Delta = new Vector2(1, 1), Pressure = 0.5f, Phase = ContactPhase.Moved }), "get_touch"),
            (ActionValueKind.PenSample, ActionValue.FromPen(new PenSample { Position = new Vector2(3, 4), Pressure = 0.7f, Tilt = new Vector2(0.1f, 0.2f), InContact = true }), "get_pen"),
        };
        foreach (var (kind, sample, getter) in samples)
        {
            var source = EnhancedInputAction.Create("source", kind);
            var copy = EnhancedInputAction.Create("copy", kind);
            var (host, user) = Host(source, copy);
            try
            {
                user.Inject(source, sample);
                host.Tick(Rig.Dt);
                var original = user.Read(source);   // inject lasts one tick: read it now
                var data = user.Call(getter, source);
                Assert.Equal(Variant.Type.Dictionary, data.VariantType);
                Assert.True(user.Call("inject", copy, data).AsBool(), $"{kind}: injecting what {getter} returned");
                host.Tick(Rig.Dt);
                var read = user.Read(copy);
                Assert.True(read.IsPresent, $"{kind}: present");
                Assert.True(original.IsValid == read.IsValid, $"{kind}: valid {original.IsValid} vs {read.IsValid}");
                Assert.True(original.IsActuated == read.IsActuated, $"{kind}: actuated {original.IsActuated} vs {read.IsActuated}");
                Assert.True(original.Raw.IsEqualApprox(read.Raw), $"{kind}: {original.Raw} vs {read.Raw}");
                Assert.True(original.Lane1.IsEqualApprox(read.Lane1), $"{kind}: second lane");
            }
            finally { host.Free(); }
        }
    }

    [Fact]
    public void ADictionary_FillsMissingKeys_AndCanSayAbsent()
    {
        var hand = EnhancedInputAction.Create("hand", ActionValueKind.Pose3D);
        var touch = EnhancedInputAction.Create("touch", ActionValueKind.TouchContact);
        var (host, user) = Host(hand, touch);
        try
        {
            var held = user.Call("begin_injection", hand, new Godot.Collections.Dictionary { ["position"] = new Vector3(0, 1, 0), ["timestamp"] = 2.5 }).As<InjectionHandle>();
            Assert.True(held.IsActive);
            Assert.True(user.Call("inject", touch, new Godot.Collections.Dictionary { ["position"] = new Vector2(5, 5), ["phase"] = "Began" }).AsBool());
            host.Tick(Rig.Dt);
            var pose = user.Read<InputPose>(hand);
            Assert.Equal(new Vector3(0, 1, 0), pose.Position);
            Assert.Equal(Quaternion.Identity, pose.Rotation);
            Assert.Equal(TrackingState.Tracked, pose.State);   // position and rotation tracked unless "tracking" says otherwise
            Assert.Equal(2.5, user.Read(hand).Sample.TimestampSeconds, 6);
            Assert.True(user.Read<TouchContact>(touch).IsDown);

            Assert.True(held.Call("update", new Godot.Collections.Dictionary { ["present"] = false }).AsBool());
            host.Tick(Rig.Dt);
            Assert.False(user.Read(hand).IsPresent);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ADictionary_ForAKindThatTakesNone_IsAnError()
    {
        var jump = Make.Action("jump");
        var skeleton = EnhancedInputAction.Create("skeleton", ActionValueKind.Skeleton);
        var touch = EnhancedInputAction.Create("touch", ActionValueKind.TouchContact);
        var (host, user) = Host(jump, skeleton, touch);
        try
        {
            Assert.False(user.Call("inject", jump, new Godot.Collections.Dictionary()).AsBool());
            Assert.False(user.Call("inject", skeleton, new Godot.Collections.Dictionary()).AsBool());
            Assert.False(user.Call("inject", touch, new Godot.Collections.Dictionary { ["phase"] = "Sideways" }).AsBool());
            Assert.False(user.Call("inject", touch, new Godot.Collections.Dictionary { ["phase"] = "42" }).AsBool());   // a number spelled out is no phase name
            Assert.False(user.Call("inject", touch, new Godot.Collections.Dictionary { ["phase"] = "1" }).AsBool());    // not even a defined one
            Assert.True(user.Call("inject", touch, new Godot.Collections.Dictionary { ["phase"] = (int)ContactPhase.Moved }).AsBool());   // its number as an int is
            Assert.False(user.Call("inject", jump, new Godot.Collections.Dictionary { ["present"] = false }).AsBool());   // still not a dictionary kind
            host.Tick(Rig.Dt);
            Assert.False(user.Read(jump).IsNonZero);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ARayWithoutOrigin_AndATouchWithoutVelocity_RoundTripAsTheyWere()
    {
        var aim = EnhancedInputAction.Create("aim", ActionValueKind.Ray3D);
        var aimCopy = EnhancedInputAction.Create("aim_copy", ActionValueKind.Ray3D);
        var touch = EnhancedInputAction.Create("touch", ActionValueKind.TouchContact);
        var touchCopy = EnhancedInputAction.Create("touch_copy", ActionValueKind.TouchContact);
        var (host, user) = Host(aim, aimCopy, touch, touchCopy);
        try
        {
            user.Inject(aim, ActionValue.FromRay(Vector3.Zero, Vector3.Forward, hasOrigin: false));
            user.Inject(touch, ActionValue.FromTouch(new TouchContact { FingerId = 1, Position = new Vector2(3, 3), Phase = ContactPhase.Began }));
            host.Tick(Rig.Dt);
            var ray = user.Read(aim);
            var contact = user.Read<TouchContact>(touch);
            Assert.True(user.Call("inject", aimCopy, user.Call("get_ray", aim)).AsBool());
            Assert.True(user.Call("inject", touchCopy, user.Call("get_touch", touch)).AsBool());
            host.Tick(Rig.Dt);
            Assert.True(user.Read<InputRay>(aimCopy).HasOrigin == false, "a direction-only ray stays one");
            Assert.Equal(ray.IsActuated, user.Read(aimCopy).IsActuated);
            Assert.Equal(contact.VelocityValid, user.Read<TouchContact>(touchCopy).VelocityValid);
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AFieldOfTheWrongTypeOrAnImpossibleValue_IsAnError()
    {
        var hand = EnhancedInputAction.Create("hand", ActionValueKind.Pose3D);
        var touch = EnhancedInputAction.Create("touch", ActionValueKind.TouchContact);
        var (host, user) = Host(hand, touch);
        try
        {
            Godot.Collections.Dictionary D(string key, Variant value) => new() { [key] = value };
            foreach (var bad in new[]
            {
                D("position", "invalid"), D("rotation", 12), D("tracking", -1), D("tracking", 1 << 20), D("tracking", 1L << 32), D("timestamp", -100),
                D("timestamp", double.NaN), D("linear_velocity", new Vector2(1, 1)), D("present", "no"),
            })
                Assert.False(user.Call("inject", hand, bad).AsBool(), $"{bad}");
            Assert.False(user.Call("inject", touch, D("finger", 1.5)).AsBool());
            Assert.False(user.Call("inject", touch, D("pressure", "hard")).AsBool());
            host.Tick(Rig.Dt);
            Assert.False(user.Read(hand).IsPresent, "nothing was injected");

            // Missing keys and nulls keep their neutral values; ints are numbers.
            Assert.True(user.Call("inject", hand, new Godot.Collections.Dictionary { ["position"] = new Vector3(1, 2, 3), ["rotation"] = default(Variant), ["timestamp"] = 2 }).AsBool());
            host.Tick(Rig.Dt);
            Assert.Equal(new Vector3(1, 2, 3), user.Read<InputPose>(hand).Position);
        }
        finally { host.Free(); }
    }
    [Fact]
    public void PlainNumbers_ForAStructuredAction_AreAnError_AsBeginInjectionSays()
    {
        var hand = EnhancedInputAction.Create("hand", ActionValueKind.Pose3D);
        var option = EnhancedInputAction.Create("option", ActionValueKind.Enum);
        var (host, user) = Host(hand, option);
        try
        {
            Assert.Equal(Variant.Type.Nil, user.Call("begin_injection", hand, 1.0).VariantType);
            foreach (var numbers in new Variant[] { 1.0, true, new Vector3(0, 1, 0), Quaternion.Identity })
                Assert.False(user.Call("inject", hand, numbers).AsBool(), $"inject reports {numbers} it ignores, as begin_injection does");
            Assert.True(user.Call("inject", option, 2).AsBool(), "an option takes a number");
            host.Tick(Rig.Dt);
            Assert.False(user.Read(hand).IsPresent, "nothing was injected");
        }
        finally { host.Free(); }
    }
    [Fact]
    public void AnIntPast32Bits_IsAnError_NotCutToItsLowBits()
    {
        var touch = EnhancedInputAction.Create("touch", ActionValueKind.TouchContact);
        var (host, user) = Host(touch);
        try
        {
            long past = 1L << 32;
            Assert.False(user.Call("inject", touch, new Godot.Collections.Dictionary { ["phase"] = past | (int)ContactPhase.Moved }).AsBool(), "no phase");
            Assert.False(user.Call("inject", touch, new Godot.Collections.Dictionary { ["finger"] = past | 3 }).AsBool(), "no finger id");
            Assert.False(user.Call("clear_input_with_reason", past | (int)InputEndReason.FocusLost).AsBool(), "no end reason");
            Assert.False(user.Call("cancel_virtual_control_with_reason", "stick", past | (int)InputEndReason.FocusLost).AsBool(), "no end reason");
            host.Tick(Rig.Dt);
            Assert.False(user.Read(touch).IsPresent, "nothing was injected");
            Assert.True(user.Call("clear_input_with_reason", (int)InputEndReason.FocusLost).AsBool());
        }
        finally { host.Free(); }
    }
}
