using System;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GodotEnhancedInput;

/// <summary>
/// What the first check of a saved JSON file found (<see cref="SavedJsonFormat.Open"/>): whether its envelope is one
/// this version reads. Everything inside the envelope is checked by the format's own reader.
/// </summary>
internal enum SavedJsonStatus
{
    /// <summary>A JSON object of this kind, with a format number this version reads.</summary>
    Ok,

    /// <summary>Not JSON (empty, truncated, a byte order mark, comments, trailing text...).</summary>
    NotJson,

    /// <summary>JSON, but not an object of this kind (an array, a number, an object without the format's own key).</summary>
    NotThisKind,

    /// <summary>The object repeats a key.</summary>
    RepeatedKey,

    /// <summary>No format number, or one that is not a whole number.</summary>
    NoFormat,

    /// <summary>A format number newer than this version reads: written by a later version.</summary>
    Newer,

    /// <summary>A format number older than this version reads (an earlier pre-release format, or 0 or less).</summary>
    Older,
}

/// <summary>
/// One saved JSON format the plugin reads back: its name, the format number it writes, and the oldest it still reads.
/// <see cref="Open"/> is the one check every such reader starts with (the JSON parses, the top level is an object of
/// this kind with no repeated key, and its format number is in range); each reader then reads its own content.
/// <para>
/// No format has a migration yet: every format's oldest readable number is its current one (files saved by alphas
/// and betas are not kept readable; compatibility starts at 1.0.0-rc.1). When a released format changes, its number
/// goes up and the reader upgrades the older one, keeping <see cref="Oldest"/> where it was.
/// </para>
/// </summary>
internal sealed class SavedJsonFormat
{
    internal SavedJsonFormat(string name, string noun, int current, int oldest, string requiredKey = null)
    {
        Name = name;
        Noun = noun;
        Current = current;
        Oldest = oldest;
        RequiredKey = requiredKey;
    }

    /// <summary>The format's short name, for messages ("profile", "recording"...).</summary>
    internal string Name { get; }

    /// <summary>What the file holds, with its article, for messages ("an input profile", "a recording"...).</summary>
    internal string Noun { get; }

    /// <summary>The format number this version writes, and the newest it reads.</summary>
    internal int Current { get; }

    /// <summary>The oldest format number this version reads.</summary>
    internal int Oldest { get; }

    /// <summary>A key every file of this format has at the top level (null: none besides the format number).</summary>
    internal string RequiredKey { get; }

    /// <summary>
    /// Checks the envelope of <paramref name="text"/>. On <see cref="SavedJsonStatus.Ok"/>, <paramref name="root"/> is the
    /// top-level object and <paramref name="format"/> its format number; otherwise <paramref name="problem"/> says what
    /// is wrong, and <paramref name="format"/> is the number the file holds when it has one (for
    /// <see cref="SavedJsonStatus.Newer"/> and <see cref="SavedJsonStatus.Older"/>).
    /// </summary>
    internal SavedJsonStatus Open(string text, out JsonObject root, out int format, out string problem)
    {
        root = null;
        format = 0;
        JsonNode parsed;
        try { parsed = JsonNode.Parse(text ?? string.Empty); }
        catch (JsonException e)
        {
            problem = $"not JSON: {e.Message}";
            return SavedJsonStatus.NotJson;
        }
        if (parsed is not JsonObject obj)
        {
            problem = $"not {Noun}";
            return SavedJsonStatus.NotThisKind;
        }
        if (!HasUniqueKeys(obj))
        {
            problem = $"not {Noun} (a key is repeated)";
            return SavedJsonStatus.RepeatedKey;
        }
        if (!JsonIO.TryWholeNumber(obj["format"], out format))
        {
            problem = $"not {Noun} (no format number)";
            return SavedJsonStatus.NoFormat;
        }
        if (format > Current || format < Oldest)
        {
            problem = $"{Name} format {format} is not supported (this version reads {(Oldest <= 1 ? "up to " : $"{Oldest} to ")}{Current})";
            return format > Current ? SavedJsonStatus.Newer : SavedJsonStatus.Older;
        }
        if (RequiredKey != null && obj[RequiredKey] == null)
        {
            problem = $"not {Noun} (no \"{RequiredKey}\")";
            return SavedJsonStatus.NotThisKind;
        }
        root = obj;
        problem = null;
        return SavedJsonStatus.Ok;
    }

    /// <summary>
    /// Whether no key of <paramref name="json"/> is repeated. An object read from text is built when first read: one
    /// that repeats a key throws then (<see cref="ArgumentException"/>), not when the text is parsed.
    /// </summary>
    internal static bool HasUniqueKeys(JsonObject json)
    {
        try { _ = json.Count; return true; }
        catch (ArgumentException) { return false; }
    }
}

/// <summary>The saved JSON formats the plugin reads back. Input captures and diagnostics reports are written, never read.</summary>
internal static class SavedJsonFormats
{
    internal static readonly SavedJsonFormat Profile = new("profile", "an input profile", InputProfile.FormatVersion, oldest: 1);
    internal static readonly SavedJsonFormat Recording = new("recording", "an input recording", InputRecording.FormatVersion, oldest: InputRecording.FormatVersion, requiredKey: "ticks");
    internal static readonly SavedJsonFormat TouchLayout = new("touch layout", "a touch layout", GodotEnhancedInput.TouchLayout.FormatVersion, oldest: GodotEnhancedInput.TouchLayout.FormatVersion);
    internal static readonly SavedJsonFormat ProfilerTrace = new("profiler trace", "a profiler trace", InputProfiler.FormatVersion, oldest: InputProfiler.FormatVersion, requiredKey: "frames");

    /// <summary>Every format above, for the tests that walk them all.</summary>
    internal static readonly SavedJsonFormat[] All = [Profile, Recording, TouchLayout, ProfilerTrace];
}
