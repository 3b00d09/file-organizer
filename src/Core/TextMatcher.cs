using System.Text;
using System.Text.RegularExpressions;

namespace FileOrganizer.Core;

/// <summary>Whole-word phrase matching on simplified text.</summary>
public static partial class TextMatcher
{
    /// <summary>Lowercase, with everything except letters and digits turned into single spaces.</summary>
    public static string Normalize(string text)
    {
        var result = new StringBuilder(text.Length + 2).Append(' ');
        foreach (var c in text)
        {
            if (char.IsLetterOrDigit(c)) result.Append(char.ToLowerInvariant(c));
            else if (result[^1] != ' ') result.Append(' ');
        }
        if (result[^1] != ' ') result.Append(' ');
        return result.ToString();
    }

    /// <summary>Like Normalize, but also splits names such as MeetingNotes into words.</summary>
    public static string NormalizeName(string fileName) => SplitWords(Path.GetFileNameWithoutExtension(fileName));

    /// <summary>The same for names without a file extension, such as folders.</summary>
    public static string SplitWords(string name) => Normalize(CamelCase().Replace(name, " "));

    public static int Count(string normalized, string phrase)
    {
        var needle = " " + phrase + " ";
        int count = 0, at = 0;
        while ((at = normalized.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
        {
            count++;
            at += needle.Length - 1; // keep the trailing space, since it may start the next match
        }
        return count;
    }

    [GeneratedRegex(@"(?<=[a-z])(?=[A-Z])|(?<=\d)(?=[A-Z][a-z])")]
    private static partial Regex CamelCase();
}
