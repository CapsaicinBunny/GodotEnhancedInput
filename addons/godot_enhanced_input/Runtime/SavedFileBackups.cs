using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// Saving over a file this version cannot read keeps that file first, so running an older build never destroys what
/// a newer one saved, and a damaged file stays for whoever wants to look at it. Only the saved JSON formats the plugin
/// reads back (<see cref="SavedJsonFormats"/>) are checked; input captures and diagnostics reports are exports, never
/// read, and are replaced as they are.
/// <para>
/// A file of a newer format number is kept as <c>&lt;file&gt;.format&lt;N&gt;.bak</c>, any other unreadable file as
/// <c>&lt;file&gt;.unreadable.bak</c>; when that name already holds different content, the next free one of
/// <c>.2.bak</c> ... <c>.100.bak</c> is used. A backup is the file's exact bytes, written through the same verified
/// safe writer as every save (<see cref="TextFiles.WriteBytes"/>), never over another backup, and never deleted: a
/// file already kept under one of those names (the same bytes) is not kept again. When the backup cannot be written,
/// or all 100 names hold other content, the save is refused and the file stays as it was.
/// </para>
/// This is separate from the safe writer: <see cref="TextFiles.Write"/> works the same without it.
/// </summary>
internal static class SavedFileBackups
{
    /// <summary>The most backups kept of one file under one name (<c>.bak</c>, <c>.2.bak</c> ... ) before a save is refused.</summary>
    internal const int MaxBackups = 100;

    /// <summary>
    /// Saves <paramref name="text"/> to <paramref name="path"/> through <see cref="TextFiles.Write"/>, after keeping the
    /// file there when <paramref name="format"/> says this version cannot read it. Any error of keeping it is returned
    /// and nothing is written.
    /// </summary>
    internal static Error Save(SavedJsonFormat format, string path, string text)
    {
        if (!TextFiles.IsWritablePath(path)) return Error.InvalidParameter;
        if (format.IsTooLarge(text))
        {
            // Never written: the plugin would not read it back. Whatever is at the path stays as it was.
            GD.PushError($"[GodotEnhancedInput] {format.Noun} larger than {format.MaxSize} (the most this version reads back) was not saved to {path}; the file there was left as it was.");
            return Error.ParameterRangeError;
        }
        var kept = KeepIfUnreadable(format, path);
        return kept != Error.Ok ? kept : TextFiles.Write(path, text);
    }

    /// <summary>
    /// Keeps the file at <paramref name="path"/> when this version cannot read it; Ok when there is no file, it is
    /// readable, or it is already kept. A file that exists but cannot be opened is that error: it is not saved over.
    /// </summary>
    internal static Error KeepIfUnreadable(SavedJsonFormat format, string path)
    {
        if (!FileAccess.FileExists(path)) return Error.Ok;
        var read = TextFiles.ReadBytes(path, format.MaxBytes, out var bytes);
        if (read == Error.ParameterRangeError)
        {
            // Too large to keep a copy of (it is not read into memory): not saved over, so nothing is lost.
            GD.PushError($"[GodotEnhancedInput] {path} holds a file larger than {format.MaxSize}, more than this version reads as {format.Noun}; it was not saved over. Move it away to save there.");
            return read;
        }
        if (read != Error.Ok) return read;
        var status = format.Open(System.Text.Encoding.UTF8.GetString(bytes), out _, out int number, out _);
        if (status == SavedJsonStatus.Ok) return Error.Ok;

        string stem = status == SavedJsonStatus.Newer
            ? $"{path}.format{number.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
            : $"{path}.unreadable";
        string free = null;
        for (int n = 1; n <= MaxBackups; n++)
        {
            string name = n == 1 ? $"{stem}.bak" : $"{stem}.{n.ToString(System.Globalization.CultureInfo.InvariantCulture)}.bak";
            if (!FileAccess.FileExists(name))
            {
                free ??= name;
                continue;
            }
            if (TextFiles.ReadBytes(name, bytes.Length, out var held) == Error.Ok && held.AsSpan().SequenceEqual(bytes)) return Error.Ok;   // already kept
        }
        if (free == null)
        {
            GD.PushError($"[GodotEnhancedInput] {path} holds {format.Noun} this version cannot read, and all {MaxBackups} backup names beside it hold other files; it was not saved over. Move the backups away to save there.");
            return Error.AlreadyExists;
        }
        var written = TextFiles.WriteBytes(free, bytes, replace: false);
        if (written != Error.Ok)
        {
            GD.PushError($"[GodotEnhancedInput] {path} holds {format.Noun} this version cannot read, and keeping it as {free} failed ({written}); it was not saved over.");
            return written;
        }
        GD.PushWarning($"[GodotEnhancedInput] {path} held {format.Noun} this version cannot read; it was kept as {free} before saving over it.");
        return Error.Ok;
    }
}
