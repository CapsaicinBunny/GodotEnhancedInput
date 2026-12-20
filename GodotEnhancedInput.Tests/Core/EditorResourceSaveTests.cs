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
            SafeResourceSave.Faults.Reset();
            foreach (var file in System.IO.Directory.GetFiles(folder)) System.IO.File.SetAttributes(file, System.IO.FileAttributes.Normal);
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

    // The errors and warnings a save reports, with the log registered only around it.
    private static (Error Error, List<string> Messages) Logged(Func<Error> run)
    {
        var log = new EngineErrorLog();
        OS.AddLogger(log);
        try
        {
            var error = run();
            return (error, log.Entries.Where(e => e.OnMainThread).Select(e => e.Message).ToList());
        }
        finally { OS.RemoveLogger(log); }
    }

    private static string[] Backups(string folder) => System.IO.Directory.GetFiles(folder, "*.gei-save-backup");

    private static void AssertSays(List<string> messages, string text)
        => Assert.Contains(messages, m => m.Contains(text, StringComparison.Ordinal));

    private static void AssertNeverSays(List<string> messages, string text)
        => Assert.DoesNotContain(messages, m => m.Contains(text, StringComparison.Ordinal));

    // #173: what the Windows editor's safe save did to a locked or read-only file. Godot's saver reported success, but
    // its rename could not replace the file, so the file keeps its old bytes and the check finds the new resource missing.
    private static Error SaverThatCouldNotReplaceTheFile() => Error.Ok;

    /// <summary>
    /// #173: the save failed and the copy cannot be renamed back (on Windows, the lock or read-only attribute that
    /// refused the save refuses the rename too), but the file still holds its original bytes. It is reported unchanged,
    /// not as a file to recover, and the redundant copy is removed. The error code is unchanged.
    /// </summary>
    [Theory]
    [MemberData(nameof(Formats))]
    public void A_failed_save_that_left_the_file_unchanged_says_so_and_removes_the_copy(string format) => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action" + format);
        var before = SaveValid(path, "old");
        SafeResourceSave.Faults.RestoreFails = true;

        var (error, messages) = Logged(() => SafeResourceSave.Save(Action("new"), path, SaverThatCouldNotReplaceTheFile));

        Assert.Equal(Error.FileCorrupt, error);
        AssertKept(folder, path, before, "old");
        AssertSays(messages, $"Could not save {path}: the file on disk did not match the resource after saving (FileCorrupt).");
        AssertSays(messages, "The file was left unchanged; the resource as the editor holds it is not saved.");
        AssertNeverSays(messages, "could not be put back");
    });

    /// <summary>#173: the copy cannot be renamed back and the file differs from the original: the copy is kept and named.</summary>
    [Theory]
    [MemberData(nameof(Formats))]
    public void A_failed_save_that_changed_the_file_keeps_the_copy_when_it_cannot_go_back(string format) => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action" + format);
        var before = SaveValid(path, "old");
        SafeResourceSave.Faults.RestoreFails = true;

        var (error, messages) = Logged(() => SafeResourceSave.Save(Action("new and longer"), path, () =>
        {
            System.IO.File.WriteAllBytes(path, before[..(before.Length / 2)]);
            return Error.FileCantWrite;
        }));

        Assert.Equal(Error.FileCantWrite, error);
        string backup = Assert.Single(Backups(folder));
        Assert.Equal(before, System.IO.File.ReadAllBytes(backup));
        AssertSays(messages, $"{path} could not be put back after a failed save; its previous content is in {backup}.");
        AssertSays(messages, "The resource as the editor holds it is not saved.");
        AssertNeverSays(messages, "left unchanged");
    });

    /// <summary>
    /// #173: the copy cannot be renamed back and the file cannot be read to compare: nothing proves it unchanged, so the
    /// copy is kept and named, even though the save did not touch the file.
    /// </summary>
    [Fact]
    public void A_failed_save_whose_file_cannot_be_read_again_keeps_the_copy() => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action.tres");
        var before = SaveValid(path, "old");
        SafeResourceSave.Faults.RestoreFails = true;
        SafeResourceSave.Faults.RecheckFails = true;

        var (error, messages) = Logged(() => SafeResourceSave.Save(Action("new"), path, SaverThatCouldNotReplaceTheFile));

        Assert.Equal(Error.FileCorrupt, error);
        Assert.Equal(before, System.IO.File.ReadAllBytes(path));
        string backup = Assert.Single(Backups(folder));
        Assert.Equal(before, System.IO.File.ReadAllBytes(backup));
        AssertSays(messages, $"its previous content is in {backup}");
        AssertNeverSays(messages, "left unchanged");
    });

    /// <summary>#173: the file is verified unchanged but the copy cannot be removed: it is kept and named, and the file is still reported unchanged.</summary>
    [Fact]
    public void A_failed_save_that_left_the_file_unchanged_names_a_copy_it_cannot_remove() => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action.tres");
        var before = SaveValid(path, "old");
        SafeResourceSave.Faults.RestoreFails = true;
        SafeResourceSave.Faults.BackupRemoveFails = true;

        var (error, messages) = Logged(() => SafeResourceSave.Save(Action("new"), path, SaverThatCouldNotReplaceTheFile));

        Assert.Equal(Error.FileCorrupt, error);
        Assert.Equal(before, System.IO.File.ReadAllBytes(path));
        string backup = Assert.Single(Backups(folder));
        Assert.Equal(before, System.IO.File.ReadAllBytes(backup));
        AssertSays(messages, "The file was left unchanged; the resource as the editor holds it is not saved.");
        AssertSays(messages, $"The copy made before saving, {backup}, could not be removed; it holds the same content and can be deleted.");
        AssertNeverSays(messages, "could not be put back");
    });

    /// <summary>A save that worked but whose copy cannot be removed reports the copy (a warning) instead of leaving it silently.</summary>
    [Fact]
    public void A_save_that_works_names_a_copy_it_cannot_remove() => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action.tres");
        var before = SaveValid(path, "old");
        SafeResourceSave.Faults.BackupRemoveFails = true;

        var (error, messages) = Logged(() => SafeResourceSave.Save(Action("new"), path));

        Assert.Equal(Error.Ok, error);
        Assert.Equal("new", DescriptionOnDisk(path));
        string backup = Assert.Single(Backups(folder));
        Assert.Equal(before, System.IO.File.ReadAllBytes(backup));
        AssertSays(messages, $"Saved {path}, but its backup {backup} could not be removed");
        AssertNeverSays(messages, "Could not save");
    });

    /// <summary>A save put back by renaming the copy says the file is as it was and that the editor's resource is not saved.</summary>
    [Fact]
    public void A_failed_save_that_is_put_back_says_the_change_is_not_saved() => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action.tres");
        var before = SaveValid(path, "old");

        var (error, messages) = Logged(() => SafeResourceSave.Save(Action("new"), path, () =>
        {
            System.IO.File.WriteAllBytes(path, []);
            return Error.Ok;
        }));

        Assert.Equal(Error.FileCorrupt, error);
        AssertKept(folder, path, before, "old");
        AssertSays(messages, "The file was put back as it was; the resource as the editor holds it is not saved.");
    });

    /// <summary>The dock's status line for a failed save: a mismatch in words, and for an edit, that the change is not saved.</summary>
    [Fact]
    public void The_status_line_of_a_failed_save_says_what_happened()
    {
        Assert.Equal("Could not save res://a.tres: the file on disk did not match the resource after saving (FileCorrupt). "
                     + "The editor still shows the change, but it is not saved. See the editor Output for details.",
            SafeResourceSave.Failure("res://a.tres", Error.FileCorrupt, edit: true));
        Assert.Equal("Could not save res://a.tres: FileCantOpen. See the editor Output for details.",
            SafeResourceSave.Failure("res://a.tres", Error.FileCantOpen, edit: false));
    }

    public static TheoryData<string, bool> RealConditions() => new()
    {
        { "write lock", false }, { "write lock", true },
        { "exclusive lock", false }, { "exclusive lock", true },
        { "read-only", false }, { "read-only", true },
    };

    private sealed class Undo(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    private static IDisposable Hold(string path, string condition) => condition switch
    {
        // #173 W1: another program has the file open and lets others only read it.
        "write lock" => new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read),
        // #173 W2: another program has it open and shares nothing.
        "exclusive lock" => new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None),
        // #173 W3: the read-only attribute.
        "read-only" => SetReadOnly(path),
        _ => throw new ArgumentOutOfRangeException(nameof(condition)),
    };

    private static Undo SetReadOnly(string path)
    {
        System.IO.File.SetAttributes(path, System.IO.FileAttributes.ReadOnly);
        return new Undo(() => System.IO.File.SetAttributes(path, System.IO.FileAttributes.Normal));
    }

    /// <summary>
    /// #173, with the real conditions, on whatever system runs the tests (CI runs it on Windows, Linux and macOS): a
    /// write lock, an exclusive lock and the read-only attribute, with Godot's own saver and with a saver that reports
    /// success without replacing the file (what the Windows editor's safe save did). Either the save worked completely,
    /// or the file holds its original bytes, no copy is left, and the error never sends the user to a copy to recover
    /// from. On Windows, where these refuse the save and the rename back alike, the save fails, and a write lock or the
    /// read-only attribute is reported as a file left unchanged.
    /// </summary>
    [Theory]
    [MemberData(nameof(RealConditions))]
    public void A_locked_or_read_only_file_is_saved_or_left_unchanged_with_no_copy(string condition, bool saverReportsSuccess) => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action.tres");
        var before = SaveValid(path, "old");
        Func<Error> saver = saverReportsSuccess ? SaverThatCouldNotReplaceTheFile : null;
        var resource = Action("new");

        Error error;
        List<string> messages;
        using (Hold(path, condition))
            (error, messages) = Logged(() => saver == null ? SafeResourceSave.Save(resource, path) : SafeResourceSave.Save(resource, path, saver));
        Console.WriteLine($"[EditorResourceSave] {System.Environment.OSVersion.Platform} {condition}, saver reports success {saverReportsSuccess}: {error}; {string.Join(" | ", messages)}");

        if (error == Error.Ok)
        {
            Assert.False(saverReportsSuccess);
            Assert.Equal("new", DescriptionOnDisk(path));
        }
        else
        {
            Assert.Equal(before, System.IO.File.ReadAllBytes(path));
            AssertSays(messages, $"Could not save {path}: ");
            AssertSays(messages, "the resource as the editor holds it is not saved.");
            AssertNeverSays(messages, "could not be put back");
        }
        Assert.Empty(Backups(folder));
        if (OperatingSystem.IsWindows())
        {
            Assert.NotEqual(Error.Ok, error);
            AssertSays(messages, condition == "exclusive lock" ? "The file was not changed;" : "The file was left unchanged;");
        }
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

    /// <summary>
    /// The dock's and the inspector's undo steps run their save through the plugin, never on the dock or the inspector
    /// plugin itself: every C# rebuild frees those and builds new ones (#172), and Godot's UndoRedo skips a method of an
    /// object that is gone, so undoing or redoing an edit made before a rebuild set the value back and saved nothing.
    /// The editor cannot run here, so this reads the add-on's source: every method an undo step runs has the plugin as
    /// its target (the generic helper in UndoRedoExtensions passes on what its callers give it, and they give it the
    /// plugin). The rebuild itself is the editor procedure in the handover.
    /// </summary>
    [Fact]
    public void Editor_undo_steps_run_their_save_on_the_plugin_which_outlives_a_rebuild()
    {
        var dir = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "docs", "toc.yml"))) dir = dir.Parent;
        string addon = System.IO.Path.Combine(dir?.FullName ?? throw new InvalidOperationException("repository root not found"), "addons", "godot_enhanced_input");
        var raw = new System.Text.RegularExpressions.Regex(@"\b(?:AddDoMethod|AddUndoMethod)\(\s*([\w\.]+)\s*,");
        var helper = new System.Text.RegularExpressions.Regex(@"\.(?:Commit|CallAfter)\((?:[^;]*?,)?\s*([\w\.]+)\s*,\s*(?:\w+\.)?MethodName\.\w+", System.Text.RegularExpressions.RegexOptions.Singleline);
        var wrong = new List<string>();
        int checkedSteps = 0;
        foreach (var file in System.IO.Directory.EnumerateFiles(addon, "*.cs", System.IO.SearchOption.AllDirectories))
        {
            string name = System.IO.Path.GetRelativePath(addon, file).Replace('\\', '/');
            string text = System.IO.File.ReadAllText(file);
            foreach (System.Text.RegularExpressions.Match m in raw.Matches(text))
            {
                checkedSteps++;
                string target = m.Groups[1].Value;
                if (target != "_plugin" && !(name == "Editor/Ui/UndoRedoExtensions.cs" && target == "target")) wrong.Add($"{name}: {m.Value}");
            }
            foreach (System.Text.RegularExpressions.Match m in helper.Matches(text))
            {
                checkedSteps++;
                if (m.Groups[1].Value != "_plugin") wrong.Add($"{name}: {m.Value.Split('\n')[^1].Trim()}");
            }
        }
        // An undo step whose target the next C# rebuild frees is skipped, and its save never runs.
        Assert.Empty(wrong);
        Assert.True(checkedSteps > 3, $"the scan found {checkedSteps} undo steps in the add-on");
    }
}
