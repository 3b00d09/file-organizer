namespace FileOrganizer.Core;

/// <summary>How strongly a file matches something, and the known phrases that matched.</summary>
public readonly record struct Evidence(double Strength, IReadOnlyList<string> Reasons)
{
    public static readonly Evidence None = new(0, []);

    /// <summary>
    /// A phrase in the file name counts more than one in the text. Repeats help a little, up to double,
    /// so one word used constantly can't outweigh several different clues.
    /// </summary>
    public static Evidence Of(FileFacts file, Term[] terms)
    {
        var name = TextMatcher.NormalizeName(file.Name);
        var text = TextMatcher.Normalize(file.Text);
        double strength = 0;
        var reasons = new List<(double Points, string Reason)>();
        foreach (var term in terms)
        {
            var inName = TextMatcher.Count(name, term.Phrase) > 0;
            var inText = TextMatcher.Count(text, term.Phrase);
            var points = (inName ? term.Weight * 2 : 0) + (inText > 0 ? term.Weight * Repeats(inText) : 0);
            if (points == 0) continue;
            strength += points;
            reasons.Add((points, inName ? $"name has \"{term.Phrase}\"" : $"text has \"{term.Phrase}\""));
        }
        return new(strength, reasons.OrderByDescending(r => r.Points).Select(r => r.Reason).ToList());
    }

    internal static double Repeats(int count) => 1 + 0.5 * Math.Min(Math.Log2(count), 2);
}
