using FileOrganizer.Core;

namespace FileOrganizer.Engine;

/// <summary>Turns the sorter's evidence into one short sentence.</summary>
public static class Explain
{
    public static string Why(Suggestion suggestion)
    {
        var first = suggestion.Reasons.FirstOrDefault();
        if (first is null) return "";
        if (first.StartsWith("goes with ") || first.StartsWith("it")) return char.ToUpperInvariant(first[0]) + first[1..];

        static List<string> Words(Suggestion s, string start) => s.Reasons
            .Where(r => r.StartsWith(start)).Select(r => r[start.Length..].Trim('"')).Take(3).ToList();
        var inText = Words(suggestion, "text has ");
        var inName = Words(suggestion, "name has ");
        return (inName.Count, inText.Count) switch
        {
            ( > 0, > 0) => $"The name says {List(inName)}, and it mentions {List(inText)}",
            ( > 0, _) => $"The name says {List(inName)}",
            (_, > 0) => $"Mentions {List(inText)}",
            _ => "",
        };
    }

    /// <summary>Why a file was left alone.</summary>
    public static string WhyNot(PlanItem item) => item.StaysBecause ?? item.Outcome switch
    {
        Outcome.Settled => Why(item.Suggestion),
        Outcome.Private => $"May contain {(item.Suggestion.Sensitive == "private key" ? "a private key" : item.Suggestion.Sensitive)}, so it stays put",
        Outcome.Ignored => $"It fits \"{item.IgnoredFolder}\", which you chose to ignore",
        Outcome.Linked => $"Works together with \"{item.WorksWith}\", so it stays put",
        Outcome.Unreadable => $"Couldn't tell: {item.Suggestion.File.Problem}",
        _ when item.Score > 0 => $"Maybe {string.Join(" / ", item.Suggestion.Path)}, but not sure enough",
        _ => "No clear clues",
    };

    private static string List(List<string> words) => words.Count == 1
        ? $"\"{words[0]}\""
        : string.Join(", ", words.SkipLast(1).Select(w => $"\"{w}\"")) + $" and \"{words[^1]}\"";
}
