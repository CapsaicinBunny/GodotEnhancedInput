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
        Assert.Contains("private Godot.Collections.Array<Node> get_nodes() => global::GodotEnhancedInput.ScriptCollectionRelease.AfterMarshalling(new Godot.Collections.Array<Node>(Nodes));", file);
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
        Assert.Contains("private bool was_pressed(Variant action)\n    {\n        try\n        {\n            if (((IReader)this).ScriptAction(action, \"was_pressed\") is not { } resolved0) return default;\n"
                        + "            return WasPressed(resolved0);\n        }\n        finally\n        {\n            action.Dispose();\n        }\n    }", file);
        Assert.Contains("if (((IReader)this).ScriptAction(action, \"get_state\") is not { } resolved0) return default;\n            return global::GodotEnhancedInput.ScriptCollectionRelease.AfterMarshalling(Convert.Data(GetState(resolved0)));", file);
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
        Assert.Equal("SB054 SB054 SB054", Codes(r, Severity.Warning));   // each one listed
        // Strict (D16): every public script method written by hand is an error, the forwarders and close, which does more.
        Assert.Equal("SB054 SB054 SB054", Codes(Run(Header + """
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

    // D16: a hand-written form is an exception only with a reason and a plan; strict still lists it, without failing.
    [Fact]
    public void Strict_AllowsAHandWrittenForm_OnlyWithAReasonAndAPlan()
    {
        const string Source = Header + """
            [assembly: ScriptApi(typeof(Thing))]
            [assembly: ScriptManual(typeof(Thing), nameof(Thing.Close), "close", Reason = "why", Plan = "how")]
            [assembly: ScriptManual(typeof(Thing), nameof(Thing.Open), "open", Reason = "why")]
            public partial class Thing : RefCounted
            {
                public void Close() { }
                public void close() => Close();
                public void Open() { }
                public void open() => Open();
            }
            """;
        var r = Run(Source, strict: true);
        Assert.Equal("SB054", Codes(r));                    // open: a reason without a plan is no exception
        Assert.Equal("SB054", Codes(r, Severity.Warning));  // close: allow-listed, and listed
        Assert.Contains(r.Diagnostics, d => d.Code == "SB054" && d.Severity == Severity.Warning && d.Message.Contains("why (plan: how)"));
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
            [assembly: ScriptBind(typeof(Thing), nameof(Thing.Feature), "feature", Property = true)]
            [assembly: ScriptManual(typeof(Thing), nameof(Thing.ForAll), "for_all_route", On = typeof(Host))]
            public partial class Thing : RefCounted
            {
                public Node Feature => null;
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
        Assert.Equal(FormOrigin.Generated, feature.Origin);
        Assert.Contains("public Node feature => Feature;", r.Files["addons/x/Generated/Thing.Bindings.g.cs"]);
        Assert.Equal(FormOrigin.Manual, Method(r, "Host", "for_all_route").Origin);
    }

    // A script property over a C# property with a public setter is assigned as it is read (options.name = "p1"): one
    // script member with a set accessor, no set_ method; an enum crosses as its 64-bit number (U-C), so the getter
    // answers the number too and the setter refuses one the enum cannot hold (owner's Step 4 decision 1).
    [Fact]
    public void AScriptPropertyWithAPublicSetter_IsAssignable_AndAnEnumOneCrossesAsItsNumber()
    {
        var r = Run(Header + """
            [assembly: ScriptApi(typeof(Thing))]
            [assembly: ScriptBind(typeof(Thing), nameof(Thing.Label), "label", Property = true)]
            [assembly: ScriptBind(typeof(Thing), nameof(Thing.Mode), "mode", Property = true)]
            public enum Mode { A, B }
            public partial class Thing : RefCounted
            {
                [IgnoreMember] public string Label { get; set; } = "x";
                [IgnoreMember] public Mode Mode { get; set; }
            }
            """);
        Assert.Equal("", Codes(r));
        var label = Method(r, "Thing", "label");
        Assert.True(label.IsProperty && label.Writable);
        Assert.Null(r.Model.Types.Single(t => t.Name == "Thing").Methods.FirstOrDefault(m => m.Name == "set_label"));
        var file = r.Files["addons/x/Generated/Thing.Bindings.g.cs"];
        Assert.Contains("public string label\n    {\n        get => Label;\n        set => Label = value;\n    }", file);
        Assert.Contains("public long mode\n    {\n        get => (long)Mode;\n        set\n        {\n"
                        + "            if (!global::GodotEnhancedInput.ScriptArguments.Enum(value, \"mode\", \"value\", out Mode enum0)) return;\n"
                        + "            Mode = enum0;\n        }\n    }", file);
        Assert.Contains("\"kind\": \"property\"", r.Files["docs/bindings/gdscript.json"]);
    }

    // Scripts have no overloads: each overload names its forms; two names are the short form (the optional arguments
    // take the member's own defaults) and the full one (D1, D15). An unclassified overload is an error.
    [Fact]
    public void Overloads_AreBoundOneByOne_WithShortAndFullForms()
    {
        var r = Run(Header + """
            [assembly: ScriptApi(typeof(Thing))]
            public partial class Thing : RefCounted
            {
                [ScriptBind("push", "push_at")] public bool Push(string name, int priority = 3) => true;
                [ScriptIgnore("C# only")] public bool Push(Node node) => true;
            }
            """);
        Assert.Equal("", Codes(r));
        var file = r.Files["addons/x/Generated/Thing.Bindings.g.cs"];
        Assert.Contains("public bool push(string name) => Push(name);", file);
        Assert.Contains("public bool push_at(string name, int priority) => Push(name, priority);", file);
        Assert.Contains("<inheritdoc cref=\"Push(string, int)\"/>", file);

        var unclassified = Run(Header + """
            [assembly: ScriptApi(typeof(Thing))]
            public partial class Thing : RefCounted
            {
                [ScriptBind("push")] public bool Push(string name) => true;
                public bool Push(Node node) => true;
            }
            """);
        Assert.Contains(unclassified.Diagnostics, d => d.Code == "SB021" && d.Message.Contains("one of 2 overloads", StringComparison.Ordinal));
    }

    // D6: a reader's generic read is bound as the assembly's one list of typed reads, through the shared generic adapter;
    // Via forwards a form to a shared internal adapter, whose parameters are the script's.
    [Fact]
    public void TypedReads_AndAdapterForms_AreGenerated()
    {
        var r = Run(Header + """
            [assembly: ScriptApi(typeof(Reader))]
            [assembly: ScriptRead("get_bool", typeof(bool))]
            [assembly: ScriptRead("get_pose", "Pose3D", "Values.Pose")]
            public enum ActionValueKind { Pose3D }
            public partial class Act : Resource { }
            internal static class Values { public static Godot.Collections.Dictionary Pose(int value) => null; }
            internal static class ScriptActionReads
            {
                public static T Get<T>(Reader reader, Variant action, string method) => default;
                public static Godot.Collections.Dictionary Structured(Reader reader, Variant action, ActionValueKind kind, System.Func<int, Godot.Collections.Dictionary> build, string method) => null;
                public static bool HasValue(Reader reader, Variant action, string method) => false;
            }
            public partial class Reader : RefCounted
            {
                [ScriptReads] public T Read<T>(Act action) => default;
                [ScriptBind("has_value", Via = "ScriptActionReads.HasValue")] public bool TryRead<T>(Act action, out T value) { value = default; return false; }
            }
            """);
        Assert.Equal("", Codes(r));
        var file = r.Files["addons/x/Generated/Reader.Bindings.g.cs"];
        Assert.Contains("private bool get_bool(Variant action)\n    {\n        try\n        {\n            return global::GodotEnhancedInput.ScriptActionReads.Get<bool>(this, action, \"get_bool\");\n        }\n        finally\n        {\n            action.Dispose();\n        }\n    }", file);
        Assert.Contains("ScriptActionReads.Structured(this, action, global::GodotEnhancedInput.ActionValueKind.Pose3D, v => global::GodotEnhancedInput.Values.Pose(v), \"get_pose\")", file);
        Assert.Contains("private bool has_value(Variant action)\n    {\n        try\n        {\n            return global::GodotEnhancedInput.ScriptActionReads.HasValue(this, action, \"has_value\");\n        }\n        finally\n        {\n            action.Dispose();\n        }\n    }", file);
    }

    // #169 option B: a script form that takes a Variant is GDScript's alone too: written private, [ScriptReachable] with
    // the reason, and it disposes Godot's copy of each Variant argument in a finally that covers the checks, a refusal
    // (the guard's catch), an early return and the call; parameters of other types are not disposed. A collection form
    // that takes one releases both, under the reason that says so. The script contract is what a public form's would be.
    private const string ReleasedArguments = Header + """
        [assembly: ScriptApi(typeof(Thing))]
        [assembly: ScriptParameter(typeof(Act), "ScriptAction")]
        public partial class Act : Resource { }
        internal interface IReader { Act ScriptAction(Variant action, string method); }
        public partial class Thing : RefCounted, IReader
        {
            Act IReader.ScriptAction(Variant action, string method) => null;
            public bool WasPressed(Act action) => false;
            public Godot.Collections.Dictionary Describe(Act action, int depth) => null;
            public void Mark(string name, int count) { }
            [ScriptBind("set_value", Via = nameof(ScriptSetValue))] public void SetValue(float value) { }
            [IgnoreMember] private bool ScriptSetValue(Variant value, Variant extra, string method) => true;
        }
        internal static class ScriptCollectionRelease
        {
            internal static Godot.Collections.Dictionary AfterMarshalling(Godot.Collections.Dictionary dictionary) => dictionary;
        }
        """;

    [Fact]
    public void AFormTakingAVariant_IsAPrivateAdapter_ThatDisposesTheGluesCopies_OnEveryPath()
    {
        var r = Run(ReleasedArguments, strict: true);
        Assert.Equal("", Codes(r));
        var file = r.Files["addons/x/Generated/Thing.Bindings.g.cs"];
        Assert.Contains($"    [ScriptReachable({SymbolDisplay(Analyzer.ArgumentsReason)})]\n    private bool was_pressed(Variant action)\n    {{\n        try\n        {{\n"
                        + "            if (((IReader)this).ScriptAction(action, \"was_pressed\") is not { } resolved0) return default;\n"
                        + "            return WasPressed(resolved0);\n        }\n        finally\n        {\n            action.Dispose();\n        }\n    }", file);
        Assert.Contains($"    [ScriptReachable({SymbolDisplay(Analyzer.ReleasedBothReason)})]\n    private Godot.Collections.Dictionary describe(Variant action, int depth)", file);
        Assert.Contains("return global::GodotEnhancedInput.ScriptCollectionRelease.AfterMarshalling(Describe(resolved0, depth));\n        }\n        finally\n        {\n            action.Dispose();\n        }", file);
        Assert.Contains("    public void mark(string name, int count) => Mark(name, count);", file);
        Assert.Contains("finally\n        {\n            value.Dispose();\n            extra.Dispose();\n        }", file);
        Assert.DoesNotContain("depth.Dispose()", file);
        Assert.DoesNotContain("name.Dispose()", file);
        foreach (var form in new[] { "was_pressed", "describe", "set_value" })
        {
            var m = Method(r, "Thing", form);
            Assert.True(m.Private, form);
            Assert.NotEmpty(m.ReleasedArguments);
        }
        Assert.False(Method(r, "Thing", "mark").Private);
        Assert.Empty(Method(r, "Thing", "mark").ReleasedArguments);
        Assert.Equal("Act", Method(r, "Thing", "was_pressed").Parameters[0].Accepts);   // the script contract is unchanged
        Assert.Contains("\"name\": \"was_pressed\"", r.Files["docs/bindings/gdscript.json"]);
    }

    // Negative control: without its approved entry the released form fails SB055 like any other script-only member.
    [Fact]
    public void AFormTakingAVariant_NeedsItsApprovedEntry()
    {
        Assert.Equal("Debug: SB055 SB055 SB055 | ExportDebug: SB055 SB055 SB055 | ExportRelease: SB055 SB055 SB055",
            Summary(ApprovalErrors(ReleasedArguments, Array.Empty<ApprovedMember>())));
        string Entry(string name, string signature) => $$"""
            { "declaringType": "GodotEnhancedInput.Thing", "kind": "method", "name": "{{name}}", "signature": "{{signature}}",
              "configurations": ["Debug", "ExportDebug", "ExportRelease"], "reason": "why", "approval": "test" }
            """;
        var approved = Approvals.Parse("{ \"approved\": [" + string.Join(",",
            Entry("was_pressed", "private System.Boolean was_pressed(Godot.Variant)"),
            Entry("describe", "private Godot.Collections.Dictionary describe(Godot.Variant, System.Int32)"),
            Entry("set_value", "private System.Boolean set_value(Godot.Variant, Godot.Variant)")) + "] }");
        Assert.Equal("Debug:  | ExportDebug:  | ExportRelease: ", Summary(ApprovalErrors(ReleasedArguments, approved)));
    }

    // #169 (owner, 2026-12-20): a script form that takes a Godot collection is a private adapter too, which disposes the
    // wrapper Godot's glue made for the script's collection (null-safe: a script may pass null); a form that also takes a
    // Variant releases both under the mixed reason. Other parameters are left alone.
    private const string ReleasedCollections = Header + """
        [assembly: ScriptApi(typeof(Thing))]
        public partial class Thing : RefCounted
        {
            [ScriptBind("with_items", Via = nameof(ScriptWithItems))] public Thing WithItems(params int[] items) => this;
            [IgnoreMember] private Thing ScriptWithItems(Godot.Collections.Array items, string method) => this;
            [ScriptBind("set_pose", Via = nameof(ScriptSetPose))] public bool SetPose(string name, float x) => true;
            [IgnoreMember] private bool ScriptSetPose(string name, Godot.Collections.Dictionary pose, Variant extra, string method) => true;
            public void Mark(string name) { }
        }
        """;

    [Fact]
    public void AFormTakingACollection_IsAPrivateAdapter_ThatDisposesTheGluesWrapper()
    {
        var r = Run(ReleasedCollections, strict: true);
        Assert.Equal("", Codes(r));
        var file = r.Files["addons/x/Generated/Thing.Bindings.g.cs"];
        Assert.Contains($"    [ScriptReachable({SymbolDisplay(Analyzer.CollectionArgumentsReason)})]\n    private Thing with_items(Godot.Collections.Array items)", file);
        Assert.Contains("finally\n        {\n            items?.Dispose();\n        }", file);
        Assert.Contains($"    [ScriptReachable({SymbolDisplay(Analyzer.ReleasedMixedReason)})]\n    private bool set_pose(string name, Godot.Collections.Dictionary pose, Variant extra)", file);
        Assert.Contains("finally\n        {\n            pose?.Dispose();\n            extra.Dispose();\n        }", file);
        Assert.DoesNotContain("name.Dispose()", file);
        Assert.DoesNotContain("name?.Dispose()", file);
        Assert.Contains("    public void mark(string name) => Mark(name);", file);
        Assert.Equal(new[] { "items" }, Method(r, "Thing", "with_items").ReleasedArguments);
        Assert.Contains("\"name\": \"with_items\"", r.Files["docs/bindings/gdscript.json"]);
    }

    // Negative control: without their approved entries the two forms fail SB055.
    [Fact]
    public void AFormTakingACollection_NeedsItsApprovedEntry()
    {
        Assert.Equal("Debug: SB055 SB055 | ExportDebug: SB055 SB055 | ExportRelease: SB055 SB055",
            Summary(ApprovalErrors(ReleasedCollections, Array.Empty<ApprovedMember>())));
    }

    [Fact]
    public void AScriptPropertyAssignedAVariant_IsAnError()
    {
        var r = Run(Header + """
            [assembly: ScriptApi(typeof(Thing))]
            [assembly: ScriptBind(typeof(Thing), nameof(Thing.Value), "value", Property = true)]
            public partial class Thing : RefCounted
            {
                public Variant Value { get; set; }
            }
            """);
        Assert.Contains("SB057", Codes(r));
    }

    // A Via adapter that takes the script's number as a long (checking it itself) keeps the member's enum in the
    // manifest: the parameter is described as the enum it stands for (U-C), as the member's direct form would be.
    [Fact]
    public void AViaAdaptersLong_ForTheMembersEnum_IsDescribedAsThatEnum()
    {
        var r = Run(Header + """
            [assembly: ScriptEnum(typeof(Mode), "Mode")]
            [assembly: ScriptApi(typeof(Thing))]
            public enum Mode { Off, On }
            public partial class Thing : RefCounted
            {
                [ScriptBind("use", Via = nameof(ScriptUse))] public bool Use(Mode mode, int count) => true;
                private bool ScriptUse(long mode, long count, string method) => true;
            }
            """);
        Assert.Equal("", Codes(r));
        Assert.Contains("public bool use(long mode, long count) => ScriptUse(mode, count, \"use\");", r.Files["addons/x/Generated/Thing.Bindings.g.cs"]);
        var manifest = r.Files.Single(f => f.Key.EndsWith("gdscript.json", StringComparison.Ordinal)).Value;
        var use = manifest[manifest.IndexOf("\"use\"", StringComparison.Ordinal)..];
        Assert.Matches("\"name\": \"mode\",\\s*\"type\": \"int\",\\s*\"enum\": \"[A-Za-z.]*Mode\"", use);
        Assert.Matches("\"name\": \"count\",\\s*\"type\": \"int\"\\s*}", use);   // a long for an int stays an int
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
        var file = r.Files["addons/x/Generated/Thing.Bindings.g.cs"];
        // Scripts pass any int (a long): one the enum's type cannot hold is refused before the call (D8).
        Assert.Contains("public bool use(long mode)\n    {\n        if (!global::GodotEnhancedInput.ScriptArguments.Enum(mode, \"use\", \"mode\", out ", file);
        Assert.Contains(" enum0)) return default;\n        return Use(enum0);\n    }", file);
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
    // [IgnoreMember] on each, and --annotate adds it.
    [Fact]
    public void ANonpublicMemberGodotRegisters_MustBeIgnored_AndAnnotateMarksIt()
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
            Annotations.HideRegistered(dir.FullName, r with { ToHide = ScriptSurface.NonPublic(b, t) });
            string text = File.ReadAllText(Path.Combine(dir.FullName, "Source.cs"));
            Assert.Contains("    [IgnoreMember]\n    private bool _open;", text);
            Assert.Contains("    [IgnoreMember]\n    internal void Reset()", text);
            var after = SourceSet.FromSources(new[] { ("addons/x/Attributes.cs", Attributes), ("Source.cs", text) });
            var (b2, t2, _) = after.AsBuilt(Array.Empty<(string, string)>());
            Assert.Empty(ScriptSurface.NonPublic(b2, t2));
        }
        finally { dir.Delete(recursive: true); }
    }

    // One rule keeps a nonpublic member registered: a [Tool] class's (or its nested class's) fields and properties, which
    // the editor's reload saves and restores through the registration. Its methods are hidden like any other.
    [Fact]
    public void ToolClassData_StaysRegistered_WithItsReason()
    {
        const string source = Header + """
            [assembly: ScriptApi(typeof(Thing))]
            [Tool]
            public partial class Thing : Node
            {
                public bool IsOpen => _open;
                private bool _open;
                internal string Label { get; set; }
                private void Rebuild() { }
                public partial class Part : RefCounted { private int _count; }
            }
            public partial class Other : RefCounted
            {
                private int _state;
                private void Later() { }
            }
            """;
        var (built, trees, _) = Sources(source).AsBuilt(Array.Empty<(string, string)>());
        var all = ScriptSurface.NonPublic(built, trees).Select(e => $"{e.Type.Name}.{e.Member.Name}={e.Kept ?? "hide"}").Order(StringComparer.Ordinal);
        Assert.Equal(new[]
        {
            "Other.Later=hide", "Other._state=hide",
            "Part._count=[Tool] class: the editor's reload restores it",
            "Thing.Label=[Tool] class: the editor's reload restores it", "Thing.Rebuild=hide",
            "Thing._open=[Tool] class: the editor's reload restores it",
        }, all);
    }

    // SB052's one exception: a nonpublic member kept by a decision recorded on the member itself, such as a callback the
    // engine calls by name. The attribute on the class keeps none of its nonpublic members.
    [Fact]
    public void ANonpublicMember_IsKeptOnlyByADecisionOnTheMemberItself()
    {
        const string source = Header + """
            [assembly: ScriptApi(typeof(Thing))]
            public partial class Thing : RefCounted
            {
                public bool IsOpen => true;
                [ScriptReachable("the engine calls it by name")] private void OnSignal(long device) { }
                private void Other() { }
            }
            [ScriptReachable("decided for the public members")]
            public partial class Whole : RefCounted { private void Hidden() { } }
            """;
        var (built, trees, _) = Sources(source).AsBuilt(Array.Empty<(string, string)>());
        var all = ScriptSurface.NonPublic(built, trees).Select(e => $"{e.Type.Name}.{e.Member.Name}={e.Kept ?? "hide"}").Order(StringComparer.Ordinal);
        Assert.Equal(new[] { "Thing.OnSignal=accepted: the engine calls it by name", "Thing.Other=hide", "Whole.Hidden=hide" }, all);
    }

    // D12, and U-A for every class: Godot also registers the public C# members under their C# names, beside the
    // generated snake_case API. Each must be [IgnoreMember] (SB053), but for what Godot or the editor needs by that name
    // or what a recorded decision keeps ([ScriptReachable]).
    [Fact]
    public void ThePascalCaseSecondSurface_OfEveryClass_MustBeIgnored_ButForWhatGodotNeeds()
    {
        const string source = Header + """
            [assembly: ScriptApi(typeof(Thing))]
            public partial class Thing : Node
            {
                public bool IsOpen => true;
                public void Close() { }
                [IgnoreMember] public void Hidden() { }
                [Export] public int Count { get; set; }
                public override void _Ready() { }
                public override string ToString() => "thing";
                public virtual void Customize() { }
            }
            public partial class NotScriptFacing : RefCounted { public void Open() { } }
            public partial class Kept : Resource { [ScriptReachable("decided")] public int Size { get; set; } }
            """;
        var (built, trees, _) = Sources(source).AsBuilt(Array.Empty<(string, string)>());
        var all = ScriptSurface.SecondSurface(built, trees).Select(e => $"{e.Type.Name}.{e.Member.Name}={e.Kept ?? "hide"}").Order(StringComparer.Ordinal);
        Assert.Equal(new[]
        {
            "Kept.Size=accepted: decided", "NotScriptFacing.Open=hide",
            "Thing.Close=hide", "Thing.Count=[Export]", "Thing.Customize=virtual", "Thing.IsOpen=hide",
            "Thing.ToString=overrides an engine or .NET member", "Thing._Ready=engine callback",
        }, all);
        Assert.Equal("SB053", ScriptSurface.ToDiagnostic(ScriptSurface.SecondSurface(built, trees).First(e => e.Member.Name == "Close")).Code);
    }

    // The approved list's exceptions (SB055): each member a [ScriptReachable] decision keeps registered must be an entry
    // with its declaring type, its complete signature and the configuration. These tests approve one, for the editor build
    // only, like the plugin's one exception, and try every way around it.
    private const string ApprovedForTests = """
        { "approved": [ {
            "declaringType": "GodotEnhancedInput.Thing", "kind": "method", "name": "OnSignal",
            "signature": "private System.Void OnSignal(System.Int64)", "configurations": ["Debug"],
            "reason": "the engine calls it by name", "approval": "test" } ] }
        """;

    private static readonly IReadOnlyList<ApprovedMember> Approved = Approvals.Parse(ApprovedForTests);

    private const string Approvable = Header + """
        public partial class Thing : RefCounted
        {
        #if TOOLS
            [ScriptReachable("the engine calls it by name")] private void OnSignal(long device) { }
        #endif
        PROBE
        }
        """;

    // SB055 for each configuration of the source, as the generator checks it.
    private static Dictionary<string, List<Diagnostic>> ApprovalErrors(string source, IReadOnlyList<ApprovedMember>? approved = null)
        => BuildConfiguration.All.ToDictionary(c => c.Name, c =>
        {
            var set = Sources(source, c);
            return Generator.CheckApprovals(set, Generator.Run(set, new AnalyzerOptions(), new IScriptTarget[] { new GDScriptTarget("addons/x") }, "addons/x"),
                approved ?? Approved).ToList();
        });

    // The same rules on the assembly each configuration compiles to (--check-built): the source with Godot's generators,
    // emitted, then read back from its metadata and IL alone.
    private static Dictionary<string, List<Diagnostic>> BuiltErrors(string source, IReadOnlyList<ApprovedMember>? approved = null, bool withBindings = false)
    {
        var images = BuildConfiguration.All.ToDictionary(c => c, c => Compile(source, c, withBindings));
        var shipped = BuiltSurface.Types(images[BuildConfiguration.ExportRelease]);
        return images.ToDictionary(i => i.Key.Name, i => BuiltSurface.Check(BuiltSurface.Read(i.Value), approved ?? Approved, i.Key.Name, "test.dll", shipped));
    }

    private static byte[] Compile(string source, BuildConfiguration configuration, bool withBindings = false)
    {
        // With the bindings the generator writes for the source, as the game's build compiles them.
        var bindings = withBindings
            ? Run(source).Files.Where(f => f.Key.EndsWith(SourceSet.GeneratedSuffix, StringComparison.Ordinal)).Select(f => (f.Key, f.Value)).ToArray()
            : Array.Empty<(string, string)>();
        var (built, _, godot) = Sources(source, configuration).AsBuilt(bindings);
        Assert.Empty(SourceSet.ErrorsOf(built, godot));
        using var image = new MemoryStream();
        var emitted = built.Emit(image);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
        return image.ToArray();
    }

    private static string Summary(Dictionary<string, List<Diagnostic>> errors)
        => string.Join(" | ", errors.Select(e => $"{e.Key}: {string.Join(" ", e.Value.Select(d => d.Code))}"));

    // #169: a script form that returns a Godot collection is GDScript's alone: written private (C# code uses the member),
    // [ScriptReachable] with the reason, and its collection handed to ScriptCollectionRelease; the script contract
    // (name, parameters, Array[T] or Dictionary) is what a public form's would be. A form that returns anything else stays public.
    private const string Released = Header + """
        [assembly: ScriptApi(typeof(Thing))]
        public partial class Thing : RefCounted
        {
            public System.Collections.Generic.IReadOnlyList<Node> Nodes => null;
            public Godot.Collections.Dictionary Describe(int depth) => null;
            public int Count => 0;
            public System.Collections.Generic.IReadOnlyList<string> Ids => null;
        }
        internal static class ScriptCollectionRelease
        {
            internal static Godot.Collections.Array<T> AfterMarshalling<[MustBeVariant] T>(Godot.Collections.Array<T> array) => array;
            internal static Godot.Collections.Dictionary AfterMarshalling(Godot.Collections.Dictionary dictionary) => dictionary;
        }
        """;

    [Fact]
    public void ACollectionReturningForm_IsAPrivateAdapter_ThatReleasesItsCollection_WithTheSameScriptContract()
    {
        var r = Run(Released, strict: true);
        Assert.Equal("", Codes(r));
        var file = r.Files["addons/x/Generated/Thing.Bindings.g.cs"];
        var reason = SymbolDisplay(Analyzer.ReleasedReason);
        Assert.Contains($"    [ScriptReachable({reason})]\n    private Godot.Collections.Array<Node> get_nodes() => "
                        + "global::GodotEnhancedInput.ScriptCollectionRelease.AfterMarshalling(new Godot.Collections.Array<Node>(Nodes));", file);
        Assert.Contains($"    [ScriptReachable({reason})]\n    private Godot.Collections.Dictionary describe(int depth) => "
                        + "global::GodotEnhancedInput.ScriptCollectionRelease.AfterMarshalling(Describe(depth));", file);
        Assert.Contains("    public int get_count() => Count;", file);
        Assert.Contains("    public string[] get_ids() => ", file);
        Assert.True(Method(r, "Thing", "get_nodes").Private);
        Assert.True(Method(r, "Thing", "describe").Private);
        Assert.False(Method(r, "Thing", "get_count").Private);
        Assert.False(Method(r, "Thing", "get_ids").Private);
        Assert.Contains("\"name\": \"get_nodes\"", r.Files["docs/bindings/gdscript.json"]);
        Assert.Contains("\"name\": \"describe\"", r.Files["docs/bindings/gdscript.json"]);
    }

    private static string SymbolDisplay(string text) => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(text, quote: true);

    [Fact]
    public void ACollectionReturningScriptProperty_IsAnError()
    {
        var r = Run(Header + """
            [assembly: ScriptApi(typeof(Thing))]
            [assembly: ScriptBind(typeof(Thing), nameof(Thing.Nodes), "nodes", Property = true)]
            public partial class Thing : RefCounted
            {
                public System.Collections.Generic.IReadOnlyList<Node> Nodes => null;
            }
            """);
        Assert.Equal("SB057", Codes(r));
    }

    // The adapter stays registered for scripts by its decision, so it is an approved entry in each configuration it is
    // built in (SB055), in the source and in the built assembly; unapproved, every configuration fails.
    [Fact]
    public void ACollectionAdapter_NeedsItsApprovedEntry_InEveryConfiguration()
    {
        Assert.Equal("Debug: SB055 SB055 | ExportDebug: SB055 SB055 | ExportRelease: SB055 SB055", Summary(ApprovalErrors(Released, Array.Empty<ApprovedMember>())));
        var approved = Approvals.Parse("""
            { "approved": [ {
                "declaringType": "GodotEnhancedInput.Thing", "kind": "method", "name": "get_nodes",
                "signature": "private Godot.Collections.Array`1[Godot.Node] get_nodes()", "configurations": ["Debug", "ExportDebug", "ExportRelease"],
                "reason": "why", "approval": "test" }, {
                "declaringType": "GodotEnhancedInput.Thing", "kind": "method", "name": "describe",
                "signature": "private Godot.Collections.Dictionary describe(System.Int32)", "configurations": ["Debug", "ExportDebug", "ExportRelease"],
                "reason": "why", "approval": "test" } ] }
            """);
        Assert.Equal("Debug:  | ExportDebug:  | ExportRelease: ", Summary(ApprovalErrors(Released, approved)));
        Assert.Equal("Debug: SB055 SB055 | ExportDebug: SB055 SB055 | ExportRelease: SB055 SB055", Summary(BuiltErrors(Released, Array.Empty<ApprovedMember>(), withBindings: true)));
        Assert.Equal("Debug:  | ExportDebug:  | ExportRelease: ", Summary(BuiltErrors(Released, approved, withBindings: true)));
    }

    [Fact]
    public void TheApprovedException_PassesInItsConfiguration_InTheSourceAndTheBuiltAssembly()
    {
        var source = Approvable.Replace("PROBE", "");
        Assert.Equal("Debug:  | ExportDebug:  | ExportRelease: ", Summary(ApprovalErrors(source)));
        Assert.Equal("Debug:  | ExportDebug:  | ExportRelease: ", Summary(BuiltErrors(source)));
        var debug = BuiltSurface.Read(Compile(source, BuildConfiguration.Editor));
        Assert.Contains(debug, r => r.Name == "OnSignal" && r.Decision != null && r.Signature == "private System.Void OnSignal(System.Int64)");
        Assert.DoesNotContain(BuiltSurface.Read(Compile(source, BuildConfiguration.ExportRelease)), r => r.Name == "OnSignal");
    }

    // The bypass the review reproduced: a [ScriptReachable] member only the export builds compile. The editor build (and the
    // engine test, which runs it) never sees it; a shipped game would.
    [Fact]
    public void AnExportOnlyDecision_FailsTheExportBuilds()
    {
        var source = Approvable.Replace("PROBE", "#if !TOOLS\n    [ScriptReachable(\"probe\")] private void ReviewProbe(long a) { }\n#endif");
        foreach (var errors in new[] { ApprovalErrors(source), BuiltErrors(source) })
        {
            Assert.Equal("Debug:  | ExportDebug: SB055 | ExportRelease: SB055", Summary(errors));
            Assert.Contains("GodotEnhancedInput.Thing.ReviewProbe (method private System.Void ReviewProbe(System.Int64))", errors["ExportRelease"].Single().Message);
            Assert.Contains("does not approve it", errors["ExportRelease"].Single().Message);
        }
    }

    // An approved member that leaves #if TOOLS is outside its approval in the export builds.
    [Fact]
    public void AnEditorOnlyApproval_FailsWhereverElseTheMemberIsCompiled()
    {
        var source = Approvable.Replace("#if TOOLS\n", "").Replace("#endif\n", "").Replace("PROBE", "");
        foreach (var errors in new[] { ApprovalErrors(source), BuiltErrors(source) })
        {
            Assert.Equal("Debug:  | ExportDebug: SB055 | ExportRelease: SB055", Summary(errors));
            Assert.Contains("approves it only for Debug", errors["ExportDebug"].Single().Message);
        }
    }

    // A second, unapproved decision under #if TOOLS (where the approved one lives): the editor build fails.
    [Fact]
    public void AnEditorOnlyDecision_FailsTheEditorBuild()
    {
        var source = Approvable.Replace("PROBE", "#if TOOLS\n    [ScriptReachable(\"probe\")] private void Later(long a) { }\n#endif");
        foreach (var errors in new[] { ApprovalErrors(source), BuiltErrors(source) })
        {
            Assert.Equal("Debug: SB055 | ExportDebug:  | ExportRelease: ", Summary(errors));
            Assert.Contains("GodotEnhancedInput.Thing.Later (method private System.Void Later(System.Int64))", errors["Debug"].Single().Message);
        }
    }

    // An overload of the approved member is another member: its signature is not approved.
    [Fact]
    public void AnOverloadOfTheApprovedMember_IsNotApproved()
    {
        var source = Approvable.Replace("PROBE", "#if TOOLS\n    [ScriptReachable(\"probe\")] private void OnSignal(long device, bool connected) { }\n#endif");
        foreach (var errors in new[] { ApprovalErrors(source), BuiltErrors(source) })
        {
            Assert.Equal("Debug: SB055 | ExportDebug:  | ExportRelease: ", Summary(errors));
            Assert.Contains("approves another signature: private System.Void OnSignal(System.Int64)", errors["Debug"].Single().Message);
        }
        // So is the approved member with another signature (a changed parameter type, a changed access).
        foreach (var changed in new[] { "private void OnSignal(int device)", "internal void OnSignal(long device)", "private static void OnSignal(long device)" })
        {
            var other = Approvable.Replace("private void OnSignal(long device)", changed).Replace("PROBE", "");
            Assert.Equal("Debug: SB055 SB055 | ExportDebug:  | ExportRelease: ", Summary(ApprovalErrors(other)));
            Assert.Equal("Debug: SB055 SB055 | ExportDebug:  | ExportRelease: ", Summary(BuiltErrors(other)));
        }
    }

    // A nested class's member of the approved name and signature has another declaring type.
    [Fact]
    public void TheApprovedMember_OnANestedType_IsNotApproved()
    {
        var source = Approvable.Replace("PROBE", "    public partial class Inner : RefCounted { [ScriptReachable(\"probe\")] private void OnSignal(long device) { } }");
        foreach (var errors in new[] { ApprovalErrors(source), BuiltErrors(source) })
        {
            Assert.Equal("Debug: SB055 | ExportDebug: SB055 | ExportRelease: SB055", Summary(errors));
            Assert.Contains("GodotEnhancedInput.Thing+Inner.OnSignal", errors["ExportRelease"].Single().Message);
        }
    }

    // [ScriptReachable] on a class keeps its public members (SB053's exception); on an internal class that is every
    // member scripts reach, and none of them is approved.
    [Fact]
    public void AClassLevelDecision_KeepsNothingTheListDoesNotApprove()
    {
        var source = Approvable.Replace("PROBE", "") + "\n[ScriptReachable(\"probe\")]\ninternal partial class Whole : RefCounted { public void Open(long a) { } [IgnoreMember] private void Hidden() { } }\n";
        foreach (var errors in new[] { ApprovalErrors(source), BuiltErrors(source) })
        {
            Assert.Equal("Debug: SB055 | ExportDebug: SB055 | ExportRelease: SB055", Summary(errors));
            Assert.Contains("GodotEnhancedInput.Whole.Open (method public System.Void Open(System.Int64))", errors["ExportRelease"].Single().Message);
        }
        // Its nonpublic member is SB052's to hide, as always: the built check finds it on the shipped class.
        Assert.Contains(BuiltErrors(source.Replace("[IgnoreMember] private void Hidden", "private void Hidden"))["ExportRelease"],
            d => d.Code == "SB052" && d.Message.Contains("Whole.Hidden", StringComparison.Ordinal));
    }

    // A property's accessors are part of its signature: a nonpublic setter beside a public getter is what scripts write
    // through, and an approval of a property approves only its exact accessors.
    [Fact]
    public void APropertysAccessors_ArePartOfItsApproval()
    {
        var source = Approvable.Replace("PROBE", "    [ScriptReachable(\"probe\")] public int Size { get; private set; }");
        foreach (var errors in new[] { ApprovalErrors(source), BuiltErrors(source) })
        {
            Assert.Equal("Debug: SB055 | ExportDebug: SB055 | ExportRelease: SB055", Summary(errors));
            Assert.Contains("(property System.Int32 Size { public get; private set; })", errors["ExportRelease"].Single().Message);
        }
        var approvedOther = Approvals.Parse(ApprovedForTests.Replace("\"approval\": \"test\" } ] }", """
            "approval": "test" }, { "declaringType": "GodotEnhancedInput.Thing", "kind": "property", "name": "Size",
                   "signature": "System.Int32 Size { public get; public set; }", "configurations": ["Debug", "ExportDebug", "ExportRelease"],
                   "reason": "test", "approval": "test" } ] }
            """));
        Assert.Equal(2, approvedOther.Count);
        foreach (var errors in new[] { ApprovalErrors(source, approvedOther), BuiltErrors(source, approvedOther) })
        {
            Assert.Equal("Debug: SB055 SB055 | ExportDebug: SB055 SB055 | ExportRelease: SB055 SB055", Summary(errors));
            Assert.Contains(errors["ExportRelease"], d => d.Message.Contains("approves another signature: System.Int32 Size { public get; public set; }", StringComparison.Ordinal));
        }
        // A nonpublic setter scripts reach on a property no rule keeps is SB052's to hide in the built check too.
        var bare = Approvable.Replace("PROBE", "    public int Size { get; private set; }");
        Assert.Contains(BuiltErrors(bare)["ExportRelease"], d => d.Code == "SB052" && d.Message.Contains("Thing.Size", StringComparison.Ordinal));
    }

    // An entry approved for a configuration whose member is gone fails too: the list stays what the code does.
    [Fact]
    public void AnApprovedMemberThatIsGone_FailsItsConfiguration()
    {
        var source = Approvable.Replace("[ScriptReachable(\"the engine calls it by name\")] private", "[IgnoreMember] private").Replace("PROBE", "");
        foreach (var errors in new[] { ApprovalErrors(source), BuiltErrors(source) })
        {
            Assert.Equal("Debug: SB055 | ExportDebug:  | ExportRelease: ", Summary(errors));
            Assert.Contains("is approved for this configuration", errors["Debug"].Single().Message);
        }
    }

    [Theory]
    [InlineData("\"configurations\": [\"Debug\"]", "\"configurations\": [\"Editor\"]")]
    [InlineData("\"configurations\": [\"Debug\"]", "\"configurations\": []")]
    [InlineData("\"kind\": \"method\"", "\"kind\": \"class\"")]
    [InlineData("\"reason\": \"the engine calls it by name\", ", "")]
    [InlineData("\"name\": \"OnSignal\"", "\"name\": \"Other\"")]
    [InlineData("} ] }", "}, { \"declaringType\": \"GodotEnhancedInput.Thing\", \"kind\": \"method\", \"name\": \"OnSignal\", \"signature\": \"private System.Void OnSignal(System.Int64)\", \"configurations\": [\"ExportRelease\"], \"reason\": \"r\", \"approval\": \"a\" } ] }")]
    public void AMalformedApprovedList_IsRefused(string from, string to)
    {
        Assert.Contains(from, ApprovedForTests, StringComparison.Ordinal);
        Assert.Throws<InvalidDataException>(() => Approvals.Parse(ApprovedForTests.Replace(from, to, StringComparison.Ordinal)));
    }

    // The repository's list: the exceptions the owner approved, and no other. #172: the calibration wizard's editor
    // callback, for the editor build only. #169: every script form that returns a Godot collection, private adapters
    // whose collections are released on the engine thread, in every build (the four user lists on 2026-12-18, the other
    // 48 on 2026-12-20, option A); and every script form that takes a Variant, private adapters that release the copies
    // Godot's glue makes of their Variant arguments (the other 114 on 2026-12-20, option B); and the three that take a
    // Godot collection, private adapters that release the wrapper Godot's glue makes for it (2026-12-20).
    [Fact]
    public void TheRepositorysApprovedList_IsTheApprovedExceptions()
    {
        var approved = Approvals.Load(Root)
            .Select(a => (a.DeclaringType, a.Kind, a.Signature, string.Join(",", a.Configurations)))
            .OrderBy(a => a.DeclaringType, StringComparer.Ordinal).ThenBy(a => a.Signature, StringComparer.Ordinal)
            .ToArray();
        const string Every = "Debug,ExportDebug,ExportRelease";
        Assert.Equal(new[]
        {
            ("GodotEnhancedInput.CalibrationWizard", "method", "private System.Void OnJoyConnectionChangedInEditor(System.Int64, System.Boolean)", "Debug"),
            ("GodotEnhancedInput.EnhancedInput", "method", "private Godot.Collections.Array`1[GodotEnhancedInput.InputDeviceInfo] get_devices()", Every),
            ("GodotEnhancedInput.EnhancedInput", "method", "private Godot.Collections.Array`1[GodotEnhancedInput.InputUser] get_device_users(GodotEnhancedInput.InputDeviceInfo)", Every),
            ("GodotEnhancedInput.EnhancedInput", "method", "private Godot.Collections.Array`1[GodotEnhancedInput.InputUser] get_reconnect_candidates(GodotEnhancedInput.InputDeviceInfo)", Every),
            ("GodotEnhancedInput.EnhancedInput", "method", "private Godot.Collections.Array`1[GodotEnhancedInput.InputUser] get_users()", Every),
            ("GodotEnhancedInput.EnhancedInput", "method", "private GodotEnhancedInput.EnhancedInputAction find_action(Godot.Variant)", Every),
            ("GodotEnhancedInput.EnhancedInput", "method", "private GodotEnhancedInput.InputRoute device_route(Godot.Variant)", Every),
            ("GodotEnhancedInput.EnhancedInput", "method", "private System.Boolean reset_all_input(Godot.Variant)", Every),
            ("GodotEnhancedInput.EnhancedInput", "method", "private System.Boolean set_device_control(System.String, System.Int32, System.String, Godot.Variant)", Every),
            ("GodotEnhancedInput.EnhancedInput", "method", "private System.Boolean set_device_pose(System.String, System.Int32, System.String, Godot.Collections.Dictionary)", Every),
            ("GodotEnhancedInput.InjectionHandle", "method", "private Godot.Collections.Dictionary get_value()", Every),
            ("GodotEnhancedInput.InjectionHandle", "method", "private System.Boolean cancel_with_reason(Godot.Variant)", Every),
            ("GodotEnhancedInput.InjectionHandle", "method", "private System.Boolean update(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private Godot.Collections.Dictionary get_custom(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private Godot.Collections.Dictionary get_pen(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private Godot.Collections.Dictionary get_pose(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private Godot.Collections.Dictionary get_pose2d(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private Godot.Collections.Dictionary get_ray(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private Godot.Collections.Dictionary get_sample(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private Godot.Collections.Dictionary get_skeleton(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private Godot.Collections.Dictionary get_state(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private Godot.Collections.Dictionary get_touch(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private Godot.Collections.Dictionary read(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private Godot.Quaternion get_rotation(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private Godot.Vector2 get_vector2(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private Godot.Vector3 get_vector3(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private Godot.Vector4 get_vector4(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private GodotEnhancedInput.ReadStatus get_read_status(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private GodotEnhancedInput.TriggerPhase get_phase(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private System.Boolean get_bool(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private System.Boolean has_buffered_trigger(Godot.Variant, System.Double)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private System.Boolean has_value(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private System.Boolean is_input_down(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private System.Boolean is_triggered(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private System.Boolean try_consume_buffered_trigger(Godot.Variant, System.Double)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private System.Boolean was_canceled(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private System.Boolean was_completed(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private System.Boolean was_pressed(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private System.Boolean was_released(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private System.Boolean was_started(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private System.Boolean was_triggered(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private System.Int32 get_int(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private System.Single get_float(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrame", "method", "private System.String get_option_id(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputFrameSnapshot", "method", "private Godot.Collections.Array get_actions()", Every),
            ("GodotEnhancedInput.InputFrameSnapshot", "method", "private Godot.Collections.Dictionary get_state(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputJoinAdapter", "method", "private Godot.Collections.Array`1[GodotEnhancedInput.InputUser] get_users()", Every),
            ("GodotEnhancedInput.InputRoute", "method", "private Godot.Collections.Array`1[GodotEnhancedInput.InputDeviceInfo] get_devices()", Every),
            ("GodotEnhancedInput.InputRoute", "method", "private GodotEnhancedInput.InputRoute with_devices(Godot.Collections.Array)", Every),
            ("GodotEnhancedInput.InputRoute", "method", "private GodotEnhancedInput.InputRoute without_devices(Godot.Collections.Array)", Every),
            ("GodotEnhancedInput.InputScope", "method", "private GodotEnhancedInput.ActionSubscription on(Godot.Variant, Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputScope", "method", "private GodotEnhancedInput.ActionSubscription on_canceled(Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputScope", "method", "private GodotEnhancedInput.ActionSubscription on_completed(Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputScope", "method", "private GodotEnhancedInput.ActionSubscription on_ongoing(Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputScope", "method", "private GodotEnhancedInput.ActionSubscription on_started(Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputScope", "method", "private GodotEnhancedInput.ActionSubscription on_triggered(Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputScope", "method", "private GodotEnhancedInput.ContextHandle push_context(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputScope", "method", "private GodotEnhancedInput.ContextHandle push_context_at(Godot.Variant, Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputScope", "method", "private GodotEnhancedInput.InjectionHandle begin_injection(Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputScope", "method", "private GodotEnhancedInput.VirtualControlHandle hold_virtual_control(System.String, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputTester", "method", "private Godot.Collections.Array`1[GodotEnhancedInput.InputFrameSnapshot] get_captures()", Every),
            ("GodotEnhancedInput.InputTester", "method", "private System.Boolean set_control(GodotEnhancedInput.InputDeviceInfo, System.String, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Collections.Array get_all_states()", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Collections.Array get_trigger_progress(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Collections.Array`1[GodotEnhancedInput.EnhancedInputMappingContext] get_contexts()", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Collections.Array`1[GodotEnhancedInput.InputDeviceInfo] get_owned_devices()", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Collections.Array`1[GodotEnhancedInput.InputDeviceInfo] get_usable_devices()", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Collections.Array`1[GodotEnhancedInput.InputRouteConflict] try_set_route(GodotEnhancedInput.InputRoute)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Collections.Dictionary get_custom(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Collections.Dictionary get_pen(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Collections.Dictionary get_pose(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Collections.Dictionary get_pose2d(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Collections.Dictionary get_ray(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Collections.Dictionary get_sample(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Collections.Dictionary get_skeleton(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Collections.Dictionary get_state(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Collections.Dictionary get_touch(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Collections.Dictionary read(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Quaternion get_rotation(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Variant get_context_priority(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Vector2 get_vector2(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Vector3 get_vector3(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private Godot.Vector4 get_vector4(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private GodotEnhancedInput.ActionSubscription on(Godot.Variant, Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private GodotEnhancedInput.ActionSubscription on_canceled(Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private GodotEnhancedInput.ActionSubscription on_completed(Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private GodotEnhancedInput.ActionSubscription on_ongoing(Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private GodotEnhancedInput.ActionSubscription on_started(Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private GodotEnhancedInput.ActionSubscription on_triggered(Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private GodotEnhancedInput.ContextHandle force_switch_context(Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private GodotEnhancedInput.ContextHandle force_switch_context_at(Godot.Variant, Godot.Variant, Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private GodotEnhancedInput.ContextHandle push_context(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private GodotEnhancedInput.ContextHandle push_context_at(Godot.Variant, Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private GodotEnhancedInput.ContextHandle switch_context(GodotEnhancedInput.ContextHandle, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private GodotEnhancedInput.ContextHandle switch_context_at(GodotEnhancedInput.ContextHandle, Godot.Variant, Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private GodotEnhancedInput.InjectionHandle begin_injection(Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private GodotEnhancedInput.ReadStatus get_read_status(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private GodotEnhancedInput.TriggerPhase get_phase(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private GodotEnhancedInput.VirtualControlHandle hold_virtual_control(System.String, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean add_to_virtual_control(System.String, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean cancel_virtual_control_with_reason(System.String, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean clear_input_with_reason(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean force_remove_context(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean force_unbind_all(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean get_bool(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean has_buffered_trigger(Godot.Variant, System.Double)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean has_value(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean inject(Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean is_action_enabled(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean is_input_down(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean is_triggered(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean set_action_enabled(Godot.Variant, System.Boolean)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean set_context_priority(Godot.Variant, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean set_virtual_control(System.String, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean try_consume_buffered_trigger(Godot.Variant, System.Double)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean was_canceled(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean was_completed(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean was_pressed(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean was_released(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean was_started(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Boolean was_triggered(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Int32 get_int(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.Single get_float(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUser", "method", "private System.String get_option_id(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserControlSchemes", "method", "private Godot.Collections.Array`1[GodotEnhancedInput.InputControlScheme] get_available()", Every),
            ("GodotEnhancedInput.InputUserControlSchemes", "method", "private System.Boolean is_binding_active(Godot.Variant, GodotEnhancedInput.ActionBinding)", Every),
            ("GodotEnhancedInput.InputUserHaptics", "method", "private Godot.Collections.Array`1[GodotEnhancedInput.HapticHandle] get_playing()", Every),
            ("GodotEnhancedInput.InputUserHaptics", "method", "private GodotEnhancedInput.ActionSubscription bind(Godot.Variant, Godot.Variant, GodotEnhancedInput.HapticEffect, System.Single)", Every),
            ("GodotEnhancedInput.InputUserHaptics", "method", "private System.Boolean set_force_feedback(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserHaptics", "method", "private System.Boolean set_force_feedback_on(GodotEnhancedInput.InputDeviceInfo, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserHaptics", "method", "private System.Boolean set_trigger_resistance(System.Int64, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserHaptics", "method", "private System.Boolean set_trigger_resistance_on(GodotEnhancedInput.InputDeviceInfo, System.Int64, Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserLayouts", "method", "private Godot.Collections.Array`1[GodotEnhancedInput.ActionBinding] get_bindings(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserLayouts", "method", "private Godot.Collections.Array`1[GodotEnhancedInput.InputBindingLayout] get_available()", Every),
            ("GodotEnhancedInput.InputUserLayouts", "method", "private Godot.Collections.Dictionary resolve(Godot.Variant, GodotEnhancedInput.ActionBinding)", Every),
            ("GodotEnhancedInput.InputUserLayouts", "method", "private Godot.Collections.Dictionary resolve_action(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserLayouts", "method", "private System.Boolean set_layout(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserOwnership", "method", "private Godot.Collections.Dictionary get_owner(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserOwnership", "method", "private System.Boolean clear(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserOwnership", "method", "private System.Boolean select_binding(Godot.Variant, Godot.Variant, System.String)", Every),
            ("GodotEnhancedInput.InputUserOwnership", "method", "private System.Boolean select_injection(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserPrompts", "method", "private Godot.Collections.Array`1[Godot.Collections.Dictionary] list(Godot.Variant, System.Int64)", Every),
            ("GodotEnhancedInput.InputUserPrompts", "method", "private Godot.Collections.Array`1[Godot.Collections.Dictionary] list_for(Godot.Variant, System.Int64, System.Int64)", Every),
            ("GodotEnhancedInput.InputUserPrompts", "method", "private Godot.Texture2D icon(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserPrompts", "method", "private Godot.Texture2D icon_for(Godot.Variant, System.Int64)", Every),
            ("GodotEnhancedInput.InputUserPrompts", "method", "private System.Boolean set_joypad_style_override(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserPrompts", "method", "private System.String bbcode(Godot.Variant, System.Int32)", Every),
            ("GodotEnhancedInput.InputUserPrompts", "method", "private System.String bbcode_for(Godot.Variant, System.Int64, System.String, System.Int32)", Every),
            ("GodotEnhancedInput.InputUserPrompts", "method", "private System.String text(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserPrompts", "method", "private System.String text_for(Godot.Variant, System.Int64, System.String)", Every),
            ("GodotEnhancedInput.InputUserRebinding", "method", "private Godot.Collections.Array`1[Godot.Collections.Dictionary] find_conflicts(System.String, Godot.Variant, System.Int64)", Every),
            ("GodotEnhancedInput.InputUserRebinding", "method", "private Godot.Collections.Array`1[Godot.Collections.Dictionary] get_slots()", Every),
            ("GodotEnhancedInput.InputUserRebinding", "method", "private Godot.Collections.Array`1[GodotEnhancedInput.EnhancedInputMappingContext] get_known_contexts()", Every),
            ("GodotEnhancedInput.InputUserRebinding", "method", "private Godot.Collections.Dictionary clear(System.String)", Every),
            ("GodotEnhancedInput.InputUserRebinding", "method", "private Godot.Collections.Dictionary get_slot(System.String)", Every),
            ("GodotEnhancedInput.InputUserRebinding", "method", "private Godot.Collections.Dictionary rebind(System.String, Godot.Variant, System.Int64, System.Int64)", Every),
            ("GodotEnhancedInput.InputUserRebinding", "method", "private Godot.Collections.Dictionary rebind_part(System.String, System.Int32, Godot.Variant, System.Int64, System.Int64)", Every),
            ("GodotEnhancedInput.InputUserRebinding", "method", "private GodotEnhancedInput.RebindCapture begin_capture(System.String, Godot.Variant, System.Int32)", Every),
            ("GodotEnhancedInput.InputUserRebinding", "method", "private System.Boolean register_context(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserRebinding", "method", "private System.Boolean unregister_context(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserSettings", "method", "private System.Boolean is_hold_to_toggle(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserSettings", "method", "private System.Boolean set_hold_to_toggle(Godot.Variant, System.Boolean)", Every),
            ("GodotEnhancedInput.InputUserView", "method", "private System.Boolean set_basis_override(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserView", "method", "private System.Boolean set_canvas_transform_override(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserView", "method", "private System.Boolean set_fov_override(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserView", "method", "private System.Boolean set_screen_dpi_override(Godot.Variant)", Every),
            ("GodotEnhancedInput.InputUserView", "method", "private System.Boolean set_viewport_size_override(Godot.Variant)", Every),
            ("GodotEnhancedInput.TouchControl", "method", "private System.Boolean set_safe_area_override(Godot.Variant)", Every),
            ("GodotEnhancedInput.VirtualControlHandle", "method", "private System.Boolean cancel_with_reason(Godot.Variant)", Every),
            ("GodotEnhancedInput.VirtualControlHandle", "method", "private System.Boolean set_value(Godot.Variant)", Every),
        }, approved);
    }

    // SB052 covers the whole game assembly: the demo's and the samples' classes compile into it beside the plugin's, so
    // their nonpublic members Godot registers are hidden too (a public property's private setter among them, which
    // scripts could write), in the source as in the compiled assembly. SB053 (the public second surface) stays the
    // plugin's: a sample's public members are its own business.
    [Fact]
    public void SB052_CoversTheDemoAndTheSamples_InTheSourceAndTheBuiltAssembly()
    {
        var dir = Directory.CreateTempSubdirectory("game-");
        try
        {
            void Write(string path, string text)
            {
                var full = Path.Combine(dir.FullName, path);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, text);
            }
            Write("addons/x/Attributes.cs", Attributes);
            Write("addons/x/Source.cs", Header + "public partial class Thing : RefCounted { public void Open() { } [IgnoreMember] private void Hidden() { } }\n");
            Write("samples/kart/Kart.cs", Header + """
                public partial class Kart : Node2D
                {
                    public float Speed { get; private set; }
                    public int Laps { get; set; }
                    private void UpdateHud() { }
                    [IgnoreMember] private void Quiet() { }
                }
                """);
            Write("tools/BindingGenerator/script-reachable-approved.json", "{ \"approved\": [] }");
            Write("tools/Ignored.cs", "this is not compiled into the game");
            Write("GodotEnhancedInput.Tests/Ignored.cs", "nor is this");
            Assert.Equal(new[] { "addons/x/Attributes.cs", "addons/x/Source.cs", "samples/kart/Kart.cs" }, SourceSet.GameFiles(dir.FullName));

            var r = Generator.Run(dir.FullName, new AnalyzerOptions(), new IScriptTarget[] { new GDScriptTarget("addons/x") }, "addons/x");
            var errors = r.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => $"{d.Code} {d.Message}").ToList();
            Assert.Contains(errors, e => e.StartsWith("SB052", StringComparison.Ordinal) && e.Contains("Kart.UpdateHud", StringComparison.Ordinal));
            Assert.Contains(errors, e => e.StartsWith("SB052", StringComparison.Ordinal) && e.Contains("Kart.Speed through its nonpublic accessor", StringComparison.Ordinal));
            Assert.Contains(errors, e => e.StartsWith("SB053", StringComparison.Ordinal) && e.Contains("Thing.Open", StringComparison.Ordinal));
            Assert.DoesNotContain(errors, e => e.Contains("Kart.Laps", StringComparison.Ordinal) || e.Contains("Quiet", StringComparison.Ordinal) || e.Contains("Hidden", StringComparison.Ordinal));
            Assert.Equal(2, errors.Count(e => e.StartsWith("SB052", StringComparison.Ordinal)));

            // The same assembly compiled and read back: --check-built finds the same two.
            var built = BuildConfiguration.All.ToDictionary(c => c, c =>
            {
                var set = SourceSet.Load(dir.FullName, "addons/x", c);
                Assert.Single(set.Others);
                var (compilation, _, godot) = set.AsBuilt(Array.Empty<(string, string)>());
                Assert.Empty(SourceSet.ErrorsOf(compilation, godot));
                using var image = new MemoryStream();
                Assert.True(compilation.Emit(image).Success);
                return image.ToArray();
            });
            var shipped = BuiltSurface.Types(built[BuildConfiguration.ExportRelease]);
            foreach (var (configuration, image) in built)
                Assert.Equal(new[] { "GodotEnhancedInput.Kart.Speed", "GodotEnhancedInput.Kart.UpdateHud" },
                    BuiltSurface.Check(BuiltSurface.Read(image), Array.Empty<ApprovedMember>(), configuration.Name, "game.dll", shipped)
                        .Select(d => System.Text.RegularExpressions.Regex.Match(d.Message, @"(GodotEnhancedInput\.Kart\.\w+)").Value).Order(StringComparer.Ordinal));
        }
        finally { dir.Delete(recursive: true); }
    }

    // What the game's assembly compiles, as the generator loads it, is what MSBuild compiles for GodotEnhancedInput.csproj.
    [Fact]
    public void TheGameFiles_AreTheProjectsCompileItems()
    {
        var info = new System.Diagnostics.ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Root };
        foreach (var a in new[] { "msbuild", "GodotEnhancedInput.csproj", "-p:Configuration=ExportRelease", "-getItem:Compile" }) info.ArgumentList.Add(a);
        using var process = System.Diagnostics.Process.Start(info)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"dotnet msbuild failed: {output}{process.StandardError.ReadToEnd()}");
        using var json = System.Text.Json.JsonDocument.Parse(output);
        var compiled = json.RootElement.GetProperty("Items").GetProperty("Compile").EnumerateArray()
            .Select(i => i.GetProperty("Identity").GetString()!.Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(compiled, SourceSet.GameFiles(Root));
        Assert.Contains(compiled, f => f.StartsWith("addons/godot_enhanced_input_demo/", StringComparison.Ordinal));
        Assert.Contains(compiled, f => f.StartsWith("samples/", StringComparison.Ordinal));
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

    // The repository itself: the committed bindings, manifest and gei.gd are what the generator writes, and the check
    // (strict, as CI runs it) reads them without editing a file (decision 8: verification never modifies sources).
    [Fact]
    public void TheRepository_IsCurrent_AndTheCheckEditsNothing()
    {
        var before = Snapshot();
        var r = Generator.Run(Root, new AnalyzerOptions { Strict = true }, new IScriptTarget[] { new GDScriptTarget() });
        Assert.Equal("", string.Join(" ", r.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code).Distinct().Order()));
        Assert.Empty(Generator.Compare(Root, r));
        Assert.Equal(before, Snapshot());

        static string Snapshot()
        {
            var lines = new[] { "addons", "docs/bindings" }
                .SelectMany(d => Directory.EnumerateFiles(Path.Combine(Root, d), "*", SearchOption.AllDirectories))
                .Order(StringComparer.Ordinal)
                .Select(f => $"{Path.GetRelativePath(Root, f)} {File.GetLastWriteTimeUtc(f).Ticks} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))}");
            return string.Join("\n", lines);
        }
    }
}
