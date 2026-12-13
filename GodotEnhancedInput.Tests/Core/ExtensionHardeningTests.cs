using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// Hostile extensions and settings beyond the per-slot contract (ExtensionContractTests): values that are not finite
/// numbers, faults that start and stop while input is held, stages and handlers that change the configuration or tick
/// the host from inside a tick, undefined enum values, built-in stages given NaN or infinite settings from code, the
/// registry's version ranges, and file loaders pointed at things that are not files. Each case was found failing or
/// unproved by the ecosystem audit of alpha 6.
/// </summary>
[Collection("Godot")]
public sealed class ExtensionHardeningTests
{
    public partial class NaNModifier : InputModifier
    {
        public override Vector4 Apply(Vector4 value, in ModifierContext context) => new(float.NaN, float.NaN, float.NaN, float.NaN);
    }

    public partial class InfModifier : InputModifier
    {
        public override Vector4 Apply(Vector4 value, in ModifierContext context) => new(float.PositiveInfinity, float.NegativeInfinity, 0, 0);
    }

    /// <summary>Throws from the Nth call on.</summary>
    public partial class LateThrowModifier : InputModifier
    {
        public bool Throwing;
        public override Vector4 Apply(Vector4 value, in ModifierContext context)
            => Throwing ? throw new HostileExtensionException("late") : value;
    }



    /// <summary>Adds a modifier to its own binding while running.</summary>
    public partial class SelfMutatingModifier : InputModifier
    {
        public ActionBinding Binding;
        public override Vector4 Apply(Vector4 value, in ModifierContext context)
        {
            Binding.Modifiers.Add(new ScaleModifier());
            return value;
        }
    }

    public partial class SelfMutatingTrigger : InputTrigger
    {
        public EnhancedInputAction Action;
        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated)
        {
            Action.Triggers.Add(new PressedTrigger());
            return actuated ? TriggerPhase.Triggered : TriggerPhase.Idle;
        }
    }

    // ---------------------------------------------------------------- values

    [Fact]
    public void NaNModifier_NoNaNReachesTheGame()
    {
        var a = Make.Action("p_nan", ActionValueKind.Axis1D);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(a, Key.Space, new NaNModifier())));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        float v = rig.User.Read(a).Raw.X;
        Assert.True(float.IsFinite(v), $"read {v}");
    }

    [Fact]
    public void InfinityModifier_NoInfinityReachesTheGame()
    {
        var a = Make.Action("p_inf", ActionValueKind.Axis2D);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(a, Key.Space, new InfModifier())));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        var v = rig.User.Read(a).Raw;
        Assert.True(float.IsFinite(v.X) && float.IsFinite(v.Y), $"read {v}");
    }

    [Fact]
    public void NaNModifier_IsReported()
    {
        ExtensionFaults.Clear();
        var a = Make.Action("p_nan2", ActionValueKind.Axis1D);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(a, Key.Space, new NaNModifier())));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        Assert.True(ExtensionFaults.Count > 0, "a non-finite modifier output is not reported anywhere");
    }

    // ---------------------------------------------------------------- mid-hold faults

    [Fact]
    public void ModifierThatStartsThrowingWhileHeld_EndsTheAction_NotStuck_AndRecovers()
    {
        var a = Make.Action("p_late");
        var mod = new LateThrowModifier();
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(a, Key.Space, mod)));
        var reasons = new List<string>();
        rig.User.ActionEvent += e => reasons.Add($"{e.Event}");
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick(2);
        Assert.True(rig.User.IsTriggered(a), "fires before the fault");
        mod.Throwing = true;
        rig.Tick(2);
        Assert.False(rig.User.IsTriggered(a), "faulting modifier ends the action");
        Assert.Contains("Canceled", reasons);
        mod.Throwing = false;   // the fault goes away while still held
        rig.Tick(2);
        Assert.True(rig.User.IsTriggered(a), "recovers once the extension stops throwing: " + string.Join(",", reasons));
    }

    // ---------------------------------------------------------------- virtual members outside the tick



    // ---------------------------------------------------------------- shared-state mutation

    [Fact]
    public void ModifierMutatingItsOwnBindingDuringApply_DoesNotEscapeTheTick()
    {
        var a = Make.Action("p_mut");
        var mod = new SelfMutatingModifier();
        var binding = Make.Bind(a, Key.Space, mod);
        mod.Binding = binding;
        using var rig = new UserRig().Add(Make.Context("C", binding));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        var ex = Record.Exception(() => rig.Tick(3));
        Assert.Null(ex);
    }

    [Fact]
    public void TriggerMutatingItsActionsTriggersDuringUpdate_DoesNotEscapeTheTick()
    {
        var a = Make.Action("p_mut2");
        var trig = new SelfMutatingTrigger { Action = a };
        a.Triggers.Add(trig);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(a, Key.Space)));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        var ex = Record.Exception(() => rig.Tick(3));
        Assert.Null(ex);
    }

    // ---------------------------------------------------------------- callbacks






    // ---------------------------------------------------------------- registry

    [Fact]
    public void Registry_APreReleaseOfTheNextMajorIsOutsideAMajorRange()
        => Assert.False(InputExtensions.Satisfies("2.0.0-beta.1", ">=1.0.0 <2.0.0"), "a 1.x extension accepts a 2.0 pre-release");

    [Theory]
    [InlineData("1.0.0-alpha.6", ">=1.0.0-alpha.1 <2.0.0", true)]    // the range names a pre-release of 1.0.0
    [InlineData("1.0.0-alpha.6", "<2.0.0", false)]                   // a pre-release only where the range names one
    [InlineData("1.0.0-alpha.6", "", true)]
    [InlineData("1.0.0-beta.10", ">1.0.0-beta.9", true)]             // numeric identifiers compare as numbers
    [InlineData("1.0.0-beta.99999999999999999999", ">1.0.0-beta.9", true)]
    [InlineData("1.5.0", ">=1.0.0 <2.0.0", true)]
    public void Registry_Ranges(string version, string range, bool fits)
        => Assert.Equal(fits, InputExtensions.Satisfies(version, range));

    [Fact]
    public void Registry_RejectsLeadingZeroPreRelease()
        => Assert.Throws<System.FormatException>(() => InputExtensions.Satisfies("1.0.0-01", ""));

    [Fact]
    public void Registry_SpacedComparatorIsUnderstood()
        => Assert.True(InputExtensions.Satisfies("1.2.0", ">= 1.0.0 < 2.0.0"));

    // ---------------------------------------------------------------- batch 2

    public partial class BadPhaseTrigger : InputTrigger
    {
        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated) => (TriggerPhase)42;
    }

    public partial class BadResultNode : SequenceNode
    {
        public override NodeResult Update(in SequenceContext context, NodeRun run) => (NodeResult)7;
        public override string Describe() => "bad";
    }

    [Fact]
    public void TriggerReturningAnUndefinedPhase_FailsClosed()
    {
        var bad = Make.Action("p_phase");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(bad, Key.Space, new BadPhaseTrigger())));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        var ex = Record.Exception(() => rig.Tick(3));
        Assert.Null(ex);
        var phase = rig.User.GetState(bad).Phase;
        Assert.True(System.Enum.IsDefined(phase), $"phase reads {(int)phase}");
        rig.User.Feed(Rig.KeyEvent(Key.Space, false));
        rig.Tick(2);
        Assert.False(rig.User.IsTriggered(bad), "stays triggered after release");
    }

    [Fact]
    public void SequenceNodeReturningAnUndefinedResult_DoesNotEscape()
    {
        var bad = Make.Action("p_node");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(bad, Key.Space,
            new SequenceTrigger { Sequence = InputSequence.Chain(new BadResultNode(), Make.Step(Make.Action("p_node_step"))) })));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        Assert.Null(Record.Exception(() => rig.Tick(3)));
    }

    [Fact]
    public void ActionHandlerThatTicksTheHost_DoesNotRecurseOrThrow()
    {
        var a = Make.Action("p_reent");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(a, Key.Space)));
        int depth = 0, maxDepth = 0;
        rig.User.ActionEvent += _ => { depth++; maxDepth = System.Math.Max(maxDepth, depth); rig.Host.Tick(Rig.Dt); depth--; };
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        Assert.Null(Record.Exception(() => rig.Tick(3)));
        Assert.True(maxDepth <= 1, $"nested to {maxDepth}");
    }

    [Fact]
    public void ActionHandlerThatClosesTheUserMidDispatch_DoesNotBreakOtherUsers()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var a = Make.Action("p_close");
            var b = Make.Action("p_close_b");
            var first = host.CreateUser(InputRoute.Manual());
            var second = host.CreateUser(InputRoute.Manual());
            first.PushContext(Make.Context("C1", Make.Bind(a, Key.Space)));
            second.PushContext(Make.Context("C2", Make.Bind(b, Key.Space)));
            first.ActionEvent += _ => first.Close();
            first.Feed(Rig.KeyEvent(Key.Space, true));
            second.Feed(Rig.KeyEvent(Key.Space, true));
            Assert.Null(Record.Exception(() => { for (int i = 0; i < 3; i++) host.Tick(Rig.Dt); }));
            Assert.True(second.IsTriggered(b));
        }
        finally { host.Free(); }
    }

    [Fact]
    public void ActionHandlerThatPopsItsOwnContextMidDispatch_EndsTheAction()
    {
        var a = Make.Action("p_pop");
        var context = Make.Context("C", Make.Bind(a, Key.Space));
        using var rig = new UserRig();
        var handle = rig.User.PushContext(context);
        rig.User.ActionEvent += e => { if (e.Event == ActionEvents.Started) handle.Release(); };
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        Assert.Null(Record.Exception(() => rig.Tick(3)));
        Assert.False(rig.User.IsTriggered(a));
    }

    [Fact]
    public void FaultHandlerThatTicksTheHost_DoesNotRecurse()
    {
        var bad = Make.Action("p_fh");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(bad, Key.Space, new HostileModifier())));
        int calls = 0;
        System.Action<ExtensionFault> handler = _ => { if (++calls < 50) rig.Host.Tick(Rig.Dt); };
        ExtensionFaults.Raised += handler;
        try
        {
            rig.User.Feed(Rig.KeyEvent(Key.Space, true));
            Assert.Null(Record.Exception(() => rig.Tick(1)));
            Assert.True(calls <= 2, $"the fault handler re-entered the tick {calls} times");
        }
        finally { ExtensionFaults.Raised -= handler; ExtensionFaults.Clear(); }
    }

    private sealed class NaNBackend : InputBackend
    {
        public override string Name => "nan";
        public override void Attached() => AddDevice("nan", 0, Name);
        public override void Poll(double delta)
        {
            SetControl("nan", 0, "stick", new Vector3(float.NaN, float.PositiveInfinity, 0));
            SetControl("nan", 0, "trigger", float.PositiveInfinity);
        }
    }

    [Fact]
    public void BackendWritingNaNAndInfinity_GameReadsFiniteValues()
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var stick = Make.Action("p_be_stick", ActionValueKind.Axis2D);
            var trig = Make.Action("p_be_trig", ActionValueKind.Axis1D);
            var user = host.CreateUser(InputRoute.ForDevices(DeviceFilter.AnyBackendDevice));
            user.PushContext(Make.Context("C",
                Make.Bind(stick, InputSourcePath.Parse("@nan:stick")),
                Make.Bind(trig, InputSourcePath.Parse("@nan:trigger"))));
            host.AddBackend(new NaNBackend());
            for (int i = 0; i < 3; i++) host.Tick(Rig.Dt);
            var s = user.Read(stick).Raw;
            var t = user.Read(trig).Raw;
            Assert.True(float.IsFinite(s.X) && float.IsFinite(s.Y) && float.IsFinite(t.X), $"stick {s}, trigger {t}");
        }
        finally { host.Free(); }
    }

    public static IEnumerable<object[]> BuiltInStages => typeof(InputModifier).Assembly.GetTypes()
        .Where(t => (typeof(InputModifier).IsAssignableFrom(t) || typeof(InputTrigger).IsAssignableFrom(t)) && !t.IsAbstract && t.IsPublic && t.GetConstructor(System.Type.EmptyTypes) != null)
        .OrderBy(t => t.Name, System.StringComparer.Ordinal)
        .Select(t => new object[] { t.Name });

    // Every float/double setting of every built-in stage set to a hostile number: the plugin's own code must not throw
    // (strict mode turns an internal fault into an exception here) and what the game reads stays finite.
    [Theory]
    [MemberData(nameof(BuiltInStages))]
    public void BuiltInStage_WithHostileNumericSettings_NeverThrowsAndStaysFinite(string stage)
    {
        var type = typeof(InputModifier).Assembly.GetTypes().Single(t => t.Name == stage && t.IsPublic && !t.IsAbstract
            && (typeof(InputModifier).IsAssignableFrom(t) || typeof(InputTrigger).IsAssignableFrom(t)));
        var props = type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Where(p => p.CanWrite && p.SetMethod.IsPublic && (p.PropertyType == typeof(float) || p.PropertyType == typeof(double)))
            .ToArray();
        var problems = new List<string>();
        foreach (var prop in props)
            foreach (double bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, 1e30, -1e30 })
            {
                foreach (var kind in new[] { ActionValueKind.Digital, ActionValueKind.Axis2D })
                {
                    var stageObj = (Resource)System.Activator.CreateInstance(type);
                    try { prop.SetValue(stageObj, prop.PropertyType == typeof(float) ? (object)(float)bad : bad); }
                    catch (System.Reflection.TargetInvocationException) { continue; }   // a setter that refuses it is fine
                    var action = Make.Action($"p_st_{stage}_{prop.Name}_{kind}".ToLowerInvariant(), kind);
                    var source = kind == ActionValueKind.Digital ? InputSource.ForKey(Key.Space) : InputSource.ForVirtual("v2");
                    using var rig = new UserRig();
                    try
                    {
                        ExtensionFaults.Clear();
                        rig.Add(Make.Context("C", Make.Bind(action, source, stageObj)));
                        if (kind == ActionValueKind.Digital) rig.User.Feed(Rig.KeyEvent(Key.Space, true));
                        else rig.User.SetVirtualControl("v2", new Vector2(0.5f, -0.5f));
                        rig.Tick(5);
                        var raw = rig.User.Read(action).Raw;
                        if (!(float.IsFinite(raw.X) && float.IsFinite(raw.Y))) problems.Add($"{prop.Name}={bad} {kind}: reads {raw}");
                        if (ExtensionFaults.Recent.Any(f => f.IsInternal)) problems.Add($"{prop.Name}={bad} {kind}: internal fault {ExtensionFaults.Recent.First(f => f.IsInternal)}");
                    }
                    catch (System.Exception e) { problems.Add($"{prop.Name}={bad} {kind}: {e.GetType().Name}: {e.Message}"); }
                    finally { ExtensionFaults.Clear(); }
                }
            }
        Assert.True(problems.Count == 0, string.Join("\n", problems.Distinct().Take(12)));
    }

    // ---------------------------------------------------------------- loaders




    [Fact]
    public void FileLoaders_OnADirectoryANonexistentFileAndAnEmptyPath_RefuseCleanly()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gei_audit_dir");
        System.IO.Directory.CreateDirectory(dir);
        var problems = new List<string>();
        foreach (var path in new[] { dir, dir + "/missing.json", "", "user://", "res://../../etc/passwd" })
        {
            void Try(string what, System.Action call)
            {
                try { call(); } catch (System.Exception e) { problems.Add($"{what}({path}): {e.GetType().Name}: {e.Message}"); }
            }
            Try("InputProfile.Load", () => InputProfile.Load(path));
            Try("InputRecording.Load", () => InputRecording.Load(path));
            Try("TouchLayout.LoadJson", () => TouchLayout.LoadJson(path));
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void ADiagnosticsReport_NamesTheRegisteredExtensions_AndTheFaultsCaught()
    {
        ExtensionFaults.Clear();
        var info = new InputExtensionInfo("com.example.reported", "1.2.0") { Name = "Reported", Capabilities = ExtensionCapabilities.Backend };
        Assert.Equal(ExtensionRegistration.Registered, InputExtensions.Register(info));
        try
        {
            ExtensionFaults.Report(ExtensionSlot.Modifier, new HostileModifier(), "Apply", new HostileExtensionException("Apply"));
            var report = DiagnosticsReport.Capture(null);
            Assert.Contains(report.Extensions, e => e.Id == "com.example.reported");
            Assert.Equal(1, report.FaultCount);
            Assert.Contains("com.example.reported", report.ToText(), System.StringComparison.Ordinal);
            Assert.Contains("HostileModifier", report.ToText(), System.StringComparison.Ordinal);
            var json = System.Text.Json.Nodes.JsonNode.Parse(report.ToJson());
            Assert.Equal("com.example.reported", (string)json["extensions"][0]["id"]);
            Assert.Equal(1, (long)json["extension_faults"]["count"]);
            Assert.Equal("Modifier", (string)json["extension_faults"]["recent"][0]["slot"]);
        }
        finally
        {
            InputExtensions.Unregister("com.example.reported");
            ExtensionFaults.Clear();
        }
    }
}
