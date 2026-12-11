using System.IO;
using System.Linq;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Core;

/// <summary>
/// Empty lists are not saved: an action's Modifiers and Triggers, and a source's Parts. Their getters hide the empty
/// default from Godot's generator, so without this every saved action and source gained an empty list line when saved
/// in the editor. A source makes its Parts list only when it is read (a typed array holds the InputSource script until
/// the garbage collector runs, and one for every source left the editor reporting the script still in use at exit), and
/// listing its properties for a save reads none.
/// </summary>
[Collection("Godot")]
public class SavedDefaultsTests
{
    private static long UsageOf(GodotObject target, string property)
        => target.GetPropertyList().Single(p => p["name"].AsString() == property)["usage"].AsInt64();

    private static bool IsStored(GodotObject target, string property)
        => (UsageOf(target, property) & (long)PropertyUsageFlags.Storage) != 0;

    private static bool HasPartsList(InputSource source)
        => typeof(InputSource).GetField("_parts", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(source) != null;

    [Fact]
    public void AnActionsLists_AreStoredOnlyWhenTheyHoldSomething()
    {
        var action = new EnhancedInputAction();
        IsStored(action, nameof(EnhancedInputAction.Modifiers)).Should().BeFalse();
        IsStored(action, nameof(EnhancedInputAction.Triggers)).Should().BeFalse();
        action.Stages.Shared.Should().BeFalse("listing the properties does not share the lists with the scheduler");
        (UsageOf(action, nameof(EnhancedInputAction.Modifiers)) & (long)PropertyUsageFlags.Editor).Should().NotBe(0, "still shown");

        action.Modifiers.Add(new NegateModifier());
        IsStored(action, nameof(EnhancedInputAction.Modifiers)).Should().BeTrue();
        IsStored(action, nameof(EnhancedInputAction.Triggers)).Should().BeFalse();
        action.Triggers.Add(new PressedTrigger());
        IsStored(action, nameof(EnhancedInputAction.Triggers)).Should().BeTrue();
    }

    [Fact]
    public void ASourcesParts_AreStoredOnlyWhenThereAreSome_AndListingMakesNoList()
    {
        var key = InputSource.ForKey(Key.Space);
        IsStored(key, nameof(InputSource.Parts)).Should().BeFalse();
        HasPartsList(key).Should().BeFalse("listing the properties made no list");

        var composite = InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.W), InputSource.ForKey(Key.S));
        IsStored(composite, nameof(InputSource.Parts)).Should().BeTrue();
        composite.Parts.Clear();
        IsStored(composite, nameof(InputSource.Parts)).Should().BeFalse("an empty list is not saved");

        var source = new InputSource();
        source.Parts.Should().NotBeNull().And.BeEmpty();
        source.Parts.Should().BeSameAs(source.Parts, "made once");
        var parts = new Godot.Collections.Array<InputSource> { InputSource.ForKey(Key.A), InputSource.ForKey(Key.D) };
        source.Parts = parts;
        source.Parts.Should().BeSameAs(parts);
        source.Parts = null;
        source.Parts.Should().NotBeNull().And.BeEmpty("no list reads as an empty one");
    }

    [Fact]
    public void AnOrdinarySource_MakesNoPartsList_WhenNamedCheckedOrEvaluated()
    {
        var jump = Make.Action("jump");
        var source = InputSource.ForKey(Key.Space);
        _ = InputPrompts.GetName(source);
        _ = InputSourcePath.Format(source);
        BindingValidator.Validate(new[] { Make.Context("C", Make.Bind(jump, source)) });
        using (var rig = new Rig().Add(Make.Context("C", Make.Bind(jump, source)))) rig.Tick();
        HasPartsList(source).Should().BeFalse("only a composite's parts are read");
    }

    [Fact]
    public void Saving_WritesNoEmptyLists_AndKeepsTheFull_Ones()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gei-defaults-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            T RoundTrip<T>(T resource, string file, out string text) where T : Resource
            {
                var path = Path.Combine(dir, file).Replace('\\', '/');
                ResourceSaver.Save(resource, path).Should().Be(Error.Ok);
                text = File.ReadAllText(path);
                return (T)ResourceLoader.Load(path, null, ResourceLoader.CacheMode.IgnoreDeep);
            }

            var plain = RoundTrip(Make.Action("jump"), "plain.tres", out var plainText);
            plainText.Should().NotContain("Modifiers").And.NotContain("Triggers");
            plain.Modifiers.Should().BeEmpty();
            plain.Triggers.Should().BeEmpty();

            var shaped = Make.Action("move", ActionValueKind.Axis2D);
            shaped.Modifiers.Add(new NegateModifier());
            shaped.Triggers.Add(new PressedTrigger());
            var loaded = RoundTrip(shaped, "shaped.tres", out var shapedText);
            shapedText.Should().Contain("Modifiers = ").And.Contain("Triggers = ");
            loaded.Modifiers.Should().ContainSingle().Which.Should().BeOfType<NegateModifier>();
            loaded.Triggers.Should().ContainSingle().Which.Should().BeOfType<PressedTrigger>();

            var key = RoundTrip(InputSource.ForKey(Key.Space), "key.tres", out var keyText);
            keyText.Should().NotContain("Parts");
            key.Key.Should().Be(Key.Space);
            HasPartsList(key).Should().BeFalse();

            var inner = InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.W), InputSource.ForKey(Key.S));
            var outer = InputSource.Composite(CompositeMode.WithModifiers, inner, InputSource.ForKey(Key.A));
            var nested = RoundTrip(outer, "nested.tres", out var nestedText);
            nestedText.Split('\n').Count(l => l.StartsWith("Parts = ")).Should().Be(2, "the two composites, not the three keys");
            nested.Parts[0].Parts.Select(p => p.Key).Should().Equal(Key.W, Key.S);
            nested.Parts[1].Key.Should().Be(Key.A);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void AListClearedAfterASave_IsLeftOutWhenSavedOver()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gei-cleared-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string Save(Resource resource, string file)
            {
                var path = Path.Combine(dir, file).Replace('\\', '/');
                ResourceSaver.Save(resource, path).Should().Be(Error.Ok);
                return path;
            }
            static int Lines(string path, string property) => File.ReadAllLines(path).Count(l => l.StartsWith(property + " = "));

            var action = Make.Action("move", ActionValueKind.Axis2D);
            action.Modifiers.Add(new NegateModifier());
            action.Triggers.Add(new PressedTrigger());
            var actionPath = Save(action, "action.tres");
            Lines(actionPath, "Modifiers").Should().Be(1);
            Lines(actionPath, "Triggers").Should().Be(1);
            action.Modifiers.Clear();
            action.Triggers.Clear();
            Save(action, "action.tres");
            Lines(actionPath, "Modifiers").Should().Be(0, "cleared, then saved over the same file");
            Lines(actionPath, "Triggers").Should().Be(0);
            var reloaded = (EnhancedInputAction)ResourceLoader.Load(actionPath, null, ResourceLoader.CacheMode.IgnoreDeep);
            reloaded.Modifiers.Should().BeEmpty();
            reloaded.Triggers.Should().BeEmpty();

            var composite = InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.W), InputSource.ForKey(Key.S));
            var sourcePath = Save(composite, "source.tres");
            Lines(sourcePath, "Parts").Should().Be(1);
            composite.Parts.Clear();
            Save(composite, "source.tres");
            Lines(sourcePath, "Parts").Should().Be(0);
            ((InputSource)ResourceLoader.Load(sourcePath, null, ResourceLoader.CacheMode.IgnoreDeep)).Parts.Should().BeEmpty();
        }
        finally { Directory.Delete(dir, true); }
    }

    // Resources saved inside a scene are written by the same rule: an embedded action or source stores its lists only when
    // they hold something, and the scene loads them back.
    [Fact]
    public void ListsInsideASavedScene_AreStoredOnlyWhenTheyHoldSomething()
    {
        var path = Path.Combine(Path.GetTempPath(), "gei-scene-" + System.Guid.NewGuid().ToString("N") + ".tscn").Replace('\\', '/');
        var root = new Node { Name = "Root" };
        try
        {
            var plain = Make.Action("jump");
            var shaped = Make.Action("move", ActionValueKind.Axis2D);
            shaped.Modifiers.Add(new NegateModifier());
            var composite = InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.W), InputSource.ForKey(Key.S));
            root.SetMeta("plain", plain);
            root.SetMeta("shaped", shaped);
            root.SetMeta("composite", composite);
            var scene = new PackedScene();
            scene.Pack(root).Should().Be(Error.Ok);
            ResourceSaver.Save(scene, path).Should().Be(Error.Ok);

            var lines = File.ReadAllLines(path);
            lines.Count(l => l.StartsWith("Modifiers = ")).Should().Be(1, "only the action with a modifier");
            lines.Count(l => l.StartsWith("Triggers = ")).Should().Be(0);
            lines.Count(l => l.StartsWith("Parts = ")).Should().Be(1, "only the composite: its keys have no parts");

            var loaded = ((PackedScene)ResourceLoader.Load(path, null, ResourceLoader.CacheMode.IgnoreDeep)).Instantiate();
            try
            {
                ((EnhancedInputAction)loaded.GetMeta("plain").AsGodotObject()).Modifiers.Should().BeEmpty();
                ((EnhancedInputAction)loaded.GetMeta("shaped").AsGodotObject()).Modifiers.Should().ContainSingle().Which.Should().BeOfType<NegateModifier>();
                ((InputSource)loaded.GetMeta("composite").AsGodotObject()).Parts.Select(p => p.Key).Should().Equal(Key.W, Key.S);
            }
            finally { loaded.Free(); }
        }
        finally
        {
            root.Free();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Duplicating_KeepsListsApart()
    {
        var action = Make.Action("move", ActionValueKind.Axis2D);
        var empty = (EnhancedInputAction)action.Duplicate(true);
        empty.Modifiers.Add(new NegateModifier());
        action.Modifiers.Should().BeEmpty("an empty list is not copied: the copy has its own");

        action.Modifiers.Add(new ScaleModifier());
        var copy = (EnhancedInputAction)action.Duplicate(true);
        copy.Modifiers.Should().ContainSingle().Which.Should().NotBeSameAs(action.Modifiers[0]);

        var key = InputSource.ForKey(Key.Space);
        var keyCopy = (InputSource)key.Duplicate(true);
        keyCopy.Key.Should().Be(Key.Space);
        HasPartsList(key).Should().BeFalse("duplicating reads no empty list");

        var composite = InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.W), InputSource.ForKey(Key.S));
        var compositeCopy = (InputSource)composite.Duplicate(true);
        compositeCopy.Parts.Select(p => p.Key).Should().Equal(Key.W, Key.S);
        compositeCopy.Parts[0].Should().NotBeSameAs(composite.Parts[0]);
    }
}
