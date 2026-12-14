using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>
/// Every plugin save goes through one safe writer (<c>TextFiles.Write</c>): a new temporary file beside the target,
/// checked byte for byte, then renamed over it. A save that fails, part way or at the replacement, never reports
/// success and never destroys the last valid file. The failures are injected (<c>TextFiles.Faults</c>), so these run
/// on every platform; a real full disk is reproduced separately (recovery evidence), and Windows and macOS rename
/// behavior still needs checking on those systems (issue #119).
/// </summary>
[Collection("Godot")]
public sealed class SafeSaveTests
{
    // Each writer the plugin has, by what it saves. The debugger tab's export and the editor's generated classes call
    // TextFiles.Write directly (editor-only types), so the "text" writer stands for them.
    public static TheoryData<string> Writers() => new()
    {
        "profile", "touch layout", "recording", "profiler trace", "capture", "diagnostics report", "text",
    };

    private static Error Save(string writer, string path, int generation)
    {
        switch (writer)
        {
            case "profile": return new InputProfile { Name = "profile " + generation }.Save(path);
            case "touch layout": return new TouchLayout { Opacity = 0.5f + generation / 100f }.SaveJson(path);
            case "recording": return new InputRecording { Notes = "notes " + generation }.Save(path);
            case "capture": return new InputCapture(16 + generation).Save(path);
            case "diagnostics report": return DiagnosticsReport.Capture().Save(path);
            case "text": return TextFiles.Write(path, "text " + generation);
            case "profiler trace":
                var host = new EnhancedInput();
                try
                {
                    var user = host.CreateUser(InputRoute.Manual());
                    user.Diagnostics.StartProfiling(8 + generation);
                    var stop = typeof(InputUserDiagnostics).GetMethod("ScriptStopProfiling", BindingFlags.NonPublic | BindingFlags.Instance)!;
                    return (Error)stop.Invoke(user.Diagnostics, [path, "stop_profiling"])!;
                }
                finally { host.Free(); }
            default: throw new ArgumentException(writer);
        }
    }

    private static string NewFolder()
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gei-safe-save-{System.Environment.ProcessId}-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(folder);
        return folder;
    }

    private static string[] Files(string folder)
        => System.IO.Directory.GetFileSystemEntries(folder).Select(System.IO.Path.GetFileName).Order(StringComparer.Ordinal).ToArray()!;

    private static void InFolder(Action<string> test)
    {
        string folder = NewFolder();
        try { test(folder); }
        finally
        {
            TextFiles.Faults.Reset();
            System.IO.Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [MemberData(nameof(Writers))]
    public void A_save_cut_short_by_a_full_disk_is_an_error_and_keeps_the_last_valid_file(string writer) => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "saved.json");
        Assert.Equal(Error.Ok, Save(writer, path, 0));
        byte[] before = System.IO.File.ReadAllBytes(path);
        Assert.True(before.Length > 4);

        foreach (int limit in new[] { 0, 1, before.Length / 2 })
        {
            TextFiles.Faults.WriteLimit = limit;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                Assert.Equal(Error.FileCantWrite, Save(writer, path, attempt + 1));
                Assert.Equal(before, System.IO.File.ReadAllBytes(path));
                Assert.Equal(["saved.json"], Files(folder));   // no temporary file, no backup, nothing else
            }
        }
        TextFiles.Faults.Reset();
        Assert.Equal(Error.Ok, Save(writer, path, 7));
        Assert.Equal(["saved.json"], Files(folder));
    });

    [Theory]
    [MemberData(nameof(Writers))]
    public void A_save_into_a_new_file_that_fails_leaves_no_file_at_all(string writer) => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "new.json");
        TextFiles.Faults.WriteLimit = 3;
        Assert.Equal(Error.FileCantWrite, Save(writer, path, 0));
        Assert.Empty(Files(folder));
    });

    [Fact]
    public void A_successful_save_replaces_the_whole_file_and_leaves_nothing_beside_it() => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "file.json");
        Assert.Equal(Error.Ok, TextFiles.Write(path, new string('a', 100_000)));
        Assert.Equal(Error.Ok, TextFiles.Write(path, "short"));
        Assert.Equal("short", System.IO.File.ReadAllText(path));
        Assert.Equal(Error.Ok, TextFiles.Write(path, "ünïcödé ✓"));
        Assert.Equal("ünïcödé ✓"u8.ToArray(), System.IO.File.ReadAllBytes(path));
        Assert.Equal(["file.json"], Files(folder));
    });

    [Fact]
    public void The_temporary_file_never_writes_over_a_file_of_the_users() => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "file.json");
        System.IO.File.WriteAllText(path + ".tmp", "mine");
        System.IO.File.WriteAllText(path + ".old", "mine too");
        Assert.Equal(Error.Ok, TextFiles.Write(path, "new"));
        TextFiles.Faults.RenameOverExistingFails = true;
        Assert.Equal(Error.Ok, TextFiles.Write(path, "newer"));
        Assert.Equal("newer", System.IO.File.ReadAllText(path));
        Assert.Equal("mine", System.IO.File.ReadAllText(path + ".tmp"));
        Assert.Equal("mine too", System.IO.File.ReadAllText(path + ".old"));
        Assert.Equal(["file.json", "file.json.old", "file.json.tmp"], Files(folder));
    });

    [Fact]
    public void Where_a_rename_cannot_replace_a_file_the_old_one_is_moved_aside_and_the_new_one_takes_its_place() => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "file.json");
        Assert.Equal(Error.Ok, TextFiles.Write(path, "old"));
        TextFiles.Faults.RenameOverExistingFails = true;
        Assert.Equal(Error.Ok, TextFiles.Write(path, "new"));
        Assert.Equal("new", System.IO.File.ReadAllText(path));
        Assert.Equal(["file.json"], Files(folder));
    });

    [Fact]
    public void A_replacement_that_fails_after_moving_the_old_file_aside_puts_it_back() => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "file.json");
        Assert.Equal(Error.Ok, TextFiles.Write(path, "old"));
        TextFiles.Faults.RenameOverExistingFails = true;
        TextFiles.Faults.SecondRenameFails = true;
        Assert.NotEqual(Error.Ok, TextFiles.Write(path, "new"));
        Assert.Equal("old", System.IO.File.ReadAllText(path));
        Assert.Equal(["file.json"], Files(folder));
    });

    [Fact]
    public void When_even_putting_the_old_file_back_fails_its_content_stays_in_the_moved_aside_file() => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "file.json");
        Assert.Equal(Error.Ok, TextFiles.Write(path, "old"));
        TextFiles.Faults.RenameOverExistingFails = true;
        TextFiles.Faults.SecondRenameFails = true;
        TextFiles.Faults.RestoreFails = true;
        Assert.NotEqual(Error.Ok, TextFiles.Write(path, "new"));
        var left = Files(folder);
        var aside = Assert.Single(left);
        Assert.Matches(@"^file\.json\.[0-9a-f]{8}\.old$", aside);
        Assert.Equal("old", System.IO.File.ReadAllText(System.IO.Path.Combine(folder, aside)));
    });

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t")]
    [InlineData("sub/   ")]
    [InlineData("sub/")]
    [InlineData("bad\0name.json")]
    [InlineData("sub\0/x.json")]
    public void A_blank_path_or_one_holding_NUL_is_refused_and_writes_nothing(string relative) => InFolder(folder =>
    {
        string path = relative.Trim().Length == 0 ? relative : System.IO.Path.Combine(folder, relative);
        foreach (var writer in new[] { "profile", "touch layout", "recording", "profiler trace", "capture", "diagnostics report", "text" })
        {
            // An empty path is how stop_profiling says "do not save" (documented): Ok, and nothing is written.
            var expected = writer == "profiler trace" && path.Length == 0 ? Error.Ok : Error.InvalidParameter;
            Assert.Equal(expected, Save(writer, path, 0));
        }
        Assert.Empty(Files(folder));
        if (relative.Trim().Length == 0 && relative.Length > 0)
            Assert.False(System.IO.File.Exists(System.IO.Path.Combine(System.Environment.CurrentDirectory, relative)), "a file named by the blank path was written");
    });

    [Theory]
    [MemberData(nameof(Writers))]
    public void A_name_with_spaces_inside_is_a_valid_path(string writer) => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "my saves", " a file .json");
        Assert.Equal(Error.Ok, Save(writer, path, 0));
        Assert.True(System.IO.File.Exists(path));
    });

    [Theory]
    [MemberData(nameof(Writers))]
    public void A_target_that_is_a_folder_is_an_error_and_the_folder_is_kept(string writer) => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "taken.json");
        System.IO.Directory.CreateDirectory(path);
        System.IO.File.WriteAllText(System.IO.Path.Combine(path, "inside"), "kept");
        Assert.NotEqual(Error.Ok, Save(writer, path, 0));
        Assert.Equal("kept", System.IO.File.ReadAllText(System.IO.Path.Combine(path, "inside")));
        Assert.Equal(["taken.json"], Files(folder));
    });
}
