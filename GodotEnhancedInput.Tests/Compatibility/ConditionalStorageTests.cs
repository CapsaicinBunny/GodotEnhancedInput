using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests.Compatibility;

/// <summary>
/// Saved list properties whose storage depends on what they hold. <see cref="SavedSchema"/> reads stored properties
/// from fresh, default-valued objects, so a list that is stored only when it is not empty is missing from the schema
/// and from the released fixtures' values; renaming or dropping it would pass every schema test. These tests classify
/// every saved list property as always, conditionally or never stored, hold the conditional ones to a documented list,
/// and save and load the five binding, action and source stage lists for real: empty, populated, and cleared again.
/// </summary>
[Collection("Godot")]
public partial class ConditionalStorageTests
{
    /// <summary>How Godot stores a saved type's list property.</summary>
    internal enum Storage { Always, WhenNotEmpty, Never }

    /// <summary>
    /// The properties stored only when not empty, and why an omitted one means the same as an empty one. A property
    /// here must start empty on a new object (an omitted list loads as the default) and must load as empty from a file
    /// without it. Any other property whose storage changes with its contents fails <see cref="Conditional_storage_is_only_what_is_documented"/>.
    /// </summary>
    internal static readonly SortedDictionary<string, string> Documented = new(StringComparer.Ordinal)
    {
        ["EnhancedInputAction.Modifiers"] = "an action's own modifier list; empty means no action-level modifiers, the same as a list never set",
        ["EnhancedInputAction.Triggers"] = "an action's own trigger list; empty means no action-level triggers, the same as a list never set",
        ["InputSource.Parts"] = "a composite source's parts; a source with no parts is read the same with the list omitted",
    };

    /// <summary>The five stage lists of the saved format and how each must be stored today.</summary>
    public static TheoryData<string> StageLists() => new(Lists.Keys);

    private static readonly SortedDictionary<string, Storage> Lists = new(StringComparer.Ordinal)
    {
        // Stored even when empty: their getters share the list, so Godot's generator sees no empty default and writes
        // "Modifiers = []". Making them conditional is a saved-output change (PR 184 option B, parked) and needs the
        // owner's approval and an entry in Documented.
        ["ActionBinding.Modifiers"] = Storage.Always,
        ["ActionBinding.Triggers"] = Storage.Always,
        ["EnhancedInputAction.Modifiers"] = Storage.WhenNotEmpty,
        ["EnhancedInputAction.Triggers"] = Storage.WhenNotEmpty,
        ["InputSource.Parts"] = Storage.WhenNotEmpty,
    };

    // ---- classification ----------------------------------------------------------------------------------------------

    /// <summary>
    /// Every list property of every saved type that holds a plugin resource, with how it is stored: on a new object, and
    /// again with one element in it.
    /// </summary>
    internal static SortedDictionary<string, Storage> Classify()
    {
        var all = new SortedDictionary<string, Storage>(StringComparer.Ordinal);
        foreach (var type in SavedSchema.SavedTypes())
        {
            var obj = (GodotObject)Activator.CreateInstance(type);
            try
            {
                foreach (var (name, property, element) in ResourceLists(type, obj))
                {
                    bool empty = IsStored(obj, name);
                    if (ConcreteOf(element) is not { } concrete) continue;
                    var item = (Resource)Activator.CreateInstance(concrete);
                    property.SetValue(obj, NewList(property.PropertyType, item));
                    bool populated = IsStored(obj, name);
                    all[type.Name + "." + name] = empty ? Storage.Always : populated ? Storage.WhenNotEmpty : Storage.Never;
                }
            }
            finally { SavedSchema.Free(obj); }
        }
        return all;
    }

    // The script's exported Godot.Collections.Array<T> properties with a setter, T a plugin resource class.
    private static IEnumerable<(string Name, PropertyInfo Property, Type Element)> ResourceLists(Type type, GodotObject obj)
    {
        var native = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in ClassDB.ClassGetPropertyList(obj.GetClass())) native.Add((string)p["name"]);
        foreach (var info in obj.GetPropertyList())
        {
            string name = (string)info["name"];
            if (native.Contains(name) || name == "script" || name.Contains('/')) continue;
            if ((Variant.Type)(int)info["type"] != Variant.Type.Array) continue;
            var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            // [Export] only: a plain public property is registered for scripts but is never meant to be saved.
            if (property is not { CanWrite: true } || property.GetCustomAttribute<ExportAttribute>() == null
                || !property.PropertyType.IsGenericType
                || property.PropertyType.GetGenericTypeDefinition() != typeof(Godot.Collections.Array<>)) continue;
            var element = property.PropertyType.GetGenericArguments()[0];
            if (element.Assembly != SavedSchema.Plugin || !typeof(Resource).IsAssignableFrom(element)) continue;
            yield return (name, property, element);
        }
    }

    private static bool IsStored(GodotObject obj, string name)
    {
        foreach (var info in obj.GetPropertyList())
            if ((string)info["name"] == name) return (((PropertyUsageFlags)(long)info["usage"]) & PropertyUsageFlags.Storage) != 0;
        return false;
    }

    // A saved type that can stand in a list of `element` (the element type itself when it is concrete).
    private static Type ConcreteOf(Type element)
        => SavedSchema.SavedTypes().FirstOrDefault(t => element.IsAssignableFrom(t) && t == element)
           ?? SavedSchema.SavedTypes().FirstOrDefault(element.IsAssignableFrom);

    [Fact]
    public void Conditional_storage_is_only_what_is_documented()
    {
        var all = Classify();
        all.Should().NotBeEmpty();
        var conditional = all.Where(p => p.Value == Storage.WhenNotEmpty).Select(p => p.Key).ToList();
        conditional.Should().BeEquivalentTo(Documented.Keys,
            "a list stored only when it holds something is left out of SavedSchema.txt and the fixtures' values, so "
            + "each one must be documented here with why an omitted list means the same as an empty one");
        all.Where(p => p.Value == Storage.Never).Should().BeEmpty("an exported list Godot never stores loses its contents on every save");
    }

    [Theory, MemberData(nameof(StageLists))]
    public void Stage_lists_are_stored_as_documented(string list)
    {
        Classify().Should().ContainKey(list).WhoseValue.Should().Be(Lists[list],
            Lists[list] == Storage.Always
                ? "this list is written even when empty today; changing that is a saved-output change that needs approval"
                : "this list is documented as stored only when it holds something");
    }

    [Fact]
    public void Documented_conditional_lists_start_empty()
    {
        foreach (var name in Documented.Keys)
        {
            var (owner, property) = Make(name);
            try { Items(owner, property).Should().BeEmpty($"{name} is omitted when empty, so its default must be empty"); }
            finally { Free(owner); }
        }
    }

    // ---- saved output and loaded values -----------------------------------------------------------------------------

    [Theory, MemberData(nameof(StageLists))]
    public void An_empty_list_saves_as_documented_and_loads_empty(string list)
    {
        var (owner, property) = Make(list);
        try
        {
            var (text, loaded) = RoundTrip(owner);
            try
            {
                if (Lists[list] == Storage.Always) MainLine(text, property).Should().MatchRegex(EmptyLine(property));
                else MainLine(text, property).Should().BeNull($"{list} is not written when empty");
                Items(loaded, property).Should().BeEmpty();
            }
            finally { Free(loaded); }
        }
        finally { Free(owner); }
    }

    [Theory, MemberData(nameof(StageLists))]
    public void A_populated_list_saves_every_element_in_order_and_keeps_shared_references(string list)
    {
        var (owner, property) = Make(list);
        try
        {
            var (first, second) = Elements(list);
            // Not a palindrome, so a reversed list is told apart; each element is in it twice, not next to itself.
            Set(owner, property, first, second, first, second);
            // Checked before saving too: a defect applied on every set (save, then load) can cancel itself out.
            Items(owner, property).Should().Equal(new[] { first, second, first, second }, ReferenceEquals, "the list holds what was set");
            var (text, loaded) = RoundTrip(owner);
            try
            {
                var ids = SubResourceIds(MainLine(text, property) ?? throw new InvalidOperationException($"{list}: not saved:\n{text}"));
                ids.Should().HaveCount(4);
                ids[0].Should().Be(ids[2], "the same element twice is one sub-resource");
                ids[1].Should().Be(ids[3]);
                ids[1].Should().NotBe(ids[0]);

                var items = Items(loaded, property);
                items.Select(i => i.GetType()).Should().Equal(first.GetType(), second.GetType(), first.GetType(), second.GetType());
                items[0].Should().BeSameAs(items[2], "a shared element loads as one object");
                items[1].Should().BeSameAs(items[3]);
                items[1].Should().NotBeSameAs(items[0]);
                Describe(items[0]).Should().Be(Describe(first));
                Describe(items[1]).Should().Be(Describe(second));
            }
            finally { Free(loaded); }
        }
        finally { Free(owner); }
    }

    [Theory, MemberData(nameof(StageLists))]
    public void A_list_with_one_element_saves_it_and_loads_it(string list)
    {
        var (owner, property) = Make(list);
        try
        {
            var (first, _) = Elements(list);
            Set(owner, property, first);
            var (text, loaded) = RoundTrip(owner);
            try
            {
                SubResourceIds(MainLine(text, property) ?? throw new InvalidOperationException($"{list}: not saved:\n{text}"))
                    .Should().HaveCount(1);
                var items = Items(loaded, property);
                items.Should().ContainSingle().Which.Should().BeOfType(first.GetType());
                Describe(items[0]).Should().Be(Describe(first));
            }
            finally { Free(loaded); }
        }
        finally { Free(owner); }
    }

    [Theory]
    [MemberData(nameof(ClearedCases))]
    public void A_list_cleared_after_being_populated_saves_as_an_empty_one(string list, bool inPlace)
    {
        var (owner, property) = Make(list);
        try
        {
            var (first, second) = Elements(list);
            Set(owner, property, first, second);
            var (before, reloaded) = RoundTrip(owner);
            Free(reloaded);
            MainLine(before, property).Should().NotBeNull();

            if (inPlace) Call(owner.GetType().GetProperty(property)!.GetValue(owner)!, "Clear");
            else Set(owner, property);
            var (text, loaded) = RoundTrip(owner);
            var (fresh, _) = Make(list);
            int freshCount;
            try { freshCount = SubResourceSections(RoundTrip(fresh, load: false).Text); }
            finally { Free(fresh); }
            try
            {
                if (Lists[list] == Storage.Always) MainLine(text, property).Should().MatchRegex(EmptyLine(property));
                else MainLine(text, property).Should().BeNull();
                SubResourceSections(text).Should().Be(freshCount, "nothing the list held is left in the file");
                Items(loaded, property).Should().BeEmpty();
            }
            finally { Free(loaded); }
        }
        finally { Free(owner); }
    }

    public static TheoryData<string, bool> ClearedCases()
    {
        var data = new TheoryData<string, bool>();
        foreach (var list in Lists.Keys) { data.Add(list, true); data.Add(list, false); }
        return data;
    }

    [Theory, MemberData(nameof(StageLists))]
    public void A_file_without_the_list_loads_it_empty(string list)
    {
        if (Lists[list] != Storage.WhenNotEmpty) return;   // only an omittable list may be missing from a file
        var (owner, property) = Make(list);
        try
        {
            var (text, _) = RoundTrip(owner, load: false);
            text.Should().NotContain(property + " = ");
            var loaded = LoadText(text);
            try { Items(loaded, property).Should().BeEmpty(); }
            finally { Free(loaded); }
        }
        finally { Free(owner); }
    }

    // ---- the supplemental fixture ------------------------------------------------------------------------------------

    internal static string SupplementalFolder => System.IO.Path.Combine(ReleasedCompatibilityTests.Root,
        "GodotEnhancedInput.Tests", "Compatibility", "SupplementalFixtures", "conditional-lists");

    /// <summary>A context whose binding, action and composite source all have populated stage lists.</summary>
    internal static EnhancedInputMappingContext Supplemental()
    {
        var hold = new HoldTrigger { OneShot = true };
        var action = new EnhancedInputAction { Name = "fixture_move", ValueKind = ActionValueKind.Axis2D, Id = "fixture_move" };
        action.Modifiers = new() { new ScaleModifier { Scale = new Vector3(2, 3, 1) }, new NegateModifier(), };
        var pressed = new PressedTrigger();
        action.Triggers = new() { hold, pressed, hold, pressed };
        var source = InputSource.Composite(CompositeMode.WithModifiers, InputSource.ForKey(Key.W), InputSource.ForKey(Key.Shift));
        var binding = new ActionBinding { Action = action, Source = source };
        binding.Modifiers = new() { new NegateModifier(), new ScaleModifier { Scale = new Vector3(5, 1, 1) } };
        binding.Triggers = new() { new HoldTrigger { FireOnRelease = true } };
        var context = new EnhancedInputMappingContext { Name = "fixture_conditional_lists" };
        context.Bindings.Add(binding);
        return context;
    }

    /// <summary>Writes the supplemental fixture into GEI_CAPTURE_CONDITIONAL; does nothing without it.</summary>
    [Fact]
    public void Capture_supplemental_fixture()
    {
        string folder = System.Environment.GetEnvironmentVariable("GEI_CAPTURE_CONDITIONAL");
        if (string.IsNullOrEmpty(folder)) return;
        System.IO.Directory.CreateDirectory(folder);
        var context = Supplemental();
        ResourceSaver.Save(context, System.IO.Path.Combine(folder, "context.tres")).Should().Be(Error.Ok);
        System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "context.txt"), string.Join("\n", SavedTree.Of(context)) + "\n");
    }

    [Fact]
    public void Supplemental_fixture_is_unchanged()
    {
        foreach (var line in System.IO.File.ReadAllLines(System.IO.Path.Combine(SupplementalFolder, "SHA256SUMS")))
        {
            var parts = line.Split("  ", 2);
            string file = System.IO.Path.Combine(SupplementalFolder, parts[1]);
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.IO.File.ReadAllBytes(file)))
                .Should().Be(parts[0], $"{parts[1]} is a fixture: it is never edited or written over");
        }
    }

    [Fact]
    public void Supplemental_fixture_loads_with_its_whole_tree()
    {
        string text = System.IO.File.ReadAllText(System.IO.Path.Combine(SupplementalFolder, "context.tres"));
        // Two populated Modifiers and Triggers lists (the action's and the binding's) and one populated Parts list.
        foreach (var (property, count) in new[] { ("Modifiers", 2), ("Triggers", 2), ("Parts", 1) })
            Regex.Matches(text, "^" + property + @" = Array\[ExtResource\(""[^""]+""\)\]\(\[SubResource\(", RegexOptions.Multiline)
                .Count.Should().Be(count, $"the fixture holds {count} populated {property} list(s)");
        var loaded = LoadText(text);
        try
        {
            string want = System.IO.File.ReadAllText(System.IO.Path.Combine(SupplementalFolder, "context.txt"));
            (string.Join("\n", SavedTree.Of(loaded)) + "\n").Should().Be(want);
            var binding = ((EnhancedInputMappingContext)loaded).Bindings[0];
            binding.Action.Triggers[0].Should().BeSameAs(binding.Action.Triggers[2], "a shared trigger loads as one object");
            binding.Action.Triggers[1].Should().BeSameAs(binding.Action.Triggers[3]);
        }
        finally { Free(loaded); }
    }

    // ---- helpers ------------------------------------------------------------------------------------------------------

    // A new owner of `list` ("Type.Property") set up as a game would save it.
    private static (Resource Owner, string Property) Make(string list)
    {
        var (type, property) = (list[..list.IndexOf('.')], list[(list.IndexOf('.') + 1)..]);
        Resource owner = type switch
        {
            nameof(ActionBinding) => new ActionBinding { Action = new EnhancedInputAction { Name = "a" }, Source = InputSource.ForKey(Key.A) },
            nameof(EnhancedInputAction) => new EnhancedInputAction { Name = "a" },
            nameof(InputSource) => new InputSource { Kind = SourceKind.Composite, CompositeMode = CompositeMode.WithModifiers },
            _ => throw new ArgumentException(list),
        };
        return (owner, property);
    }

    // Two distinguishable elements for the list.
    private static (Resource First, Resource Second) Elements(string list) => list[(list.IndexOf('.') + 1)..] switch
    {
        "Modifiers" => (new ScaleModifier { Scale = new Vector3(2, 3, 4) }, new NegateModifier()),
        "Triggers" => (new HoldTrigger { OneShot = true }, new PressedTrigger()),
        "Parts" => (InputSource.ForKey(Key.W), InputSource.ForMouseButton(MouseButton.Left)),
        _ => throw new ArgumentException(list),
    };

    private static void Set(Resource owner, string property, params Resource[] items)
    {
        var info = owner.GetType().GetProperty(property)!;
        info.SetValue(owner, NewList(info.PropertyType, items));
    }

    // Godot's typed arrays implement IList<T> only, so these go through reflection.
    private static object NewList(Type listType, params Resource[] items)
    {
        var list = Activator.CreateInstance(listType)!;
        foreach (var item in items) Call(list, "Add", item);
        return list;
    }

    private static void Call(object target, string method, params object[] args)
    {
        var element = target.GetType().GetGenericArguments()[0];
        var types = args.Select(_ => element).ToArray();
        target.GetType().GetMethod(method, BindingFlags.Public | BindingFlags.Instance, types)!.Invoke(target, args);
    }

    // How main writes an empty list that is always stored: the typed-array form with no elements, for example
    // Modifiers = Array[ExtResource("2_ab12c")]([])
    private static string EmptyLine(string property) => "^" + Regex.Escape(property) + @" = Array\[ExtResource\(""[^""]+""\)\]\(\[\]\)$";

    private static int SubResourceSections(string text) => Regex.Matches(text, @"^\[sub_resource ", RegexOptions.Multiline).Count;

    private static List<Resource> Items(GodotObject owner, string property)
        => ((System.Collections.IEnumerable)owner.GetType().GetProperty(property)!.GetValue(owner)!).Cast<Resource>().ToList();

    private static string Describe(Resource item) => string.Join("; ", SavedTree.Of(item));

    private static (string Text, Resource Loaded) RoundTrip(Resource owner, bool load = true)
    {
        string path = TempPath();
        try
        {
            ResourceSaver.Save(owner, path).Should().Be(Error.Ok);
            string text = System.IO.File.ReadAllText(path);
            return (text, load ? LoadText(text) : null);
        }
        finally { System.IO.File.Delete(path); }
    }

    private static Resource LoadText(string text)
    {
        string path = TempPath();
        try
        {
            System.IO.File.WriteAllText(path, text);
            var loaded = ResourceLoader.Load(path, null, ResourceLoader.CacheMode.IgnoreDeep);
            loaded.Should().NotBeNull();
            return loaded;
        }
        finally { System.IO.File.Delete(path); }
    }

    private static string TempPath() => System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gei-conditional-{System.Environment.ProcessId}-{Guid.NewGuid():N}.tres");

    // The main resource's line for `property` (after "[resource]"), or null.
    private static string MainLine(string text, string property)
    {
        int start = text.IndexOf("\n[resource]\n", StringComparison.Ordinal);
        start.Should().BeGreaterThan(-1, "a saved resource has a [resource] section");
        foreach (var line in text[start..].Split('\n'))
            if (line.StartsWith(property + " = ", StringComparison.Ordinal)) return line;
        return null;
    }

    private static List<string> SubResourceIds(string line)
        => SubResource().Matches(line).Select(m => m.Groups[1].Value).ToList();

    [GeneratedRegex("SubResource\\(\"([^\"]+)\"\\)")]
    private static partial Regex SubResource();

    private static void Free(GodotObject obj)
    {
        if (obj != null) SavedSchema.Free(obj);
    }
}
