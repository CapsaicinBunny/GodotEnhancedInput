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
        var stored = Store(temporary, text);
        if (stored != Error.Ok) return stored;
        string target = ProjectSettings.GlobalizePath(path);
        string source = ProjectSettings.GlobalizePath(temporary);
        var moved = DirAccess.RenameAbsolute(source, target);
        if (moved != Error.Ok && FileAccess.FileExists(target))
        {
            DirAccess.RemoveAbsolute(target);
            moved = DirAccess.RenameAbsolute(source, target);
        }
        if (moved != Error.Ok) DirAccess.RemoveAbsolute(source);   // no stray .tmp beside a target it could not replace
        return moved;
    }

    /// <summary>The whole file as text: <see cref="Error.FileNotFound"/> when it does not exist, the open error when it cannot be read.</summary>
    internal static Error Read(string path, out string text)
    {
        text = null;
        if (!FileAccess.FileExists(path)) return Error.FileNotFound;
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file == null) return FileAccess.GetOpenError();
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

    private static Error Store(string path, string text)
    {
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        if (file == null) return FileAccess.GetOpenError();
        file.StoreString(text);
        return Error.Ok;
    }
}
