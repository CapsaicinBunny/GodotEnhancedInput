using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>
/// #120: the editor dock saves Godot resources through <c>SafeResourceSave</c>, which never loses the file that was
/// there. In the editor, on a full disk, <c>ResourceSaver.Save</c> left an action <c>.tres</c> empty while reporting
/// success, and the context that referenced it then failed to load. These tests give the save step the ways a full disk
/// fails it (an empty or cut file reported as success, an error part way, a throw) and check that the previous file
/// comes back byte for byte, uid header included, that the failure is reported, and that nothing is left beside it.
/// A real full disk, through the dock in the editor, is the #120 procedure.
/// </summary>
[Collection("Godot")]
public sealed class EditorResourceSaveTests
{
    public static TheoryData<string> Formats() => new() { ".tres", ".res" };

    private static void InFolder(Action<string> test)
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gei-resource-save-{System.Environment.ProcessId}-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(folder);
        try { test(folder); }
        finally
        {
            TextFiles.Faults.Reset();
            System.IO.Directory.Delete(folder, recursive: true);
        }
    }

    private static string[] Files(string folder)
        => System.IO.Directory.GetFileSystemEntries(folder).Select(System.IO.Path.GetFileName).Order(StringComparer.Ordinal).ToArray()!;

    private static EnhancedInputAction Action(string description)
    {
        var action = EnhancedInputAction.Create("saved_action", ActionValueKind.Digital);
        action.Description = description;
        return action;
    }

    // A valid resource on disk, as Godot's saver wrote it; returns its bytes.
    private static byte[] SaveValid(string path, string description)
    {
        Assert.Equal(Error.Ok, ResourceSaver.Save(Action(description), path));
        return System.IO.File.ReadAllBytes(path);
    }

    private static string DescriptionOnDisk(string path)
        => (ResourceLoader.Load(path, string.Empty, ResourceLoader.CacheMode.Ignore) as EnhancedInputAction)?.Description;

    private static void AssertKept(string folder, string path, byte[] before, string description)
    {
        Assert.Equal(before, System.IO.File.ReadAllBytes(path));
        Assert.Equal(description, DescriptionOnDisk(path));
        Assert.Equal(new[] { System.IO.Path.GetFileName(path) }, Files(folder));
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void A_save_that_empties_the_file_and_reports_success_puts_the_previous_file_back(string format) => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action" + format);
        var before = SaveValid(path, "old");

        var error = SafeResourceSave.Save(Action("new and longer"), path, () =>
        {
            System.IO.File.WriteAllBytes(path, []);   // what the full disk did in the editor
            return Error.Ok;
        });

        Assert.Equal(Error.FileCorrupt, error);
        AssertKept(folder, path, before, "old");
    });

    [Theory]
    [MemberData(nameof(Formats))]
    public void A_save_cut_part_way_that_returns_an_error_puts_the_previous_file_back(string format) => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action" + format);
        var before = SaveValid(path, "old");

        var error = SafeResourceSave.Save(Action("new and longer"), path, () =>
        {
            System.IO.File.WriteAllBytes(path, before[..(before.Length / 2)]);
            return Error.FileCantWrite;
        });

        Assert.Equal(Error.FileCantWrite, error);
        AssertKept(folder, path, before, "old");
    });

    [Theory]
    [MemberData(nameof(Formats))]
    public void A_save_cut_part_way_that_reports_success_puts_the_previous_file_back(string format) => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action" + format);
        var before = SaveValid(path, "old");

        var error = SafeResourceSave.Save(Action("new and longer"), path, () =>
        {
            System.IO.File.WriteAllBytes(path, before[..(before.Length / 2)]);
            return Error.Ok;
        });

        Assert.Equal(Error.FileCorrupt, error);
        AssertKept(folder, path, before, "old");
    });

    [Theory]
    [MemberData(nameof(Formats))]
    public void A_save_without_room_for_the_copy_does_not_run_and_changes_nothing(string format) => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action" + format);
        var before = SaveValid(path, "old");
        bool ran = false;

        TextFiles.Faults.NewFileWriteLimit = 0;   // the copy cannot be written: a full disk
        var error = SafeResourceSave.Save(Action("new"), path, () => { ran = true; return Error.Ok; });
        TextFiles.Faults.Reset();

        Assert.NotEqual(Error.Ok, error);
        Assert.False(ran);
        AssertKept(folder, path, before, "old");
    });

    [Theory]
    [MemberData(nameof(Formats))]
    public void A_save_step_that_throws_puts_the_previous_file_back_and_the_exception_through(string format) => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action" + format);
        var before = SaveValid(path, "old");

        Assert.Throws<InvalidOperationException>(() => SafeResourceSave.Save(Action("new"), path, () =>
        {
            System.IO.File.WriteAllBytes(path, []);
            throw new InvalidOperationException("save step");
        }));

        AssertKept(folder, path, before, "old");
    });

    [Theory]
    [MemberData(nameof(Formats))]
    public void A_failed_save_into_a_new_file_leaves_no_file(string format) => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action" + format);

        var cut = SafeResourceSave.Save(Action("new"), path, () =>
        {
            System.IO.File.WriteAllBytes(path, [1, 2, 3]);
            return Error.Ok;
        });
        var failed = SafeResourceSave.Save(Action("new"), path, () =>
        {
            System.IO.File.WriteAllBytes(path, [1, 2, 3]);
            return Error.FileCantWrite;
        });

        Assert.Equal(Error.FileCorrupt, cut);
        Assert.Equal(Error.FileCantWrite, failed);
        Assert.Empty(Files(folder));
    });

    [Fact]
    public void A_blocked_restore_reports_the_backup_and_keeps_its_bytes() => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action.tres");
        var before = SaveValid(path, "old");
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            var error = SafeResourceSave.Save(Action("new"), path, () =>
            {
                System.IO.File.Delete(path);
                System.IO.Directory.CreateDirectory(path);
                return Error.FileCantWrite;
            });

            Assert.Equal(Error.FileCantWrite, error);
            string backup = Assert.Single(System.IO.Directory.GetFiles(folder, "*.gei-save-backup"));
            Assert.Equal(before, System.IO.File.ReadAllBytes(backup));
            Assert.Contains(log.Entries, e => e.OnMainThread && e.Message.Contains(
                $"its previous content is in {backup}", StringComparison.Ordinal));
        }
        finally { OS.RemoveLogger(log); }
    });

    [Theory]
    [MemberData(nameof(Formats))]
    public void A_save_that_works_replaces_the_file_and_leaves_no_copy(string format) => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action" + format);
        SaveValid(path, "old");

        Assert.Equal(Error.Ok, SafeResourceSave.Save(Action("new and longer"), path));

        Assert.Equal("new and longer", DescriptionOnDisk(path));
        Assert.Equal(new[] { System.IO.Path.GetFileName(path) }, Files(folder));
    });

    [Theory]
    [MemberData(nameof(Formats))]
    public void A_new_file_that_saves_is_written_and_nothing_else(string format) => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action" + format);

        Assert.Equal(Error.Ok, SafeResourceSave.Save(Action("first"), path));

        Assert.Equal("first", DescriptionOnDisk(path));
        Assert.Equal(new[] { System.IO.Path.GetFileName(path) }, Files(folder));
    });

    [Fact]
    public void A_file_that_loads_as_another_type_is_not_taken_for_the_save() => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action.tres");
        var before = SaveValid(path, "old");
        var context = EnhancedInputMappingContext.Create("other");

        var error = SafeResourceSave.Save(Action("new"), path, () => ResourceSaver.Save(context, path));

        Assert.Equal(Error.FileCorrupt, error);
        AssertKept(folder, path, before, "old");
    });

    /// <summary>
    /// A failed save is also an editor error naming the file (the dock's status line can be overwritten by the operation
    /// that saved); a save that works reports nothing.
    /// </summary>
    [Fact]
    public void A_failed_save_is_reported_as_an_editor_error_and_one_that_works_is_not() => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action.tres");
        SaveValid(path, "old");
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            Assert.Equal(Error.Ok, SafeResourceSave.Save(Action("works"), path));
            Assert.DoesNotContain(log.Entries, e => e.OnMainThread && e.Message.Contains("Could not save", StringComparison.Ordinal));

            SafeResourceSave.Save(Action("fails"), path, () => Error.FileCantWrite);
            Assert.Contains(log.Entries, e => e.OnMainThread && e.Message.Contains($"Could not save {path}: FileCantWrite", StringComparison.Ordinal));
        }
        finally { OS.RemoveLogger(log); }
    });

    /// <summary>
    /// The check never refuses a save that worked: every committed resource fixture (every saved type and format) and
    /// every resource the demo and the samples ship, as the dock would save them, saves and passes the check, in text
    /// and in binary.
    /// </summary>
    [Fact]
    public void Every_shipped_and_fixture_resource_saves_and_passes_the_check() => InFolder(folder =>
    {
        string root = Compatibility.ReleasedCompatibilityTests.Root;
        var files = new[]
            {
                System.IO.Path.Combine(Compatibility.ReleasedCompatibilityTests.FixturesFolder, "current-format", "resources"),
                System.IO.Path.Combine(root, "addons", "godot_enhanced_input_demo"),
                System.IO.Path.Combine(root, "samples"),
            }
            .SelectMany(dir => System.IO.Directory.GetFiles(dir, "*.tres", System.IO.SearchOption.AllDirectories))
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.True(files.Count > 100, $"only {files.Count} resources found");
        var problems = new List<string>();
        int n = 0;
        foreach (var file in files)
        {
            var resource = ResourceLoader.Load(file, string.Empty, ResourceLoader.CacheMode.IgnoreDeep);
            if (resource == null) { problems.Add($"{file}: did not load"); continue; }
            foreach (var format in new[] { ".tres", ".res" })
            {
                string path = System.IO.Path.Combine(folder, $"r{n++}{format}");
                var error = SafeResourceSave.Save(resource, path);
                if (error != Error.Ok) problems.Add($"{System.IO.Path.GetRelativePath(root, file)} as {format}: {error}");
            }
        }
        Assert.Empty(problems);
        Assert.Equal(files.Count * 2, Files(folder).Length);   // one file each, no copy left
    });

    [Fact]
    public void A_blank_path_or_no_resource_is_refused_and_writes_nothing() => InFolder(folder =>
    {
        bool ran = false;
        Assert.Equal(Error.InvalidParameter, SafeResourceSave.Save(Action("x"), " ", () => { ran = true; return Error.Ok; }));
        Assert.Equal(Error.InvalidParameter, SafeResourceSave.Save(null, System.IO.Path.Combine(folder, "a.tres"), () => { ran = true; return Error.Ok; }));
        Assert.False(ran);
        Assert.Empty(Files(folder));
    });
}
