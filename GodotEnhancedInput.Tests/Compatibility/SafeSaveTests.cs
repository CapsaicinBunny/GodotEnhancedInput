using Godot;

namespace GodotEnhancedInput.Tests.Compatibility;

/// <summary>
/// A save that cannot be completed never replaces what was saved before, and never says it worked. The disk filling up
/// part way through is the case that matters: an atomic save used to report Ok and rename an empty temporary file over
/// a player's profile. Linux only: /dev/full stands in for a full disk (every write to it fails).
/// </summary>
[Collection("Godot")]
public class SafeSaveTests
{
    private static string Folder()
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gei-safe-save-{System.Environment.ProcessId}-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(folder);
        return folder;
    }

    [Theory]
    [InlineData(10)]
    [InlineData(100_000)]
    public void An_atomic_save_that_cannot_be_written_keeps_the_old_file(int size)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "needs /dev/full");
        string folder = Folder();
        try
        {
            string path = System.IO.Path.Combine(folder, "profile.json");
            var saved = new InputProfile { Name = "saved" };
            saved.SetOverride("act_jump", InputSource.ForKey(Key.J));
            Assert.Equal(Error.Ok, saved.Save(path));
            string before = System.IO.File.ReadAllText(path);

            // The temporary file the atomic save writes first lands on a "full disk".
            System.IO.File.CreateSymbolicLink(path + ".tmp", "/dev/full");
            var next = new InputProfile { Name = new string('n', size) };
            Assert.NotEqual(Error.Ok, next.Save(path));
            Assert.Equal(before, System.IO.File.ReadAllText(path));
            Assert.NotNull(InputProfile.FromJson(System.IO.File.ReadAllText(path)));
            Assert.False(System.IO.File.Exists(path + ".tmp"), "a partial .tmp was left beside the file");
        }
        finally { System.IO.Directory.Delete(folder, recursive: true); }
    }
}
