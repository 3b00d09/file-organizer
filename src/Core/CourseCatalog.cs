using System.Text.RegularExpressions;

namespace FileOrganizer.Core;

/// <summary>A university course found in the files, such as PHYS1234, also written as "Physics 1A".</summary>
public sealed record Course(string Code, string? Label)
{
    public string FolderName => Label ?? Code;

    /// <summary>The short part of the label, such as "1A".</summary>
    public string? Alias => Label?.Split(' ')[^1];
}

/// <summary>
/// Learns course codes from the whole collection. A code counts only if it appears in a file name,
/// or in at least two files, and those files also read like course material.
/// </summary>
public sealed partial class CourseCatalog
{
    public IReadOnlyList<Course> Courses { get; }

    private CourseCatalog(IReadOnlyList<Course> courses) => Courses = courses;

    public static readonly CourseCatalog Empty = new([]);

    /// <param name="files">The files to learn from.</param>
    /// <param name="known">
    /// Courses remembered from earlier runs. They keep their names, so a second run gives the same folders
    /// even though the files that explained them have already been moved.
    /// </param>
    public static CourseCatalog Learn(IEnumerable<FileFacts> files, IReadOnlyList<Course>? known = null)
    {
        known ??= [];
        var filesWithCode = new Dictionary<string, int>();
        var namedByFile = new HashSet<string>();
        var labelVotes = new Dictionary<(string Code, string Label), int>();

        foreach (var file in files)
        {
            var name = CleanName(file.Name);
            if (Evidence.Of(file, Categories.University).Strength < 3) continue;

            var nameCodes = Codes(name).ToHashSet();
            namedByFile.UnionWith(nameCodes);
            var text = file.FromPicture ? "" : file.Text; // one misread digit would invent a course
            foreach (var code in Codes(text).Concat(nameCodes).Distinct())
                filesWithCode[code] = filesWithCode.GetValueOrDefault(code) + 1;

            CollectLabels(name, 5, labelVotes);
            CollectLabels(text, 1, labelVotes);
        }

        var courses = filesWithCode
            .Where(c => c.Value >= 2 || namedByFile.Contains(c.Key))
            .Where(c => known.All(k => k.Code != c.Key))
            .Select(c => new Course(c.Key, labelVotes
                .Where(v => v.Key.Code == c.Key)
                .OrderByDescending(v => v.Value).ThenBy(v => v.Key.Label, StringComparer.Ordinal)
                .Select(v => v.Key.Label).FirstOrDefault()))
            .OrderBy(c => c.Code, StringComparer.Ordinal)
            .ToList();

        // Two new codes claiming one label means it can't be trusted for either. A remembered course keeps its label.
        var shared = courses.Where(c => c.Label is not null).GroupBy(c => c.Label)
            .Where(g => g.Count() > 1).Select(g => g.Key).Concat(known.Select(k => k.Label)).OfType<string>().ToHashSet();
        return new(courses
            .Select(c => c.Label is not null && shared.Contains(c.Label) ? c with { Label = null } : c)
            .Concat(known).OrderBy(c => c.Code, StringComparer.Ordinal).ToList());
    }

    internal static string CleanName(string fileName) =>
        Path.GetFileNameWithoutExtension(fileName).Replace('_', ' ');

    internal static IEnumerable<string> Codes(string text) => Code().Matches(text).Select(m => m.Value);

    // Links "Physics 1A" to a nearby "PHYS1234" when both start with the same subject.
    private static void CollectLabels(string text, int votes, Dictionary<(string, string), int> found)
    {
        var codes = Code().Matches(text);
        if (codes.Count == 0) return;
        foreach (Match label in Label().Matches(text))
        {
            var subject = label.Groups[1].Value;
            var nearest = codes
                .Where(c => c.Value.StartsWith(subject, StringComparison.OrdinalIgnoreCase))
                .Select(c => (c.Value, Gap: Math.Max(c.Index - (label.Index + label.Length), label.Index - (c.Index + c.Length))))
                .Where(c => c.Gap <= 40)
                .OrderBy(c => c.Gap).FirstOrDefault();
            if (nearest.Value is null) continue;
            var key = (nearest.Value, $"{subject} {label.Groups[2].Value}");
            found[key] = found.GetValueOrDefault(key) + votes;
        }
    }

    [GeneratedRegex(@"(?<![A-Za-z0-9])[A-Z]{4,8}\d{4}(?![A-Za-z0-9])")]
    private static partial Regex Code();

    [GeneratedRegex(@"(?<![A-Za-z0-9])([A-Z][a-z]{3,}) ?(\d[A-Z])(?![A-Za-z0-9])")]
    private static partial Regex Label();
}
