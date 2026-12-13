using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

namespace GodotEnhancedInput;

/// <summary>How reading a saved JSON file's envelope went (<see cref="SavedJsonFormat.Read"/>).</summary>
internal enum SavedJsonStatus
{
    /// <summary>Read, and brought up to the current format: the root is ready for the format's reader.</summary>
    Read,
    /// <summary>Not JSON text (or none at all).</summary>
    NotJson,
    /// <summary>JSON, but not a file of this format: not an object, a key repeated at the top, a required part missing, or no usable format number.</summary>
    NotThisFormat,
    /// <summary>Written by a newer version, in a format this one does not know: refused, and never overwritten without a backup.</summary>
    Newer,
    /// <summary>Written in a format older than the oldest this version still migrates.</summary>
    TooOld,
}

/// <summary>
/// One JSON format the plugin saves (a profile, a recording, a touch layout, a profiler trace...): its name, current
/// format number, the oldest number it still reads, and the steps that bring an older file up to the current one. Every
/// reader starts with <see cref="Read"/>, and every writer that replaces a file goes through <see cref="Write"/>, so the
/// rules are the same for all of them:
/// <list type="bullet">
/// <item>A file of an older format is migrated step by step (format N to N+1, in place) before the reader sees it, so a
/// reader only ever knows the current format. A file older than <see cref="Oldest"/> is refused.</item>
/// <item>A file of a newer format is refused, not guessed at, and a save over it keeps it first (as
/// <c>&lt;file&gt;.format&lt;N&gt;.bak</c>, or <c>.format&lt;N&gt;.2.bak</c> and on when a different backup has that name): running an
/// older build never destroys what a newer one saved. A file too old to read, or not one of this format at all
/// (damaged, say), is kept the same way (<c>&lt;file&gt;.unreadable.bak</c> for the latter).</item>
/// </list>
/// Changing what a format writes means raising <see cref="Current"/> and adding the migration from the number before;
/// the compatibility tests fail until every number from <see cref="Oldest"/> on has a migration and a fixture.
/// </summary>
internal sealed class SavedJsonFormat
{
    /// <summary>The format's name, as the compatibility fixtures name their files ("profile" for profile.json).</summary>
    internal string Name { get; }

    /// <summary>What a file of the format is, for messages ("an input profile").</summary>
    internal string Noun { get; }

    /// <summary>The format number written now.</summary>
    internal int Current { get; }

    /// <summary>The oldest format number still read (migrated up to <see cref="Current"/>).</summary>
    internal int Oldest { get; }

    /// <summary>The number a file without one is taken as (the first format, often), or null when such a file is not one of this format.</summary>
    internal int? Unnumbered { get; }

    /// <summary>A top-level key every file of this format has, or null.</summary>
    internal string RequiredKey { get; }

    /// <summary>The migrations, by the number they upgrade from: Migrations[N] turns a format-N root into format N+1, in place.</summary>
    internal IReadOnlyDictionary<int, Action<JsonObject>> Migrations { get; }

    internal SavedJsonFormat(string name, string noun, int current, int oldest, int? unnumbered, string requiredKey,
                             Dictionary<int, Action<JsonObject>> migrations = null)
    {
        Name = name;
        Noun = noun;
        Current = current;
        Oldest = oldest;
        Unnumbered = unnumbered;
        RequiredKey = requiredKey;
        Migrations = migrations ?? new Dictionary<int, Action<JsonObject>>();
    }

    /// <summary>
    /// Parses <paramref name="text"/> as a file of this format and migrates it to <see cref="Current"/>.
    /// <paramref name="written"/> is the format number the file had (0 when it has none that counts);
    /// <paramref name="problem"/> says why it was not read.
    /// </summary>
    internal SavedJsonStatus Read(string text, out JsonObject root, out int written, out string problem)
    {
        root = null;
        written = 0;
        problem = null;
        JsonNode parsed;
        try { parsed = JsonNode.Parse(text ?? string.Empty); }
        catch (JsonException e)
        {
            problem = $"not JSON: {e.Message}";
            return SavedJsonStatus.NotJson;
        }
        if (parsed is not JsonObject obj)
        {
            problem = $"not {Noun} (not a JSON object)";
            return SavedJsonStatus.NotThisFormat;
        }
        if (!HasUniqueKeys(obj))
        {
            problem = $"not {Noun} (a key is repeated)";
            return SavedJsonStatus.NotThisFormat;
        }
        if (!HasReadableText(obj))
        {
            problem = "not JSON: a key or string holds a broken escape (a lone UTF-16 surrogate)";
            return SavedJsonStatus.NotJson;
        }
        if (RequiredKey != null && !obj.ContainsKey(RequiredKey))
        {
            problem = $"not {Noun} (no \"{RequiredKey}\")";
            return SavedJsonStatus.NotThisFormat;
        }
        // A whole number may be written as 3.0 (GDScript's JSON).
        if (obj["format"] is null && Unnumbered is { } assumed) written = assumed;
        else if (!JsonIO.TryWholeNumber(obj["format"], out written))
        {
            written = 0;
            problem = $"not {Noun} (no format number)";
            return SavedJsonStatus.NotThisFormat;
        }
        if (written > Current)
        {
            problem = $"{Name} format {written} is not supported (this version reads up to {Current})";
            return SavedJsonStatus.Newer;
        }
        if (written < Oldest)
        {
            problem = $"{Name} format {written} is not supported (this version reads {(Oldest <= 1 ? "up to " : $"{Oldest} to ")}{Current})";
            return SavedJsonStatus.TooOld;
        }
        for (int from = written; from < Current; from++)
        {
            if (!Migrations.TryGetValue(from, out var migrate))
            {
                problem = $"{Name} format {from} has no migration to {from + 1}";
                return SavedJsonStatus.TooOld;
            }
            migrate(obj);
        }
        obj["format"] = Current;
        root = obj;
        return SavedJsonStatus.Read;
    }


    /// <summary>
    /// Writes <paramref name="text"/> (a file of this format) to <paramref name="path"/>. A file already there that this
    /// version cannot read (newer, older than <see cref="Oldest"/>, damaged, or too large to read) is kept first, with a
    /// warning, as <c>&lt;path&gt;.format&lt;N&gt;.bak</c> or <c>&lt;path&gt;.unreadable.bak</c>; when a different backup already has
    /// that name, the next free <c>.2.bak</c>, <c>.3.bak</c>... is used, so no earlier backup is replaced either. A file that
    /// cannot be read or kept is not overwritten: the error is returned and nothing changes. Saving never destroys what
    /// this version could not read.
    /// </summary>
    internal Error Write(string path, string text, bool atomic = false)
    {
        if (string.IsNullOrEmpty(path) || !FileAccess.FileExists(path)) return TextFiles.Write(path, text, atomic);
        var found = TextFiles.Read(path, out string existing);
        if (found == Error.OutOfMemory)   // too large to read: not this format's, so copied as it is
        {
            string backup = FreeBackup($"{path}.unreadable", null);
            if (backup == null) return Error.AlreadyExists;
            var copied = DirAccess.CopyAbsolute(ProjectSettings.GlobalizePath(path), ProjectSettings.GlobalizePath(backup));
            if (copied != Error.Ok) return copied;
            Warn(path, backup);
        }
        else if (found != Error.Ok) return found;   // there but unreadable (no permission, say): not overwritten blind
        else
        {
            var status = Read(existing, out _, out int written, out _);
            string stem = status switch
            {
                SavedJsonStatus.Newer or SavedJsonStatus.TooOld => $"{path}.format{written}",
                SavedJsonStatus.NotJson or SavedJsonStatus.NotThisFormat when existing.Trim().Length > 0 => $"{path}.unreadable",
                _ => null,
            };
            if (stem != null)
            {
                string backup = FreeBackup(stem, existing);
                if (backup == null) return Error.AlreadyExists;
                if (!FileAccess.FileExists(backup))   // else that backup holds this same text already
                {
                    var kept = TextFiles.Write(backup, existing);
                    if (kept != Error.Ok) return kept;   // nothing is overwritten that could not be kept
                    Warn(path, backup);
                }
            }
        }
        return TextFiles.Write(path, text, atomic);
    }

    /// <summary>The most backups kept of one file under one name (<c>.bak</c>, <c>.2.bak</c> ... ) before a save is refused.</summary>
    internal const int MaxBackups = 100;

    // The backup to keep a file in: a backup that already holds exactly this text (nothing more to keep), or the first
    // free name. Null when every name is taken by a different backup: the caller refuses to save rather than lose one.
    private static string FreeBackup(string stem, string text)
    {
        for (int n = 1; n <= MaxBackups; n++)
        {
            string name = n == 1 ? $"{stem}.bak" : $"{stem}.{n.ToString(System.Globalization.CultureInfo.InvariantCulture)}.bak";
            if (!FileAccess.FileExists(name)) return name;
            if (text != null && TextFiles.Read(name, out string kept) == Error.Ok && kept == text) return name;
        }
        return null;
    }

    private void Warn(string path, string backup)
        => GD.PushWarning($"[GodotEnhancedInput] {path} held {Noun} this version cannot read; it was kept as {backup} before saving over it.");

    // An object read from text is built when first read: one that repeats a key throws then (ArgumentException), not
    // when the text is parsed.
    internal static bool HasUniqueKeys(JsonObject json)
    {
        try { _ = json.Count; return true; }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }   // a key that is not text (HasReadableText)
    }

    // Every key and string of a parsed file, read once: the parser accepts an escape of half a UTF-16 pair ("\ud800"),
    // and reading it later throws (InvalidOperationException). Checked here, it is a damaged file rather than an
    // exception out of a reader. An object that repeats a key is left to the reader, which skips that entry.
    internal static bool HasReadableText(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                try { _ = obj.Count; }
                catch (ArgumentException) { return true; }
                catch (InvalidOperationException) { return false; }
                foreach (var pair in obj)
                    if (!HasReadableText(pair.Value)) return false;
                return true;
            case JsonArray array:
                foreach (var item in array)
                    if (!HasReadableText(item)) return false;
                return true;
            case JsonValue value when value.GetValueKind() == System.Text.Json.JsonValueKind.String:
                try { _ = value.GetValue<string>(); return true; }
                catch (InvalidOperationException) { return false; }
            default:
                return true;
        }
    }
}

/// <summary>
/// Every JSON format the plugin writes, in one list: the compatibility tests walk it, so a new format is checked
/// (migrations, fixtures, newer files, hostile input) the moment it is listed here. <see cref="Entry.Load"/> and
/// <see cref="Entry.Save"/> are the format's public reader and writer; a format that is only ever written (a capture,
/// a diagnostics report) has neither, and is listed so its number is tracked too.
/// </summary>
internal static class SavedJsonFormats
{
    /// <summary>A format and the public calls that read and write it.</summary>
    internal sealed record Entry(SavedJsonFormat Format, Func<string, object> Load, Func<object, string> ToJson, Func<object, string, Error> Save);

    internal static readonly SavedJsonFormat ProfileJson = new("profile", "an input profile", InputProfile.FormatVersion, oldest: 1, unnumbered: null, requiredKey: null);

    internal static readonly SavedJsonFormat RecordingJson = new("recording", "an input recording", InputRecording.FormatVersion, oldest: 3, unnumbered: null, requiredKey: "ticks");

    internal static readonly SavedJsonFormat TouchLayoutJson = new("touch_layout", "a touch layout", 1, oldest: 1, unnumbered: null, requiredKey: null);

    internal static readonly SavedJsonFormat ProfilerTraceJson = new("profiler_trace", "a profiler trace", 2, oldest: 2, unnumbered: null, requiredKey: "frames");

    internal static readonly SavedJsonFormat CaptureJson = new("capture", "an input capture", 1, oldest: 1, unnumbered: null, requiredKey: "channels");

    internal static readonly SavedJsonFormat DiagnosticsReportJson = new("diagnostics_report", "a diagnostics report", 2, oldest: 2, unnumbered: null, requiredKey: null);

    /// <summary>Every format, with its reader and writer where it has them.</summary>
    internal static IReadOnlyList<Entry> All { get; } = new Entry[]
    {
        new(ProfileJson, text => InputProfile.FromJson(text), o => ((InputProfile)o).ToJson(), (o, path) => ((InputProfile)o).Save(path)),
        new(RecordingJson, InputRecording.FromJson, o => ((InputRecording)o).ToJson(), (o, path) => ((InputRecording)o).Save(path)),
        new(TouchLayoutJson, TouchLayout.FromJson, o => ((TouchLayout)o).ToJson(), (o, path) => ((TouchLayout)o).SaveJson(path)),
        new(ProfilerTraceJson, text => InputProfiler.FromJson(text), o => ((InputProfiler)o).ToJson(), null),
        new(CaptureJson, null, null, null),
        new(DiagnosticsReportJson, null, null, null),
    };
}
