using System.Diagnostics;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// The supported workload (docs/limits.md, "Supported workload"): no count is refused, and at the stated sizes
/// everything still works and a tick stays far from a frame budget gone wrong (a quadratic path would take seconds).
/// The bound is coarse on purpose (debug build, shared CI machines); the benchmarks measure the real cost.
/// </summary>
[Collection("Godot")]
public class SupportedWorkloadTests
{
    public const int Actions = 10_000;
    public const int UsersCount = 32;
    public const int BindingsPerUser = 1_000;
    public const int BackendDevices = 256;
    private const double TickBudgetSeconds = 0.5;

    private static double TimeOneTick(System.Action tick)
    {
        tick();   // compile plans, warm caches
        tick();
        var watch = Stopwatch.StartNew();
        tick();
        return watch.Elapsed.TotalSeconds;
    }

    [Fact]
    public void ThePage_StatesTheSizesTheseTestsRun()
    {
        var dir = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "docs", "toc.yml"))) dir = dir.Parent;
        string page = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!.FullName, "docs", "limits.md"));
        string N(int n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        page.Should().Contain($"| Actions in one context, all bound | {N(Actions)} |");
        page.Should().Contain($"| Local users, each with its own context | {N(UsersCount)} |");
        page.Should().Contain($"| Active bindings per user | {N(BindingsPerUser)} ({N(UsersCount * BindingsPerUser)} in all) |");
        page.Should().Contain($"| Devices from one backend | {N(BackendDevices)} |");
    }

    [Fact]
    public void TenThousandActions_InOneContext_Work()
    {
        var actions = new EnhancedInputAction[Actions];
        var bindings = new ActionBinding[Actions];
        var keys = new[] { Key.A, Key.B, Key.C, Key.D, Key.E, Key.F, Key.G, Key.H };
        for (int i = 0; i < Actions; i++)
        {
            actions[i] = Make.Action($"a{i}");
            bindings[i] = Make.Bind(actions[i], keys[i % keys.Length]);
        }
        using var rig = new Rig().Add(Make.Context("big", bindings));
        rig.Press(Key.C);
        double seconds = TimeOneTick(() => rig.Tick());
        rig.Player.IsTriggered(actions[2]).Should().BeTrue();
        rig.Player.IsTriggered(actions[3]).Should().BeFalse();
        seconds.Should().BeLessThan(TickBudgetSeconds);
    }

    [Fact]
    public void ThirtyTwoUsers_WithAThousandBindingsEach_Work()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        try
        {
            var actions = new EnhancedInputAction[BindingsPerUser];
            for (int i = 0; i < BindingsPerUser; i++) actions[i] = Make.Action($"u{i}");
            var users = new List<InputUser>();
            for (int u = 0; u < UsersCount; u++)
            {
                var bindings = new ActionBinding[BindingsPerUser];
                for (int i = 0; i < BindingsPerUser; i++) bindings[i] = Make.Bind(actions[i], InputSource.ForJoyButton((JoyButton)(i % 16), u));
                var user = host.CreateUser(InputRoute.Manual());
                user.PushContext(Make.Context($"user{u}", bindings));
                users.Add(user);
            }
            users[31].Feed(new InputEventJoypadButton { Device = 31, ButtonIndex = JoyButton.B, Pressed = true, Pressure = 1f });
            double seconds = TimeOneTick(() => host.Tick(Rig.Dt));
            users[31].IsTriggered(actions[1]).Should().BeTrue();
            users[0].IsTriggered(actions[1]).Should().BeFalse();
            seconds.Should().BeLessThan(TickBudgetSeconds);
        }
        finally { host.Free(); }
    }

    private sealed class ManyDevices : InputBackend
    {
        public override string Name => "many";
        public override void Attached()
        {
            for (int i = 0; i < BackendDevices; i++) AddDevice("knob", i, $"Knob {i}", $"knob-{i}");
        }
        public void Turn(int index, float value) => SetControl("knob", index, "turn", value);
    }

    [Fact]
    public void TwoHundredFiftySixBackendDevices_Work()
    {
        var host = new EnhancedInput { IsMainHost = false, TickMode = TickMode.Manual };
        var backend = new ManyDevices();
        try
        {
            var turn = Make.Action("turn", ActionValueKind.Axis1D);
            var user = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice));
            user.PushContext(Make.Context("knobs", Make.Bind(turn, InputSource.ForDeviceControl("knob", "turn"))));
            host.AddBackend(backend);
            backend.Turn(200, 0.5f);
            double seconds = TimeOneTick(() => host.Tick(Rig.Dt));
            user.Read(turn).AsFloat().Should().Be(0.5f);
            seconds.Should().BeLessThan(TickBudgetSeconds);
        }
        finally
        {
            host.RemoveBackend(backend);
            host.Free();
        }
    }
}
