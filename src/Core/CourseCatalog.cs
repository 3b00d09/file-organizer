using System.Text.RegularExpressions;

namespace FileOrganizer.Core;

/// <summary>A university course found in the files, such as PHYS1234, also written as "Physics 1A".</summary>
public sealed record Course(string Code, string? Label)
{
    public string FolderName => Label ?? Code;

    /// <summary>The short part of the label, such as "1A".</summary>
    public string? Alias => Label?.Split(' ')[^1];

    /// <summary>"Mathematics" or "Programming" if the course is clearly about that, or null. Its folder goes inside that one.</summary>
    public string? Subject { get; init; }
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
    public static CourseCatalog Learn(IReadOnlyCollection<FileFacts> files, IReadOnlyList<Course>? known = null)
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
            .Concat(known).OrderBy(c => c.Code, StringComparer.Ordinal).Select(c => c with { Subject = SubjectOf(c, files) }).ToList());
    }

    // How codes and names of courses start. Other courses can be full of maths or code without being about it, so
    // their files say nothing about their subject.
    private static readonly string[] Maths = ["math", "algebra", "calculus"];
    private static readonly string[] Coding = ["prog", "java", "pyth"];
    private static readonly string[] Computing = ["comp", "csci", "cosc", "soft", "info"];
    private static readonly string[] Others =
    [
        "phys", "astr", "chem", "biol", "bioc", "gene", "medi", "nurs", "psyc", "neur", "stat", "data", "econ", "acco", "accf", "acct", "fina", "busi", "mana", "mgmt", "mark",
        "engi", "engg", "engr", "elec", "eeen", "mech", "civi", "aero", "robo", "arch", "geog", "geol", "eart", "envi", "ocea", "hist", "phil", "poli", "soci", "educ", "lawl", "musi",
        "engl", "ling", "lite", "arts", "desi", "stud",
    ];

    /// <summary>The subject by the course's code or name, or else by what most of its files are about.</summary>
    private static string? SubjectOf(Course course, IReadOnlyCollection<FileFacts> files)
    {
        bool Starts(string[] with) => with.Any(s => course.Code.StartsWith(s, StringComparison.OrdinalIgnoreCase) || course.Label?.StartsWith(s, StringComparison.OrdinalIgnoreCase) == true);
        if (Starts(Maths)) return Categories.Mathematics.Name;
        if (Starts(Coding)) return Categories.Programming.Name;
        if (Starts(Others)) return null;

        var own = files.Where(f => !f.FromPicture && (Codes(CleanName(f.Name)).Contains(course.Code) || Codes(f.Text).Contains(course.Code)
            || (course.Label is { } label && (f.Name.Contains(label, StringComparison.OrdinalIgnoreCase) || f.Text.Contains(label, StringComparison.OrdinalIgnoreCase))))).ToList();
        if (own.Count < 2) return null;
        var about = own.Select(f => (Maths: Evidence.Of(f, Categories.Mathematics.Terms).Strength, Coding: Evidence.Of(f, Categories.Programming.Terms).Strength)).ToList();
        bool Most(Func<(double Maths, double Coding), bool> clear) => about.Count(clear) * 2 > own.Count;
        if (Most(a => a.Coding >= ClearSubject && a.Coding > a.Maths * 1.5)) return Categories.Programming.Name;
        return !Starts(Computing) && Most(a => a.Maths >= ClearSubject && a.Maths > a.Coding * 1.5) ? Categories.Mathematics.Name : null;
    }

    /// <summary>More than one clue, so a passing mention of Python or an integral doesn't count.</summary>
    private const double ClearSubject = 5;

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
