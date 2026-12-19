using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Whole-file text reads and writes through Godot's <see cref="FileAccess"/>, so <c>user://</c> and <c>res://</c> paths
/// work. Every save in the plugin (profiles, recordings, touch layouts, profiler traces, captures, reports, the
/// debugger tab's exports, the editor's generated classes) goes through <see cref="Write"/>.
/// </summary>
internal static class TextFiles
{
    /// <summary>
    /// Writes <paramref name="text"/> to <paramref name="path"/>, creating its folder first, without ever writing over
    /// the file that is there: the text goes to a new temporary file beside the target (same folder, so the same file
    /// system), is read back and compared, and only then replaces the target. A write that fails, or fails part way (a
    /// full disk), returns its error and leaves the target exactly as it was, with the temporary file removed.
    /// <para>
    /// A blank path, one whose file name is blank, one without a file name or one holding a NUL character is
    /// <see cref="Error.InvalidParameter"/>; spaces inside a name are fine. A folder that cannot be created is that
    /// error.
    /// </para>
    /// <para>
    /// The replacement is a rename. Where the platform will not rename over an existing file, the old file is first
    /// moved aside under a new name and put back when the new one cannot take its place; if even that fails, the old
    /// content stays in the moved-aside file (named in a pushed error) rather than being deleted. The text is not
    /// flushed to the disk device (no fsync): a power loss right after a save is not covered.
    /// </para>
    /// <para>
    /// A read-only target is replaced on every system, as a rename replaces it on Linux: its read-only attribute
    /// (Windows, macOS) is cleared for the replacement and set again if the replacement fails. When it cannot be
    /// cleared, the save is <see cref="Error.FileNoPermission"/> and the target is left as it was.
    /// </para>
    /// </summary>
    internal static Error Write(string path, string text) => WriteBytes(path, System.Text.Encoding.UTF8.GetBytes(text ?? string.Empty), replace: true);

    /// <summary>
    /// <see cref="Write"/> for exact bytes. With <paramref name="replace"/> false the target must not exist: a file
    /// that appears there before the rename is kept, and the call is <see cref="Error.AlreadyExists"/> (used for
    /// backups, which never write over one another).
    /// </summary>
    internal static Error WriteBytes(string path, byte[] bytes, bool replace)
    {
        if (!IsWritablePath(path)) return Error.InvalidParameter;
        var made = MakeFolder(path);
        if (made != Error.Ok) return made;

        string temporary = FreeName(path, "tmp");
        if (temporary == null) return Error.AlreadyExists;
        string source = ProjectSettings.GlobalizePath(temporary);
        var stored = Store(temporary, bytes, replace ? Faults.WriteLimit : Faults.NewFileWriteLimit ?? Faults.WriteLimit);
        if (stored != Error.Ok)
        {
            DirAccess.RemoveAbsolute(source);   // the file this call created, and nothing else
            return stored;
        }
        Error replaced;
        if (!replace && (FileAccess.FileExists(path) || DirAccess.DirExistsAbsolute(ProjectSettings.GlobalizePath(path))))
            replaced = Error.AlreadyExists;
        else
        {
            // A read-only target (an attribute Windows, macOS and the BSDs have) is replaced as on Linux, where a rename
            // replaces it: its attribute is cleared just before, and set again when the replacement fails. On Windows the
            // rename cannot replace it, and a moved-aside read-only file cannot be deleted, so without this a successful
            // save left the old file beside it. If the attribute cannot be cleared, the save is refused and nothing changes.
            bool readOnly = replace && FileAccess.FileExists(path) && FileAccess.GetReadOnlyAttribute(path);
            if (readOnly && FileAccess.SetReadOnlyAttribute(path, false) != Error.Ok)
                replaced = Error.FileNoPermission;
            else
            {
                replaced = Replace(source, ProjectSettings.GlobalizePath(path), path);
                if (readOnly && replaced != Error.Ok && FileAccess.FileExists(path)) FileAccess.SetReadOnlyAttribute(path, true);
            }
        }
        if (replaced != Error.Ok && FileAccess.FileExists(temporary)) DirAccess.RemoveAbsolute(source);
        return replaced;
    }

    /// <summary>
    /// A path <see cref="Write"/> accepts: not blank, with a file name that is not blank, and no NUL character (Godot
    /// would cut the name there and write another file).
    /// </summary>
    internal static bool IsWritablePath(string path)
        => !string.IsNullOrWhiteSpace(path) && path.IndexOf('\0') < 0 && !string.IsNullOrWhiteSpace(path.GetFile());

    /// <summary>
    /// The whole file as text, read only up to <paramref name="maxBytes"/>: <see cref="Error.FileNotFound"/> when it does
    /// not exist, the open error when it cannot be read, <see cref="Error.ParameterRangeError"/> when it is longer (see
    /// <see cref="ReadBytes(string, long, out byte[])"/>). The text is decoded the way Godot's <c>get_as_text</c> does: a
    /// UTF-8 byte order mark at the start is skipped and the text ends at the first NUL byte.
    /// </summary>
    internal static Error Read(string path, long maxBytes, out string text)
    {
        text = null;
        var read = ReadBytes(path, maxBytes, out var bytes);
        if (read != Error.Ok) return read;
        int start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        int end = System.Array.IndexOf(bytes, (byte)0, start);
        if (end < 0) end = bytes.Length;
        text = System.Text.Encoding.UTF8.GetString(bytes, start, end - start);
        return Error.Ok;
    }

    /// <summary>
    /// The file's exact bytes, read only up to <paramref name="maxBytes"/>: <see cref="Error.FileNotFound"/> when it does
    /// not exist, the open error when it cannot be read, and <see cref="Error.ParameterRangeError"/> when it holds more.
    /// The file is read in pieces and at most <paramref name="maxBytes"/> + 1 bytes are taken, whatever length the system
    /// reports: a file that grows while it is read is still refused before it is all in memory. A piece Godot cannot
    /// read (it cannot allocate it, say) is that error, <see cref="Error.FileCantRead"/> if Godot gives none: never a
    /// shorter file.
    /// </summary>
    internal static Error ReadBytes(string path, long maxBytes, out byte[] bytes)
    {
        bytes = null;
        if (!FileAccess.FileExists(path)) return Error.FileNotFound;
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file == null) return FileAccess.GetOpenError();
        const long Piece = 1 << 20;
        var parts = new System.Collections.Generic.List<byte[]>();
        long total = 0;
        while (total <= maxBytes)
        {
            long want = System.Math.Min(Piece, maxBytes + 1 - total);
            var part = file.GetBuffer(Faults.TakeReadFailure(path) ? Faults.UnallocatableRead : want);
            if (part.Length > 0) { parts.Add(part); total += part.Length; }
            if (part.Length < want)
            {
                // The end of the file, or a piece Godot could not read: both give a short buffer (an empty one when Godot
                // cannot allocate the piece), and only the end of the file leaves FileEof as the file's error.
                var error = file.GetError();
                if (error != Error.FileEof) return error == Error.Ok ? Error.FileCantRead : error;
                break;
            }
        }
        if (total > maxBytes) return Error.ParameterRangeError;
        bytes = parts.Count == 1 ? parts[0] : new byte[total];
        if (parts.Count != 1)
        {
            long at = 0;
            foreach (var part in parts) { System.Buffer.BlockCopy(part, 0, bytes, (int)at, part.Length); at += part.Length; }
        }
        return Error.Ok;
    }

    /// <summary>
    /// A name beside <paramref name="path"/> that no file has: <c>&lt;file&gt;.&lt;8 hex digits&gt;.&lt;suffix&gt;</c>.
    /// A fresh name each time, so a temporary file never writes over a file of the user's (or a temporary file another
    /// save is still writing). Null in the unlikely case that every try is taken.
    /// </summary>
    internal static string FreeName(string path, string suffix)
    {
        for (int i = 0; i < 16; i++)
        {
            string name = $"{path}.{System.Random.Shared.Next():x8}.{suffix}";
            if (!FileAccess.FileExists(name) && !DirAccess.DirExistsAbsolute(ProjectSettings.GlobalizePath(name))) return name;
        }
        return null;
    }

    // Moves the finished temporary file over the target. Where the rename cannot replace an existing file, the target
    // is moved aside first and put back when the new file cannot take its place; it is never deleted before the new file
    // is in place, and if putting it back fails too, it stays recoverable in the moved-aside file.
    private static Error Replace(string source, string target, string path)
    {
        var moved = Faults.RenameOverExistingFails && FileAccess.FileExists(target) ? Error.Failed : DirAccess.RenameAbsolute(source, target);
        if (moved == Error.Ok || !FileAccess.FileExists(target)) return moved;

        string aside = FreeName(target, "old");
        if (aside == null || DirAccess.RenameAbsolute(target, aside) != Error.Ok) return moved;
        moved = Faults.SecondRenameFails ? Error.Failed : DirAccess.RenameAbsolute(source, target);
        if (moved == Error.Ok)
        {
            DirAccess.RemoveAbsolute(aside);
            return Error.Ok;
        }
        if (Faults.RestoreFails || DirAccess.RenameAbsolute(aside, target) != Error.Ok)
            GD.PushError($"[GodotEnhancedInput] {path} could not be replaced or put back; its previous content is in {aside}.");
        return moved;
    }

    // Creates the folder that holds path when it is missing; a failure is returned.
    private static Error MakeFolder(string path)
    {
        var folder = path.GetBaseDir();
        if (string.IsNullOrEmpty(folder)) return Error.Ok;
        var absolute = ProjectSettings.GlobalizePath(folder);
        return DirAccess.DirExistsAbsolute(absolute) ? Error.Ok : DirAccess.MakeDirRecursiveAbsolute(absolute);
    }

    // Writes the text to a new file and checks that all of it reached the file: the write's own result, the file's
    // error after flushing, and the bytes read back after it is closed (Godot buffers writes, so a full disk can show
    // only there). Anything short of the whole text is Error.FileCantWrite, never Ok.
    private static Error Store(string path, byte[] expected, int? limit)
    {
        using (var file = FileAccess.Open(path, FileAccess.ModeFlags.Write))
        {
            if (file == null) return FileAccess.GetOpenError();
            // Faults.WriteLimit stands in for a disk that fills up part way: the write "succeeds", but only that many bytes
            // reach the file, which only the check below can see.
            byte[] stored = limit is { } cut && cut < expected.Length ? expected[..cut] : expected;
            if (!file.StoreBuffer(stored)) return Error.FileCantWrite;
            file.Flush();
            if (file.GetError() is not (Error.Ok or Error.FileEof)) return Error.FileCantWrite;
        }
        return ReadBytes(path, expected.Length, out var written) == Error.Ok && written.AsSpan().SequenceEqual(expected) ? Error.Ok : Error.FileCantWrite;
    }

    /// <summary>
    /// Failures the tests inject where a real one cannot be made on demand on every platform (a full disk, a rename
    /// that cannot replace an existing file, as on some Windows setups). Off unless a test sets them; never set by the
    /// plugin.
    /// </summary>
    internal static class Faults
    {
        /// <summary>Only this many bytes of a write reach the file, though the write reports success.</summary>
        internal static int? WriteLimit;

        /// <summary>The rename of the new file over an existing target fails.</summary>
        internal static bool RenameOverExistingFails;

        /// <summary>After the target was moved aside, the rename of the new file into its place fails too.</summary>
        internal static bool SecondRenameFails;

        /// <summary>Putting the moved-aside target back fails.</summary>
        internal static bool RestoreFails;

        /// <summary>
        /// Only the writes that make a new file and never replace one (<c>replace: false</c>, which only backups use)
        /// are cut short as by <see cref="WriteLimit"/>, so a failed backup can be told from a failed save.
        /// </summary>
        internal static int? NewFileWriteLimit;

        /// <summary>
        /// The next read of a piece of this path asks Godot for <see cref="UnallocatableRead"/> bytes, more than any
        /// allocation can have, so Godot's own failure to allocate a piece happens (it gives an empty buffer), as when
        /// memory runs out. Once: cleared when it happens.
        /// </summary>
        internal static string FailNextReadOf;

        /// <summary>2^61 bytes: more than the address space of any platform Godot runs on.</summary>
        internal const long UnallocatableRead = 1L << 61;

        internal static bool TakeReadFailure(string path)
        {
            if (FailNextReadOf == null || FailNextReadOf != path) return false;
            FailNextReadOf = null;
            return true;
        }

        internal static void Reset()
        {
            WriteLimit = null;
            RenameOverExistingFails = false;
            SecondRenameFails = false;
            RestoreFails = false;
            NewFileWriteLimit = null;
            FailNextReadOf = null;
        }
    }
}
