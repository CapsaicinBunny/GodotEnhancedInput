using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>
/// The dock's <i>Import InputMap</i> (<c>EnhancedInputDock.SaveImportedInputMap</c>) saves one action file per Godot
/// action and one mapping context in a folder. It must never write over a file that is not the matching action, never
/// merge two Godot actions because their file names come out the same, still use an earlier import's action files, and,
/// when a save fails part way, say which files it created and kept. These tests import real Project Settings actions
/// into a temporary folder.
/// </summary>
[Collection("Godot")]
public sealed class EditorInputMapImportTests
{
    private static void InFolder(Action<string> test)
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gei-inputmap-import-{System.Environment.ProcessId}-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(folder);
        try { test(folder.Replace('\\', '/')); }
        finally { System.IO.Directory.Delete(folder, recursive: true); }
    }

    // The Godot actions of Project Settings → Input Map, each with one key, for the length of the test.
    private static void WithInputMap(string[] actions, Action test)
    {
        for (int i = 0; i < actions.Length; i++)
            ProjectSettings.SetSetting("input/" + actions[i], new Godot.Collections.Dictionary
            {
                ["deadzone"] = 0.5f,
                ["events"] = new Godot.Collections.Array { new InputEventKey { PhysicalKeycode = (Key)((long)Key.A + i) } },
            });
        try { test(); }
        finally { foreach (var action in actions) ProjectSettings.Clear("input/" + action); }
    }

    private static string Import(string folder, string[] actions)
    {
        string status = null;
        WithInputMap(actions, () => status = EnhancedInputDock.SaveImportedInputMap(folder));
        return status;
    }

    // Every entry of the folder with its bytes (folders as null), to show that nothing changed.
    private static SortedDictionary<string, byte[]> Snapshot(string folder)
    {
        var all = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var file in System.IO.Directory.GetFiles(folder)) all[System.IO.Path.GetFileName(file)] = System.IO.File.ReadAllBytes(file);
        foreach (var dir in System.IO.Directory.GetDirectories(folder)) all[System.IO.Path.GetFileName(dir) + "/"] = null;
        return all;
    }

    private static void AssertUnchanged(SortedDictionary<string, byte[]> before, string folder)
    {
        var now = Snapshot(folder);
        now.Keys.Should().Equal(before.Keys);
        foreach (var (name, bytes) in before) now[name].Should().Equal(bytes, name);
    }

    private static string[] Files(string folder)
        => System.IO.Directory.GetFileSystemEntries(folder).Select(System.IO.Path.GetFileName).Order(StringComparer.Ordinal).ToArray();

    private static T Load<T>(string path) where T : class => ResourceLoader.Load(path, string.Empty, ResourceLoader.CacheMode.Ignore) as T;

    private static void SaveAction(string path, string name, string description)
    {
        var action = EnhancedInputAction.Create(name, ActionValueKind.Digital);
        action.Description = description;
        ResourceSaver.Save(action, path).Should().Be(Error.Ok);
    }

    // ------------------------------------------------------------------
    //  Two Godot actions, one file name
    // ------------------------------------------------------------------

    /// <summary>
    /// <c>move left</c> and <c>move_left</c> are two Godot actions, but both make <c>move_left.tres</c>. Merging them
    /// (the second one "existing", both keys driving one action) is refused, before anything is written.
    /// </summary>
    [Fact]
    public void Two_actions_whose_names_make_the_same_file_name_are_refused_and_nothing_is_written() => InFolder(folder =>
    {
        var status = Import(folder, ["move left", "move_left", "jump"]);

        status.Should().StartWith($"Nothing was imported into {folder}: ")
            .And.Contain("the actions \"move left\" and \"move_left\" would share the file move_left.tres");
        Files(folder).Should().BeEmpty("nothing is written while an action is refused");
    });

    /// <summary>
    /// <c>Jump</c> and <c>jump</c> are two Godot actions. <c>Jump.tres</c> and <c>jump.tres</c> are one file on Windows
    /// and macOS and two on Linux; the import refuses them on every file system, so a project behaves the same wherever
    /// it is imported or opened (the comparison does not ask the file system, so this holds on the test machine's too).
    /// </summary>
    [Fact]
    public void Two_actions_that_differ_only_by_case_are_refused_on_every_file_system() => InFolder(folder =>
    {
        var status = Import(folder, ["Jump", "jump"]);

        status.Should().StartWith("Nothing was imported").And.Contain("the actions \"Jump\" and \"jump\" would share the file Jump.tres / jump.tres")
            .And.Contain("one file on Windows and macOS");
        Files(folder).Should().BeEmpty();
    });

    // ------------------------------------------------------------------
    //  Something else already at an action's path
    // ------------------------------------------------------------------

    public static TheoryData<string> Unrelated() => new() { "context", "curve", "other action" };

    /// <summary>
    /// A file at an action's path that is not that action (a mapping context, a Godot resource, the action of another
    /// Godot name) is the user's, not an earlier import's: it is neither overwritten nor used, and nothing is written.
    /// SafeResourceSave removes its backup after a save that works, so an overwrite here would have lost the file.
    /// </summary>
    [Theory]
    [MemberData(nameof(Unrelated))]
    public void An_unrelated_resource_at_an_action_path_is_never_overwritten_or_used(string kind) => InFolder(folder =>
    {
        string path = folder + "/move_left.tres";
        Resource resource = kind switch
        {
            "context" => EnhancedInputMappingContext.Create("level"),
            "curve" => new Curve(),
            _ => EnhancedInputAction.Create("move left", ActionValueKind.Digital),   // an earlier import's "move left"
        };
        ResourceSaver.Save(resource, path).Should().Be(Error.Ok);
        var before = Snapshot(folder);

        var status = Import(folder, ["move_left", "jump"]);

        status.Should().StartWith("Nothing was imported").And.Contain(kind switch
        {
            "context" => "move_left.tres holds a EnhancedInputMappingContext, not the action \"move_left\"",
            "curve" => "move_left.tres holds a Curve, not the action \"move_left\"",
            _ => "move_left.tres holds the action \"move left\", not \"move_left\"",
        });
        AssertUnchanged(before, folder);
    });

    public static TheoryData<string, string> Malformed() => new()
    {
        { "empty", "" },   // what the full disk of #120 left behind
        { "not a resource", "this is not a Godot resource\n" },
        { "broken header", "[gd_resource type=\"Resource\" format=3\n[resource]\nname = \"jump\"\n" },
    };

    /// <summary>An existing <c>jump.tres</c> that does not load is kept byte for byte, and nothing is written.</summary>
    [Theory]
    [MemberData(nameof(Malformed))]
    public void A_malformed_or_unloadable_file_at_an_action_path_is_kept(string kind, string text) => InFolder(folder =>
    {
        _ = kind;
        System.IO.File.WriteAllText(folder + "/jump.tres", text);
        var before = Snapshot(folder);

        var status = Import(folder, ["crouch", "jump"]);

        status.Should().StartWith("Nothing was imported").And.Contain("jump.tres is there but does not load as a resource");
        AssertUnchanged(before, folder);
    });

    /// <summary>A folder at an action's path is reported, not taken for a file.</summary>
    [Fact]
    public void A_folder_at_an_action_path_is_refused() => InFolder(folder =>
    {
        System.IO.Directory.CreateDirectory(folder + "/jump.tres");
        var before = Snapshot(folder);

        Import(folder, ["jump"]).Should().StartWith("Nothing was imported").And.Contain("jump.tres is a folder");
        AssertUnchanged(before, folder);
    });

    /// <summary>
    /// An existing <c>Jump.tres</c> holding the action <c>Jump</c> is the file an action <c>jump</c> would write on
    /// Windows and macOS, and the file it would sit beside on Linux. Either way it is a different Godot action: refused,
    /// unchanged, on every file system (what is in the folder is matched without case, not by asking for the path).
    /// </summary>
    [Fact]
    public void A_file_differing_only_by_case_holding_another_action_is_refused_on_every_file_system() => InFolder(folder =>
    {
        SaveAction(folder + "/Jump.tres", "Jump", "mine");
        var before = Snapshot(folder);

        Import(folder, ["jump"]).Should().StartWith("Nothing was imported").And.Contain("Jump.tres holds the action \"Jump\", not \"jump\"");
        AssertUnchanged(before, folder);
    });

    // ------------------------------------------------------------------
    //  Reuse of an earlier import (the documented contract)
    // ------------------------------------------------------------------

    /// <summary>
    /// "An action file already there that holds the action of the same name (from an earlier import) is used as it is"
    /// (docs/godot-integration.md): an earlier import's <c>jump.tres</c>, edited since, is used unchanged, and the new
    /// context's mapping points at it.
    /// </summary>
    [Fact]
    public void An_existing_action_file_of_the_same_action_is_used_as_it_is() => InFolder(folder =>
    {
        SaveAction(folder + "/jump.tres", "jump", "edited by the user");
        var jumpBefore = System.IO.File.ReadAllBytes(folder + "/jump.tres");

        var status = Import(folder, ["jump", "crouch"]);

        status.Should().Be($"Imported 2 action(s) (1 new, 1 existing) and 2 mapping(s) into {folder}/input_map.tres.");
        System.IO.File.ReadAllBytes(folder + "/jump.tres").Should().Equal(jumpBefore);
        Files(folder).Should().Equal("crouch.tres", "input_map.tres", "jump.tres");
        var context = Load<EnhancedInputMappingContext>(folder + "/input_map.tres");
        context.Bindings.Select(b => b.Action.ResourcePath).Should().Equal(folder + "/jump.tres", folder + "/crouch.tres");
    });

    /// <summary>
    /// An earlier import's file under another case (<c>Jump.tres</c>, holding the action <c>jump</c>) is that action's
    /// file on every file system, and is used, by its own path, rather than written beside on Linux.
    /// </summary>
    [Fact]
    public void An_existing_action_file_differing_only_by_case_is_used_on_every_file_system() => InFolder(folder =>
    {
        SaveAction(folder + "/Jump.tres", "jump", "mine");
        var before = System.IO.File.ReadAllBytes(folder + "/Jump.tres");

        var status = Import(folder, ["jump"]);

        status.Should().Be($"Imported 1 action(s) (0 new, 1 existing) and 1 mapping(s) into {folder}/input_map.tres.");
        System.IO.File.ReadAllBytes(folder + "/Jump.tres").Should().Equal(before);
        Files(folder).Should().Equal("Jump.tres", "input_map.tres");
        Load<EnhancedInputMappingContext>(folder + "/input_map.tres").Bindings.Single().Action.ResourcePath.Should().Be(folder + "/Jump.tres");
    });

    /// <summary>A second import beside the first uses its actions and writes the next free context name.</summary>
    [Fact]
    public void A_second_import_uses_the_first_ones_actions_and_a_new_context() => InFolder(folder =>
    {
        Import(folder, ["jump", "crouch"]).Should().StartWith("Imported 2 action(s) (2 new, 0 existing)");
        var first = Snapshot(folder);

        Import(folder, ["jump", "crouch"]).Should().Be($"Imported 2 action(s) (0 new, 2 existing) and 2 mapping(s) into {folder}/input_map_2.tres.");
        foreach (var (name, bytes) in first) System.IO.File.ReadAllBytes(folder + "/" + name).Should().Equal(bytes, name);
    });

    /// <summary>
    /// The context never takes an action's file (an action <c>input_map</c>) or a name in the folder under another case.
    /// </summary>
    [Fact]
    public void The_mapping_context_takes_a_name_no_action_and_no_file_has() => InFolder(folder =>
    {
        System.IO.File.WriteAllText(folder + "/Input_Map_2.tres", "the user's");

        var status = Import(folder, ["input_map"]);

        status.Should().Be($"Imported 1 action(s) (1 new, 0 existing) and 1 mapping(s) into {folder}/input_map_3.tres.");
        System.IO.File.ReadAllText(folder + "/Input_Map_2.tres").Should().Be("the user's");
        Load<EnhancedInputAction>(folder + "/input_map.tres").Name.Should().Be("input_map");
    });

    /// <summary>The dock passes a Godot path (<c>res://</c>); a <c>user://</c> folder that does not exist yet goes the same way.</summary>
    [Fact]
    public void An_import_into_a_godot_path_makes_the_folder_and_checks_it_the_same_way()
    {
        string dir = $"user://gei-inputmap-import-{Guid.NewGuid():N}/nested";
        string disk = ProjectSettings.GlobalizePath(dir);
        try
        {
            Import(dir, ["jump"]).Should().Be($"Imported 1 action(s) (1 new, 0 existing) and 1 mapping(s) into {dir}/input_map.tres.");
            var before = Snapshot(disk);
            Import(dir, ["Jump", "jump"]).Should().StartWith($"Nothing was imported into {dir}: the actions \"Jump\" and \"jump\" would share the file");
            AssertUnchanged(before, disk);
        }
        finally { System.IO.Directory.Delete(System.IO.Path.GetDirectoryName(disk)!, recursive: true); }
    }
}

/// <summary>
/// <c>InputMapImportFiles.Make</c>, the import's decision before it writes, given a folder's names as a case-sensitive
/// file system (Linux) or a case-insensitive one (Windows, macOS) shows them. Run on any machine, these cover both kinds:
/// the same Godot actions and files give the same decision on both.
/// </summary>
[Collection("Godot")]
public sealed class InputMapImportFilesTests
{
    private readonly EnhancedInputAction _jumpUpper = EnhancedInputAction.Create("Jump", ActionValueKind.Digital);
    private readonly EnhancedInputAction _jumpLower = EnhancedInputAction.Create("jump", ActionValueKind.Digital);

    // A folder as a case-sensitive file system answers: only the exact spelling is found.
    private static Func<string, InputMapImportFiles.Found?> CaseSensitive(Dictionary<string, Resource> files)
        => name => files.TryGetValue(name, out var r) ? new InputMapImportFiles.Found(false, r) : null;

    // As a case-insensitive one answers: any spelling finds the one file.
    private static Func<string, InputMapImportFiles.Found?> CaseInsensitive(Dictionary<string, Resource> files)
        => name => files.FirstOrDefault(f => string.Equals(f.Key, name, StringComparison.OrdinalIgnoreCase)) is { Key: not null } f
            ? new InputMapImportFiles.Found(false, f.Value) : null;

    private static InputMapImportFiles.Plan[] OnBoth(string[] actions, Dictionary<string, Resource> files)
        => [InputMapImportFiles.Make(actions, files.Keys, CaseSensitive(files)), InputMapImportFiles.Make(actions, files.Keys, CaseInsensitive(files))];

    [Fact]
    public void Names_that_differ_only_by_case_or_by_unicode_normalization_are_one_file()
    {
        InputMapImportFiles.Key("Jump.tres").Should().Be(InputMapImportFiles.Key("jump.tres"));
        InputMapImportFiles.Key("caf\u00e9.tres").Should().Be(InputMapImportFiles.Key("cafe\u0301.tres"), "macOS stores both spellings of é as one name");
        InputMapImportFiles.Key("move_left.tres").Should().NotBe(InputMapImportFiles.Key("move-left.tres"));
        InputMapImportFiles.FileNameFor("move left").Should().Be("move_left");
        InputMapImportFiles.FileNameFor("move.left").Should().Be("move_left");
        InputMapImportFiles.FileNameFor("").Should().Be("action");
    }

    [Fact]
    public void Actions_that_would_share_a_file_are_refused_on_both_kinds_of_file_system()
    {
        foreach (var plan in OnBoth(["Jump", "jump", "move left", "move_left", "move-left"], new()))
        {
            plan.Problems.Should().Equal(
                "the actions \"Jump\" and \"jump\" would share the file Jump.tres / jump.tres (names that differ only by case are one file on Windows and macOS)",
                "the actions \"move left\" and \"move_left\" would share the file move_left.tres");
            plan.Files.Should().Equal("Jump.tres", "jump.tres", "move_left.tres", "move_left.tres", "move-left.tres");
        }
    }

    /// <summary>
    /// A name in the folder spelled in another Unicode form (macOS's HFS+ lists <c>é</c> decomposed) is the same file as
    /// the action's composed name. (A Godot action's own decomposed name cannot meet it: the combining mark is not a
    /// letter, so it becomes <c>_</c> in the file name.)
    /// </summary>
    [Fact]
    public void A_file_listed_in_another_unicode_form_is_found()
    {
        var cafe = EnhancedInputAction.Create("caf\u00e9", ActionValueKind.Digital);
        var files = new Dictionary<string, Resource> { ["cafe\u0301.tres"] = cafe };
        var plan = InputMapImportFiles.Make(["caf\u00e9"], files.Keys, CaseSensitive(files));
        plan.Problems.Should().BeEmpty();
        plan.Reused.Should().Equal(cafe);
        InputMapImportFiles.FileNameFor("cafe\u0301").Should().Be("cafe_");
    }

    [Fact]
    public void A_file_under_another_case_is_found_on_both_kinds_of_file_system()
    {
        foreach (var plan in OnBoth(["jump"], new() { ["Jump.tres"] = _jumpUpper }))
            plan.Problems.Should().Equal("Jump.tres holds the action \"Jump\", not \"jump\"");

        foreach (var plan in OnBoth(["jump"], new() { ["Jump.tres"] = _jumpLower }))
        {
            plan.Problems.Should().BeEmpty();
            plan.Reused.Should().Equal(_jumpLower);
        }
    }

    /// <summary>Only a case-sensitive file system can hold both; they would be one file elsewhere, so neither is used.</summary>
    [Fact]
    public void Two_files_that_differ_only_by_case_on_a_case_sensitive_file_system_are_refused()
    {
        var files = new Dictionary<string, Resource> { ["Jump.tres"] = _jumpUpper, ["jump.tres"] = _jumpLower };
        var plan = InputMapImportFiles.Make(["jump"], files.Keys, CaseSensitive(files));
        plan.Problems.Should().Equal("Jump.tres and jump.tres are both in the folder, and are one file on Windows and macOS");
        plan.Reused.Should().Equal((EnhancedInputAction)null);
    }

    /// <summary>A file the folder listing does not show (hidden) is still found at its exact path.</summary>
    [Fact]
    public void A_file_missing_from_the_listing_is_still_found()
    {
        var hidden = new Dictionary<string, Resource> { ["jump.tres"] = null };
        InputMapImportFiles.Make(["jump"], [], CaseSensitive(hidden)).Problems.Should().Equal("jump.tres is there but does not load as a resource");
    }

    [Fact]
    public void The_context_file_skips_action_files_and_names_in_the_folder_under_any_case()
    {
        foreach (var plan in OnBoth(["input_map", "jump"], new() { ["INPUT_MAP_2.tres"] = null, ["jump.tres"] = _jumpLower }))
        {
            plan.Problems.Should().BeEmpty("a file that no action needs is not looked at");
            plan.Files.Should().Equal("input_map.tres", "jump.tres");
            plan.Reused.Should().Equal(null, _jumpLower);
            plan.ContextFile.Should().Be("input_map_3.tres");
        }
    }
}
