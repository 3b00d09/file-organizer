using System.Diagnostics;
using FileOrganizer.Analysis;
using FileOrganizer.Core;
using FileOrganizer.Platform;

namespace FileOrganizer.Engine;

public enum Mode { Conservative, Balanced, Aggressive }

public sealed record PlanItem(string Path, FileIdentity? Identity, Suggestion Suggestion, Outcome Outcome, IReadOnlyList<string> Target, int Score)
{
    public string Name => Suggestion.File.Name;
}

/// <summary>Where each loose file in a folder should go. Creating a plan only reads files.</summary>
public sealed class Plan
{
    private readonly IReadOnlyList<(string Path, FileIdentity? Identity, Suggestion Suggestion)> _files;

    private Plan(string folder, Mode mode, IReadOnlyList<(string, FileIdentity?, Suggestion)> files, IReadOnlyList<Course> courses, FolderMatcher existing, int skipped, TimeSpan time)
    {
        (Folder, Mode, _files, Courses, Skipped, Time) = (folder, mode, files, courses, skipped, time);
        Items = _files.Select(f =>
        {
            var (outcome, path, score) = f.Suggestion.Decide(Threshold(mode));
            var own = f.Suggestion.OwnFolder;
            if (outcome == Outcome.Sorted && own is not null && ReferenceEquals(path, own.Path))
                return new PlanItem(f.Path, f.Identity, f.Suggestion with { Reasons = [own.Reason] }, outcome, path, score);
            if (outcome != Outcome.Sorted) return new PlanItem(f.Path, f.Identity, f.Suggestion, outcome, path, score);
            var suggestion = f.Suggestion.Fallback is { } general && ReferenceEquals(path, general.Path)
                ? f.Suggestion with { Reasons = [general.Reason] } : f.Suggestion;
            var target = existing.Resolve(path);
            return new PlanItem(f.Path, f.Identity, suggestion, target.Count > 0 ? Outcome.Sorted : Outcome.Settled, target, score);
        }).ToList();
    }

    public string Folder { get; }
    public Mode Mode { get; }
    public IReadOnlyList<PlanItem> Items { get; }
    public IReadOnlyList<Course> Courses { get; }
    public int Skipped { get; }
    public TimeSpan Time { get; }

    public IEnumerable<PlannedMove> Moves => Items
        .Where(i => i.Outcome == Outcome.Sorted && i.Identity is not null)
        .Select(i => new PlannedMove(i.Path, i.Identity!, i.Target));

    public static int Threshold(Mode mode) => mode switch { Mode.Conservative => 90, Mode.Balanced => 80, _ => 65 };

    public static IReadOnlyList<FileInfo> LooseFiles(string folder, out int skipped)
    {
        var all = new DirectoryInfo(folder).GetFiles();
        var files = all.Where(f => !FileReader.ShouldSkip(f)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
        skipped = all.Length - files.Count;
        return files;
    }

    /// <param name="folder">The folder whose loose files to sort.</param>
    /// <param name="mode">How careful to be.</param>
    /// <param name="knownCourses">Courses remembered from earlier runs.</param>
    /// <param name="pictures">Reads text in pictures and scans, or null to go by their names only.</param>
    /// <param name="progress">Told how many files have been read, and how many there are.</param>
    /// <param name="stop">Stops between files.</param>
    public static Plan Create(string folder, Mode mode, IReadOnlyList<(string Code, string? Label)> knownCourses,
        IPictureReader? pictures = null, IProgress<(int Done, int Total)>? progress = null, CancellationToken stop = default)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Directory.Exists(folder)) throw new UserError($"Folder not found: {folder}");

        var timer = Stopwatch.StartNew();
        var files = LooseFiles(folder, out var skipped);
        // Identify each file before reading it, so a change made while reading is noticed before the move.
        var identities = files.Select(f => FileIdentity.TryRead(f.FullName)).ToList();
        var facts = new FileFacts[files.Count];
        var done = 0;
        progress?.Report((0, files.Count));
        // Reading pictures is slow, so read a few files at once, but leave the PC enough room for other work.
        var options = new ParallelOptions { CancellationToken = stop, MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) };
        Parallel.For(0, files.Count, options, i =>
        {
            facts[i] = FileReader.Read(files[i].FullName, pictures);
            progress?.Report((Interlocked.Increment(ref done), files.Count));
        });
        var courses = CourseCatalog.Learn(facts, knownCourses.Select(c => new Course(c.Code, c.Label)).ToList());
        var existing = ExistingFolders.Match(folder, courses, stop);
        var suggestions = new Sorter(courses).SuggestAll(facts).Select(s => s with { OwnFolder = existing.FindSpecific(s) }).ToList();
        return new(folder, mode, files.Select((f, i) => (f.FullName, identities[i], suggestions[i])).ToList(), courses.Courses, existing, skipped, timer.Elapsed);
    }

    /// <summary>Moves the files and remembers the courses, so a second run gives the same folders.</summary>
    public MoveReport Apply(FileOrganizer.Storage.History history, Organizer organizer, CancellationToken stop = default)
    {
        AppData.CheckSafeToOrganize(Folder);
        var report = organizer.Apply(Folder, Mode.ToString().ToLowerInvariant(), Moves, stop);
        if (report.Changed > 0) history.RememberCourses(Courses.Select(c => (c.Code, c.Label)));
        return report;
    }
}
