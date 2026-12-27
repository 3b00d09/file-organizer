using System.Diagnostics;
using System.Text;
using FileOrganizer.Analysis;
using FileOrganizer.Core;
using FileOrganizer.Platform;

/// <summary>Where each loose file in a folder should go. Creating a plan only reads files.</summary>
internal sealed class Plan
{
    private sealed record Item(string Path, FileIdentity? Identity, Suggestion Suggestion, Outcome Outcome, IReadOnlyList<string> Target, int Score);

    private IReadOnlyList<Item> _items = [];
    private IReadOnlyList<Course> _courses = [];
    private int _skipped, _threshold;
    private TimeSpan _time;

    public required string Folder { get; init; }
    public required string Mode { get; init; }
    public string? Csv { get; private init; }

    public IEnumerable<(string Code, string? Label)> Courses => _courses.Select(c => (c.Code, c.Label));

    public IEnumerable<PlannedMove> Moves => _items
        .Where(i => i.Outcome == Outcome.Sorted && i.Identity is not null)
        .Select(i => new PlannedMove(i.Path, i.Identity!, i.Target));

    public static Plan Create(string[] args, bool allowCsv, IReadOnlyList<(string Code, string? Label)> knownCourses)
    {
        string? folder = null, csv = null;
        var mode = "balanced";
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--mode" && i + 1 < args.Length) mode = args[++i].ToLowerInvariant();
            else if (allowCsv && args[i] == "--csv" && i + 1 < args.Length) csv = Path.GetFullPath(args[++i]);
            else if (folder is null && !args[i].StartsWith("--")) folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[i]));
            else throw new UserError($"Didn't understand \"{args[i]}\".");
        }
        if (folder is null) throw new UserError("Say which folder to use.");
        if (!Directory.Exists(folder)) throw new UserError($"Folder not found: {folder}");
        var threshold = mode switch
        {
            "conservative" => 90, "balanced" => 80, "aggressive" => 65,
            _ => throw new UserError("The mode must be conservative, balanced, or aggressive."),
        };
        if (csv is not null && File.Exists(csv)) throw new UserError($"That report already exists, so it was left alone: {csv}");
        if (csv is not null && string.Equals(Path.GetDirectoryName(csv), folder, StringComparison.OrdinalIgnoreCase))
            throw new UserError("Save the report outside the folder being checked.");

        var timer = Stopwatch.StartNew();
        var all = new DirectoryInfo(folder).GetFiles();
        var files = all.Where(f => !FileReader.ShouldSkip(f)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
        // Identify each file before reading it, so a change made while reading is noticed before the move.
        var identities = files.Select(f => FileIdentity.TryRead(f.FullName)).ToList();
        var facts = files.Select(f => FileReader.Read(f.FullName)).ToList();
        var courses = CourseCatalog.Learn(facts, knownCourses.Select(c => new Course(c.Code, c.Label)).ToList());
        var items = new Sorter(courses).SuggestAll(facts).Select((s, i) =>
        {
            var (outcome, path, score) = s.Decide(threshold);
            return new Item(files[i].FullName, identities[i], s, outcome, path, score);
        }).ToList();
        return new Plan
        {
            Folder = folder, Mode = mode, Csv = csv, _items = items, _courses = courses.Courses,
            _skipped = all.Length - files.Count, _threshold = threshold, _time = timer.Elapsed,
        };
    }

    public void Print()
    {
        Console.WriteLine($"{_items.Count} loose files in {Folder}, {Mode} ({_threshold}). Read in {_time.TotalSeconds:0.0}s.");
        if (_courses.Count > 0)
            Console.WriteLine("Courses found: " + string.Join(", ", _courses.Select(c => c.Label is null ? c.Code : $"{c.Label} ({c.Code})")));

        foreach (var group in _items.Where(i => i.Outcome == Outcome.Sorted)
                     .GroupBy(i => string.Join(" / ", i.Target)).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            Console.WriteLine($"\n{group.Key} ({group.Count()})");
            foreach (var i in group) Console.WriteLine($"  {i.Score,3}  {i.Suggestion.File.Name}  <- {Why(i)}");
        }

        var left = _items.Where(i => i.Outcome != Outcome.Sorted).ToList();
        Console.WriteLine($"\nLeft where they are ({left.Count})");
        foreach (var i in left)
            Console.WriteLine($"  {i.Score,3}  {i.Suggestion.File.Name}  <- {Status(i)}"
                + (i.Suggestion.Path.Count > 0 ? $"; best match {string.Join(" / ", i.Suggestion.Path)}: {Why(i)}" : ""));
        Console.WriteLine($"\nPlan: sort {_items.Count - left.Count}, leave {left.Count}, skip {_skipped}.");
    }

    public void SaveCsv(string path)
    {
        using var writer = new StreamWriter(new FileStream(path, FileMode.CreateNew), new UTF8Encoding(true));
        writer.WriteLine("File,Suggested folder,Score,Result,Why,Next best,Wrong? Put the right folder here");
        foreach (var i in _items)
            writer.WriteLine(string.Join(',', new[]
            {
                i.Suggestion.File.Name, string.Join(" / ", i.Outcome == Outcome.Sorted ? i.Target : i.Suggestion.Path), i.Score.ToString(),
                i.Outcome == Outcome.Sorted ? "Would move" : Status(i), Why(i), i.Suggestion.NextBest ?? "", "",
            }.Select(v => $"\"{v.Replace("\"", "\"\"")}\"")));
        Console.WriteLine($"Report saved to {path}");
    }

    private static string Why(Item i) => string.Join(", ", i.Suggestion.Reasons);

    private static string Status(Item i) => i.Outcome switch
    {
        Outcome.Private => $"private ({i.Suggestion.Sensitive})",
        Outcome.Unreadable => $"can't tell: {i.Suggestion.File.Problem}",
        _ => "not sure",
    };
}
