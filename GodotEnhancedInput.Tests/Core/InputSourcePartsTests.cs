using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// How a source's parts are saved, loaded and copied: an ordinary source stores no parts (its empty list is the editor's
/// default), a composite stores its parts, composites nest, files written by 1.0.0-alpha.2 load the same, and a deep
/// copy copies the parts. The editor's own save is checked in CI (editor-smoke.yml), where the editor's defaults apply.
/// </summary>
[Collection("Godot")]
public class InputSourcePartsTests
{
    [Fact]
    public void Parts_IsOneList_AndKeepsWhatIsAssigned()
    {
        var source = new InputSource();
        var first = source.Parts;
        first.Should().NotBeNull().And.BeEmpty();
        source.Parts.Should().BeSameAs(first);

        var composite = InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.W), InputSource.ForKey(Key.S));
        composite.Parts.Should().HaveCount(2);
        var parts = new Godot.Collections.Array<InputSource> { InputSource.ForKey(Key.A), InputSource.ForKey(Key.D) };
        composite.Parts = parts;
        composite.Parts.Should().BeSameAs(parts);
        InputSourcePath.Parse(InputSourcePath.Format(composite)).Parts.Should().HaveCount(2, "a composite still round-trips");
    }

    // The editor leaves a property out of a saved file when it holds its default, and takes the defaults from the
    // generated table: Parts must default to an empty list there, or every saved source gains an empty Parts line
    // (a getter that makes the list on first read hides the default from the generator: that happened, and was undone).
    [Fact]
    public void EditorDefault_IsAnEmptyList()
    {
        var table = typeof(InputSource).GetMethod("GetGodotPropertyDefaultValues", BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);
        table.Should().NotBeNull("the plug-in's Debug build has the editor's default values");
        var defaults = (Dictionary<StringName, Variant>)table.Invoke(null, null);
        defaults.Should().ContainKey(InputSource.PropertyName.Parts);
        var parts = defaults[InputSource.PropertyName.Parts];
        parts.VariantType.Should().Be(Variant.Type.Array);
        parts.AsGodotArray().Count.Should().Be(0);
    }

    // A composite written as 1.0.0-alpha.2 wrote it (a typed array of the source script, holding its parts).
    internal const string OldComposite = """
        [gd_resource type="Resource" script_class="InputSource" format=3]

        [ext_resource type="Script" path="res://addons/godot_enhanced_input/Resources/InputSource.cs" id="1"]

        [sub_resource type="Resource" id="Resource_w"]
        script = ExtResource("1")
        Kind = 1
        Key = 87

        [sub_resource type="Resource" id="Resource_s"]
        script = ExtResource("1")
        Kind = 1
        Key = 83

        [resource]
        script = ExtResource("1")
        Kind = 16
        Parts = Array[ExtResource("1")]([SubResource("Resource_w"), SubResource("Resource_s")])
        """;

    [Fact]
    public void SavingAndLoading_KeepsPartsOnlyWhereThereAreSome()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gei-parts-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string PathOf(string file) => Path.Combine(dir, file).Replace('\\', '/');
            (InputSource Loaded, string Text) RoundTrip(InputSource source, string file)
            {
                ResourceSaver.Save(source, PathOf(file)).Should().Be(Error.Ok);
                return ((InputSource)ResourceLoader.Load(PathOf(file), null, ResourceLoader.CacheMode.IgnoreDeep), File.ReadAllText(PathOf(file)));
            }

            // An ordinary source. (Outside the editor Godot does not know a C# script's defaults and writes every
            // property, an empty list too; EditorDefault_IsAnEmptyList and the editor smoke check cover the editor.)
            var (key, _) = RoundTrip(InputSource.ForKey(Key.Space), "key.tres");
            key.Kind.Should().Be(SourceKind.Key);
            key.Key.Should().Be(Key.Space);
            key.Parts.Should().BeEmpty();

            // Composites inside a composite.
            var inner = InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.W), InputSource.ForKey(Key.S));
            var outer = InputSource.Composite(CompositeMode.WithModifiers, inner, InputSource.ForKey(Key.A));
            var (nested, nestedText) = RoundTrip(outer, "nested.tres");
            nestedText.Should().Contain("Parts = Array[");
            nested.Parts.Should().HaveCount(2);
            nested.Parts[0].Kind.Should().Be(SourceKind.Composite);
            nested.Parts[0].Parts.Select(p => p.Key).Should().Equal(Key.W, Key.S);
            nested.Parts[1].Key.Should().Be(Key.A);

            // A composite in the alpha.2 form.
            File.WriteAllText(PathOf("old.tres"), OldComposite);
            var old = (InputSource)ResourceLoader.Load(PathOf("old.tres"), null, ResourceLoader.CacheMode.IgnoreDeep);
            old.Kind.Should().Be(SourceKind.Composite);
            old.Parts.Select(p => p.Key).Should().Equal(Key.W, Key.S);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("res://addons/godot_enhanced_input_demo/contexts/gameplay.tres")]
    [InlineData("res://addons/godot_enhanced_input_demo/contexts/menu.tres")]
    public void TheDemoContextsSavedByAlpha2_LoadAndSaveAsBefore(string path)
    {
        // These files are unchanged since 1.0.0-alpha.2.
        var context = (EnhancedInputMappingContext)ResourceLoader.Load(path, null, ResourceLoader.CacheMode.IgnoreDeep);
        var sources = context.Bindings.Select(b => b?.Source).Where(s => s != null).ToList();
        sources.Should().NotBeEmpty();

        var copy = Path.Combine(Path.GetTempPath(), "gei-demo-" + System.Guid.NewGuid().ToString("N") + ".tres").Replace('\\', '/');
        try
        {
            ResourceSaver.Save(context, copy).Should().Be(Error.Ok);
            var again = (EnhancedInputMappingContext)ResourceLoader.Load(copy, null, ResourceLoader.CacheMode.IgnoreDeep);
            again.Bindings.Select(b => b?.Source).Where(s => s != null).Select(InputSourcePath.Format)
                .Should().Equal(sources.Select(InputSourcePath.Format), "saved and loaded again, the sources are the same");
        }
        finally { File.Delete(copy); }
    }

    [Fact]
    public void Duplicating_CopiesPartsDeeply_AndAnOrdinarySourceStaysOrdinary()
    {
        var key = InputSource.ForKey(Key.Space);
        var keyCopy = (InputSource)key.Duplicate(true);
        keyCopy.Kind.Should().Be(SourceKind.Key);
        keyCopy.Key.Should().Be(Key.Space);
        keyCopy.Parts.Should().BeEmpty();

        var composite = InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.W), InputSource.ForKey(Key.S));
        var copy = (InputSource)composite.Duplicate(true);
        copy.Parts.Select(p => p.Key).Should().Equal(Key.W, Key.S);
        copy.Parts[0].Should().NotBeSameAs(composite.Parts[0], "a deep copy copies the parts");
        copy.Parts.Add(InputSource.ForKey(Key.A));
        composite.Parts.Should().HaveCount(2, "and its own list");
    }
}
