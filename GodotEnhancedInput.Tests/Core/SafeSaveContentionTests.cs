using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>
/// The safe writer's contract where the operating system may refuse a replacement, checked on whatever system runs
/// the tests (S5-13): a target another handle holds open, a read-only target, a folder that cannot be written. What
/// each system does differs (Windows refuses to replace a file opened without delete sharing, or a read-only file;
/// Linux and macOS replace both; a folder without write permission refuses everyone but root), so the test does not
/// pin which happens. It pins what must hold either way: the save reports Ok and the file holds the new text, or it
/// reports an error and the file still holds the old text; no temporary file is left behind; and a file moved aside
/// and not put back is reported, never silently lost. Linux results here are not evidence for Windows or macOS: CI
/// runs this on each, and the manual checks in the recovery checklist (issue #119) stay required before rc.1.
/// </summary>
[Collection("Godot")]
public sealed class SafeSaveContentionTests
{
    private static string NewFolder()
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gei-contention-{System.Environment.ProcessId}-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(folder);
        return folder;
    }

    private static void Cleanup(string folder)
    {
        foreach (var file in System.IO.Directory.GetFiles(folder)) System.IO.File.SetAttributes(file, System.IO.FileAttributes.Normal);
        if (!OperatingSystem.IsWindows()) System.IO.File.SetUnixFileMode(folder, System.IO.UnixFileMode.UserRead | System.IO.UnixFileMode.UserWrite | System.IO.UnixFileMode.UserExecute);
        System.IO.Directory.Delete(folder, recursive: true);
    }

    // Saves "new" over "old" while the condition holds, and checks the contract; returns what happened, for the log.
    private static string SaveUnder(string folder, Func<string, IDisposable> condition)
    {
        string target = System.IO.Path.Combine(folder, "saved.txt");
        System.IO.File.WriteAllText(target, "old");
        Error result;
        var log = new EngineErrorLog();
        using (condition(target))
        {
            OS.AddLogger(log);
            try { result = TextFiles.Write(target, "new"); }
            finally { OS.RemoveLogger(log); }
        }
        string now = System.IO.File.ReadAllText(target);
        if (result == Error.Ok) Assert.Equal("new", now);
        else Assert.Equal("old", now);
        var left = System.IO.Directory.GetFiles(folder).Select(System.IO.Path.GetFileName).Where(f => f != "saved.txt").ToList();
        Assert.DoesNotContain(left, f => f.EndsWith(".tmp", StringComparison.Ordinal));
        foreach (var aside in left.Where(f => f.EndsWith(".old", StringComparison.Ordinal)))
        {
            Assert.NotEqual(Error.Ok, result);
            Assert.Contains(log.Entries, e => e.Message.Contains(aside, StringComparison.Ordinal));
        }
        Assert.True(left.All(f => f.EndsWith(".old", StringComparison.Ordinal)), "left behind: " + string.Join(", ", left));
        string happened = $"{System.Environment.OSVersion.Platform}: {result}";
        Console.WriteLine($"[SafeSaveContention] {happened}");
        return happened;
    }

    private sealed class Undo(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    [Fact]
    public void A_target_held_open_without_sharing_is_replaced_or_kept()
    {
        string folder = NewFolder();
        try { SaveUnder(folder, target => new System.IO.FileStream(target, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read)); }
        finally { Cleanup(folder); }
    }

    [Fact]
    public void A_target_held_open_for_writing_is_replaced_or_kept()
    {
        string folder = NewFolder();
        try { SaveUnder(folder, target => new System.IO.FileStream(target, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None)); }
        finally { Cleanup(folder); }
    }

    [Fact]
    public void A_read_only_target_is_replaced_or_kept()
    {
        string folder = NewFolder();
        try
        {
            SaveUnder(folder, target =>
            {
                System.IO.File.SetAttributes(target, System.IO.FileAttributes.ReadOnly);
                return new Undo(() => System.IO.File.SetAttributes(target, System.IO.FileAttributes.Normal));
            });
        }
        finally { Cleanup(folder); }
    }

    /// <summary>
    /// A folder without write permission (Linux and macOS): refused, the old file kept, unless the tests run as root,
    /// which may write anyway (then the save must have succeeded completely).
    /// </summary>
    [Fact]
    public void A_folder_that_cannot_be_written_keeps_the_old_file()
    {
        if (OperatingSystem.IsWindows()) return;   // folder permissions are ACLs there; see the manual checklist
        string folder = NewFolder();
        try
        {
            string happened = SaveUnder(folder, _ =>
            {
                SetFolderMode(folder, System.IO.UnixFileMode.UserRead | System.IO.UnixFileMode.UserExecute);
                return new Undo(() => SetFolderMode(folder,
                    System.IO.UnixFileMode.UserRead | System.IO.UnixFileMode.UserWrite | System.IO.UnixFileMode.UserExecute));
            });
            if (System.Environment.UserName != "root") Assert.DoesNotContain(": Ok", happened);
        }
        finally { Cleanup(folder); }
    }

    // Unix permissions (the test returns on Windows before it gets here; the guard says so to the platform analyzer).
    private static void SetFolderMode(string folder, System.IO.UnixFileMode mode)
    {
        if (!OperatingSystem.IsWindows()) System.IO.File.SetUnixFileMode(folder, mode);
    }
}
