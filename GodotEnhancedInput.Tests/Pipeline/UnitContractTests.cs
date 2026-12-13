using System.Text.RegularExpressions;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Pipeline;

/// <summary>
/// The unit contract (docs/units.md): every built-in control says what kind of quantity it gives, and the source that
/// reads it gives the same; the page describes every kind; the validator warns where a time step meets a position.
/// </summary>
[Collection("Godot")]
public class UnitContractTests
{
    private static IEnumerable<InputControlDescriptor> BuiltInControls()
    {
        var all = ControllerFeatures.None;
        foreach (ControllerFeatures flag in System.Enum.GetValues<ControllerFeatures>()) all |= flag;
        foreach (var layout in new[] { InputDeviceLayout.Gamepad(all), InputDeviceLayout.KeyboardMouse, InputDeviceLayout.Touch, InputDeviceLayout.Pen })
            foreach (var control in layout.Controls) yield return control;
    }

    [Fact]
    public void EveryBuiltInControl_AndTheSourceThatReadsIt_AgreeOnTheNature()
    {
        var wrong = new List<string>();
        int checkedControls = 0;
        foreach (var control in BuiltInControls())
        {
            var source = InputSourcePath.ParseOrNull(control.Path);
            if (source == null) { wrong.Add($"{control.Path}: no source reads it"); continue; }
            checkedControls++;
            if (source.Nature != control.Nature) wrong.Add($"{control.Path}: the control says {control.Nature}, its source {source.Nature}");
            if (control.ValueKind == ActionValueKind.Digital && (control.Minimum != 0f || control.Maximum != 1f))
                wrong.Add($"{control.Path}: a button reads 0 to 1, not {control.Minimum} to {control.Maximum}");
            if (control.Nature == ValueNature.Rate && !control.Unit.EndsWith("/s", System.StringComparison.Ordinal))
                wrong.Add($"{control.Path}: a rate needs a unit per second, not \"{control.Unit}\"");
            if ((control.Minimum < -1f || control.Maximum > 1f) && control.Unit.Length == 0)
                wrong.Add($"{control.Path}: reads {control.Minimum} to {control.Maximum}, beyond the normalized range, without a unit");
            if (control.Nature == ValueNature.Delta && control.Minimum != -control.Maximum)
                wrong.Add($"{control.Path}: a movement goes both ways ({control.Minimum} to {control.Maximum})");
        }
        checkedControls.Should().BeGreaterThan(40);
        wrong.Should().BeEmpty();
    }

    [Fact]
    public void AGyroscope_IsARate()
    {
        InputSource.ForMotion(MotionSensor.Gyroscope).Nature.Should().Be(ValueNature.Rate);
        InputSource.ForMotion(MotionSensor.Accelerometer).Nature.Should().Be(ValueNature.State);
    }

    [Fact]
    public void ThePage_DescribesEveryNature()
    {
        string page = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "docs", "units.md"));
        foreach (var nature in System.Enum.GetNames<ValueNature>())
            page.Should().Contain($"| `{nature}` |", $"docs/units.md describes ValueNature.{nature}");
    }

    [Fact]
    public void TheValidator_Warns_WhenATimeStepMeetsAPosition()
    {
        var aim = Make.Action("aim", ActionValueKind.Axis2D);
        var position = Make.Bind(aim, InputSource.ForMousePosition());
        position.Modifiers.Add(new ScaleModifier { ByDeltaTime = true });
        var motion = Make.Bind(aim, InputSource.ForMouseMotion());
        motion.Modifiers.Add(new ScaleModifier { ByDeltaTime = true });
        var integrated = Make.Bind(aim, InputSource.ForTouch(TouchChannel.Position));
        integrated.Modifiers.Add(new IntegrateModifier());
        var issues = BindingValidator.Validate(new[] { Make.Context("C", position, motion, integrated) }).Where(i => i.Rule == IssueRules.DeltaTimeOnPosition).ToList();
        issues.Select(i => i.Binding).Should().BeEquivalentTo(new[] { position, integrated }, o => o.WithStrictOrdering());
    }

    private static string RepoRoot()
    {
        var dir = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "docs", "toc.yml"))) dir = dir.Parent;
        return dir?.FullName ?? throw new System.InvalidOperationException("repository root not found");
    }

    // A backend whose device has a tracked position, a motion (a per-tick amount) and a plain button.
    private sealed class DescribedBackend : InputBackend
    {
        public const string Type = "units_probe";
        public override string Name => "units";
        public InputDeviceInfo Device { get; private set; }
        public override void Attached() => Device = AddDevice(Type, 0, Name);
        public override InputDeviceLayout DescribeDevice(InputDeviceInfo device) => new("units", new[]
        {
            TrackedControls.Position(Type, "head/position", "Head"),
            new InputControlDescriptor(InputSourcePath.Format(InputSource.ForDeviceControl(Type, "spin")), "spin", "Spin", ActionValueKind.Axis1D, ValueNature.Delta, -100f, 100f, unit: "rad"),
            new InputControlDescriptor(InputSourcePath.Format(InputSource.ForDeviceControl(Type, "button")), "button", "Button", ActionValueKind.Digital, ValueNature.State, 0f, 1f),
        });
        public void Spin(float value) => SetControl(Type, 0, "spin", value);
    }

    /// <summary>
    /// A backend device's controls read as the nature its backend describes (docs/units.md), learned when the device
    /// connects: a tracked position is Absolute, so the validator warns about delta time on it, and a motion is a
    /// per-tick amount that a delta-time scale leaves alone.
    /// </summary>
    [Fact]
    public void ABackendControl_ReadsAsTheNatureItsBackendDescribes()
    {
        ControlNatures.Forget();
        InputSource.ForDeviceControl(DescribedBackend.Type, "head/position").Nature.Should().Be(ValueNature.State, "nothing has described it yet");
        var host = new EnhancedInput { TickMode = TickMode.Manual, IsMainHost = false };
        try
        {
            var backend = new DescribedBackend();
            host.AddBackend(backend);
            InputSource.ForDeviceControl(DescribedBackend.Type, "head/position").Nature.Should().Be(ValueNature.Absolute);
            InputSource.ForDeviceControl(DescribedBackend.Type, "spin").Nature.Should().Be(ValueNature.Delta);
            InputSource.ForDeviceControl(DescribedBackend.Type, "button").Nature.Should().Be(ValueNature.State);
            var edited = InputSource.ForDeviceControl(DescribedBackend.Type, "button");
            edited.ControlName = "spin";
            edited.Nature.Should().Be(ValueNature.Delta, "an edited source reads its new control's nature");

            var look = Make.Action("units_look", ActionValueKind.Axis3D);
            var position = Make.Bind(look, InputSource.ForDeviceControl(DescribedBackend.Type, "head/position"));
            position.Modifiers.Add(new ScaleModifier { ByDeltaTime = true });
            BindingValidator.Validate(new[] { Make.Context("units_c", position) }).Should().Contain(i => i.Rule == IssueRules.DeltaTimeOnPosition);

            var turn = Make.Action("units_turn", ActionValueKind.Axis1D);
            var spin = Make.Bind(turn, InputSource.ForDeviceControl(DescribedBackend.Type, "spin"));
            spin.Modifiers.Add(new ScaleModifier { ByDeltaTime = true });
            var user = host.CreateUser(InputRoute.ForDevices(backend.Device));
            user.PushContext(Make.Context("units_turning", spin));
            backend.Spin(5f);
            host.Tick(Rig.Dt);
            user.Read(turn).Raw.X.Should().Be(5f, "a motion is already per tick: delta time does not scale it");
            host.RemoveBackend(backend);
        }
        finally
        {
            host.Free();
            ControlNatures.Forget();
        }
    }
}
