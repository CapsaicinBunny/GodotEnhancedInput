using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Users;

/// <summary>
/// A <see cref="HapticHandle"/>'s lifetime, as for the other handles: <see cref="HapticHandle.Stop"/> stops its
/// playback; disposing it stops the playback and the wrapper, after which every member throws; dropping it lets the
/// effect play on; its scope's end, its user's close and a disconnect of its device stop it, and a device that comes
/// back is not given the effect again. Haptic durations are finite: NaN and infinity are refused, in C# and GDScript.
/// </summary>
[Collection("Godot")]
public sealed class HapticHandleLifetimeTests
{
    private sealed class Motors : IHapticsOutput
    {
        public readonly List<string> Log = new();
        public void StartJoypad(int device, float weak, float strong, float seconds) => Log.Add($"start {device}");
        public void StopJoypad(int device) => Log.Add($"stop {device}");
        public void SetJoypadLight(int device, Color color) { }
        public void VibrateHandheld(int milliseconds, float amplitude) { }
    }

    private const string Pad = "DualSense Wireless Controller";

    private static (EnhancedInput Host, InputUser User, Motors Output) PadUser()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        host.NotifyJoypadConnection(0, true, "guid-0", "serial-0", Pad);
        var user = host.CreateUser(InputRoute.ForDevices(host.GetJoypadDevice(0)));
        var output = new Motors();
        user.Haptics.Output = output;
        return (host, user, output);
    }

    private static HapticEffect Long() => HapticEffect.Constant(0.5f, 0.5f, 30f);

    [Fact]
    public void Stop_StopsThisPlaybackOnly()
    {
        var (host, user, output) = PadUser();
        try
        {
            var a = user.Haptics.Play(Long());
            var b = user.Haptics.Play(Long());
            host.Tick(Rig.Dt);
            a.Stop();
            a.IsPlaying.Should().BeFalse();
            b.IsPlaying.Should().BeTrue();
            user.Haptics.Playing.Should().Equal(b);
            a.Stop();   // once: again does nothing
            a.Effect.Should().NotBeNull("a stopped handle is still readable");
            output.Log.Should().NotContain("stop 0", "the other playback still drives the motors");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void Dispose_StopsThePlayback_AndThenEveryMemberThrows()
    {
        var (host, user, output) = PadUser();
        try
        {
            var handle = user.Haptics.Play(Long(), loop: true);
            host.Tick(Rig.Dt);
            output.Log.Should().Contain("start 0");
            output.Log.Clear();

            handle.Dispose();
            user.Haptics.Playing.Should().BeEmpty("disposing stops the playback");
            output.Log.Should().Contain("stop 0");
            GodotObject.IsInstanceValid(handle).Should().BeFalse();
            Assert.Throws<ObjectDisposedException>(() => handle.IsPlaying);
            Assert.Throws<ObjectDisposedException>(() => handle.Effect);
            Assert.Throws<ObjectDisposedException>(() => handle.Device);
            Assert.Throws<ObjectDisposedException>(() => handle.IsLooping);
            Assert.Throws<ObjectDisposedException>(() => handle.Time);
            Assert.Throws<ObjectDisposedException>(() => handle.Strength);
            Assert.Throws<ObjectDisposedException>(() => handle.Strength = 0.5f);
            Assert.Throws<ObjectDisposedException>(() => handle.Stop());
            Assert.Throws<ObjectDisposedException>(() => handle.is_playing());
            handle.ToString().Should().EndWith(" (disposed handle)");
            handle.Dispose();   // twice: nothing
            user.Haptics.Stop(handle);   // a disposed handle has nothing left to stop
            host.Tick(Rig.Dt);
            output.Log.Should().NotContain("start 0");

            HapticHandle scoped;
            using (scoped = user.Haptics.Play(Long()))
                scoped.IsPlaying.Should().BeTrue();
            user.Haptics.Playing.Should().BeEmpty("using stops it");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void AScopeEndingAfterItsHandleWasDisposed_ReleasesTheRestWithoutThrowing()
    {
        var (host, user, _) = PadUser();
        try
        {
            var scope = user.CreateScope();
            var disposed = scope.PlayHaptic(Long(), loop: true);
            var kept = scope.PlayHaptic(Long(), loop: true);
            disposed.Dispose();
            scope.PlayHaptic(Long()).Should().NotBeNull("keeping another handle walks the kept ones, the disposed one too");
            scope.Release();
            kept.IsPlaying.Should().BeFalse("the scope's end stops what it keeps");
            user.Haptics.Playing.Should().BeEmpty();
        }
        finally { host.Free(); }
    }

    [Fact]
    public void DroppingTheHandle_LetsThePlaybackGoOn()
    {
        var (host, user, output) = PadUser();
        try
        {
            static void PlayAndDrop(InputUser user) => user.Haptics.Play(Long(), loop: true);
            PlayAndDrop(user);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            output.Log.Clear();
            host.Tick(1.0);   // past the refresh: the motors are commanded again
            user.Haptics.Playing.Should().ContainSingle().Which.IsPlaying.Should().BeTrue();
            output.Log.Should().Contain("start 0");
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ClosingTheUser_StopsIt_AndTheHandleStaysReadable()
    {
        var (host, user, output) = PadUser();
        try
        {
            var handle = user.Haptics.Play(Long(), loop: true);
            host.Tick(Rig.Dt);
            output.Log.Clear();
            user.Close();
            handle.IsPlaying.Should().BeFalse();
            output.Log.Should().Contain("stop 0");
            handle.IsLooping.Should().BeTrue("not disposed: its members still answer");
            handle.Stop();
        }
        finally { host.Free(); }
    }

    [Theory]
    [InlineData(0)]   // the pad comes back at its index
    [InlineData(2)]   // under another index
    public void ADisconnect_StopsWhatPlaysOnThePad_AndItDoesNotResumeOnReconnect(int index)
    {
        var (host, user, output) = PadUser();
        try
        {
            var pad = host.GetJoypadDevice(0);
            var aimed = user.Haptics.Play(pad, Long(), loop: true);
            var everywhere = user.Haptics.Play(Long(), loop: true);
            host.Tick(Rig.Dt);
            output.Log.Should().Contain("start 0");

            host.NotifyJoypadConnection(0, false);
            aimed.IsPlaying.Should().BeFalse("the device it was aimed at left");
            everywhere.IsPlaying.Should().BeTrue("an effect for every device goes on, on the devices the user still has");

            host.NotifyJoypadConnection(index, true, "guid-0", "serial-0", Pad);
            pad.IsDeviceConnected.Should().BeTrue();
            pad.Index.Should().Be(index);
            user.Haptics.Rumble(pad, 0f, 0f, 1f).Should().NotBeNull("the pad is the user's again");
            output.Log.Clear();
            for (int i = 0; i < 4; i++) host.Tick(0.25);
            output.Log.Should().NotContain($"start {index}", "neither effect resumes on the pad that came back");
            aimed.IsPlaying.Should().BeFalse();
            user.Haptics.Playing.Should().Contain(everywhere);

            var fresh = user.Haptics.Play(Long());
            host.Tick(Rig.Dt);
            output.Log.Should().Contain($"start {index}", "an effect started again reaches it");
            fresh.Stop();
        }
        finally { host.Free(); }
    }

    private sealed class Gloves : InputBackend
    {
        public readonly List<string> Calls = new();
        public override string Name => "gloves";
        public override void Attached() => Connect();
        public void Connect() => AddDevice("glove", 0, "Glove", "glove-guid");
        public void Disconnect() => RemoveDevice("glove", 0);
        public override void Rumble(InputDeviceInfo device, float weak, float strong, float seconds)
            => Calls.Add(weak > 0f || strong > 0f ? "rumble" : "stop");
    }

    [Fact]
    public void ABackendDeviceThatReconnects_IsNotGivenTheEffectsAgain()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var gloves = new Gloves();
        try
        {
            host.AddBackend(gloves);
            var glove = Assert.Single(host.Devices, d => d.Backend == gloves);
            var user = host.CreateUser(InputRoute.ForDevices(glove));
            var aimed = user.Haptics.Play(glove, Long(), loop: true);
            var everywhere = user.Haptics.Play(Long(), loop: true);
            host.Tick(Rig.Dt);
            gloves.Calls.Should().Contain("rumble");

            gloves.Disconnect();
            aimed.IsPlaying.Should().BeFalse();
            everywhere.IsPlaying.Should().BeTrue();
            gloves.Connect();
            var back = Assert.Single(host.Devices, d => d.Backend == gloves && d.IsDeviceConnected);
            var probe = user.Haptics.Rumble(back, 0.1f, 0.1f, 1f);
            probe.Should().NotBeNull("the glove is the user's again");
            probe.Stop();
            gloves.Calls.Clear();
            for (int i = 0; i < 4; i++) host.Tick(0.25);
            gloves.Calls.Should().NotContain("rumble", "nothing resumes on the glove that came back");
        }
        finally { host.Free(); }
    }

    // ------------------------------------------------------------------
    //  Durations are finite
    // ------------------------------------------------------------------

    public static TheoryData<float> NotFinite => new() { float.NaN, float.PositiveInfinity, float.NegativeInfinity };

    [Theory]
    [MemberData(nameof(NotFinite))]
    public void ARumbleOfNoFiniteLength_IsRefused(float seconds)
    {
        var (host, user, output) = PadUser();
        try
        {
            var pad = host.GetJoypadDevice(0);
            Assert.Throws<ArgumentOutOfRangeException>(() => user.Haptics.Rumble(0.5f, 0.5f, seconds)).ParamName.Should().Be("seconds");
            Assert.Throws<ArgumentOutOfRangeException>(() => user.Haptics.Rumble(pad, 0.5f, 0.5f, seconds));
            host.Tick(Rig.Dt);
            user.Haptics.Playing.Should().BeEmpty();
            output.Log.Should().BeEmpty();
            user.Haptics.rumble(0.5f, 0.5f, seconds).Should().BeNull("GDScript: an error, and null");
            user.Haptics.rumble_on(pad, 0.5f, 0.5f, seconds).Should().BeNull();
            user.Haptics.Playing.Should().BeEmpty();

            user.Haptics.Rumble(0.5f, 0.5f, 0f).IsLooping.Should().BeFalse("0 is still until stopped");
            user.Haptics.Playing.Should().ContainSingle();
        }
        finally { host.Free(); }
    }

    [Theory]
    [InlineData(nameof(HapticEffect.Duration), float.NaN)]
    [InlineData(nameof(HapticEffect.Duration), float.PositiveInfinity)]
    [InlineData(nameof(HapticEffect.Duration), float.NegativeInfinity)]
    [InlineData(nameof(HapticEffect.Attack), float.NaN)]
    [InlineData(nameof(HapticEffect.Release), float.PositiveInfinity)]
    [InlineData(nameof(HapticEffect.Gap), float.NaN)]
    public void AnEffectWithADurationThatIsNotFinite_IsRefused(string property, float value)
    {
        var (host, user, _) = PadUser();
        try
        {
            var pad = host.GetJoypadDevice(0);
            var effect = HapticEffect.Constant(0.5f, 0.5f, 0.2f);
            typeof(HapticEffect).GetProperty(property)!.SetValue(effect, value);
            var jump = Make.Action("jump");
            Assert.Throws<ArgumentOutOfRangeException>(() => user.Haptics.Play(effect)).ParamName.Should().Be("effect");
            Assert.Throws<ArgumentOutOfRangeException>(() => user.Haptics.Play(pad, effect));
            Assert.Throws<ArgumentOutOfRangeException>(() => user.Haptics.Play(effect, loop: true));
            Assert.Throws<ArgumentOutOfRangeException>(() => user.Haptics.Bind(jump, ActionEvents.Triggered, effect));
            var scope = user.CreateScope();
            Assert.Throws<ArgumentOutOfRangeException>(() => scope.PlayHaptic(effect));
            user.Haptics.Playing.Should().BeEmpty();

            user.Haptics.play(effect, 1f, false).Should().BeNull("GDScript: an error, and null");
            user.Haptics.play_on(pad, effect, 1f, true).Should().BeNull();
            scope.play_haptic(effect, 1f, false).Should().BeNull();
            user.Haptics.ScriptCall<ActionSubscription>("bind", Variant.From(jump), Variant.From("triggered"), effect, 1f).Should().BeNull();
            user.Haptics.Playing.Should().BeEmpty();
            scope.Release();
        }
        finally { host.Free(); }
    }
}
