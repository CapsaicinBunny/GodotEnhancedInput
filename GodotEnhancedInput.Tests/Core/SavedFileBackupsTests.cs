using System.Reflection;
using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>
/// Saving over a file this version cannot read (a newer format, a damaged file) keeps it first: its exact bytes, under
/// a name no other backup has, through the verified safe writer. A backup that cannot be written refuses the save and
/// leaves nothing behind; the same bytes are never kept twice; no backup is ever written over or deleted; past 100
/// names holding other content the save is refused. Owner decision S5-4 (issue #109).
/// </summary>
[Collection("Godot")]
public sealed class SavedFileBackupsTests
{
    public static TheoryData<string> ReadBackFormats() => new() { "profile", "recording", "touch layout", "profiler trace" };

    private static Error Save(string writer, string path)
    {
        switch (writer)
        {
            case "profile": return new InputProfile { Name = "new" }.Save(path);
            case "touch layout": return new TouchLayout { Opacity = 0.5f }.SaveJson(path);
            case "recording": return new InputRecording { Notes = "new" }.Save(path);
            case "capture": return new InputCapture().Save(path);
            case "diagnostics report": return DiagnosticsReport.Capture().Save(path);
            case "profiler trace":
                var host = new EnhancedInput();
                try
                {
                    var user = host.CreateUser(InputRoute.Manual());
                    user.Diagnostics.StartProfiling(8);
                    var stop = typeof(InputUserDiagnostics).GetMethod("ScriptStopProfiling", BindingFlags.NonPublic | BindingFlags.Instance)!;
                    return (Error)stop.Invoke(user.Diagnostics, [path, "stop_profiling"])!;
                }
                finally { host.Free(); }
            default: throw new ArgumentException(writer);
        }
    }

    private static SavedJsonFormat FormatOf(string writer) => writer switch
    {
        "profile" => SavedJsonFormats.Profile,
        "recording" => SavedJsonFormats.Recording,
        "touch layout" => SavedJsonFormats.TouchLayout,
        _ => SavedJsonFormats.ProfilerTrace,
    };

    private static readonly byte[] Damaged = [.. "{\"format\": 1, \"half a file"u8, 0xFF, 0xFE, 0x00, 0x80];
    private static readonly byte[] OtherDamaged = "not json at all"u8.ToArray();

    private static byte[] Newer(string writer) => System.Text.Encoding.UTF8.GetBytes(
        $"{{\"format\": 99, \"written by\": \"a later version\", \"{FormatOf(writer).RequiredKey ?? "x"}\": []}}");

    private static void InFolder(Action<string, string> test)
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gei-backups-{System.Environment.ProcessId}-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(folder);
        try { test(folder, System.IO.Path.Combine(folder, "saved.json")); }
        finally
        {
            TextFiles.Faults.Reset();
            System.IO.Directory.Delete(folder, recursive: true);
        }
    }

    private static string[] Files(string folder)
        => System.IO.Directory.GetFileSystemEntries(folder).Select(System.IO.Path.GetFileName).Order(StringComparer.Ordinal).ToArray()!;

    private static byte[] Bytes(string folder, string name) => System.IO.File.ReadAllBytes(System.IO.Path.Combine(folder, name));

    private static void AssertReadable(string writer, string path)
        => Assert.Equal(SavedJsonStatus.Ok, FormatOf(writer).Open(System.IO.File.ReadAllText(path), out _, out _, out _));

    [Theory]
    [MemberData(nameof(ReadBackFormats))]
    public void A_newer_file_is_kept_byte_for_byte_before_saving_over_it(string writer) => InFolder((folder, path) =>
    {
        System.IO.File.WriteAllBytes(path, Newer(writer));
        Assert.Equal(Error.Ok, Save(writer, path));
        Assert.Equal(["saved.json", "saved.json.format99.bak"], Files(folder));
        Assert.Equal(Newer(writer), Bytes(folder, "saved.json.format99.bak"));
        AssertReadable(writer, path);
    });

    [Theory]
    [MemberData(nameof(ReadBackFormats))]
    public void Damaged_files_are_kept_each_under_its_own_name_and_the_same_bytes_only_once(string writer) => InFolder((folder, path) =>
    {
        System.IO.File.WriteAllBytes(path, Damaged);
        Assert.Equal(Error.Ok, Save(writer, path));
        Assert.Equal(Damaged, Bytes(folder, "saved.json.unreadable.bak"));

        System.IO.File.WriteAllBytes(path, OtherDamaged);
        Assert.Equal(Error.Ok, Save(writer, path));
        Assert.Equal(Damaged, Bytes(folder, "saved.json.unreadable.bak"));
        Assert.Equal(OtherDamaged, Bytes(folder, "saved.json.unreadable.2.bak"));

        // The first damaged file again: it is already kept, so nothing new.
        System.IO.File.WriteAllBytes(path, Damaged);
        Assert.Equal(Error.Ok, Save(writer, path));
        Assert.Equal(["saved.json", "saved.json.unreadable.2.bak", "saved.json.unreadable.bak"], Files(folder));

        // A readable file is replaced without a backup.
        Assert.Equal(Error.Ok, Save(writer, path));
        Assert.Equal(3, Files(folder).Length);
        AssertReadable(writer, path);
    });

    [Theory]
    [MemberData(nameof(ReadBackFormats))]
    public void A_backup_that_cannot_be_written_refuses_the_save_and_leaves_nothing(string writer) => InFolder((folder, path) =>
    {
        System.IO.File.WriteAllBytes(path, Damaged);
        TextFiles.Faults.WriteLimit = 4;   // a disk that fills up part way through the backup
        for (int attempt = 0; attempt < 3; attempt++)
        {
            Assert.Equal(Error.FileCantWrite, Save(writer, path));
            Assert.Equal(["saved.json"], Files(folder));   // no zero-byte or partial backup, no temporary file
            Assert.Equal(Damaged, Bytes(folder, "saved.json"));
        }
        TextFiles.Faults.Reset();
        Assert.Equal(Error.Ok, Save(writer, path));
        Assert.Equal(Damaged, Bytes(folder, "saved.json.unreadable.bak"));
    });

    // Only the backup fails here (the save itself could be written): the save must still be refused, not go on to
    // replace the file it could not keep (a mutation returning Ok after a failed backup survived the test above, whose
    // fault also stopped the save).
    [Theory]
    [MemberData(nameof(ReadBackFormats))]
    public void A_failed_backup_alone_still_refuses_the_save(string writer) => InFolder((folder, path) =>
    {
        System.IO.File.WriteAllBytes(path, Damaged);
        TextFiles.Faults.NewFileWriteLimit = 4;
        Assert.Equal(Error.FileCantWrite, Save(writer, path));
        Assert.Equal(["saved.json"], Files(folder));
        Assert.Equal(Damaged, Bytes(folder, "saved.json"));
        TextFiles.Faults.Reset();
    });

    [Theory]
    [MemberData(nameof(ReadBackFormats))]
    public void A_backup_never_writes_over_another(string writer) => InFolder((folder, path) =>
    {
        System.IO.File.WriteAllText(path + ".unreadable.bak", "someone's earlier backup");
        System.IO.File.WriteAllText(path + ".unreadable.3.bak", "another");
        System.IO.File.WriteAllBytes(path, Damaged);
        Assert.Equal(Error.Ok, Save(writer, path));
        Assert.Equal("someone's earlier backup", System.IO.File.ReadAllText(path + ".unreadable.bak"));
        Assert.Equal("another", System.IO.File.ReadAllText(path + ".unreadable.3.bak"));
        Assert.Equal(Damaged, Bytes(folder, "saved.json.unreadable.2.bak"));
    });

    [Theory]
    [MemberData(nameof(ReadBackFormats))]
    public void Past_100_backups_of_other_content_the_save_is_refused_without_losing_anything(string writer) => InFolder((folder, path) =>
    {
        for (int n = 1; n <= SavedFileBackups.MaxBackups; n++)
            System.IO.File.WriteAllText(n == 1 ? path + ".unreadable.bak" : $"{path}.unreadable.{n}.bak", "backup " + n);
        System.IO.File.WriteAllBytes(path, Damaged);
        Assert.Equal(Error.AlreadyExists, Save(writer, path));
        Assert.Equal(Damaged, Bytes(folder, "saved.json"));
        Assert.Equal(SavedFileBackups.MaxBackups + 1, Files(folder).Length);
        Assert.Equal("backup 57", System.IO.File.ReadAllText($"{path}.unreadable.57.bak"));

        // Identical content takes no entry: the same damaged file already kept under one of the names is saved over.
        System.IO.File.WriteAllBytes($"{path}.unreadable.57.bak", Damaged);
        Assert.Equal(Error.Ok, Save(writer, path));
        Assert.Equal(SavedFileBackups.MaxBackups + 1, Files(folder).Length);
        AssertReadable(writer, path);
    });

    [Theory]
    [InlineData("capture")]
    [InlineData("diagnostics report")]
    public void Exports_the_plugin_never_reads_are_replaced_without_a_backup(string writer) => InFolder((folder, path) =>
    {
        System.IO.File.WriteAllBytes(path, Damaged);
        Assert.Equal(Error.Ok, Save(writer, path));
        Assert.Equal(["saved.json"], Files(folder));
    });

    [Fact]
    public void A_file_that_cannot_be_opened_is_not_saved_over()
    {
        // A file that exists but is a folder's name is no file: nothing to keep, and the save fails at the writer.
        InFolder((folder, path) =>
        {
            System.IO.Directory.CreateDirectory(path);
            Assert.NotEqual(Error.Ok, Save("profile", path));
            Assert.True(System.IO.Directory.Exists(path));
            Assert.Equal(["saved.json"], Files(folder));
        });
    }
}
