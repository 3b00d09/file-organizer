using System.Diagnostics;
using FileOrganizer.Analysis;
using FileOrganizer.Core;
using FileOrganizer.Platform;
using FileOrganizer.Storage;

namespace FileOrganizer.Engine;

public enum Mode { Conservative, Balanced, Aggressive }

public sealed record PlanItem(string Path, FileIdentity? Identity, Suggestion Suggestion, Outcome Outcome, IReadOnlyList<string> Target, int Score)
{
    public string Name => Suggestion.File.Name;

    /// <summary>Another file or folder that needs this file next to it, if that is why it stays.</summary>
    public string? WorksWith { get; init; }

    /// <summary>The ignored folder this file would have gone into, such as "Finance / Invoices", if that is why it stays.</summary>
    public string? IgnoredFolder { get; init; }

    /// <summary>The folder it is in now, as names below the chosen one. Empty for loose files.</summary>
    public IReadOnlyList<string> From { get; init; } = [];

    /// <summary>Why it stays in its folder, if that needs explaining, such as "Its folder \"Holiday 2022\" says more about it than its type".</summary>
    public string? StaysBecause { get; init; }
}

/// <summary>Where each loose file in a folder should go. Creating a plan only reads files.</summary>
public sealed class Plan
{
    private readonly HashSet<string> _unsure;

    private sealed record Found(string Path, FileIdentity? Identity, Suggestion Suggestion);

    private Plan(string folder, Mode mode, IReadOnlyList<Found> loose, IReadOnlyList<(InsideFolder Folder, IReadOnlyList<Found> Files)> inside, IReadOnlyList<Course> courses,
        FolderMatcher existing, IgnoredFolders ignored, IReadOnlySet<string> placed, int skipped, TimeSpan time)
    {
        (Folder, Mode, Courses, Skipped, Time) = (folder, mode, courses, skipped, time);
        Items =
        [
            .. KeepTogether(Decide(loose, Threshold(mode), existing, ignored), FolderCheck.Read(folder).Linked),
            .. inside.SelectMany(f => Decide(f.Files, InsideThreshold(mode), existing, ignored).Select(i => Leave(i with { From = f.Folder.Names }, f.Folder, mode, existing, placed))),
        ];
        Items = KeepClashes(Items);
        _unsure = inside.Where(f => f.Folder.Doubt.Length > 0).Select(f => f.Folder.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        UnsureFolders = FindUnsure();
        var used = Items.Where(i => i.Outcome == Outcome.Sorted).Select(i => System.IO.Path.GetDirectoryName(i.Path)!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        UnsureSources = inside.Where(f => f.Folder.Doubt.Length > 0 && used.Contains(f.Folder.Path)).ToDictionary(f => System.IO.Path.Combine([.. f.Folder.Names]), f => f.Folder.Doubt, StringComparer.OrdinalIgnoreCase);
    }

    private static List<PlanItem> Decide(IReadOnlyList<Found> files, int threshold, FolderMatcher existing, IgnoredFolders ignored) => files.Select(f =>
        {
            var (outcome, path, score) = f.Suggestion.Decide(threshold);
            var own = f.Suggestion.OwnFolder;
            if (outcome == Outcome.Sorted && own is not null && ReferenceEquals(path, own.Path))
                return new PlanItem(f.Path, f.Identity, f.Suggestion with { Reasons = [own.Reason] }, outcome, path, score);
            if (outcome != Outcome.Sorted) return new PlanItem(f.Path, f.Identity, f.Suggestion, outcome, path, score);
            var suggestion = f.Suggestion.Fallback is { } general && ReferenceEquals(path, general.Path)
                ? f.Suggestion with { Reasons = [general.Reason] } : f.Suggestion;
            var target = existing.Resolve(path);
            if (ignored.Find(target) is { } off)
                return new PlanItem(f.Path, f.Identity, suggestion, Outcome.Ignored, [], score) { IgnoredFolder = off };
            return new PlanItem(f.Path, f.Identity, suggestion, target.Count > 0 ? Outcome.Sorted : Outcome.Settled, target, score);
        }).ToList();

    // Maths that isn't clearly from a course goes to Education. That would be a second maths folder if there is one in
    // University already, or if other loose files go there. Files in folders don't count, so a tick changes nothing here.
    private static bool HasUniversityMaths(string root, int threshold, IReadOnlyList<Found> loose, FolderMatcher existing, IgnoredFolders ignored)
    {
        var target = existing.Resolve(UniversityMaths);
        if (ignored.Find(target) is not null || Directory.Exists(System.IO.Path.Combine([root, .. existing.Resolve(["Education"])]))) return false;
        return Directory.Exists(System.IO.Path.Combine([root, .. target]))
            || loose.Any(f => f.Suggestion.Decide(threshold) is { Outcome: Outcome.Sorted } d && d.Path.Take(2).SequenceEqual(UniversityMaths));
    }

    private static Found OneMathsFolder(Found file) =>
        file.Suggestion.Path is ["Education", "Mathematics"] ? file with { Suggestion = file.Suggestion with { Path = UniversityMaths } } : file;

    private static readonly string[] UniversityMaths = ["University", "Mathematics"];

    // A file in a folder was often put there on purpose, so more has to speak for moving it than for a loose one.
    private static PlanItem Leave(PlanItem item, InsideFolder folder, Mode mode, FolderMatcher existing, IReadOnlySet<string> placed)
    {
        var names = folder.Names;
        PlanItem Stay(Outcome outcome, string? why) => item with { Outcome = outcome, Target = [], StaysBecause = why };
        bool Below(IReadOnlyList<string> path, IReadOnlyList<string> start) => path.Count >= start.Count && path.Take(start.Count).SequenceEqual(start, StringComparer.OrdinalIgnoreCase);

        if (placed.Contains(Path.Combine(folder.RealPath, item.Name))) return Stay(Outcome.Settled, "The organizer put it here before");
        if (folder.Linked.FirstOrDefault(s => s.Contains(item.Name)) is { } set)
            return item with { Outcome = Outcome.Linked, Target = [], WorksWith = set.Where(n => n != item.Name).Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault() ?? "" };
        if (item.Suggestion.OwnFolder is { } mine && Below(names, mine.Path)) return Stay(Outcome.Settled, $"It fits the folder it is in, \"{mine.Path[^1]}\"");
        if (item.Outcome == Outcome.Settled) return Stay(Outcome.Unsure, "It fits no folder better than this one");
        if (item.Outcome != Outcome.Sorted) return item;
        if (item.Suggestion.File.Kind is FileKind.Code or FileKind.Program) return Stay(Outcome.Unsure, "Programs and code stay in their folder, since other files might use them");

        // It may be in the user's own folder for this kind of file, even if nothing new is put in that one.
        if (names.Count == 1 && item.Suggestion.Path is [var main, ..] && existing.IsNameFor(names[0], main) && !names[0].Equals(item.Target[0], StringComparison.OrdinalIgnoreCase))
            return Stay(Outcome.Settled, $"It's already in \"{names[0]}\"");

        // Already in the right main folder. It may still go deeper, but not from one of the user's own subfolders to another.
        if (Below(names, item.Target)) return Stay(Outcome.Settled, null);
        var straight = Below(item.Target, names);
        if (!straight && names[0].Equals(item.Target[0], StringComparison.OrdinalIgnoreCase) && names.Skip(1).Any(n => !FolderMatcher.SaysNothing(n)))
            return Stay(Outcome.Settled, $"It's already in \"{names[0]}\"");
        // "Bike Club / Invoices" is for that club's invoices.
        if (!straight && item.Suggestion.Path.Append(item.Target[^1]).Any(n => existing.IsNameFor(names[^1], n)) && names.SkipLast(1).Any(n => !FolderMatcher.SaysNothing(n)))
            return Stay(Outcome.Settled, $"It's already in \"{string.Join(" / ", names)}\"");
        // Folders that someone named on purpose keep their files. Only Aggressive takes any out, unless the user ticked
        // that one itself.
        if (straight) return item;
        if (mode != Mode.Aggressive && FolderMatcher.Telling(names, folder.Ticked) is { } telling)
            return Stay(Outcome.Unsure, $"\"{telling}\" looks like a folder you named on purpose");
        // Even then, a file only leaves for a folder that says more about it. Otherwise a tick would turn tidy folders
        // into one big heap, such as all lecture notes in University.
        if (FolderMatcher.Telling(names, folder.Ticked - 1) is { } named)
        {
            var own = item.Suggestion.OwnFolder is { } o && ReferenceEquals(o.Path, item.Target);
            var path = item.Suggestion.Decide(InsideThreshold(mode)).Path;
            if ((!own && (Sorter.IsByType(path) || Sorter.IsBroad(path))) || names.Any(n => !FolderMatcher.SaysNothing(n) && FolderMatcher.IsAbout(item.Suggestion.File, n)))
                return Stay(Outcome.Unsure, $"It fits no folder that says more about it than \"{named}\"");
        }
        return item;
    }

    // Two files can't have the same name in one folder. The first one gets the place, and loose files come first. Other
    // files in folders stay, so that the preview only shows moves that can happen.
    private List<PlanItem> KeepClashes(IReadOnlyList<PlanItem> items)
    {
        string To(PlanItem item) => System.IO.Path.Combine([Folder, .. item.Target, item.Name]);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return items.Select(i =>
        {
            if (i.Outcome != Outcome.Sorted) return i;
            var isThere = System.IO.Path.Exists(To(i));
            if ((taken.Add(To(i)) && !isThere) || i.From.Count == 0) return i;
            var target = string.Join(" / ", i.Target);
            return i with { Outcome = Outcome.Unsure, Target = [], StaysBecause = isThere ? $"A file with the same name is already in \"{target}\"" : $"Another file with the same name goes to \"{target}\"" };
        }).ToList();
    }

    public string Folder { get; }
    public Mode Mode { get; }
    public IReadOnlyList<PlanItem> Items { get; }
    public IReadOnlyList<Course> Courses { get; }
    public int Skipped { get; }

    /// <summary>Folders inside the ticked ones whose files stay, with the reason.</summary>
    public IReadOnlyList<LeftFolder> LeftFolders { get; private init; } = [];

    /// <summary>Folders inside the chosen one that the moves would empty, so they would be removed too. Undo brings them back.</summary>
    public IReadOnlyList<string> EmptiedFolders { get; private set; } = [];

    /// <summary>
    /// Folders that files would be taken out of, although they might need them. The user ticked these, but must still
    /// be shown them. The key is the path below the chosen folder, and the value is the reason.
    /// </summary>
    public IReadOnlyDictionary<string, string> UnsureSources { get; private init; } = new Dictionary<string, string>();
    public TimeSpan Time { get; }

    /// <summary>
    /// Folders that would receive files but might belong to an app or a project, with the reason. The user must be
    /// shown these. The key is the path of the existing folder, below the chosen one.
    /// </summary>
    public IReadOnlyDictionary<string, string> UnsureFolders { get; }

    /// <summary>All folders in both lists above.</summary>
    public IReadOnlyList<Doubt> Doubts => [.. UnsureFolders.Select(f => new Doubt(f.Key, false, f.Value)), .. UnsureSources.Select(f => new Doubt(f.Key, true, f.Value))];

    // Files that need each other only move if they are all code going to the same folder. Otherwise they all stay.
    private List<PlanItem> KeepTogether(List<PlanItem> items, IReadOnlyList<IReadOnlySet<string>> linked)
    {
        foreach (var set in linked)
        {
            var members = items.Where(i => set.Contains(i.Name)).ToList();
            var sorted = members.Where(i => i.Outcome == Outcome.Sorted).ToList();
            if (sorted.Count == 0) continue;
            var target = sorted[0].Target;
            if (sorted.Count == set.Count && target[0] == "Programming"
                && sorted.All(i => i.Suggestion.File.Kind == FileKind.Code && i.Target.SequenceEqual(target, StringComparer.OrdinalIgnoreCase)
                    && !System.IO.Path.Exists(System.IO.Path.Combine([Folder, .. target, i.Name])))) continue;
            foreach (var item in sorted)
                items[items.IndexOf(item)] = item with { Outcome = Outcome.Linked, Target = [], WorksWith = set.Where(n => n != item.Name).Order(StringComparer.OrdinalIgnoreCase).First() };
        }
        return items;
    }

    private Dictionary<string, string> FindUnsure()
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in Moves.Select(m => System.IO.Path.Combine([.. m.Folder])).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var folder = target;
            while (!Directory.Exists(System.IO.Path.Combine(Folder, folder)) && System.IO.Path.GetDirectoryName(folder) is { Length: > 0 } parent) folder = parent;
            if (!Directory.Exists(System.IO.Path.Combine(Folder, folder))) continue;
            var check = FolderCheck.Within(Folder, System.IO.Path.Combine(Folder, folder));
            if (check.Care != Care.Ordinary) found[folder] = check.Reason;
        }
        return found;
    }

    public IEnumerable<PlannedMove> Moves => Items
        .Where(i => i.Outcome == Outcome.Sorted && i.Identity is not null)
        .Select(i => new PlannedMove(i.Path, i.Identity!, i.Target) { FromUnsure = _unsure.Contains(System.IO.Path.GetDirectoryName(i.Path)!) });

    public static int Threshold(Mode mode) => mode switch { Mode.Conservative => 90, Mode.Balanced => 80, _ => 65 };

    /// <summary>How sure it must be before a file leaves the folder it is in.</summary>
    public static int InsideThreshold(Mode mode) => mode switch { Mode.Conservative => 95, Mode.Balanced => 90, _ => 80 };

    public static IReadOnlyList<FileInfo> LooseFiles(string folder, out int skipped)
    {
        var all = new DirectoryInfo(folder).GetFiles();
        var files = all.Where(f => FolderCheck.CanOpen(f.Name) && !FileReader.ShouldSkip(f)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
        skipped = all.Length - files.Count;
        return files;
    }

    /// <param name="folder">The folder whose loose files to sort.</param>
    /// <param name="mode">How careful to be.</param>
    /// <param name="knownCourses">Courses remembered from earlier runs.</param>
    /// <param name="pictures">Reads text in pictures and scans, or null to go by their names only.</param>
    /// <param name="progress">Told how many files have been read, and how many there are.</param>
    /// <param name="stop">Stops between files.</param>
    /// <param name="ignored">Full paths of folders that nothing may be put in or taken out of. Only those below the chosen folder count.</param>
    /// <param name="inside">Full paths of folders whose files, at any depth, may be sorted too.</param>
    /// <param name="placed">Full paths where the app itself has put files before. Those stay.</param>
    public static Plan Create(string folder, Mode mode, IReadOnlyList<(string Code, string? Label)> knownCourses,
        IPictureReader? pictures = null, IProgress<(int Done, int Total)>? progress = null, CancellationToken stop = default, IReadOnlyCollection<string>? ignored = null,
        IReadOnlyCollection<string>? inside = null, IReadOnlyCollection<string>? placed = null)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Directory.Exists(folder)) throw new UserError($"Folder not found: {folder}");

        var timer = Stopwatch.StartNew();
        var within = InsideFolders.Find(folder, inside ?? [], ignored ?? [], stop);
        var loose = LooseFiles(folder, out var skipped);
        var files = loose.Concat(within.Folders.SelectMany(f => f.Files)).ToList();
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
        var off = new IgnoredFolders(folder, ignored ?? []);
        var existing = ExistingFolders.Match(folder, courses, off, stop);
        // Each folder is judged by itself. Only the courses are shared.
        var sorter = new Sorter(courses);
        var next = 0;
        List<Found> Judge(int count)
        {
            var from = next;
            next += count;
            return sorter.SuggestAll(facts[from..next]).Select((s, i) => new Found(files[from + i].FullName, identities[from + i], s with { OwnFolder = existing.FindSpecific(s) })).ToList();
        }
        var top = Judge(loose.Count);
        var below = within.Folders.Select(f => (f, (IReadOnlyList<Found>)Judge(f.Files.Count))).ToList();
        if (HasUniversityMaths(folder, Threshold(mode), top, existing, off))
        {
            top = top.Select(OneMathsFolder).ToList();
            below = below.Select(b => (b.f, (IReadOnlyList<Found>)b.Item2.Select(OneMathsFolder).ToList())).ToList();
        }
        var plan = new Plan(folder, mode, top, below, courses.Courses, existing, off, (placed ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase), skipped, timer.Elapsed) { LeftFolders = within.Left };
        plan.EmptiedFolders = EmptyFolders.After(within.Removable, plan.Moves.Select(m => (m.Path, System.IO.Path.Combine([folder, .. m.Folder, System.IO.Path.GetFileName(m.Path)]))).ToList())
            .Select(f => System.IO.Path.GetRelativePath(folder, f)).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        return plan;
    }

    /// <summary>Moves the files and remembers the courses, so a second run gives the same folders.</summary>
    public MoveReport Apply(FileOrganizer.Storage.History history, Organizer organizer, CancellationToken stop = default, IProgress<(int Done, int Total)>? progress = null)
    {
        AppData.CheckSafeToOrganize(Folder);
        // A folder may have been ignored after this plan was made.
        var saved = history.IgnoredFolders();
        var ignored = new IgnoredFolders(Folder, saved);
        var gone = saved.Where(f => !Directory.Exists(f)).ToHashSet();
        var unsure = FindUnsure().Where(f => !UnsureFolders.ContainsKey(f.Key)).ToDictionary(StringComparer.OrdinalIgnoreCase);
        string? Changed(PlannedMove move)
        {
            if (ignored.Find(move.Folder) is not null) return "you chose to ignore the folder it fits";
            if (ignored.Find(Names(move.Path)) is not null) return "you chose to ignore the folder it is in";
            if (FileReader.ShouldSkip(new(move.Path)) && File.Exists(move.Path)) return "it was hidden or changed in another way since";
            for (var folder = Path.Combine([.. move.Folder]); folder is { Length: > 0 }; folder = Path.GetDirectoryName(folder))
                if (unsure.TryGetValue(folder, out var reason)) return $"the folder it fits has changed, and now {reason}";
            return null;
        }
        var checkedMoves = Moves.Select(m => (Move: m, Problem: Changed(m))).ToList();
        var report = organizer.Apply(Folder, Mode.ToString().ToLowerInvariant(), checkedMoves.Where(m => m.Problem is null).Select(m => m.Move), stop,
            // Only the ones the user saw in the preview, even if others end up empty as well.
            EmptiedFolders.Where(f => ignored.Find(f.Split(Path.DirectorySeparatorChar)) is null).Select(f => Path.Combine(Folder, f)).ToHashSet(StringComparer.OrdinalIgnoreCase), Doubts, progress);
        report = report with { Problems = [.. report.Problems, .. checkedMoves.Where(m => m.Problem is not null).Select(m => new Problem(m.Move.Path, m.Problem!))] };
        // If an ignored folder was deleted, and one with that name was made just now, the old choice isn't about this one.
        foreach (var folder in saved.Where(f => report.Changed > 0 && gone.Contains(f) && Directory.Exists(f))) history.SetIgnored(folder, false);
        if (report.Changed > 0) history.RememberCourses(Courses.Select(c => (c.Code, c.Label)));
        return report;
    }

    private string[] Names(string path) => Path.GetRelativePath(Folder, Path.GetDirectoryName(path)!).Split(Path.DirectorySeparatorChar);
}
