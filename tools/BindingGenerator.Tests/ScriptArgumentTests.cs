using BindingGenerator.Core;

namespace BindingGenerator.Tests;

/// <summary>
/// #169, option B: SB060. A generated form that takes a Variant disposes Godot's copy of it when it returns, so a plugin
/// method it hands the Variant to must not dispose it again (in a game, a second release throws: Godot's disposables
/// tracker refuses it). Each refused form is shown failing (the negative controls), and what is allowed passes.
/// </summary>
public sealed class ScriptArgumentTests
{
    private const string Addon = "addons/x";

    private const string Plugin = """
        using Godot;
        namespace GodotEnhancedInput;
        internal static class ScriptData
        {
            // Owns what it is given by contract: not held to the rule.
            public static void PutOwned(Godot.Collections.Dictionary d, string k, Variant v) => v.Dispose();
        }
        public partial class Thing : RefCounted
        {
            internal bool Adapter(Variant value, string method)
            {
                //BODY
                return Inner(value);
            }
            internal bool Inner(Variant value)
            {
                //INNER
                return true;
            }
            // Not reached from a script form: whatever it does.
            internal void Elsewhere(Variant value) => value.Dispose();
        }
        """;

    private const string Bindings = """
        using Godot;
        namespace GodotEnhancedInput;
        partial class Thing
        {
            private bool set_value(Variant value)
            {
                try { return Adapter(value, "set_value"); }
                finally { value.Dispose(); }
            }
        }
        """;

    private static List<Diagnostic> Check(string body, string inner = "")
    {
        var source = SourceSet.FromSources(new[]
        {
            ($"{Addon}/Thing.cs", Plugin.Replace("//BODY", body, StringComparison.Ordinal).Replace("//INNER", inner, StringComparison.Ordinal)),
            ($"{Addon}/Generated/Thing.Bindings.g.cs", Bindings),
        });
        var (built, _, godot) = source.AsBuilt(Array.Empty<(string, string)>());
        Assert.Empty(SourceSet.ErrorsOf(built, godot));
        return ScriptArguments.Check(built, Addon).ToList();
    }

    [Fact]
    public void AnAdapterThatLeavesTheVariantToTheForm_Passes()
    {
        Assert.Empty(Check("using Variant mine = 1;", "ScriptData.PutOwned(new Godot.Collections.Dictionary(), \"k\", Variant.From(2));"));
    }

    [Theory]
    [InlineData("value.Dispose();", "", "Thing.Adapter")]
    [InlineData("using (value) { }", "", "Thing.Adapter")]
    [InlineData("using var held = value;", "", "Thing.Adapter")]
    [InlineData("", "value.Dispose();", "Thing.Inner")]   // reached through another method
    public void AnAdapterThatDisposesTheFormsVariant_IsSB060(string body, string inner, string where)
    {
        var found = Check(body, inner);
        Assert.Equal(new[] { "SB060" }, found.Select(d => d.Code));
        Assert.Contains(where, found[0].Message, StringComparison.Ordinal);
    }

    private const string CollectionPlugin = """
        using Godot;
        namespace GodotEnhancedInput;
        public partial class Thing : RefCounted
        {
            internal bool Adapter(Godot.Collections.Array items, string method)
            {
                //BODY
                return items != null;
            }
        }
        """;

    private const string CollectionBindings = """
        using Godot;
        namespace GodotEnhancedInput;
        partial class Thing
        {
            private bool with_items(Godot.Collections.Array items)
            {
                try { return Adapter(items, "with_items"); }
                finally { items?.Dispose(); }
            }
        }
        """;

    private static List<Diagnostic> CheckCollection(string body)
    {
        var source = SourceSet.FromSources(new[]
        {
            ($"{Addon}/Thing.cs", CollectionPlugin.Replace("//BODY", body, StringComparison.Ordinal)),
            ($"{Addon}/Generated/Thing.Bindings.g.cs", CollectionBindings),
        });
        var (built, _, godot) = source.AsBuilt(Array.Empty<(string, string)>());
        Assert.Empty(SourceSet.ErrorsOf(built, godot));
        return ScriptArguments.Check(built, Addon).ToList();
    }

    // A form that takes a Godot collection disposes the glue's wrapper, so its adapter may read it, not dispose it.
    [Fact]
    public void AnAdapterThatReadsTheFormsCollection_Passes()
    {
        Assert.Empty(CheckCollection("using (var copy = items.Duplicate()) { }"));
    }

    [Theory]
    [InlineData("items.Dispose();")]
    [InlineData("items?.Dispose();")]
    [InlineData("using (items) { }")]
    [InlineData("using var held = items;")]
    public void AnAdapterThatDisposesTheFormsCollection_IsSB060(string body)
    {
        var found = CheckCollection(body);
        Assert.Equal(new[] { "SB060" }, found.Select(d => d.Code));
        Assert.Contains("Thing.Adapter", found[0].Message, StringComparison.Ordinal);
        Assert.Contains("Godot.Collections.Array", found[0].Message, StringComparison.Ordinal);
    }
}
