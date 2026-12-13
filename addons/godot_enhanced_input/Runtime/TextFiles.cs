using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Whole-file text reads and writes through Godot's <see cref="FileAccess"/>, so <c>user://</c> and <c>res://</c> paths
/// work. Every save in the plugin (profiles, recordings, reports, captures, layouts) goes through here.
/// </summary>
internal static class TextFiles
{
    /// <summary>
    /// Writes <paramref name="text"/> to <paramref name="path"/>, creating its folder first. With
    /// <paramref name="atomic"/> the text goes to a temporary file beside the target that is then renamed over it, so a
    /// crash never leaves half a file, and a folder that cannot be created is an error; otherwise the file is written in
    /// place and a failed folder creation shows up as the open error. An empty path (or, atomic, one without a file
    /// name) is <see cref="Error.InvalidParameter"/>.
    /// </summary>
    internal static Error Write(string path, string text, bool atomic = false)
    {
        if (string.IsNullOrEmpty(path) || (atomic && string.IsNullOrEmpty(path.GetFile()))) return Error.InvalidParameter;
        var made = MakeFolder(path, atomic);
        if (made != Error.Ok) return made;
        if (!atomic) return Store(path, text);

        string temporary = path + ".tmp";
        string source = ProjectSettings.GlobalizePath(temporary);
        var stored = Store(temporary, text);
        if (stored != Error.Ok)
        {
            // A full disk, say: the target is left exactly as it was, and no partial .tmp stays beside it.
            DirAccess.RemoveAbsolute(source);
            return stored;
        }
        string target = ProjectSettings.GlobalizePath(path);
        var moved = DirAccess.RenameAbsolute(source, target);
        if (moved != Error.Ok && FileAccess.FileExists(target))
        {
            // A platform that does not rename over an existing file: the old file is moved aside, not deleted, and put
            // back when the new one cannot take its place, so the target is never lost.
            string aside = target + ".old";
            DirAccess.RemoveAbsolute(aside);
            if (DirAccess.RenameAbsolute(target, aside) == Error.Ok)
            {
                moved = DirAccess.RenameAbsolute(source, target);
                if (moved == Error.Ok) DirAccess.RemoveAbsolute(aside);
                else DirAccess.RenameAbsolute(aside, target);
            }
        }
        if (moved != Error.Ok) DirAccess.RemoveAbsolute(source);   // no stray .tmp beside a target it could not replace
        return moved;
    }

    /// <summary>
    /// The largest file read (256 MiB): every saved format is read whole, so a larger file (damaged, or not one of the
    /// plugin's) is refused rather than read into memory. An hour-long recording of busy input is a few tens of MiB.
    /// </summary>
    internal const long MaxReadBytes = 256L * 1024 * 1024;

    /// <summary>
    /// The whole file as text: <see cref="Error.FileNotFound"/> when it does not exist, the open error when it cannot be
    /// read, <see cref="Error.OutOfMemory"/> (with a warning) when it is larger than <see cref="MaxReadBytes"/>.
    /// </summary>
    internal static Error Read(string path, out string text)
    {
        text = null;
        if (!FileAccess.FileExists(path)) return Error.FileNotFound;
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file == null) return FileAccess.GetOpenError();
        if (file.GetLength() > MaxReadBytes)
        {
            GD.PushWarning($"[GodotEnhancedInput] {path} is {file.GetLength()} bytes, more than the {MaxReadBytes} read; it was not read.");
            return Error.OutOfMemory;
        }
        text = file.GetAsText();
        return Error.Ok;
    }

    /// <summary>The whole file as text, or null when it is missing or cannot be opened.</summary>
    internal static string ReadOrNull(string path) => Read(path, out var text) == Error.Ok ? text : null;

    // Creates the folder that holds path. Strict: only when it is missing, and a failure is returned; otherwise ignored.
    private static Error MakeFolder(string path, bool strict)
    {
        var folder = path.GetBaseDir();
        if (string.IsNullOrEmpty(folder)) return Error.Ok;
        var absolute = ProjectSettings.GlobalizePath(folder);
        if (!strict)
        {
            DirAccess.MakeDirRecursiveAbsolute(absolute);
            return Error.Ok;
        }
        return DirAccess.DirExistsAbsolute(absolute) ? Error.Ok : DirAccess.MakeDirRecursiveAbsolute(absolute);
    }

    // Writes the text and checks that all of it reached the file: a write that fails part way (a full disk) is
    // Error.FileCantWrite, never Ok. Godot buffers writes, so the file's length is checked after it is closed.
    private static Error Store(string path, string text)
    {
        text ??= string.Empty;
        using (var file = FileAccess.Open(path, FileAccess.ModeFlags.Write))
        {
            if (file == null) return FileAccess.GetOpenError();
            if (!file.StoreString(text)) return Error.FileCantWrite;
            file.Flush();
            if (file.GetError() is not (Error.Ok or Error.FileEof)) return Error.FileCantWrite;
        }
        using var check = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        long expected = System.Text.Encoding.UTF8.GetByteCount(text);
        return check != null && (long)check.GetLength() == expected ? Error.Ok : Error.FileCantWrite;
    }
}
