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
/// <c>&lt;file&gt;.format&lt;N&gt;.bak</c>): running an older build never destroys what a newer one saved. A file that is not one
/// of this format at all (damaged, say) is kept the same way, as <c>&lt;file&gt;.unreadable.bak</c>.</item>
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
    /// Writes <paramref name="text"/> (a file of this format) to <paramref name="path"/>. A file already there that is
    /// newer than this version reads, or is not a readable file of this format, is kept first as
    /// <c>&lt;path&gt;.format&lt;N&gt;.bak</c> or <c>&lt;path&gt;.unreadable.bak</c> (an existing backup is not replaced), with a
    /// warning: saving never destroys what this version could not read.
    /// </summary>
    internal Error Write(string path, string text, bool atomic = false)
    {
        string existing = null;
        var found = string.IsNullOrEmpty(path) ? Error.FileNotFound : TextFiles.Read(path, out existing);
        if (found == Error.OutOfMemory)   // too large to read: not this format's, so kept as it is
        {
            string backup = $"{path}.unreadable.bak";
            if (!FileAccess.FileExists(backup))
            {
                var copied = DirAccess.CopyAbsolute(ProjectSettings.GlobalizePath(path), ProjectSettings.GlobalizePath(backup));
                if (copied != Error.Ok) return copied;
            }
        }
        else if (found == Error.Ok)
        {
            var status = Read(existing, out _, out int written, out _);
            string backup = status switch
            {
                SavedJsonStatus.Newer => $"{path}.format{written}.bak",
                SavedJsonStatus.NotJson or SavedJsonStatus.NotThisFormat when existing.Trim().Length > 0 => $"{path}.unreadable.bak",
                _ => null,
            };
            if (backup != null && !FileAccess.FileExists(backup))
            {
                var kept = TextFiles.Write(backup, existing);
                if (kept != Error.Ok) return kept;   // nothing is overwritten that could not be kept
                GD.PushWarning($"[GodotEnhancedInput] {path} held {Noun} this version cannot read; it was kept as {backup} before saving over it.");
            }
        }
        return TextFiles.Write(path, text, atomic);
    }

    // An object read from text is built when first read: one that repeats a key throws then (ArgumentException), not
    // when the text is parsed.
    internal static bool HasUniqueKeys(JsonObject json)
    {
        try { _ = json.Count; return true; }
        catch (ArgumentException) { return false; }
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
