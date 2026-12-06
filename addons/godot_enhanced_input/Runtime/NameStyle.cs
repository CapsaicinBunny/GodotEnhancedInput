using System.Collections.Generic;
using System.Text;

namespace GodotEnhancedInput;

/// <summary>
/// Turns identifiers (enum and control names such as "LeftShoulder", "TwoFingerDrag") into ids and display words.
/// The variants differ on purpose, since saved ids and shown labels depend on each; pick by the result wanted:
/// <list type="bullet">
/// <item><see cref="Snake"/>: lower-case words for icon keys and paths ("Page Up" → "page_up", "Paddle1" → "paddle1").</item>
/// <item><see cref="SnakeSeparateNumbers"/>: as above, with numbers as words of their own ("Paddle1" → "paddle_1"), for device layout control ids.</item>
/// <item><see cref="TitleWords"/>: words with capitals kept ("TwoFingerDrag" → "Two Finger Drag").</item>
/// <item><see cref="SentenceWords"/>: words in sentence case, acronyms kept ("HDHaptics" → "HD haptics").</item>
/// </list>
/// </summary>
internal static class NameStyle
{
    /// <summary>
    /// Lower-case words joined with underscores: "LeftShoulder" → "left_shoulder", "Page Up" → "page_up". A capital
    /// after a lower-case letter or digit starts a word; any run of other characters becomes one underscore; leading
    /// and trailing underscores are dropped. Digits stay with their word ("Paddle1" → "paddle1"). Null or empty gives
    /// an empty string.
    /// </summary>
    public static string Snake(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var result = new StringBuilder(text.Length + 4);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsLetterOrDigit(c))
            {
                if (char.IsUpper(c) && i > 0 && result.Length > 0 && result[^1] != '_' && (char.IsLower(text[i - 1]) || char.IsDigit(text[i - 1])))
                    result.Append('_');
                result.Append(char.ToLowerInvariant(c));
            }
            else if (result.Length > 0 && result[^1] != '_')
            {
                result.Append('_');
            }
        }
        return result.ToString().Trim('_');
    }

    /// <summary>
    /// Lower-case words joined with underscores, numbers as words of their own: "DpadUp" → "dpad_up", "Paddle1" →
    /// "paddle_1". A capital after anything but a capital starts a word, and so does a digit after anything but a
    /// digit; other characters are kept as they are (lower-cased). The device layouts' control ids use it.
    /// </summary>
    public static string SnakeSeparateNumbers(string name)
    {
        var text = new StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (char.IsUpper(c) && i > 0 && !char.IsUpper(name[i - 1])) text.Append('_');
            else if (char.IsDigit(c) && i > 0 && !char.IsDigit(name[i - 1])) text.Append('_');
            text.Append(char.ToLowerInvariant(c));
        }
        return text.ToString();
    }

    /// <summary>
    /// Words with their capitals kept and the first letter made one: "TwoFingerDrag" → "Two Finger Drag", "aim" →
    /// "Aim". A space goes before each capital that follows anything but a capital.
    /// </summary>
    public static string TitleWords(string name)
    {
        var text = new StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (i == 0) { text.Append(char.ToUpperInvariant(c)); continue; }
            if (char.IsUpper(c) && !char.IsUpper(name[i - 1])) text.Append(' ');
            text.Append(c);
        }
        return text.ToString();
    }

    /// <summary>
    /// Words in sentence case, acronyms kept: "TriggerRumble" → "Trigger rumble", "HDHaptics" → "HD haptics". A word
    /// starts at a capital after a lower-case letter, or at the last capital of a run followed by a lower-case letter;
    /// every word after the first is lower-cased at its start unless it is an acronym or a single letter.
    /// </summary>
    public static string SentenceWords(string name)
    {
        var words = new List<string>();
        int start = 0;
        for (int i = 1; i < name.Length; i++)
        {
            bool lowerToUpper = char.IsLower(name[i - 1]) && char.IsUpper(name[i]);
            bool acronymEnd = char.IsUpper(name[i - 1]) && char.IsUpper(name[i]) && i + 1 < name.Length && char.IsLower(name[i + 1]);
            if (!lowerToUpper && !acronymEnd) continue;
            words.Add(name[start..i]);
            start = i;
        }
        words.Add(name[start..]);
        for (int i = 1; i < words.Count; i++)
            if (words[i].Length > 1 && !char.IsUpper(words[i][1])) words[i] = char.ToLowerInvariant(words[i][0]) + words[i][1..];
        return string.Join(" ", words);
    }
}
