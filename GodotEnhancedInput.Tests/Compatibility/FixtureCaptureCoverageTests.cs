using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Godot;
using Xunit;

namespace GodotEnhancedInput.Tests.Compatibility;

/// <summary>
/// What <see cref="FixtureCapture"/> saves is what every later release is checked against, so a list it never fills is
/// a list no release check can see: a fixture built from new objects holds no element of a list that is empty by
/// default, and none at all of a list Godot leaves out of a file while it is empty (<see cref="ConditionalStorageTests"/>).
/// These tests hold the capture to filling every exported list of a plugin resource, and the stage lists in a way that
/// shows a changed order and a lost shared reference.
/// </summary>
[Collection("Godot")]
public class FixtureCaptureCoverageTests
{
    /// <summary>Stage lists: each must appear somewhere with an order that is not its own reverse and a shared element.</summary>
    private static readonly string[] StageLists =
    {
        "ActionBinding.Modifiers", "ActionBinding.Triggers",
        "EnhancedInputAction.Modifiers", "EnhancedInputAction.Triggers",
        "InputSource.Parts",
    };

    /// <summary>One list as the capture holds it: the elements in order, and whether one of them is reached by another path.</summary>
    private sealed record Occurrence(List<string> Elements, bool HasSharedElement);

    [Fact]
    public void Every_exported_resource_list_is_populated_in_a_capture()
    {
        var found = Captured();
        var missing = ConditionalStorageTests.Classify()
            .Where(p => p.Value != ConditionalStorageTests.Storage.Never)
            .Select(p => p.Key)
            .Where(list => !found.TryGetValue(list, out var seen) || seen.All(o => o.Elements.Count == 0))
            .ToList();
        missing.Should().BeEmpty("every list a saved type exports needs an element in some captured fixture, or no check "
                                 + "of a release sees what that release saved in it");
    }

    [Fact]
    public void Each_saved_type_is_captured_with_its_lists_that_are_left_out_while_empty_filled()
    {
        // The current-format values record (values.txt) holds every saved type as Filled makes it; a list Godot leaves
        // out of a file while it is empty would be missing from that record, and from every check made against it.
        var types = SavedSchema.SavedTypes().ToDictionary(t => t.Name, StringComparer.Ordinal);
        var missing = new List<string>();
        foreach (var (list, storage) in ConditionalStorageTests.Classify())
        {
            if (storage != ConditionalStorageTests.Storage.WhenNotEmpty) continue;
            int dot = list.IndexOf('.');
            var obj = FixtureCapture.Filled(types[list[..dot]]);
            try
            {
                string name = list[(dot + 1)..];
                bool stored = SavedSchema.StoredProperties(obj).Any(p => (string)p["name"] == name);
                if (!stored || obj.Get(name).AsGodotArray().Count == 0) missing.Add(list);
            }
            finally { SavedSchema.Free(obj); }
        }
        missing.Should().BeEmpty("each type's captured values must hold its lists that are saved only when not empty");
    }

    [Theory]
    [MemberData(nameof(StageListNames))]
    public void A_stage_list_is_captured_in_an_order_that_shows_and_with_a_shared_element(string list)
    {
        var found = Captured();
        found.Should().ContainKey(list);
        found[list].Should().Contain(o => o.Elements.Count >= 2 && !o.Elements.SequenceEqual(Enumerable.Reverse(o.Elements)),
            "a reversed or reordered list must look different from the saved one");
        found[list].Should().Contain(o => o.HasSharedElement, "a shared element must be saved once and load as one object");
    }

    [Fact]
    public void Each_scenario_records_its_shared_objects()
    {
        var scenarios = FixtureCapture.Scenarios().ToDictionary(s => s.Name, s => s.Resource);
        string folder = System.IO.Path.Combine(ReleasedCompatibilityTests.FolderOf(ReleasedCompatibilityTests.Current), "scenarios");
        foreach (var name in scenarios.Keys)
            System.IO.File.Exists(System.IO.Path.Combine(folder, name + ".shared.txt")).Should().BeTrue($"the capture records {name}'s shared objects");
        SavedTree.Shared(scenarios["config"]).Should().Contain(l => l.StartsWith("Actions[", StringComparison.Ordinal),
            "the configuration's actions are the ones its contexts bind");
        var stage = SavedTree.Shared(FixtureCapture.StageLists());
        stage.Should().Contain(l => l.Contains("Action.Triggers[0] = ", StringComparison.Ordinal) && l.Contains("Action.Triggers[2]", StringComparison.Ordinal),
            "the same trigger twice in one action's list");
        stage.Should().Contain(l => l.Contains("Action.Modifiers[1]", StringComparison.Ordinal) && l.Contains("Bindings[0].Modifiers[1]", StringComparison.Ordinal),
            "a modifier shared by an action and a binding");
        stage.Should().Contain(l => l.StartsWith("Bindings[0].Source.Parts[1] = Bindings[1].Source.Parts[1]", StringComparison.Ordinal),
            "a part shared by two composites");
        stage.Should().Contain(l => l.StartsWith("Bindings[0].Action.Triggers[0] = ", StringComparison.Ordinal)
                                    && l.Contains(" = Bindings[0].Triggers[1]", StringComparison.Ordinal),
            "a trigger shared by an action and a binding");
        stage.Should().Contain(l => l.StartsWith("Bindings[0].Triggers[0].Condition.Conditions[0] = Bindings[2].Triggers[0].Sequence.CancelWhen", StringComparison.Ordinal),
            "a condition shared by a condition trigger and a sequence");
    }

    public static IEnumerable<object[]> StageListNames() => StageLists.Select(l => new object[] { l });

    // ---- what the capture holds ---------------------------------------------------------------------------------------

    /// <summary>
    /// Every list in what <see cref="FixtureCapture.CaptureInto"/> saves (each saved type as <see cref="FixtureCapture.Filled"/>
    /// makes it, and the scenarios), by "Type.Property".
    /// </summary>
    private static Dictionary<string, List<Occurrence>> Captured()
    {
        var found = new Dictionary<string, List<Occurrence>>(StringComparer.Ordinal);
        foreach (var type in SavedSchema.SavedTypes())
        {
            var obj = FixtureCapture.Filled(type);
            try
            {
                Walk(obj, found, Reached(obj));
            }
            finally { SavedSchema.Free(obj); }
        }
        foreach (var (_, resource) in FixtureCapture.Scenarios()) Walk(resource, found, Reached(resource));
        return found;
    }

    // How many paths reach each plugin object under a root (SavedTree.Shared's view).
    private static Dictionary<GodotObject, int> Reached(GodotObject root)
    {
        var counts = new Dictionary<GodotObject, int>(ReferenceEqualityComparer.Instance);
        Count(root, counts, new HashSet<GodotObject>(ReferenceEqualityComparer.Instance));
        return counts;
    }

    private static void Count(GodotObject obj, Dictionary<GodotObject, int> counts, HashSet<GodotObject> above)
    {
        if (!above.Add(obj)) return;
        foreach (var child in Children(obj))
        {
            counts[child] = counts.GetValueOrDefault(child) + 1;
            Count(child, counts, above);
        }
        above.Remove(obj);
    }

    private static void Walk(GodotObject root, Dictionary<string, List<Occurrence>> found, Dictionary<GodotObject, int> reached)
    {
        var seen = new HashSet<GodotObject>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<GodotObject>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var obj = queue.Dequeue();
            if (!seen.Add(obj)) continue;
            foreach (var info in SavedSchema.StoredProperties(obj))
            {
                string name = (string)info["name"];
                var value = obj.Get(name);
                if (value.VariantType != Variant.Type.Array) continue;
                var items = value.AsGodotArray().Select(v => v.VariantType == Variant.Type.Object ? v.AsGodotObject() : null).ToList();
                if (items.Any(i => i != null && i.GetType().Assembly != SavedSchema.Plugin)) continue;
                var elements = items.Select(i => i == null ? "null" : string.Join("; ", SavedTree.Of(i)) + " <" + i.GetType().Name + ">").ToList();
                bool shared = items.Any(i => i != null && reached.GetValueOrDefault(i) > 1);
                string key = obj.GetType().Name + "." + name;
                if (!found.TryGetValue(key, out var list)) found[key] = list = new List<Occurrence>();
                list.Add(new Occurrence(elements, shared));
            }
            foreach (var child in Children(obj)) queue.Enqueue(child);
        }
    }

    // The plugin objects an object's stored properties hold, directly or in arrays and dictionaries.
    private static IEnumerable<GodotObject> Children(GodotObject obj)
    {
        foreach (var info in SavedSchema.StoredProperties(obj))
            foreach (var child in Objects(obj.Get((string)info["name"])))
                yield return child;
    }

    private static IEnumerable<GodotObject> Objects(Variant value)
    {
        switch (value.VariantType)
        {
            case Variant.Type.Object when value.AsGodotObject() is { } o && o.GetType().Assembly == SavedSchema.Plugin:
                yield return o;
                break;
            case Variant.Type.Array:
                foreach (var item in value.AsGodotArray())
                    foreach (var o in Objects(item)) yield return o;
                break;
            case Variant.Type.Dictionary:
                foreach (var pair in value.AsGodotDictionary())
                    foreach (var o in Objects(pair.Value)) yield return o;
                break;
        }
    }
}
