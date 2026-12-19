using Godot;

namespace GodotEnhancedInput.Tests;

/// <summary>
/// A file Godot cannot read part of. <c>FileAccess.GetBuffer</c> gives a short buffer at the end of a file, and an empty
/// one when it cannot allocate the piece (when memory runs out: "Can't resize data to 1048576 elements.", seen in a full
/// suite on 2026-12-19). <c>TextFiles.ReadBytes</c> took both for the end of the file, so a failed read came back as a
/// shorter, valid-looking file. Now it is the error it is, and every reader and save refuses it: a profile is reported
/// unreadable, not as something else; a save neither keeps a cut copy as a backup nor goes on without one. The failure
/// is Godot's own: <see cref="TextFiles.Faults.FailNextReadOf"/> makes the next piece of a file ask for more than any
/// allocation can have.
/// </summary>
[Collection("Godot")]
public sealed class ReadFailureTests
{
    private static void InFolder(System.Action<string> test)
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gei-read-failure-{System.Environment.ProcessId}-{System.Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(folder);
        try { test(folder); }
        finally
        {
            TextFiles.Faults.Reset();
            System.IO.Directory.Delete(folder, recursive: true);
        }
    }

    private static string[] Files(string folder)
        => System.IO.Directory.GetFileSystemEntries(folder).Select(System.IO.Path.GetFileName).Order(System.StringComparer.Ordinal).ToArray()!;

    private static byte[] Bytes(int count)
    {
        var bytes = new byte[count];
        for (int i = 0; i < count; i++) bytes[i] = (byte)('a' + i % 26);
        return bytes;
    }

    // What the fix relies on, as Godot does it: reading to the end of a file (empty, short, or a whole number of pieces)
    // leaves FileEof as the file's error; a piece Godot cannot allocate gives an empty buffer, leaves the error as it was
    // (not FileEof) and reads nothing, so the file is still all there to read.
    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(1 << 20)]
    [InlineData((1 << 20) * 2 + 7)]
    public void Godot_SetsFileEofAtTheEndOfAFile_AndNotWhenItCannotAllocateAPiece(int size) => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "file.bin");
        System.IO.File.WriteAllBytes(path, Bytes(size));
        using (var file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read))
        {
            long read = 0;
            while (true)
            {
                var part = file.GetBuffer(1 << 20);
                read += part.Length;
                if (part.Length < 1 << 20) break;
                Assert.Equal(Error.Ok, file.GetError());
            }
            Assert.Equal(size, read);
            Assert.Equal(Error.FileEof, file.GetError());
        }
        using (var file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read))
        {
            var failed = file.GetBuffer(TextFiles.Faults.UnallocatableRead);
            Assert.Empty(failed);
            Assert.NotEqual(Error.FileEof, file.GetError());
            Assert.Equal(0UL, file.GetPosition());
            Assert.Equal(System.Math.Min(size, 1 << 20), file.GetBuffer(1 << 20).Length);
        }
    });

    [Theory]
    [InlineData(100)]
    [InlineData((1 << 20) * 3)]
    public void A_piece_Godot_cannot_read_is_an_error_not_a_shorter_file(int size) => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "file.json");
        var content = Bytes(size);
        System.IO.File.WriteAllBytes(path, content);

        TextFiles.Faults.FailNextReadOf = path;
        Assert.Equal(Error.FileCantRead, TextFiles.ReadBytes(path, 1L << 30, out var bytes));
        Assert.Null(bytes);
        TextFiles.Faults.FailNextReadOf = path;
        Assert.Equal(Error.FileCantRead, TextFiles.Read(path, 1L << 30, out var text));
        Assert.Null(text);

        Assert.Equal(Error.Ok, TextFiles.ReadBytes(path, 1L << 30, out bytes));   // and read again, all of it
        Assert.Equal(content, bytes);
    });

    // A good profile read while memory runs out is not taken for something that is not a profile (which a game may
    // replace): it could not be read, and the user's profile stays as it is; read again, it loads.
    [Fact]
    public void A_profile_that_cannot_be_read_is_unreadable_and_loads_when_read_again() => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "profile.json");
        Assert.Equal(Error.Ok, new InputProfile { Name = "kept" }.Save(path));

        TextFiles.Faults.FailNextReadOf = path;
        Assert.Null(InputProfile.Load(path, null, out var status));
        Assert.Equal(ProfileLoadStatus.Unreadable, status);

        Assert.Equal("kept", InputProfile.Load(path, null, out status)?.Name);
        Assert.Equal(ProfileLoadStatus.Loaded, status);
    });

    // A save over a file it cannot read is refused: the file is left as it was, and no backup of a cut read is made.
    [Fact]
    public void A_save_over_a_file_it_cannot_read_is_refused_and_keeps_no_cut_copy() => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "profile.json");
        Assert.Equal(Error.Ok, new InputProfile { Name = "old" }.Save(path));
        var before = System.IO.File.ReadAllBytes(path);

        TextFiles.Faults.FailNextReadOf = path;
        Assert.Equal(Error.FileCantRead, new InputProfile { Name = "new" }.Save(path));
        Assert.Equal(before, System.IO.File.ReadAllBytes(path));
        Assert.Equal(new[] { "profile.json" }, Files(folder));
    });

    // The editor's resource save keeps a copy of the file before saving and puts it back if the save fails: a copy it
    // cannot read in full is not a copy, so the save is refused and the file is left as it was.
    [Fact]
    public void An_editor_resource_save_over_a_file_it_cannot_read_is_refused() => InFolder(folder =>
    {
        string path = System.IO.Path.Combine(folder, "action.tres");
        var action = EnhancedInputAction.Create("read_failure_action", ActionValueKind.Digital);
        action.Description = "old";
        Assert.Equal(Error.Ok, ResourceSaver.Save(action, path));
        var before = System.IO.File.ReadAllBytes(path);

        action.Description = "new";
        bool saved = false;
        TextFiles.Faults.FailNextReadOf = path;
        Assert.Equal(Error.FileCantRead, SafeResourceSave.Save(action, path, () => { saved = true; return ResourceSaver.Save(action, path); }));
        Assert.False(saved, "the save step is not run");
        Assert.Equal(before, System.IO.File.ReadAllBytes(path));
        Assert.Equal(new[] { "action.tres" }, Files(folder));
    });
}
