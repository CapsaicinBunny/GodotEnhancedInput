using FluentAssertions;
using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>
/// The dock's <i>Import InputMap</i> (<c>EnhancedInputDock.SaveImportedInputMap</c>) saves one action file per Godot
/// action and one mapping context in a folder. It must never write over a file that is not the matching action, never
/// merge two Godot actions because their file names come out the same (the second gets a suffixed name), use an earlier
/// import's action files as they are, and, when a save fails part way, say which files it created and kept, so that
/// importing again finishes the job. These tests import real Project Settings actions into a temporary folder; a full
/// disk is the save step failing the way <see cref="EditorResourceSaveTests"/> shows.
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

    // Imports as the dock does. First, unless told not to, it lets the collector release whatever earlier steps of the test
    // dropped, so no import here meets a file whose C# object is collected and not yet released: that race makes the
    // import stop (see "A file the editor's cache gives back as nothing", which brings it about on purpose) and would
    // otherwise come and go with the collector's timing in tests about something else.
    private static string Import(string folder, string[] actions, Func<Resource, string, Error> save = null, InputMapImportFiles.Reader reader = null,
        bool settle = true)
    {
        if (settle)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        string status = null;
        WithInputMap(actions, () => status = reader != null ? EnhancedInputDock.SaveImportedInputMap(folder, save ?? SafeResourceSave.Save, reader)
            : save == null ? EnhancedInputDock.SaveImportedInputMap(folder) : EnhancedInputDock.SaveImportedInputMap(folder, save));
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

    // The whole-disk save of SafeResourceSave, except that the file named fails the way a full disk did in #120: Godot's
    // saver leaves it empty and reports success.
    private static Func<Resource, string, Error> FullDiskAt(string file)
        => (resource, path) => path.EndsWith("/" + file, StringComparison.Ordinal)
            ? SafeResourceSave.Save(resource, path, () => { System.IO.File.WriteAllBytes(path, []); return Error.Ok; })
            : SafeResourceSave.Save(resource, path);

    // The key each action of Import(…, actions) is given.
    private static string KeyOf(string[] actions, string action)
        => InputSourcePath.Format(InputMapImporter.ToSource(new InputEventKey { PhysicalKeycode = (Key)((long)Key.A + Array.IndexOf(actions, action)) }));

    /// <summary>
    /// The saved context maps every Godot action, by its own key, to the action file planned for it, and that file holds
    /// the action under its exact Godot name.
    /// </summary>
    private static void AssertContext(string folder, string contextFile, string[] actions, Dictionary<string, string> fileOf)
    {
        var context = Load<EnhancedInputMappingContext>(folder + "/" + contextFile);
        context.Should().NotBeNull(contextFile);
        context.Bindings.Should().HaveCount(actions.Length);
        foreach (var binding in context.Bindings)
        {
            var name = binding.Action.Name;
            actions.Should().Contain(name);
            binding.Action.ResourcePath.Should().Be(folder + "/" + fileOf[name], name);
            InputSourcePath.Format(binding.Source).Should().Be(KeyOf(actions, name), name);
            Load<EnhancedInputAction>(folder + "/" + fileOf[name]).Name.Should().Be(name);
        }
        context.Bindings.Select(b => b.Action.Name).Should().BeEquivalentTo(actions, "every Godot action is mapped once");
    }

    // ------------------------------------------------------------------
    //  Two Godot actions, one file name
    // ------------------------------------------------------------------

    /// <summary>
    /// <c>move left</c> and <c>move_left</c> are two Godot actions whose names make the same file name. They stay two
    /// actions with their own names: <c>move_left</c> (whose name is a file name already) keeps <c>move_left.tres</c>,
    /// <c>move left</c> gets <c>move_left_2.tres</c>, and the report says so.
    /// </summary>
    [Fact]
    public void Two_actions_whose_names_make_the_same_file_name_get_their_own_files() => InFolder(folder =>
    {
        string[] actions = ["move left", "move_left", "jump"];
        var status = Import(folder, actions);

        status.Should().Be($"Imported 3 action(s) (3 new, 0 existing) and 3 mapping(s) into {folder}/input_map.tres. "
            + "1 file name conflict(s) resolved: \"move left\" → move_left_2.tres.");
        Files(folder).Should().Equal("input_map.tres", "jump.tres", "move_left.tres", "move_left_2.tres");
        AssertContext(folder, "input_map.tres", actions, new() { ["move left"] = "move_left_2.tres", ["move_left"] = "move_left.tres", ["jump"] = "jump.tres" });
    });

    /// <summary>
    /// <c>Jump</c> and <c>jump</c>: <c>Jump.tres</c> and <c>jump.tres</c> are one file on Windows and macOS and two on
    /// Linux. They are taken as one name on every file system (the plan does not ask the file system), so <c>jump</c> gets
    /// <c>jump_2.tres</c> wherever the import runs.
    /// </summary>
    [Fact]
    public void Two_actions_that_differ_only_by_case_get_their_own_files_on_every_file_system() => InFolder(folder =>
    {
        string[] actions = ["jump", "Jump"];
        var status = Import(folder, actions);

        status.Should().Be($"Imported 2 action(s) (2 new, 0 existing) and 2 mapping(s) into {folder}/input_map.tres. "
            + "1 file name conflict(s) resolved: \"jump\" → jump_2.tres.");
        Files(folder).Should().Equal("Jump.tres", "input_map.tres", "jump_2.tres");
        AssertContext(folder, "input_map.tres", actions, new() { ["Jump"] = "Jump.tres", ["jump"] = "jump_2.tres" });
    });

    /// <summary>The Input Map's order does not change which action gets which file.</summary>
    [Fact]
    public void The_files_do_not_depend_on_the_order_of_the_input_map() => InFolder(folder =>
    {
        string[] one = ["move left", "move_left", "Jump", "jump", "move_left_2"];
        string[] other = ["move_left_2", "jump", "move left", "Jump", "move_left"];
        Import(folder + "/a", one).Should().StartWith("Imported 5 action(s) (5 new, 0 existing)");
        Import(folder + "/b", other).Should().StartWith("Imported 5 action(s) (5 new, 0 existing)");

        var expected = new Dictionary<string, string>
        {
            ["Jump"] = "Jump.tres", ["jump"] = "jump_2.tres",
            ["move_left"] = "move_left.tres", ["move_left_2"] = "move_left_2.tres", ["move left"] = "move_left_3.tres",
        };
        AssertContext(folder + "/a", "input_map.tres", one, expected);
        AssertContext(folder + "/b", "input_map.tres", other, expected);
        Files(folder + "/a").Should().Equal(Files(folder + "/b"));
    });

    // ------------------------------------------------------------------
    //  Something else already at an action's file name
    // ------------------------------------------------------------------

    public static TheoryData<string, string> Occupants() => new()
    {
        { "context", "move_left.tres (holds a EnhancedInputMappingContext)" },
        { "curve", "move_left.tres (holds a Curve)" },
        { "renamed action", "move_left.tres (holds the action \"walk\")" },
        { "empty", "move_left.tres (does not load as a resource)" },   // what the full disk of #120 left behind
        { "not a resource", "move_left.tres (does not load as a resource)" },
        { "broken header", "move_left.tres (does not load as a resource)" },
        { "folder", "move_left.tres (a folder)" },
    };

    /// <summary>
    /// Whatever is at an action's file name and is not that action (an unrelated or incompatible resource, a previously
    /// imported action the user renamed, a file that does not load, a folder) is kept byte for byte and reported, and the
    /// action goes to the next name. SafeResourceSave removes its backup after a save that works, so an overwrite here
    /// would have lost the file.
    /// </summary>
    [Theory]
    [MemberData(nameof(Occupants))]
    public void Anything_else_at_an_action_file_name_is_kept_and_the_action_goes_beside_it(string kind, string reported) => InFolder(folder =>
    {
        string path = folder + "/move_left.tres";
        switch (kind)
        {
            case "context": ResourceSaver.Save(EnhancedInputMappingContext.Create("level"), path).Should().Be(Error.Ok); break;
            case "curve": ResourceSaver.Save(new Curve(), path).Should().Be(Error.Ok); break;
            case "renamed action": SaveAction(path, "walk", "imported as move_left, renamed by the user"); break;
            case "empty": System.IO.File.WriteAllText(path, ""); break;
            case "not a resource": System.IO.File.WriteAllText(path, "this is not a Godot resource\n"); break;
            case "broken header": System.IO.File.WriteAllText(path, "[gd_resource type=\"Resource\" format=3\n[resource]\nname = \"move_left\"\n"); break;
            default: System.IO.Directory.CreateDirectory(path); break;
        }
        var before = Snapshot(folder);
        string[] actions = ["move_left", "jump"];

        var status = Import(folder, actions);

        status.Should().Be($"Imported 2 action(s) (2 new, 0 existing) and 2 mapping(s) into {folder}/input_map.tres. "
            + $"1 file name conflict(s) resolved: \"move_left\" → move_left_2.tres. 1 file(s) at those names kept as they are: {reported}.");
        var after = Snapshot(folder);
        foreach (var (name, bytes) in before) after[name].Should().Equal(bytes, name);
        AssertContext(folder, "input_map.tres", actions, new() { ["move_left"] = "move_left_2.tres", ["jump"] = "jump.tres" });
    });

    /// <summary>
    /// The renamed-by-the-user case end to end: <c>move_left.tres</c> now holds <c>walk</c>. The first import creates
    /// <c>move_left_2.tres</c>; the next one uses it, and writes no third file.
    /// </summary>
    [Fact]
    public void An_action_renamed_by_the_user_is_kept_and_a_repeat_import_uses_the_suffixed_file() => InFolder(folder =>
    {
        SaveAction(folder + "/move_left.tres", "walk", "renamed by the user");
        var walk = System.IO.File.ReadAllBytes(folder + "/move_left.tres");
        string[] actions = ["move_left"];

        Import(folder, actions).Should().StartWith("Imported 1 action(s) (1 new, 0 existing)");
        var second = Import(folder, actions);

        second.Should().Be($"Imported 1 action(s) (0 new, 1 existing) and 1 mapping(s) into {folder}/input_map_2.tres. "
            + "1 file(s) at those names kept as they are: move_left.tres (holds the action \"walk\").");
        Files(folder).Should().Equal("input_map.tres", "input_map_2.tres", "move_left.tres", "move_left_2.tres");
        System.IO.File.ReadAllBytes(folder + "/move_left.tres").Should().Equal(walk);
        AssertContext(folder, "input_map_2.tres", actions, new() { ["move_left"] = "move_left_2.tres" });
    });

    /// <summary>A file under another case holding another action is passed over on every file system.</summary>
    [Fact]
    public void A_file_differing_only_by_case_holding_another_action_is_kept_on_every_file_system() => InFolder(folder =>
    {
        SaveAction(folder + "/Jump.tres", "Jump", "mine");
        var before = Snapshot(folder);
        string[] actions = ["jump"];

        Import(folder, actions).Should().Be($"Imported 1 action(s) (1 new, 0 existing) and 1 mapping(s) into {folder}/input_map.tres. "
            + "1 file name conflict(s) resolved: \"jump\" → jump_2.tres. 1 file(s) at those names kept as they are: Jump.tres (holds the action \"Jump\").");
        foreach (var (name, bytes) in before) System.IO.File.ReadAllBytes(folder + "/" + name).Should().Equal(bytes, name);
        AssertContext(folder, "input_map.tres", actions, new() { ["jump"] = "jump_2.tres" });
    });

    /// <summary>
    /// A name Windows keeps for a device (<c>CON</c>, <c>nul</c>, <c>Com1</c>…, in any case) cannot be a file there, so it
    /// gets a trailing <c>_</c> on every system; the Godot name is kept.
    /// </summary>
    [Fact]
    public void Names_windows_reserves_for_devices_are_saved_under_a_safe_name() => InFolder(folder =>
    {
        string[] actions = ["CON", "nul", "Com1", "lpt9", "console"];

        Import(folder, actions).Should().StartWith("Imported 5 action(s) (5 new, 0 existing)");

        Files(folder).Should().Equal("CON_.tres", "Com1_.tres", "console.tres", "input_map.tres", "lpt9_.tres", "nul_.tres");
        AssertContext(folder, "input_map.tres", actions, new() { ["CON"] = "CON_.tres", ["nul"] = "nul_.tres", ["Com1"] = "Com1_.tres", ["lpt9"] = "lpt9_.tres", ["console"] = "console.tres" });
    });

    /// <summary>An over-long name is cut to a file name every system takes; two that share the cut part get suffixes.</summary>
    [Fact]
    public void Over_long_names_are_cut_and_kept_apart() => InFolder(folder =>
    {
        string common = new('a', 200);
        string[] actions = [common + "x", common + "y"];

        Import(folder, actions).Should().StartWith("Imported 2 action(s) (2 new, 0 existing)");

        string cut = new('a', InputMapImportFiles.MaxBaseBytes);
        Files(folder).Should().Equal(cut + ".tres", cut + "_2.tres", "input_map.tres");
        AssertContext(folder, "input_map.tres", actions, new() { [actions[0]] = cut + ".tres", [actions[1]] = cut + "_2.tres" });
    });

    // ------------------------------------------------------------------
    //  Reuse of an earlier import
    // ------------------------------------------------------------------

    /// <summary>
    /// An earlier import's <c>jump.tres</c>, customised since (its description), is used as it is: its bytes do not change,
    /// and the new context's mapping points at it.
    /// </summary>
    [Fact]
    public void An_existing_action_file_of_the_same_action_is_used_as_it_is() => InFolder(folder =>
    {
        SaveAction(folder + "/jump.tres", "jump", "edited by the user");
        var jumpBefore = System.IO.File.ReadAllBytes(folder + "/jump.tres");
        string[] actions = ["jump", "crouch"];

        var status = Import(folder, actions);

        status.Should().Be($"Imported 2 action(s) (1 new, 1 existing) and 2 mapping(s) into {folder}/input_map.tres.");
        System.IO.File.ReadAllBytes(folder + "/jump.tres").Should().Equal(jumpBefore);
        Load<EnhancedInputAction>(folder + "/jump.tres").Description.Should().Be("edited by the user");
        Files(folder).Should().Equal("crouch.tres", "input_map.tres", "jump.tres");
        AssertContext(folder, "input_map.tres", actions, new() { ["jump"] = "jump.tres", ["crouch"] = "crouch.tres" });
    });

    /// <summary>An earlier import's file under another case is that action's file on every file system, used by its own path.</summary>
    [Fact]
    public void An_existing_action_file_differing_only_by_case_is_used_on_every_file_system() => InFolder(folder =>
    {
        SaveAction(folder + "/Jump.tres", "jump", "mine");
        var before = System.IO.File.ReadAllBytes(folder + "/Jump.tres");
        string[] actions = ["jump"];

        Import(folder, actions).Should().Be($"Imported 1 action(s) (0 new, 1 existing) and 1 mapping(s) into {folder}/input_map.tres.");
        System.IO.File.ReadAllBytes(folder + "/Jump.tres").Should().Equal(before);
        Files(folder).Should().Equal("Jump.tres", "input_map.tres");
        AssertContext(folder, "input_map.tres", actions, new() { ["jump"] = "Jump.tres" });
    });

    /// <summary>
    /// A repeat import over suffixed files, in another Input Map order, uses every one of them: no new action file, a
    /// customised file unchanged; only the new context is written.
    /// </summary>
    [Fact]
    public void A_repeat_import_uses_the_suffixed_files_and_creates_no_duplicates() => InFolder(folder =>
    {
        string[] actions = ["move left", "move_left", "Jump", "jump"];
        Import(folder, actions).Should().StartWith("Imported 4 action(s) (4 new, 0 existing)");
        SaveAction(folder + "/move_left_2.tres", "move left", "customised by the user");
        var first = Snapshot(folder);
        string[] reordered = ["jump", "move_left", "Jump", "move left"];

        var status = Import(folder, reordered);

        status.Should().Be($"Imported 4 action(s) (0 new, 4 existing) and 4 mapping(s) into {folder}/input_map_2.tres.");
        foreach (var (name, bytes) in first) System.IO.File.ReadAllBytes(folder + "/" + name).Should().Equal(bytes, name);
        Load<EnhancedInputAction>(folder + "/move_left_2.tres").Description.Should().Be("customised by the user");
        Files(folder).Should().Equal("Jump.tres", "input_map.tres", "input_map_2.tres", "jump_2.tres", "move_left.tres", "move_left_2.tres");
        AssertContext(folder, "input_map_2.tres", reordered,
            new() { ["move left"] = "move_left_2.tres", ["move_left"] = "move_left.tres", ["Jump"] = "Jump.tres", ["jump"] = "jump_2.tres" });
    });

    /// <summary>
    /// An action held by more than one file among its names is not decided by the import: nothing is written, and every
    /// candidate of every such action is named, not only the first conflict.
    /// </summary>
    [Fact]
    public void Actions_in_more_than_one_of_their_files_are_ambiguities_and_nothing_is_written() => InFolder(folder =>
    {
        SaveAction(folder + "/jump.tres", "jump", "one");
        SaveAction(folder + "/jump_3.tres", "jump", "two");
        SaveAction(folder + "/move_left_2.tres", "move left", "one");
        SaveAction(folder + "/move_left_4.tres", "move left", "two");
        SaveAction(folder + "/move_left_7.tres", "move left", "three");
        SaveAction(folder + "/crouch.tres", "crouch", "a fine reuse");
        var before = Snapshot(folder);

        var status = Import(folder, ["move left", "jump", "crouch", "walk"]);

        status.Should().Be($"Nothing was imported into {folder}: the action \"jump\" is in jump.tres and jump_3.tres; "
            + "the action \"move left\" is in move_left_2.tres, move_left_4.tres and move_left_7.tres. Each action is used from one file: "
            + "delete or move the extra files, or rename the action they hold, and import again.");
        AssertUnchanged(before, folder);
    });

    // ------------------------------------------------------------------
    //  A file the editor's cache gives back as nothing
    // ------------------------------------------------------------------

    // The editor's reader, except that for the files named the cache still holds a resource and gives back nothing, as
    // when their C# objects were collected and not yet released. Reads of those files are counted.
    private sealed class CacheNull
    {
        public int Reads;
        public InputMapImportFiles.Reader Reader { get; }

        public CacheNull(params string[] files)
        {
            bool Named(string path) => files.Any(f => path.EndsWith("/" + f, StringComparison.Ordinal));
            Reader = new(
                path => { if (!Named(path)) return ResourceLoader.Load(path); Reads++; return null; },
                path => Named(path) || ResourceLoader.HasCached(path));
        }
    }

    private static string CacheNullStop(string folder, params string[] files) =>
        "Nothing was imported, and no file was written or changed: Godot gave nothing back for "
        + string.Join(", ", files.Select(f => folder + "/" + f)) + ", a file it still holds, so the import cannot tell "
        + "which action it holds. This is a Godot 4.8 resource-lifetime defect, and the editor may close unexpectedly "
        + "soon after it. Save your work, restart the editor, and import again.";

    /// <summary>
    /// An earlier import's file that Godot still holds but gives back as nothing cannot be identified: the import stops
    /// before writing anything, names the file, and does not read it again. Before, it took the file for one that does
    /// not load and created <c>move_left_2.tres</c> beside it.
    /// </summary>
    [Fact]
    public void A_file_the_cache_gives_back_as_nothing_stops_the_import_before_anything_is_written() => InFolder(folder =>
    {
        string[] actions = ["move_left", "jump"];
        Import(folder, actions).Should().StartWith("Imported 2 action(s) (2 new, 0 existing)");
        var before = Snapshot(folder);
        var miss = new CacheNull("move_left.tres");

        Import(folder, actions, reader: miss.Reader).Should().Be(CacheNullStop(folder, "move_left.tres"));
        miss.Reads.Should().Be(1, "the file is read once, and not again");
        AssertUnchanged(before, folder);

        Import(folder, actions).Should().Be($"Imported 2 action(s) (0 new, 2 existing) and 2 mapping(s) into {folder}/input_map_2.tres.",
            "once Godot gives the file back, the import uses it");
    });

    /// <summary>Every file the import needs that comes back as nothing is named, in order, and each is read once.</summary>
    [Fact]
    public void Every_file_the_cache_gives_back_as_nothing_is_named() => InFolder(folder =>
    {
        string[] actions = ["move_left", "jump"];
        Import(folder, actions);
        var before = Snapshot(folder);
        var miss = new CacheNull("move_left.tres", "jump.tres");

        Import(folder, actions, reader: miss.Reader).Should().Be(CacheNullStop(folder, "jump.tres", "move_left.tres"));
        miss.Reads.Should().Be(2);
        AssertUnchanged(before, folder);
    });

    /// <summary>
    /// A damaged file is not in the cache: it is passed over and kept as it is, as before, and the action goes beside it.
    /// </summary>
    [Fact]
    public void A_damaged_file_that_is_not_cached_is_kept_and_the_action_goes_beside_it() => InFolder(folder =>
    {
        System.IO.File.WriteAllText(folder + "/move_left.tres", "not a resource");
        var damaged = System.IO.File.ReadAllBytes(folder + "/move_left.tres");
        ResourceLoader.HasCached(folder + "/move_left.tres").Should().BeFalse();

        Import(folder, ["move_left"]).Should().Be($"Imported 1 action(s) (1 new, 0 existing) and 1 mapping(s) into {folder}/input_map.tres. "
            + "1 file name conflict(s) resolved: \"move_left\" → move_left_2.tres. 1 file(s) at those names kept as they are: move_left.tres (does not load as a resource).");
        System.IO.File.ReadAllBytes(folder + "/move_left.tres").Should().Equal(damaged);
    });

    // A finalizer that holds the finalizer thread until released, so a collected wrapper's own finalizer waits behind it.
    private sealed class FinalizerHold
    {
        public static readonly System.Threading.ManualResetEventSlim Entered = new(), Release = new();
        ~FinalizerHold() { Entered.Set(); Release.Wait(); }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void Make() => _ = new FinalizerHold();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference LoadAndDrop(string path) => new(ResourceLoader.Load(path) as EnhancedInputAction);

    /// <summary>
    /// The race itself, not an injected one: the C# object for an earlier import's action file is collected and its
    /// release held back, so Godot's cache holds the file and gives it back as nothing. The import stops with nothing
    /// written; once the release has run, importing again uses the file. (In this test host the release then runs
    /// cleanly; in the Godot 4.8 editor and game player the load in that window makes it crash.)
    /// </summary>
    [Fact]
    public void A_file_whose_cached_object_was_collected_stops_the_import_and_a_later_import_uses_it() => InFolder(folder =>
    {
        SaveAction(folder + "/move_left.tres", "move_left", "mine");
        var before = Snapshot(folder);
        string path = folder + "/move_left.tres";
        string status;
        var weak = LoadAndDrop(path);
        FinalizerHold.Release.Reset();
        FinalizerHold.Entered.Reset();
        try
        {
            FinalizerHold.Make();
            GC.Collect();
            FinalizerHold.Entered.Wait(10_000).Should().BeTrue("the finalizer thread is held");
            GC.Collect();   // the action's C# object is collected; its release waits behind the hold
            weak.IsAlive.Should().BeFalse();
            ResourceLoader.HasCached(path).Should().BeTrue("the race: the cache still holds the file");
            status = Import(folder, ["move_left"], settle: false);
        }
        finally
        {
            FinalizerHold.Release.Set();
            GC.WaitForPendingFinalizers();
        }
        status.Should().Be(CacheNullStop(folder, "move_left.tres"));
        AssertUnchanged(before, folder);

        Import(folder, ["move_left"]).Should().Be($"Imported 1 action(s) (0 new, 1 existing) and 1 mapping(s) into {folder}/input_map.tres.");
        Files(folder).Should().Equal("input_map.tres", "move_left.tres");
        foreach (var (name, bytes) in before) System.IO.File.ReadAllBytes(folder + "/" + name).Should().Equal(bytes, name);
    });

    // ------------------------------------------------------------------
    //  The mapping context
    // ------------------------------------------------------------------

    /// <summary>
    /// An action named <c>input_map</c> keeps <c>input_map.tres</c>; the context goes to the next free name. A repeat import
    /// uses the action, passes over the first context, and saves its context beside both.
    /// </summary>
    [Fact]
    public void An_action_named_input_map_and_the_context_get_separate_files() => InFolder(folder =>
    {
        string[] actions = ["input_map", "jump"];

        Import(folder, actions).Should().Be($"Imported 2 action(s) (2 new, 0 existing) and 2 mapping(s) into {folder}/input_map_2.tres.");
        AssertContext(folder, "input_map_2.tres", actions, new() { ["input_map"] = "input_map.tres", ["jump"] = "jump.tres" });

        Import(folder, actions).Should().Be($"Imported 2 action(s) (0 new, 2 existing) and 2 mapping(s) into {folder}/input_map_3.tres. "
            + "1 file(s) at those names kept as they are: input_map_2.tres (holds a EnhancedInputMappingContext).");
        Files(folder).Should().Equal("input_map.tres", "input_map_2.tres", "input_map_3.tres", "jump.tres");
        AssertContext(folder, "input_map_3.tres", actions, new() { ["input_map"] = "input_map.tres", ["jump"] = "jump.tres" });
    });

    /// <summary>
    /// An action named <c>input_map</c> meeting an earlier import's context at <c>input_map.tres</c>: the context is kept,
    /// the action goes beside it, and the new context takes a name neither has, under any case.
    /// </summary>
    [Fact]
    public void An_action_named_input_map_never_takes_an_earlier_context() => InFolder(folder =>
    {
        ResourceSaver.Save(EnhancedInputMappingContext.Create("input_map"), folder + "/input_map.tres").Should().Be(Error.Ok);
        System.IO.File.WriteAllText(folder + "/Input_Map_3.tres", "the user's");
        var before = Snapshot(folder);
        string[] actions = ["input_map"];

        Import(folder, actions).Should().Be($"Imported 1 action(s) (1 new, 0 existing) and 1 mapping(s) into {folder}/input_map_4.tres. "
            + "1 file name conflict(s) resolved: \"input_map\" → input_map_2.tres. 2 file(s) at those names kept as they are: "
            + "Input_Map_3.tres (does not load as a resource); input_map.tres (holds a EnhancedInputMappingContext).");
        foreach (var (name, bytes) in before) System.IO.File.ReadAllBytes(folder + "/" + name).Should().Equal(bytes, name);
        AssertContext(folder, "input_map_4.tres", actions, new() { ["input_map"] = "input_map_2.tres" });
    });

    /// <summary>The dock passes a Godot path (<c>res://</c>); a <c>user://</c> folder that does not exist yet goes the same way.</summary>
    [Fact]
    public void An_import_into_a_godot_path_makes_the_folder_and_plans_it_the_same_way()
    {
        string dir = $"user://gei-inputmap-import-{Guid.NewGuid():N}/nested";
        string disk = ProjectSettings.GlobalizePath(dir);
        try
        {
            Import(dir, ["jump"]).Should().Be($"Imported 1 action(s) (1 new, 0 existing) and 1 mapping(s) into {dir}/input_map.tres.");
            Import(dir, ["Jump", "jump"]).Should().Be($"Imported 2 action(s) (1 new, 1 existing) and 2 mapping(s) into {dir}/input_map_2.tres. "
                + "1 file name conflict(s) resolved: \"Jump\" → Jump_2.tres.");
            Files(disk).Should().Equal("Jump_2.tres", "input_map.tres", "input_map_2.tres", "jump.tres");
        }
        finally { System.IO.Directory.Delete(System.IO.Path.GetDirectoryName(disk)!, recursive: true); }
    }

    // ------------------------------------------------------------------
    //  Failures part way, and the retry
    // ------------------------------------------------------------------

    /// <summary>
    /// The disk fills while the third new action is saved. The import stops there and says so: the files it created are
    /// kept and named, the existing action it used and the user's other files are unchanged, the failed file is not left
    /// behind, and neither the rest nor the mapping context is saved. Importing again, with room, uses the files the
    /// first run created and creates only the rest: no duplicates, and the context maps every action.
    /// </summary>
    [Fact]
    public void A_full_disk_part_way_names_what_was_kept_and_a_retry_finishes_without_duplicates() => InFolder(folder =>
    {
        SaveAction(folder + "/keep.tres", "keep", "the user's");
        System.IO.File.WriteAllText(folder + "/notes.txt", "the user's");
        var before = Snapshot(folder);
        string[] actions = ["keep", "a", "b", "c", "d"];

        var status = Import(folder, actions, FullDiskAt("c.tres"));

        status.Should().Be($"Could not save {folder}/c.tres: the file on disk did not match the resource after saving (FileCorrupt). See the editor Output for details. "
            + $"The import stopped there. Created and kept: {folder}/a.tres, {folder}/b.tres; 1 existing action file(s) used as they were. "
            + "Not saved: 2 action(s) and the mapping context. No file that was there before was changed or removed; importing again uses the files created.");
        Files(folder).Should().Equal("a.tres", "b.tres", "keep.tres", "notes.txt");
        foreach (var (name, bytes) in before) System.IO.File.ReadAllBytes(folder + "/" + name).Should().Equal(bytes, name);
        var kept = Snapshot(folder);

        Import(folder, actions).Should().Be($"Imported 5 action(s) (2 new, 3 existing) and 5 mapping(s) into {folder}/input_map.tres.");
        Files(folder).Should().Equal("a.tres", "b.tres", "c.tres", "d.tres", "input_map.tres", "keep.tres", "notes.txt");
        foreach (var (name, bytes) in kept) System.IO.File.ReadAllBytes(folder + "/" + name).Should().Equal(bytes, name);
        AssertContext(folder, "input_map.tres", actions, actions.ToDictionary(a => a, a => a + ".tres"));
    });

    /// <summary>A failure with suffixed names: the retry finds the suffixed files the first run created, and adds no more.</summary>
    [Fact]
    public void A_retry_after_a_failure_reuses_the_suffixed_files_created() => InFolder(folder =>
    {
        string[] actions = ["move left", "move_left", "move-left", "zzz"];
        Import(folder, actions, FullDiskAt("zzz.tres")).Should().Contain(
            $"Created and kept: {folder}/move_left_2.tres, {folder}/move_left.tres, {folder}/move-left.tres. Not saved: 1 action(s) and the mapping context.");

        Import(folder, actions).Should().Be($"Imported 4 action(s) (1 new, 3 existing) and 4 mapping(s) into {folder}/input_map.tres.");
        Files(folder).Should().Equal("input_map.tres", "move-left.tres", "move_left.tres", "move_left_2.tres", "zzz.tres");
        AssertContext(folder, "input_map.tres", actions, new() { ["move left"] = "move_left_2.tres", ["move_left"] = "move_left.tres", ["move-left"] = "move-left.tres", ["zzz"] = "zzz.tres" });
    });

    /// <summary>The disk is full from the first file: nothing was created, and the report says so.</summary>
    [Fact]
    public void A_full_disk_at_the_first_file_says_no_file_was_created() => InFolder(folder =>
    {
        var status = Import(folder, ["a", "b"], FullDiskAt("a.tres"));

        status.Should().StartWith($"Could not save {folder}/a.tres:").And.Contain("The import stopped there. No file was created. Not saved: 2 action(s) and the mapping context.");
        Files(folder).Should().BeEmpty();
    });

    /// <summary>Every action is saved and the context is not: the actions are kept and named, the context is not left; a retry saves it.</summary>
    [Fact]
    public void A_full_disk_at_the_mapping_context_names_the_actions_created_and_kept() => InFolder(folder =>
    {
        string[] actions = ["a", "b"];
        var status = Import(folder, actions, FullDiskAt("input_map.tres"));

        status.Should().StartWith($"Could not save {folder}/input_map.tres:")
            .And.Contain($"Created and kept: {folder}/a.tres, {folder}/b.tres. Not saved: the mapping context.");
        Files(folder).Should().Equal("a.tres", "b.tres");

        Import(folder, actions).Should().Be($"Imported 2 action(s) (0 new, 2 existing) and 2 mapping(s) into {folder}/input_map.tres.");
        AssertContext(folder, "input_map.tres", actions, new() { ["a"] = "a.tres", ["b"] = "b.tres" });
    });

    /// <summary>
    /// A file that appears at a planned name after the plan (another program, a version-control update) is not written
    /// over: the import stops before that file, keeps what it created, and says so.
    /// </summary>
    [Fact]
    public void A_file_that_appears_during_the_import_is_not_overwritten() => InFolder(folder =>
    {
        Func<Resource, string, Error> save = (resource, path) =>
        {
            if (path.EndsWith("/a.tres", StringComparison.Ordinal)) System.IO.File.WriteAllText(folder + "/b.tres", "arrived meanwhile");
            return SafeResourceSave.Save(resource, path);
        };

        var status = Import(folder, ["a", "b"], save);

        status.Should().StartWith($"{folder}/b.tres appeared during the import and was left as it is. The import stopped there. Created and kept: {folder}/a.tres.");
        System.IO.File.ReadAllText(folder + "/b.tres").Should().Be("arrived meanwhile");
        Files(folder).Should().Equal("a.tres", "b.tres");
    });

    /// <summary>
    /// The editor still holds another resource for a new file's path (its file was deleted, the resource is cached). The
    /// mappings cannot point at the new file, so the import stops there and names what it created, instead of throwing
    /// part way through (an invalid cast) with the files it wrote unreported.
    /// </summary>
    [Fact]
    public void A_path_the_editor_holds_another_resource_for_stops_the_import_with_a_report() => InFolder(folder =>
    {
        var stale = new Curve();
        stale.TakeOverPath(folder + "/a.tres");

        var status = Import(folder, ["a", "b"]);

        status.Should().Be($"{folder}/a.tres was saved, but the editor holds another resource for that path. The import stopped there. "
            + $"Created and kept: {folder}/a.tres. Not saved: 1 action(s) and the mapping context. No file that was there before was changed or removed; importing again uses the files created.");
        Files(folder).Should().Equal("a.tres");
        GC.KeepAlive(stale);
    });
}

/// <summary>
/// <c>InputMapImportFiles.Make</c>, the import's plan before it writes, given a folder's names as a case-sensitive file
/// system (Linux) or a case-insensitive one (Windows, macOS) shows them. Run on any machine, these cover both kinds: the
/// same Godot actions and files give the same plan on both, in any order of the actions.
/// </summary>
[Collection("Godot")]
public sealed class InputMapImportFilesTests
{
    private static EnhancedInputAction Action(string name) => EnhancedInputAction.Create(name, ActionValueKind.Digital);

    // A folder as a case-sensitive file system answers: only the exact spelling is found.
    private static Func<string, InputMapImportFiles.Found?> CaseSensitive(Dictionary<string, Resource> files)
        => name => files.TryGetValue(name, out var r) ? new InputMapImportFiles.Found(false, r) : null;

    // As a case-insensitive one answers: any spelling finds the one file.
    private static Func<string, InputMapImportFiles.Found?> CaseInsensitive(Dictionary<string, Resource> files)
        => name => files.FirstOrDefault(f => string.Equals(f.Key, name, StringComparison.OrdinalIgnoreCase)) is { Key: not null } f
            ? new InputMapImportFiles.Found(false, f.Value) : null;

    private static InputMapImportFiles.Plan[] OnBoth(string[] actions, Dictionary<string, Resource> files)
        => [InputMapImportFiles.Make(actions, files.Keys, CaseSensitive(files)), InputMapImportFiles.Make(actions, files.Keys, CaseInsensitive(files))];

    private static Dictionary<string, string> Assigned(string[] actions, InputMapImportFiles.Plan plan)
        => Enumerable.Range(0, actions.Length).ToDictionary(i => actions[i], i => plan.Files[i]);

    [Fact]
    public void File_names_are_safe_and_names_that_differ_only_by_case_or_unicode_form_are_one_file()
    {
        InputMapImportFiles.Key("Jump.tres").Should().Be(InputMapImportFiles.Key("jump.tres"));
        InputMapImportFiles.Key("caf\u00e9.tres").Should().Be(InputMapImportFiles.Key("cafe\u0301.tres"), "macOS stores both spellings of é as one name");
        InputMapImportFiles.Key("move_left.tres").Should().NotBe(InputMapImportFiles.Key("move-left.tres"));
        InputMapImportFiles.FileNameFor("move left").Should().Be("move_left");
        InputMapImportFiles.FileNameFor("move.left/right:up").Should().Be("move_left_right_up");
        InputMapImportFiles.FileNameFor("").Should().Be("action");
        InputMapImportFiles.FileNameFor("cafe\u0301").Should().Be("cafe_", "a combining mark is not a letter");
        InputMapImportFiles.FileNameFor("\U0001F600").Should().Be("__", "no surrogate pair is split or kept");
        foreach (var reserved in new[] { "CON", "con", "Prn", "aux", "NUL", "COM1", "com9", "LPT1", "lpt0", "COM0" })
            InputMapImportFiles.FileNameFor(reserved).Should().Be(reserved + "_");
        foreach (var fine in new[] { "CONSOLE", "COM10", "NULL", "auxiliary", "con_" })
            InputMapImportFiles.FileNameFor(fine).Should().Be(fine);
        InputMapImportFiles.FileNameFor(new string('\u00e9', 100)).Should().Be(new string('\u00e9', InputMapImportFiles.MaxBaseBytes / 2), "cut by UTF-8 bytes");
        InputMapImportFiles.Candidate("jump", 1).Should().Be("jump.tres");
        InputMapImportFiles.Candidate("jump", 3).Should().Be("jump_3.tres");
    }

    /// <summary>A file cached but loaded as nothing is never used and is named, so the plan is not to be written.</summary>
    [Fact]
    public void A_file_not_identified_is_never_used_and_is_named()
    {
        var found = new Dictionary<string, InputMapImportFiles.Found>
        {
            ["jump.tres"] = new(false, Action("jump")),
            ["move_left.tres"] = new(false, null, Unidentified: true),
        };
        string[] actions = ["move_left", "jump"];
        var plan = InputMapImportFiles.Make(actions, found.Keys, name => found.TryGetValue(name, out var f) ? f : null);

        plan.Unidentified.Should().Equal("move_left.tres");
        plan.Reused[0].Should().BeNull("a file not identified is never used");
        plan.Reused[1].Should().BeSameAs(found["jump.tres"].Resource);
    }

    [Fact]
    public void Actions_whose_names_make_one_file_name_get_suffixes_on_both_kinds_of_file_system()
    {
        string[] actions = ["Jump", "jump", "move left", "move_left", "move-left"];
        foreach (var plan in OnBoth(actions, new()))
        {
            plan.Ambiguities.Should().BeEmpty();
            Assigned(actions, plan).Should().Equal(new Dictionary<string, string>
            {
                ["Jump"] = "Jump.tres", ["jump"] = "jump_2.tres", ["move left"] = "move_left_2.tres", ["move_left"] = "move_left.tres", ["move-left"] = "move-left.tres",
            });
            plan.Resolved.Should().Equal(("jump", "jump_2.tres"), ("move left", "move_left_2.tres"));
            plan.Reused.Should().OnlyContain(r => r == null);
            plan.ContextFile.Should().Be("input_map.tres");
        }
    }

    /// <summary>Every order of the same actions and files gives the same plan.</summary>
    [Fact]
    public void The_plan_does_not_depend_on_the_order_of_the_actions()
    {
        string[] actions = ["move left", "move_left", "move_left_2", "Jump", "jump", "input_map", "walk"];
        var files = new Dictionary<string, Resource> { ["move_left.tres"] = Action("walk"), ["jump_2.tres"] = Action("jump"), ["input_map.tres"] = null };
        Dictionary<string, string> first = null;
        var random = new System.Random(1234);
        for (int round = 0; round < 50; round++)
        {
            var order = actions.OrderBy(_ => random.Next()).ToArray();
            foreach (var plan in OnBoth(order, files))
            {
                var assigned = Assigned(order, plan);
                first ??= assigned;
                assigned.Should().Equal(first, string.Join(", ", order));
                plan.ContextFile.Should().Be("input_map_3.tres");
                plan.Preserved.Should().Equal("input_map.tres (does not load as a resource)", "move_left.tres (holds the action \"walk\")");
            }
        }
        first.Should().Equal(new Dictionary<string, string>
        {
            ["Jump"] = "Jump.tres", ["jump"] = "jump_2.tres", ["input_map"] = "input_map_2.tres", ["walk"] = "walk.tres",
            ["move_left_2"] = "move_left_2.tres", ["move_left"] = "move_left_3.tres", ["move left"] = "move_left_4.tres",
        });
    }

    /// <summary>
    /// Candidates of different actions overlap (<c>move_left_2</c> is a candidate of <c>move_left</c>): exact names keep
    /// them straight. Here <c>move_left_2.tres</c> holds <c>move_left</c> from an earlier import (its first name was taken).
    /// </summary>
    [Fact]
    public void Overlapping_candidates_are_kept_straight_by_exact_names()
    {
        var earlier = Action("move_left");
        string[] actions = ["move_left", "move_left_2"];
        foreach (var plan in OnBoth(actions, new() { ["move_left.tres"] = Action("walk"), ["move_left_2.tres"] = earlier }))
        {
            plan.Reused.Should().Equal(earlier, null);
            Assigned(actions, plan).Should().Equal(new Dictionary<string, string> { ["move_left"] = "move_left_2.tres", ["move_left_2"] = "move_left_2_2.tres" });
            plan.Resolved.Should().Equal(("move_left_2", "move_left_2_2.tres"));
        }
    }

    [Fact]
    public void A_file_under_another_case_is_found_on_both_kinds_of_file_system()
    {
        var upper = Action("Jump");
        foreach (var plan in OnBoth(["jump"], new() { ["Jump.tres"] = upper }))
        {
            plan.Reused.Should().Equal((EnhancedInputAction)null);
            plan.Files.Should().Equal("jump_2.tres");
            plan.Preserved.Should().Equal("Jump.tres (holds the action \"Jump\")");
        }

        var lower = Action("jump");
        foreach (var plan in OnBoth(["jump"], new() { ["Jump.tres"] = lower }))
        {
            plan.Reused.Should().Equal(lower);
            plan.Files.Should().Equal("Jump.tres");
        }
    }

    /// <summary>
    /// Only a case-sensitive file system can hold <c>Jump.tres</c> and <c>jump.tres</c> both. When both hold the action,
    /// that is an ambiguity; when only one does, that one is used.
    /// </summary>
    [Fact]
    public void Two_case_variant_files_on_a_case_sensitive_file_system()
    {
        var both = new Dictionary<string, Resource> { ["Jump.tres"] = Action("jump"), ["jump.tres"] = Action("jump") };
        var plan = InputMapImportFiles.Make(["jump"], both.Keys, CaseSensitive(both));
        plan.Ambiguities.Should().Equal("the action \"jump\" is in Jump.tres and jump.tres");

        var lower = Action("jump");
        var one = new Dictionary<string, Resource> { ["Jump.tres"] = Action("Jump"), ["jump.tres"] = lower };
        plan = InputMapImportFiles.Make(["jump"], one.Keys, CaseSensitive(one));
        plan.Ambiguities.Should().BeEmpty();
        plan.Reused.Should().Equal(lower);
    }

    /// <summary>Every candidate of every ambiguous action is named, in a fixed order, whatever the order of the actions.</summary>
    [Fact]
    public void Every_candidate_of_every_ambiguous_action_is_named()
    {
        var files = new Dictionary<string, Resource>
        {
            ["jump.tres"] = Action("jump"), ["jump_3.tres"] = Action("jump"), ["jump_03.tres"] = Action("jump"),
            ["Fire.tres"] = Action("fire"), ["fire_2.tres"] = Action("fire"), ["fire_9.tres"] = Action("fire"), ["crouch.tres"] = Action("crouch"),
        };
        foreach (var actions in new[] { new[] { "jump", "fire", "crouch" }, new[] { "crouch", "fire", "jump" } })
            foreach (var plan in OnBoth(actions, files))
                plan.Ambiguities.Should().Equal(
                    "the action \"fire\" is in Fire.tres, fire_2.tres and fire_9.tres",
                    "the action \"jump\" is in jump.tres and jump_3.tres");   // jump_03 is not a name the import gives
    }

    /// <summary>A file the folder listing does not show (hidden) is still found at its exact path, and passed over.</summary>
    [Fact]
    public void A_file_missing_from_the_listing_is_still_found()
    {
        var hidden = new Dictionary<string, Resource> { ["jump.tres"] = null };
        var plan = InputMapImportFiles.Make(["jump"], [], CaseSensitive(hidden));
        plan.Files.Should().Equal("jump_2.tres");
        plan.Preserved.Should().Equal("jump.tres (does not load as a resource)");
    }

    /// <summary>A name in the folder listing is taken whatever it is: one that no longer answers (deleted, unreadable) is passed over too.</summary>
    [Fact]
    public void A_listed_name_that_cannot_be_read_is_passed_over()
    {
        var plan = InputMapImportFiles.Make(["jump"], ["jump.tres"], _ => null);
        plan.Files.Should().Equal("jump_2.tres");
        plan.Preserved.Should().Equal("jump.tres (could not be read)");
    }

    /// <summary>A name in the folder spelled in another Unicode form (macOS's HFS+ lists <c>é</c> decomposed) is the same file.</summary>
    [Fact]
    public void A_file_listed_in_another_unicode_form_is_found()
    {
        var cafe = Action("caf\u00e9");
        var files = new Dictionary<string, Resource> { ["cafe\u0301.tres"] = cafe };
        var plan = InputMapImportFiles.Make(["caf\u00e9"], files.Keys, CaseSensitive(files));
        plan.Reused.Should().Equal(cafe);
        plan.Files.Should().Equal("cafe\u0301.tres");
    }

    [Fact]
    public void The_context_file_skips_action_files_and_names_in_the_folder_under_any_case()
    {
        var jump = Action("jump");
        foreach (var plan in OnBoth(["input_map", "jump"], new() { ["INPUT_MAP_2.tres"] = null, ["jump.tres"] = jump }))
        {
            plan.Ambiguities.Should().BeEmpty();
            plan.Files.Should().Equal("input_map.tres", "jump.tres");
            plan.Reused.Should().Equal(null, jump);
            plan.ContextFile.Should().Be("input_map_3.tres");
            plan.Preserved.Should().Equal("INPUT_MAP_2.tres (does not load as a resource)");
        }
    }
}
