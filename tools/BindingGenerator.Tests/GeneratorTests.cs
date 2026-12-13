using BindingGenerator.Core;
using BindingGenerator.Targets;

namespace BindingGenerator.Tests;

/// <summary>The generator on small plugin-like sources: classification, the checks, and what it writes.</summary>
public sealed class GeneratorTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "GodotEnhancedInput.csproj"))) return dir.FullName;
        throw new InvalidOperationException("No repository root above the test output.");
    }

    // The real attribute definitions, so the tests read the attributes the plugin uses.
    private static readonly string Attributes = File.ReadAllText(Path.Combine(Root, "addons/godot_enhanced_input/Scripting/ScriptBindingAttributes.cs"));

    // Assembly attributes go before the namespace declaration: the tests write them anywhere and they are moved up.
    private static GeneratorResult Run(string source, bool strict = false, BuildConfiguration? configuration = null)
        => Generator.Run(Sources(source, configuration), new AnalyzerOptions { Strict = strict }, new IScriptTarget[] { new GDScriptTarget("addons/x") }, "addons/x");

    private static SourceSet Sources(string source, BuildConfiguration? configuration = null)
    {
        var lines = source.Split('\n');
        source = string.Join('\n', lines.Where(l => l.StartsWith("using ", StringComparison.Ordinal)))
                 + "\n" + string.Join('\n', lines.Where(l => l.TrimStart().StartsWith("[assembly:", StringComparison.Ordinal)))
                 + "\n" + string.Join('\n', lines.Where(l => !l.StartsWith("using ", StringComparison.Ordinal) && !l.TrimStart().StartsWith("[assembly:", StringComparison.Ordinal)));
        return SourceSet.FromSources(new[] { ("addons/x/Attributes.cs", Attributes), ("addons/x/Source.cs", source) }, configuration: configuration);
    }

    private static string Codes(GeneratorResult r, Severity severity = Severity.Error)
        => string.Join(" ", r.Diagnostics.Where(d => d.Severity == severity).Select(d => d.Code).OrderBy(c => c, StringComparer.Ordinal));

    private static ScriptMethod Method(GeneratorResult r, string type, string name) => r.Model.Types.Single(t => t.Name == type).Methods.Single(m => m.Name == name);

    private const string Header = "using Godot;\nusing GodotEnhancedInput;\nnamespace GodotEnhancedInput;\n";

    [Theory]
    [InlineData("IsOpen", "is_open")]
    [InlineData("GetHTTPClient", "get_http_client")]
    [InlineData("Vector2Value", "vector2_value")]
    [InlineData("Pose2D", "pose2_d")]
    [InlineData("TryConsumeBufferedTrigger", "try_consume_buffered_trigger")]
    public void Snake_FollowsGodotsStyle(string pascal, string snake) => Assert.Equal(snake, Naming.Snake(pascal));

    [Fact]
    public void Properties_GetGetterAndSetterNames()
    {
        Assert.Equal("is_open", Naming.Getter("IsOpen"));
        Assert.Equal("has_devices", Naming.Getter("HasDevices"));
        Assert.Equal("get_name", Naming.Getter("Name"));
        Assert.Equal("set_name", Naming.Setter("Name"));
        Assert.Equal("AXIS_2D", Naming.Constant("Axis2D"));
    }

    [Fact]
    public void AMemberWithoutForm_IsGenerated_AsAForwarderWithItsConversion()
    {
        var r = Run(Header + """
            [assembly: ScriptApi(typeof(Thing))]
            public partial class Thing : RefCounted
            {
                public bool IsOpen => true;
                public string Name { get; set; }
                public int Add(int left, int right) => left + right;
                public System.Collections.Generic.IReadOnlyList<Node> Nodes => null;
                public System.Collections.Generic.IReadOnlyList<string> Ids => null;
            }
            """);
        Assert.Equal("", Codes(r));
        var file = r.Files["addons/x/Generated/Thing.Bindings.g.cs"];
        Assert.Contains("public bool is_open() => IsOpen;", file);
        Assert.Contains("public string get_name() => Name;", file);
        Assert.Contains("public void set_name(string name) => Name = name;", file);
        Assert.Contains("public int add(int left, int right) => Add(left, right);", file);
        Assert.Contains("public Godot.Collections.Array<Node> get_nodes() => new Godot.Collections.Array<Node>(Nodes);", file);
        Assert.Contains("public string[] get_ids() => [.. Ids];", file);
        Assert.Contains("/// <inheritdoc cref=\"Add\"/>", file);
        Assert.Equal("Array[Node]", GDScriptTarget.TypeName(Method(r, "Thing", "get_nodes").Returns));
        Assert.Equal("PackedStringArray", GDScriptTarget.TypeName(Method(r, "Thing", "get_ids").Returns));
        Assert.StartsWith("uid://", r.Files["addons/x/Generated/Thing.Bindings.g.cs.uid"]);
    }

    [Fact]
    public void OnAUserFeature_APropertysGetterReads_AndItsSetterChanges()
    {
        var r = Run(Header + """
            [assembly: ScriptApi(typeof(Feature))]
            internal interface IUserFeature { }
            internal sealed class UserReadAttribute : System.Attribute { }
            internal sealed class UserChangeAttribute : System.Attribute { }
            public partial class Feature : RefCounted, IUserFeature
            {
                public string Name { get; set; }
                [UserChange] public void Reset() { }
            }
            """);
        Assert.Equal("", Codes(r));
        var file = r.Files["addons/x/Generated/Feature.Bindings.g.cs"];
        Assert.Contains("[UserRead]\n    public string get_name() => Name;", file.Replace("\r\n", "\n"));
        Assert.Contains("[UserChange]\n    public void set_name(string name) => Name = name;", file.Replace("\r\n", "\n"));
        Assert.Contains("[UserChange]\n    public void reset() => Reset();", file.Replace("\r\n", "\n"));
    }

    [Fact]
    public void Adapters_ResolveVariantArguments_AndConvertReturns()
    {
        var r = Run(Header + """
            [assembly: ScriptApi(typeof(Reader))]
            [assembly: ScriptParameter(typeof(Act), "ScriptAction")]
            [assembly: ScriptReturn(typeof(Snap), "Convert.Data")]
            [assembly: ScriptIgnore(typeof(Reader), nameof(Reader.Touch), "C# only")]
            public partial class Act : Resource { }
            public struct Snap { }
            internal static class Convert { public static Godot.Collections.Dictionary Data(Snap s) => null; }
            internal interface IReader { Act ScriptAction(Variant action, string method); }
            public partial class Reader : RefCounted, IReader
            {
                Act IReader.ScriptAction(Variant action, string method) => null;
                public bool WasPressed(Act action) => false;
                public Snap GetState(Act action) => default;
                public void Touch(Act action) { }
            }
            """);
        Assert.Equal("", Codes(r));
        var file = r.Files["addons/x/Generated/Reader.Bindings.g.cs"];
        Assert.Contains("public bool was_pressed(Variant action) => ((IReader)this).ScriptAction(action, \"was_pressed\") is { } resolved0 ? WasPressed(resolved0) : default;", file);
        Assert.Contains("public Godot.Collections.Dictionary get_state(Variant action) => ((IReader)this).ScriptAction(action, \"get_state\") is { } resolved0 ? Convert.Data(GetState(resolved0)) : default;", file);
        Assert.Equal("Act", Method(r, "Reader", "was_pressed").Parameters[0].Accepts);
    }

    [Fact]
    public void AnAdaptedArgument_OnAMethodReturningNothing_CannotBeGenerated()
    {
        var r = Run(Header + """
            [assembly: ScriptApi(typeof(Reader))]
            [assembly: ScriptParameter(typeof(Act), "ScriptAction")]
            public partial class Act : Resource { }
            public partial class Reader : RefCounted
            {
                internal Act ScriptAction(Variant action, string method) => null;
                public void Touch(Act action) { }
            }
            """);
        Assert.Contains("SB021", Codes(r));
    }

    private const string Stages = """
        [assembly: ScriptApi(typeof(Holder))]
        public partial class Holder : RefCounted { }
        internal sealed class BuiltInStageAttribute : System.Attribute { public BuiltInStageAttribute(string category, string summary) { } }
        public abstract partial class InputModifier : Resource { }
        public abstract partial class InputTrigger : Resource { }
        public abstract partial class InputCondition : Resource { }
        public abstract partial class SequenceNode : Resource { }
        """;

    [Fact]
    public void BuiltInStages_AreWrittenAsAStaticTable_AndAnUnmarkedOneFails()
    {
        var r = Run(Header + Stages + """
            [BuiltInStage("Timing", "Fires after a \"hold\".")] public partial class HoldTrigger : InputTrigger { }
            [BuiltInStage("Smoothing", "Averages.")] public partial class SmoothModifier : InputModifier { }
            public abstract partial class HalfTrigger : InputTrigger { }
            """);
        Assert.Equal("", Codes(r));
        var table = r.Files["addons/x/Generated/BuiltInStages.g.cs"];
        Assert.Contains("new(typeof(SmoothModifier), StageKind.Modifier, \"Smoothing\", \"Averages.\"),", table);
        Assert.Contains("new(typeof(HoldTrigger), StageKind.Trigger, \"Timing\", \"Fires after a \\\"hold\\\".\"),", table);
        Assert.True(table.IndexOf("SmoothModifier", StringComparison.Ordinal) < table.IndexOf("HoldTrigger", StringComparison.Ordinal));
        Assert.Contains("\"kind\": \"Trigger\"", r.Files["docs/metadata/stages.json"]);

        Assert.Equal("ST001", Codes(Run(Header + Stages + "public partial class NewTrigger : InputTrigger { }")));
        Assert.Equal("ST002", Codes(Run(Header + Stages + "[BuiltInStage(\"\", \"x\")] public partial class NewTrigger : InputTrigger { }")));
        Assert.Equal("ST004", Codes(Run(Header + Stages + "[BuiltInStage(\"a\", \"b\")] public partial class NotAStage : Resource { }")));
    }

    private const string Codes0 = """
        [assembly: ScriptApi(typeof(Holder))]
        public partial class Holder : RefCounted { }
        internal sealed class DiagnosticInfoAttribute : System.Attribute { public DiagnosticInfoAttribute(string rule, string title) { } }
        """;

    [Fact]
    public void DiagnosticCodes_AreWrittenAsATable_AndMustBeUnique()
    {
        var r = Run(Header + Codes0 + """
            public enum InputDiagnosticCode
            {
                [DiagnosticInfo("", "Unknown problem")] None = 0,
                /// <summary>Two bindings share a rebind id.</summary>
                [DiagnosticInfo("shared-rebind-id", "Shared rebind id")] SharedRebindId = 1001,
                [DiagnosticInfo("unknown-action", "Unknown action")] UnknownAction = 2001,
            }
            """);
        Assert.Equal("", Codes(r));
        var table = r.Files["addons/x/Generated/InputDiagnosticCodes.g.cs"];
        Assert.Contains("public const string SharedRebindId = \"shared-rebind-id\";", table);
        Assert.DoesNotContain("const string UnknownAction", table);   // only the validator's rules are rule constants
        Assert.Contains("(InputDiagnosticCode.UnknownAction, \"unknown-action\", \"Unknown action\"),", table);
        var json = r.Files["docs/metadata/diagnostics.json"];
        Assert.Contains("\"code\": \"GEI1001\"", json);
        Assert.Contains("\"summary\": \"Two bindings share a rebind id\"", json);

        Assert.Equal("DG002", Codes(Run(Header + Codes0 + """
            public enum InputDiagnosticCode { [DiagnosticInfo("a", "A")] A = 1001, [DiagnosticInfo("b", "B")] B = 1001 }
            """)));
        Assert.Equal("DG001", Codes(Run(Header + Codes0 + "public enum InputDiagnosticCode { A = 1001 }")));
        Assert.Equal("DG003", Codes(Run(Header + Codes0 + "public enum InputDiagnosticCode { [DiagnosticInfo(\"a\", \"A\")] A = 5 }")));
        Assert.Contains("DG006", Codes(Run(Header + Codes0 + "public enum InputDiagnosticCode { [DiagnosticInfo(\"a\", \"A\")] A = 1001, [DiagnosticInfo(\"b\", \"B\")] B = 7777 }")));
        Assert.Contains("DG006", Codes(Run(Header + Codes0 + "public enum InputDiagnosticCode { [DiagnosticInfo(\"a\", \"A\")] A = 1001, [DiagnosticInfo(\"b\", \"B\")] B = 1003 }")));
    }

    [Fact]
    public void AHandWrittenForwarder_IsRecognized_AndOneDoingMore_IsCustom()
    {
        var r = Run(Header + """
            [assembly: ScriptApi(typeof(Thing))]
            public partial class Thing : RefCounted
            {
                public bool IsOpen => true;
                public bool is_open() => IsOpen;
                public void Close() { }
                public void close() { if (IsOpen) Close(); }
                public int Count(int of) => of;
                public int count(int n) => Count(n);
            }
            """);
        Assert.Equal("", Codes(r));
        Assert.Equal(Reproduction.Exact, Method(r, "Thing", "is_open").Reproduction);
        Assert.Equal(Reproduction.Custom, Method(r, "Thing", "close").Reproduction);
        Assert.Equal(Reproduction.ParameterNames, Method(r, "Thing", "count").Reproduction);
        Assert.False(r.Files.ContainsKey("addons/x/Generated/Thing.Bindings.g.cs"));   // nothing left to generate
        // Strict fails on the redundant ones (exact, other parameter names), not on close, which does more.
        Assert.Equal("SB011 SB011", Codes(Run(Header + """
            [assembly: ScriptApi(typeof(Thing))]
            public partial class Thing : RefCounted
            {
                public bool IsOpen => true;
                public bool is_open() => IsOpen;
                public void Close() { }
                public void close() { if (IsOpen) Close(); }
                public int Count(int of) => of;
                public int count(int n) => Count(n);
            }
            """, strict: true)));
    }

    // How a stale form slipped through before: the C# member went away (or became internal), its script form stayed.
    [Fact]
    public void AScriptMethodWithNoMember_FailsTheCheck()
    {
        var r = Run(Header + """
            [assembly: ScriptApi(typeof(Host))]
            public partial class Host : Node
            {
                internal System.Collections.Generic.IReadOnlyList<int> ConnectedJoypads => null;
                public Godot.Collections.Array<int> get_connected_joypads() => new(ConnectedJoypads);
            }
            """);
        Assert.Equal("SB014", Codes(r));
    }

    [Fact]
    public void ANonPublicScriptMethod_IsStillListed_BecauseGodotExposesIt()
    {
        const string source = Header + """
            [assembly: ScriptApi(typeof(Host))]
            public partial class Host : Node
            {
                internal int get_secret() => 1;
            }
            """;
        var r = Run(source);
        Assert.Equal("SB038", Codes(r, Severity.Warning));
        Assert.Equal(FormOrigin.NotPublic, Method(r, "Host", "get_secret").Origin);
        Assert.Equal("SB038", Codes(Run(source, strict: true)));
    }

    [Fact]
    public void EveryMember_IsClassified_OrTheCheckSaysWhichIsNot()
    {
        var r = Run(Header + """
            [assembly: ScriptApi(typeof(Thing))]
            [assembly: ScriptIgnore(typeof(Thing), nameof(Thing.Ignored), "")]
            [assembly: ScriptManual(typeof(Thing), nameof(Thing.Manual), "manual_form")]
            [assembly: ScriptIgnore(typeof(Thing), "Gone", "a member renamed since")]
            public partial class Thing : RefCounted
            {
                public event System.Action Changed;
                public int Ignored() => 0;
                public int Manual() => 0;
                public void Twice(int a) { }
                public void Twice(string a) { }
                public T Generic<T>() => default;
                public System.Collections.Generic.Dictionary<string, int> Table() => null;
            }
            public partial class Other : RefCounted
            {
                public int stray() => 0;
            }
            """);
        // SB020 the event, SB007 the empty reason, SB010 the missing manual form, SB006 the gone member, SB021 the
        // overloads, the generic method and the type no script can take, SB018 the type with script methods outside the API.
        Assert.Equal("SB006 SB007 SB010 SB018 SB020 SB021 SB021 SB021", Codes(r));
    }

    [Fact]
    public void ScriptMethods_AreCheckedForWhatGodotCanBind()
    {
        var r = Run(Header + """
            [assembly: ScriptApi(typeof(Thing))]
            [assembly: ScriptOnly(typeof(Thing), "both", "two overloads")]
            [assembly: ScriptOnly(typeof(Thing), "takes_char", "a char")]
            [assembly: ScriptOnly(typeof(Thing), "defaulted", "a default value")]
            [assembly: ScriptOnly(typeof(Thing), "nullable", "a nullable")]
            public partial class Thing : RefCounted
            {
                public int both(int a) => a;
                public int both(string a) => 0;
                public void takes_char(char c) { }
                public void defaulted(int a = 1) { }
                public int? nullable() => null;
            }
            """);
        Assert.Equal("SB030 SB034 SB035 SB035", Codes(r));
    }

    [Fact]
    public void GDScriptNames_AvoidReservedWords_AndNamesTheBaseClassUses()
    {
        var r = Run(Header + """
            [assembly: ScriptApi(typeof(Thing))]
            [assembly: ScriptOnly(typeof(Thing), "match", "a keyword")]
            [assembly: ScriptOnly(typeof(Thing), "get_name", "hides Node.get_name")]
            [assembly: ScriptOnly(typeof(Thing), "is_connected", "hides GodotObject.is_connected")]
            public partial class Thing : Node
            {
                public bool match() => true;
                public string get_name() => "";
                public bool is_connected() => true;
            }
            """);
        Assert.Equal("GD001 GD002 GD002", Codes(r));
    }

    [Fact]
    public void ScriptPropertiesAndManualForms_AreTheMembersForms()
    {
        var r = Run(Header + """
            [assembly: ScriptApi(typeof(Thing), typeof(Host))]
            [assembly: ScriptManual(typeof(Thing), nameof(Thing.ForAll), "for_all_route", On = typeof(Host))]
            public partial class Thing : RefCounted
            {
                public Node Feature => null;
                public Node feature => Feature;
                public static Thing ForAll() => null;
            }
            public partial class Host : Node
            {
                public Thing for_all_route() => Thing.ForAll();
            }
            """);
        Assert.Equal("", Codes(r));
        var feature = Method(r, "Thing", "feature");
        Assert.True(feature.IsProperty);
        Assert.Equal(Reproduction.Exact, feature.Reproduction);
        Assert.Equal(FormOrigin.Manual, Method(r, "Host", "for_all_route").Origin);
    }

    [Fact]
    public void Enums_AreWrittenAsNamedValues_InDotNetsOrder()
    {
        var r = Run(Header + """
            [assembly: ScriptEnum(typeof(Phase), "Phase")]
            [assembly: ScriptEnum(typeof(Events), "Events")]
            public enum Phase { Triggered = 2, Idle = 0, Ongoing = 1 }
            [System.Flags] public enum Events { None = 0, Started = 1, KeyboardMouse = 2 }
            """);
        var gd = r.Files["addons/x/Scripting/gei.gd"];
        Assert.Contains("## Flags: combine with |.\nenum Events {\n\tNONE = 0,\n\tSTARTED = 1,\n\tKEYBOARD_MOUSE = 2,\n}\n", gd);
        Assert.Contains("enum Phase {\n\tIDLE = 0,\n\tONGOING = 1,\n\tTRIGGERED = 2,\n}\n", gd);
        // In the order the attributes list them, not sorted.
        Assert.True(gd.IndexOf("enum Phase", StringComparison.Ordinal) < gd.IndexOf("enum Events", StringComparison.Ordinal));
        Assert.Equal("PLAY_STATION_5_EDGE", Naming.Constant("PlayStation5Edge"));
    }

    [Fact]
    public void TheManifest_IsDeterministic_AndNamesGDScriptTypes()
    {
        const string source = Header + """
            [assembly: ScriptApi(typeof(Thing))]
            [assembly: ScriptEnum(typeof(Mode), "Mode")]
            [assembly: ScriptIgnore(typeof(Thing), nameof(Thing.Secret), "C# only")]
            public enum Mode { A, B }
            public partial class Thing : RefCounted
            {
                public Mode Current => Mode.A;
                public double Elapsed => 0;
                public long Ticks => 0;
                public Godot.Collections.Dictionary Data() => null;
                public int Secret => 0;
            }
            """;
        var first = Run(source).Files[GDScriptTarget.ManifestPath];
        Assert.Equal(first, Run(source).Files[GDScriptTarget.ManifestPath]);
        Assert.Contains("\"name\": \"get_current\"", first);
        Assert.Contains("\"returnsEnum\": \"GEI.Mode\"", first);
        Assert.Contains("\"returns\": \"float\"", first);   // double is GDScript's float
        Assert.Contains("\"member\": \"Secret\",\n          \"reason\": \"C# only\"", first);
        Assert.DoesNotContain("\r", first);
    }

    [Fact]
    public void TheCheck_FindsMissingStaleAndExtraFiles()
    {
        var dir = Directory.CreateTempSubdirectory("bindings-");
        try
        {
            var r = Run(Header + "[assembly: ScriptApi(typeof(Thing))]\npublic partial class Thing : RefCounted { public bool IsOpen => true; }\n");
            Assert.Equal(r.Files.Count, Generator.Compare(dir.FullName, r).Count);   // all missing
            Generator.Write(dir.FullName, r);
            Assert.Empty(Generator.Compare(dir.FullName, r));
            File.AppendAllText(Path.Combine(dir.FullName, "addons/x/Generated/Thing.Bindings.g.cs"), "// edited\n");
            File.WriteAllText(Path.Combine(dir.FullName, "addons/x/Generated/Old.Bindings.g.cs"), "");
            var problems = Generator.Compare(dir.FullName, r);
            Assert.Contains(problems, p => p.Contains("Thing.Bindings.g.cs is out of date", StringComparison.Ordinal));
            Assert.Contains(problems, p => p.Contains("Old.Bindings.g.cs is generated but nothing generates it", StringComparison.Ordinal));
            Generator.Write(dir.FullName, r);
            Assert.Empty(Generator.Compare(dir.FullName, r));
        }
        finally { dir.Delete(recursive: true); }
    }

    // Scripts pass enums as ints: a generated method checks the number is one of the enum's before calling, and a setter
    // (which cannot answer that it refused) is left to a hand-written form.
    [Fact]
    public void AnEnumArgument_IsCheckedBeforeTheCall_AndAnEnumSetterIsNotGenerated()
    {
        var r = Run(Header + """
            public enum Mode { Off, On }
            [assembly: ScriptApi(typeof(Thing))]
            public partial class Thing : RefCounted
            {
                public bool Use(Mode mode) => true;
                public Mode Current { get; set; }
            }
            """);
        Assert.Contains("public bool use(Mode mode) => global::GodotEnhancedInput.ScriptArguments.Defined(mode, \"use\", \"mode\") ? Use(mode) : default;",
            r.Files["addons/x/Generated/Thing.Bindings.g.cs"]);
        Assert.Contains(r.Diagnostics, d => d.Code == "SB021" && d.Message.Contains("Current's setter takes an enum", StringComparison.Ordinal));
    }

    private static GeneratorResult RunAs(BuildConfiguration configuration, string source) => Run(source, configuration: configuration);

    private const string Signals = Header + """
        [assembly: ScriptApi(typeof(Thing))]
        public partial class Thing : RefCounted
        {
            [Signal] public delegate void OpenedEventHandler(int id);
            public bool IsOpen => true;
            internal bool Listened => backing_Opened != null;
            internal void Raise() { EmitSignal(SignalName.Opened, 1); Call(MethodName.Raise); Opened += _ => { }; }
            internal StringName Name => PropertyName.IsOpen;
        }
        """;

    // Godot's own source generators run in the compile check (tables, signal events, backing fields), so it finds only
    // real errors, in the source or in the generated files.
    [Fact]
    public void TheCompileCheck_StandsInForGodotsMembers_AndReportsRealErrors()
    {
        var r = Run(Signals);
        Assert.Equal("", Codes(r));
        Assert.Empty(Generator.CheckCompiles(Sources(Signals), r));

        var broken = Sources(Signals.Replace("PropertyName.IsOpen", "PropertyName.IsShut"));
        var errors = Generator.CheckCompiles(broken, RunAs(BuildConfiguration.Editor, Signals)).ToList();
        Assert.Contains(errors, d => d.Code == "SB050" && d.Message.Contains("IsShut", StringComparison.Ordinal));
    }

    // Godot registers nonpublic members for scripts too; the check reads what its generators register and requires
    // [IgnoreMember] on each, and --migrate adds it.
    [Fact]
    public void ANonpublicMemberGodotRegisters_MustBeIgnored_AndMigrateMarksIt()
    {
        const string source = Header + """
            [assembly: ScriptApi(typeof(Thing))]
            public partial class Thing : RefCounted
            {
                public bool IsOpen => _open;
                private bool _open;
                private System.Collections.Generic.List<int> _notMarshalled = new();
                [IgnoreMember] private int _hidden;
                internal void Reset() { _open = false; }
                private void Use(System.Collections.Generic.List<int> list) { }
            }
            """;
        var set = Sources(source);
        var r = Run(source);
        var (built, trees, _) = set.AsBuilt(Array.Empty<(string, string)>());
        var exposed = ScriptSurface.NonPublic(built, trees).Select(e => e.Member.Name).Order(StringComparer.Ordinal);
        Assert.Equal(new[] { "Reset", "_open" }, exposed);

        var dir = Directory.CreateTempSubdirectory("hide-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "Source.cs"), set.Compilation.SyntaxTrees.Single(t => t.FilePath.EndsWith("Source.cs", StringComparison.Ordinal)).ToString());
            var moved = SourceSet.FromSources(new[] { ("addons/x/Attributes.cs", Attributes), ("Source.cs", File.ReadAllText(Path.Combine(dir.FullName, "Source.cs"))) });
            var (b, t, _) = moved.AsBuilt(Array.Empty<(string, string)>());
            Migration.HideNonPublic(dir.FullName, r with { ToHide = ScriptSurface.NonPublic(b, t) });
            string text = File.ReadAllText(Path.Combine(dir.FullName, "Source.cs"));
            Assert.Contains("    [IgnoreMember]\n    private bool _open;", text);
            Assert.Contains("    [IgnoreMember]\n    internal void Reset()", text);
            var after = SourceSet.FromSources(new[] { ("addons/x/Attributes.cs", Attributes), ("Source.cs", text) });
            var (b2, t2, _) = after.AsBuilt(Array.Empty<(string, string)>());
            Assert.Empty(ScriptSurface.NonPublic(b2, t2));
        }
        finally { dir.Delete(recursive: true); }
    }

    // A script member only the editor build has: the export builds would compile other bindings than the committed ones.
    [Fact]
    public void AScriptMemberUnderToolsOnly_FailsTheConfigurationCheck()
    {
        const string source = Header + """
            [assembly: ScriptApi(typeof(Thing))]
            public partial class Thing : RefCounted
            {
                public bool IsOpen => true;
            #if TOOLS
                public bool IsEditing => true;
            #endif
            }
            """;
        var editor = RunAs(BuildConfiguration.Editor, source);
        Assert.Contains(editor.Model.Types.Single().Methods, m => m.Name == "is_editing");
        foreach (var export in new[] { BuildConfiguration.ExportDebug, BuildConfiguration.ExportRelease })
            Assert.Contains(Generator.CheckSameOutput(editor, RunAs(export, source), export), d => d.Code == "SB051");
        Assert.Empty(Generator.CheckSameOutput(editor, RunAs(BuildConfiguration.ExportRelease, source.Replace("#if TOOLS", "#if GODOT")), BuildConfiguration.ExportRelease));
    }

    // The analysis compiles the plugin with the settings it builds with: MSBuild's values for GodotEnhancedInput.csproj in
    // each configuration (Godot.NET.Sdk sets most of them) are the ones BuildConfiguration hard-codes.
    [Fact]
    public void TheAnalysisSettings_AreTheProjectsOwn()
    {
        foreach (var configuration in BuildConfiguration.All)
        {
            var properties = MsBuildProperties(configuration.Name, "DefineConstants", "LangVersion", "Nullable", "AllowUnsafeBlocks");
            var symbols = properties["DefineConstants"].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(s => !BuildConfiguration.IsPlatformSymbol(s)).Order(StringComparer.Ordinal);
            Assert.Equal(string.Join(";", symbols), string.Join(";", configuration.Symbols.Order(StringComparer.Ordinal)));
            Assert.True(Microsoft.CodeAnalysis.CSharp.LanguageVersionFacts.TryParse(properties["LangVersion"], out var language),
                $"The generator's Roslyn does not know the project's LangVersion {properties["LangVersion"]}: update Microsoft.CodeAnalysis.CSharp.");
            Assert.Equal(BuildConfiguration.Language, Microsoft.CodeAnalysis.CSharp.LanguageVersionFacts.MapSpecifiedToEffectiveVersion(language));
            Assert.Equal(BuildConfiguration.Nullable == Microsoft.CodeAnalysis.NullableContextOptions.Disable ? "" : "enable", properties["Nullable"]);
            Assert.Equal(BuildConfiguration.AllowUnsafe, properties["AllowUnsafeBlocks"] == "true");
        }
    }

    // One Godot version: the plugin's Godot.NET.Sdk, the API the generator compiles against (its csproj reads the SDK's
    // version), and the engine the tests run on.
    [Fact]
    public void GodotVersions_CannotDriftApart()
    {
        string sdk = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Path.Combine(Root, "GodotEnhancedInput.csproj")),
            "Sdk=\"Godot\\.NET\\.Sdk/([^\"]+)\"").Groups[1].Value;
        Assert.NotEqual("", sdk);
        var api = System.Reflection.AssemblyName.GetAssemblyName(Path.Combine(AppContext.BaseDirectory, "GodotSharp.dll")).Version!;
        Assert.Equal(new Version(sdk).ToString(3), api.ToString(3));
        string tests = File.ReadAllText(Path.Combine(Root, "GodotEnhancedInput.Tests/GodotEnhancedInput.Tests.csproj"));
        var engines = System.Text.RegularExpressions.Regex.Matches(tests, "Include=\"2dog\\.[a-z]+\" Version=\"([^\"]+)\"");
        Assert.NotEmpty(engines);
        foreach (System.Text.RegularExpressions.Match m in engines) Assert.StartsWith(sdk + ".", m.Groups[1].Value);
    }

    private static Dictionary<string, string> MsBuildProperties(string configuration, params string[] names)
    {
        var info = new System.Diagnostics.ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Root };
        foreach (var a in new[] { "msbuild", "GodotEnhancedInput.csproj", $"-p:Configuration={configuration}" }.Concat(names.Select(n => $"-getProperty:{n}")))
            info.ArgumentList.Add(a);
        using var process = System.Diagnostics.Process.Start(info)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"dotnet msbuild failed: {output}{process.StandardError.ReadToEnd()}");
        using var json = System.Text.Json.JsonDocument.Parse(output);
        return json.RootElement.GetProperty("Properties").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? "");
    }

    // The repository itself: the committed bindings, manifest and gei.gd are what the generator writes.
    [Fact]
    public void TheRepository_IsCurrent()
    {
        var r = Generator.Run(Root, new AnalyzerOptions(), new IScriptTarget[] { new GDScriptTarget() });
        Assert.Equal("", Codes(r));
        Assert.Empty(Generator.Compare(Root, r));
    }
}
