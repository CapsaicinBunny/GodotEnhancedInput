using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests;

[Collection("Godot")]
public sealed class RuntimeOutputTeardownTests(EngineFixture fixture)
{
    [Fact]
    public void FreeingAHost_StopsCustomForceBeforeDetachingItsBackend()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var backend = new TestWheel();
        try
        {
            host.AddBackend(backend);
            var runtime = host.GetPlayer(0);
            host.AssignDevice(runtime, backend.Device);
            runtime.SetForceFeedback(new ForceFeedback { Spring = 0.5f });
            Assert.Equal(0.5f, backend.LastSpring);

            host.Free();

            Assert.Equal(0f, backend.LastSpringAtDetach);
        }
        finally { if (GodotObject.IsInstanceValid(host)) host.Free(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHostLeaving_ReleasesItsMirrorsAndKeepsTheOtherHostsContributions(bool exitTree)
    {
        const string onlyFirst = "gei_teardown_first";
        const string shared = "gei_teardown_shared";
        var initialHost = EnhancedInput.Instance;
        var first = new EnhancedInput { TickMode = TickMode.Manual };
        var second = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            if (exitTree)
            {
                fixture.Tree.Root.AddChild(first);
                first.TickMode = TickMode.Manual;
                first.ReleaseStuckInput = false;
            }
            var firstRuntime = first.GetPlayer(0);
            var secondRuntime = second.GetPlayer(0);
            var firstOnlyAction = MirroredAction(onlyFirst);
            var sharedAction = MirroredAction(shared);
            firstRuntime.AddContext(Make.Context("both", Make.Bind(firstOnlyAction, Key.K), Make.Bind(sharedAction, Key.K)));
            secondRuntime.AddContext(Make.Context("shared", Make.Bind(sharedAction, Key.J)));
            using var pressFirst = Rig.KeyEvent(Key.K, true);
            using var pressSecond = Rig.KeyEvent(Key.J, true);
            firstRuntime.FeedEvent(pressFirst);
            secondRuntime.FeedEvent(pressSecond);
            first.Tick(Rig.Dt);
            second.Tick(Rig.Dt);
            Assert.True(Input.IsActionPressed(onlyFirst));
            Assert.True(Input.IsActionPressed(shared));

            if (exitTree) fixture.Tree.Root.RemoveChild(first);
            else first.Free();

            Assert.False(Input.IsActionPressed(onlyFirst));
            Assert.True(Input.IsActionPressed(shared));

            if (exitTree)
            {
                fixture.Tree.Root.AddChild(first);
                first.ReleaseStuckInput = false;
                using var pressAgain = Rig.KeyEvent(Key.K, true);
                firstRuntime.FeedEvent(pressAgain);
                first.Tick(Rig.Dt);
                Assert.True(Input.IsActionPressed(onlyFirst));
            }
        }
        finally
        {
            if (GodotObject.IsInstanceValid(first)) first.Free();
            second.Free();
            InputMapBridge.ReleaseAll();
            if (InputMap.HasAction(onlyFirst)) InputMap.EraseAction(onlyFirst);
            if (InputMap.HasAction(shared)) InputMap.EraseAction(shared);
            typeof(EnhancedInput).GetProperty(nameof(EnhancedInput.Instance))!.GetSetMethod(nonPublic: true)!
                .Invoke(null, new object[] { initialHost });
        }
    }

    [Fact]
    public void AFailedStop_DoesNotSkipPersistentForceOrTheNextDevice()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        var output = new TestPadOutput();
        try
        {
            for (int id = 0; id < 2; id++)
                host.NotifyJoypadConnection(id, true, $"host-output-{id}", $"host-serial-{id}", "Xbox Wireless Controller");
            var runtime = host.GetPlayer(0);
            runtime.HapticsOutput = output;
            host.AssignJoypad(runtime, 0);
            host.AssignJoypad(runtime, 1);
            runtime.SetForceFeedback(new ForceFeedback { Spring = 0.5f });
            runtime.Rumble(0.6f, 0.6f, 10f);
            host.Tick(Rig.Dt);
            Assert.Equal(2, output.ActiveMotors.Count);
            Assert.Equal(0.5f, output.Spring[0]);
            Assert.Equal(0.5f, output.Spring[1]);

            output.ThrowOnStop = true;
            var exception = Record.Exception(runtime.ReleaseAllHapticOutputs);

            Assert.Equal(0f, output.Spring[0]);
            Assert.Equal(0f, output.Spring[1]);
            Assert.DoesNotContain(1, output.ActiveMotors);
            Assert.Null(exception);
        }
        finally { output.ThrowOnStop = false; host.Free(); }
    }

    [Fact]
    public void RecompilingWithoutAContext_ReleasesItsMirroredAction()
    {
        using var rig = new Rig();
        const string target = "gei_teardown_context";
        var action = MirroredAction(target);
        var context = Make.Context("temporary", Make.Bind(action, Key.K));
        try
        {
            rig.Add(context).Press(Key.K).Tick();
            Assert.True(Input.IsActionPressed(target));
            rig.Player.RemoveContext(context);
            rig.Tick();
            Assert.False(Input.IsActionPressed(target));
            var retained = (HashSet<EnhancedInputAction>)typeof(InputPlayer)
                .GetField("_mirrored", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(rig.Player)!;
            Assert.DoesNotContain(action, retained);
        }
        finally
        {
            InputMapBridge.Forget(rig.Player);
            if (InputMap.HasAction(target)) InputMap.EraseAction(target);
        }
    }

    private static EnhancedInputAction MirroredAction(string name)
    {
        var action = Make.Action(name);
        action.MirrorToInputMap = name;
        return action;
    }

    private sealed class TestWheel : InputBackend
    {
        public override string Name => "Teardown wheel";
        public InputDeviceInfo Device { get; private set; }
        public float LastSpring { get; private set; }
        public float LastSpringAtDetach { get; private set; } = float.NaN;
        public override void Attached() => Device = AddDevice("wheel", 0, Name, "teardown-wheel");
        public override void Detached() => LastSpringAtDetach = LastSpring;
        public override void SetForceFeedback(InputDeviceInfo device, ForceFeedback force) => LastSpring = force.Spring;
    }

    private sealed class TestPadOutput : IHapticsOutput, IForceFeedbackOutput
    {
        public readonly Dictionary<int, float> Spring = new();
        public readonly HashSet<int> ActiveMotors = new();
        public bool ThrowOnStop { get; set; }
        public void StartJoypad(int device, float weak, float strong, float seconds) => ActiveMotors.Add(device);
        public void StopJoypad(int device)
        {
            if (ThrowOnStop && device == 0) throw new InvalidOperationException("Simulated device transport failure");
            ActiveMotors.Remove(device);
        }
        public void SetJoypadLight(int device, Color color) { }
        public void VibrateHandheld(int milliseconds, float amplitude) { }
        public void SetForceFeedback(int device, ForceFeedback force) => Spring[device] = force.Spring;
    }
}
