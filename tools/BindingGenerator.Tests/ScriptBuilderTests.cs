using BindingGenerator.Core;

namespace BindingGenerator.Tests;

/// <summary>
/// #169: SB059, which keeps the builders of the collections scripts get on ScriptData, so the variants and nested
/// collections they make are released before they return. Each rule is shown failing on the code it must refuse (the
/// negative controls) and quiet on what it must allow, and only builders a generated collection form reaches are held to it.
/// </summary>
public sealed class ScriptBuilderTests
{
    private const string Addon = "addons/x";

    // A stand-in for the plugin's ScriptData: what the real one does is the engine tests' to show.
    private const string Helper = """
        using Godot;
        namespace GodotEnhancedInput;
        internal static class ScriptData
        {
            public static Godot.Collections.Dictionary Put<[MustBeVariant] T>(this Godot.Collections.Dictionary d, string k, T v) => d;
            public static Godot.Collections.Dictionary PutOwned(this Godot.Collections.Dictionary d, string k, Godot.Collections.Dictionary v) => d;
            public static Godot.Collections.Dictionary PutOwned(this Godot.Collections.Dictionary d, string k, Godot.Collections.Array v) => d;
            public static Godot.Collections.Dictionary PutOwned(this Godot.Collections.Dictionary d, string k, Variant v) => d;
            public static Godot.Collections.Array Append<[MustBeVariant] T>(this Godot.Collections.Array a, T v) => a;
            public static Godot.Collections.Array AppendOwned(this Godot.Collections.Array a, Godot.Collections.Dictionary v) => a;
        }
        internal static class ScriptCollectionRelease
        {
            internal static Godot.Collections.Dictionary AfterMarshalling(Godot.Collections.Dictionary d) => d;
        }
        """;

    private const string Plugin = """
        using Godot;
        namespace GodotEnhancedInput;
        public partial class Pad : RefCounted { }
        public partial class Thing : RefCounted
        {
            public Pad Device;
            internal Godot.Collections.Dictionary Data(Variant borrowed)
            {
                //BODY
            }
            // Not reached from a script form: not a builder, whatever it does.
            internal Godot.Collections.Dictionary Elsewhere() => new() { ["device"] = Device };
        }
        """;

    private const string Bindings = """
        using Godot;
        namespace GodotEnhancedInput;
        partial class Thing
        {
            private Godot.Collections.Dictionary get_data() => global::GodotEnhancedInput.ScriptCollectionRelease.AfterMarshalling(Data(default));
        }
        """;

    private static List<Diagnostic> Check(string body)
    {
        var source = SourceSet.FromSources(new[]
        {
            ($"{Addon}/Helper.cs", Helper),
            ($"{Addon}/Thing.cs", Plugin.Replace("//BODY", body, StringComparison.Ordinal)),
            ($"{Addon}/Generated/Thing.Bindings.g.cs", Bindings),
        });
        var (built, _, godot) = source.AsBuilt(Array.Empty<(string, string)>());
        Assert.Empty(SourceSet.ErrorsOf(built, godot));
        return ScriptBuilders.Check(built, Addon).ToList();
    }

    [Fact]
    public void ABuilderOnScriptData_Passes_AndOnlyBuildersAreHeldToIt()
    {
        Assert.Empty(Check("""
            var log = new Godot.Collections.Array().AppendOwned(new Godot.Collections.Dictionary().Put("device", Device));
            return new Godot.Collections.Dictionary().Put("device", Device).Put("count", 2).PutOwned("log", log)
                .PutOwned("payload", Variant.CreateFrom(1)).Put("borrowed", borrowed);
            """.Replace("Variant.CreateFrom(1)", "new Variant()", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("return new Godot.Collections.Dictionary { [\"device\"] = Device };", "converts")]                         // the original defect
    [InlineData("var d = new Godot.Collections.Dictionary(); d[\"n\"] = 1; return d;", "converts")]
    [InlineData("var a = new Godot.Collections.Array(); a.Add(Device); return new Godot.Collections.Dictionary().PutOwned(\"a\", a);", "converts")]
    [InlineData("return new Godot.Collections.Dictionary().PutOwned(\"v\", Variant.From(Device));", "makes a Variant")]
    [InlineData("using var v = Variant.From(Device); var d = new Godot.Collections.Dictionary(); d.Add(\"k\", v); return d;", "changes a Dictionary")]
    [InlineData("return new Godot.Collections.Dictionary().Put(\"log\", new Godot.Collections.Array());", "leaves its wrapper")]
    [InlineData("var made = new Variant(); return new Godot.Collections.Dictionary().Put(\"v\", made);", "a Variant it made")]
    [InlineData("var list = new System.Collections.Generic.List<Godot.Collections.Dictionary>(); return new Godot.Collections.Dictionary().PutOwned(\"l\", new Godot.Collections.Array<Godot.Collections.Dictionary>(list));", "of collections from a list")]
    public void ABuilderThatLeavesSomethingForTheFinalizer_IsAnError(string body, string why)
    {
        var found = Check(body);
        Assert.NotEmpty(found);
        Assert.All(found, d => Assert.Equal("SB059", d.Code));
        Assert.Contains(found, d => d.Message.Contains(why, StringComparison.Ordinal));
    }

    [Fact]
    public void ABuilderReachedThroughAnotherBuilder_IsABuilderToo()
    {
        var found = Check("return Inner();\n            }\n            internal Godot.Collections.Dictionary Inner()\n            {\n                return new Godot.Collections.Dictionary { [\"device\"] = Device };");
        Assert.Contains(found, d => d.Message.StartsWith("Thing.Inner", StringComparison.Ordinal));
    }
}
