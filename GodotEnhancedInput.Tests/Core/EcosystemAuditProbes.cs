using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>Audit probes (temporary): each asserts the contract; a failure is a confirmed gap.</summary>
[Collection("Godot")]
public sealed class EcosystemAuditProbes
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

    public partial class RoleThrowsTrigger : InputTrigger
    {
        public override TriggerRole Role => throw new HostileExtensionException(nameof(Role));
        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated) => actuated ? TriggerPhase.Triggered : TriggerPhase.Idle;
    }

    public partial class ReadsThrowsTrigger : InputTrigger
    {
        public override bool ReadsOtherActions => throw new HostileExtensionException(nameof(ReadsOtherActions));
        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated) => actuated ? TriggerPhase.Triggered : TriggerPhase.Idle;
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
    public void P01_NaNModifier_NoNaNReachesTheGame()
    {
        var a = Make.Action("p_nan", ActionValueKind.Axis1D);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(a, Key.Space, new NaNModifier())));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        float v = rig.User.Read(a).Raw.X;
        Assert.True(float.IsFinite(v), $"read {v}");
    }

    [Fact]
    public void P02_InfinityModifier_NoInfinityReachesTheGame()
    {
        var a = Make.Action("p_inf", ActionValueKind.Axis2D);
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(a, Key.Space, new InfModifier())));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        var v = rig.User.Read(a).Raw;
        Assert.True(float.IsFinite(v.X) && float.IsFinite(v.Y), $"read {v}");
    }

    [Fact]
    public void P03_NaNModifier_IsReported()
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
    public void P04_ModifierThatStartsThrowingWhileHeld_EndsTheAction_NotStuck_AndRecovers()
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

    [Fact]
    public void P05_TriggerRoleGetterThrows_PushContextAndTickDoNotThrow_OtherActionsWork()
    {
        var bad = Make.Action("p_role");
        var fine = Make.Action("p_role_fine");
        using var rig = new UserRig();
        var ex = Record.Exception(() =>
        {
            rig.Add(Make.Context("C", Make.Bind(bad, Key.Space, new RoleThrowsTrigger()), Make.Bind(fine, Key.Enter)));
            rig.User.Feed(Rig.KeyEvent(Key.Enter, true));
            rig.Tick(2);
        });
        Assert.Null(ex);
        Assert.True(rig.User.IsTriggered(fine));
    }

    [Fact]
    public void P06_TriggerReadsOtherActionsGetterThrows_DoesNotEscape()
    {
        var bad = Make.Action("p_reads");
        var fine = Make.Action("p_reads_fine");
        using var rig = new UserRig();
        var ex = Record.Exception(() =>
        {
            rig.Add(Make.Context("C", Make.Bind(bad, Key.Space, new ReadsThrowsTrigger()), Make.Bind(fine, Key.Enter)));
            rig.User.Feed(Rig.KeyEvent(Key.Enter, true));
            rig.Tick(2);
        });
        Assert.Null(ex);
        Assert.True(rig.User.IsTriggered(fine));
    }

    // ---------------------------------------------------------------- shared-state mutation

    [Fact]
    public void P07_ModifierMutatingItsOwnBindingDuringApply_DoesNotEscapeTheTick()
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
    public void P08_TriggerMutatingItsActionsTriggersDuringUpdate_DoesNotEscapeTheTick()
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

    [Fact]
    public void P09_ThrowingActionEventHandler_DoesNotSkipLaterHandlers()
    {
        var a = Make.Action("p_multi");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(a, Key.Space)));
        int seen = 0;
        rig.User.ActionEvent += _ => throw new HostileExtensionException("first handler");
        rig.User.ActionEvent += _ => seen++;
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        rig.Tick();
        Assert.True(seen > 0, "the second handler never ran because the first threw");
    }

    [Fact]
    public void P10_ThrowingDeviceSwitchedHandler_DoesNotEscapeIntakeOrTick()
    {
        var a = Make.Action("p_dev");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(a, Key.Space), Make.Bind(a, InputSource.ForJoyButton(JoyButton.A))));
        rig.User.Prompts.DeviceSwitched += (_, _) => throw new HostileExtensionException("DeviceSwitched");
        var ex = Record.Exception(() =>
        {
            rig.User.Feed(Rig.KeyEvent(Key.Space, true));
            rig.Tick();
            rig.User.Feed(Rig.KeyEvent(Key.Space, false));
            rig.User.Feed(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = true });
            rig.Tick();
        });
        Assert.Null(ex);
    }

    [Fact]
    public void P11_ThrowingDeviceSwitchedHandler_DoesNotStopInput()
    {
        var a = Make.Action("p_dev2");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(a, Key.Space), Make.Bind(a, InputSource.ForJoyButton(JoyButton.A))));
        rig.User.Prompts.DeviceSwitched += (_, _) => throw new HostileExtensionException("DeviceSwitched");
        try { rig.User.Feed(Rig.KeyEvent(Key.Space, true)); } catch (HostileExtensionException) { }
        try { rig.Tick(); } catch (HostileExtensionException) { }
        Assert.True(rig.User.IsTriggered(a), "space is held but the action is not triggered");
    }

    [Fact]
    public void P12_ProfileChangedHandlerThrows_RuntimeStillSeesTheRebind()
    {
        var a = Make.Action("p_prof");
        var binding = Make.Bind(a, Key.Space);
        binding.RebindId = "p_prof_slot";
        using var rig = new UserRig().Add(Make.Context("C", binding));
        var profile = new InputProfile();
        profile.Changed += () => throw new HostileExtensionException("Changed");   // the game subscribes before handing it over
        rig.User.Profiles.Current = profile;
        rig.Tick();
        try { profile.SetOverride("p_prof_slot", InputSource.ForKey(Key.J)); } catch (HostileExtensionException) { }
        rig.User.Feed(Rig.KeyEvent(Key.J, true));
        rig.Tick();
        Assert.True(rig.User.IsTriggered(a), "the override was stored but the runtime did not rebuild");
    }

    [Fact]
    public void P12b_Control_WithoutAThrowingHandler_TheRebindApplies()
    {
        var a = Make.Action("p_prof_c");
        var binding = Make.Bind(a, Key.Space);
        binding.RebindId = "p_prof_slot_c";
        using var rig = new UserRig().Add(Make.Context("C", binding));
        var profile = new InputProfile();
        profile.Changed += () => { };
        rig.User.Profiles.Current = profile;
        rig.Tick();
        profile.SetOverride("p_prof_slot_c", InputSource.ForKey(Key.J));
        rig.User.Feed(Rig.KeyEvent(Key.J, true));
        rig.Tick();
        Assert.True(rig.User.IsTriggered(a));
    }

    // ---------------------------------------------------------------- registry

    [Fact]
    public void P13_Registry_APreReleaseOfTheNextMajorIsOutsideAMajorRange()
        => Assert.False(InputExtensions.Satisfies("2.0.0-beta.1", ">=1.0.0 <2.0.0"), "a 1.x extension accepts a 2.0 pre-release");

    [Fact]
    public void P14_Registry_RejectsLeadingZeroPreRelease()
        => Assert.Throws<System.FormatException>(() => InputExtensions.Satisfies("1.0.0-01", ""));

    [Fact]
    public void P15_Registry_SpacedComparatorIsUnderstood()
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
    public void P16_TriggerReturningAnUndefinedPhase_FailsClosed()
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
    public void P17_SequenceNodeReturningAnUndefinedResult_DoesNotEscape()
    {
        var bad = Make.Action("p_node");
        using var rig = new UserRig().Add(Make.Context("C", Make.Bind(bad, Key.Space,
            new SequenceTrigger { Sequence = InputSequence.Chain(new BadResultNode(), Make.Step(Make.Action("p_node_step"))) })));
        rig.User.Feed(Rig.KeyEvent(Key.Space, true));
        Assert.Null(Record.Exception(() => rig.Tick(3)));
    }

    [Fact]
    public void P18_ActionHandlerThatTicksTheHost_DoesNotRecurseOrThrow()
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
    public void P19_ActionHandlerThatClosesTheUserMidDispatch_DoesNotBreakOtherUsers()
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
    public void P20_ActionHandlerThatPopsItsOwnContextMidDispatch_EndsTheAction()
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
    public void P21_FaultHandlerThatTicksTheHost_DoesNotRecurse()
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
    public void P22_BackendWritingNaNAndInfinity_GameReadsFiniteValues()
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
    public void P23_BuiltInStage_WithHostileNumericSettings_NeverThrowsAndStaysFinite(string stage)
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

    private static IEnumerable<(string Name, System.Func<string, object> Read)> AllReaders()
    {
        foreach (var entry in SavedJsonFormats.All)
            if (entry.Load != null) yield return (entry.Format.Name, entry.Load);
        yield return ("InputSourcePath.ParseOrNull", t => InputSourcePath.ParseOrNull(t));
        yield return ("BindingEditing.TryParsePath", t => BindingEditing.TryParsePath(t, out _));
        yield return ("InputSourceJson.FromJson", t =>
        {
            System.Text.Json.Nodes.JsonNode node;
            try { node = System.Text.Json.Nodes.JsonNode.Parse(t); } catch (System.Exception) { return null; }
            return InputSourceJson.FromJson(node, out _);
        });
    }

    private static IEnumerable<(string Name, string Text)> Corpus()
    {
        yield return ("deep arrays", new string('[', 200_000) + new string(']', 200_000));
        yield return ("deep objects", string.Concat(Enumerable.Repeat("{\"a\":", 100_000)) + "1" + new string('}', 100_000));
        yield return ("lone surrogate", "{\"format\":1,\"name\":\"\\ud800\"}");
        yield return ("nul bytes", "{\"format\":1\0\0}");
        yield return ("bom", "\uFEFF{\"format\":1}");
        yield return ("1e400", "{\"format\":1e400}");
        yield return ("format max long", "{\"format\":9223372036854775807}");
        yield return ("format negative", "{\"format\":-1}");
        yield return ("format fraction", "{\"format\":1.5}");
        yield return ("format string", "{\"format\":\"1\"}");
        yield return ("million element array", "{\"format\":1,\"ticks\":[" + string.Join(",", Enumerable.Repeat("{}", 1_000_000)) + "],\"frames\":[],\"rects\":[]}");
        yield return ("long flat chord", string.Join(" + ", Enumerable.Repeat("key:a", 200_000)));
        yield return ("long composite", "axis2d(" + string.Join(", ", Enumerable.Repeat("key:w", 200_000)) + ")");
        yield return ("deep composite", string.Concat(Enumerable.Repeat("axis1d(", 10_000)) + "key:a" + new string(')', 10_000));
        yield return ("20 MB string", "{\"format\":1,\"name\":\"" + new string('x', 20_000_000) + "\"}");
    }

    [Fact]
    public void P24_EveryReader_RefusesHostileAndOversizedTextCleanly_InBoundedTime()
    {
        var problems = new List<string>();
        foreach (var (reader, read) in AllReaders())
        foreach (var (name, text) in Corpus())
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try { read(text); }
            catch (System.Exception e) { problems.Add($"{reader} / {name}: {e.GetType().Name}: {e.Message.Split('\n')[0]}"); }
            if (watch.Elapsed.TotalSeconds > 3) problems.Add($"{reader} / {name}: took {watch.Elapsed.TotalSeconds:F1} s");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void P25_FileLoaders_OnADirectoryANonexistentFileAndAnEmptyPath_RefuseCleanly()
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

    // A valid file of each format with every string in it replaced by a lone surrogate, one string at a time.
    [Fact]
    public void P26_EveryStringOfAValidFile_AsALoneSurrogate_IsRefusedCleanly()
    {
        var seeds = new Dictionary<string, (string Seed, System.Func<string, object> Read)>
        {
            ["profile"] = (Seed("ProfileSeed"), t => InputProfile.FromJson(t)),
            ["recording"] = (Seed("RecordingSeed"), InputRecording.FromJson),
            ["touch_layout"] = (Seed("LayoutSeed"), TouchLayout.FromJson),
            ["source json"] = (Seed("SourceSeed"), t => InputSourceJson.FromJson(System.Text.Json.Nodes.JsonNode.Parse(t), out _)),
        };
        var problems = new List<string>();
        foreach (var (format, (seed, read)) in seeds)
        {
            var strings = System.Text.RegularExpressions.Regex.Matches(seed, "\"(?:[^\"\\\\]|\\\\.)*\"");
            foreach (System.Text.RegularExpressions.Match m in strings)
            {
                string text = seed[..m.Index] + "\"\\ud800\"" + seed[(m.Index + m.Length)..];
                try { read(text); }
                catch (System.Exception e) { problems.Add($"{format}: {m.Value} -> {e.GetType().Name}: {e.Message.Split('\n')[0]}"); }
            }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems.Distinct().Take(30)));
    }

    private static string Seed(string method)
        => (string)typeof(HostileInputTests).GetMethod(method, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Invoke(null, null);

    // ---------------------------------------------------------------- every overridable member throws

    public partial class AllThrowModifier : InputModifier
    {
        public override ValueField SupportedFieldsFor(ActionValueKind kind) => throw new HostileExtensionException(nameof(SupportedFieldsFor));
        public override bool WorksOnRotations => throw new HostileExtensionException(nameof(WorksOnRotations));
        public override bool TreatsAsRotation(ValueField field) => throw new HostileExtensionException(nameof(TreatsAsRotation));
        public override bool ReadsOtherActions => throw new HostileExtensionException(nameof(ReadsOtherActions));
        protected override ValueField StructuredFields => throw new HostileExtensionException(nameof(StructuredFields));
        public override Vector4 Apply(Vector4 value, in ModifierContext context) => throw new HostileExtensionException(nameof(Apply));
    }

    public partial class AllThrowTrigger : InputTrigger
    {
        public override bool SupportsFieldTargeting => throw new HostileExtensionException(nameof(SupportsFieldTargeting));
        public override TriggerRole Role => throw new HostileExtensionException(nameof(Role));
        public override bool ReadsOtherActions => throw new HostileExtensionException(nameof(ReadsOtherActions));
        protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated) => throw new HostileExtensionException(nameof(Update));
        public override bool TryGetProgress(in TriggerContext context, out TriggerProgress progress) => throw new HostileExtensionException(nameof(TryGetProgress));
    }

    public partial class AllThrowCondition : InputCondition
    {
        public override bool Evaluate(in ConditionContext context) => throw new HostileExtensionException(nameof(Evaluate));
        public override bool ReadsOtherActions => throw new HostileExtensionException(nameof(ReadsOtherActions));
        public override void CollectActions(List<EnhancedInputAction> into) => throw new HostileExtensionException(nameof(CollectActions));
        public override void CollectConditions(List<InputCondition> into) => throw new HostileExtensionException(nameof(CollectConditions));
        public override string Describe() => throw new HostileExtensionException(nameof(Describe));
    }

    public partial class AllThrowNode : SequenceNode
    {
        public override bool HasWindow => throw new HostileExtensionException(nameof(HasWindow));
        public override bool ReadsOtherActions => throw new HostileExtensionException(nameof(ReadsOtherActions));
        public override void CollectActions(List<EnhancedInputAction> into) => throw new HostileExtensionException(nameof(CollectActions));
        public override void Enter(in SequenceContext context, NodeRun run) => throw new HostileExtensionException(nameof(Enter));
        public override NodeResult Update(in SequenceContext context, NodeRun run) => throw new HostileExtensionException(nameof(Update));
        public override string Describe() => throw new HostileExtensionException(nameof(Describe));
    }

    public static IEnumerable<object[]> AllThrowScenarios => new[] { "modifier", "action modifier", "trigger", "action trigger", "condition", "node" }.Select(x => new object[] { x });

    [Theory]
    [MemberData(nameof(AllThrowScenarios))]
    public void P27_AStageWhoseEveryMemberThrows_IsIsolated(string where)
    {
        var host = new EnhancedInput { TickMode = TickMode.Manual };
        try
        {
            var bad = Make.Action("p_all_" + where.Replace(' ', '_'), ActionValueKind.Axis2D);
            var fine = Make.Action("p_all_fine_" + where.Replace(' ', '_'));
            var user = host.CreateUser(InputRoute.Manual());
            ActionBinding binding = where switch
            {
                "modifier" => Make.Bind(bad, InputSource.ForKey(Key.Space), new AllThrowModifier()),
                "trigger" => Make.Bind(bad, InputSource.ForKey(Key.Space), new AllThrowTrigger()),
                "condition" => Make.Bind(bad, InputSource.ForKey(Key.Space), new ConditionTrigger { Condition = new AllThrowCondition() }),
                "node" => Make.Bind(bad, InputSource.ForKey(Key.Space), new SequenceTrigger { Sequence = InputSequence.Chain(new AllThrowNode(), Make.Step(Make.Action("p_all_step"))) }),
                _ => Make.Bind(bad, InputSource.ForKey(Key.Space)),
            };
            if (where == "action modifier") bad.Modifiers.Add(new AllThrowModifier());
            if (where == "action trigger") bad.Triggers.Add(new AllThrowTrigger());
            var problems = new List<string>();
            void Step(string what, System.Action call)
            {
                try { call(); } catch (System.Exception e) { problems.Add($"{what}: {e.GetType().Name} {e.Message}"); }
            }
            Step("push", () => user.PushContext(Make.Context("C", binding, Make.Bind(fine, Key.Enter))));
            Step("feed", () => { user.Feed(Rig.KeyEvent(Key.Space, true)); user.Feed(Rig.KeyEvent(Key.Enter, true)); });
            Step("tick", () => { for (int i = 0; i < 3; i++) host.Tick(Rig.Dt); });
            Step("fine works", () => Assert.True(user.IsTriggered(fine)));
            Step("bad closed", () => Assert.False(user.IsTriggered(bad)));
            Step("prompts", () => user.Prompts.Text(fine));
            Step("validate", () => _ = host.ToString());
            Assert.True(problems.Count == 0, string.Join("\n", problems));
        }
        finally { host.Free(); }
    }
}
